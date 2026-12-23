using AslHelp.Memory.Patching.Pools;
using AslHelp.Memory.Patching.Stubs;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests.Pools;

[TestFixture]
public class PatchPoolTests
{
    private static readonly Address _start = new(0x7FF6_0000_0000);

    // Code grows up from the start, and records grow down from the end in steps of 8 bytes.
    [Test]
    public void Take_AStub_PlacesTheNextCodeAfterItAndTheNextRecordBeforeItsRecord()
    {
        PatchPool pool = new(_start, PatchPool.DefaultSize, 0x1000);
        var firstRecord = pool.GetNextRecord(8);

        pool.Take(CreateStub(pool, 20, 8));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstRecord, Is.EqualTo(new MemoryRange(_start + 0xFFF8, 8)));
            Assert.That(pool.NextCode, Is.EqualTo(_start + 20));
            Assert.That(pool.GetNextRecord(12), Is.EqualTo(new MemoryRange(_start + 0xFFE8, 12)));
        }
    }

    // A stub without a record doesn't use up space for the records of other stubs.
    [Test]
    public void Take_AStubWithoutARecord_LeavesTheNextRecordWhereItWas()
    {
        PatchPool pool = new(_start, PatchPool.DefaultSize, 0x1000);
        pool.Take(CreateStub(pool, 20, 4));

        pool.Take(CreateStub(pool, 20, 0));

        Assert.That(pool.GetNextRecord(8), Is.EqualTo(new MemoryRange(_start + 0xFFF0, 8)));
    }

    // Code and record each get whole pages. An allocation is always a multiple of 64 KB.
    [TestCase(1, 0, 0x1000, 0x1_0000)]
    [TestCase(0xF000, 0x1000, 0x1000, 0x1_0000)]
    [TestCase(0xF001, 0x1000, 0x1000, 0x2_0000)]
    [TestCase(0xC000, 1, 0x4000, 0x1_0000)]
    [TestCase(0xC001, 1, 0x4000, 0x2_0000)]
    [TestCase(1, 0x2_0000, 0x1000, 0x3_0000)]
    public void SizeFor_CodeAndRecord_ReturnsASizeThatBothFitIn(int codeLength, int recordSize, int pageSize, int expected)
    {
        int size = PatchPool.SizeFor(codeLength, recordSize, pageSize);
        PatchPool pool = new(_start, size, pageSize);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(size, Is.EqualTo(expected));
            Assert.That(pool.Fits(CreateStub(pool, codeLength, recordSize)), Is.True);
        }
    }

    // The last page belongs to the records, so code can fill the pages up to it and not a byte more.
    [TestCase(0x1000, 0xF000, true)]
    [TestCase(0x1000, 0xF001, false)]
    [TestCase(0x4000, 0xC000, true)]
    [TestCase(0x4000, 0xC001, false)]
    public void Fits_CodeUpToTheRecordPage_ReturnsWhetherItEndsAtThePageBorder(int pageSize, int codeSize, bool expected)
    {
        PatchPool pool = new(_start, PatchPool.DefaultSize, pageSize);

        Assert.That(pool.Fits(CreateStub(pool, codeSize, 8)), Is.EqualTo(expected));
    }

    // A record that needs a new page doesn't get one that has code.
    [Test]
    public void Fits_RecordWouldReachTheCodePage_ReturnsFalse()
    {
        PatchPool pool = new(_start, PatchPool.DefaultSize, 0x1000);
        pool.Take(CreateStub(pool, 0xF000, 0x1000));

        Assert.That(pool.Fits(CreateStub(pool, 0, 8)), Is.False);
    }

    // Code that ends 1 byte into a page keeps the records out of all of it.
    [TestCase(0xE000, true)]
    [TestCase(0xE001, false)]
    public void Fits_RecordNeedsAnotherPage_ReturnsWhetherThatPageHasNoCode(int codeSize, bool expected)
    {
        PatchPool pool = new(_start, PatchPool.DefaultSize, 0x1000);
        pool.Take(CreateStub(pool, codeSize, 0x1000));

        Assert.That(pool.Fits(CreateStub(pool, 0, 8)), Is.EqualTo(expected));
    }

    // The jump at the entry and the jump back both have to reach, so the far end of the pool counts too.
    [TestCase(0x7FFE_FFECL, true)]
    [TestCase(0x7FFE_FFEDL, false)]
    [TestCase(-0x7FFF_FFECL, true)]
    [TestCase(-0x7FFF_FFEDL, false)]
    public void CanReach_PoolAtTheEdgeOfAJump_ReturnsWhetherEveryByteIsInReach(long distance, bool expected)
    {
        PatchPool pool = new(_start, PatchPool.DefaultSize, 0x1000);

        Assert.That(pool.CanReach(_start - distance), Is.EqualTo(expected));
    }

    private static Stub CreateStub(PatchPool pool, int codeSize, int recordSize)
    {
        return new(pool.NextCode, pool.GetNextRecord(recordSize), new byte[codeSize], 0, new([], 0, false, [], []), false);
    }
}
