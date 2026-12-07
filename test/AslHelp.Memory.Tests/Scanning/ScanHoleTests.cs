using AslHelp.Memory.Scanning;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AslHelp.Memory.Tests.Scanning;

[TestFixture]
public class ScanHoleTests
{
    private static readonly Address _base = new(0x1000);

    // A range that reaches past the end of readable memory still searches the readable part.
    [Test]
    public void ScanRange_PastTheEndOfReadableMemory_SearchesTheReadablePart()
    {
        byte[] bytes = new byte[0x3000];
        bytes[0x2FF0] = 0x99;
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        var found = PatternSearch.ScanRange(memory, new(_base, 0x8000), ScanPattern.Parse("99"));

        Assert.That(found, Is.EqualTo([_base + 0x2FF0]));
    }

    // A range across an unreadable page still searches the pages on both sides of it.
    [Test]
    public void ScanRange_AcrossAnUnreadablePage_SearchesBothSides()
    {
        byte[] bytes = new byte[0x4000];
        bytes[0x800] = 0x99;
        bytes[0x3800] = 0x99;
        HoleMemory memory = new(new(_base, bytes, MemoryLayouts.X64), new(_base + 0x2000, 0x1000));

        var found = PatternSearch.ScanRange(memory, new(_base, 0x4000), ScanPattern.Parse("99"));

        Assert.That(found, Is.EqualTo([_base + 0x800, _base + 0x3800]));
    }

    // A range that ends half a page into an unreadable page still searches the readable page before it.
    [Test]
    public void ScanRange_EndingInAnUnreadablePage_SearchesThePageBefore()
    {
        byte[] bytes = new byte[0x2000];
        bytes[0xE00] = 0x99;
        HoleMemory memory = new(new(_base, bytes, MemoryLayouts.X64), new(_base + 0x1000, 0x1000));

        var found = PatternSearch.ScanRange(memory, new(_base, 0x1800), ScanPattern.Parse("99"));

        Assert.That(found, Is.EqualTo([_base + 0xE00]));
    }

    // A range that starts inside a page splits at the page borders, so the part before the unreadable page is searched.
    [Test]
    public void ScanRange_StartingInsideAPage_SplitsAtThePageBorders()
    {
        byte[] bytes = new byte[0x3000];
        bytes[0xF00] = 0x99;
        HoleMemory memory = new(new(_base, bytes, MemoryLayouts.X64), new(_base + 0x1000, 0x1000));

        var found = PatternSearch.ScanRange(memory, new(_base + 0x100, 0x1800), ScanPattern.Parse("99"));

        Assert.That(found, Is.EqualTo([_base + 0xF00]));
    }

    // A memory that lists its regions reads each readable part once instead of splitting the failed read.
    [Test]
    public void ScanRange_OverListedRegions_ReadsEachReadablePartOnce()
    {
        byte[] bytes = new byte[0x4000];
        bytes[0x800] = 0x99;
        bytes[0x3800] = 0x99;
        RegionHoleMemory memory = new(new(_base, bytes, MemoryLayouts.X64), new(_base + 0x2000, 0x1000));

        var found = PatternSearch.ScanRange(memory, new(_base, 0x4000), ScanPattern.Parse("99")).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(found, Is.EqualTo([_base + 0x800, _base + 0x3800]));
            Assert.That(memory.Reads, Is.EqualTo(3));
        }
    }

    // A range larger than the pattern returns every match inside it in order.
    [Test]
    public void ScanRange_ManyBytes_ReturnsEachMatch()
    {
        byte[] bytes = new byte[0x400];
        bytes[0x010] = 0x99;
        bytes[0x300] = 0x99;
        bytes[0x3FF] = 0x99;
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        var found = PatternSearch.ScanRange(memory, new(_base, 0x3FF), ScanPattern.Parse("99"));

        Assert.That(found, Is.EqualTo([_base + 0x10, _base + 0x300]));
    }

    // A range with 2 matches in one chunk is read once for both of them.
    [Test]
    public void ScanRange_TwoMatches_ReadsTheChunkOnce()
    {
        BufferMemory inner = new(_base, [0xAB, 0x99, 0x00, 0x99], MemoryLayouts.X64);
        CountingMemory memory = new(inner);

        var found = PatternSearch.ScanRange(memory, inner.Range, ScanPattern.Parse("99")).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(found, Is.EqualTo([_base + 1, _base + 3]));
            Assert.That(memory.Reads, Is.EqualTo(1));
        }
    }

    // A module with an unreadable page in its middle is still searched on both sides of the page.
    [Test]
    public void ScanRange_HoleInTheMiddleOfAModule_SearchesBothSides()
    {
        byte[] bytes = new byte[3 * PatternSearch.ChunkSize];
        bytes[0x100] = 0x99;
        bytes[PatternSearch.ChunkSize + 0x100] = 0x99;
        bytes[PatternSearch.ChunkSize + 0x3000] = 0x99;
        bytes[(2 * PatternSearch.ChunkSize) + 0x100] = 0x99;
        HoleMemory memory = new(new(_base, bytes, MemoryLayouts.X64), new(_base + PatternSearch.ChunkSize + 0x2000, 0x1000));

        var found = PatternSearch.ScanRange(memory, new(_base, (ulong)bytes.Length), ScanPattern.Parse("99"));

        Assert.That(found, Is.EqualTo(
        [
            _base + 0x100,
            _base + PatternSearch.ChunkSize + 0x100,
            _base + PatternSearch.ChunkSize + 0x3000,
            _base + (2 * PatternSearch.ChunkSize) + 0x100,
        ]));
    }

    // A match across the border of two chunks is found once when the later chunk has an unreadable page, because the
    // readable part of that chunk keeps the bytes it repeats from the chunk before.
    [Test]
    public void ScanRange_MatchAcrossAChunkBorderNextToAHole_IsFoundOnce()
    {
        byte[] bytes = new byte[2 * PatternSearch.ChunkSize];
        bytes[PatternSearch.ChunkSize - 2] = 0xAA;
        bytes[PatternSearch.ChunkSize - 1] = 0xBB;
        bytes[PatternSearch.ChunkSize] = 0xCC;
        bytes[PatternSearch.ChunkSize + 1] = 0xDD;
        HoleMemory memory = new(new(_base, bytes, MemoryLayouts.X64), new(_base + PatternSearch.ChunkSize + 0x1000, 0x1000));

        var found = PatternSearch.ScanRange(memory, new(_base, (ulong)bytes.Length), ScanPattern.Parse("AA BB CC DD"));

        Assert.That(found, Is.EqualTo([_base + PatternSearch.ChunkSize - 2]));
    }

    // A failed chunk read is split down to pages, so a chunk with one unreadable page costs a bounded number of reads.
    [Test]
    public void ScanRange_ChunkWithOneUnreadablePage_ReadsOnlyItsSplit()
    {
        byte[] bytes = new byte[PatternSearch.ChunkSize];
        HoleMemory inner = new(new(_base, bytes, MemoryLayouts.X64), new(_base + 0x8000, 0x1000));
        CountingMemory memory = new(inner);

        _ = PatternSearch.ScanRange(memory, new(_base, (ulong)bytes.Length), ScanPattern.Parse("99")).ToList();

        // 1 failed chunk read, then 2 reads for each of the 4 halvings from 16 pages down to the hole page.
        Assert.That(memory.Reads, Is.EqualTo(1 + (2 * 4)));
    }

    // A layout whose page size isn't a power of 2 splits a failed read at its own page borders, so the bytes right next
    // to an unreadable page are still searched.
    [Test]
    public void ScanRange_PageSizeNotAPowerOfTwo_SplitsAtThoseBorders()
    {
        byte[] bytes = new byte[0x2000];
        bytes[0x7FF] = 0x99;
        bytes[0xE00] = 0x99;
        HoleMemory memory = new(new(_base, bytes, new OddPageLayout()), new(_base + 0x800, 0x600));

        var found = PatternSearch.ScanRange(memory, new(_base, (ulong)bytes.Length), ScanPattern.Parse("99"));

        Assert.That(found, Is.EqualTo([_base + 0x7FF, _base + 0xE00]));
    }
}

// Splits memory into pages of 0x600 bytes, which start at the multiples of 0x600.
file sealed class OddPageLayout() : MemoryLayout<ulong>(ByteOrder.LittleEndian)
{
    public override int PageSize => 0x600;
}

// Fails every read that touches the hole, like a guard page in the middle of mapped memory.
file sealed class HoleMemory(
    BufferMemory memory,
    MemoryRange hole) : IMemory
{
    public MemoryLayout Layout => memory.Layout;

    public Result Read(Address address, Span<byte> buffer)
    {
        bool touchesHole = address < hole.End && address + buffer.Length > hole.Start;
        return memory.Read(touchesHole ? memory.Range.End : address, buffer);
    }
}

// Fails every read that touches the hole and lists the hole as a region that allows no access.
file sealed class RegionHoleMemory(
    BufferMemory memory,
    MemoryRange hole) : IMemory, IMemoryRegions
{
    public MemoryLayout Layout => memory.Layout;

    public int Reads { get; private set; }

    public Result Read(Address address, Span<byte> buffer)
    {
        Reads++;
        bool touchesHole = address < hole.End && address + buffer.Length > hole.Start;
        return memory.Read(touchesHole ? memory.Range.End : address, buffer);
    }

    public Result<IReadOnlyList<MemoryRegion>> GetRegions(MemoryRange range)
    {
        MemoryRegion[] regions =
        [
            new(new(memory.Range.Start, hole.Start.Value - memory.Range.Start.Value), MemoryProtection.Read),
            new(hole, MemoryProtection.None),
            new(new(hole.End, memory.Range.End.Value - hole.End.Value), MemoryProtection.Read),
        ];

        return regions;
    }
}

file sealed class CountingMemory(
    IMemory memory) : IMemory
{
    public MemoryLayout Layout => memory.Layout;

    public int Reads { get; private set; }

    public Result Read(Address address, Span<byte> buffer)
    {
        Reads++;
        return memory.Read(address, buffer);
    }
}
