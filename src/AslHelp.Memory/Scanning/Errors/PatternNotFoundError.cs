namespace AslHelp.Memory.Scanning.Errors;

/// <summary>
///     Represents a pattern that isn't in the area of a scan.
/// </summary>
/// <param name="Pattern">The pattern that was searched for.</param>
/// <param name="Area">The area that was searched.</param>
internal sealed record PatternNotFoundError(
    ScanPattern Pattern,
    ScanArea Area) : ResultError
{
    /// <inheritdoc/>
    public override string Message => Area.Module is { } module
        ? SR.FormatScanNotFoundInModule(Pattern, module.Name)
        : SR.FormatScanNotFoundFrom(Pattern, Area.Range.Size, Area.Range.Start);
}
