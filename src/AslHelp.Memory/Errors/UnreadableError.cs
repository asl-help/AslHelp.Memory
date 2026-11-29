namespace AslHelp.Memory.Errors;

/// <summary>
///     Represents bytes of a target's memory that couldn't be read.
/// </summary>
/// <remarks>
///     The message is formatted on access, because a failed read is normal, can run every tick and is rarely shown.
///     <see cref="Reason"/> is meant to be shown, not inspected, because its type depends on the memory that gave it.
/// </remarks>
/// <param name="Address">The address of the first byte.</param>
/// <param name="Size">The number of bytes.</param>
/// <param name="Reason">The error the memory gave for the read, or <see langword="null"/> when it gave none.</param>
public sealed record UnreadableError(
    Address Address,
    int Size,
    ResultError? Reason = null) : ResultError
{
    /// <inheritdoc/>
    public override string Message => Reason is null
        ? SR.FormatUnreadable(Size, Address)
        : SR.FormatUnreadableWithReason(Size, Address, Reason.Message);
}
