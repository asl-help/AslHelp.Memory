using AslHelp.Memory.Remote.Win32;
using Microsoft.Win32.SafeHandles;
using NUnit.Framework;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote.Tests;

/// <summary>
///     Reads the state of a child's threads through its own thread handles.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ThreadProbe
{
    /// <summary>
    ///     Reads the instruction pointer of every thread.
    /// </summary>
    /// <param name="process">The child, whose threads are suspended.</param>
    /// <param name="isWow64">Whether the child is 32-bit and the host is 64-bit.</param>
    /// <returns>
    ///     The instruction pointers by thread ID.
    /// </returns>
    public static Dictionary<int, Address> InstructionPointers(Process process, bool isWow64)
    {
        ThreadContext context = new(isWow64);
        Dictionary<int, Address> pointers = [];

        foreach (int id in ThreadIds(process))
        {
            using var thread = Open(id, THREAD_ACCESS_RIGHTS.THREAD_GET_CONTEXT);
            bool success = context.TryReadInstructionPointer(thread, out var pointer, out int error);

            Assert.That(success, Is.True, $"The context of thread {id} failed with error {error}.");
            pointers.Add(id, pointer);
        }

        return pointers;
    }

    /// <summary>
    ///     Opens a thread and fails the test when it couldn't be opened.
    /// </summary>
    /// <param name="id">The ID of the thread.</param>
    /// <param name="rights">The rights of the handle.</param>
    /// <returns>
    ///     The open handle.
    /// </returns>
    public static SafeFileHandle Open(int id, THREAD_ACCESS_RIGHTS rights)
    {
        var thread = PInvoke.OpenThread_SafeHandle(rights, false, (uint)id);
        int error = Marshal.GetLastWin32Error();

        Assert.That(thread.IsInvalid, Is.False, $"Thread {id} failed to open with error {error}.");
        return thread;
    }

    /// <summary>
    ///     Reads the suspend count of every thread that isn't exiting.
    /// </summary>
    /// <param name="process">The child.</param>
    /// <param name="except">The ID of a thread to leave out.</param>
    /// <returns>
    ///     The suspend counts by thread ID.
    /// </returns>
    public static Dictionary<int, uint> SuspendCounts(Process process, int? except = null)
    {
        Dictionary<int, uint> counts = [];

        foreach (int id in ThreadIds(process))
        {
            if (id == except)
            {
                continue;
            }

            using var thread = Open(id, THREAD_ACCESS_RIGHTS.THREAD_SUSPEND_RESUME);

            // Raises the count and lowers it again, because Windows returns the count only from a change.
            uint count = PInvoke.SuspendThread(thread);

            if (count == uint.MaxValue)
            {
                // Leaves the thread out, because SuspendThread fails with this error while a thread exits.
                Assert.That((WIN32_ERROR)Marshal.GetLastWin32Error(), Is.EqualTo(WIN32_ERROR.ERROR_ACCESS_DENIED), $"Thread {id} failed to suspend.");
                continue;
            }

            _ = PInvoke.ResumeThread(thread);
            counts.Add(id, count);
        }

        return counts;
    }

    /// <summary>
    ///     Lists the IDs of a child's threads.
    /// </summary>
    /// <param name="process">The child.</param>
    /// <returns>
    ///     The IDs in the order Windows lists the threads.
    /// </returns>
    public static List<int> ThreadIds(Process process)
    {
        // Drops the threads the instance keeps from an earlier call.
        process.Refresh();

        List<int> ids = [];

        foreach (ProcessThread thread in process.Threads)
        {
            ids.Add(thread.Id);
        }

        return ids;
    }
}
