using NUnit.Framework;
using System;

namespace AslHelp.Memory.Tests;

public partial class MemoryReaderExtensionsTests
{
    // The page border the test strings end at.
    private const ulong PageEnd = Base + 0x1000;
    // ReadFixedString decodes ASCII up to the first terminator inside the length.
    [Test]
    public void ReadFixedString_Ascii_CutsAtTheTerminator()
    {
        var memory = AtPageEnd([(byte)'a', (byte)'b', 0, (byte)'c'], MemoryLayouts.X86);

        Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Ascii, 4).Unwrap(), Is.EqualTo("ab"));
    }

    // ReadFixedString decodes UTF-8 across multi-byte characters.
    [Test]
    public void ReadFixedString_Utf8_DecodesMultiByteCharacters()
    {
        var memory = AtPageEnd([0xC3, 0xA9, (byte)'e'], MemoryLayouts.X86);

        Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Utf8, 3).Unwrap(), Is.EqualTo("ée"));
    }

    // UTF-16 follows the layout's byte order.
    [Test]
    public void ReadFixedString_Utf16_FollowsTheByteOrder()
    {
        var little = AtPageEnd([(byte)'h', 0, (byte)'i', 0], MemoryLayouts.X86);
        var big = AtPageEnd([0, (byte)'h', 0, (byte)'i'], new MemoryLayout<uint>(ByteOrder.BigEndian));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(little.ReadFixedString(little.Range.Start, StringType.Utf16, 2).Unwrap(), Is.EqualTo("hi"));
            Assert.That(big.ReadFixedString(big.Range.Start, StringType.Utf16, 2).Unwrap(), Is.EqualTo("hi"));
        }
    }

    // ReadString stops at the terminator.
    [Test]
    public void ReadString_Utf16BigEndian_StopsAtTheTerminator()
    {
        var memory = AtPageEnd([0, (byte)'o', 0, (byte)'k', 0, 0], new MemoryLayout<uint>(ByteOrder.BigEndian));

        Assert.That(memory.ReadString(memory.Range.Start, StringType.Utf16, 3).Unwrap(), Is.EqualTo("ok"));
    }

    // ReadString cuts a string without a terminator within the bound after the bound, as a fixed-size buffer in a game
    // fills it up to the last char.
    [Test]
    public void ReadString_NoTerminatorWithinTheBound_CutsAtTheBound()
    {
        var memory = AtPageEnd([(byte)'a', (byte)'b', (byte)'c', (byte)'d', 0], MemoryLayouts.X86);

        Assert.That(memory.ReadString(memory.Range.Start, StringType.Ascii, 3).Unwrap(), Is.EqualTo("abc"));
    }

    // ReadString returns the whole string when exactly the bound comes before the terminator.
    [Test]
    public void ReadString_TerminatorRightAfterTheBound_ReturnsTheWholeString()
    {
        var memory = AtPageEnd([(byte)'a', (byte)'b', (byte)'c', 0], MemoryLayouts.X86);

        Assert.That(memory.ReadString(memory.Range.Start, StringType.Ascii, 3).Unwrap(), Is.EqualTo("abc"));
    }

    // ReadString counts the bound of a UTF-16 string in chars, so the cut keeps whole chars.
    [Test]
    public void ReadString_Utf16WithoutATerminatorWithinTheBound_CutsAtTheBound()
    {
        var memory = AtPageEnd([(byte)'a', 0, (byte)'b', 0, (byte)'c', 0, (byte)'d', 0], MemoryLayouts.X86);

        Assert.That(memory.ReadString(memory.Range.Start, StringType.Utf16, 3).Unwrap(), Is.EqualTo("abc"));
    }

    // ReadString cuts a string that fills the bound at the end of readable memory, where its terminator would be.
    [Test]
    public void ReadString_NoTerminatorAtTheEnd_CutsAtTheBound()
    {
        var memory = AtPageEnd([(byte)'a', (byte)'b', (byte)'c'], MemoryLayouts.X86);

        Assert.That(memory.ReadString(memory.Range.Start, StringType.Ascii, 3).Unwrap(), Is.EqualTo("abc"));
    }

    // ReadString reads a string that ends close to the end of readable memory.
    [Test]
    public void ReadString_NearTheEnd_ReadsTheString()
    {
        var memory = AtPageEnd([(byte)'x', 0], MemoryLayouts.X86);

        Assert.That(memory.ReadString(memory.Range.Start, StringType.Utf8).Unwrap(), Is.EqualTo("x"));
    }

    // A UTF-16 string longer than the stack space reads through pooled space.
    [Test]
    public void ReadString_LongUtf16_ReadsTheString()
    {
        string text = new('z', 2000);
        byte[] bytes = new byte[(text.Length + 1) * 2];
        System.Text.Encoding.Unicode.GetBytes(text, 0, text.Length, bytes, 0);
        var memory = AtPageEnd(bytes, MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Utf16, text.Length).Unwrap(), Is.EqualTo(text));
            Assert.That(memory.ReadString(memory.Range.Start, StringType.Utf16, 4000).Unwrap(), Is.EqualTo(text));
        }
    }

    // A non-zero second byte reads as UTF-8.
    [Test]
    public void StringTypeAuto_AsciiLooking_ReadsUtf8()
    {
        var memory = AtPageEnd([(byte)'h', 0xC3, 0xA9, 0], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Auto, 4).Unwrap(), Is.EqualTo("hé"));
            Assert.That(memory.ReadString(memory.Range.Start, StringType.Auto).Unwrap(), Is.EqualTo("hé"));
        }
    }

    // Two chars with a 0 high byte read as UTF-16 with the length counted in chars, but a read up to a terminator reads
    // UTF-8.
    [Test]
    public void StringTypeAuto_Utf16Looking_ReadsUtf16WithALength()
    {
        var memory = AtPageEnd([(byte)'h', 0, (byte)'i', 0, 0, 0], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Auto, 3).Unwrap(), Is.EqualTo("hi"));
            Assert.That(memory.ReadString(memory.Range.Start, StringType.Auto).Unwrap(), Is.EqualTo("h"));
        }
    }

    // A one-char string reads as UTF-8, because its second char is a terminator and not a Latin char.
    [Test]
    public void StringTypeAuto_OneChar_ReadsTheChar()
    {
        var utf8 = AtPageEnd([(byte)'x'], MemoryLayouts.X86);
        var utf16 = AtPageEnd([(byte)'x', 0, 0, 0], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(utf8.ReadFixedString(utf8.Range.Start, StringType.Auto, 1).Unwrap(), Is.EqualTo("x"));
            Assert.That(utf16.ReadFixedString(utf16.Range.Start, StringType.Auto, 2).Unwrap(), Is.EqualTo("x"));
            Assert.That(utf16.ReadString(utf16.Range.Start, StringType.Auto).Unwrap(), Is.EqualTo("x"));
        }
    }

    // An empty string reads as empty, with or without a length.
    [Test]
    public void StringTypeAuto_Empty_IsEmpty()
    {
        var memory = AtPageEnd([0, 0, 0, 0], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Auto, 0).Unwrap(), Is.Empty);
            Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Auto, 2).Unwrap(), Is.Empty);
            Assert.That(memory.ReadString(memory.Range.Start, StringType.Auto, 0).Unwrap(), Is.Empty);
        }
    }

    // An odd length reads the second half of a UTF-16 string after the detection.
    [Test]
    public void StringTypeAuto_OddLength_ReadsEveryUnit()
    {
        var utf8 = AtPageEnd([(byte)'a', (byte)'b', (byte)'c'], MemoryLayouts.X86);
        var utf16 = AtPageEnd([(byte)'a', 0, (byte)'b', 0, (byte)'c', 0], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(utf8.ReadFixedString(utf8.Range.Start, StringType.Auto, 3).Unwrap(), Is.EqualTo("abc"));
            Assert.That(utf16.ReadFixedString(utf16.Range.Start, StringType.Auto, 3).Unwrap(), Is.EqualTo("abc"));
            Assert.That(utf16.ReadString(utf16.Range.Start, StringType.Auto, 2).Unwrap(), Is.EqualTo("a"));
        }
    }

    // A string at the end of readable memory reads without a read past it.
    [Test]
    public void StringTypeAuto_AtTheEnd_ReadsTheString()
    {
        var utf8 = AtPageEnd([(byte)'h', (byte)'i', 0], MemoryLayouts.X86);
        var utf16 = AtPageEnd([(byte)'h', 0, (byte)'i', 0, 0, 0], MemoryLayouts.X86);
        var empty = AtPageEnd([0], MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(utf8.ReadFixedString(utf8.Range.Start, StringType.Auto, 3).Unwrap(), Is.EqualTo("hi"));
            Assert.That(utf8.ReadString(utf8.Range.Start, StringType.Auto).Unwrap(), Is.EqualTo("hi"));
            Assert.That(utf16.ReadString(utf16.Range.Start, StringType.Auto).Unwrap(), Is.EqualTo("h"));
            Assert.That(empty.ReadString(empty.Range.Start, StringType.Auto).Unwrap(), Is.Empty);
        }
    }

    // A UTF-16 string that runs past readable memory fails on the read of its second half.
    [Test]
    public void ReadFixedString_AutoUtf16PastTheEnd_ReturnsAnError()
    {
        var memory = AtPageEnd([(byte)'h', 0, (byte)'i', 0, (byte)'!'], MemoryLayouts.X86);

        Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Auto, 3).IsErr, Is.True);
    }

    // Fewer than four readable bytes read as UTF-8 within the length.
    [Test]
    public void ReadFixedString_AutoFewerThan4Bytes_ReadsUtf8()
    {
        var memory = AtPageEnd([(byte)'h', 0, (byte)'i'], MemoryLayouts.X86);

        Assert.That(memory.ReadFixedString(memory.Range.Start, StringType.Auto, 3).Unwrap(), Is.EqualTo("h"));
    }

    // The guess looks at the high bytes of the first two chars in the layout's byte order.
    [Test]
    public void StringTypeAuto_BigEndian_FollowsTheByteOrder()
    {
        var utf16 = AtPageEnd([0, (byte)'h', 0, (byte)'i', 0, 0], new MemoryLayout<uint>(ByteOrder.BigEndian));
        var utf8 = AtPageEnd([(byte)'h', 0, (byte)'i', 0], new MemoryLayout<uint>(ByteOrder.BigEndian));
        var nonLatin = AtPageEnd([0, (byte)'A', 0x30, 0x42], new MemoryLayout<uint>(ByteOrder.BigEndian));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(utf16.ReadFixedString(utf16.Range.Start, StringType.Auto, 3).Unwrap(), Is.EqualTo("hi"));
            Assert.That(utf16.ReadString(utf16.Range.Start, StringType.Auto).Unwrap(), Is.Empty);
            Assert.That(utf8.ReadFixedString(utf8.Range.Start, StringType.Auto, 4).Unwrap(), Is.EqualTo("h"));
            Assert.That(utf8.ReadString(utf8.Range.Start, StringType.Auto).Unwrap(), Is.EqualTo("h"));
            Assert.That(nonLatin.ReadFixedString(nonLatin.Range.Start, StringType.Auto, 2).Unwrap(), Is.Empty);
        }
    }

    // Only a [x, 0, y, 0] start with non-zero x and y reads as UTF-16.
    [TestCase(new byte[] { 0x41, 0x00, 0x42, 0x00, 0x00, 0x00 }, 3, "AB")]
    [TestCase(new byte[] { 0x41, 0x00, 0x42, 0x00 }, 2, "AB")]
    [TestCase(new byte[] { 0x41, 0x42, 0x00, 0x43 }, 4, "AB")]
    [TestCase(new byte[] { 0x00, 0x41, 0x42, 0x00 }, 4, "")]
    [TestCase(new byte[] { 0x42, 0x30, 0x00, 0x00 }, 4, "B0")]
    [TestCase(new byte[] { 0x41, 0x00, 0x00, 0x00 }, 2, "A")]
    [TestCase(new byte[] { 0x41, 0x00, 0x42, 0x30 }, 2, "A")]
    [TestCase(new byte[] { 0x41 }, 1, "A")]
    public void ReadFixedString_Auto_PicksUtf16OnlyForLatinUtf16(byte[] bytes, int length, string expected)
    {
        BufferMemory memory = new(new Address(Base), bytes, MemoryLayouts.X86);

        Assert.That(memory.ReadFixedString(new Address(Base), StringType.Auto, length).Unwrap(), Is.EqualTo(expected));
    }

    // An unreadable address costs ReadString two reads: the read up to the page border and one unit after it failed.
    [Test]
    public void ReadString_UnreadableAddress_ReadsTwice()
    {
        CountingReader memory = new(AtPageEnd([(byte)'x', 0], MemoryLayouts.X86));

        var read = memory.ReadString(Address.Zero, StringType.Utf8);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.IsErr, Is.True);
            Assert.That(memory.Reads, Is.EqualTo(2));
        }
    }

    // A UTF-16 string that a page border splits inside a char still reads, because only whole chars are scanned.
    [Test]
    public void ReadString_Utf16SplitByAPageBorder_ReadsTheString()
    {
        byte[] bytes = new byte[6 + 0x1000];
        bytes[1] = (byte)'h';
        bytes[3] = (byte)'i';
        BufferMemory memory = new(new Address(PageEnd - 6), bytes, MemoryLayouts.X86);

        Assert.That(memory.ReadString(new Address(PageEnd - 5), StringType.Utf16).Unwrap(), Is.EqualTo("hi"));
    }

    // Memory that ends inside a page fails the read up to the page border, so the read goes on unit by unit.
    [Test]
    public void ReadString_MemoryEndsInsideAPage_ReadsTheString()
    {
        BufferMemory memory = new(new Address(Base + 0x10), [(byte)'h', (byte)'i', 0], MemoryLayouts.X86);

        Assert.That(memory.ReadString(memory.Range.Start, StringType.Ascii).Unwrap(), Is.EqualTo("hi"));
    }

    // A UTF-16 string at an odd address goes on in whole chars after its read up to the page border, so a string that
    // runs to the end of memory inside a page is cut at maxLength.
    [Test]
    public void ReadString_Utf16AtAnOddAddressWithoutATerminator_CutsAtMaxLength()
    {
        byte[] bytes = new byte[17];
        bytes.AsSpan().Fill(0x41);
        BufferMemory memory = new(new Address(0x1FFF), bytes, MemoryLayouts.X86);

        var read = memory.ReadString(memory.Range.Start, StringType.Utf16, 8);

        Assert.That(read.Unwrap(), Is.EqualTo(new string('䅁', 8)));
    }

    // An undefined type and a length past the bound throw for both reads.
    [Test]
    public void ReadString_AnUndefinedTypeOrALengthPastTheBound_Throws()
    {
        var memory = AtPageEnd([(byte)'x', 0], MemoryLayouts.X86);
        var start = memory.Range.Start;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => memory.ReadString(start, (StringType)9),
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Property("ParamName").EqualTo("type"));
            Assert.That(
                () => memory.ReadString(start, StringType.Utf16, int.MaxValue / 2),
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Property("ParamName").EqualTo("maxLength"));
            Assert.That(
                () => memory.ReadFixedString(start, (StringType)9, 1),
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Property("ParamName").EqualTo("type"));
            Assert.That(
                () => memory.ReadFixedString(start, StringType.Utf8, (int.MaxValue / 2) + 1),
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Property("ParamName").EqualTo("length"));
        }
    }

    // Place a string at the end of a page, so a test reads it with one read.
    private static BufferMemory AtPageEnd(byte[] bytes, MemoryLayout layout)
    {
        return new(new Address(PageEnd - (ulong)bytes.Length), bytes, layout);
    }

    private sealed class CountingReader(
        IMemoryReader inner) : IMemoryReader
    {
        public MemoryLayout Layout => inner.Layout;

        public int Reads { get; private set; }

        public Result Read(Address address, Span<byte> buffer)
        {
            Reads++;
            return inner.Read(address, buffer);
        }
    }
}
