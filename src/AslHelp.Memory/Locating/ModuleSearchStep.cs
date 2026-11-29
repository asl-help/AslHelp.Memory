using AslHelp.Memory.Scanning;
using System.Collections.Generic;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents the step that searches the whole module for a pattern.
/// </summary>
/// <remarks>
///     The step keeps every match, so the route fails unless they all lead to the same address.
/// </remarks>
/// <param name="Pattern">The pattern to search for.</param>
/// <param name="Offset">The number of bytes from a match to the address the step reaches.</param>
internal sealed record ModuleSearchStep(
    ScanPattern Pattern,
    int Offset) : RouteStep(Offset)
{
    /// <summary>
    ///     Searches <paramref name="module"/> for the pattern.
    /// </summary>
    /// <param name="reader">The memory to read from.</param>
    /// <param name="module">The module to search.</param>
    /// <returns>
    ///     The addresses the pattern matches at, before the offset is added.
    /// </returns>
    public IEnumerable<Address> FindMatches(IMemoryReader reader, MemoryModule module)
    {
        return MemoryScan.ScanRange(reader, module.Range, Pattern);
    }
}
