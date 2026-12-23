namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Represents where a displaced instruction starts in the original code and in the copy.
/// </summary>
/// <param name="OldOffset">The offset of the instruction from the start of the original code.</param>
/// <param name="NewOffset">The offset of the instruction from the start of the copy.</param>
internal readonly record struct RelocatedInstruction(
    int OldOffset,
    int NewOffset);
