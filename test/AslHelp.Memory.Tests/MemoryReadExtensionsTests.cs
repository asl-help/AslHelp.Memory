using AslHelp.Memory.Errors;
using NUnit.Framework;
using System;

namespace AslHelp.Memory.Tests;

[TestFixture]
public partial class MemoryReadExtensionsTests
{
    private const ulong Base = 0x1000;

    // A little-endian int is read with its lowest byte first.
    [Test]
    public void Read_IntLittleEndian_ReadsLowByteFirst()
    {
        BufferMemory memory = new(new Address(Base), [0x78, 0x56, 0x34, 0x12], MemoryLayouts.X86);

        Assert.That(memory.Read<int>(new Address(Base)).Unwrap(), Is.EqualTo(0x12345678));
    }

    // A big-endian int is read with its highest byte first.
    [Test]
    public void Read_IntBigEndian_ReadsHighByteFirst()
    {
        BufferMemory memory = new(new Address(Base), [0x12, 0x34, 0x56, 0x78], new MemoryLayout<uint>(ByteOrder.BigEndian));

        Assert.That(memory.Read<int>(new Address(Base)).Unwrap(), Is.EqualTo(0x12345678));
    }

    // A float is read in the layout's byte order.
    [Test]
    public void Read_FloatInBothByteOrders_ReadsTheSameValue()
    {
        BufferMemory little = new(new Address(Base), [0x00, 0x00, 0x80, 0x3F], MemoryLayouts.X86);
        BufferMemory big = new(new Address(Base), [0x3F, 0x80, 0x00, 0x00], new MemoryLayout<uint>(ByteOrder.BigEndian));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(little.Read<float>(new Address(Base)).Unwrap(), Is.EqualTo(1f));
            Assert.That(big.Read<float>(new Address(Base)).Unwrap(), Is.EqualTo(1f));
        }
    }

    // A big-endian double is read with its sign and exponent byte first.
    [Test]
    public void Read_DoubleBigEndian_ReadsHighByteFirst()
    {
        BufferMemory memory = new(new Address(Base), [0x40, 0x00, 0, 0, 0, 0, 0, 0], new MemoryLayout<uint>(ByteOrder.BigEndian));

        Assert.That(memory.Read<double>(new Address(Base)).Unwrap(), Is.EqualTo(2d));
    }

    // A read past the end of readable memory returns an error instead of throwing.
    [Test]
    public void Read_PastTheEnd_ReturnsAnError()
    {
        BufferMemory memory = new(new Address(Base), [1, 2], MemoryLayouts.X86);

        Assert.That(memory.Read<int>(new Address(Base)).IsErr, Is.True);
    }

    // A read below the start of readable memory returns an error.
    [Test]
    public void Read_BelowTheStart_ReturnsAnError()
    {
        BufferMemory memory = new(new Address(Base), [1, 2, 3, 4], MemoryLayouts.X86);

        Assert.That(memory.Read<int>(new Address(Base - 1)).IsErr, Is.True);
    }

    // A host-sized type reads as a pointer of the layout's size, because its own width follows the host.
    [Test]
    public void Read_HostSizedTypes_ReadAsPointers()
    {
        BufferMemory memory = new(new Address(Base), [0x78, 0x56, 0x34, 0x12, 0xF0, 0xDE, 0xBC, 0x9A], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read<nint>(new Address(Base)).Unwrap(), Is.EqualTo((nint)0x12345678));
            Assert.That(memory.Read<nuint>(new Address(Base + 4)).Unwrap(), Is.EqualTo((nuint)0x9ABCDEF0u));
            Assert.That(memory.ReadArray<nuint>(new Address(Base), 2).Unwrap(), Is.EqualTo(new nuint[] { 0x12345678, 0x9ABCDEF0u }));
        }
    }

    // A 32-bit pointer with the high bit set reads as a positive nint on a 64-bit host, because pointers are
    // zero-extended.
    [Test]
    public void Read_NintWithTheHighBitSetOnA64BitHost_IsZeroExtended()
    {
        Assume.That(IntPtr.Size, Is.EqualTo(sizeof(ulong)));
        BufferMemory memory = new(new Address(Base), [0xF0, 0xDE, 0xBC, 0x9A], MemoryLayouts.X86);

        Assert.That(memory.Read<nint>(new Address(Base)).Unwrap(), Is.EqualTo(unchecked((nint)0x9ABCDEF0L)));
    }

    // A 64-bit pointer above 4 GB fits a 64-bit host but not a 32-bit one.
    [Test]
    public void Read_NintAbove4GB_FitsOnlyA64BitHost()
    {
        BufferMemory memory = new(new Address(Base), [0, 0, 0, 0, 1, 0, 0, 0], MemoryLayouts.X64);

        var value = memory.Read<nint>(new Address(Base));

        if (IntPtr.Size == sizeof(ulong))
        {
            Assert.That(value.Unwrap(), Is.EqualTo(unchecked((nint)0x1_0000_0000L)));
        }
        else
        {
            Assert.That(value.UnwrapErr(), Is.TypeOf<HostSizedTypeError>());
        }
    }

    // A struct is read as raw bytes without the byte order applied.
    [Test]
    public void Read_AStructBigEndian_ReadsRawBytes()
    {
        BufferMemory memory = new(new Address(Base), [0x01, 0x02, 0x03, 0x04], new MemoryLayout<uint>(ByteOrder.BigEndian));

        var pair = memory.Read<Pair>(new Address(Base)).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pair.First, Is.EqualTo(0x0201));
            Assert.That(pair.Second, Is.EqualTo(0x0403));
        }
    }

    // A bulk read applies the byte order to every element of the span.
    [Test]
    public void Read_SpanOfIntsBigEndian_FillsEveryElement()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x00, 0x00, 0x01, 0x12, 0x34, 0x56, 0x78], _bigEndian32);
        Span<int> values = stackalloc int[2];

        var read = memory.Read(new Address(Base), values);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.IsOk, Is.True);
            Assert.That(values[0], Is.EqualTo(1));
            Assert.That(values[1], Is.EqualTo(0x12345678));
        }
    }

    // A bulk read that fails returns the error of the raw read.
    [Test]
    public void Read_SpanPastTheEnd_ReturnsTheReadError()
    {
        BufferMemory memory = new(new Address(Base), [1, 2, 3, 4], MemoryLayouts.X86);
        Span<int> values = stackalloc int[2];

        Assert.That(memory.Read(new Address(Base), values).Error, Is.EqualTo(new UnreadableError(new Address(Base), 8)));
    }

    // A bulk read into an empty span succeeds without reading, so it doesn't depend on the address.
    [Test]
    public void Read_EmptySpanOutsideTheMemory_ReturnsOk()
    {
        BufferMemory memory = new(new Address(Base), [1, 2, 3, 4], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(new Address(Base - 0x100), Span<int>.Empty).IsOk, Is.True);
            Assert.That(memory.Read(new Address(Base - 0x100), Span<nuint>.Empty).IsOk, Is.True);
        }
    }

    // A bulk read of host-sized types reads each element as a pointer of the layout's size.
    [Test]
    public void Read_SpanOfHostSizedTypes_ReadsPointers()
    {
        BufferMemory memory = new(new Address(Base), [0x78, 0x56, 0x34, 0x12, 0xF0, 0xDE, 0xBC, 0x1A], MemoryLayouts.X86);
        Span<nint> signed = stackalloc nint[2];
        Span<nuint> unsigned = stackalloc nuint[2];

        var signedRead = memory.Read(new Address(Base), signed);
        var unsignedRead = memory.Read(new Address(Base), unsigned);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(signedRead.IsOk, Is.True);
            Assert.That(unsignedRead.IsOk, Is.True);
            Assert.That(signed.ToArray(), Is.EqualTo(new nint[] { 0x12345678, 0x1ABCDEF0 }));
            Assert.That(unsigned.ToArray(), Is.EqualTo(new nuint[] { 0x12345678, 0x1ABCDEF0 }));
        }
    }

#if NET
    // A bulk read that works fills the caller's span, so it doesn't allocate.
    [Test]
    public void Read_SpanOnTheStack_DoesNotAllocate()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x00, 0x00, 0x01, 0x12, 0x34, 0x56, 0x78], _bigEndian32);
        Span<int> values = stackalloc int[2];
        _ = memory.Read(new Address(Base), values);

        long before = GC.GetAllocatedBytesForCurrentThread();
        var read = memory.Read(new Address(Base), values);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.IsOk, Is.True);
            Assert.That(values[1], Is.EqualTo(0x12345678));
            Assert.That(allocated, Is.Zero);
        }
    }
#endif

    // ReadArray applies the byte order to every element.
    [Test]
    public void ReadArray_ShortsBigEndian_ReadsEveryElement()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x01, 0x00, 0x02, 0x01, 0x00], new MemoryLayout<uint>(ByteOrder.BigEndian));

        Assert.That(memory.ReadArray<short>(new Address(Base), 3).Unwrap(), Is.EqualTo(new short[] { 1, 2, 256 }));
    }

    // ReadArray with a count of 0 returns an empty array without reading.
    [Test]
    public void ReadArray_CountZero_ReturnsEmpty()
    {
        BufferMemory memory = new(new Address(Base), [], MemoryLayouts.X86);

        Assert.That(memory.ReadArray<int>(new Address(Base), 0).Unwrap(), Is.Empty);
    }

    // ReadArray past the end of readable memory returns an error.
    [Test]
    public void ReadArray_PastTheEnd_ReturnsAnError()
    {
        BufferMemory memory = new(new Address(Base), [1, 0, 0, 0], MemoryLayouts.X86);

        Assert.That(memory.ReadArray<int>(new Address(Base), 2).IsErr, Is.True);
    }
}

file readonly record struct Pair(
    short First,
    short Second);
