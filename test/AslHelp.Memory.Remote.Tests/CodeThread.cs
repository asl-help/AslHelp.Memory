using Microsoft.Win32.SafeHandles;
using NUnit.Framework;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

/// <summary>
///     Represents a thread that a test started in a child to run code of its own.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class CodeThread : IDisposable
{
    private readonly SafeWaitHandle _handle;

    private CodeThread(int id, SafeWaitHandle handle)
    {
        Id = id;
        _handle = handle;
    }

    /// <summary>
    ///     Gets the ID of the thread.
    /// </summary>
    public int Id { get; }

    /// <summary>
    ///     Starts a thread in a child.
    /// </summary>
    /// <param name="process">The child.</param>
    /// <param name="code">The address the thread begins at.</param>
    /// <returns>
    ///     The running thread.
    /// </returns>
    /// <exception cref="Win32Exception">
    ///     The thread couldn't be started.
    /// </exception>
    public static CodeThread Start(Process process, Address code)
    {
        var handle = NativeMethods.CreateRemoteThread(process.SafeHandle, 0, 0, (nint)code, 0, 0, out uint id);

        return handle.IsInvalid ? throw new Win32Exception() : new((int)id, handle);
    }

    /// <summary>
    ///     Closes the handle, which doesn't end the thread.
    /// </summary>
    public void Dispose()
    {
        _handle.Dispose();
    }

    /// <summary>
    ///     Waits for the thread to exit and fails the test when it still runs after 10 s.
    /// </summary>
    /// <returns>
    ///     The exit code of the thread.
    /// </returns>
    /// <exception cref="Win32Exception">
    ///     The exit code couldn't be read.
    /// </exception>
    public uint WaitForExit()
    {
        const uint Signaled = 0;
        const uint Timeout = 10_000;

        Assert.That(NativeMethods.WaitForSingleObject(_handle, Timeout), Is.EqualTo(Signaled), $"Thread {Id} still runs.");

        return NativeMethods.GetExitCodeThread(_handle, out uint exitCode) ? exitCode : throw new Win32Exception();
    }
}

[SuppressMessage(
    "Interoperability",
    "SYSLIB1054:Use 'LibraryImportAttribute' instead of 'DllImportAttribute'",
    Justification = "The tests also target .NET Framework, which doesn't have the attribute.")]
file static class NativeMethods
{
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern SafeWaitHandle CreateRemoteThread(
        SafeHandle process,
        nint attributes,
        nuint stackSize,
        nint startAddress,
        nint parameter,
        uint creationFlags,
        out uint threadId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetExitCodeThread(SafeHandle thread, out uint exitCode);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern uint WaitForSingleObject(SafeHandle handle, uint milliseconds);
}
