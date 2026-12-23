using AslHelp.Memory.Errors;
using AslHelp.Memory.Remote.Errors;
using AslHelp.Memory.Remote.Win32;
using Microsoft.Win32.SafeHandles;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Diagnostics.ToolHelp;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote.Threads;

/// <summary>
///     Represents the suspended threads of another running Windows process.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class RemoteThreadSuspension : IThreadSuspension
{
    private const THREAD_ACCESS_RIGHTS Access =
        THREAD_ACCESS_RIGHTS.THREAD_GET_CONTEXT
        | THREAD_ACCESS_RIGHTS.THREAD_QUERY_LIMITED_INFORMATION
        | THREAD_ACCESS_RIGHTS.THREAD_SET_CONTEXT
        | THREAD_ACCESS_RIGHTS.THREAD_SUSPEND_RESUME;

    private readonly ThreadContext _context;
    private readonly bool _is32Bit;
    private readonly bool _isWow64;
    private readonly List<(int Id, SafeFileHandle Handle)> _threads = [];

    private RemoteThreadSuspension(bool is32Bit, bool isWow64)
    {
        _context = new(isWow64);
        _is32Bit = is32Bit;
        _isWow64 = isWow64;
    }

    /// <summary>
    ///     Suspends every thread of a process.
    /// </summary>
    /// <param name="processId">The ID of the process.</param>
    /// <param name="is32Bit">Whether the process or the host is 32-bit.</param>
    /// <param name="isWow64">Whether the process runs under WOW64 and the host is 64-bit.</param>
    /// <returns>
    ///     The suspension, or the error of the thread list or of a thread that couldn't be suspended.
    /// </returns>
    public static Result<IThreadSuspension> Create(uint processId, bool is32Bit, bool isWow64)
    {
        RemoteThreadSuspension suspension = new(is32Bit, isWow64);

        if (suspension.SuspendAll(processId) is { } error)
        {
            suspension.Dispose();
            return error;
        }

        return suspension;
    }

    /// <inheritdoc/>
    public Result<bool> IsAnyThreadIn(MemoryRange range)
    {
        foreach (var (id, thread) in _threads)
        {
            if (!_context.TryReadInstructionPointer(thread, out var current, out int error))
            {
                return RemoteMemoryError.ThreadContextUnavailable(id, error);
            }

            if (range.Contains(current))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public Result MoveThreads(Address oldAddress, Address newAddress)
    {
        foreach (var (id, thread) in _threads)
        {
            if (!_context.TryReadInstructionPointer(thread, out var current, out int error))
            {
                return RemoteMemoryError.ThreadContextUnavailable(id, error);
            }

            if (current != oldAddress)
            {
                continue;
            }

            // Fails before the call, because the write would only keep the low 4 bytes of the address.
            if (_is32Bit && newAddress.Value > uint.MaxValue)
            {
                return RemoteMemoryError.AddressAbove4GB(newAddress);
            }

            if (!_context.TryWriteInstructionPointer(thread, newAddress, out error))
            {
                return RemoteMemoryError.ThreadContextUnavailable(id, error);
            }
        }

        return Result.Ok();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var (_, thread) in _threads)
        {
            _ = PInvoke.ResumeThread(thread);
            thread.Dispose();
        }

        // Empties the list, because a second Dispose would resume threads that something else suspended.
        _threads.Clear();
    }

    /// <summary>
    ///     Checks whether a thread was opened and belongs to a process. Runs right after the open.
    /// </summary>
    /// <param name="processId">The ID of the process that should have the thread.</param>
    /// <param name="thread">The handle of the thread.</param>
    /// <returns>
    ///     The error of the open. <see cref="WIN32_ERROR.ERROR_INVALID_PARAMETER"/> when the process doesn't have the thread.
    /// </returns>
    internal static WIN32_ERROR ReadOpenError(uint processId, SafeFileHandle thread)
    {
        uint ownerId = thread.IsInvalid ? 0 : PInvoke.GetProcessIdOfThread(thread);

        if (ownerId == 0)
        {
            return (WIN32_ERROR)Marshal.GetLastWin32Error();
        }

        // Treats a thread of another process like one that doesn't exist, because Windows can reuse the ID of an exited
        // thread in any process.
        return ownerId == processId ? WIN32_ERROR.ERROR_SUCCESS : WIN32_ERROR.ERROR_INVALID_PARAMETER;
    }

    private ResultError? SuspendAll(uint processId)
    {
        HashSet<uint> known = [];
        HashSet<uint> denied = [];
        List<SafeFileHandle> exited = [];

        try
        {
            bool isDone;

            // Lists the threads until every listed thread is known, because a thread that still runs can start another.
            do
            {
                if (SuspendUnknown(processId, known, denied, exited, out isDone) is { } error)
                {
                    return error;
                }
            } while (!isDone);

            return null;
        }
        finally
        {
            foreach (var thread in exited)
            {
                thread.Dispose();
            }
        }
    }

    private unsafe ResultError? SuspendUnknown(uint processId, HashSet<uint> known, HashSet<uint> denied, List<SafeFileHandle> exited, out bool isDone)
    {
        isDone = true;

        using var snapshot = PInvoke.CreateToolhelp32Snapshot_SafeHandle(CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPTHREAD, 0);
        THREADENTRY32 entry = new() { dwSize = (uint)sizeof(THREADENTRY32) };

        if (snapshot.IsInvalid || !PInvoke.Thread32First(snapshot, ref entry))
        {
            return RemoteMemoryError.ThreadsUnavailable(Marshal.GetLastWin32Error());
        }

        do
        {
            // Filters by process, because Windows lists the threads of every process.
            if (entry.th32OwnerProcessID != processId || known.Contains(entry.th32ThreadID))
            {
                continue;
            }

            isDone = false;

            if (Suspend(processId, entry.th32ThreadID, known, denied, exited) is { } error)
            {
                return error;
            }
        } while (PInvoke.Thread32Next(snapshot, ref entry));

        return null;
    }

    // Returns null for a thread that exited too, because it can't run any code. Each call fails with its own error for
    // such a thread. An ID becomes known only while its handle is open, because Windows reuses the ID of an exited
    // thread for a new thread once every handle is closed.
    private ThreadNotSuspendedError? Suspend(uint processId, uint threadId, HashSet<uint> known, HashSet<uint> denied, List<SafeFileHandle> exited)
    {
        int id = (int)threadId;
        var thread = PInvoke.OpenThread_SafeHandle(Access, false, threadId);
        var openError = ReadOpenError(processId, thread);

        if (openError != WIN32_ERROR.ERROR_SUCCESS)
        {
            thread.Dispose();

            // Returns an error only when the open is denied twice, because the ID can belong to a protected thread of
            // another process after the first list.
            bool isIgnored = openError == WIN32_ERROR.ERROR_INVALID_PARAMETER
                || (openError == WIN32_ERROR.ERROR_ACCESS_DENIED && denied.Add(threadId));

            return isIgnored ? null : NotSuspended(id, (int)openError);
        }

        known.Add(threadId);

        if ((_isWow64 ? PInvoke.Wow64SuspendThread(thread) : PInvoke.SuspendThread(thread)) == uint.MaxValue)
        {
            int suspendError = Marshal.GetLastWin32Error();
            exited.Add(thread);

            return (WIN32_ERROR)suspendError == WIN32_ERROR.ERROR_ACCESS_DENIED ? null : NotSuspended(id, suspendError);
        }

        // Reads the context once, because SuspendThread returns before the thread stops and GetThreadContext waits until
        // it has stopped.
        if (!_context.TryReadInstructionPointer(thread, out _, out int contextError))
        {
            _ = PInvoke.ResumeThread(thread);
            exited.Add(thread);

            return (WIN32_ERROR)contextError == WIN32_ERROR.ERROR_GEN_FAILURE ? null : NotSuspended(id, contextError);
        }

        _threads.Add((id, thread));
        return null;
    }

    private static ThreadNotSuspendedError NotSuspended(int threadId, int win32Error)
    {
        return new(threadId, Win32Error.FromCode(win32Error));
    }
}
