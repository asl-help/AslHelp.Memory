using System;
using System.Diagnostics.CodeAnalysis;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Represents how a read step turns the operand of an instruction into the address it refers to.
/// </summary>
/// <remarks>
///     Derive from this class to read another instruction form.
/// </remarks>
public abstract class ScanRead
{
    /// <summary>
    ///     Gets the read of the signed 32-bit distance of a near call or jump, counted from the end of the instruction.
    /// </summary>
    public static ScanRead Displacement { get; } = new DisplacementRead();

    /// <summary>
    ///     Gets the read of an operand that refers to a global, through <see cref="MemoryLayout.ReadCodeReference"/>.
    /// </summary>
    /// <remarks>
    ///     On <see cref="MemoryLayouts.X64"/> the operand is a signed 32-bit displacement from the end of the instruction.
    ///     On a layout that doesn't override the rule, it's the absolute address.
    /// </remarks>
    public static ScanRead Global { get; } = new GlobalRead();

    /// <summary>
    ///     Gets the read of a pointer of the layout's pointer size.
    /// </summary>
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "A route document spells this read 'pointer'.")]
    public static ScanRead Pointer { get; } = new PointerRead();

    /// <summary>
    ///     Reads the address the operand at <paramref name="operand"/> refers to.
    /// </summary>
    /// <param name="memory">The memory to read from.</param>
    /// <param name="operand">The address of the operand.</param>
    /// <param name="instructionRest">The number of bytes from the operand to the end of its instruction.</param>
    /// <returns>
    ///     The address the operand refers to, or the error of the read.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="memory"/> is <see langword="null"/>.
    /// </exception>
    public abstract Result<Address> Read(IMemory memory, Address operand, int instructionRest);
}

file sealed class DisplacementRead : ScanRead
{
    public override Result<Address> Read(IMemory memory, Address operand, int instructionRest)
    {
        return memory.ReadDisplacementAddress(operand, instructionRest);
    }
}

file sealed class GlobalRead : ScanRead
{
    public override Result<Address> Read(IMemory memory, Address operand, int instructionRest)
    {
        ArgumentNullException.ThrowIfNull(memory);

        return memory.Layout.ReadCodeReference(memory, operand, instructionRest);
    }
}

file sealed class PointerRead : ScanRead
{
    public override Result<Address> Read(IMemory memory, Address operand, int instructionRest)
    {
        return memory.ReadPointer(operand);
    }
}
