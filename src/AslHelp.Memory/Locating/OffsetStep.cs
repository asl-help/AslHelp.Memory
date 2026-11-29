namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents the step that only adds its offset, without reading anything.
/// </summary>
/// <param name="Offset">The number of bytes to add, negative to move back.</param>
internal sealed record OffsetStep(
    int Offset) : AddressStep(Offset)
{
    /// <inheritdoc/>
    public override Result<Address> Resolve(IMemoryReader reader, MemoryModule module, Address from)
    {
        return from;
    }
}
