using AslHelp.Memory.Patching;
using NUnit.Framework;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

/// <summary>
///     Writes the function that most capture tests patch and calls it with known arguments.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class CaptureTarget
{
    /// <summary>
    ///     Calls a function once on a new thread and waits for it.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="function">The address of a function from <see cref="WriteFunction"/>.</param>
    /// <param name="registers">The values of the 16 general-purpose registers. The one of the stack pointer isn't used.</param>
    /// <param name="floatRegisters">The lower halves of the first <c>xmm</c> registers.</param>
    /// <param name="stack">The value of each stack slot after the return address.</param>
    public static void CallWith(FixtureChild child, bool is32Bit, Address function, ulong[] registers, ulong[] floatRegisters, ulong[] stack)
    {
        var caller = CodeFunctions.WriteArgumentCaller(child, is32Bit, function, registers, floatRegisters, stack, 1);
        using var thread = CodeThread.Start(child.Process, caller);
        Assert.That(thread.WaitForExit(), Is.EqualTo(CodeFunctions.ReturnValue));
    }

    /// <summary>
    ///     Creates the values of the registers, which are all 0 except <c>rcx</c>.
    /// </summary>
    /// <param name="rcx">The value of <c>rcx</c>.</param>
    /// <returns>
    ///     The values.
    /// </returns>
    public static ulong[] CreateRegisters(ulong rcx)
    {
        ulong[] registers = new ulong[16];
        registers[(int)Register.Rcx] = rcx;
        return registers;
    }

    /// <summary>
    ///     Writes a function that leaves its arguments on the stack and returns <see cref="CodeFunctions.ReturnValue"/>.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <returns>
    ///     The address of the function.
    /// </returns>
    public static Address WriteFunction(FixtureChild child)
    {
        // Has the plain return of a 64-bit function in a 32-bit child too, because the caller removes the arguments.
        return CodeFunctions.WriteFunction(child, is32Bit: false);
    }
}
