using Microsoft.Win32.SafeHandles;
using System;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.System.SystemInformation;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote.Win32;

/// <summary>
///     Provides the machine a process runs on.
/// </summary>
internal static class ProcessMachine
{
    /// <summary>
    ///     Returns the machine of a process from the WOW64 flag of <c>IsWow64Process</c>.
    /// </summary>
    /// <param name="isWow64">Whether the process runs under WOW64.</param>
    /// <param name="is64BitOperatingSystem">Whether Windows is a 64-bit system.</param>
    /// <returns>
    ///     <c>IMAGE_FILE_MACHINE_I386</c> for a WOW64 process or a 32-bit system, or <c>IMAGE_FILE_MACHINE_AMD64</c>
    ///     otherwise.
    /// </returns>
    public static IMAGE_FILE_MACHINE FromWow64Flag(bool isWow64, bool is64BitOperatingSystem)
    {
        // Treats every machine as x86 or x64, because Windows before version 1709 runs WOW64 only for x86 code.
        return isWow64 || !is64BitOperatingSystem
            ? IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386
            : IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_AMD64;
    }

    /// <summary>
    ///     Returns the machine of a process from the 2 machines of <c>IsWow64Process2</c>.
    /// </summary>
    /// <param name="processMachine">The machine of the process, or <c>IMAGE_FILE_MACHINE_UNKNOWN</c> outside WOW64.</param>
    /// <param name="nativeMachine">The native machine of Windows.</param>
    /// <returns>
    ///     <paramref name="processMachine"/> for a WOW64 process, or <paramref name="nativeMachine"/> otherwise.
    /// </returns>
    public static IMAGE_FILE_MACHINE FromWow64Machines(IMAGE_FILE_MACHINE processMachine, IMAGE_FILE_MACHINE nativeMachine)
    {
        // Takes the native machine for a process outside WOW64, because IsWow64Process2 reports UNKNOWN for it.
        return processMachine == IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_UNKNOWN ? nativeMachine : processMachine;
    }

    /// <summary>
    ///     Returns the processor architecture of a machine.
    /// </summary>
    /// <param name="machine">The machine, as an <c>IMAGE_FILE_MACHINE_*</c> constant.</param>
    /// <returns>
    ///     The processor architecture, or <see langword="null"/> if <see cref="Architecture"/> doesn't have a member for
    ///     <paramref name="machine"/>.
    /// </returns>
    public static Architecture? ToArchitecture(IMAGE_FILE_MACHINE machine)
    {
        return machine switch
        {
            IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386 => Architecture.X86,
            IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_AMD64 => Architecture.X64,
            IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARMNT => Architecture.Arm,
            IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARM64 => Architecture.Arm64,
            _ => null,
        };
    }

    /// <summary>
    ///     Finds the machine whose code a process runs.
    /// </summary>
    /// <remarks>
    ///     The machine of an x64 process under emulation on Arm64 Windows is x64, because the process runs x64 code.
    /// </remarks>
    /// <param name="process">The process, opened with <c>PROCESS_QUERY_INFORMATION</c>.</param>
    /// <param name="machine">The machine, as an <c>IMAGE_FILE_MACHINE_*</c> constant.</param>
    /// <param name="win32Error">The Win32 error code of the failed call, or 0 on success.</param>
    /// <returns>
    ///     <see langword="true"/> if Windows reported the machine, or <see langword="false"/> if the calls failed.
    /// </returns>
    public static unsafe bool TryRead(SafeFileHandle process, out IMAGE_FILE_MACHINE machine, out int win32Error)
    {
        win32Error = 0;

        // Queries the machine of the process first, because IsWow64Process2 reports an x64 process under emulation
        // as a native Arm64 process. GetProcessInformation fails for this information class before Windows build 22000.
        PROCESS_MACHINE_INFORMATION information;
        var bytes = new Span<byte>(&information, sizeof(PROCESS_MACHINE_INFORMATION));

        if (PInvoke.GetProcessInformation(process, PROCESS_INFORMATION_CLASS.ProcessMachineTypeInfo, bytes))
        {
            machine = information.ProcessMachine;
            return true;
        }

        // Falls back to IsWow64Process2 after any failure, because a machine that can be wrong is more useful than a
        // refusal. After a failure on Arm64 Windows 11, an x64 process under emulation then reads as Arm64.
        try
        {
            if (PInvoke.IsWow64Process2(process, out var processMachine, out var nativeMachine))
            {
                machine = FromWow64Machines(processMachine, nativeMachine);
                return true;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Uses IsWow64Process instead, because Windows before version 1709 doesn't export IsWow64Process2.
            return TryReadWow64(process, out machine, out win32Error);
        }

        win32Error = Marshal.GetLastWin32Error();
        machine = default;
        return false;
    }

    private static bool TryReadWow64(SafeFileHandle process, out IMAGE_FILE_MACHINE machine, out int win32Error)
    {
        win32Error = 0;

        if (!PInvoke.IsWow64Process(process, out var isWow64))
        {
            win32Error = Marshal.GetLastWin32Error();
            machine = default;
            return false;
        }

        machine = FromWow64Flag(isWow64, Environment.Is64BitOperatingSystem);
        return true;
    }
}
