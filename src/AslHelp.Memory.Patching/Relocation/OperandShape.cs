namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Specifies which operand bytes follow an opcode.
/// </summary>
/// <remarks>
///     Every value is the letter that stands for it in <see cref="OpcodeMaps"/>.
/// </remarks>
internal enum OperandShape : byte
{
    /// <summary>
    ///     A prefix, an escape, or an opcode whose length isn't certain.
    /// </summary>
    Refused = (byte)'.',

    /// <summary>
    ///     No operand bytes.
    /// </summary>
    None = (byte)'-',

    /// <summary>
    ///     A 1-byte immediate.
    /// </summary>
    Imm8 = (byte)'b',

    /// <summary>
    ///     A 2-byte immediate.
    /// </summary>
    Imm16 = (byte)'w',

    /// <summary>
    ///     A 2-byte and a 1-byte immediate, the operands of <c>enter</c>.
    /// </summary>
    Imm16Imm8 = (byte)'e',

    /// <summary>
    ///     An immediate of 4 bytes, or of 2 with the operand size prefix.
    /// </summary>
    ImmZ = (byte)'z',

    /// <summary>
    ///     An immediate as wide as the operand, which is 8 bytes with <c>REX.W</c>.
    /// </summary>
    ImmV = (byte)'v',

    /// <summary>
    ///     An absolute address as wide as the address size.
    /// </summary>
    MemoryOffset = (byte)'o',

    /// <summary>
    ///     An absolute address and the 2-byte segment selector after it.
    /// </summary>
    FarPointer = (byte)'f',

    /// <summary>
    ///     A 1-byte displacement to a branch target.
    /// </summary>
    Rel8 = (byte)'j',

    /// <summary>
    ///     A 4-byte displacement to a branch target.
    /// </summary>
    Rel32 = (byte)'J',

    /// <summary>
    ///     A ModRM operand.
    /// </summary>
    ModRm = (byte)'M',

    /// <summary>
    ///     A ModRM operand and a 1-byte immediate.
    /// </summary>
    ModRmImm8 = (byte)'B',

    /// <summary>
    ///     A ModRM operand and an immediate of 4 bytes, or of 2 with the operand size prefix.
    /// </summary>
    ModRmImmZ = (byte)'Z',

    /// <summary>
    ///     The operands of <c>F6</c>, a ModRM and for <c>test</c> an immediate of 1 byte.
    /// </summary>
    Group3Imm8 = (byte)'t',

    /// <summary>
    ///     The operands of <c>F7</c>, a ModRM and for <c>test</c> an immediate of 4 bytes or of 2 with the operand size
    ///     prefix.
    /// </summary>
    Group3ImmZ = (byte)'T',

    /// <summary>
    ///     The operands of <c>C7</c>, a ModRM and an immediate for <c>mov</c>, the only instruction whose length is certain.
    /// </summary>
    MovImmZ = (byte)'C',

    /// <summary>
    ///     The operand of <c>8F</c>, a ModRM for <c>pop</c>, the only instruction whose length is certain.
    /// </summary>
    Pop = (byte)'P',
}
