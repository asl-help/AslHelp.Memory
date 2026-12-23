namespace AslHelp.Memory.Patching;

/// <summary>
///     Specifies where a function gets an argument.
/// </summary>
internal enum ArgumentSource
{
    /// <summary>
    ///     A general-purpose register.
    /// </summary>
    Register,

    /// <summary>
    ///     An <c>xmm</c> register.
    /// </summary>
    FloatRegister,

    /// <summary>
    ///     The stack.
    /// </summary>
    Stack
}
