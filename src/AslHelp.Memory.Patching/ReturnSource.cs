namespace AslHelp.Memory.Patching;

/// <summary>
///     Specifies where a function leaves its return value.
/// </summary>
internal enum ReturnSource
{
    /// <summary>
    ///     The register <c>rax</c>, or <c>eax</c> and then <c>edx</c> in 32-bit code.
    /// </summary>
    Register,

    /// <summary>
    ///     The register <c>xmm0</c>.
    /// </summary>
    FloatRegister,

    /// <summary>
    ///     The top of the x87 stack.
    /// </summary>
    FloatStack
}
