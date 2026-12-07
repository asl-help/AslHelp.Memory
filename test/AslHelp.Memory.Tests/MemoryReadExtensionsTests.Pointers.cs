using AslHelp.Memory.Errors;
using NUnit.Framework;

namespace AslHelp.Memory.Tests;

public partial class MemoryReadExtensionsTests
{
    private static readonly MemoryLayout _bigEndian32 = new MemoryLayout<uint>(ByteOrder.BigEndian);

    // A 4-byte big-endian pointer is read with its highest byte first and zero-extended.
    [Test]
    public void ReadPointer_FourBytesBigEndian_ZeroExtends()
    {
        BufferMemory memory = new(new Address(Base), [0x80, 0x10, 0x20, 0x30, 0xFF], _bigEndian32);

        Assert.That(memory.ReadPointer(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x80102030)));
    }

    // A 4-byte little-endian pointer is read with its lowest byte first.
    [Test]
    public void ReadPointer_FourBytesLittleEndian_ReadsLowByteFirst()
    {
        BufferMemory memory = new(new Address(Base), [0x30, 0x20, 0x10, 0x80], MemoryLayouts.X86);

        Assert.That(memory.ReadPointer(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x80102030)));
    }

    // An 8-byte pointer is read whole.
    [Test]
    public void ReadPointer_EightBytes_ReadsAllOfThem()
    {
        BufferMemory memory = new(new Address(Base), [0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x81], MemoryLayouts.X64);

        Assert.That(memory.ReadPointer(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x8102030405060708)));
    }

    // ReadPointer with an index steps 4 bytes per pointer on a 4-byte layout.
    [Test]
    public void ReadPointer_IndexOnFourBytes_ReadsThatPointer()
    {
        BufferMemory memory = new(new Address(Base), [0x11, 0x11, 0x11, 0x11, 0x00, 0x00, 0x20, 0x30], _bigEndian32);

        Assert.That(memory.ReadPointer(new Address(Base), 1).Unwrap(), Is.EqualTo(new Address(0x2030)));
    }

    // ReadPointer with an index steps 8 bytes per pointer on an 8-byte layout.
    [Test]
    public void ReadPointer_IndexOnEightBytes_ReadsThatPointer()
    {
        BufferMemory memory = new(new Address(Base),
        [
            0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11,
            0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01,
        ], MemoryLayouts.X64);

        Assert.That(memory.ReadPointer(new Address(Base), 1).Unwrap(), Is.EqualTo(new Address(0x0102030405060708)));
    }

    // ReadPointer with an index of -1 reads the pointer before the address.
    [Test]
    public void ReadPointer_NegativeIndex_ReadsThePointerBefore()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x00, 0x20, 0x30, 0x11, 0x11, 0x11, 0x11], _bigEndian32);

        Assert.That(memory.ReadPointer(new Address(Base + 4), -1).Unwrap(), Is.EqualTo(new Address(0x2030)));
    }

    // ReadPointer with an index past the end returns the error of the raw read at that pointer.
    [Test]
    public void ReadPointer_IndexPastTheEnd_ReturnsTheReadError()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x00, 0x00, 0x00], MemoryLayouts.X86);

        Assert.That(memory.ReadPointer(new Address(Base), 1).Error, Is.EqualTo(new UnreadableError(new Address(Base + 4), 4)));
    }

    // Deref reads a pointer at each step and adds the next offset to it.
    [Test]
    public void Deref_BigEndianPointers_FollowsTheChain()
    {
        BufferMemory memory = new(new Address(Base),
        [
            0x00, 0x00, 0x10, 0x04,
            0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x10, 0x02,
        ], _bigEndian32);

        Assert.That(memory.Deref(new Address(Base), 4, 1).Unwrap(), Is.EqualTo(new Address(0x1003)));
    }

    // Deref without offsets returns the start address without reading.
    [Test]
    public void Deref_NoOffsets_ReturnsTheStart()
    {
        BufferMemory memory = new(new Address(Base), [], MemoryLayouts.X64);

        Assert.That(memory.Deref(new Address(0x1234)).Unwrap(), Is.EqualTo(new Address(0x1234)));
    }

    // Deref stops with an error at a pointer that isn't readable.
    [Test]
    public void Deref_AnUnreadableStep_ReturnsAnError()
    {
        BufferMemory memory = new(new Address(Base), [0xFF, 0xFF, 0xFF, 0x00], MemoryLayouts.X86);

        Assert.That(memory.Deref(new Address(Base), 0, 0).IsErr, Is.True);
    }

    // On X86 an offset that leads below 0 or past 4 GB wraps, as a 32-bit CPU computes the address.
    [TestCase(new byte[] { 0x00, 0x00, 0x00, 0x00 }, -8L, 0xFFFF_FFF8UL)]
    [TestCase(new byte[] { 0xF0, 0xFF, 0xFF, 0xFF }, 0x20L, 0x10UL)]
    public void Deref_X86PastTheAddressSpace_WrapsAt4Gb(byte[] bytes, long offset, ulong expected)
    {
        BufferMemory memory = new(new Address(Base), bytes, MemoryLayouts.X86);

        Assert.That(memory.Deref(new Address(Base), offset).Unwrap(), Is.EqualTo(new Address(expected)));
    }

    // On X64 the same offset leads past 4 GB.
    [Test]
    public void Deref_X64PastFourGigabytes_DoesNotWrap()
    {
        BufferMemory memory = new(new Address(Base), [0xF0, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00], MemoryLayouts.X64);

        Assert.That(memory.Deref(new Address(Base), 0x20).Unwrap(), Is.EqualTo(new Address(0x1_0000_0010)));
    }

#if NET
    // Deref takes its offsets as a span, so a span of literal offsets costs no allocation.
    [Test]
    public void Deref_OffsetsOnTheStack_DoesNotAllocate()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x10, 0x00, 0x00, 0x00, 0x10, 0x00, 0x00], MemoryLayouts.X86);
        System.ReadOnlySpan<long> offsets = [4, 0];
        _ = memory.Deref(new Address(Base), offsets);

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        var address = memory.Deref(new Address(Base), offsets);
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(address.Unwrap(), Is.EqualTo(new Address(0x1000)));
            Assert.That(allocated, Is.Zero);
        }
    }
#endif
}
