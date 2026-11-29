using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Windows.Win32;
using Windows.Win32.System.Memory;

namespace AslHelp.Memory.Remote.Win32;

/// <summary>
///     Represents the pages of a range made writable one page at a time, so each page gets its own protection back.
/// </summary>
/// <remarks>
///     One call over a range changes every page but returns only the first page's old protection. Putting that one back
///     on every page would leave a read-only page that follows a writable one writable for good. The list of changed
///     pages is created with the first changed page, so a write that changes none allocates nothing.
/// </remarks>
[SupportedOSPlatform("windows")]
internal unsafe struct PageProtection
{
    private const int PageSize = 0x1000;

    private readonly SafeHandle _process;

    private List<(nuint Page, PAGE_PROTECTION_FLAGS Previous)>? _changed;

    private PageProtection(SafeHandle process)
    {
        _process = process;
    }

    /// <summary>
    ///     Makes every page a range touches writable and keeps the execute right of each page.
    /// </summary>
    /// <remarks>
    ///     A page a write already reaches stays as it is. A refusal puts back the pages already changed.
    /// </remarks>
    /// <param name="process">The target, opened with the rights to query and change protection.</param>
    /// <param name="address">The first byte of the range.</param>
    /// <param name="size">The number of bytes in the range.</param>
    /// <param name="changed">The pages that were changed, if every page is writable.</param>
    /// <param name="win32Error">The Win32 error code for the page the system refused, if one was refused.</param>
    /// <returns>
    ///     <see langword="true"/> if every page is writable; otherwise, <see langword="false"/>.
    /// </returns>
    public static bool TryMakeWritable(
        SafeHandle process,
        nuint address,
        int size,
        out PageProtection changed,
        out int win32Error)
    {
        changed = new(process);
        win32Error = 0;

        nuint end = address + (nuint)size;

        for (nuint page = address & ~(nuint)(PageSize - 1); page < end; page += PageSize)
        {
            if (NativeMethods.VirtualQueryEx(process, (void*)page, out var info, (nuint)sizeof(MemoryBasicInformation)) == 0)
            {
                win32Error = Marshal.GetLastWin32Error();
                _ = changed.TryRestore(out _, out _);

                return false;
            }

            if (Writable(info.Protect) is not { } wanted)
            {
                continue;
            }

            if (!PInvoke.VirtualProtectEx(process, (void*)page, PageSize, wanted, out var previous))
            {
                win32Error = Marshal.GetLastWin32Error();
                _ = changed.TryRestore(out _, out _);

                return false;
            }

            (changed._changed ??= []).Add((page, previous));
        }

        return true;
    }

    /// <summary>
    ///     Puts each changed page's own protection back.
    /// </summary>
    /// <remarks>
    ///     Every page is tried even after one is refused, so one refusal leaves only that page changed.
    /// </remarks>
    /// <param name="refusedAt">The first page the system refused, or zero if none was refused.</param>
    /// <param name="win32Error">The Win32 error code for that page.</param>
    /// <returns>
    ///     <see langword="true"/> if every page got its protection back; otherwise, <see langword="false"/>.
    /// </returns>
    public bool TryRestore(out nuint refusedAt, out int win32Error)
    {
        refusedAt = 0;
        win32Error = 0;

        if (_changed is null)
        {
            return true;
        }

        foreach (var (page, previous) in _changed)
        {
            if (!PInvoke.VirtualProtectEx(_process, (void*)page, PageSize, previous, out _) && refusedAt == 0)
            {
                win32Error = Marshal.GetLastWin32Error();
                refusedAt = page;
            }
        }

        _changed = null;

        return refusedAt == 0;
    }

    // Returns the writable protection that keeps the execute right and the modifiers, because a thread can run the code
    // on the page during the write, or null for a page a write already reaches, a copy-on-write page included.
    private static PAGE_PROTECTION_FLAGS? Writable(PAGE_PROTECTION_FLAGS current)
    {
        const PAGE_PROTECTION_FLAGS Modifiers =
            PAGE_PROTECTION_FLAGS.PAGE_GUARD | PAGE_PROTECTION_FLAGS.PAGE_NOCACHE | PAGE_PROTECTION_FLAGS.PAGE_WRITECOMBINE;

        var basic = current & ~Modifiers;

        if (basic is PAGE_PROTECTION_FLAGS.PAGE_READWRITE
            or PAGE_PROTECTION_FLAGS.PAGE_WRITECOPY
            or PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_READWRITE
            or PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_WRITECOPY)
        {
            return null;
        }

        var writable = basic is PAGE_PROTECTION_FLAGS.PAGE_EXECUTE or PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_READ
            ? PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_READWRITE
            : PAGE_PROTECTION_FLAGS.PAGE_READWRITE;

        return writable | (current & Modifiers);
    }
}
