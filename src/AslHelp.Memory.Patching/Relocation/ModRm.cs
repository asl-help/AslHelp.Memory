using System;

namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Represents a decoded ModRM operand.
/// </summary>
/// <param name="Length">The length of the ModRM byte, the SIB byte and the displacement together.</param>
/// <param name="Reg">The middle 3 bits, which select the instruction for some opcodes.</param>
/// <param name="IsRelative">Whether the displacement counts from the end of the instruction.</param>
internal readonly record struct ModRm(
    int Length,
    int Reg,
    bool IsRelative)
{
    /// <summary>
    ///     Attempts to decode a ModRM operand.
    /// </summary>
    /// <param name="code">The code, starting with the ModRM byte.</param>
    /// <param name="mode">The sizes that apply to the instruction.</param>
    /// <param name="modRm">The operand on success. Its displacement can still be cut off.</param>
    /// <returns>
    ///     <see langword="true"/> if the code has the ModRM byte and the SIB byte that belongs to it; otherwise,
    ///     <see langword="false"/>.
    /// </returns>
    public static bool TryDecode(ReadOnlySpan<byte> code, DecodingMode mode, out ModRm modRm)
    {
        modRm = default;
        if (code.IsEmpty)
        {
            return false;
        }

        int mod = code[0] >> 6;
        int reg = (code[0] >> 3) & 7;
        int rm = code[0] & 7;

        if (mod == 3)
        {
            modRm = new(1, reg, false);
            return true;
        }

        if (mode.AddressSize == 2)
        {
            modRm = new(1 + GetDisplacementSize(mod, rm == 6, 2), reg, false);
            return true;
        }

        bool hasSib = rm == 4;
        if (hasSib && code.Length < 2)
        {
            return false;
        }

        int baseRegister = hasSib ? code[1] & 7 : rm;
        int length = (hasSib ? 2 : 1) + GetDisplacementSize(mod, baseRegister == 5, 4);

        // Marks a displacement without a base register as relative in 64-bit code, unless a SIB byte is there.
        modRm = new(length, reg, mode.Is64Bit && mod == 0 && rm == 5);
        return true;
    }

    private static int GetDisplacementSize(int mod, bool hasNoBaseWithMod0, int fullSize)
    {
        return mod switch
        {
            0 => hasNoBaseWithMod0 ? fullSize : 0,
            1 => 1,
            _ => fullSize,
        };
    }
}
