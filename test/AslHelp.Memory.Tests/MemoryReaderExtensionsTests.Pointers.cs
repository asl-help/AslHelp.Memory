using NUnit.Framework;

namespace AslHelp.Memory.Tests;

public partial class MemoryReaderExtensionsTests
{
    private static readonly MemoryLayout _bigEndian32 = new(4, ByteOrder.BigEndian);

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
        BufferMemory memory = new(new Address(Base), [0x30, 0x20, 0x10, 0x80], MemoryLayout.X86);

        Assert.That(memory.ReadPointer(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x80102030)));
    }

    // An 8-byte pointer is read whole.
    [Test]
    public void ReadPointer_EightBytes_ReadsAllOfThem()
    {
        BufferMemory memory = new(new Address(Base), [0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x81], MemoryLayout.X64);

        Assert.That(memory.ReadPointer(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x8102030405060708)));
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
        BufferMemory memory = new(new Address(Base), [], MemoryLayout.X64);

        Assert.That(memory.Deref(new Address(0x1234)).Unwrap(), Is.EqualTo(new Address(0x1234)));
    }

    // Deref stops with an error at a pointer that isn't readable.
    [Test]
    public void Deref_AnUnreadableStep_ReturnsAnError()
    {
        BufferMemory memory = new(new Address(Base), [0xFF, 0xFF, 0xFF, 0x00], MemoryLayout.X86);

        Assert.That(memory.Deref(new Address(Base), 0, 0).IsErr, Is.True);
    }
}
