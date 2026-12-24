namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents a return value with a size that its register can't have.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Value">The return value.</param>
/// <param name="PointerSize">The size of a pointer in the process.</param>
public sealed record UnencodableReturnValueError(
    ReturnValue Value,
    int PointerSize) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatUnencodableReturnValue(Value, PointerSize);
}
