using AslHelp.Memory.Locating;
using AslHelp.Memory.Scanning;
using NUnit.Framework;
using System;
using System.Buffers.Binary;

namespace AslHelp.Memory.Tests.Locating;

[TestFixture]
public class GlobalPointerTests
{
    private static readonly Address _base = new(0x400000);

    private static readonly MemoryLocator _locator = new(new LocatorRoute("release", new ModuleSearchStep(ScanPattern.Parse("90 AB"), 2)));

    // The global is located once and the pointer in it is read fresh on each access.
    [Test]
    public void ReadPointer_GlobalRewritten_ReadsTheNewPointer()
    {
        byte[] bytes = Code();
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);
        GlobalPointer pointer = new(memory, Module(memory), _locator, TimeSpan.Zero);

        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0x0A), 0x1000);
        var first = pointer.ReadPointer().Unwrap();
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0x0A), 0x2000);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(new Address(0x1000)));
            Assert.That(pointer.ReadPointer().Unwrap(), Is.EqualTo(new Address(0x2000)));
            Assert.That(pointer.Locate().Unwrap(), Is.EqualTo(_base + 0x0A));
        }
    }

    // A failed locate doesn't search again before the wait has passed.
    [Test]
    public void ReadPointer_WithinTheWait_DoesNotSearchAgain()
    {
        CountingMemory memory = new(new(_base, new byte[0x40], MemoryLayouts.X64));
        GlobalPointer pointer = new(memory, Module(memory.Inner), _locator, TimeSpan.FromHours(1));

        _ = pointer.ReadPointer();
        int reads = memory.Reads;

        for (int i = 0; i < 50; i++)
        {
            _ = pointer.ReadPointer();
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pointer.ReadPointer().IsErr, Is.True);
            Assert.That(memory.Reads, Is.EqualTo(reads));
        }
    }

    // A failed locate is tried again once the wait has passed.
    [Test]
    public void ReadPointer_CodeWrittenAfterAFailure_IsFoundOnTheRetry()
    {
        byte[] bytes = new byte[0x40];
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);
        GlobalPointer pointer = new(memory, Module(memory), _locator, TimeSpan.Zero);

        var before = pointer.ReadPointer();
        Code().CopyTo(bytes, 0);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before.Error!.Message, Does.Contain("'release'"));
            Assert.That(pointer.Locate().Unwrap(), Is.EqualTo(_base + 0x0A));
        }
    }

    // A negative wait throws when the pointer is created.
    [Test]
    public void Constructor_ANegativeWait_Throws()
    {
        BufferMemory memory = new(_base, Code(), MemoryLayouts.X64);

        Assert.That(
            () => new GlobalPointer(memory, Module(memory), _locator, TimeSpan.FromSeconds(-1)),
            Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    // The longest wait never searches again after a failure, instead of overflowing the time of the next try.
    [Test]
    public void ReadPointer_TheLongestWait_DoesNotSearchAgain()
    {
        CountingMemory memory = new(new(_base, new byte[0x40], MemoryLayouts.X64));
        GlobalPointer pointer = new(memory, Module(memory.Inner), _locator, TimeSpan.MaxValue);

        _ = pointer.ReadPointer();
        int reads = memory.Reads;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pointer.ReadPointer().IsErr, Is.True);
            Assert.That(memory.Reads, Is.EqualTo(reads));
        }
    }

#if NET
    // Reading a located global doesn't allocate anything.
    [Test]
    public void ReadPointer_LocatedGlobal_DoesNotAllocate()
    {
        BufferMemory memory = new(_base, Code(), MemoryLayouts.X64);
        GlobalPointer pointer = new(memory, Module(memory), _locator, TimeSpan.Zero);
        _ = pointer.ReadPointer();

        long before = GC.GetAllocatedBytesForCurrentThread();
        var value = pointer.ReadPointer();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(value.IsOk, Is.True);
            Assert.That(allocated, Is.Zero);
        }
    }
#endif

    private static byte[] Code()
    {
        byte[] bytes = new byte[0x40];
        bytes[0x08] = 0x90;
        bytes[0x09] = 0xAB;

        return bytes;
    }

    private static MemoryModule Module(BufferMemory memory)
    {
        return new("test.dll", null, memory.Range);
    }
}

file sealed class CountingMemory(
    BufferMemory inner) : IMemoryReader
{
    public BufferMemory Inner => inner;

    public MemoryLayout Layout => inner.Layout;

    public int Reads { get; private set; }

    public Result Read(Address address, Span<byte> buffer)
    {
        Reads++;
        return inner.Read(address, buffer);
    }
}
