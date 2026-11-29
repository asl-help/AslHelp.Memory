using AslHelp.Memory.Locating.Errors;
using AslHelp.Memory.Scanning;
using System;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents the step that takes the first match of a pattern in a window that starts at the previous address.
/// </summary>
/// <param name="Pattern">The pattern to search for.</param>
/// <param name="Within">The number of bytes the window spans.</param>
/// <param name="Offset">The number of bytes from the match to the address the step reaches.</param>
internal sealed record ForwardSearchStep(
    ScanPattern Pattern,
    int Within,
    int Offset) : AddressStep(Offset)
{
    /// <inheritdoc/>
    public override Result<Address> Resolve(IMemoryReader reader, MemoryModule module, Address from)
    {
        // A window may reach past the module, so it's only cut at the end of the address space.
        MemoryRange window = new(from, Math.Min((ulong)Within, ulong.MaxValue - from.Value));

        foreach (var match in MemoryScan.ScanRange(reader, window, Pattern))
        {
            return match;
        }

        return LocatorError.NotFoundFrom(Pattern, Within, from);
    }
}
