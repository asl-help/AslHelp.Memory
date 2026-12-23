using System;

namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Decodes as much of an x86 or x64 instruction as a copy at another address needs.
/// </summary>
/// <remarks>
///     A wrong length makes the CPU run from the middle of an instruction, so the decoder fails for every encoding
///     whose length isn't certain.
/// </remarks>
internal static partial class InstructionDecoder
{
    /// <summary>
    ///     The length of the longest instruction. The CPU faults on anything longer.
    /// </summary>
    public const int MaxInstructionLength = 15;

    // The numbers of the opcode maps. VEX and EVEX prefixes have the same numbers for the ones after 0F.
    private const int PrimaryMap = 0;
    private const int SecondaryMap = 1;
    private const int Map0F38 = 2;
    private const int Map0F3A = 3;

    /// <summary>
    ///     Attempts to decode the first instruction of some code.
    /// </summary>
    /// <param name="code">The code, which can go on after the instruction.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    /// <param name="instruction">The instruction on success.</param>
    /// <returns>
    ///     <see langword="true"/> if the length of the instruction is certain; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryDecode(ReadOnlySpan<byte> code, bool is64Bit, out Instruction instruction)
    {
        instruction = default;
        if (code.Length > MaxInstructionLength)
        {
            code = code[..MaxInstructionLength];
        }

        int position = LegacyPrefix.Count(code);
        var prefixes = code[..position];

        byte rex = 0;
        if (is64Bit && position < code.Length && (code[position] & 0xF0) == 0x40)
        {
            rex = code[position];
            position++;
        }

        var mode = DecodingMode.Create(prefixes, rex, is64Bit);
        if (IsVectorPrefix(code[position..], is64Bit))
        {
            return rex == 0 && !HasVectorConflict(prefixes) && TryDecodeVector(code, position, mode, out instruction);
        }

        int map = ReadEscape(code[position..], out int escapeLength);
        position += escapeLength;
        if (position >= code.Length)
        {
            return false;
        }

        byte opcode = code[position];
        var shape = map switch
        {
            PrimaryMap => OpcodeMaps.GetPrimary(opcode, is64Bit),
            SecondaryMap => OpcodeMaps.GetSecondary(opcode),
            Map0F38 => OperandShape.ModRm,
            _ => OperandShape.ModRmImm8,
        };

        // Fails for a branch with the operand size prefix, because Intel CPUs ignore the prefix in 64-bit code and AMD ones
        // cut the target to 16 bits. In 32-bit code, both cut it.
        if (shape is OperandShape.Rel8 or OperandShape.Rel32 && prefixes.IndexOf(LegacyPrefix.OperandSize) >= 0)
        {
            return false;
        }

        return TryDecodeOperands(code, position, map, shape, mode, out instruction);
    }

    private static int ReadEscape(ReadOnlySpan<byte> code, out int length)
    {
        switch (code)
        {
            case [0x0F, 0x38, ..]:
            {
                length = 2;
                return Map0F38;
            }

            case [0x0F, 0x3A, ..]:
            {
                length = 2;
                return Map0F3A;
            }

            case [0x0F, ..]:
            {
                length = 1;
                return SecondaryMap;
            }

            default:
            {
                length = 0;
                return PrimaryMap;
            }
        }
    }

    private static bool TryDecodeOperands(
        ReadOnlySpan<byte> code,
        int opcodeOffset,
        int map,
        OperandShape shape,
        DecodingMode mode,
        out Instruction instruction)
    {
        instruction = default;

        int operandOffset = opcodeOffset + 1;
        ModRm modRm = default;
        if (HasModRm(shape) && !ModRm.TryDecode(code[operandOffset..], mode, out modRm))
        {
            return false;
        }

        // Fails for the other uses of C7 and 8F, because C7 is also xbegin with a relative operand and 8F also starts the
        // XOP instructions.
        bool isOtherInstruction = shape is OperandShape.MovImmZ or OperandShape.Pop && modRm.Reg != 0;
        if (shape is OperandShape.Refused || isOtherInstruction)
        {
            return false;
        }

        int length = operandOffset + modRm.Length + GetImmediateSize(shape, modRm.Reg, mode);
        if (length > code.Length)
        {
            return false;
        }

        byte opcode = code[opcodeOffset];
        var kind = GetKind(map, opcode, modRm.Reg);
        bool isRelativeBranch = shape is OperandShape.Rel8 or OperandShape.Rel32;
        var (relativeOffset, relativeSize) = shape switch
        {
            OperandShape.Rel8 => (operandOffset, 1),
            OperandShape.Rel32 => (operandOffset, 4),

            // Skips only the ModRM byte, because the relative form doesn't have a SIB byte.
            _ when modRm.IsRelative => (operandOffset + 1, 4),
            _ => (0, 0),
        };

        instruction = new(length, kind, relativeOffset, relativeSize, isRelativeBranch, opcode);
        return true;
    }

    private static bool HasModRm(OperandShape shape)
    {
        return shape
            is OperandShape.ModRm
            or OperandShape.ModRmImm8
            or OperandShape.ModRmImmZ
            or OperandShape.Group3Imm8
            or OperandShape.Group3ImmZ
            or OperandShape.MovImmZ
            or OperandShape.Pop;
    }

    private static int GetImmediateSize(OperandShape shape, int reg, DecodingMode mode)
    {
        // Matches both reg values of test in group 3.
        bool isTest = reg <= 1;

        return shape switch
        {
            OperandShape.Imm8 or OperandShape.ModRmImm8 or OperandShape.Rel8 => 1,
            OperandShape.Imm16 => 2,
            OperandShape.Imm16Imm8 => 3,
            OperandShape.Rel32 => 4,
            OperandShape.ImmZ or OperandShape.ModRmImmZ or OperandShape.MovImmZ => mode.ImmediateSize,
            OperandShape.ImmV => mode.FullImmediateSize,
            OperandShape.MemoryOffset => mode.AddressSize,
            OperandShape.FarPointer => mode.ImmediateSize + 2,
            OperandShape.Group3Imm8 when isTest => 1,
            OperandShape.Group3ImmZ when isTest => mode.ImmediateSize,
            _ => 0,
        };
    }

    private static InstructionKind GetKind(int map, byte opcode, int reg)
    {
        return (map, opcode) switch
        {
            (PrimaryMap, 0x9A or 0xE8) => InstructionKind.Call,
            (PrimaryMap, 0xFF) when reg is 2 or 3 => InstructionKind.Call,
            (PrimaryMap, 0xE9 or 0xEA or 0xEB) => InstructionKind.Jump,
            (PrimaryMap, 0xFF) when reg is 4 or 5 => InstructionKind.Jump,
            (PrimaryMap, >= 0x70 and <= 0x7F) => InstructionKind.ConditionalJump,
            (SecondaryMap, >= 0x80 and <= 0x8F) => InstructionKind.ConditionalJump,
            (PrimaryMap, >= 0xE0 and <= 0xE3) => InstructionKind.Loop,
            (PrimaryMap, 0xC2 or 0xC3 or 0xCA or 0xCB or 0xCC or 0xCF) => InstructionKind.Return,
            (SecondaryMap, 0x0B) => InstructionKind.Return,
            _ => InstructionKind.Other,
        };
    }
}
