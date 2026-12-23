using System;
using System.Buffers.Binary;

namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Represents the parts of a decoded instruction that a copy at another address depends on.
/// </summary>
/// <param name="Length">The length of the instruction in bytes, prefixes included.</param>
/// <param name="Kind">How the instruction changes the control flow.</param>
/// <param name="OperandOffset">
///     The offset of the operand that counts from the end of the instruction, or 0 when there is none.
/// </param>
/// <param name="OperandSize">The size of that operand in bytes, 1 or 4, or 0 when there is none.</param>
/// <param name="IsRelativeBranch">Whether that operand is a branch target and not the address of memory.</param>
/// <param name="Opcode">The last byte of the opcode, whose low 4 bits are the condition of a <c>jcc</c>.</param>
internal readonly record struct Instruction(
    int Length,
    InstructionKind Kind,
    int OperandOffset,
    int OperandSize,
    bool IsRelativeBranch,
    byte Opcode)
{
    /// <summary>
    ///     Reads the relative operand.
    /// </summary>
    /// <param name="code">The bytes the instruction was decoded from.</param>
    /// <returns>
    ///     The distance in bytes from the end of the instruction to its target.
    /// </returns>
    public long ReadDisplacement(ReadOnlySpan<byte> code)
    {
        return OperandSize == 1
            ? unchecked((sbyte)code[OperandOffset])
            : BinaryPrimitives.ReadInt32LittleEndian(code[OperandOffset..]);
    }
}
