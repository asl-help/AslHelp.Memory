using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Relocation;
using Iced.Intel;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using IcedRegister = Iced.Intel.Register;

namespace AslHelp.Memory.Patching.Tests.Stubs;

[TestFixture]
public class CaptureBodyTests
{
    private static readonly Address _record = new(0x8F00);
    private static readonly Address _start = new(0x8000);

    // A larger piece at the end would read memory after the argument and write over the next slot.
    [Test]
    public void Emit_AnySize_CopiesInPiecesNeverPastSize([Values] bool is64Bit, [Values] bool isFollowed, [Range(0, 17)] int size)
    {
        var argument = CallArgument.OnStack(0, size);

        var instructions = Decode(is64Bit, isFollowed ? argument.Follow(0) : argument);

        int[] read = GetCopiedBytes(instructions, is64Bit ? IcedRegister.RAX : IcedRegister.EAX, OpAccess.Read);
        int[] written = GetCopiedBytes(instructions, is64Bit ? IcedRegister.RDX : IcedRegister.EDX, OpAccess.Write);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(read, Is.EqualTo(Enumerable.Range(0, size)));
            Assert.That(written, Is.EqualTo(Enumerable.Range(CaptureLayout.ValuesOffset, size)));
        }
    }

    // The jump goes to the first pop. A thread doesn't write to the record while another thread copies its arguments.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_JumpsOverTheStoresWhenTheWordIsClaimed(bool is64Bit)
    {
        var instructions = Decode(is64Bit, CallArgument.InRegister(Register.Rcx, 4));

        int claim = FindIndex(instructions, Mnemonic.Bts);
        int release = FindIndex(instructions, Mnemonic.Inc);
        int[] stores = [.. Enumerable.Range(0, instructions.Length).Where(i => i != claim && WritesRecord(instructions[i]))];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(instructions[claim + 1].Mnemonic, Is.EqualTo(Mnemonic.Jb));
            Assert.That(instructions[claim + 1].NearBranchTarget, Is.EqualTo(instructions[release + 1].IP));
            Assert.That(instructions[release + 1].Mnemonic, Is.EqualTo(Mnemonic.Pop));
            Assert.That(stores, Has.Length.GreaterThan(1));
            Assert.That(stores, Has.All.InRange(claim + 2, release));
        }
    }

    // Dispose can release the memory of a stub that no return address points into.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_LeavesTheMemoryReleasable(bool is64Bit)
    {
        // push rbx / sub esp, 8 / nop / ret
        byte[] code = [0x53, 0x83, 0xEC, 0x08, 0x90, 0xC3];
        CaptureBody body = new(CaptureLayout.Create(CreateEveryKind(), is64Bit).Unwrap());
        MemoryRange record = new(_record, (ulong)body.RecordSize);

        var stub = StubAssembler.Assemble(code, new Address(0x1000), _start, record, body, is64Bit).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stub.CopyOffset, Is.Positive);
            Assert.That(stub.KeepsReturnAddresses, Is.False);
        }
    }

    // The function gets its registers and flags as the caller set them. The flags are saved before an instruction changes
    // them and restored last.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_RestoresEveryChangedRegisterAndTheFlags(bool is64Bit)
    {
        InstructionInfoFactory factory = new();
        var instructions = Decode(is64Bit, CreateEveryKind());

        IcedRegister[] pushed = [.. instructions.Where(IsPush).Select(instruction => instruction.Op0Register)];
        IcedRegister[] popped = [.. instructions.Where(IsPop).Select(instruction => instruction.Op0Register)];
        HashSet<IcedRegister> changed =
        [
            .. instructions
                .Where(instruction => !IsPush(instruction) && !IsPop(instruction))
                .SelectMany(instruction => factory.GetInfo(instruction).GetUsedRegisters())
                .Where(used => used.Access is not (OpAccess.Read or OpAccess.CondRead))
                .Select(used => is64Bit ? used.Register.GetFullRegister() : used.Register.GetFullRegister32())
                .Where(register => register is not (IcedRegister.ESP or IcedRegister.RSP))
        ];

        Assert.That(instructions, Is.Not.Empty);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(instructions[0].Mnemonic, Is.EqualTo(is64Bit ? Mnemonic.Pushfq : Mnemonic.Pushfd));
            Assert.That(instructions[^1].Mnemonic, Is.EqualTo(is64Bit ? Mnemonic.Popfq : Mnemonic.Popfd));
            Assert.That(popped, Is.EqualTo(Enumerable.Reverse(pushed)));
            Assert.That(changed, Is.SubsetOf(pushed));
        }
    }

    // Each offset adds 1 check. The zeros of the record take the place of what the null pointer points to.
    [TestCase(false, 0)]
    [TestCase(false, 1)]
    [TestCase(false, 2)]
    [TestCase(true, 0)]
    [TestCase(true, 1)]
    [TestCase(true, 2)]
    public void Emit_Follow_SendsANullPointerToTheZeroPad(bool is64Bit, int count)
    {
        var argument = CallArgument.InRegister(Register.Rcx, 4).Follow(new int[count]);
        int zeroPadOffset = CaptureLayout.Create([argument], is64Bit).Unwrap().ZeroPadOffset;

        var instructions = Decode(is64Bit, argument);

        int[] checks = [.. Enumerable.Range(0, instructions.Length).Where(i => instructions[i].Mnemonic == Mnemonic.Test)];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(FindIndex(instructions, Mnemonic.Bts), Is.Positive);
            Assert.That(checks, Has.Length.EqualTo(count));
        }

        foreach (int check in checks)
        {
            var loadZeros = instructions[check + 1];
            var keepPointer = instructions[check + 2];
            using (Assert.EnterMultipleScope())
            {
                Assert.That(loadZeros.Mnemonic, Is.EqualTo(Mnemonic.Lea));
                Assert.That(loadZeros.MemoryBase, Is.EqualTo(is64Bit ? IcedRegister.RDX : IcedRegister.EDX));
                Assert.That(loadZeros.MemoryDisplacement32, Is.EqualTo((uint)zeroPadOffset));
                Assert.That(keepPointer.Mnemonic, Is.EqualTo(Mnemonic.Cmovne));
            }
        }
    }

    // The code itself uses these 3 registers, so the values of the caller are only on the stack by then.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_ScratchRegister_ReadsItFromTheStack(bool is64Bit)
    {
        int size = is64Bit ? sizeof(ulong) : sizeof(uint);
        CallArgument[] arguments =
        [
            CallArgument.InRegister(Register.Rax, 4),
            CallArgument.InRegister(Register.Rcx, 4),
            CallArgument.InRegister(Register.Rdx, 4)
        ];

        uint[] offsets =
        [
            .. Decode(is64Bit, arguments)
                .Where(instruction => instruction.Mnemonic == Mnemonic.Mov && IsStackPointer(instruction.MemoryBase))
                .Select(instruction => instruction.MemoryDisplacement32)
        ];

        Assert.That(offsets, Is.EqualTo([(uint)size * 2, (uint)size, 0U]));
    }

    // The flags, 3 registers and the return address are on the stack before slot 0.
    [TestCase(false, 16 + (3 * 4))]
    [TestCase(true, 32 + (3 * 8))]
    public void Emit_StackArgument_AddsThePushedBytes(bool is64Bit, int expected)
    {
        uint[] offsets =
        [
            .. Decode(is64Bit, CallArgument.OnStack(2, 4))
                .Where(instruction => instruction.Mnemonic == Mnemonic.Lea && IsStackPointer(instruction.MemoryBase))
                .Select(instruction => instruction.MemoryDisplacement32)
        ];

        Assert.That(offsets, Is.EqualTo([(uint)expected]));
    }

    // 1 locked instruction checks and sets the lowest bit. Another one clears it and adds 1 to the bits above.
    [Test]
    public void Emit_X64_ClaimsTheWordWithLockBtsAndReleasesItWithLockInc()
    {
        var instructions = Decode(is64Bit: true, CallArgument.InRegister(Register.Rcx, 8));

        var locked = instructions.Where(instruction => instruction.HasLockPrefix).ToArray();
        ulong[] addresses =
        [
            .. instructions
                .Where(instruction => instruction.IsIPRelativeMemoryOperand)
                .Select(instruction => instruction.IPRelativeMemoryAddress)
        ];
        Assert.That(locked.Select(instruction => instruction.Code), Is.EqualTo([Code.Bts_rm64_imm8, Code.Inc_rm64]));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(locked[0].Immediate8, Is.Zero);
            Assert.That(locked, Has.All.Property(nameof(Instruction.MemoryBase)).EqualTo(IcedRegister.RDX));
            Assert.That(locked, Has.All.Property(nameof(Instruction.MemoryDisplacement64)).Zero);
            Assert.That(addresses, Is.EqualTo([_record.Value]));
        }
    }

    // A 32-bit process with large addresses has memory above 2 GB, where an address is negative as an int.
    [Test]
    public void Emit_X86_UsesAbsoluteRecordAddressAndDwordInstructions()
    {
        Address record = new(0xFFFF_FF00);

        var instructions = Decode(is64Bit: false, record, CallArgument.InRegister(Register.Rcx, 4));

        var locked = instructions.Where(instruction => instruction.HasLockPrefix).ToArray();
        ulong[] addresses =
        [
            .. instructions
                .Where(instruction => instruction.Code == Code.Mov_r32_imm32)
                .Select(instruction => (ulong)instruction.Immediate32)
        ];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(locked.Select(instruction => instruction.Code), Is.EqualTo([Code.Bts_rm32_imm8, Code.Inc_rm32]));
            Assert.That(addresses, Is.EqualTo([record.Value]));
        }
    }

    // Has an argument for every way the code gets a value.
    private static CallArgument[] CreateEveryKind()
    {
        return
        [
            CallArgument.InRegister(Register.Rax, 4),
            CallArgument.InRegister(Register.Rsp, 4),
            CallArgument.InRegister(Register.Rdi, 4),
            CallArgument.InFloatRegister(7, 16),
            CallArgument.OnStack(1, 15),
            CallArgument.InRegister(Register.Rbx, 7).Follow(0x18, -0x8),
            CallArgument.InFloatRegister(1, 4).Follow(0),
            CallArgument.OnStack(0, 4).Follow(0x10)
        ];
    }

    private static Instruction[] Decode(bool is64Bit, params CallArgument[] arguments)
    {
        return Decode(is64Bit, _record, arguments);
    }

    private static Instruction[] Decode(bool is64Bit, Address record, params CallArgument[] arguments)
    {
        CodeWriter writer = new(_start);
        new CaptureBody(CaptureLayout.Create(arguments, is64Bit).Unwrap()).Emit(writer, record, is64Bit);
        byte[] code = writer.ToArray();

        List<Instruction> instructions = [];
        for (int offset = 0; offset < code.Length; offset += instructions[^1].Length)
        {
            var instruction = IcedDecoding.Decode(code.AsSpan(offset).ToArray(), (_start + offset).Value, is64Bit);
            Assert.That(instruction.IsInvalid, Is.False, $"The instruction at {offset} is invalid.");
            instructions.Add(instruction);
        }

        return [.. instructions];
    }

    private static int FindIndex(Instruction[] instructions, Mnemonic mnemonic)
    {
        int index = Array.FindIndex(instructions, instruction => instruction.Mnemonic == mnemonic);
        Assert.That(index, Is.Not.Negative, $"There is no {mnemonic}.");
        return index;
    }

    // Lists the offset of every byte that a mov reads from or writes to memory at a register.
    private static int[] GetCopiedBytes(Instruction[] instructions, IcedRegister register, OpAccess access)
    {
        InstructionInfoFactory factory = new();
        return
        [
            .. instructions
                .Where(instruction => instruction.Mnemonic == Mnemonic.Mov)
                .SelectMany(instruction => factory.GetInfo(instruction).GetUsedMemory())
                .Where(memory => memory.Base == register && memory.Access == access)
                .SelectMany(memory => Enumerable.Range((int)memory.Displacement, memory.MemorySize.GetSize()))
        ];
    }

    private static bool IsPop(Instruction instruction)
    {
        return instruction.Mnemonic == Mnemonic.Pop;
    }

    private static bool IsPush(Instruction instruction)
    {
        return instruction.Mnemonic == Mnemonic.Push;
    }

    private static bool IsStackPointer(IcedRegister register)
    {
        return register is IcedRegister.ESP or IcedRegister.RSP;
    }

    private static bool WritesRecord(Instruction instruction)
    {
        return new InstructionInfoFactory()
            .GetInfo(instruction)
            .GetUsedMemory()
            .Any(memory => memory.Base is IcedRegister.EDX or IcedRegister.RDX
                && memory.Access is not (OpAccess.Read or OpAccess.CondRead or OpAccess.NoMemAccess));
    }
}
