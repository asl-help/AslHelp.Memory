using System.Runtime.InteropServices;

namespace AslHelp.Memory.Errors;

/// <summary>
///     Represents a processor architecture that <see cref="MemoryLayouts"/> doesn't have a layout for.
/// </summary>
/// <param name="Architecture">The processor architecture.</param>
public sealed record LayoutNotMappedError(
    Architecture Architecture) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatLayoutNotMapped(Architecture);
}
