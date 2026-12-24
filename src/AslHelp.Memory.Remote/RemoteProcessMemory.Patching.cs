using AslHelp.Memory.Remote.Errors;
using AslHelp.Memory.Remote.Threads;
using AslHelp.Memory.Remote.Win32;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Memory;

namespace AslHelp.Memory.Remote;

public sealed partial class RemoteProcessMemory
{
    // Matches the granularity Windows aligns the address of an allocation to.
    private const long Granularity = 0x1_0000;

    // Stays one step of the granularity under the 2 GB of a 32-bit displacement, because the displacement counts from
    // the end of its instruction, up to 15 bytes past the address.
    private const long Reach = int.MaxValue - Granularity;

    /// <inheritdoc/>
    /// <remarks>
    ///     The memory is taken from the free block nearest to <paramref name="near"/>.
    /// </remarks>
    public unsafe Result<Address> Allocate(Address near, int size)
    {
        if (_handle.IsClosed)
        {
            return RemoteMemoryError.ProcessClosed();
        }

        try
        {
            if (OpenForWrites(out var writeHandle) is { } refusal)
            {
                return refusal;
            }

            foreach (long block in FreeBlocks(near, size))
            {
                void* allocation = PInvoke.VirtualAllocEx(
                    writeHandle,
                    (void*)block,
                    (nuint)size,
                    VIRTUAL_ALLOCATION_TYPE.MEM_COMMIT | VIRTUAL_ALLOCATION_TYPE.MEM_RESERVE,
                    PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_READWRITE);

                if (allocation is not null)
                {
                    return new Address((ulong)allocation);
                }

                // Tries the next block after ERROR_INVALID_ADDRESS, because another allocation can take the block after
                // the query.
                int error = Marshal.GetLastWin32Error();
                if ((WIN32_ERROR)error != WIN32_ERROR.ERROR_INVALID_ADDRESS)
                {
                    return RemoteMemoryError.AllocationRefused(near, size, error);
                }
            }

            // Queries once more to separate an exited target from one without free memory, because every query of an
            // exited target fails.
            return TryQueryBlock(Granularity, out _, out _, out _)
                ? RemoteMemoryError.AllocationOutOfReach(near, size)
                : RemoteMemoryError.AllocationRefused(near, size, Marshal.GetLastWin32Error());
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
    }

    /// <inheritdoc/>
    public unsafe Result Release(Address allocation)
    {
        if (_handle.IsClosed)
        {
            return RemoteMemoryError.ProcessClosed();
        }

        try
        {
            if (OpenForWrites(out var writeHandle) is { } refusal)
            {
                return refusal;
            }

            // Fails before the call for an address above 4 GB in a 32-bit host, because it doesn't fit a pointer there.
            if (!allocation.TryToHostPointer(out _))
            {
                return RemoteMemoryError.AddressAbove4GB(allocation);
            }

            // Takes a size of 0, because Windows releases an allocation only as a whole.
            return PInvoke.VirtualFreeEx(writeHandle, (void*)allocation.Value, 0, VIRTUAL_FREE_TYPE.MEM_RELEASE)
                ? Result.Ok()
                : RemoteMemoryError.ReleaseRefused(allocation, Marshal.GetLastWin32Error());
        }
        catch (ObjectDisposedException)
        {
            // Fails like a closed handle, because Dispose on another thread can close it after the check.
            return RemoteMemoryError.ProcessClosed();
        }
    }

    /// <inheritdoc/>
    public Result<IThreadSuspension> SuspendThreads()
    {
        return _handle.IsClosed
            ? RemoteMemoryError.ProcessClosed()
            : RemoteThreadSuspension.Create(_processId, _is32Bit, _isWow64);
    }

    // Returns the free addresses in reach that have room for the size, the nearest first.
    private IEnumerable<long> FreeBlocks(Address near, int size)
    {
        long origin = (long)Math.Min(near.Value, long.MaxValue - Reach);
        long start = AlignDown(origin);

        // Leaves out the first 64 KB, because Windows never allocates there.
        long lowest = Math.Max(Granularity, origin - Reach);
        long end = Math.Min(_is32Bit ? uint.MaxValue + 1L : long.MaxValue, origin + Reach);

        long? below = FindBelow(Math.Min(start, AlignDown(end - size)), lowest, size);
        long? above = FindAbove(start + Granularity, end, size);

        while (true)
        {
            if (below is { } low && (above is null || origin - low <= above - origin))
            {
                yield return low;
                below = FindBelow(low - Granularity, lowest, size);
            }
            else if (above is { } high)
            {
                yield return high;
                above = FindAbove(high + Granularity, end, size);
            }
            else
            {
                yield break;
            }
        }
    }

    private long? FindBelow(long address, long lowest, int size)
    {
        while (address >= lowest)
        {
            if (!TryQueryBlock(address, out long start, out long end, out bool isFree))
            {
                // Moves down in the smallest step, because VirtualQueryEx fails above the top of user memory.
                address -= Granularity;
                continue;
            }

            long block = Math.Min(address, AlignDown(end - size));
            if (isFree && block >= Math.Max(start, lowest))
            {
                return block;
            }

            address = AlignDown(start - 1);
        }

        return null;
    }

    private long? FindAbove(long address, long highest, int size)
    {
        while (address + size <= highest && TryQueryBlock(address, out _, out long end, out bool isFree))
        {
            if (isFree && address + size <= end)
            {
                return address;
            }

            address = AlignDown(end + Granularity - 1);
        }

        return null;
    }

    private unsafe bool TryQueryBlock(long address, out long start, out long end, out bool isFree)
    {
        bool success = NativeMethods.VirtualQueryEx(_handle, (void*)address, out var info, (nuint)sizeof(MemoryBasicInformation)) != 0;

        start = (long)info.BaseAddress;
        end = start + (long)info.RegionSize;
        isFree = info.State == VIRTUAL_ALLOCATION_TYPE.MEM_FREE;

        return success;
    }

    private static long AlignDown(long address)
    {
        return address & ~(Granularity - 1);
    }
}
