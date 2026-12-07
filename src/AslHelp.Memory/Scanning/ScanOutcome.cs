namespace AslHelp.Memory.Scanning;

/// <summary>
///     Represents the end of 1 path through the steps of a scan: the position it reached, or the step that failed.
/// </summary>
/// <param name="Address">The position the path reached, or the default address when a step failed.</param>
/// <param name="FailedStep">The number of the failed step, counted from 1, or 0 when the path reached the end.</param>
/// <param name="Error">The reason the step failed, or <see langword="null"/> when the path reached the end.</param>
internal readonly record struct ScanOutcome(
    Address Address,
    int FailedStep,
    ResultError? Error);
