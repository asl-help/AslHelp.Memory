using System.Collections.Generic;

namespace AslHelp.Memory;

/// <summary>
///     Defines a listing of the committed regions of a target's memory.
/// </summary>
public interface IMemoryRegionProvider
{
    /// <summary>
    ///     Gets the committed regions that overlap a range.
    /// </summary>
    /// <param name="range">The bytes to find regions for.</param>
    /// <returns>
    ///     The regions in ascending order, or the error of the listing.
    /// </returns>
    Result<IReadOnlyList<MemoryRegion>> GetRegions(MemoryRange range);
}
