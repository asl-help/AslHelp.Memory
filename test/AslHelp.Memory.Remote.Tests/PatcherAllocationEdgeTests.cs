using AslHelp.Memory.Remote.Errors;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Windows.Win32;
using Windows.Win32.System.Memory;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class PatcherAllocationEdgeTests
{
    // Matches the granularity Windows aligns the address of an allocation to.
    private const int Granularity = 0x1_0000;

    private const int Size = 0x1000;

    // Allocations at both ends of user memory reach every byte, also with a size that isn't a multiple of 64 KB.
    [TestCase(0UL, Size)]
    [TestCase(0x10UL, Granularity + 1)]
    [TestCase(0x7FFF_0123UL, Granularity + 1)]
    [TestCase(0x7FFF_FFFE_FFFFUL, Size)]
    [TestCase(0x7FFF_FFFF_0000UL, Granularity + 1)]
    public void Allocate_NearTheEndsOfUserMemory_ReachesEveryByte(ulong near, int size)
    {
        using var child = FixtureChild.Start();

        var allocation = child.Memory.Allocate(new(near), size).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Math.Abs(allocation - new Address(near)), Is.LessThanOrEqualTo(int.MaxValue));
            Assert.That(Math.Abs(allocation + size - new Address(near)), Is.LessThanOrEqualTo(int.MaxValue));
            Assert.That(child.Memory.Write(allocation + size - 1, [0xC3]).IsOk, Is.True);
        }
    }

    // An address without user memory in reach is out of reach, not an overflow.
    [TestCase(0x8000_8000_0000UL)]
    [TestCase(0x7FFF_FFFF_FFFF_FFFFUL)]
    [TestCase(ulong.MaxValue)]
    public void Allocate_NearAnAddressAboveUserMemory_ReturnsOutOfReach(ulong near)
    {
        using var child = FixtureChild.Start();

        var allocation = child.Memory.Allocate(new(near), Size);

        Assert.That(allocation.Error, Is.EqualTo(RemoteMemoryError.AllocationOutOfReach(new(near), Size)));
    }

    // A size without room on either side of the address is out of reach.
    [Test]
    public void Allocate_MoreThanTheReach_ReturnsOutOfReach()
    {
        using var child = FixtureChild.Start();

        var allocation = child.Memory.Allocate(child.Tick, int.MaxValue);

        Assert.That(allocation.Error, Is.EqualTo(RemoteMemoryError.AllocationOutOfReach(child.Tick, int.MaxValue)));
    }

    // The nearest free block is taken for a size that fits it but skipped for a size 1 byte larger.
    [TestCase(Granularity, true)]
    [TestCase(Granularity + 1, false)]
    public void Allocate_NextToAFreeBlockOf64KB_TakesItOnlyWhenTheSizeFits(int size, bool fits)
    {
        const int Blocks = 16;
        const int FreeBlock = 5;

        using var child = FixtureChild.Start();
        var start = Reserve(child, Address.Zero, Blocks * Granularity);
        Free(child, start);

        foreach (int block in Enumerable.Range(0, Blocks).Where(block => block != FreeBlock))
        {
            _ = Reserve(child, start + (block * Granularity), Granularity);
        }

        var hole = start + (FreeBlock * Granularity);

        var fromAbove = child.Memory.Allocate(hole + Granularity, size).Unwrap();
        child.Memory.Release(fromAbove).Unwrap();
        var fromBelow = child.Memory.Allocate(hole - 1, size).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(fromAbove == hole, Is.EqualTo(fits));
            Assert.That(fromBelow == hole, Is.EqualTo(fits));
        }
    }

    // 2 allocations near one address don't overlap.
    [Test]
    public void Allocate_TwiceNearOneAddress_ReturnsSeparateBlocks()
    {
        const int Large = Granularity + 1;

        using var child = FixtureChild.Start();

        var first = child.Memory.Allocate(child.Tick, Large).Unwrap();
        var second = child.Memory.Allocate(child.Tick, Large).Unwrap();

        Assert.That(Math.Abs(first - second), Is.GreaterThanOrEqualTo(Large));
    }

    // A size of 0 returns the refusal of Windows.
    [Test]
    public void Allocate_NoBytes_ReturnsTheRefusal()
    {
        // Matches ERROR_INVALID_PARAMETER.
        const int InvalidParameter = 87;

        using var child = FixtureChild.Start();

        var allocation = child.Memory.Allocate(child.Tick, 0);

        Assert.That(allocation.Error, Is.EqualTo(RemoteMemoryError.AllocationRefused(child.Tick, 0, InvalidParameter)));
    }

    // An exited target returns the refusal of Windows, not a lack of free memory.
    [Test]
    public void Allocate_ExitedChild_ReturnsTheRefusal()
    {
        // Matches ERROR_ACCESS_DENIED, which Windows returns for the memory of an exited process.
        const int AccessDenied = 5;

        using var child = FixtureChild.Start();
        child.Process.StandardInput.Close();
        child.Process.WaitForExit();

        var allocation = child.Memory.Allocate(child.Tick, Size);

        Assert.That(allocation.Error, Is.EqualTo(RemoteMemoryError.AllocationRefused(child.Tick, Size, AccessDenied)));
    }

    // Every call of the patcher fails with the closed error after Dispose.
    [Test]
    public void Calls_AfterDispose_ReturnTheClosedError()
    {
        using var child = FixtureChild.Start();
        child.Memory.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(child.Memory.Allocate(child.Tick, Size).Error?.Message, Is.EqualTo(SR.ProcessClosed));
            Assert.That(child.Memory.Release(child.Tick).Error?.Message, Is.EqualTo(SR.ProcessClosed));
            Assert.That(child.Memory.SuspendThreads().Error?.Message, Is.EqualTo(SR.ProcessClosed));
        }
    }

    // A Dispose on another thread ends an allocation with the closed error instead of an exception.
    [Test]
    public void Allocate_DisposeOnAnotherThread_ReturnsProcessClosed()
    {
        using var child = FixtureChild.Start();
        using ManualResetEventSlim running = new();

        var allocations = Task.Run(() =>
        {
            while (true)
            {
                var allocation = child.Memory.Allocate(child.Tick, Size);
                running.Set();

                if (allocation.IsErr)
                {
                    return allocation.Error;
                }

                if (child.Memory.Release(allocation.Value).Error is { } error)
                {
                    return error;
                }
            }
        });

        running.Wait();
        child.Memory.Dispose();

        Assert.That(allocations.Result?.Message, Is.EqualTo(SR.ProcessClosed));
    }

    // Release fails on memory it already released and on an address inside an allocation, which stays allocated.
    [Test]
    public void Release_NotTheStartOfAnAllocation_ReturnsAnError()
    {
        using var child = FixtureChild.Start();
        var kept = child.Memory.Allocate(child.Tick, 2 * Size).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(child.Memory.Release(Address.Zero).IsErr, Is.True);
            Assert.That(child.Memory.Release(kept + Size).IsErr, Is.True);
            Assert.That(child.Memory.Release(new(ulong.MaxValue)).IsErr, Is.True);
            Assert.That(child.Memory.Write(kept, [0xC3]).IsOk, Is.True);
            Assert.That(child.Memory.Release(kept).IsOk, Is.True);
            Assert.That(child.Memory.Release(kept).IsErr, Is.True);
        }
    }

    private static unsafe void Free(FixtureChild child, Address address)
    {
        bool success = PInvoke.VirtualFreeEx(child.Process.SafeHandle, (void*)address.Value, 0, VIRTUAL_FREE_TYPE.MEM_RELEASE);

        Assert.That(success, Is.True, $"The release at {address} failed with error {Marshal.GetLastWin32Error()}.");
    }

    private static unsafe Address Reserve(FixtureChild child, Address address, int size)
    {
        void* reserved = PInvoke.VirtualAllocEx(
            child.Process.SafeHandle,
            (void*)address.Value,
            (nuint)size,
            VIRTUAL_ALLOCATION_TYPE.MEM_RESERVE,
            PAGE_PROTECTION_FLAGS.PAGE_NOACCESS);

        Assert.That((nint)reserved, Is.Not.Zero, $"The reservation at {address} failed with error {Marshal.GetLastWin32Error()}.");
        return new((ulong)reserved);
    }
}
