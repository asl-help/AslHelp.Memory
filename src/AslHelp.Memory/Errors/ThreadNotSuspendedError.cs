namespace AslHelp.Memory.Errors;

/// <summary>
///     Represents a thread of a target that couldn't be suspended.
/// </summary>
/// <remarks>
///     The message is formatted on access, like the one of <see cref="UnwritableError"/>. <see cref="Reason"/> is meant
///     to be shown, not inspected, because its type depends on the memory that returned it.
/// </remarks>
/// <param name="ThreadId">The ID of the thread.</param>
/// <param name="Reason">The error of the suspension, or <see langword="null"/> when there is none.</param>
public sealed record ThreadNotSuspendedError(
    int ThreadId,
    ResultError? Reason = null) : ResultError
{
    /// <inheritdoc/>
    public override string Message => Reason is null
        ? SR.FormatThreadNotSuspended(ThreadId)
        : SR.FormatThreadNotSuspendedWithReason(ThreadId, Reason.Message);
}
