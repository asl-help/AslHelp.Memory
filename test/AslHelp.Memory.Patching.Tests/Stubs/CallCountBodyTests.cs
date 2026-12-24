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
public class CallCountBodyTests
{
    private static readonly Address _record = new(0x8FF8);
    private static readonly Address _start = new(0x8000);

    // 1 locked instruction adds to all 64 bits. The flags are saved because it changes them.
    [Test]
    public void Emit_X64_IncrementsTheRecordBetweenPushfAndPopf()
    {
        var instructions = Decode(is64Bit: true);

        Assert.That(
            instructions.Select(instruction => instruction.Code),
            Is.EqualTo([Code.Pushfq, Code.Inc_rm64, Code.Popfq]));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(instructions[1].HasLockPrefix, Is.True);
            Assert.That(instructions[1].IPRelativeMemoryAddress, Is.EqualTo(_record.Value));
        }
    }

    // The loop starts again with the current count when another thread changed it first.
    [Test]
    public void Emit_X86_ExchangesTheRecordInALoop()
    {
        Code[] expected =
        [
            Code.Mov_EAX_moffs32,
            Code.Mov_r32_rm32,
            Code.Mov_r32_rm32,
            Code.Mov_r32_rm32,
            Code.Add_rm32_imm8,
            Code.Adc_rm32_imm8,
            Code.Cmpxchg8b_m64,
            Code.Jne_rel8_32
        ];

        // pushf and the 4 pushes come first.
        Instruction[] count = [.. Decode(is64Bit: false).Skip(5).Take(expected.Length)];

        Assert.That(count.Select(instruction => instruction.Code), Is.EqualTo(expected));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(count[0].MemoryDisplacement32, Is.EqualTo((uint)_record.Value));
            Assert.That(count[1].MemoryDisplacement32, Is.EqualTo((uint)_record.Value + sizeof(uint)));
            Assert.That(count[6].MemoryDisplacement32, Is.EqualTo((uint)_record.Value));
            Assert.That(count[7].NearBranchTarget, Is.EqualTo(count[2].IP));
        }
    }

    // A 32-bit process with large addresses has memory above 2 GB, where an address is negative as an int.
    [Test]
    public void Emit_X86RecordAtTheEndOfTheAddressSpace_AddressesBothHalves()
    {
        Address record = new(0xFFFF_FFF8);
        InstructionInfoFactory factory = new();

        ulong[] addresses =
        [
            .. Decode(is64Bit: false, record)
                .SelectMany(instruction => factory.GetInfo(instruction).GetUsedMemory())
                .Where(memory => memory.Base == IcedRegister.None)
                .Select(memory => memory.Displacement)
        ];

        Assert.That(addresses, Is.EqualTo([record.Value, record.Value + sizeof(uint), record.Value]));
    }

    // A reader could see the new low half with the old high half if 2 instructions wrote the count.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_WritesTheRecordWithOneLockedInstruction(bool is64Bit)
    {
        InstructionInfoFactory factory = new();

        Instruction[] writes =
        [
            .. Decode(is64Bit).Where(instruction => factory
                .GetInfo(instruction)
                .GetUsedMemory()
                .Any(memory => memory.Base is not (IcedRegister.ESP or IcedRegister.RSP)
                    && memory.Access is not (OpAccess.Read or OpAccess.CondRead)))
        ];

        Assert.That(writes, Has.Length.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(writes[0].HasLockPrefix, Is.True);
            Assert.That(writes[0].MemorySize.GetSize(), Is.EqualTo(sizeof(ulong)));
        }
    }

    // The function gets its registers and flags as the caller set them. The flags are saved before an instruction changes
    // them and restored last.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_RestoresEveryChangedRegisterAndTheFlags(bool is64Bit)
    {
        InstructionInfoFactory factory = new();
        var instructions = Decode(is64Bit);

        IcedRegister[] pushed = [.. instructions.Where(IsPush).Select(instruction => instruction.Op0Register)];
        IcedRegister[] popped = [.. instructions.Where(IsPop).Select(instruction => instruction.Op0Register)];
        HashSet<IcedRegister> changed =
        [
            .. instructions
                .Where(instruction => !IsPush(instruction) && !IsPop(instruction))
                .SelectMany(instruction => factory.GetInfo(instruction).GetUsedRegisters())
                .Where(used => used.Access is not (OpAccess.Read or OpAccess.CondRead))
                .Select(used => used.Register)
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

    // Dispose can release the memory of a stub that no return address points into. The loop of the body doesn't change that.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_LeavesTheMemoryReleasable(bool is64Bit)
    {
        // push rbx / sub esp, 8 / ret
        byte[] code = [0x53, 0x83, 0xEC, 0x08, 0x90, 0xC3];
        MemoryRange record = new(_record, sizeof(ulong));

        var stub = StubAssembler.Assemble(code, new Address(0x1000), _start, record, new CallCountBody(), is64Bit).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stub.CopyOffset, Is.Positive);
            Assert.That(stub.KeepsReturnAddresses, Is.False);
        }
    }

    private static Instruction[] Decode(bool is64Bit)
    {
        return Decode(is64Bit, _record);
    }

    private static Instruction[] Decode(bool is64Bit, Address record)
    {
        CodeWriter writer = new(_start);
        new CallCountBody().Emit(writer, record, is64Bit);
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

    private static bool IsPop(Instruction instruction)
    {
        return instruction.Mnemonic == Mnemonic.Pop;
    }

    private static bool IsPush(Instruction instruction)
    {
        return instruction.Mnemonic == Mnemonic.Push;
    }
}
