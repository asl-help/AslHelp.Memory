using AslHelp.Memory.Patching.Errors;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Copies the instructions at a function entry to another address.
/// </summary>
internal static class InstructionRelocator
{
    /// <summary>
    ///     The length of a <c>jmp rel32</c>, which is the number of bytes a copy has to make room for.
    /// </summary>
    public const int JumpLength = 5;

    /// <summary>
    ///     The highest number of bytes a copy replaces, when the longest instruction starts at the last byte of the jump.
    /// </summary>
    public const int MaxDisplacedLength = JumpLength - 1 + InstructionDecoder.MaxInstructionLength;

    private const int DisplacementSize = 4;

    /// <summary>
    ///     Copies the instructions that cover the first <see cref="JumpLength"/> bytes of a function.
    /// </summary>
    /// <param name="code">The bytes at the entry of the function, which can go on after the copied instructions.</param>
    /// <param name="oldAddress">The address of the function.</param>
    /// <param name="newAddress">The address the copy will run at.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    /// <returns>
    ///     The copy, or one of <see cref="UndecodableInstructionError"/>, <see cref="BranchIntoInstructionError"/>,
    ///     <see cref="TargetOutOfReachError"/> and <see cref="FunctionTooShortError"/>.
    /// </returns>
    public static Result<RelocatedCode> Relocate(ReadOnlySpan<byte> code, Address oldAddress, Address newAddress, bool is64Bit)
    {
        if (!DecodeDisplaced(code, oldAddress, is64Bit).TryUnwrap(out var instructions, out var error))
        {
            return error;
        }

        var offsets = new RelocatedInstruction[instructions.Count];
        int length = 0;
        int newLength = 0;
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = new(length, newLength);
            length += instructions[i].Length;
            newLength += GetNewLength(instructions[i]);
        }

        byte[] copy = new byte[newLength];
        List<RelocatedInstruction> branchedInstructions = [];
        bool containsCall = instructions.Exists(instruction => instruction.Kind is InstructionKind.Call);
        for (int i = 0; i < offsets.Length; i++)
        {
            var instruction = instructions[i];
            var (oldOffset, newOffset) = offsets[i];
            var source = code.Slice(oldOffset, instruction.Length);
            var destination = copy.AsSpan(newOffset, GetNewLength(instruction));

            if (instruction.OperandSize == 0)
            {
                source.CopyTo(destination);
                continue;
            }

            long targetOffset = oldOffset + instruction.Length + instruction.ReadDisplacement(source);
            var target = oldAddress + targetOffset;

            // Leaves out a call to the entry, because a function that calls itself has to run the jump there again.
            bool callsEntry = instruction.Kind is InstructionKind.Call && targetOffset == 0;

            // Sends a branch into the overwritten bytes to the copy of them.
            if (instruction.IsRelativeBranch && targetOffset >= 0 && targetOffset < JumpLength && !callsEntry)
            {
                int index = Array.FindLastIndex(offsets, offset => offset.OldOffset <= targetOffset);
                var container = instructions[index];
                int skippedLength = (int)targetOffset - offsets[index].OldOffset;
                if (!TryDecodeTail(
                    code[offsets[index].OldOffset..],
                    container,
                    skippedLength,
                    is64Bit,
                    out var tailOffsets,
                    out bool tailContainsCall))
                {
                    return new BranchIntoInstructionError(oldAddress + oldOffset, target);
                }

                foreach (int tailOffset in tailOffsets)
                {
                    branchedInstructions.Add(new(
                        offsets[index].OldOffset + tailOffset,
                        offsets[index].NewOffset + GetNewSkippedLength(container, tailOffset)));
                }

                containsCall |= tailContainsCall;
                target = newAddress + offsets[index].NewOffset + GetNewSkippedLength(container, skippedLength);
            }

            long distance = target - (newAddress + newOffset + destination.Length);
            int displacement = unchecked((int)distance);

            // Only fails in 64-bit code, because addresses wrap at 4 GB in 32-bit code and every target is in reach there.
            if (is64Bit && distance != displacement)
            {
                return new TargetOutOfReachError(target, newAddress);
            }

            WriteRelative(source, instruction, displacement, destination);
        }

        return new RelocatedCode(copy, length, containsCall, offsets, [.. branchedInstructions]);
    }

    // Returns the instructions that cover the bytes of the jump, or fewer when the function ends in front of padding.
    private static Result<List<Instruction>> DecodeDisplaced(ReadOnlySpan<byte> code, Address address, bool is64Bit)
    {
        List<Instruction> instructions = [];
        int length = 0;
        long furthestTarget = 0;
        bool hasEnded = false;

        while (length < JumpLength && !hasEnded)
        {
            var rest = code[length..];
            if (!InstructionDecoder.TryDecode(rest, is64Bit, out var instruction))
            {
                return new UndecodableInstructionError(address + length);
            }

            instructions.Add(instruction);
            length += instruction.Length;

            // Leaves out the targets after the jump, because the bytes there keep their original code.
            long target = instruction.IsRelativeBranch ? length + instruction.ReadDisplacement(rest) : 0;
            if (target < JumpLength)
            {
                furthestTarget = Math.Max(furthestTarget, target);
            }

            // Goes on after a return or a jump when an earlier branch jumps past it.
            hasEnded = instruction.Kind is InstructionKind.Return or InstructionKind.Jump && length > furthestTarget;
        }

        if (length < JumpLength && !IsPadding(code, length))
        {
            return new FunctionTooShortError(address, length);
        }

        return instructions;
    }

    // Matches the bytes that compilers and linkers fill the space up to the next function with.
    private static bool IsPadding(ReadOnlySpan<byte> code, int offset)
    {
        if (code.Length < JumpLength || code[offset] is not (0x00 or 0x90 or 0xCC))
        {
            return false;
        }

        for (int i = offset + 1; i < JumpLength; i++)
        {
            if (code[i] != code[offset])
            {
                return false;
            }
        }

        return true;
    }

    // Decodes the bytes after the skipped ones up to the end of the instruction. Fails when they do something else in the
    // copy, which has other bytes in place of the relative operand.
    private static bool TryDecodeTail(
        ReadOnlySpan<byte> code,
        Instruction instruction,
        int skippedLength,
        bool is64Bit,
        out List<int> offsets,
        out bool containsCall)
    {
        offsets = [];
        containsCall = false;

        int offset = skippedLength;
        while (offset < instruction.Length)
        {
            if (!InstructionDecoder.TryDecode(code[offset..instruction.Length], is64Bit, out var tail))
            {
                return false;
            }

            // Only the last one can end with the same relative operand.
            int operandSize = offset + tail.Length == instruction.Length ? instruction.OperandSize : 0;
            if (tail.OperandSize != operandSize || (operandSize != 0 && offset + tail.OperandOffset != instruction.OperandOffset))
            {
                return false;
            }

            offsets.Add(offset);
            containsCall |= tail.Kind is InstructionKind.Call;
            offset += tail.Length;
        }

        return true;
    }

    // Returns how many bytes a branch past the first bytes of an instruction skips in the copy.
    private static int GetNewSkippedLength(Instruction instruction, int skippedLength)
    {
        return instruction.OperandSize == 1 ? Math.Min(skippedLength, GetKeptPrefixLength(instruction)) : skippedLength;
    }

    private static int GetNewLength(Instruction instruction)
    {
        // Grows short branches, the only instructions with a 1-byte operand.
        return instruction.OperandSize == 1
            ? GetKeptPrefixLength(instruction) + GetNearOpcode(instruction).Length + DisplacementSize
            : instruction.Length;
    }

    // Keeps the prefixes of a loop instruction, because one of them selects the counter. The ones of a jmp or jcc don't
    // change its condition or its target.
    private static int GetKeptPrefixLength(Instruction instruction)
    {
        return instruction.Kind is InstructionKind.Loop ? instruction.OperandOffset - 1 : 0;
    }

    private static byte[] GetNearOpcode(Instruction instruction)
    {
        return instruction.Kind switch
        {
            InstructionKind.ConditionalJump => [0x0F, (byte)(0x80 | (instruction.Opcode & 0x0F))],

            // Jumps 2 bytes ahead onto a near jmp when the condition is met, because loop instructions don't have a
            // near form. Otherwise the short jmp in between skips the near jmp.
            InstructionKind.Loop => [instruction.Opcode, 0x02, 0xEB, JumpLength, 0xE9],
            _ => [0xE9],
        };
    }

    private static void WriteRelative(ReadOnlySpan<byte> source, Instruction instruction, int displacement, Span<byte> destination)
    {
        int operandOffset = instruction.OperandOffset;
        if (instruction.OperandSize == 1)
        {
            int prefixLength = GetKeptPrefixLength(instruction);
            source[..prefixLength].CopyTo(destination);
            GetNearOpcode(instruction).CopyTo(destination[prefixLength..]);
            operandOffset = destination.Length - DisplacementSize;
        }
        else
        {
            source.CopyTo(destination);
        }

        BinaryPrimitives.WriteInt32LittleEndian(destination[operandOffset..], displacement);
    }
}
