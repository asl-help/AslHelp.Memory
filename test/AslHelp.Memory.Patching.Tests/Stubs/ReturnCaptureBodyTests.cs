using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Relocation;
using Iced.Intel;
using NUnit.Framework;
using System;
using System.Linq;
using IcedRegister = Iced.Intel.Register;

namespace AslHelp.Memory.Patching.Tests.Stubs;

[TestFixture]
public class ReturnCaptureBodyTests
{
    // The jump at the start and then the code of each slot, a push of 2 bytes and a jump of 5.
    private const int CommonExitOffset = 5 + (ReturnCaptureLayout.SlotCount * 7);

    // A push and a jump for each slot come after the jump at the start.
    private const int CommonExitIndex = 1 + (ReturnCaptureLayout.SlotCount * 2);

    private static readonly Address _record = new(0xF000);
    private static readonly Address _start = new(0x8000);

    // A float or a double in xmm0 is stored with the whole register. An x86 function returns the upper half of 8 bytes in
    // edx, which is pushed first in the exit code.
    [Test]
    public void Emit_EachSource_StoresTheRightRegister()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GetStores(true, ReturnValue.InRegister(8)), Is.EqualTo(["mov [rdx+8],rax"]));
            Assert.That(GetStores(false, ReturnValue.InRegister(4)), Is.EqualTo(["mov [edx+8],eax"]));
            Assert.That(GetStores(false, ReturnValue.InRegister(8)), Is.EqualTo(["mov [edx+8],eax", "mov [edx+0Ch],eax"]));
            Assert.That(GetStores(true, ReturnValue.InFloatRegister(4)), Is.EqualTo(["movups [rdx+8],xmm0"]));
            Assert.That(GetStores(false, ReturnValue.InFloatRegister(16)), Is.EqualTo(["movups [edx+8],xmm0"]));
            Assert.That(GetStores(true, ReturnValue.OnFloatStack(4)), Is.EqualTo(["fst dword [rdx+8]"]));
            Assert.That(GetStores(false, ReturnValue.OnFloatStack(4)), Is.EqualTo(["fst dword [edx+8]"]));
            Assert.That(GetStores(false, ReturnValue.OnFloatStack(8)), Is.EqualTo(["fst qword [edx+8]"]));
        }
    }

    // A slot belongs to a skipped return when its place is on the stack of the thread. The bounds are in the thread
    // information block, first the lowest address of the stack and then the end of it in this list.
    [TestCase(false, IcedRegister.FS, new uint[] { 0x08, 0x04 })]
    [TestCase(true, IcedRegister.GS, new uint[] { 0x10, 0x08 })]
    public void Emit_EitherBitness_ComparesWithTheStackBoundsOfTheThread(bool is64Bit, IcedRegister segment, uint[] offsets)
    {
        var instructions = Decode(is64Bit, ReturnValue.InRegister(4));

        var compares = instructions.Where(instruction => instruction.SegmentPrefix != IcedRegister.None).ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(compares.Select(instruction => instruction.SegmentPrefix).Distinct(), Is.EqualTo([segment]));
            Assert.That(compares.Select(instruction => instruction.Mnemonic).Distinct(), Is.EqualTo([Mnemonic.Cmp]));
            Assert.That(compares.Select(instruction => instruction.MemoryDisplacement32).Distinct(), Is.EquivalentTo(offsets));
            Assert.That(compares.Select(instruction => instruction.MemoryBase).Distinct(), Is.EqualTo([IcedRegister.None]));
        }
    }

    // The function gets its registers and flags as the caller set them. Every path has to end at the last instruction,
    // because the copy of the function's first instructions comes right after it.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_EntryCodeRestoresEveryChangedRegisterAndTheFlags(bool is64Bit)
    {
        var instructions = Decode(is64Bit, ReturnValue.InRegister(8));

        var entry = GetEntryCode(instructions);

        Assert.That(entry, Is.Not.Empty);
        AssertRestores(entry, is64Bit);
        Assert.That(entry[^1].Mnemonic, Is.EqualTo(is64Bit ? Mnemonic.Popfq : Mnemonic.Popfd));
    }

    // The entry code finds the exit code of a slot by the index of the slot. The exit code finds the slot by the same index.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_MultipliesTheIndexByTheRealSizes(bool is64Bit)
    {
        var instructions = Decode(is64Bit, ReturnValue.InRegister(4));

        ulong exitLength = instructions[3].IP - instructions[1].IP;
        var entry = GetEntryCode(instructions);
        var exit = GetCommonExit(instructions);
        int exitsEnd = FindIndex(entry, instruction => instruction.Code is Code.Cmp_EAX_imm32 or Code.Cmp_RAX_imm32);
        int exitOffset = FindIndex(entry, instruction => instruction.Mnemonic == Mnemonic.Imul);
        int slotOffset = FindIndex(exit, instruction => instruction.Mnemonic == Mnemonic.Imul);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry[exitsEnd].GetImmediate(1), Is.EqualTo(ReturnCaptureLayout.SlotCount * exitLength));
            Assert.That(entry[exitOffset].GetImmediate(2), Is.EqualTo(exitLength));
            Assert.That(exit[slotOffset].GetImmediate(2), Is.EqualTo(ReturnCaptureLayout.SlotSize));
        }
    }

    // Another call can take the slot as soon as it is free, so the return address is on the stack by then. The slot is freed
    // even when another thread has set the lowest bit of the word.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_ExitCodeStoresThenFreesThenReturns(bool is64Bit)
    {
        var instructions = Decode(is64Bit, ReturnValue.InRegister(8));

        var exit = GetCommonExit(instructions);

        int claim = FindIndex(exit, instruction => instruction.Mnemonic == Mnemonic.Bts);
        int release = FindIndex(exit, instruction => instruction.Mnemonic == Mnemonic.Inc);
        int writeReturnAddress = FindIndex(
            exit,
            instruction => instruction.Mnemonic == Mnemonic.Mov && instruction.MemoryBase is IcedRegister.ESP or IcedRegister.RSP
                && instruction.Op0Kind == OpKind.Memory);
        int free = FindIndex(exit, instruction => instruction.Code is Code.Mov_rm32_imm32 or Code.Mov_rm64_imm32);
        AssertRestores([.. exit.Take(exit.Length - 1)], is64Bit);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(exit[claim].HasLockPrefix, Is.True);
            Assert.That(exit[claim + 1].Mnemonic, Is.EqualTo(Mnemonic.Jb));
            Assert.That(exit[claim + 1].NearBranchTarget, Is.EqualTo(exit[release + 1].IP));
            Assert.That(exit[release].HasLockPrefix, Is.True);
            Assert.That(writeReturnAddress, Is.GreaterThan(release));
            Assert.That(free, Is.GreaterThan(writeReturnAddress));
            Assert.That(exit[free].Immediate32, Is.Zero);
            Assert.That(exit[^1].Mnemonic, Is.EqualTo(Mnemonic.Ret));
        }
    }

    // The function never runs the exit code before it returns. The code of a slot pushes the number of the slot in place of
    // the return address that the ret has popped.
    [TestCase(false)]
    [TestCase(true)]
    public void Emit_EitherBitness_StartsWithAJumpOverTheExitCodeToTheEntryCode(bool is64Bit)
    {
        var instructions = Decode(is64Bit, ReturnValue.InRegister(4));

        Assert.That(instructions, Has.Length.GreaterThan(CommonExitIndex));
        var pushes = Enumerable.Range(0, ReturnCaptureLayout.SlotCount).Select(slot => instructions[1 + (slot * 2)]).ToArray();
        var jumps = Enumerable.Range(0, ReturnCaptureLayout.SlotCount).Select(slot => instructions[2 + (slot * 2)]).ToArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(instructions[0].Mnemonic, Is.EqualTo(Mnemonic.Jmp));
            Assert.That(pushes.Select(push => push.Mnemonic), Has.All.EqualTo(Mnemonic.Push));
            Assert.That(
                pushes.Select(push => push.Immediate8),
                Is.EqualTo(Enumerable.Range(0, ReturnCaptureLayout.SlotCount)));
            Assert.That(
                pushes.Select(push => push.IP),
                Is.EqualTo(Enumerable.Range(0, ReturnCaptureLayout.SlotCount).Select(slot => _start.Value + 5 + ((ulong)slot * 7))));
            Assert.That(
                jumps.Select(jump => jump.NearBranchTarget),
                Has.All.EqualTo(_start.Value + CommonExitOffset));
            Assert.That(GetCommonExit(instructions)[^1].Mnemonic, Is.EqualTo(Mnemonic.Ret));
            Assert.That(GetEntryCode(instructions)[0].Mnemonic, Is.EqualTo(is64Bit ? Mnemonic.Pushfq : Mnemonic.Pushfd));
        }
    }

    // The addresses of the later code aren't known yet when the first jumps are written. The record can be on either side of
    // the code. Both are often far above 4 GB in a 64-bit process.
    [TestCase(0x8000UL, 0xF000UL)]
    [TestCase(0x7FF6_1234_0123UL, 0x7FF6_1234_F000UL)]
    [TestCase(0x7FF6_1234_0123UL, 0x7FF6_1233_0000UL)]
    [TestCase(0x7FF6_1234_0123UL, 0x7FF5_9234_1000UL)]
    public void Emit_X64_ReachesTheRecordAndItsOwnCodeFromAnyAddress(ulong start, ulong record)
    {
        var expected = Decode(is64Bit: true, ReturnValue.InRegister(4));

        var instructions = Decode(is64Bit: true, new(start), new(record), ReturnValue.InRegister(4));

        ulong shift = start - _start.Value;
        ulong[] addresses =
        [
            .. instructions
                .Where(instruction => instruction.IsIPRelativeMemoryOperand)
                .Select(instruction => instruction.IPRelativeMemoryAddress)
                .Distinct()
        ];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                instructions.Select(instruction => (instruction.Code, instruction.IP)),
                Is.EqualTo(expected.Select(instruction => (instruction.Code, instruction.IP + shift))));
            Assert.That(
                instructions.Where(IcedDecoding.IsNearBranch).Select(instruction => instruction.NearBranchTarget),
                Is.EqualTo(expected.Where(IcedDecoding.IsNearBranch).Select(instruction => instruction.NearBranchTarget + shift)));
            Assert.That(addresses, Is.EquivalentTo([record, record + 16, start + 5]));
        }
    }

    // A 32-bit process with large addresses has memory above 2 GB, where an address is negative as an int.
    [Test]
    public void Emit_X86_UsesAbsoluteAddresses()
    {
        Address start = new(0xFFF0_0000);
        Address record = new(0xFFF1_0000);

        var instructions = Decode(is64Bit: false, start, record, ReturnValue.InRegister(4));

        ulong[] addresses =
        [
            .. instructions
                .Where(instruction => instruction.Code == Code.Mov_r32_imm32)
                .Select(instruction => (ulong)instruction.Immediate32)
                .Distinct()
        ];
        Assert.That(addresses, Is.EquivalentTo([record.Value, record.Value + 16, start.Value + 5]));
    }

    private static void AssertRestores(Instruction[] instructions, bool is64Bit)
    {
        var pushed = instructions
            .Where(instruction => instruction.Mnemonic == Mnemonic.Push)
            .Select(instruction => instruction.Op0Register)
            .ToArray();
        var popped = instructions
            .Where(instruction => instruction.Mnemonic == Mnemonic.Pop)
            .Select(instruction => instruction.Op0Register);
        ulong[] starts = [.. instructions.Select(instruction => instruction.IP)];
        var targets = instructions.Where(IcedDecoding.IsNearBranch).Select(instruction => instruction.NearBranchTarget).Distinct();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(instructions[0].Mnemonic, Is.EqualTo(is64Bit ? Mnemonic.Pushfq : Mnemonic.Pushfd));
            Assert.That(instructions[^1].Mnemonic, Is.EqualTo(is64Bit ? Mnemonic.Popfq : Mnemonic.Popfd));
            Assert.That(popped, Is.EqualTo(Enumerable.Reverse(pushed)));
            Assert.That(IcedDecoding.GetChangedRegisters(instructions, is64Bit), Is.SubsetOf(pushed));
            Assert.That(targets, Is.SubsetOf(starts));
        }
    }

    private static Instruction[] Decode(bool is64Bit, ReturnValue value)
    {
        return Decode(is64Bit, _start, _record, value);
    }

    private static Instruction[] Decode(bool is64Bit, Address start, Address record, ReturnValue value)
    {
        CodeWriter writer = new(start);
        new ReturnCaptureBody(ReturnCaptureLayout.Create(value, is64Bit).Unwrap()).Emit(writer, record, is64Bit);
        return IcedDecoding.DecodeBody(writer.ToArray(), start.Value, is64Bit);
    }

    private static int FindIndex(Instruction[] instructions, Predicate<Instruction> match)
    {
        int index = Array.FindIndex(instructions, match);
        Assert.That(index, Is.Not.Negative, "An instruction is missing.");
        return index;
    }

    // Returns the code that every slot jumps to, up to the entry code.
    private static Instruction[] GetCommonExit(Instruction[] instructions)
    {
        ulong entry = instructions[0].NearBranchTarget;
        return
        [
            .. instructions.Skip(CommonExitIndex).TakeWhile(instruction => instruction.IP != entry)
        ];
    }

    private static Instruction[] GetEntryCode(Instruction[] instructions)
    {
        ulong entry = instructions[0].NearBranchTarget;
        return [.. instructions.SkipWhile(instruction => instruction.IP != entry)];
    }

    // Formats the instructions of the exit code that write the return value to the record, which is at rdx.
    private static string[] GetStores(bool is64Bit, ReturnValue value)
    {
        NasmFormatter formatter = new();
        return
        [
            .. GetCommonExit(Decode(is64Bit, value))
                .Where(instruction => instruction.Op0Kind == OpKind.Memory
                    && instruction.MemoryBase is IcedRegister.EDX or IcedRegister.RDX
                    && instruction.MemoryDisplacement32 >= RecordCode.ValuesOffset)
                .Select(instruction =>
                {
                    StringOutput output = new();
                    formatter.Format(instruction, output);
                    return output.ToStringAndReset();
                })
        ];
    }
}
