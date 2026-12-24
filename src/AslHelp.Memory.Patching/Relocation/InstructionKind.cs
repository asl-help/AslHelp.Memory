namespace AslHelp.Memory.Patching.Relocation;

/// <summary>
///     Specifies how an instruction changes the control flow.
/// </summary>
internal enum InstructionKind
{
    /// <summary>
    ///     An instruction that isn't a branch or a return.
    /// </summary>
    Other,

    /// <summary>
    ///     A <c>call</c>, relative or through a register or memory.
    /// </summary>
    Call,

    /// <summary>
    ///     A <c>jmp</c>, relative or through a register or memory.
    /// </summary>
    Jump,

    /// <summary>
    ///     A <c>jcc</c>, which jumps when a flag condition is met.
    /// </summary>
    ConditionalJump,

    /// <summary>
    ///     One of <c>loop</c>, <c>loope</c>, <c>loopne</c>, <c>jecxz</c> and <c>jrcxz</c>, which only have a short form.
    /// </summary>
    Loop,

    /// <summary>
    ///     A return or a trap that ends the straight path: <c>ret</c>, <c>retf</c>, <c>iret</c>, <c>int3</c> or
    ///     <c>ud2</c>.
    /// </summary>
    Return,
}
