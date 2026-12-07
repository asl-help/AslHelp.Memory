using AslHelp.Logging;
using AslHelp.Memory.Errors;
using AslHelp.Memory.Remote.Errors;
using AslHelp.Memory.Remote.Win32;
using Microsoft.Win32.SafeHandles;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Diagnostics.ToolHelp;
using Windows.Win32.System.Memory;
using Windows.Win32.System.ProcessStatus;
using Windows.Win32.System.SystemInformation;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote;

/// <summary>
///     Represents the memory of another running Windows process, with its regions and modules.
/// </summary>
/// <remarks>
///     <see cref="Open(Process, Logger)"/> opens a process for reads. The first write opens a second handle with the rights to write, so
///     a process that refuses them can still be read.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class RemoteProcessMemory : IMemory, IMemoryWriter, IMemoryRegions, IMemoryModules, IDisposable
{
    private const PROCESS_ACCESS_RIGHTS ReadAccess = PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_INFORMATION | PROCESS_ACCESS_RIGHTS.PROCESS_VM_READ;
    private const PROCESS_ACCESS_RIGHTS WriteAccess =
        PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_INFORMATION
        | PROCESS_ACCESS_RIGHTS.PROCESS_VM_OPERATION
        | PROCESS_ACCESS_RIGHTS.PROCESS_VM_WRITE;

    // The longest path the wide Windows APIs accept, in characters.
    private const int MaxPathLength = 32767;

    private readonly SafeFileHandle _handle;

    // Marks a 32-bit process on 64-bit Windows, whose 64-bit ntdll and WOW64 modules are loaded next to its own. Only
    // its 32-bit modules are listed, because a 4-byte pointer can't reach the others.
    private readonly bool _isWow64;

    private readonly Logger _logger;
    private readonly uint _processId;

    // Opens on the first write, because a process that refuses the rights to write can still be read.
    private SafeFileHandle? _writeHandle;

    // Keeps the refusal of the write handle, because the rights of a process don't change and a write can run every tick.
    private ResultError? _writeHandleRefusal;

    private RemoteProcessMemory(
        SafeFileHandle handle,
        uint processId,
        bool isWow64,
        MemoryLayout layout,
        Logger logger)
    {
        _handle = handle;
        _processId = processId;
        _isWow64 = isWow64;
        Layout = layout;
        _logger = logger;
    }

    /// <inheritdoc/>
    public MemoryLayout Layout { get; }

    /// <inheritdoc/>
    /// <remarks>
    ///     Windows lists the executable of a process first, so this is the first module it lists, as in
    ///     <see cref="Process.MainModule"/>. The module is kept once it was found. After a failure, the modules are listed
    ///     again.
    /// </remarks>
    public Result<MemoryModule> MainModule
    {
        get
        {
            // Checks the value as well, because the default Result<T> is a success with a null value.
            if (field is { IsOk: true, Value: not null } && !_handle.IsClosed)
            {
                return field;
            }

            return field = ReadMainModule();
        }
    }

    private ENUM_PROCESS_MODULES_EX_FLAGS ModuleFilter => _isWow64
        ? ENUM_PROCESS_MODULES_EX_FLAGS.LIST_MODULES_32BIT
        : ENUM_PROCESS_MODULES_EX_FLAGS.LIST_MODULES_ALL;

    /// <summary>
    ///     Opens a process for reads.
    /// </summary>
    /// <remarks>
    ///     The layout is the one <see cref="MemoryLayouts.FromArchitecture"/> returns for the machine whose code the
    ///     process runs. An x64 process under emulation on Arm64 Windows gets <see cref="MemoryLayouts.X64"/>.
    /// </remarks>
    /// <param name="process">The process to open.</param>
    /// <param name="logger">The logger for failed reads, writes and listings, or <see langword="null"/> to log nothing.</param>
    /// <returns>
    ///     The memory of the process, or the error if the process couldn't be opened, its machine couldn't be found or
    ///     its machine doesn't have a built-in layout.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="process"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     <paramref name="process"/> wasn't started, so it doesn't have an ID.
    /// </exception>
    public static Result<RemoteProcessMemory> Open(
        Process process,
        Logger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(process);

        return OpenCore(process, null, logger);
    }

    /// <summary>
    ///     Opens a process for reads with a given layout.
    /// </summary>
    /// <param name="process">The process to open.</param>
    /// <param name="layout">The layout of the process, taken as it is.</param>
    /// <param name="logger">The logger for failed reads, writes and listings, or <see langword="null"/> to log nothing.</param>
    /// <returns>
    ///     The memory of the process, or the error if the process couldn't be opened.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="layout"/> or <paramref name="process"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     <paramref name="process"/> wasn't started, so it doesn't have an ID.
    /// </exception>
    public static Result<RemoteProcessMemory> Open(
        Process process,
        MemoryLayout layout,
        Logger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(layout);

        return OpenCore(process, layout, logger);
    }

    /// <inheritdoc/>
    public unsafe Result Read(Address address, Span<byte> buffer)
    {
        if (_handle.IsClosed)
        {
            return RemoteMemoryError.ProcessClosed();
        }

        if (!address.TryToHostPointer(out nint pointer))
        {
            return new UnreadableError(address, buffer.Length);
        }

        if (buffer.IsEmpty)
        {
            return Result.Ok();
        }

        try
        {
            bool success = PInvoke.ReadProcessMemory(_handle, (void*)pointer, buffer, out nuint read);
            int win32Error = success ? 0 : Marshal.GetLastWin32Error();

            if (success && read == (nuint)buffer.Length)
            {
                return Result.Ok();
            }

            UnreadableError error = new(address, buffer.Length, success ? null : Win32Error.FromCode(win32Error));
            _logger.Log(LogLevel.Trace, $"{SR.FormatLogReadFailed(error.Message)}");

            return error;
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     A write that Windows refuses, like one to a read-only page, makes each page writable for the write and puts its
    ///     protection back after it. A code page keeps its execute right during the write. When the process refuses a
    ///     handle with the rights to write, every later write returns that refusal without asking again.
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
            if (_writeHandleRefusal is { } refusal)
            {
                return refusal;
            }

            if (!TryOpenForWrites(out var writeHandle, out int openError))
            {
                _logger.Log(LogLevel.Debug, $"{SR.FormatLogWriteHandleRefused(new Win32Exception(openError).Message)}");
                return _writeHandleRefusal = RemoteMemoryError.WriteHandleRefused(openError);
            }

            return WriteThrough(writeHandle, address, (void*)pointer, buffer);
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     A region with <c>PAGE_GUARD</c> or <c>PAGE_NOACCESS</c> reports <see cref="MemoryProtection.None"/>.
    /// </remarks>
    public Result<IReadOnlyList<MemoryRegion>> GetRegions(MemoryRange range)
    {
        if (_handle.IsClosed)
        {
            return RemoteMemoryError.ProcessClosed();
        }

        try
        {
            return ListRegions(range);
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     The modules come from a Toolhelp snapshot, which gives a 32-bit process the SysWOW64 paths of its system
    ///     modules. When Windows refuses the snapshot, the modules come from the process handle, which gives those modules
    ///     their System32 paths. A path longer than the 259 characters of the snapshot comes from the process handle.
    ///     A 32-bit process on 64-bit Windows lists only its 32-bit modules.
    /// </remarks>
    public Result<IReadOnlyList<MemoryModule>> GetModules()
    {
        if (_handle.IsClosed)
        {
            return RemoteMemoryError.ProcessClosed();
        }

        // Keeps the handle open for the raw calls, which take a HANDLE where Dispose can't reach it.
        bool added = false;

        try
        {
            _handle.DangerousAddRef(ref added);
            var process = (HANDLE)_handle.DangerousGetHandle();

            return GetSnapshotModules(process) is { } snapshotModules ? snapshotModules : GetModules(process, ModuleFilter);
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
        finally
        {
            if (added)
            {
                _handle.DangerousRelease();
            }
        }
    }

    /// <summary>
    ///     Closes the handles to the process.
    /// </summary>
    public void Dispose()
    {
        _handle.Dispose();
        Interlocked.Exchange(ref _writeHandle, null)?.Dispose();
    }

    private static Result<RemoteProcessMemory> OpenCore(Process process, MemoryLayout? layout, Logger? logger)
    {
        int id = process.Id;

        var handle = PInvoke.OpenProcess_SafeHandle(ReadAccess, false, (uint)id);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();

            return RemoteMemoryError.ProcessNotOpened(id, error);
        }

        // Finds the machine for a given layout too, because the module filter depends on it. A failed query leaves the
        // machine unknown, so a given layout still opens the process and the filter lists every module.
        bool machineFound = ProcessMachine.TryRead(handle, out var machine, out int win32Error);

        if (layout is null)
        {
            var found = machineFound ? FindLayout(id, machine) : RemoteMemoryError.MachineNotFound(id, win32Error);
            if (!found.TryUnwrap(out layout, out var layoutError))
            {
                handle.Dispose();

                return layoutError;
            }
        }

        // Marks a 32-bit process under a 64-bit host, because only a 64-bit host sees the 64-bit modules of WOW64.
        bool isWow64 = machineFound
            && Environment.Is64BitProcess
            && machine is IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386 or IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARMNT;

        return new RemoteProcessMemory(handle, (uint)id, isWow64, layout, logger ?? new Logger());
    }

    private static Result<MemoryLayout> FindLayout(int processId, IMAGE_FILE_MACHINE machine)
    {
        return ProcessMachine.ToArchitecture(machine) is { } architecture
            ? MemoryLayouts.FromArchitecture(architecture)
            : RemoteMemoryError.MachineNotMapped(processId, machine);
    }

    private unsafe Result WriteThrough(SafeFileHandle writeHandle, Address address, void* pointer, ReadOnlySpan<byte> buffer)
    {
        // Tries the write as it is first, because a writable page needs no protection change and code a thread runs
        // keeps its rights.
        if (PInvoke.WriteProcessMemory(writeHandle, pointer, buffer, out nuint written))
        {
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

        return written == (nuint)buffer.Length ? Result.Ok() : WriteFailed(new(address, buffer.Length));
    }

    private UnwritableError WriteFailed(UnwritableError error)
    {
        _logger.Log(LogLevel.Trace, $"{SR.FormatLogWriteFailed(error.Message)}");
        return error;
    }

    private Result<MemoryModule> ReadMainModule()
    {
        if (_handle.IsClosed)
        {
            return RemoteMemoryError.ProcessClosed();
        }

        // Keeps the handle open for the raw calls, which take a HANDLE where Dispose can't reach it.
        bool added = false;

        try
        {
            _handle.DangerousAddRef(ref added);

            return ReadMainModule((HANDLE)_handle.DangerousGetHandle(), ModuleFilter);
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
        finally
        {
            if (added)
            {
                _handle.DangerousRelease();
            }
        }
    }

    private unsafe Result<IReadOnlyList<MemoryRegion>> ListRegions(MemoryRange range)
    {
        // Matches ERROR_INVALID_PARAMETER, which Windows returns for an address above the top of user memory.
        const int InvalidParameter = 87;

        List<MemoryRegion> regions = [];
        var address = range.Start;

        // Checks with Contains, because End wraps to 0 for a range at the top of memory.
        while (range.Contains(address) && address.TryToHostPointer(out nint pointer))
        {
            if (NativeMethods.VirtualQueryEx(_handle, (void*)pointer, out var info, (nuint)sizeof(MemoryBasicInformation)) == 0)
            {
                int error = Marshal.GetLastWin32Error();

                // Ends the list at the top of user memory and fails on any other refusal, because a short list reads as a
                // scan that found nothing.
                if (error == InvalidParameter)
                {
                    _logger.Log(LogLevel.Debug, $"{SR.FormatLogRegionsEnded(address)}");
                    break;
                }

                return RemoteMemoryError.RegionsUnavailable(address, error);
            }

            Address start = new(info.BaseAddress);
            ulong size = info.RegionSize;

            if (info.State == VIRTUAL_ALLOCATION_TYPE.MEM_COMMIT)
            {
                regions.Add(new(new(start, size), ToProtection(info.Protect)));
            }

            var next = start + (long)size;
            if (next <= address)
            {
                break;
            }

            address = next;
        }

        return regions;
    }

    private unsafe List<MemoryModule>? GetSnapshotModules(HANDLE process)
    {
        // Matches ERROR_BAD_LENGTH, which Windows returns while the module list of the process changes.
        const int BadLength = 24;

        for (int attempt = 0; ; attempt++)
        {
            using var snapshot = PInvoke.CreateToolhelp32Snapshot_SafeHandle(
                CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPMODULE | CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPMODULE32,
                _processId);

            MODULEENTRY32W entry = new() { dwSize = (uint)sizeof(MODULEENTRY32W) };

            if (!snapshot.IsInvalid && PInvoke.Module32FirstW(snapshot, ref entry))
            {
                return ReadSnapshot(process, snapshot, ref entry, _isWow64);
            }

            int error = Marshal.GetLastWin32Error();

            // Tries a second snapshot after a changing list and leaves any other refusal to the process handle, because
            // Windows refuses the snapshot while a process starts.
            if (error != BadLength || attempt > 0)
            {
                _logger.Log(LogLevel.Debug, $"{SR.FormatLogModuleSnapshotRefused(new Win32Exception(error).Message)}");
                return null;
            }
        }
    }

    private static unsafe List<MemoryModule> ReadSnapshot(
        HANDLE process,
        SafeHandle snapshot,
        ref MODULEENTRY32W entry,
        bool wow64)
    {
        // Matches the size of szExePath, which cuts a longer path short.
        const int SnapshotPathLength = 260;

        List<MemoryModule> modules = [];
        char[]? text = null;

        try
        {
            do
            {
                MemoryRange range = new(new((ulong)entry.modBaseAddr), entry.modBaseSize);

                // Leaves out the 64-bit modules of a WOW64 process and the second entry of its executable, which the
                // snapshot lists with the 64-bit modules and again with the 32-bit ones. The snapshot takes both kinds,
                // because a snapshot of only the 32-bit modules gives them System32 paths instead of SysWOW64 ones.
                if (wow64 && (range.Start.Value > uint.MaxValue || HasModuleAt(modules, range.Start)))
                {
                    continue;
                }

                string path = entry.szExePath.ToString();

                // Takes a path that fills szExePath from the process handle, because the snapshot cut it short.
                if (path.Length >= SnapshotPathLength - 1)
                {
                    text ??= ArrayPool<char>.Shared.Rent(MaxPathLength);
                    path = GetFileName(process, (HMODULE)(nint)entry.modBaseAddr, text) ?? path;
                }

                modules.Add(new(entry.szModule.ToString(), path, range));
            } while (PInvoke.Module32NextW(snapshot, ref entry));
        }
        finally
        {
            if (text is not null)
            {
                ArrayPool<char>.Shared.Return(text);
            }
        }

        return modules;
    }

    private static bool HasModuleAt(List<MemoryModule> modules, Address start)
    {
        foreach (var module in modules)
        {
            if (module.Range.Start == start)
            {
                return true;
            }
        }

        return false;
    }

    private static unsafe Result<IReadOnlyList<MemoryModule>> GetModules(HANDLE process, ENUM_PROCESS_MODULES_EX_FLAGS filter)
    {
        HMODULE[] handles = [];
        uint needed = 0;

        do
        {
            if (needed > 0)
            {
                handles = new HMODULE[needed / sizeof(HMODULE)];
            }

            fixed (HMODULE* first = handles)
            {
                if (!PInvoke.EnumProcessModulesEx(
                    process,
                    first,
                    (uint)(handles.Length * sizeof(HMODULE)),
                    &needed,
                    filter))
                {
                    return RemoteMemoryError.ModulesUnavailable(Marshal.GetLastWin32Error());
                }
            }
        } while (needed > handles.Length * sizeof(HMODULE));

        int count = (int)(needed / sizeof(HMODULE));
        List<MemoryModule> modules = [];
        char[] text = ArrayPool<char>.Shared.Rent(MaxPathLength);

        try
        {
            for (int i = 0; i < count; i++)
            {
                if (Describe(process, handles[i], text) is { } module)
                {
                    modules.Add(module);
                }
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(text);
        }

        return modules;
    }

    private static unsafe Result<MemoryModule> ReadMainModule(HANDLE process, ENUM_PROCESS_MODULES_EX_FLAGS filter)
    {
        // Requests only one handle, so a later module is never taken when the first one can't be described.
        HMODULE first = default;
        uint needed;

        if (!PInvoke.EnumProcessModulesEx(process, &first, (uint)sizeof(HMODULE), &needed, filter))
        {
            return RemoteMemoryError.ModulesUnavailable(Marshal.GetLastWin32Error());
        }

        if (needed == 0)
        {
            return RemoteMemoryError.MainModuleNotListed();
        }

        char[] text = ArrayPool<char>.Shared.Rent(MaxPathLength);

        try
        {
            return Describe(process, first, text) is { } module ? module : RemoteMemoryError.MainModuleNotListed();
        }
        finally
        {
            ArrayPool<char>.Shared.Return(text);
        }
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

        // Keeps the handle of the first thread, because two threads can write at once and only one handle gets disposed.
        if (Interlocked.CompareExchange(ref _writeHandle, opened, null) is { } other)
        {
            opened.Dispose();
            opened = other;
        }

        // Closes the handle again after a Dispose that ran during the open, because that Dispose found no handle to close.
        if (_handle.IsClosed)
        {
            Interlocked.Exchange(ref _writeHandle, null)?.Dispose();
            throw new ObjectDisposedException(nameof(RemoteProcessMemory));
        }

        writeHandle = opened;
        return true;
    }

    private static unsafe MemoryModule? Describe(HANDLE process, HMODULE module, char[] text)
    {
        MODULEINFO info;
        if (!PInvoke.GetModuleInformation(process, module, &info, (uint)sizeof(MODULEINFO)))
        {
            return null;
        }

        string? path = GetFileName(process, module, text);

        // Takes the name from the path, because Windows can refuse the base name of a module that is still loading.
        string? name = GetBaseName(process, module, text) ?? System.IO.Path.GetFileName(path);
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        MemoryRange range = new(new((ulong)info.lpBaseOfDll), info.SizeOfImage);

        return new(name, path, range);
    }

    private static unsafe string? GetBaseName(HANDLE process, HMODULE module, char[] text)
    {
        fixed (char* first = text)
        {
            uint length = PInvoke.GetModuleBaseName(process, module, first, (uint)text.Length);
            return length == 0 ? null : new string(first, 0, (int)length);
        }
    }

    private static unsafe string? GetFileName(HANDLE process, HMODULE module, char[] text)
    {
        fixed (char* first = text)
        {
            uint length = PInvoke.GetModuleFileNameEx(process, module, first, (uint)text.Length);
            return length == 0 ? null : new string(first, 0, (int)length);
        }
    }

    private static MemoryProtection ToProtection(PAGE_PROTECTION_FLAGS flags)
    {
        const MemoryProtection ReadWrite = MemoryProtection.Read | MemoryProtection.Write;
        const MemoryProtection ReadExecute = MemoryProtection.Read | MemoryProtection.Execute;
        const MemoryProtection All = ReadWrite | MemoryProtection.Execute;

        if ((flags & PAGE_PROTECTION_FLAGS.PAGE_GUARD) != 0)
        {
            return MemoryProtection.None;
        }

        // Masks off PAGE_NOCACHE, PAGE_WRITECOMBINE and the other modifiers above the low byte.
        return (flags & (PAGE_PROTECTION_FLAGS)0xFF) switch
        {
            PAGE_PROTECTION_FLAGS.PAGE_READONLY => MemoryProtection.Read,
            PAGE_PROTECTION_FLAGS.PAGE_READWRITE or PAGE_PROTECTION_FLAGS.PAGE_WRITECOPY => ReadWrite,
            PAGE_PROTECTION_FLAGS.PAGE_EXECUTE => MemoryProtection.Execute,
            PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_READ => ReadExecute,
            PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_READWRITE or PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_WRITECOPY => All,
            _ => MemoryProtection.None,
        };
    }
}
