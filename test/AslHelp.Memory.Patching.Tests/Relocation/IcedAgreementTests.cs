using AslHelp.Memory.Patching.Relocation;
using AslHelp.Memory.Patching.Relocation.Errors;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Instruction = Iced.Intel.Instruction;

namespace AslHelp.Memory.Patching.Tests.Relocation;

[TestFixture]
public class IcedAgreementTests
{
    private const ulong NewAddress = 0x7000;
    private const ulong OldAddress = 0x1000;
    private const int RunLength = 6;

    // The escapes of the opcode maps, including the maps the decoder fails for.
    private static readonly byte[][] _escapes =
    [
        [],
        [0x0F],
        [0x0F, 0x0F],
        [0x0F, 0x38],
        [0x0F, 0x3A],
        [0x62, 0xF1, 0x7C, 0x48],
        [0x62, 0xF1, 0xFD, 0x48],
        [0x62, 0xF2, 0x7D, 0x48],
        [0x62, 0xF3, 0x7D, 0x48],
        [0x62, 0xF4, 0x7C, 0x08],
        [0x62, 0xF5, 0x7C, 0x48],
        [0x62, 0xF6, 0x7D, 0x48],
        [0x8F, 0xE8, 0x78],
        [0x8F, 0xE9, 0x78],
        [0x8F, 0xEA, 0x78],
        [0xC4, 0xE1, 0x79],
        [0xC4, 0xE2, 0x79],
        [0xC4, 0xE3, 0x79],
        [0xC4, 0xE3, 0xF9],
        [0xC5, 0xF8],
        [0xC5, 0xF9],
        [0xD5, 0x00],
        [0xD5, 0x88],
    ];

    // Whether an encoding is valid can depend on the bytes after its operands.
    private static readonly byte[][] _fillers =
    [
        [0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11],
        [0xC0, 0xC0, 0xC0, 0xC0, 0xC0, 0xC0, 0xC0, 0xC0],
    ];

    // Register, disp8, disp32, SIB, SIB without a base and the relative or absolute form.
    private static readonly byte[][] _operands =
    [
        [0xC0],
        [0xC8],
        [0x00],
        [0x05, 0x78, 0x56, 0x34, 0x12],
        [0x45, 0x08],
        [0x80, 0x78, 0x56, 0x34, 0x12],
        [0x04, 0x24],
        [0x44, 0x24, 0x08],
        [0x04, 0x25, 0x78, 0x56, 0x34, 0x12],
        [0x44, 0x25, 0x08],
        [0x84, 0x25, 0x78, 0x56, 0x34, 0x12],
        [0x06, 0x34, 0x12],
        [0x15, 0x78, 0x56, 0x34, 0x12],
        [0x25, 0x78, 0x56, 0x34, 0x12],
        [0x38],
        [0xD0],
        [0xE0],
        [0xF8],
    ];

    private static readonly byte[][] _prefixes =
    [
        [],
        [0x2E],
        [0x41],
        [0x48],
        [0x48, 0x48],
        [0x48, 0x66],
        [0x64],
        [0x65],
        [0x66],
        [0x66, 0x48],
        [0x66, 0x67],
        [0x67],
        [0xF0],
        [0xF2],
        [0xF3],
        [0xF3, 0x66],
    ];

    // Every encoding the decoder accepts has the length and the relative operand Iced decodes for it.
    [TestCase(true)]
    [TestCase(false)]
    public void TryDecode_EveryAcceptedEncoding_AgreesWithIced(bool is64Bit)
    {
        AssertAgreesWithIced(GetEncodings(is64Bit), is64Bit);
    }

    // The length of a memory operand depends on every bit of the ModRM and SIB bytes and on the address size.
    [TestCase(true)]
    [TestCase(false)]
    public void TryDecode_EveryModRmAndSib_AgreesWithIced(bool is64Bit)
    {
        AssertAgreesWithIced(GetMemoryOperandEncodings(), is64Bit);
    }

    // Random bytes reach the VEX and EVEX payloads and the prefix orders that the generated set doesn't have.
    [TestCase(true)]
    [TestCase(false)]
    public void TryDecode_RandomBytes_AgreesWithIced(bool is64Bit)
    {
        AssertAgreesWithIced(GetRandomEncodings(), is64Bit);
    }

    // An instruction only decodes when its last byte is there. The bytes after it don't change the result.
    [TestCase(true)]
    [TestCase(false)]
    public void TryDecode_EveryCutOff_IsRefusedUpToTheLastByte(bool is64Bit)
    {
        List<string> mismatches = [];
        foreach (byte[] code in GetRandomEncodings())
        {
            if (!InstructionDecoder.TryDecode(code, is64Bit, out var instruction))
            {
                continue;
            }

            for (int length = 0; length <= instruction.Length; length++)
            {
                bool decoded = InstructionDecoder.TryDecode(code.AsSpan(0, length), is64Bit, out var cutOff);
                if (length == instruction.Length ? cutOff != instruction : decoded)
                {
                    mismatches.Add($"{BitConverter.ToString(code)} cut off at {length}: {cutOff}, whole {instruction}");
                }
            }
        }

        Assert.That(mismatches.Take(50), Is.Empty);
    }

    // The copy of every encoding the decoder accepts does the same operation on the same target.
    [TestCase(true)]
    [TestCase(false)]
    public void Relocate_EveryAcceptedEncoding_DecodesToTheSameOperationAtTheNewAddress(bool is64Bit)
    {
        List<string> mismatches = [];
        int compared = 0;

        foreach (byte[] encoding in GetEncodings(is64Bit))
        {
            if (!InstructionDecoder.TryDecode(encoding, is64Bit, out var instruction))
            {
                continue;
            }

            // Fills the rest up with nops, which are padding after a return and instructions after everything else.
            byte[] code = [.. encoding.AsSpan(0, instruction.Length), 0x90, 0x90, 0x90, 0x90];
            var original = IcedDecoding.Decode(code, OldAddress, is64Bit);
            if (original.IsInvalid)
            {
                continue;
            }

            var result = InstructionRelocator.Relocate(code, new Address(OldAddress), new Address(NewAddress), is64Bit);
            if (result.IsErr || !IsSameOperation(code, original, result.Unwrap(), 0, is64Bit))
            {
                mismatches.Add($"{BitConverter.ToString(code)}: {original}, {result}");
            }

            compared++;
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mismatches.Take(50), Is.Empty);
            Assert.That(compared, Is.GreaterThan(10_000));
        }
    }

    // Every copy in a run starts where the copy before it ends. A branch goes to the copy of its target when the target
    // is overwritten too.
    [TestCase(true)]
    [TestCase(false)]
    public void Relocate_RandomInstructions_CopiesEachOneToItsNewOffset(bool is64Bit)
    {
        List<string> mismatches = [];
        int copied = 0;
        int refused = 0;

        foreach (byte[] code in GetRandomRuns())
        {
            var result = InstructionRelocator.Relocate(code, new Address(OldAddress), new Address(NewAddress), is64Bit);
            if (result.Error is FunctionTooShortError)
            {
                continue;
            }

            bool matches;
            if (result.Error is BranchIntoInstructionError error)
            {
                refused++;
                matches = BranchesToOtherCode(code, error, is64Bit);
            }
            else
            {
                copied++;
                matches = IsSameRun(code, result.Unwrap(), is64Bit);
            }

            if (!matches)
            {
                mismatches.Add($"{BitConverter.ToString(code)}: {result}");
            }
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mismatches.Take(50), Is.Empty);
            Assert.That(copied, Is.GreaterThan(1_000));
            Assert.That(refused, Is.GreaterThan(1_000));
        }
    }

    private static void AssertAgreesWithIced(IEnumerable<byte[]> encodings, bool is64Bit)
    {
        List<string> mismatches = [];
        int compared = 0;

        foreach (byte[] code in encodings)
        {
            if (!InstructionDecoder.TryDecode(code, is64Bit, out var instruction))
            {
                continue;
            }

            var expected = IcedDecoding.Decode(code, OldAddress, is64Bit);
            if (expected.IsInvalid)
            {
                // The CPU faults on it, so the length never matters.
                continue;
            }

            bool isRelativeOperand = instruction.OperandSize != 0 && !instruction.IsRelativeBranch;
            if (instruction.Length != expected.Length
                || isRelativeOperand != expected.IsIPRelativeMemoryOperand
                || instruction.IsRelativeBranch != IcedDecoding.IsNearBranch(expected))
            {
                mismatches.Add($"{BitConverter.ToString(code)}: {instruction}, Iced {expected.Length} {expected}");
            }

            compared++;
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mismatches.Take(50), Is.Empty);
            Assert.That(compared, Is.GreaterThan(10_000));
        }
    }

    private static IEnumerable<byte[]> GetEncodings(bool is64Bit)
    {
        foreach (byte[] prefix in _prefixes)
        {
            // The REX prefixes are instructions of their own in 32-bit code.
            if (!is64Bit && prefix is [.., >= 0x40 and <= 0x4F])
            {
                continue;
            }

            foreach (byte[] escape in _escapes)
            {
                for (int opcode = 0; opcode <= 0xFF; opcode++)
                {
                    foreach (byte[] operand in _operands)
                    {
                        foreach (byte[] filler in _fillers)
                        {
                            yield return [.. prefix, .. escape, (byte)opcode, .. operand, .. filler];
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<byte[]> GetMemoryOperandEncodings()
    {
        // mov, add with a 4-byte immediate, vmovups and vpalignr
        byte[][] opcodes = [[0x8B], [0x67, 0x8B], [0x81], [0x67, 0x81], [0xC5, 0xF8, 0x10], [0x67, 0xC4, 0xE3, 0x79, 0x0F]];
        foreach (byte[] opcode in opcodes)
        {
            for (int operand = 0; operand <= 0xFFFF; operand++)
            {
                yield return [.. opcode, (byte)(operand & 0xFF), (byte)(operand >> 8), 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11];
            }
        }
    }

    // The seed is fixed, so the bytes are the same every time the tests run.
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "The test needs the same bytes on each run.")]
    private static IEnumerable<byte[]> GetRandomEncodings()
    {
        byte[][] starts = [[], [0x0F], [0x62], [0xC4], [0xC5], [0x66], [0x67], [0xF3, 0x0F], [0x67, 0x62]];
        var random = new Random(1);
        for (int i = 0; i < 100_000; i++)
        {
            byte[] rest = new byte[16];
            random.NextBytes(rest);

            yield return [.. starts[i % starts.Length], .. rest];
        }
    }

    // The branches have short distances, so many of their targets are displaced too.
    [SuppressMessage("Security", "CA5394:Do not use insecure randomness", Justification = "The test needs the same bytes on each run.")]
    private static IEnumerable<byte[]> GetRandomRuns()
    {
        byte[][] others =
        [
            [0x90],                                     // nop
            [0x55],                                     // push rbp
            [0x33, 0xC0],                               // xor eax, eax
            [0x83, 0xEC, 0x20],                         // sub esp, 0x20
            [0x8B, 0x05, 0x10, 0x00, 0x00, 0x00],       // mov eax, [rip+0x10]
            [0x83, 0x3D, 0x10, 0x00, 0x00, 0x00, 0x20], // cmp dword [rip+0x10], 0x20
            [0xF0, 0x0F, 0xB1, 0x0A],                   // lock cmpxchg [rdx], ecx
            [0x48, 0xC7, 0xC0, 0x01, 0x00, 0x00, 0x00], // mov rax, 1
            [0xC3],                                     // ret
        ];
        byte[][] branches = [[0x74], [0x2E, 0x74], [0x7F], [0xE0], [0xE2], [0xE3], [0x67, 0xE3], [0xEB]];

        var random = new Random(1);
        for (int i = 0; i < 20_000; i++)
        {
            List<byte> code = [];
            for (int j = 0; j < RunLength; j++)
            {
                if (random.Next(2) == 0)
                {
                    code.AddRange(others[random.Next(others.Length)]);
                }
                else
                {
                    code.AddRange(branches[random.Next(branches.Length)]);
                    code.Add(unchecked((byte)random.Next(-8, 9)));
                }
            }

            yield return [.. code];
        }
    }

    private static bool BranchesToOtherCode(byte[] code, BranchIntoInstructionError error, bool is64Bit)
    {
        var originals = IcedDecoding.DecodeAll(code, OldAddress, is64Bit, RunLength);
        var branch = originals.Single(original => original.IP == error.Branch.Value);
        ulong target = error.Target.Value;

        return IcedDecoding.IsNearBranch(branch)
            && branch.NearBranchTarget == target
            && IsOverwritten(target)
            && DecodeTail(code, OldAddress, target, originals.Last(original => original.IP <= target), is64Bit) is null;
    }

    // Leaves out the bytes after the first 5, because they keep their original code.
    private static bool IsOverwritten(ulong address)
    {
        return address is >= OldAddress and < OldAddress + InstructionRelocator.JumpLength;
    }

    // Returns the instructions from an address inside an instruction up to its end, or null when they don't end there or
    // don't refer to the same target.
    private static List<Instruction>? DecodeTail(byte[] code, ulong codeAddress, ulong address, Instruction instruction, bool is64Bit)
    {
        List<Instruction> tail = [];
        while (address < instruction.NextIP)
        {
            var next = IcedDecoding.Decode([.. code.AsSpan((int)(address - codeAddress))], address, is64Bit);
            ulong? target = next.NextIP == instruction.NextIP ? GetRelativeTarget(instruction) : null;
            if (next.IsInvalid || next.NextIP > instruction.NextIP || GetRelativeTarget(next) != target)
            {
                return null;
            }

            tail.Add(next);
            address = next.NextIP;
        }

        return tail;
    }

    private static ulong? GetRelativeTarget(Instruction instruction)
    {
        if (IcedDecoding.IsNearBranch(instruction))
        {
            return instruction.NearBranchTarget;
        }

        return instruction.IsIPRelativeMemoryOperand ? instruction.IPRelativeMemoryAddress : null;
    }

    private static bool IsSameRun(byte[] code, RelocatedCode relocated, bool is64Bit)
    {
        var originals = IcedDecoding.DecodeAll(code, OldAddress, is64Bit, relocated.Instructions.Length);
        int newOffset = 0;

        for (int i = 0; i < originals.Length; i++)
        {
            var original = originals[i];
            var expected = new RelocatedInstruction((int)(original.IP - OldAddress), newOffset);
            if (relocated.Instructions[i] != expected || !IsSameOperation(code, original, relocated, i, is64Bit))
            {
                return false;
            }

            // A near jmp has 5 bytes and a near jcc 6. A loop grows by 7.
            newOffset += original switch
            {
                { IsJmpShort: true } => 5,
                { IsJccShort: true } => 6,
                _ => IcedDecoding.IsNearBranch(original) ? original.Length + 7 : original.Length,
            };
        }

        return relocated.Code.Length == newOffset && originals[^1].NextIP == OldAddress + (ulong)relocated.DisplacedLength;
    }

    private static bool IsSameOperation(byte[] code, Instruction original, RelocatedCode relocated, int index, bool is64Bit)
    {
        var (oldOffset, newOffset) = relocated.Instructions[index];
        var copy = IcedDecoding.DecodeAll([.. relocated.Code.AsSpan(newOffset)], NewAddress + (ulong)newOffset, is64Bit, 3);
        if (copy[0].Mnemonic != original.Mnemonic)
        {
            return false;
        }

        if (original.IsIPRelativeMemoryOperand)
        {
            return copy[0].IPRelativeMemoryAddress == original.IPRelativeMemoryAddress;
        }

        if (!IcedDecoding.IsNearBranch(original))
        {
            return relocated.Code.AsSpan(newOffset, original.Length).SequenceEqual(code.AsSpan(oldOffset, original.Length));
        }

        if (!original.IsLoop && !original.IsLoopcc && !original.IsJcxShort)
        {
            return IsSameTarget(code, original.NearBranchTarget, copy[0].NearBranchTarget, relocated, is64Bit);
        }

        // The short form jumps onto the near jump. Otherwise the short jump in between skips the near jump.
        return copy[0].NearBranchTarget == copy[2].IP
            && copy[1].NearBranchTarget == copy[2].NextIP
            && copy[1].IsJmpShortOrNear
            && copy[2].IsJmpShortOrNear
            && IsSameTarget(code, original.NearBranchTarget, copy[2].NearBranchTarget, relocated, is64Bit);
    }

    // Checks that the code at the target of a copied branch does the same as the code at the original target.
    private static bool IsSameTarget(byte[] code, ulong oldTarget, ulong newTarget, RelocatedCode relocated, bool is64Bit)
    {
        if (!IsOverwritten(oldTarget))
        {
            return newTarget == oldTarget;
        }

        var originals = IcedDecoding.DecodeAll(code, OldAddress, is64Bit, relocated.Instructions.Length);
        int index = Array.FindLastIndex(originals, original => original.IP <= oldTarget);
        int newOffset = relocated.Instructions[index].NewOffset;
        var copy = IcedDecoding.Decode([.. relocated.Code.AsSpan(newOffset)], NewAddress + (ulong)newOffset, is64Bit);
        if (newTarget < copy.IP || newTarget >= copy.NextIP)
        {
            return false;
        }

        var oldTail = DecodeTail(code, OldAddress, oldTarget, originals[index], is64Bit);
        var newTail = DecodeTail(relocated.Code, NewAddress, newTarget, copy, is64Bit);

        return oldTail is not null && newTail is not null && oldTail.Select(Describe).SequenceEqual(newTail.Select(Describe));
    }

    // Leaves out the target of a branch, because a branch into the overwritten bytes has another one in the copy.
    private static string Describe(Instruction instruction)
    {
        return IcedDecoding.IsNearBranch(instruction) ? instruction.Mnemonic.ToString() : instruction.ToString();
    }
}
