using System;

namespace AslHelp.Memory.Patching.Relocation;

internal static partial class InstructionDecoder
{
    private const byte Evex = 0x62;
    private const byte Vex2 = 0xC5;
    private const byte Vex3 = 0xC4;

    private static bool IsVectorPrefix(ReadOnlySpan<byte> code, bool is64Bit)
    {
        if (code is not [Evex or Vex2 or Vex3, ..])
        {
            return false;
        }

        // Checks the next byte in 32-bit code, because bound, lds and les have these opcodes there. They only take a memory
        // operand, so a ModRM byte that selects a register makes it a vector instruction.
        return is64Bit || (code.Length > 1 && code[1] >> 6 == 3);
    }

    // Returns true for the prefixes that make the CPU fault when a vector prefix follows them.
    private static bool HasVectorConflict(ReadOnlySpan<byte> prefixes)
    {
        return prefixes.IndexOfAny([LegacyPrefix.Lock, LegacyPrefix.OperandSize, LegacyPrefix.Repeat, LegacyPrefix.RepeatNotEqual]) >= 0;
    }

    private static bool TryDecodeVector(ReadOnlySpan<byte> code, int offset, DecodingMode mode, out Instruction instruction)
    {
        instruction = default;

        byte prefix = code[offset];
        int opcodeOffset = offset + prefix switch
        {
            Vex2 => 2,
            Vex3 => 3,
            _ => 4,
        };

        if (opcodeOffset >= code.Length)
        {
            return false;
        }

        int map = prefix switch
        {
            Vex2 => SecondaryMap,
            Vex3 => GetVexMap(code[offset + 1]),
            _ => GetEvexMap(code[offset + 1], code[offset + 2]),
        };

        var shape = OpcodeMaps.GetVector(map, code[opcodeOffset]);

        return TryDecodeOperands(code, opcodeOffset, map, shape, mode, out instruction);
    }

    // Returns the primary map for every map after 0F 3A, because the opcode lookup fails for the primary map.
    private static int GetVexMap(byte payload)
    {
        int map = payload & 0x1F;

        return map <= Map0F3A ? map : PrimaryMap;
    }

    // Returns the primary map when the fixed bit of the second byte isn't set, because the opcode lookup fails for the
    // primary map.
    private static int GetEvexMap(byte firstPayload, byte secondPayload)
    {
        return (secondPayload & 0x04) != 0 ? firstPayload & 0x07 : PrimaryMap;
    }
}
