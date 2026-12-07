using AslHelp.Memory.Watching;
using NUnit.Framework;
using System;
using System.Collections.Generic;

namespace AslHelp.Memory.Tests.Watching;

[TestFixture]
public class UnmanagedComparerTests
{
    // A type with IEquatable<T> keeps the default comparer, so floating point values compare as Equals does.
    [Test]
    public void Instance_FloatingPoint_ComparesAsEquals()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(UnmanagedComparer<double>.Instance, Is.SameAs(EqualityComparer<double>.Default));
            Assert.That(UnmanagedComparer<double>.Instance.Equals(0.0, -0.0), Is.True);
            Assert.That(UnmanagedComparer<double>.Instance.Equals(double.NaN, -double.NaN), Is.True);
            Assert.That(UnmanagedComparer<float>.Instance, Is.SameAs(EqualityComparer<float>.Default));
            Assert.That(UnmanagedComparer<decimal>.Instance, Is.SameAs(EqualityComparer<decimal>.Default));
        }
    }

    // A struct and an enum without IEquatable<T> compare their bytes.
    [Test]
    public void Instance_AStructWithoutIEquatable_ComparesTheBytes()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(UnmanagedComparer<Point>.Instance, Is.Not.SameAs(EqualityComparer<Point>.Default));
            Assert.That(UnmanagedComparer<Point>.Instance.Equals(new(1, 2), new(1, 2)), Is.True);
            Assert.That(UnmanagedComparer<Point>.Instance.Equals(new(1, 2), new(1, 3)), Is.False);
            Assert.That(UnmanagedComparer<DayOfWeek>.Instance, Is.Not.SameAs(EqualityComparer<DayOfWeek>.Default));
            Assert.That(UnmanagedComparer<DayOfWeek>.Instance.Equals(DayOfWeek.Friday, DayOfWeek.Friday), Is.True);
        }
    }

    // The integer primitives, char and the structs compared by their bytes are equal exactly when their bytes
    // are. Floating point values and decimal aren't, because -0.0 equals 0.0 and 1.0m equals 1.00m.
    [Test]
    public void EqualsByBytes_EachKindOfType_IsTrueOnlyWithoutAnotherEquality()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(UnmanagedComparer<byte>.EqualsByBytes, Is.True);
            Assert.That(UnmanagedComparer<int>.EqualsByBytes, Is.True);
            Assert.That(UnmanagedComparer<ulong>.EqualsByBytes, Is.True);
            Assert.That(UnmanagedComparer<char>.EqualsByBytes, Is.True);
            Assert.That(UnmanagedComparer<Point>.EqualsByBytes, Is.True);
            Assert.That(UnmanagedComparer<DayOfWeek>.EqualsByBytes, Is.True);
            Assert.That(UnmanagedComparer<float>.EqualsByBytes, Is.False);
            Assert.That(UnmanagedComparer<double>.EqualsByBytes, Is.False);
            Assert.That(UnmanagedComparer<decimal>.EqualsByBytes, Is.False);
        }
    }

    // Two equal structs have the same hash.
    [Test]
    public void GetHashCode_EqualStructs_IsTheSame()
    {
        var comparer = UnmanagedComparer<Point>.Instance;
        Point first = new(4, 5);
        Point second = new(4, 5);

        Assert.That(comparer.GetHashCode(first), Is.EqualTo(comparer.GetHashCode(second)));
    }

#if NET
    // A watcher over a struct without IEquatable<T> compares two reads without boxing.
    [Test]
    public void MemoryWatcher_AStructWithoutIEquatable_AllocatesNothingPerTick()
    {
        BufferMemory memory = new(Address.Zero, new byte[8], MemoryLayouts.X64);
        ManualTicks ticks = new();
        MemoryWatcher<Point> watcher = new(ticks, memory, new PointerPath(Address.Zero));
        _ = watcher.Current;
        ticks.Value++;
        _ = watcher.Current;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            ticks.Value++;
            _ = watcher.Current;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.Zero);
    }
#endif
}

// A struct without IEquatable<T>.
file readonly struct Point(
    int x,
    int y)
{
    public int X { get; } = x;

    public int Y { get; } = y;
}
