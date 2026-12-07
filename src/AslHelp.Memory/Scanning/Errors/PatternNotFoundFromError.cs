namespace AslHelp.Memory.Scanning.Errors;

/// <summary>
///     Represents a pattern that isn't in the window that starts at a position.
/// </summary>
/// <param name="Pattern">The pattern that was searched for.</param>
/// <param name="Within">The number of bytes the window spans.</param>
/// <param name="Anchor">The position the window starts at.</param>
internal sealed record PatternNotFoundFromError(
    ScanPattern Pattern,
    int Within,
    Address Anchor) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatScanNotFoundFrom(Pattern, Within, Anchor);
}
