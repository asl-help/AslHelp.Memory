using AslHelp.Logging;
using AslHelp.Memory.Errors;
using AslHelp.Memory.Remote.Errors;
using AslHelp.Memory.Remote.Win32;
using Microsoft.Win32.SafeHandles;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote;

public sealed partial class RemoteProcessMemory
{
    private const PROCESS_ACCESS_RIGHTS WriteAccess =
        PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_INFORMATION
        | PROCESS_ACCESS_RIGHTS.PROCESS_VM_OPERATION
        | PROCESS_ACCESS_RIGHTS.PROCESS_VM_WRITE;

    // Opens on the first call that needs the rights to write, because a process that doesn't grant them can still be read.
    private SafeFileHandle? _writeHandle;

    // Keeps the refusal of the write handle, because the rights of a process don't change and a write can run every tick.
    private ResultError? _writeHandleRefusal;

    /// <inheritdoc/>
    /// <remarks>
    ///     When Windows doesn't allow a write, like one to a read-only page, the call makes each page writable for the
    ///     write and puts its protection back after it. A code page keeps its execute right during the
    ///     write. The write flushes the instruction cache, so the target runs new code right away. When the process
    ///     refuses a handle with the rights to write, every later write returns that refusal without asking again.
    /// </remarks>
    public unsafe Result Write(Address address, ReadOnlySpan<byte> buffer)
    {
        if (_handle.IsClosed)
        {
            return RemoteMemoryError.ProcessClosed();
        }

        if (!address.TryToHostPointer(out nint pointer))
        {
            return new UnwritableError(address, buffer.Length);
        }

        if (buffer.IsEmpty)
        {
            return Result.Ok();
        }

        try
        {
            return OpenForWrites(out var writeHandle) is { } refusal
                ? refusal
                : WriteThrough(writeHandle, address, (void*)pointer, buffer);
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
    }

    private unsafe Result WriteThrough(SafeFileHandle writeHandle, Address address, void* pointer, ReadOnlySpan<byte> buffer)
    {
        // Tries the write as it is first, because a writable page doesn't need a protection change and code a
        // thread runs keeps its rights.
        if (PInvoke.WriteProcessMemory(writeHandle, pointer, buffer, out nuint written))
        {
            FlushCode(writeHandle, pointer, buffer.Length);
            return written == (nuint)buffer.Length ? Result.Ok() : WriteFailed(new(address, buffer.Length));
        }

        if (!PageProtection.TryMakeWritable(writeHandle, (nuint)pointer, buffer.Length, out var protection, out int protectError))
        {
            return WriteFailed(new(address, buffer.Length, Win32Error.FromCode(protectError)));
        }

        // Takes the error before the restore, because the restore overwrites it.
        bool success = PInvoke.WriteProcessMemory(writeHandle, pointer, buffer, out written);
        int writeError = success ? 0 : Marshal.GetLastWin32Error();

        if (!protection.TryRestore(out nuint refusedAt, out int restoreError))
        {
            _logger.Log(LogLevel.Warning, $"{SR.FormatLogPageStaysWritable(new Address(refusedAt), new Win32Exception(restoreError).Message)}");
        }

        if (!success)
        {
            return WriteFailed(new(address, buffer.Length, Win32Error.FromCode(writeError)));
        }

        FlushCode(writeHandle, pointer, buffer.Length);
        return written == (nuint)buffer.Length ? Result.Ok() : WriteFailed(new(address, buffer.Length));
    }

    // Flushes after every write, because a processor can still run the old bytes of code from its instruction cache.
    private static unsafe void FlushCode(SafeFileHandle writeHandle, void* pointer, int size)
    {
        // Calls with the raw handle, because the generated overload for a SafeHandle takes the range as a span of this
        // process.
        bool added = false;

        try
        {
            writeHandle.DangerousAddRef(ref added);
            _ = PInvoke.FlushInstructionCache((HANDLE)writeHandle.DangerousGetHandle(), pointer, (nuint)size);
        }
        finally
        {
            if (added)
            {
                writeHandle.DangerousRelease();
            }
        }
    }

    private UnwritableError WriteFailed(UnwritableError error)
    {
        _logger.Log(LogLevel.Trace, $"{SR.FormatLogWriteFailed(error.Message)}");
        return error;
    }

    // Returns the refusal of the handle, or null when it is open.
    private ResultError? OpenForWrites(out SafeFileHandle writeHandle)
    {
        writeHandle = null!;

        if (_writeHandleRefusal is { } refusal)
        {
            return refusal;
        }

        if (!TryOpenForWrites(out writeHandle, out int error))
        {
            _logger.Log(LogLevel.Debug, $"{SR.FormatLogWriteHandleRefused(new Win32Exception(error).Message)}");
            return _writeHandleRefusal = RemoteMemoryError.WriteHandleRefused(error);
        }

        return null;
    }

    private bool TryOpenForWrites(out SafeFileHandle writeHandle, out int win32Error)
    {
        win32Error = 0;

        if (Volatile.Read(ref _writeHandle) is { } open)
        {
            writeHandle = open;
            return true;
        }

        var opened = PInvoke.OpenProcess_SafeHandle(WriteAccess, false, _processId);
        if (opened.IsInvalid)
        {
            win32Error = Marshal.GetLastWin32Error();
            opened.Dispose();

            writeHandle = null!;
            return false;
        }

        // Keeps the handle of the first thread, because threads can write at the same time and Dispose only closes
        // that handle.
        if (Interlocked.CompareExchange(ref _writeHandle, opened, null) is { } other)
        {
            opened.Dispose();
            opened = other;
        }

        // Closes the handle again after a Dispose that ran during the open, because that Dispose didn't find a handle.
        if (_handle.IsClosed)
        {
            Interlocked.Exchange(ref _writeHandle, null)?.Dispose();
            throw new ObjectDisposedException(nameof(RemoteProcessMemory));
        }

        writeHandle = opened;
        return true;
    }
}
