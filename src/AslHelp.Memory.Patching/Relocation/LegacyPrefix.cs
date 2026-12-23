using System;

namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Provides the legacy prefixes, which come before an instruction in any order.
/// </summary>
internal static class LegacyPrefix
{
    /// <summary>
    ///     The prefix that halves the address size.
    /// </summary>
    public const byte AddressSize = 0x67;

    /// <summary>
    ///     The <c>lock</c> prefix.
    /// </summary>
    public const byte Lock = 0xF0;

    /// <summary>
    ///     The prefix that makes a 32-bit operand 16-bit.
    /// </summary>
    public const byte OperandSize = 0x66;

    /// <summary>
    ///     The <c>rep</c> prefix.
    /// </summary>
    public const byte Repeat = 0xF3;

    /// <summary>
    ///     The <c>repne</c> prefix.
    /// </summary>
    public const byte RepeatNotEqual = 0xF2;

    // Lists every legacy prefix. The ones written as numbers select a segment.
    private static ReadOnlySpan<byte> All => [
        0x26, 0x2E, 0x36, 0x3E, 0x64, 0x65, AddressSize, Lock, OperandSize, Repeat, RepeatNotEqual,
    ];

    /// <summary>
    ///     Counts the legacy prefixes at the start of an instruction.
    /// </summary>
    /// <param name="code">The bytes of the instruction.</param>
    /// <returns>
    ///     The number of prefixes, which are 1 byte each.
    /// </returns>
    public static int Count(ReadOnlySpan<byte> code)
    {
        int count = 0;
        while (count < code.Length && All.IndexOf(code[count]) >= 0)
        {
            count++;
        }

        return count;
    }
}
