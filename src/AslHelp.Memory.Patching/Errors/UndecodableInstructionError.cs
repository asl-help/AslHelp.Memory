namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents an instruction at the entry of a function that a patch can't copy, because its length isn't certain.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Address">The address of the instruction.</param>
public sealed record UndecodableInstructionError(
    Address Address) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatUndecodableInstruction(Address);
}
