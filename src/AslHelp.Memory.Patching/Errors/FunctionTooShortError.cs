namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents a function that is shorter than the jump a patch writes at its entry, with other code right after it.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Address">The address of the function.</param>
/// <param name="Length">The number of bytes up to the end of the function.</param>
public sealed record FunctionTooShortError(
    Address Address,
    int Length) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatFunctionTooShort(Address, Length);
}
