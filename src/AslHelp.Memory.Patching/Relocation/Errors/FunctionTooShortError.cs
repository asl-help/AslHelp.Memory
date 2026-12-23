namespace AslHelp.Memory.Patching.Relocation.Errors;

/// <summary>
///     Represents a function that ends before the bytes a jump needs, with other code right after it.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Address">The address of the function.</param>
/// <param name="Length">The number of bytes up to the end of the function.</param>
internal sealed record FunctionTooShortError(
    Address Address,
    int Length) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatFunctionTooShort(Address, Length);
}
