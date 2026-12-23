namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents a branch at the entry of a function into the middle of another instruction there. A patch
///     overwrites these instructions and runs a copy of them, in which the target of the branch doesn't exist.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Branch">The address of the branch.</param>
/// <param name="Target">The address the branch goes to.</param>
public sealed record BranchIntoInstructionError(
    Address Branch,
    Address Target) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatBranchIntoInstruction(Branch, Target);
}
