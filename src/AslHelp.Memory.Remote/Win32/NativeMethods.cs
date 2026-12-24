using System.Runtime.InteropServices;

namespace AslHelp.Memory.Remote.Win32;

/// <summary>
///     Provides the Windows functions the generated bindings leave out.
/// </summary>
/// <remarks>
///     The generator emits these functions only for a specific CPU architecture, because
///     <c>MEMORY_BASIC_INFORMATION</c> and <c>CONTEXT</c> differ between 32-bit and 64-bit hosts.
/// </remarks>
internal static class NativeMethods
{
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern unsafe bool GetThreadContext(SafeHandle thread, void* context);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern unsafe bool SetThreadContext(SafeHandle thread, void* context);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern unsafe nuint VirtualQueryEx(
        SafeHandle process,
        void* address,
        out MemoryBasicInformation buffer,
        nuint length);
}
