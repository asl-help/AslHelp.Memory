using System;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.Debug;

namespace AslHelp.Memory.Remote.Win32;

/// <summary>
///     Represents the instruction pointer of suspended threads, which run under WOW64 or have the bitness of the host.
/// </summary>
/// <param name="isWow64">Whether the threads run under WOW64 and the host is 64-bit.</param>
internal readonly unsafe struct ThreadContext(
    bool isWow64)
{
    // Uses the sizes and offsets of CONTEXT in winnt.h by hand, because the generated struct exists only for a
    // specific CPU architecture. The flags select the control registers, which include the instruction pointer.
    private const uint ControlFlags32 = 0x0001_0001;
    private const uint ControlFlags64 = 0x0010_0001;
    private const int EipOffset = 0xB8;
    private const int Flags32Offset = 0;
    private const int Flags64Offset = 0x30;
    private const int RipOffset = 0xF8;

    // Matches the alignment Windows demands for a 64-bit CONTEXT, because it saves XMM registers there.
    private const int Alignment = 16;

    // Matches the size of the 64-bit CONTEXT in winnt.h, which has room for the 32-bit CONTEXT too.
    private const int Size = 1232;

    private readonly bool _isWow64 = isWow64;

    /// <summary>
    ///     Reads the instruction pointer of a suspended thread.
    /// </summary>
    /// <param name="thread">The thread, opened with <c>THREAD_GET_CONTEXT</c>.</param>
    /// <param name="instructionPointer">The instruction pointer, or zero after a failure.</param>
    /// <param name="win32Error">The Win32 error code of the failed call, or 0 on success.</param>
    /// <returns>
    ///     <see langword="true"/> if the instruction pointer was read, or <see langword="false"/> after a failure.
    /// </returns>
    public bool TryReadInstructionPointer(SafeHandle thread, out Address instructionPointer, out int win32Error)
    {
        return TryAccess(thread, null, out instructionPointer, out win32Error);
    }

    /// <summary>
    ///     Sets the instruction pointer of a suspended thread.
    /// </summary>
    /// <param name="thread">The thread, opened with <c>THREAD_GET_CONTEXT</c> and <c>THREAD_SET_CONTEXT</c>.</param>
    /// <param name="instructionPointer">The new instruction pointer, below 4 GB for a 32-bit thread.</param>
    /// <param name="win32Error">The Win32 error code of the failed call, or 0 on success.</param>
    /// <returns>
    ///     <see langword="true"/> if the instruction pointer was set, or <see langword="false"/> after a failure.
    /// </returns>
    public bool TryWriteInstructionPointer(SafeHandle thread, Address instructionPointer, out int win32Error)
    {
        return TryAccess(thread, instructionPointer, out _, out win32Error);
    }

    // Reads the context before a write too, because a write sets every control register.
    private bool TryAccess(SafeHandle thread, Address? replacement, out Address current, out int win32Error)
    {
        bool success = _isWow64
            ? AccessWow64(thread, replacement, out current)
            : AccessNative(thread, replacement, out current);

        win32Error = success ? 0 : Marshal.GetLastWin32Error();
        return success;
    }

    private static bool AccessNative(SafeHandle thread, Address? replacement, out Address current)
    {
        bool is64Bit = IntPtr.Size == sizeof(ulong);
        current = default;

        byte* buffer = stackalloc byte[Size + Alignment];
        byte* context = (byte*)(((nuint)buffer + Alignment - 1) & ~(nuint)(Alignment - 1));

        *(uint*)(context + (is64Bit ? Flags64Offset : Flags32Offset)) = is64Bit ? ControlFlags64 : ControlFlags32;

        if (!NativeMethods.GetThreadContext(thread, context))
        {
            return false;
        }

        nuint* instructionPointer = (nuint*)(context + (is64Bit ? RipOffset : EipOffset));
        current = new(*instructionPointer);

        if (replacement is not { } address)
        {
            return true;
        }

        *instructionPointer = (nuint)address.Value;
        return NativeMethods.SetThreadContext(thread, context);
    }

    private static bool AccessWow64(SafeHandle thread, Address? replacement, out Address current)
    {
        WOW64_CONTEXT context = new() { ContextFlags = WOW64_CONTEXT_FLAGS.WOW64_CONTEXT_CONTROL };
        bool success = PInvoke.Wow64GetThreadContext(thread, ref context);
        current = new(context.Eip);

        if (!success || replacement is not { } address)
        {
            return success;
        }

        context.Eip = (uint)address.Value;
        return PInvoke.Wow64SetThreadContext(thread, context);
    }
}
