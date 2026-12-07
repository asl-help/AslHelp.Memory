namespace AslHelp.Memory.Scanning.Errors;

/// <summary>
///     Represents a pattern that isn't in the window that ends at a position.
/// </summary>
/// <param name="Pattern">The pattern that was searched for.</param>
/// <param name="Within">The number of bytes the window spans.</param>
/// <param name="Anchor">The position the window ends at.</param>
internal sealed record PatternNotFoundBeforeError(
    ScanPattern Pattern,
    int Within,
    Address Anchor) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatScanNotFoundBefore(Pattern, Within, Anchor);
}
