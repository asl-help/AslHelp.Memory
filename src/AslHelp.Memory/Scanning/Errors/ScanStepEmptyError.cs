namespace AslHelp.Memory.Scanning.Errors;

/// <summary>
///     Represents a step that reached no position and didn't return a reason.
/// </summary>
internal sealed record ScanStepEmptyError : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.ScanStepEmpty;
}
