using AslHelp.Memory.Scanning;
using NUnit.Framework;

namespace AslHelp.Memory.Tests;

[TestFixture]
public class BufferMemoryTests
{
    private static readonly Address _base = new(0x1000);

    // Range spans the array from the base address.
    [Test]
    public void Range_AnArray_StartsAtTheBaseAndSpansTheArray()
    {
        BufferMemory memory = new(_base, new byte[16], MemoryLayouts.X64);

        Assert.That(memory.Range, Is.EqualTo(new MemoryRange(_base, 16)));
    }

    // A write changes the mapped array.
    [Test]
    public void Write_InsideTheArray_ChangesTheArray()
    {
        byte[] bytes = new byte[4];
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X86);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Write(_base + 1, [0xAB, 0xCD]).IsOk, Is.True);
            Assert.That(bytes, Is.EqualTo(new byte[] { 0x00, 0xAB, 0xCD, 0x00 }));
        }
    }

    // A read that starts inside the array but ends past it fails whole.
    [Test]
    public void Read_PastTheEnd_ReturnsAnError()
    {
        BufferMemory memory = new(_base, new byte[4], MemoryLayouts.X86);

        Assert.That(memory.Read(_base + 2, new byte[4]).IsErr, Is.True);
    }

    // A read below the base address fails.
    [Test]
    public void Read_BelowTheBase_ReturnsAnError()
    {
        BufferMemory memory = new(_base, new byte[4], MemoryLayouts.X86);

        Assert.That(memory.Read(_base - 1, new byte[1]).IsErr, Is.True);
    }

    // A write longer than the array fails instead of wrapping the bounds check.
    [Test]
    public void Write_LongerThanTheArray_ReturnsAnError()
    {
        BufferMemory memory = new(_base, new byte[2], MemoryLayouts.X86);

        Assert.That(memory.Write(_base, new byte[3]).IsErr, Is.True);
    }

    // A search returns the addresses of the matches counted from the base.
    [Test]
    public void Scan_Matches_ReturnsAddressesFromTheBase()
    {
        BufferMemory memory = new(_base, [0xAB, 0xCD, 0x00, 0xAB, 0xCD], MemoryLayouts.X64);

        Assert.That(memory.Scan(memory.Range, ScanPattern.Parse("AB CD")), Is.EqualTo([_base, _base + 3]));
    }

    // A range past the bytes searches the mapped bytes and finds a match only when the match lies whole inside the range.
    [Test]
    public void Scan_ARangePastTheBuffer_SearchesTheMappedBytes()
    {
        BufferMemory memory = new(_base, [0xAB, 0xCD, 0x00, 0xAB, 0xCD], MemoryLayouts.X64);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Scan(new(_base - 0x10, 0x100), ScanPattern.Parse("AB CD")), Is.EqualTo([_base, _base + 3]));
            Assert.That(memory.Scan(new(_base + 1, 3), ScanPattern.Parse("AB CD")), Is.Empty);
            Assert.That(memory.Scan(new(_base + 3, 0x100), ScanPattern.Parse("AB CD")), Is.EqualTo([_base + 3]));
        }
    }
}
