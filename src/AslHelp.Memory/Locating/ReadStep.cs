namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents the step that reads the address the bytes at the previous address encode.
/// </summary>
/// <param name="Kind">How the bytes encode the next address.</param>
/// <param name="Size">
///     The number of bytes from the operand to the end of its instruction, which a <see cref="ReadKind.Displacement"/>
///     read and a <see cref="ReadKind.Global"/> read at a pointer size of 8 count from. A
///     <see cref="ReadKind.Pointer"/> read and a <see cref="ReadKind.Global"/> read at a pointer size of 4 ignore it.
/// </param>
/// <param name="Offset">The number of bytes to add to the address that was read.</param>
internal sealed record ReadStep(
    ReadKind Kind,
    int Size,
    int Offset) : AddressStep(Offset)
{
    /// <inheritdoc/>
    public override Result<Address> Resolve(IMemoryReader reader, MemoryModule module, Address from)
    {
        return Kind switch
        {
            ReadKind.Global => reader.ReadRelativeAddress(from, Size),
            ReadKind.Displacement => reader.ReadDisplacementAddress(from, Size),
            _ => reader.ReadPointer(from),
        };
    }
}
