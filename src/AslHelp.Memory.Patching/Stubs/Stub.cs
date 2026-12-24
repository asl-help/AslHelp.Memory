using AslHelp.Memory.Patching.Relocation;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Represents the code that a patched function jumps to.
/// </summary>
/// <param name="Address">The address the stub runs at.</param>
/// <param name="Header">The description of the patch, which goes right before <paramref name="Address"/>.</param>
/// <param name="Record">The memory of the record.</param>
/// <param name="Code">The bytes of the stub.</param>
/// <param name="CopyOffset">The offset of the copied instructions, right after the body.</param>
/// <param name="Copy">The copy of the instructions at the entry of the function.</param>
/// <param name="KeepsReturnAddresses">
///     Whether a return address can point into the stub, because the body or the copy calls a function or the body replaces the
///     return address of the patched function.
/// </param>
internal sealed record Stub(
    Address Address,
    StubHeader Header,
    MemoryRange Record,
    byte[] Code,
    int CopyOffset,
    RelocatedCode Copy,
    bool KeepsReturnAddresses);
