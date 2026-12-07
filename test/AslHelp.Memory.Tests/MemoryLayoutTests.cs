using NUnit.Framework;
using System;

namespace AslHelp.Memory.Tests;

[TestFixture]
public class MemoryLayoutTests
{
    private const ulong Base = 0x1000;

    private static readonly MemoryLayout _bigEndian32 = new MemoryLayout<uint>(ByteOrder.BigEndian);

    // The pointer size is the size of the pointer type, whatever that size is.
    [Test]
    public void PointerSize_AnyPointerType_IsItsSize()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(new MemoryLayout<byte>(ByteOrder.LittleEndian).PointerSize, Is.EqualTo(1));
            Assert.That(new MemoryLayout<Pointer24>(ByteOrder.BigEndian).PointerSize, Is.EqualTo(3));
            Assert.That(new MemoryLayout<Pointer128>(ByteOrder.LittleEndian).PointerSize, Is.EqualTo(16));
        }
    }

    // The catalog entries have the pointer size of their platform and decode in little-endian order.
    [Test]
    public void MemoryLayouts_X86AndX64_MatchTheirPlatform()
    {
        byte[] bytes = [0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MemoryLayouts.X86.PointerSize, Is.EqualTo(4));
            Assert.That(MemoryLayouts.X64.PointerSize, Is.EqualTo(8));
            Assert.That(MemoryLayouts.X86.ReadPointer(bytes), Is.EqualTo(new Address(0x05060708)));
            Assert.That(MemoryLayouts.X64.ReadPointer(bytes), Is.EqualTo(new Address(0x0102030405060708)));
        }
    }

    // A 1-byte and a 2-byte pointer decode through their own width.
    [Test]
    public void ReadPointer_OneAndTwoBytes_ReadsTheirWidth()
    {
        byte[] bytes = [0x12, 0x34, 0x56];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new MemoryLayout<byte>(ByteOrder.BigEndian).ReadPointer(bytes), Is.EqualTo(new Address(0x12)));
            Assert.That(new MemoryLayout<ushort>(ByteOrder.LittleEndian).ReadPointer(bytes), Is.EqualTo(new Address(0x3412)));
            Assert.That(new MemoryLayout<ushort>(ByteOrder.BigEndian).ReadPointer(bytes), Is.EqualTo(new Address(0x1234)));
        }
    }

    // A 3-byte pointer is put together byte by byte in the layout's order.
    [TestCase(ByteOrder.LittleEndian, 0x563412UL)]
    [TestCase(ByteOrder.BigEndian, 0x123456UL)]
    public void ReadPointer_ThreeBytes_AssemblesInTheLayoutOrder(ByteOrder order, ulong expected)
    {
        MemoryLayout layout = new MemoryLayout<Pointer24>(order);

        Assert.That(layout.ReadPointer([0x12, 0x34, 0x56, 0x78]), Is.EqualTo(new Address(expected)));
    }

    // A 16-byte pointer keeps its 8 low-order bytes, which come first in little-endian and last in big-endian order.
    [TestCase(ByteOrder.LittleEndian, 0x0807060504030201UL)]
    [TestCase(ByteOrder.BigEndian, 0x090A0B0C0D0E0F10UL)]
    public void ReadPointer_SixteenBytes_KeepsTheLowEightBytes(ByteOrder order, ulong expected)
    {
        MemoryLayout layout = new MemoryLayout<Pointer128>(order);
        byte[] bytes = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10];

        Assert.That(layout.ReadPointer(bytes), Is.EqualTo(new Address(expected)));
    }

    // Truncate cuts an address to the pointer width and leaves an 8-byte address whole.
    [Test]
    public void Truncate_AddressWiderThanThePointer_CutsToThePointerWidth()
    {
        Address address = new(0x1234_5678_9ABC_DEF0);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new MemoryLayout<ushort>(ByteOrder.BigEndian).Truncate(address), Is.EqualTo(new Address(0xDEF0)));
            Assert.That(new MemoryLayout<Pointer24>(ByteOrder.LittleEndian).Truncate(address), Is.EqualTo(new Address(0xBCDEF0)));
            Assert.That(MemoryLayouts.X64.Truncate(address), Is.EqualTo(address));
            Assert.That(new MemoryLayout<Pointer128>(ByteOrder.LittleEndian).Truncate(address), Is.EqualTo(address));
        }
    }

    // Read decodes a number, an enum and a char from bytes in the layout's order.
    [Test]
    public void Read_BigEndianScalars_ReadsHighByteFirst()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_bigEndian32.Read<int>([0x12, 0x34, 0x56, 0x78]), Is.EqualTo(0x12345678));
            Assert.That(_bigEndian32.Read<Level>([0x00, 0x00, 0x01, 0x02]), Is.EqualTo(Level.Last));
            Assert.That(_bigEndian32.Read<char>([0x00, 0x41]), Is.EqualTo('A'));
        }
    }

    // ToHostOrder turns every element of a span into the host's order.
    [Test]
    public void ToHostOrder_BigEndianShorts_TurnsEveryElement()
    {
        short[] values = [0x0100, 0x0200, 0x0300];

        _bigEndian32.ToHostOrder(values.AsSpan());

        Assert.That(values, Is.EqualTo(new short[] { 1, 2, 3 }));
    }

    // A big-endian 4-byte layout reads numbers, enums, chars and pointers of memory with their highest byte first.
    [Test]
    public void Read_BigEndianMemory_ReadsEveryKindOfValue()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x00, 0x01, 0x02, 0x00, 0x00, 0x10, 0x08, 0x00, 0x41], _bigEndian32);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read<Level>(new Address(Base)).Unwrap(), Is.EqualTo(Level.Last));
            Assert.That(memory.ReadArray<Level>(new Address(Base), 1).Unwrap()[0], Is.EqualTo(Level.Last));
            Assert.That(memory.Read<char>(new Address(Base + 8)).Unwrap(), Is.EqualTo('A'));
            Assert.That(memory.ReadPointer(new Address(Base + 4)).Unwrap(), Is.EqualTo(new Address(0x1008)));
            Assert.That(memory.Deref(new Address(Base + 4), 1).Unwrap(), Is.EqualTo(new Address(0x1009)));
        }
    }

    // A 3-byte pointer is read from memory in both orders.
    [TestCase(ByteOrder.LittleEndian, new byte[] { 0x05, 0x10, 0x00 })]
    [TestCase(ByteOrder.BigEndian, new byte[] { 0x00, 0x10, 0x05 })]
    public void ReadPointer_ThreeByteMemory_ReadsThePointer(ByteOrder order, byte[] bytes)
    {
        BufferMemory memory = new(new Address(Base), bytes, new MemoryLayout<Pointer24>(order));

        Assert.That(memory.ReadPointer(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x1005)));
    }

    // Deref wraps its sum at the pointer width, as a target with 2-byte pointers computes it.
    [Test]
    public void Deref_TwoBytePointerPastItsWidth_Wraps()
    {
        BufferMemory memory = new(new Address(Base), [0xF0, 0xFF], new MemoryLayout<ushort>(ByteOrder.LittleEndian));

        Assert.That(memory.Deref(new Address(Base), 0x20).Unwrap(), Is.EqualTo(new Address(0x10)));
    }

    // ReadPointer and Deref on the memory use the ReadPointer of a subclass that masks tag bits.
    [Test]
    public void ReadPointer_SubclassThatMasksTags_ReturnsTheMaskedPointer()
    {
        BufferMemory memory = new(new Address(Base), [0x08, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0xAB], new TaggedLayout());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.ReadPointer(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x1008)));
            Assert.That(memory.Deref(new Address(Base), 4).Unwrap(), Is.EqualTo(new Address(0x100C)));
        }
    }

    // A layout with a smaller page reads a string up to each of its page borders.
    [Test]
    public void ReadString_LayoutWithSmallPages_ReadsUpToEachPageBorder()
    {
        byte[] bytes = new byte[32];
        "abcdefghijklmnopqrst"u8.CopyTo(bytes);
        CountingMemory memory = new(new BufferMemory(new Address(Base), bytes, new SmallPageLayout()));

        var read = memory.ReadString(new Address(Base), StringType.Ascii);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.Unwrap(), Is.EqualTo("abcdefghijklmnopqrst"));
            Assert.That(memory.Reads, Is.EqualTo(2));
        }
    }

    // A page size that isn't a power of 2 still puts each page border at a multiple of the page size.
    [Test]
    public void ReadString_PageSizeNotAPowerOfTwo_ReadsUpToEachPageBorder()
    {
        byte[] bytes = new byte[32];
        "abcdefghijklmnopqrst"u8.CopyTo(bytes);
        CountingMemory memory = new(new BufferMemory(new Address(Base), bytes, new OddPageLayout()));

        var read = memory.ReadString(new Address(Base), StringType.Ascii);

        // 0x1000 is 4 bytes past a border, so the reads cover 8, then 12, then 12 bytes.
        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.Unwrap(), Is.EqualTo("abcdefghijklmnopqrst"));
            Assert.That(memory.Reads, Is.EqualTo(3));
        }
    }

    // ReadDisplacementAddress reads the displacement in the layout's byte order.
    [Test]
    public void ReadDisplacementAddress_BigEndian32_ReadsHighByteFirst()
    {
        BufferMemory memory = new(new Address(Base), [0xFF, 0xFF, 0xFF, 0xF0], _bigEndian32);

        Assert.That(memory.ReadDisplacementAddress(new Address(Base)).Unwrap(), Is.EqualTo(new Address(Base + 4 - 0x10)));
    }

    // An 8-byte layout outside the catalog reads a code reference as an absolute pointer, not as a displacement.
    [Test]
    public void ReadRelativeAddress_EightByteLayoutOutsideTheCatalog_ReadsTheAbsolutePointer()
    {
        MemoryLayout layout = new MemoryLayout<ulong>(ByteOrder.LittleEndian);
        BufferMemory memory = new(new Address(Base), [0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00], layout);

        Assert.That(memory.ReadRelativeAddress(new Address(Base)).Unwrap(), Is.EqualTo(new Address(0x10)));
    }

    // The code reference of X64 adds the trailing bytes after the operand to the end of the operand.
    [TestCase(0)]
    [TestCase(1)]
    public void ReadCodeReference_X64Trailing_CountsTheBytesAfterTheOperand(int trailing)
    {
        BufferMemory memory = new(new Address(Base), [0x10, 0x00, 0x00, 0x00, 0x00], MemoryLayouts.X64);

        var resolved = MemoryLayouts.X64.ReadCodeReference(memory, new Address(Base), trailing);

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(Base + 4 + 0x10) + trailing));
    }

    // The code reference of X64 refuses a negative trailing count, because it reads the operand as ReadDisplacementAddress does.
    [Test]
    public void ReadCodeReference_X64NegativeTrailing_Throws()
    {
        BufferMemory memory = new(new Address(Base), new byte[8], MemoryLayouts.X64);

        Assert.That(
            () => MemoryLayouts.X64.ReadCodeReference(memory, new Address(Base), -1),
            Throws.TypeOf<ArgumentOutOfRangeException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("trailing"));
    }

    // An array of nint on 16-byte pointers keeps the low 8 bytes of each, also past the pointers kept on the stack.
    [Test]
    public void ReadArray_NintOnSixteenBytePointers_KeepsTheLowBytesOfEach()
    {
        const int Count = 9;
        byte[] bytes = new byte[Count * 16];
        for (int i = 0; i < Count; i++)
        {
            bytes[i * 16] = (byte)(i + 1);
            bytes[(i * 16) + 8] = 0xFF;
        }

        BufferMemory memory = new(new Address(Base), bytes, new MemoryLayout<Pointer128>(ByteOrder.LittleEndian));

        Assert.That(memory.ReadArray<nint>(new Address(Base), Count).Unwrap(), Is.EqualTo(new nint[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }));
    }

    // An array of nuint on 3-byte big-endian pointers steps 3 bytes per pointer.
    [Test]
    public void ReadArray_NuintOnThreeBytePointers_StepsThreeBytes()
    {
        BufferMemory memory = new(new Address(Base), [0x01, 0x02, 0x03, 0x04, 0x05, 0x06], new MemoryLayout<Pointer24>(ByteOrder.BigEndian));

        Assert.That(memory.ReadArray<nuint>(new Address(Base), 2).Unwrap(), Is.EqualTo(new nuint[] { 0x010203, 0x040506 }));
    }

    // An enum over an 8-byte or a 1-byte number and an array of doubles follow the layout's byte order.
    [Test]
    public void Read_BigEndianWideAndNarrowValues_FollowTheByteOrder()
    {
        BufferMemory memory = new(new Address(Base),
        [
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0xBF, 0xF0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ], _bigEndian32);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read<WideLevel>(new Address(Base)).Unwrap(), Is.EqualTo(WideLevel.Last));
            Assert.That(memory.Read<NarrowLevel>(new Address(Base)).Unwrap(), Is.EqualTo(NarrowLevel.First));
            Assert.That(memory.ReadArray<double>(new Address(Base + 8), 2).Unwrap(), Is.EqualTo([2.0, -1.0]));
        }
    }

    // ToHostOrder reverses each scalar of an odd or a wide size in a big-endian layout and leaves a little-endian one alone.
    [Test]
    public void ToHostOrder_OddAndWideScalars_ReversesEachScalar()
    {
        byte[] odd = [1, 2, 3, 4, 5, 6];
        byte[] wide = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        byte[] little = [1, 2, 3, 4, 5, 6];

        _bigEndian32.ToHostOrder(odd, 3);
        _bigEndian32.ToHostOrder(wide, 16);
        MemoryLayouts.X86.ToHostOrder(little, 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(odd, Is.EqualTo(new byte[] { 3, 2, 1, 6, 5, 4 }));
            Assert.That(wide, Is.EqualTo(new byte[] { 16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1 }));
            Assert.That(little, Is.EqualTo(new byte[] { 1, 2, 3, 4, 5, 6 }));
        }
    }

    // A 1-byte value of a big-endian layout comes back as it is, without a byte order pass.
    [Test]
    public void Read_OneByteValuesOnBigEndian_SkipsTheByteOrderPass()
    {
        CountingLayout layout = new(new MemoryLayout<uint>(ByteOrder.BigEndian));
        BufferMemory memory = new(new Address(Base), [0xAB, 0x01, 0x00, 0x01], layout);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read<byte>(new Address(Base)).Unwrap(), Is.EqualTo(0xAB));
            Assert.That(memory.Read<sbyte>(new Address(Base)).Unwrap(), Is.EqualTo(unchecked((sbyte)0xAB)));
            Assert.That(memory.Read<bool>(new Address(Base + 1)).Unwrap(), Is.True);
            Assert.That(memory.Read<NarrowLevel>(new Address(Base + 1)).Unwrap(), Is.EqualTo(NarrowLevel.First));
            Assert.That(layout.Calls, Is.Zero);
            Assert.That(memory.Read<short>(new Address(Base + 2)).Unwrap(), Is.EqualTo(1));
            Assert.That(layout.Calls, Is.EqualTo(1));
        }
    }

    // Read on the layout fails for a source shorter than the type, as its docs state.
    [Test]
    public void Read_SourceShorterThanTheType_Throws()
    {
        Assert.That(() => _bigEndian32.Read<int>([0x01, 0x02]), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    // Read on the layout decodes nint at the host's pointer size, not at the layout's.
    [Test]
    public void Read_NintOnTheLayout_SpansTheHostPointerSize()
    {
        byte[] bytes = new byte[IntPtr.Size];
        bytes[IntPtr.Size - 1] = 0x01;
        byte[] shortBytes = new byte[IntPtr.Size - 1];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_bigEndian32.Read<nint>(bytes), Is.EqualTo((nint)1));
            Assert.That(() => _bigEndian32.Read<nint>(shortBytes), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }

    // Deref on 1-byte pointers wraps its sum at 256.
    [Test]
    public void Deref_OneBytePointerPastItsWidth_Wraps()
    {
        BufferMemory memory = new(new Address(Base), [0xF0], new MemoryLayout<byte>(ByteOrder.BigEndian));

        Assert.That(memory.Deref(new Address(Base), 0x20).Unwrap(), Is.EqualTo(new Address(0x10)));
    }

    // Reads in a foreign byte order don't allocate when they succeed.
    [Test]
    public void Read_BigEndianValues_AllocatesNothing()
    {
        BufferMemory memory = new(new Address(Base), [0x00, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x01], _bigEndian32);
        ReadAll(memory);

        long before = GC.GetAllocatedBytesForCurrentThread();
        ReadAll(memory);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.Zero);
    }

    private static void ReadAll(BufferMemory memory)
    {
        _ = memory.Read<int>(new Address(Base));
        _ = memory.Read<Level>(new Address(Base + 4));
        _ = memory.Read<char>(new Address(Base + 6));
        _ = memory.ReadPointer(new Address(Base));
        _ = memory.ReadRelativeAddress(new Address(Base));
    }
}

file enum Level
{
    First = 1,
    Last = 0x0102,
}

file enum NarrowLevel : byte
{
    First = 1,
}

file enum WideLevel : ulong
{
    Last = 0x0102_0304_0506_0708,
}

file readonly record struct Pointer24(
    byte First,
    byte Second,
    byte Third);

file readonly record struct Pointer128(
    ulong Low,
    ulong High);

// Masks the top byte of each pointer, as a target that keeps a tag there.
file sealed class TaggedLayout : MemoryLayout
{
    public override int PointerSize => MemoryLayouts.X64.PointerSize;

    public override Address ReadPointer(ReadOnlySpan<byte> source)
    {
        return new(MemoryLayouts.X64.ReadPointer(source).Value & 0x00FF_FFFF_FFFF_FFFF);
    }

    public override void ToHostOrder(Span<byte> scalars, int scalarSize)
    {
        MemoryLayouts.X64.ToHostOrder(scalars, scalarSize);
    }

    public override Address Truncate(Address address)
    {
        return address;
    }
}

file sealed class SmallPageLayout() : MemoryLayout<uint>(ByteOrder.LittleEndian)
{
    public override int PageSize => 16;
}

// Splits memory into pages of 12 bytes, which start at the multiples of 12.
file sealed class OddPageLayout() : MemoryLayout<uint>(ByteOrder.LittleEndian)
{
    public override int PageSize => 12;
}

// Counts the calls of the byte order pass and leaves the work to the inner layout.
file sealed class CountingLayout(
    MemoryLayout inner) : MemoryLayout
{
    public int Calls { get; private set; }

    public override int PointerSize => inner.PointerSize;

    public override Address ReadPointer(ReadOnlySpan<byte> source)
    {
        return inner.ReadPointer(source);
    }

    public override void ToHostOrder(Span<byte> scalars, int scalarSize)
    {
        Calls++;
        inner.ToHostOrder(scalars, scalarSize);
    }

    public override Address Truncate(Address address)
    {
        return inner.Truncate(address);
    }
}

file sealed class CountingMemory(
    IMemory inner) : IMemory
{
    public MemoryLayout Layout => inner.Layout;

    public int Reads { get; private set; }

    public Result Read(Address address, Span<byte> buffer)
    {
        Reads++;
        return inner.Read(address, buffer);
    }
}
