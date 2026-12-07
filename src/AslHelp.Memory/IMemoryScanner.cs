using AslHelp.Memory.Scanning;
using System.Collections.Generic;

namespace AslHelp.Memory;

/// <summary>
///     Defines a pattern search that a memory runs over its own bytes, without a read for each chunk.
/// </summary>
public interface IMemoryScanner
{
    /// <summary>
    ///     Searches <paramref name="range"/> for <paramref name="pattern"/>.
    /// </summary>
    /// <param name="range">The bytes to search. A match counts only when all of its bytes are inside it.</param>
    /// <param name="pattern">The pattern to search for.</param>
    /// <returns>
    ///     The addresses the pattern matches at in ascending order, overlapping matches included.
    /// </returns>
    IEnumerable<Address> Scan(MemoryRange range, ScanPattern pattern);
}
