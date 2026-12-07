namespace AslHelp.Memory.Locating.Errors;

/// <summary>
///     Represents the step of a route that didn't reach an address.
/// </summary>
/// <param name="Number">The number of the step, counted from 1.</param>
/// <param name="Reason">The error the step returned.</param>
internal sealed record RouteStepError(
    int Number,
    ResultError Reason) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatLocatorStepFailed(Number, Reason.Message);
}
