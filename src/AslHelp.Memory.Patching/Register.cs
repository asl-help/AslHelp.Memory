namespace AslHelp.Memory.Patching;

/// <summary>
///     Identifies a general-purpose register by its 64-bit name.
/// </summary>
/// <remarks>
///     A 32-bit process has the first 8 as the 32-bit registers <c>eax</c> to <c>edi</c> and none of the others.
/// </remarks>
public enum Register
{
    /// <summary>
    ///     The register <c>rax</c>.
    /// </summary>
    Rax = 0,

    /// <summary>
    ///     The register <c>rcx</c>.
    /// </summary>
    Rcx = 1,

    /// <summary>
    ///     The register <c>rdx</c>.
    /// </summary>
    Rdx = 2,

    /// <summary>
    ///     The register <c>rbx</c>.
    /// </summary>
    Rbx = 3,

    /// <summary>
    ///     The stack pointer <c>rsp</c>, which points to the return address at the start of a function.
    /// </summary>
    Rsp = 4,

    /// <summary>
    ///     The register <c>rbp</c>.
    /// </summary>
    Rbp = 5,

    /// <summary>
    ///     The register <c>rsi</c>.
    /// </summary>
    Rsi = 6,

    /// <summary>
    ///     The register <c>rdi</c>.
    /// </summary>
    Rdi = 7,

    /// <summary>
    ///     The register <c>r8</c>.
    /// </summary>
    R8 = 8,

    /// <summary>
    ///     The register <c>r9</c>.
    /// </summary>
    R9 = 9,

    /// <summary>
    ///     The register <c>r10</c>.
    /// </summary>
    R10 = 10,

    /// <summary>
    ///     The register <c>r11</c>.
    /// </summary>
    R11 = 11,

    /// <summary>
    ///     The register <c>r12</c>.
    /// </summary>
    R12 = 12,

    /// <summary>
    ///     The register <c>r13</c>.
    /// </summary>
    R13 = 13,

    /// <summary>
    ///     The register <c>r14</c>.
    /// </summary>
    R14 = 14,

    /// <summary>
    ///     The register <c>r15</c>.
    /// </summary>
    R15 = 15
}
