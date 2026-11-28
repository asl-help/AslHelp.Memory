namespace AslHelp.Memory.Errors;

/// <summary>
///     Represents bytes of a target's memory that couldn't be written.
/// </summary>
/// <remarks>
///     The message is formatted on access, like the one of <see cref="UnreadableError"/>. <see cref="Reason"/> is meant
///     to be shown, not inspected, because its type depends on the memory that gave it.
/// </remarks>
/// <param name="Address">The address of the first byte.</param>
/// <param name="Size">The number of bytes.</param>
/// <param name="Reason">The error the memory gave for the write, or <see langword="null"/> when it gave none.</param>
public sealed record UnwritableError(
    Address Address,
    int Size,
    ResultError? Reason = null) : ResultError
{
    /// <inheritdoc/>
    public override string Message => Reason is null
        ? SR.FormatUnwritable(Size, Address)
        : SR.FormatUnwritableWithReason(Size, Address, Reason.Message);
}
