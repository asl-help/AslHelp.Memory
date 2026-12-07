using AslHelp.Memory.Watching;
using NUnit.Framework;
using System;
using System.Text;

namespace AslHelp.Memory.Tests.Watching;

[TestFixture]
public class StringWatcherTests
{
    // A length past the bound and an undefined type throw when the watcher is created, not on each read.
    [Test]
    public void Constructor_ALengthPastTheBoundOrAnUndefinedType_Throws()
    {
        BufferMemory memory = new(Address.Zero, new byte[8], MemoryLayouts.X64);
        ManualTicks ticks = new();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => new StringWatcher(ticks, memory, new PointerPath(Address.Zero), StringType.Utf16, int.MaxValue),
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Property("ParamName").EqualTo("length"));
            Assert.That(
                () => new StringWatcher(ticks, memory, new PointerPath(Address.Zero), (StringType)9, 4),
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Property("ParamName").EqualTo("type"));
        }
    }

    // A read with the same text hands out the string of the read before, so Old and Current are the same string.
    [Test]
    public void Current_SameText_KeepsTheSameString()
    {
        BufferMemory memory = new(Address.Zero, "hello\0!!"u8.ToArray(), MemoryLayouts.X64);
        ManualTicks ticks = new();
        StringWatcher watcher = new(ticks, memory, new PointerPath(Address.Zero), StringType.Utf8, 8);

        string? first = watcher.Current;
        ticks.Value++;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(watcher.Current, Is.SameAs(first));
            Assert.That(watcher.Old, Is.SameAs(first));
        }
    }

    // UTF-16 text in either byte order keeps the string of the read before, as UTF-8 does.
    [TestCase(ByteOrder.LittleEndian)]
    [TestCase(ByteOrder.BigEndian)]
    public void Current_SameUtf16Text_KeepsTheSameString(ByteOrder order)
    {
        var bytes = order == ByteOrder.LittleEndian ? Encoding.Unicode.GetBytes("hi\0") : Encoding.BigEndianUnicode.GetBytes("hi\0");
        BufferMemory memory = new(Address.Zero, bytes, new MemoryLayout<ulong>(order));
        ManualTicks ticks = new();
        StringWatcher watcher = new(ticks, memory, new PointerPath(Address.Zero), StringType.Utf16, 3);

        string? first = watcher.Current;
        ticks.Value++;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo("hi"));
            Assert.That(watcher.Current, Is.SameAs(first));
        }
    }

    // A later read doesn't change a string the watcher handed out, so the old value keeps its text.
    [Test]
    public void Old_AfterTwoMoreChanges_KeepsItsText()
    {
        byte[] bytes = "hello\0"u8.ToArray();
        BufferMemory memory = new(Address.Zero, bytes, MemoryLayouts.X64);
        ManualTicks ticks = new();
        StringWatcher watcher = new(ticks, memory, new PointerPath(Address.Zero), StringType.Utf8, bytes.Length);

        string? first = watcher.Current;
        ticks.Value++;
        Encoding.UTF8.GetBytes("world\0").CopyTo(bytes, 0);
        string? second = watcher.Current;
        ticks.Value++;
        Encoding.UTF8.GetBytes("again\0").CopyTo(bytes, 0);
        _ = watcher.Current;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo("hello"));
            Assert.That(watcher.Old, Is.SameAs(second));
            Assert.That(second, Is.EqualTo("world"));
            Assert.That(watcher.Current, Is.EqualTo("again"));
        }
    }

#if NET
    // A tick with the same UTF-16 text allocates nothing.
    [Test]
    public void Current_SameText_AllocatesNothing()
    {
        BufferMemory memory = new(Address.Zero, Encoding.Unicode.GetBytes("hello\0"), MemoryLayouts.X64);
        ManualTicks ticks = new();
        StringWatcher watcher = new(ticks, memory, new PointerPath(Address.Zero), StringType.Utf16, 6);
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
