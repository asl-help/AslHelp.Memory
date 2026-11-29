using AslHelp.Memory.Locating.Errors;
using AslHelp.Memory.Scanning;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents the step that takes the last match of a pattern in a window that ends at the previous address.
/// </summary>
/// <param name="Pattern">The pattern to search for.</param>
/// <param name="Within">The number of bytes the window spans.</param>
/// <param name="Offset">The number of bytes from the match to the address the step reaches.</param>
internal sealed record BackwardSearchStep(
    ScanPattern Pattern,
    int Within,
    int Offset) : AddressStep(Offset)
{
    /// <inheritdoc/>
    public override Result<Address> Resolve(IMemoryReader reader, MemoryModule module, Address from)
    {
        // A window may reach before the module, so it's only cut at the start of the address space.
        ulong size = (ulong)Within;
        MemoryRange window = size >= from.Value
            ? new(Address.Zero, from.Value)
            : new(new Address(from.Value - size), size);

        Address? nearest = null;
        foreach (var match in MemoryScan.ScanRange(reader, window, Pattern))
        {
            nearest = match;
        }

        if (nearest is not { } found)
        {
            return LocatorError.NotFoundBefore(Pattern, Within, from);
        }

        return found;
    }
}
