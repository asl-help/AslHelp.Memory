namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Represents a copy of the instructions at a function entry that behaves the same at its new address.
/// </summary>
/// <param name="Code">The bytes of the copy.</param>
/// <param name="DisplacedLength">
///     The number of original bytes the copy replaces. It is lower than <see cref="InstructionRelocator.JumpLength"/>
///     when the function ends earlier and only padding follows.
/// </param>
/// <param name="ContainsCall">
///     Whether the copy has a <c>call</c>, whose return address then points into the copy.
/// </param>
/// <param name="Instructions">The offsets of every copied instruction, in the order of the code.</param>
/// <param name="BranchedInstructions">
///     The offsets of the instructions from every branch target up to the end of the copied instruction that has the target
///     in it. They differ from <paramref name="Instructions"/> when the target is in the middle.
/// </param>
internal sealed record RelocatedCode(
    byte[] Code,
    int DisplacedLength,
    bool ContainsCall,
    RelocatedInstruction[] Instructions,
    RelocatedInstruction[] BranchedInstructions);
