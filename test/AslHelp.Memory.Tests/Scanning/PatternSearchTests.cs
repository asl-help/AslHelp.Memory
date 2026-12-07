using AslHelp.Memory.Scanning;
using NUnit.Framework;
using System;
using System.Linq;

namespace AslHelp.Memory.Tests.Scanning;

[TestFixture]
public class PatternSearchTests
{
    private static readonly Address _base = new(0x1000);

    // A single match is returned at its address.
    [Test]
    public void ScanRange_OneMatch_ReturnsItsAddress()
    {
        BufferMemory memory = new(_base, [0x00, 0xAB, 0xCD, 0x00], MemoryLayouts.X64);

        var found = PatternSearch.ScanRange(memory, memory.Range, ScanPattern.Parse("AB CD"));

        Assert.That(found, Is.EqualTo([_base + 1]));
    }

    // Every match is returned in ascending order, overlapping ones included.
    [Test]
    public void ScanRange_OverlappingMatches_ReturnsEachOne()
    {
        BufferMemory memory = new(_base, [0xAA, 0xAA, 0xAA, 0x00, 0xAA], MemoryLayouts.X64);

        var found = PatternSearch.ScanRange(memory, memory.Range, ScanPattern.Parse("AA AA"));

        Assert.That(found, Is.EqualTo([_base, _base + 1]));
    }

    // Wildcards match any byte while fixed bytes still have to match.
    [Test]
    public void ScanRange_Wildcards_MatchAnyByte()
    {
        BufferMemory memory = new(_base, [0x48, 0x11, 0x05, 0x48, 0x22, 0x06, 0x48, 0x33, 0x05], MemoryLayouts.X64);

        var found = PatternSearch.ScanRange(memory, memory.Range, ScanPattern.Parse("48 ?? 05"));

        Assert.That(found, Is.EqualTo([_base, _base + 6]));
    }

    // A pattern with no fully fixed byte is still checked at each offset.
    [Test]
    public void ScanRange_OnlyNibbles_MatchesByNibble()
    {
        BufferMemory memory = new(_base, [0x12, 0x4F, 0x40, 0x3F], MemoryLayouts.X64);

        var found = PatternSearch.ScanRange(memory, memory.Range, ScanPattern.Parse("4? ?F"));

        Assert.That(found, Is.EqualTo([_base + 2]));
    }

    // A chunk that can't be read is skipped while the readable chunks are still searched.
    [Test]
    public void ScanRange_AnUnreadableChunk_IsSkipped()
    {
        byte[] bytes = new byte[PatternSearch.ChunkSize];
        bytes[10] = 0xAB;
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        var found = PatternSearch.ScanRange(memory, new(_base, PatternSearch.ChunkSize * 3UL), ScanPattern.Parse("AB"));

        Assert.That(found, Is.EqualTo([_base + 10]));
    }

    // A range shorter than the pattern matches nowhere.
    [Test]
    public void ScanRange_ShorterThanThePattern_ReturnsNothing()
    {
        BufferMemory memory = new(_base, [0xAB], MemoryLayouts.X64);

        Assert.That(PatternSearch.ScanRange(memory, memory.Range, ScanPattern.Parse("AB CD")), Is.Empty);
    }

    // The scan stops reading once the caller takes the first match.
    [Test]
    public void ScanRange_TakingTheFirstMatch_StopsEarly()
    {
        CountingMemory memory = new(new(_base, new byte[PatternSearch.ChunkSize * 4], MemoryLayouts.X64));

        var first = PatternSearch.ScanRange(memory, new(_base, PatternSearch.ChunkSize * 4UL), ScanPattern.Parse("00")).First();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(_base));
            Assert.That(memory.Reads, Is.EqualTo(1));
        }
    }
}

file sealed class CountingMemory(
    BufferMemory memory) : IMemory
{
    public MemoryLayout Layout => memory.Layout;

    public int Reads { get; private set; }

    public Result Read(Address address, Span<byte> buffer)
    {
        Reads++;
        return memory.Read(address, buffer);
    }
}
