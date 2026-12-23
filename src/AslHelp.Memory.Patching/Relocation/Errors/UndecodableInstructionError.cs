namespace AslHelp.Memory.Patching.Relocation.Errors;

/// <summary>
///     Represents an instruction that can't be copied, because its length isn't certain.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Address">The address of the instruction.</param>
internal sealed record UndecodableInstructionError(
    Address Address) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatUndecodableInstruction(Address);
}
