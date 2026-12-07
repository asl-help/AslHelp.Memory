using AslHelp.Memory.Watching;
using NUnit.Framework;
using System;

namespace AslHelp.Memory.Tests.Watching;

[TestFixture]
public class ArrayWatcherTests
{
    private static readonly int[] _after = [1, 7];
    private static readonly int[] _before = [1, 2];

    // A negative count throws when the watcher is created, not on every tick.
    [Test]
    public void Constructor_ANegativeCount_Throws()
    {
        Assert.That(
            () => new ArrayWatcher<int>(new ManualTicks(), Memory(), -1, new Address(0x1000)),
            Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    // Null offsets throw.
    [Test]
    public void Constructor_NullOffsets_Throws()
    {
        Assert.That(
            () => new ArrayWatcher<int>(new ManualTicks(), Memory(), 1, Address.Zero, null!),
            Throws.ArgumentNullException);
    }

    // The values are read as 1 array.
    [Test]
    public void Current_ARunOfValues_ReadsThemAsOneArray()
    {
        ArrayWatcher<int> watcher = new(new ManualTicks(), Memory(3, 5, 8, 13), 4, Address.Zero);

        Assert.That(watcher.Current, Is.EqualTo([3, 5, 8, 13]));
    }

    // A new array with the same contents isn't a change.
    [Test]
    public void Changed_SameContents_IsFalse()
    {
        ManualTicks ticks = new();
        ArrayWatcher<int> watcher = new(ticks, Memory(3, 5, 8), 3, Address.Zero);

        _ = watcher.Current;
        ticks.Value++;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(watcher.Changed, Is.False);
            Assert.That(watcher.Old, Is.EqualTo(watcher.Current));
        }
    }

    // A changed element is a change.
    [Test]
    public void Changed_AnElementChanged_IsTrue()
    {
        var memory = Memory(3, 5, 8);
        ManualTicks ticks = new();
        ArrayWatcher<int> watcher = new(ticks, memory, 3, Address.Zero);

        _ = watcher.Current;
        memory.Write(new Address(sizeof(int)), BitConverter.GetBytes(21)).Unwrap();
        ticks.Value++;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(watcher.Changed, Is.True);
            Assert.That(watcher.Current, Is.EqualTo([3, 21, 8]));
            Assert.That(watcher.Old, Is.EqualTo([3, 5, 8]));
        }
    }

    // A value past the count isn't read, because the count belongs to the watcher.
    [Test]
    public void Changed_AValuePastTheCount_IsFalse()
    {
        var memory = Memory(3, 5, 8, 13);
        ManualTicks ticks = new();
        ArrayWatcher<int> watcher = new(ticks, memory, 2, Address.Zero);

        _ = watcher.Current;
        memory.Write(new Address(3 * sizeof(int)), BitConverter.GetBytes(99)).Unwrap();
        ticks.Value++;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(watcher.Changed, Is.False);
            Assert.That(watcher.Current, Is.EqualTo([3, 5]));
        }
    }

    // ChangedTo and ChangedFrom compare the contents.
    [Test]
    public void ChangedTo_TheNewContents_IsTrue()
    {
        var memory = Memory(1, 2);
        ManualTicks ticks = new();
        ArrayWatcher<int> watcher = new(ticks, memory, 2, Address.Zero);

        _ = watcher.Current;
        memory.Write(new Address(sizeof(int)), BitConverter.GetBytes(7)).Unwrap();
        ticks.Value++;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(watcher.ChangedTo(_after), Is.True);
            Assert.That(watcher.ChangedFrom(_before), Is.True);
            Assert.That(watcher.ChangedTo(_before), Is.False);
        }
    }

    // An array that can't be read clears the values instead of reporting zeroes.
    [Test]
    public void Current_AnUnreadableArray_IsNull()
    {
        ArrayWatcher<int> watcher = new(new ManualTicks(), Memory(1, 2), 4, Address.Zero);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(watcher.Current, Is.Null);
            Assert.That(watcher.Changed, Is.False);
        }
    }

    // A read with the same elements hands out the array of the read before, so Old and Current are the same array.
    [Test]
    public void Current_SameContents_KeepsTheSameArray()
    {
        ManualTicks ticks = new();
        ArrayWatcher<int> watcher = new(ticks, Memory(3, 5), 2, Address.Zero);

        int[]? first = watcher.Current;
        ticks.Value++;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(watcher.Current, Is.SameAs(first));
            Assert.That(watcher.Old, Is.SameAs(first));
        }
    }

    // A later read never writes into an array the watcher handed out, so the old value keeps its elements.
    [Test]
    public void Old_AfterTwoMoreChanges_KeepsItsElements()
    {
        ManualTicks ticks = new();
        var memory = Memory(1, 2);
        ArrayWatcher<int> watcher = new(ticks, memory, 2, Address.Zero);

        int[]? first = watcher.Current;
        ticks.Value++;
        memory.Write(new Address(sizeof(int)), BitConverter.GetBytes(7)).Unwrap();
        int[]? second = watcher.Current;
        ticks.Value++;
        memory.Write(Address.Zero, BitConverter.GetBytes(9)).Unwrap();
        _ = watcher.Current;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(_before));
            Assert.That(second, Is.EqualTo(_after));
            Assert.That(watcher.Old, Is.SameAs(second));
            Assert.That(watcher.Current, Is.EqualTo([9, 7]));
        }
    }

#if NET
    // A tick with the same elements allocates nothing.
    [Test]
    public void Current_SameContents_AllocatesNothing()
    {
        ManualTicks ticks = new();
        ArrayWatcher<Pair> watcher = new(ticks, Memory(3, 5, 8, 13), 2, Address.Zero);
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

    // The format has the element type, the count and the path.
    [Test]
    public void ToString_APath_FormatsTypeCountAndPath()
    {
        ArrayWatcher<int> watcher = new(new ManualTicks(), Memory(), 4, new Address(0x1000), 0x10);

        Assert.That(watcher.ToString(), Is.EqualTo("Int32[4] at 0x1000 0x10"));
    }

    private static BufferMemory Memory(params int[] values)
    {
        byte[] bytes = new byte[values.Length * sizeof(int)];
        for (int i = 0; i < values.Length; i++)
        {
            BitConverter.GetBytes(values[i]).CopyTo(bytes, i * sizeof(int));
        }

        return new(Address.Zero, bytes, MemoryLayouts.X64);
    }
}

// A struct without IEquatable<T>, which the watcher compares by its bytes.
file readonly struct Pair
{
    public readonly int First;
    public readonly int Second;
}
