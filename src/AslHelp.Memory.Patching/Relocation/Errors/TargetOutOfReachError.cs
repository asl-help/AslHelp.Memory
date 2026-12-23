namespace AslHelp.Memory.Patching.Relocation.Errors;

/// <summary>
///     Represents a target that a 32-bit displacement in the copy can't reach.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Target">The address the instruction refers to.</param>
/// <param name="Copy">The address the copy starts at.</param>
internal sealed record TargetOutOfReachError(
    Address Target,
    Address Copy) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatTargetOutOfReach(Target, Copy);
}
