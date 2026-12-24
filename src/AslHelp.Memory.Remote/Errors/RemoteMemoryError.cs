using System.ComponentModel;
using System.Globalization;
using Windows.Win32.System.SystemInformation;

namespace AslHelp.Memory.Remote.Errors;

/// <summary>
///     Represents a failed call on another process, such as an open, a module listing or any call after the handle
///     closed.
/// </summary>
internal sealed record RemoteMemoryError : ResultError
{
    // Serves every call after Dispose with one instance, because a watcher can read a disposed instance every tick.
    private static readonly RemoteMemoryError _processClosed = new(SR.ProcessClosed);

    private RemoteMemoryError(string message)
    {
        Message = message;
    }

    /// <inheritdoc/>
    public override string Message { get; }

    /// <summary>
    ///     Creates the error for an address that a 32-bit process can't reach.
    /// </summary>
    public static RemoteMemoryError AddressAbove4GB(Address address)
    {
        return new(SR.FormatAddressAbove4GB(address));
    }

    /// <summary>
    ///     Creates the error for an allocation without enough free memory in reach.
    /// </summary>
    public static RemoteMemoryError AllocationOutOfReach(Address near, int size)
    {
        return new(SR.FormatAllocationOutOfReach(size, near));
    }

    /// <summary>
    ///     Creates the error for an allocation that failed.
    /// </summary>
    public static RemoteMemoryError AllocationRefused(Address near, int size, int win32Error)
    {
        return new(SR.FormatAllocationRefused(size, near, Reason(win32Error)));
    }

    /// <summary>
    ///     Creates the error for a process whose machine couldn't be found.
    /// </summary>
    public static RemoteMemoryError MachineNotFound(int processId, int win32Error)
    {
        return new(SR.FormatMachineNotFound(processId, Reason(win32Error)));
    }

    /// <summary>
    ///     Creates the error for a process whose machine doesn't have a built-in layout.
    /// </summary>
    public static RemoteMemoryError MachineNotMapped(int processId, IMAGE_FILE_MACHINE machine)
    {
        return new(SR.FormatMachineNotMapped(processId, ((ushort)machine).ToString("X4", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    ///     Creates the error for a process whose module list doesn't start with a module Windows can describe.
    /// </summary>
    public static RemoteMemoryError MainModuleNotListed()
    {
        return new(SR.MainModuleNotListed);
    }

    /// <summary>
    ///     Creates the error for a module list Windows refused.
    /// </summary>
    public static RemoteMemoryError ModulesUnavailable(int win32Error)
    {
        return new(SR.FormatModulesUnavailable(Reason(win32Error)));
    }

    /// <summary>
    ///     Returns the error for a call after <see cref="RemoteProcessMemory.Dispose"/>.
    /// </summary>
    public static RemoteMemoryError ProcessClosed()
    {
        return _processClosed;
    }

    /// <summary>
    ///     Creates the error for a process Windows refused to open for reads.
    /// </summary>
    public static RemoteMemoryError ProcessNotOpened(int processId, int win32Error)
    {
        return new(SR.FormatProcessNotOpened(processId, Reason(win32Error)));
    }

    /// <summary>
    ///     Creates the error for a region query Windows refused.
    /// </summary>
    public static RemoteMemoryError RegionsUnavailable(Address address, int win32Error)
    {
        return new(SR.FormatRegionsUnavailable(address, Reason(win32Error)));
    }

    /// <summary>
    ///     Creates the error for a release that failed.
    /// </summary>
    public static RemoteMemoryError ReleaseRefused(Address allocation, int win32Error)
    {
        return new(SR.FormatReleaseRefused(allocation, Reason(win32Error)));
    }

    /// <summary>
    ///     Creates the error for a thread whose instruction pointer couldn't be read or set.
    /// </summary>
    public static RemoteMemoryError ThreadContextUnavailable(int threadId, int win32Error)
    {
        return new(SR.FormatThreadContextUnavailable(threadId, Reason(win32Error)));
    }

    /// <summary>
    ///     Creates the error for a thread list that couldn't be read.
    /// </summary>
    public static RemoteMemoryError ThreadsUnavailable(int win32Error)
    {
        return new(SR.FormatThreadsUnavailable(Reason(win32Error)));
    }

    /// <summary>
    ///     Creates the error for a process that refused a handle with the rights to write.
    /// </summary>
    public static RemoteMemoryError WriteHandleRefused(int win32Error)
    {
        return new(SR.FormatWriteHandleRefused(Reason(win32Error)));
    }

    private static string Reason(int win32Error)
    {
        return new Win32Exception(win32Error).Message;
    }
}
