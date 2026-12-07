using System;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Represents the bytes a scan searches, with the module they belong to when the scan got one.
/// </summary>
public readonly record struct ScanArea
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ScanArea"/> struct over a range.
    /// </summary>
    /// <param name="range">The bytes to search.</param>
    public ScanArea(MemoryRange range)
    {
        Range = range;
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScanArea"/> struct over the image of a module.
    /// </summary>
    /// <param name="module">The module whose image to search.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="module"/> is <see langword="null"/>.
    /// </exception>
    public ScanArea(MemoryModule module)
    {
        ArgumentNullException.ThrowIfNull(module);

        Module = module;
        Range = module.Range;
    }

    /// <summary>
    ///     Gets the module the area is the image of, or <see langword="null"/> for a bare range.
    /// </summary>
    public MemoryModule? Module { get; }

    /// <summary>
    ///     Gets the bytes to search.
    /// </summary>
    public MemoryRange Range { get; }
}
