namespace AslHelp.Memory.Patching.Relocation.Errors;

/// <summary>
///     Represents a branch into the middle of a copied instruction, at a byte the copy doesn't have a match for.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Branch">The address of the branch.</param>
/// <param name="Target">The address the branch goes to.</param>
internal sealed record BranchIntoInstructionError(
    Address Branch,
    Address Target) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatBranchIntoInstruction(Branch, Target);
}
