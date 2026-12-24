using NUnit.Framework;
using System;
using System.Runtime.Versioning;
using System.Threading;

namespace AslHelp.Memory.Remote.Tests;

/// <summary>
///     Calls the functions that the return capture tests patch.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ReturnTarget
{
    /// <summary>
    ///     Calls a function once on a new thread and waits for it.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="function">The address of the function, which has to leave its arguments on the stack.</param>
    /// <param name="argument">The value of <c>ecx</c>.</param>
    /// <param name="after">The code to run after the call.</param>
    /// <returns>
    ///     The value of <c>eax</c> at the end.
    /// </returns>
    public static uint Call(FixtureChild child, bool is32Bit, Address function, int argument, params byte[] after)
    {
        using var thread = CodeThread.Start(child.Process, WriteCaller(child, is32Bit, function, argument, after));
        return thread.WaitForExit();
    }

    /// <summary>
    ///     Encodes the instructions that add 1 to a number and then wait until a byte isn't 0 any more.
    /// </summary>
    /// <param name="is32Bit">Whether the code is 32-bit.</param>
    /// <param name="stop">The address of the byte.</param>
    /// <param name="started">The address of the number.</param>
    /// <returns>
    ///     The code, which changes <c>rax</c> and the flags.
    /// </returns>
    public static byte[] EncodeWait(bool is32Bit, Address stop, Address started)
    {
        return
        [
            .. CodeFunctions.LoadRax(is32Bit, started),
            0xF0, 0xFF, 0x00, // lock inc dword [rax]
            .. CodeFunctions.LoadRax(is32Bit, stop),
            0xF3, 0x90,       // pause
            0x80, 0x38, 0x00, // cmp byte [rax], 0
            0x74, 0xF9        // je to the pause
        ];
    }

    /// <summary>
    ///     Waits until as many calls as expected have run the code of <see cref="EncodeWait"/>.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="started">The address of the number that each call adds 1 to.</param>
    /// <param name="count">The expected number of calls.</param>
    public static void WaitForCount(FixtureChild child, Address started, int count)
    {
        bool hasStarted = SpinWait.SpinUntil(() => CodeFunctions.ReadInt32(child, started) == count, TimeSpan.FromSeconds(10));
        Assert.That(hasStarted, Is.True, "Not every call has started.");
    }

    /// <summary>
    ///     Writes a function that returns the <c>ecx</c> it is called with.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <returns>
    ///     The address of the function.
    /// </returns>
    public static Address WriteArgumentReturner(FixtureChild child)
    {
        byte[] code =
        [
            0x89, 0xC8,       // mov eax, ecx
            0x90, 0x90, 0x90, // 3 nops, so that the jump of a patch fits before the ret
            0xC3              // ret
        ];
        return CodeFunctions.Write(child, code);
    }

    /// <summary>
    ///     Writes a function that calls another one once.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="function">The address of the function to call, which has to leave its arguments on the stack.</param>
    /// <param name="argument">The value of <c>ecx</c>.</param>
    /// <param name="after">The code to run after the call.</param>
    /// <returns>
    ///     The address of the calling function.
    /// </returns>
    public static Address WriteCaller(FixtureChild child, bool is32Bit, Address function, int argument, params byte[] after)
    {
        byte[] code =
        [
            0xB9, .. BitConverter.GetBytes(argument), // mov ecx, argument
            .. CodeFunctions.LoadRax(is32Bit, function),
            0xFF, 0xD0,                               // call rax
            .. after,
            .. CodeFunctions.Return(is32Bit)
        ];
        return CodeFunctions.Write(child, code);
    }
}
