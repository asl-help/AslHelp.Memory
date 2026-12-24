namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents an instruction at the entry of a function that refers to an address that its copy can't reach with a
///     32-bit displacement. A patch overwrites the instruction and runs the copy instead.
/// </summary>
/// <remarks>
///     The message is formatted each time something reads it.
/// </remarks>
/// <param name="Target">The address the instruction refers to.</param>
/// <param name="Copy">The address of the copied instructions.</param>
public sealed record TargetOutOfReachError(
    Address Target,
    Address Copy) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatTargetOutOfReach(Target, Copy);
}
