using System;
using System.ComponentModel;
using System.Diagnostics;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Represents a process of this computer, also after it has exited.
/// </summary>
/// <param name="Id">The process ID, which another process can get after the exit.</param>
/// <param name="StartTime">The start time as a Windows file time, which differs between processes with the same ID.</param>
internal readonly record struct ProcessIdentity(
    int Id,
    long StartTime)
{
    /// <summary>
    ///     Gets the process that this code runs in.
    /// </summary>
    public static ProcessIdentity Current { get; } = GetCurrent();

    /// <summary>
    ///     Checks whether the process is still running.
    /// </summary>
    /// <returns>
    ///     Whether it is running. A process that can't be opened counts as running.
    /// </returns>
    public bool IsRunning()
    {
        try
        {
            using var process = Process.GetProcessById(Id);

            // Reads the start time first, because it throws for a process that can't be opened. On .NET, HasExited returns
            // true for such a process.
            return process.StartTime.ToFileTimeUtc() == StartTime && !process.HasExited;
        }
        catch (ArgumentException)
        {
            // No process has the ID.
            return false;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // Counts a process that can't be opened as running, because a new patch on top of an old patch works, but
            // replacing the patch of a running process breaks its session. .NET throws InvalidOperationException for such a
            // process, as it does for a process that exited after the lookup.
            return true;
        }
    }

    private static ProcessIdentity GetCurrent()
    {
        using var process = Process.GetCurrentProcess();
        return new(process.Id, process.StartTime.ToFileTimeUtc());
    }
}
