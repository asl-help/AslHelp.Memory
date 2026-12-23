using AslHelp.Memory.Patching.Relocation;
using AslHelp.Memory.Patching.Relocation.Errors;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests.Relocation;

[TestFixture]
public class InstructionRelocatorTests
{
    private static readonly Address _newAddress = new(0x2000);
    private static readonly Address _oldAddress = new(0x1000);

    // A memory operand that counts from the end of the instruction still refers to the same address in the copy.
    [Test]
    public void Relocate_RipRelativeOperand_KeepsItsTarget()
    {
        // mov rax, [rip+0x10]
        var relocated = Relocate([0x48, 0x8B, 0x05, 0x10, 0x00, 0x00, 0x00]);
        var copy = IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(copy.IPRelativeMemoryAddress, Is.EqualTo(0x1017));
            Assert.That(copy.Length, Is.EqualTo(7));
        }
    }

    // The displacement counts from the end of the instruction, so an immediate behind it is part of the distance.
    [Test]
    public void Relocate_RipRelativeOperandBeforeAnImmediate_KeepsItsTarget()
    {
        // cmp dword [rip+0x10], 0x20
        var relocated = Relocate([0x83, 0x3D, 0x10, 0x00, 0x00, 0x00, 0x20]);

        Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).IPRelativeMemoryAddress, Is.EqualTo(0x1017));
    }

    // Instructions that don't depend on their address are copied as they are. The copy ends with the instruction
    // that reaches 5 bytes.
    [Test]
    public void Relocate_PlainInstructions_CopiesThemUnchanged()
    {
        // mov [rsp+8], rbx; mov [rsp+16], rbp
        var relocated = Relocate([0x48, 0x89, 0x5C, 0x24, 0x08, 0x48, 0x89, 0x6C, 0x24, 0x10]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(relocated.Code, Is.EqualTo([0x48, 0x89, 0x5C, 0x24, 0x08]));
            Assert.That(relocated.DisplacedLength, Is.EqualTo(5));
            Assert.That(relocated.ContainsCall, Is.False);
            Assert.That(relocated.Instructions, Is.EqualTo([new RelocatedInstruction(0, 0)]));
        }
    }

    // An instruction that starts before offset 5 is copied whole.
    [TestCase(new byte[] { 0x55, 0x48, 0x83, 0xEC, 0x20, 0x90 }, true, 5)]
    [TestCase(new byte[] { 0x55, 0x8B, 0xEC, 0x83, 0xEC, 0x1C }, false, 6)]
    public void Relocate_InstructionsStraddlingFiveBytes_StopsAtTheNextBoundary(byte[] code, bool is64Bit, int expected)
    {
        Assert.That(Relocate(code, is64Bit).DisplacedLength, Is.EqualTo(expected));
    }

    // A relative call reaches the same function from the copy and is reported, because it leaves an address of the copy on
    // the stack.
    [TestCase(true)]
    [TestCase(false)]
    public void Relocate_CallRel32_KeepsItsTargetAndFlagsTheCall(bool is64Bit)
    {
        var relocated = Relocate([0xE8, 0x10, 0x00, 0x00, 0x00], is64Bit);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(relocated.Code, Has.Length.EqualTo(5));
            Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit).NearBranchTarget, Is.EqualTo(0x1015));
            Assert.That(relocated.ContainsCall, Is.True);
        }
    }

    // A call through a relative pointer is a call and still reads the same pointer.
    [Test]
    public void Relocate_IndirectCallThroughRip_FlagsTheCall()
    {
        var relocated = Relocate([0xFF, 0x15, 0x10, 0x00, 0x00, 0x00]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(relocated.ContainsCall, Is.True);
            Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).IPRelativeMemoryAddress, Is.EqualTo(0x1016));
        }
    }

    // A jump through a relative pointer ends the function's straight path and still reads the same pointer.
    [Test]
    public void Relocate_IndirectJumpThroughRip_KeepsItsPointer()
    {
        var relocated = Relocate([0xFF, 0x25, 0x10, 0x00, 0x00, 0x00]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(relocated.ContainsCall, Is.False);
            Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).IPRelativeMemoryAddress, Is.EqualTo(0x1016));
        }
    }

    // A short jump grows to the near form, because 8 bits don't reach the target from the copy.
    [Test]
    public void Relocate_ShortJump_GrowsToNearJump()
    {
        // The target is 0x1012 and the copy ends at 0x2005.
        Assert.That(Relocate([0xEB, 0x10, 0xCC, 0xCC, 0xCC]).Code, Is.EqualTo([0xE9, 0x0D, 0xF0, 0xFF, 0xFF]));
    }

    // A short conditional jump keeps its condition in the near form.
    [Test]
    public void Relocate_ShortConditionalJump_GrowsToNearForm()
    {
        // je 0x1012, followed by nops
        Assert.That(
            Relocate([0x74, 0x10, 0x90, 0x90, 0x90]).Code,
            Is.EqualTo([0x0F, 0x84, 0x0C, 0xF0, 0xFF, 0xFF, 0x90, 0x90, 0x90]));
    }

    // A near conditional jump keeps its length and gets a new displacement.
    [Test]
    public void Relocate_NearConditionalJump_KeepsItsTarget()
    {
        // jne 0x1016
        Assert.That(Relocate([0x0F, 0x85, 0x10, 0x00, 0x00, 0x00]).Code, Is.EqualTo([0x0F, 0x85, 0x10, 0xF0, 0xFF, 0xFF]));
    }

    // The copy of LOOP jumps over a short jmp onto a near jmp to the target, because LOOP doesn't have a near form.
    [Test]
    public void Relocate_Loop_RewritesToShortFormOverNearJump()
    {
        // The target is 0x1012 and the near jump ends at 0x2009.
        Assert.That(
            Relocate([0xE2, 0x10, 0x90, 0x90, 0x90]).Code,
            Is.EqualTo([0xE2, 0x02, 0xEB, 0x05, 0xE9, 0x09, 0xF0, 0xFF, 0xFF, 0x90, 0x90, 0x90]));
    }

    // JRCXZ is rewritten like LOOP. The prefix that turns it into JECXZ stays in front of it.
    [Test]
    public void Relocate_Jrcxz_RewritesLikeLoop()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                Relocate([0xE3, 0x10, 0x90, 0x90, 0x90]).Code,
                Is.EqualTo([0xE3, 0x02, 0xEB, 0x05, 0xE9, 0x09, 0xF0, 0xFF, 0xFF, 0x90, 0x90, 0x90]));
            Assert.That(
                Relocate([0x67, 0xE3, 0x10, 0x90, 0x90]).Code,
                Is.EqualTo([0x67, 0xE3, 0x02, 0xEB, 0x05, 0xE9, 0x09, 0xF0, 0xFF, 0xFF, 0x90, 0x90]));
        }
    }

    // The original bytes are overwritten, so a branch into them has to go to the matching instruction of the copy.
    [Test]
    public void Relocate_BranchIntoDisplacedBytes_TargetsTheMatchingCopy()
    {
        // je +1; nop; nop; nop
        var forward = Relocate([0x74, 0x01, 0x90, 0x90, 0x90]);

        // nop; nop; nop; jne -5
        var backward = Relocate([0x90, 0x90, 0x90, 0x75, 0xFB]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(IcedDecoding.Decode(forward.Code, _newAddress.Value, is64Bit: true).NearBranchTarget, Is.EqualTo(0x2007));
            Assert.That(IcedDecoding.DecodeAll(backward.Code, _newAddress.Value, is64Bit: true, 4)[3].NearBranchTarget, Is.EqualTo(0x2000));
        }
    }

    // The first byte after the displaced ones still has its original code, so a branch to it leaves the copy.
    [Test]
    public void Relocate_BranchToTheEndOfTheDisplacedBytes_TargetsTheOriginal()
    {
        // je +3; nop; nop; nop
        var relocated = Relocate([0x74, 0x03, 0x90, 0x90, 0x90]);

        Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).NearBranchTarget, Is.EqualTo(0x1005));
    }

    // The jump only overwrites the first 5 bytes, so the rest of the last displaced instruction keeps its original code.
    [Test]
    public void Relocate_BranchBehindTheFirstFiveBytes_TargetsTheOriginal()
    {
        // je +4; mov rax, 1
        var relocated = Relocate([0x74, 0x04, 0x48, 0xC7, 0xC0, 0x01, 0x00, 0x00, 0x00]);

        Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).NearBranchTarget, Is.EqualTo(0x1006));
    }

    // A branch can skip the first bytes of an instruction, such as a prefix. The copy does the same from the target on.
    [TestCase(new byte[] { 0x74, 0x01, 0x48, 0x83, 0xC0, 0x01 })]                   // add rax, 1
    [TestCase(new byte[] { 0x74, 0x01, 0xF0, 0x0F, 0xB1, 0x0A })]                   // lock cmpxchg [rdx], ecx
    [TestCase(new byte[] { 0x74, 0x01, 0x48, 0x8B, 0x05, 0x10, 0x00, 0x00, 0x00 })] // mov rax, [rip+0x10]
    [TestCase(new byte[] { 0x74, 0x01, 0x67, 0xE3, 0x10 })]                         // jecxz +0x10
    public void Relocate_BranchIntoTheMiddleOfAnInstruction_TargetsTheSameByteOfTheCopy(byte[] code)
    {
        var relocated = Relocate(code);

        Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).NearBranchTarget, Is.EqualTo(0x2007));
    }

    // The bytes from the target on can be several instructions, as long as the last one ends with the copied one.
    [Test]
    public void Relocate_BranchToSeveralInstructionsInsideAnInstruction_TargetsTheSameByteOfTheCopy()
    {
        // je +2; mov rax, 1, where the target is rol byte [rcx], 0; add [rax], al
        var relocated = Relocate([0x74, 0x02, 0x48, 0xC7, 0xC0, 0x01, 0x00, 0x00, 0x00]);

        Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).NearBranchTarget, Is.EqualTo(0x2008));
    }

    // The near form of a branch drops the prefixes, so a branch past them goes to its start.
    [Test]
    public void Relocate_BranchPastADroppedPrefix_TargetsTheStartOfTheCopy()
    {
        // je +1; je +0x10 with a cs prefix
        var relocated = Relocate([0x74, 0x01, 0x2E, 0x74, 0x10]);

        Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).NearBranchTarget, Is.EqualTo(0x2006));
    }

    // The bytes inside an instruction can be a call of their own, which pushes a return address too.
    [TestCase(new byte[] { 0x74, 0x02, 0x66, 0xB8, 0xFF, 0xD0 })]       // call rax in mov ax, 0xD0FF
    [TestCase(new byte[] { 0x74, 0x01, 0xB8, 0xFF, 0xD0, 0x90, 0x90 })] // call rax; nop; nop in mov eax, 0x9090D0FF
    public void Relocate_BranchToACallInsideAnInstruction_FlagsTheCall(byte[] code)
    {
        Assert.That(Relocate(code).ContainsCall, Is.True);
    }

    // The code at the target has to end with the instruction and use the same relative operand. Otherwise it does
    // something else in the copy.
    [TestCase(new byte[] { 0x74, 0x01, 0xB8, 0x01, 0x02, 0x03, 0x04 }, 0x1003)]             // mov eax, 0x04030201
    [TestCase(new byte[] { 0x74, 0x02, 0x48, 0x8B, 0x05, 0x10, 0x00, 0x00, 0x00 }, 0x1004)] // mov rax, [rip+0x10]
    [TestCase(new byte[] { 0x74, 0x02, 0x66, 0xB8, 0xEB, 0x10 }, 0x1004)]                   // mov ax, 0x10EB
    [TestCase(new byte[] { 0x74, 0x01, 0x74, 0x10, 0x90 }, 0x1003)]                         // je +0x10
    public void Relocate_BranchToOtherCodeInsideAnInstruction_ReturnsBranchIntoInstructionError(byte[] code, long target)
    {
        Assert.That(RelocateError(code), Is.EqualTo(new BranchIntoInstructionError(_oldAddress, new Address((ulong)target))));
    }

    // A function that calls itself goes through its entry each time, so the patch there runs for that call too. A jump to
    // the entry is a loop instead and stays in the copy.
    [Test]
    public void Relocate_CallToTheFunctionItself_KeepsTheEntryAsTheTarget()
    {
        // dec ecx / jle +5 / call to the start
        byte[] recursion = Relocate([0xFF, 0xC9, 0x7E, 0x05, 0xE8, 0xF7, 0xFF, 0xFF, 0xFF, 0xC3]).Code;

        // dec ecx / nop / jne to the start
        byte[] loop = Relocate([0xFF, 0xC9, 0x90, 0x75, 0xFB]).Code;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(IcedDecoding.DecodeAll(recursion, _newAddress.Value, is64Bit: true, 3)[2].NearBranchTarget, Is.EqualTo(_oldAddress.Value));
            Assert.That(IcedDecoding.DecodeAll(loop, _newAddress.Value, is64Bit: true, 3)[2].NearBranchTarget, Is.EqualTo(_newAddress.Value));
        }
    }

    // Each growing branch moves the instructions after it. The map has the new offset of every instruction.
    [Test]
    public void Relocate_SeveralInstructions_MapsEachOldOffsetToItsNewOne()
    {
        // loop +16; je +16; nop
        var relocated = Relocate([0xE2, 0x10, 0x74, 0x10, 0x90]);

        Assert.That(
            relocated.Instructions,
            Is.EqualTo([new RelocatedInstruction(0, 0), new RelocatedInstruction(2, 9), new RelocatedInstruction(4, 15)]));
    }

    // The target of a branch is a new offset, which includes how much every branch before the target grows.
    [Test]
    public void Relocate_BranchesOverGrowingBranches_TargetTheNewOffsets()
    {
        // je +2; je +0; nop, where both go to the nop
        var forward = Relocate([0x74, 0x02, 0x74, 0x00, 0x90]);

        // nop; loop -3; je -4, which go to the nop and to the loop
        var backward = Relocate([0x90, 0xE2, 0xFD, 0x74, 0xFC]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(forward.Code, Is.EqualTo([0x0F, 0x84, 0x06, 0x00, 0x00, 0x00, 0x0F, 0x84, 0x00, 0x00, 0x00, 0x00, 0x90]));
            Assert.That(
                backward.Code,
                Is.EqualTo([0x90, 0xE2, 0x02, 0xEB, 0x05, 0xE9, 0xF6, 0xFF, 0xFF, 0xFF, 0x0F, 0x84, 0xF1, 0xFF, 0xFF, 0xFF]));
        }
    }

    // The CPU faults on an instruction over 15 bytes, so the near form of a branch drops the prefixes that do nothing.
    [TestCase((byte)0x74)]
    [TestCase((byte)0xEB)]
    [TestCase((byte)0xE2)]
    public void Relocate_ShortBranchWithManyPrefixes_StaysWithin15Bytes(byte opcode)
    {
        byte[] code = [0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, 0x2E, opcode, 0x10];
        var original = IcedDecoding.Decode(code, _oldAddress.Value, is64Bit: true);
        var copy = IcedDecoding.DecodeAll(Relocate(code).Code, _newAddress.Value, is64Bit: true, 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(copy[0].Mnemonic, Is.EqualTo(original.Mnemonic));
            Assert.That(original.IsLoop ? copy[2].NearBranchTarget : copy[0].NearBranchTarget, Is.EqualTo(original.NearBranchTarget));
        }
    }

    // A copy more than 2 GB away can't refer to the target in 64-bit code.
    [Test]
    public void Relocate_TargetOutOfRel32Reach_ReturnsTargetOutOfReachError()
    {
        var newAddress = new Address(0x1_0000_1000);
        var result = InstructionRelocator.Relocate([0xE8, 0x00, 0x00, 0x00, 0x00], _oldAddress, newAddress, is64Bit: true);

        Assert.That(result.Error, Is.EqualTo(new TargetOutOfReachError(new Address(0x1005), newAddress)));
    }

    // The displacement is a signed 32-bit number, so it reaches 1 byte further back than ahead.
    [TestCase(-0x7FFF_FFFFL, true)]
    [TestCase(-0x8000_0000L, false)]
    [TestCase(0x8000_0000L, true)]
    [TestCase(0x8000_0001L, false)]
    public void Relocate_TargetAtTheEdgeOfRel32Reach_SucceedsUpToTheLastByte(long distance, bool succeeds)
    {
        var oldAddress = new Address(0x7FF6_0000_0000);
        var newAddress = oldAddress + distance;
        var result = InstructionRelocator.Relocate([0xE8, 0x00, 0x00, 0x00, 0x00], oldAddress, newAddress, is64Bit: true);

        Assert.That(result.IsOk, Is.EqualTo(succeeds));
        if (succeeds)
        {
            var copy = IcedDecoding.Decode(result.Unwrap().Code, newAddress.Value, is64Bit: true);
            Assert.That(copy.NearBranchTarget, Is.EqualTo(oldAddress.Value + 5));
        }
    }

    // A relative operand reaches every target in 32-bit code, because addresses wrap at 4 GB there.
    [Test]
    public void Relocate_32BitTargetAcrossTheWrap_Succeeds()
    {
        // jmp 0xFFFFFF00
        var relocated = InstructionRelocator.Relocate([0xE9, 0x0B, 0xFF, 0xFF, 0xFF], new Address(0xFFFF_FFF0), _oldAddress, is64Bit: false).Unwrap();

        Assert.That(IcedDecoding.Decode(relocated.Code, _oldAddress.Value, is64Bit: false).NearBranchTarget, Is.EqualTo(0xFFFF_FF00));
    }

    // The copy of a short function ends with the return, because the jump can overwrite the padding after it.
    [TestCase((byte)0x00)]
    [TestCase((byte)0x90)]
    [TestCase((byte)0xCC)]
    public void Relocate_ReturnBeforeFiveBytesWithPaddingAfter_StopsAtTheReturn(byte padding)
    {
        // xor eax, eax; ret
        var relocated = Relocate([0x33, 0xC0, 0xC3, padding, padding, padding]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(relocated.Code, Is.EqualTo([0x33, 0xC0, 0xC3]));
            Assert.That(relocated.DisplacedLength, Is.EqualTo(3));
        }
    }

    // The jump only overwrites the first 5 bytes, so the next function can start right after them.
    [Test]
    public void Relocate_PaddingUpToTheFifthByte_IgnoresTheBytesAfterIt()
    {
        // xor eax, eax; ret; int3; int3; push rbp
        Assert.That(Relocate([0x33, 0xC0, 0xC3, 0xCC, 0xCC, 0x55]).DisplacedLength, Is.EqualTo(3));
    }

    // Bytes after a short function that aren't the same padding byte up to offset 5 belong to something else.
    [TestCase(new byte[] { 0x33, 0xC0, 0xC3, 0x55, 0x8B, 0xEC })]
    [TestCase(new byte[] { 0x33, 0xC0, 0xC3, 0xCC, 0x90, 0x90 })]
    [TestCase(new byte[] { 0x33, 0xC0, 0xC3 })]
    public void Relocate_ReturnBeforeFiveBytesWithCodeAfter_ReturnsFunctionTooShortError(byte[] code)
    {
        Assert.That(RelocateError(code), Is.EqualTo(new FunctionTooShortError(_oldAddress, 3)));
    }

    // A return that ends at offset 5 leaves room for the jump, whatever follows it.
    [Test]
    public void Relocate_ReturnAsTheFifthByte_NeedsNoPadding()
    {
        // add rsp, 0x28; ret; push rbp
        Assert.That(Relocate([0x48, 0x83, 0xC4, 0x28, 0xC3, 0x55]).DisplacedLength, Is.EqualTo(5));
    }

    // A return doesn't end the function when an earlier branch jumps past it.
    [Test]
    public void Relocate_BranchPastAReturn_ContinuesAfterTheReturn()
    {
        // je +1; ret; xor eax, eax
        var relocated = Relocate([0x74, 0x01, 0xC3, 0x33, 0xC0]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(relocated.DisplacedLength, Is.EqualTo(5));
            Assert.That(IcedDecoding.Decode(relocated.Code, _newAddress.Value, is64Bit: true).NearBranchTarget, Is.EqualTo(0x2007));
        }
    }

    // The copy ends with an unconditional jump, because the code after it only runs through a branch.
    [TestCase(new byte[] { 0xE9, 0x10, 0x00, 0x00, 0x00, 0xCC }, 5)]
    [TestCase(new byte[] { 0xEB, 0x10, 0xCC, 0xCC, 0xCC }, 2)]
    public void Relocate_UnconditionalJumpAtEntry_EndsTheDisplacedBytes(byte[] code, int expected)
    {
        Assert.That(Relocate(code).DisplacedLength, Is.EqualTo(expected));
    }

    // Zeros without a return in front of them are instructions, not padding.
    [Test]
    public void Relocate_ZerosWithoutAReturn_CopiesThemAsInstructions()
    {
        // add [rax], al, 3 times
        Assert.That(Relocate([0x00, 0x00, 0x00, 0x00, 0x00, 0x00]).DisplacedLength, Is.EqualTo(6));
    }

    // The error has the address of the instruction that couldn't be decoded, not the one of the function.
    [TestCase(new byte[] { 0x66, 0xE8, 0x00, 0x00, 0x90 }, 0x1000)]
    [TestCase(new byte[] { 0xD5, 0x00, 0x90, 0x90, 0x90 }, 0x1000)]
    [TestCase(new byte[] { 0x90, 0x90, 0xD5, 0x00, 0x90 }, 0x1002)]
    [TestCase(new byte[] { 0x90, 0x90, 0x48, 0x8B }, 0x1002)]
    [TestCase(new byte[] { 0x90, 0x90 }, 0x1002)]
    [TestCase(new byte[] { }, 0x1000)]
    public void Relocate_UndecodableInstruction_ReturnsUndecodableInstructionError(byte[] code, long expected)
    {
        Assert.That(RelocateError(code), Is.EqualTo(new UndecodableInstructionError(new Address((ulong)expected))));
    }

    // The same operand bytes stay in 32-bit code, because they are an absolute address there.
    [Test]
    public void Relocate_32BitAbsoluteDisp32_CopiesItUnchanged()
    {
        // mov eax, [0x12345678]
        byte[] code = [0x8B, 0x05, 0x78, 0x56, 0x34, 0x12];

        Assert.That(Relocate(code, is64Bit: false).Code, Is.EqualTo(code));
    }

    private static RelocatedCode Relocate(byte[] code, bool is64Bit = true)
    {
        return InstructionRelocator.Relocate(code, _oldAddress, _newAddress, is64Bit).Unwrap();
    }

    private static ResultError? RelocateError(byte[] code)
    {
        return InstructionRelocator.Relocate(code, _oldAddress, _newAddress, is64Bit: true).Error;
    }
}
