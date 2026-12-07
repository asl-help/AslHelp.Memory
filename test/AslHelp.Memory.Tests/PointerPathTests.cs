using AslHelp.Memory.Errors;
using NUnit.Framework;

namespace AslHelp.Memory.Tests;

[TestFixture]
public class PointerPathTests
{
    private const ulong Base = 0x1000;

    // A path without offsets resolves to its start without reading.
    [Test]
    public void Resolve_NoOffsets_ReturnsTheStart()
    {
        BufferMemory memory = new(new Address(Base), [], MemoryLayouts.X64);
        PointerPath path = new(new Address(0x1234));

        Assert.That(path.Resolve(memory).Unwrap(), Is.EqualTo(new Address(0x1234)));
    }

    // A path with 1 offset reads the pointer at the start and adds the offset to it.
    [Test]
    public void Resolve_OneOffset_AddsItToThePointer()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x20, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00], MemoryLayouts.X64);
        PointerPath path = new(new Address(Base), 0x10);

        Assert.That(path.Resolve(memory).Unwrap(), Is.EqualTo(new Address(0x2010)));
    }

    // A path with several offsets reads a pointer before each offset and doesn't read after the last offset.
    [Test]
    public void Resolve_SeveralOffsets_FollowsTheChain()
    {
        BufferMemory memory = new(new Address(Base),
        [
            0x08, 0x10, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x10, 0x00, 0x00,
            0x20, 0x00, 0x00, 0x00,
        ], MemoryLayouts.X86);
        PointerPath path = new(new Address(Base), 4, 0x10, 2);

        Assert.That(path.Resolve(memory).Unwrap(), Is.EqualTo(new Address(0x22)));
    }

    // A negative offset moves back from the pointer.
    [Test]
    public void Resolve_NegativeOffset_MovesBack()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x20, 0x00, 0x00], MemoryLayouts.X86);
        PointerPath path = new(new Address(Base), -8);

        Assert.That(path.Resolve(memory).Unwrap(), Is.EqualTo(new Address(0x1FF8)));
    }

    // On a 4-byte layout an offset that leads below 0 or past 4 GB wraps, as a 32-bit CPU computes the address.
    [TestCase(new byte[] { 0x00, 0x00, 0x00, 0x00 }, -8L, 0xFFFF_FFF8UL)]
    [TestCase(new byte[] { 0xF0, 0xFF, 0xFF, 0xFF }, 0x20L, 0x10UL)]
    public void Resolve_FourBytesPastTheAddressSpace_WrapsAt4Gb(byte[] bytes, long offset, ulong expected)
    {
        BufferMemory memory = new(new Address(Base), bytes, MemoryLayouts.X86);
        PointerPath path = new(new Address(Base), offset);

        Assert.That(path.Resolve(memory).Unwrap(), Is.EqualTo(new Address(expected)));
    }

    // Resolve stops at a pointer it can't read in the middle of the path and returns the error of that read.
    [Test]
    public void Resolve_UnreadableStepInTheMiddle_ReturnsThatReadError()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x20, 0x00, 0x00], MemoryLayouts.X86);
        PointerPath path = new(new Address(Base), 4, 0);

        Assert.That(path.Resolve(memory).Error, Is.EqualTo(new UnreadableError(new Address(0x2004), 4)));
    }

    // Resolve and Deref follow the same chain to the same address.
    [Test]
    public void Resolve_SameInputAsDeref_ReturnsTheSameAddress()
    {
        BufferMemory memory = new(new Address(Base),
        [
            0x00, 0x00, 0x10, 0x04,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x10, 0x02,
        ], new MemoryLayout<uint>(ByteOrder.BigEndian));
        PointerPath path = new(new Address(Base), 4, 1);

        Assert.That(path.Resolve(memory).Unwrap(), Is.EqualTo(memory.Deref(new Address(Base), 4, 1).Unwrap()));
    }

    // Resolve without a memory throws for the memory parameter.
    [Test]
    public void Resolve_NullMemory_ThrowsArgumentNullException()
    {
        PointerPath path = new(new Address(Base), 4);

        Assert.That(() => path.Resolve(null!), Throws.ArgumentNullException.With.Property("ParamName").EqualTo("memory"));
    }

    // A change to the array of the caller after the path is created doesn't change the offsets of the path.
    [Test]
    public void Constructor_CallerChangesArray_KeepsTheOffsets()
    {
        long[] offsets = [0x10, -8];
        PointerPath path = new(new Address(Base), offsets);

        offsets[0] = 0x20;

        Assert.That(path.Offsets.ToArray(), Is.EqualTo(new long[] { 0x10, -8 }));
    }

    // Paths with the same start and the same offsets are equal and share a hash code.
    [Test]
    public void Equals_SameStartAndOffsets_IsTrue()
    {
        PointerPath path = new(new Address(Base), 0x10, -8);
        PointerPath same = new(new Address(Base), 0x10, -8);

        // Stores the operator results first, because the analyzer would turn a comparison in the assert into Is.EqualTo,
        // which calls Equals and leaves the operators untested.
        bool equal = path == same;
        bool differ = path != same;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(path, Is.EqualTo(same));
            Assert.That(path, Is.EqualTo((object)same));
            Assert.That(path.GetHashCode(), Is.EqualTo(same.GetHashCode()));
            Assert.That(equal, Is.True);
            Assert.That(differ, Is.False);
        }
    }

    // A different start, a different offset or a different number of offsets makes 2 paths differ.
    [Test]
    public void Equals_DifferentStartOrOffsets_IsFalse()
    {
        PointerPath path = new(new Address(Base), 0x10, -8);
        PointerPath other = new(new Address(Base), 0x10, 8);
        bool equal = path == other;
        bool differ = path != other;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(equal, Is.False);
            Assert.That(differ, Is.True);
            Assert.That(path, Is.Not.EqualTo(new PointerPath(new Address(Base + 1), 0x10, -8)));
            Assert.That(path, Is.Not.EqualTo(new PointerPath(new Address(Base), 0x10, 8)));
            Assert.That(path, Is.Not.EqualTo(new PointerPath(new Address(Base), 0x10)));
            Assert.That(path, Is.Not.EqualTo(new PointerPath(new Address(Base), 0x10, -8, 0)));
        }
    }

    // The default path is the empty path at address 0.
    [Test]
    public void Equals_DefaultAndEmptyPathAtZero_IsTrue()
    {
        PointerPath empty = new(Address.Zero);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(default(PointerPath), Is.EqualTo(empty));
            Assert.That(default(PointerPath).GetHashCode(), Is.EqualTo(empty.GetHashCode()));
            Assert.That(default(PointerPath).Offsets.IsEmpty, Is.True);
        }
    }

    // The text is the start followed by each offset in hex, with a minus sign before a negative offset.
    [TestCase(new long[0], "0x1000")]
    [TestCase(new long[] { 0x10, -0x8 }, "0x1000 0x10 -0x8")]
    [TestCase(new long[] { long.MinValue }, "0x1000 -0x8000000000000000")]
    public void ToString_Offsets_ListsTheStartAndEachOffset(long[] offsets, string expected)
    {
        PointerPath path = new(new Address(Base), offsets);

        Assert.That(path.ToString(), Is.EqualTo(expected));
    }

    // The default path prints as address 0.
    [Test]
    public void ToString_Default_PrintsAddressZero()
    {
        Assert.That(default(PointerPath).ToString(), Is.EqualTo("0x0"));
    }

#if NET
    // Resolve doesn't allocate on a path that works, because it reads the offsets from the stored array.
    [Test]
    public void Resolve_PathThatWorks_DoesNotAllocate()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x10, 0x00, 0x00, 0x00, 0x10, 0x00, 0x00], MemoryLayouts.X86);
        PointerPath path = new(new Address(Base), 4, 0);
        _ = path.Resolve(memory);

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        var address = path.Resolve(memory);
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(address.Unwrap(), Is.EqualTo(new Address(0x1000)));
            Assert.That(allocated, Is.Zero);
        }
    }
#endif
}
