using System;

namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Represents the sizes that the bitness of the code and the prefixes of an instruction select.
/// </summary>
/// <param name="Is64Bit">Whether the code is 64-bit.</param>
/// <param name="AddressSize">The size of an address in bytes.</param>
/// <param name="ImmediateSize">The size of an immediate that is never wider than 4 bytes.</param>
/// <param name="FullImmediateSize">The size of an immediate that is as wide as the operand.</param>
internal readonly record struct DecodingMode(
    bool Is64Bit,
    int AddressSize,
    int ImmediateSize,
    int FullImmediateSize)
{
    /// <summary>
    ///     Selects the sizes for an instruction.
    /// </summary>
    /// <param name="prefixes">The legacy prefixes of the instruction.</param>
    /// <param name="rex">The REX prefix, or 0 when there is none.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    /// <returns>
    ///     The sizes that apply to the instruction.
    /// </returns>
    public static DecodingMode Create(ReadOnlySpan<byte> prefixes, byte rex, bool is64Bit)
    {
        const byte RexW = 0x08;

        // Ignores the operand size prefix with REX.W, because REX.W makes the operand 8 bytes wide either way.
        bool isWide = (rex & RexW) != 0;
        bool hasNarrowOperand = !isWide && prefixes.IndexOf(LegacyPrefix.OperandSize) >= 0;
        bool hasNarrowAddress = prefixes.IndexOf(LegacyPrefix.AddressSize) >= 0;

        int addressSize = is64Bit ? 8 : 4;
        int immediateSize = hasNarrowOperand ? 2 : 4;

        return new(is64Bit, hasNarrowAddress ? addressSize / 2 : addressSize, immediateSize, isWide ? 8 : immediateSize);
    }
}
