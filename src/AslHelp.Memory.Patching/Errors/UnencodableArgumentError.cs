namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents an argument in a register that the process doesn't have, or with more bytes than its register.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Argument">The argument.</param>
/// <param name="PointerSize">The size of a pointer in the process.</param>
public sealed record UnencodableArgumentError(
    CallArgument Argument,
    int PointerSize) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatUnencodableArgument(Argument, PointerSize);
}
