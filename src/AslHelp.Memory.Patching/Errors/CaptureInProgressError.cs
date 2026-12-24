namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents the arguments or the return value of a function that a call was writing during each read of them.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Record">The address of the arguments or the return value.</param>
/// <param name="Reads">The number of tries.</param>
public sealed record CaptureInProgressError(
    Address Record,
    int Reads) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatCaptureInProgress(Record, Reads);
}
