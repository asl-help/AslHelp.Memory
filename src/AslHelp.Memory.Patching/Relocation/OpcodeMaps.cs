using System;

namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Provides the operands of every opcode as tables.
/// </summary>
/// <remarks>
///     The tables are laid out like the opcode maps in appendix A of volume 2 of the Intel manual, 16 opcodes per row, so
///     each row can be compared with the one there. <see cref="OperandShape"/> has the meaning of the letters.
/// </remarks>
internal static class OpcodeMaps
{
    // Lists the opcodes without an escape, as 32-bit code has them.
    private static ReadOnlySpan<byte> Primary
        => "MMMMbz--MMMMbz-."u8 +
           "MMMMbz--MMMMbz--"u8 +
           "MMMMbz.-MMMMbz.-"u8 +
           "MMMMbz.-MMMMbz.-"u8 +
           "----------------"u8 +
           "----------------"u8 +
           "--MM....zZbB----"u8 +
           "jjjjjjjjjjjjjjjj"u8 +
           "BZBBMMMMMMMMMMMP"u8 +
           "----------f-----"u8 +
           "oooo----bz------"u8 +
           "bbbbbbbbvvvvvvvv"u8 +
           "BBw-MMBCe-w--b--"u8 +
           "MMMMbb.-MMMMMMMM"u8 +
           "jjjjbbbbJJfj----"u8 +
           ".-..--tT------MM"u8;

    // Lists the opcodes after 0F.
    private static ReadOnlySpan<byte> Secondary
        => "MMMM.-----.-.M.."u8 +
           "MMMMMMMMMMMMMMMM"u8 +
           "........MMMMMMMM"u8 +
           "------.-........"u8 +
           "MMMMMMMMMMMMMMMM"u8 +
           "MMMMMMMMMMMMMMMM"u8 +
           "MMMMMMMMMMMMMMMM"u8 +
           "BBBBMMM-.M..MMMM"u8 +
           "JJJJJJJJJJJJJJJJ"u8 +
           "MMMMMMMMMMMMMMMM"u8 +
           "---MBM..---MBMMM"u8 +
           "MMMMMMMMMMBMMMMM"u8 +
           "MMBMBBBM--------"u8 +
           "MMMMMMMMMMMMMMMM"u8 +
           "MMMMMMMMMMMMMMMM"u8 +
           "MMMMMMMMMMMMMMM."u8;

    // Lists the opcodes that 64-bit code doesn't have or uses for something else. 40 to 4F are among them because a REX
    // prefix only counts right before the opcode. A second REX prefix is looked up as an opcode.
    private static ReadOnlySpan<byte> RemovedIn64Bit => [
        0x06, 0x07, 0x0E, 0x16, 0x17, 0x1E, 0x1F, 0x27, 0x2F, 0x37, 0x3F,
        0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x4B, 0x4C, 0x4D, 0x4E, 0x4F,
        0x60, 0x61, 0x62, 0x82, 0x9A, 0xC4, 0xC5, 0xCE, 0xD4, 0xD5, 0xEA,
    ];

    /// <summary>
    ///     Looks up an opcode without an escape.
    /// </summary>
    /// <param name="opcode">The opcode.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    /// <returns>
    ///     The operands of the opcode.
    /// </returns>
    public static OperandShape GetPrimary(byte opcode, bool is64Bit)
    {
        return is64Bit && RemovedIn64Bit.IndexOf(opcode) >= 0 ? OperandShape.Refused : (OperandShape)Primary[opcode];
    }

    /// <summary>
    ///     Looks up an opcode after the <c>0F</c> escape.
    /// </summary>
    /// <param name="opcode">The opcode.</param>
    /// <returns>
    ///     The operands of the opcode.
    /// </returns>
    public static OperandShape GetSecondary(byte opcode)
    {
        return (OperandShape)Secondary[opcode];
    }

    /// <summary>
    ///     Looks up an opcode after a VEX or EVEX prefix.
    /// </summary>
    /// <param name="map">The number of the opcode map the prefix selects.</param>
    /// <param name="opcode">The opcode.</param>
    /// <returns>
    ///     The operands of the opcode, or <see cref="OperandShape.Refused"/> for a map whose layout isn't certain.
    /// </returns>
    public static OperandShape GetVector(int map, byte opcode)
    {
        return map switch
        {
            1 => GetVectorSecondary(opcode),
            2 or 5 or 6 => OperandShape.ModRm,
            3 => OperandShape.ModRmImm8,
            _ => OperandShape.Refused,
        };
    }

    private static OperandShape GetVectorSecondary(byte opcode)
    {
        var shape = GetSecondary(opcode);

        return opcode switch
        {
            // Matches vzeroupper and vzeroall, the only ones without a ModRM operand.
            0x77 => OperandShape.None,

            // Matches the conversions that only EVEX has. The table describes other instructions at these opcodes.
            >= 0x78 and <= 0x7B => OperandShape.ModRm,
            _ => shape is OperandShape.ModRm or OperandShape.ModRmImm8 ? shape : OperandShape.Refused,
        };
    }
}
