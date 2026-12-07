namespace AslHelp.Memory.Locating.Errors;

/// <summary>
///     Represents a route whose paths reach different addresses.
/// </summary>
/// <param name="First">The address the first path reached.</param>
/// <param name="Other">The first address that differs from it.</param>
internal sealed record RouteAmbiguousError(
    Address First,
    Address Other) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatLocatorAmbiguous(First, Other);
}
