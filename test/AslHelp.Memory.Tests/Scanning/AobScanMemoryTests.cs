using AslHelp.Memory.Scanning;
using AslHelp.Memory.Tests.Pe;
using NUnit.Framework;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace AslHelp.Memory.Tests.Scanning;

[TestFixture]
public class AobScanMemoryTests
{
    private static readonly Address _base = new(0x400000);

    // A scan of a range returns the addresses of the matches.
    [Test]
    public void Memory_OverARange_ReturnsAddresses()
    {
        var memory = Memory((0x08, 0x90), (0x20, 0x90));

        Assert.That(AobScan.Memory(memory, memory.Range, [ScanStep.Forward("90", 1)]), Is.EqualTo([_base + 0x09, _base + 0x21]));
    }

    // A scan of a module runs the same steps from the start of the module.
    [Test]
    public void Memory_OverAModule_ReturnsAddresses()
    {
        var memory = Memory((0x08, 0x90), (0x20, 0x90));

        var found = AobScan.Memory(memory, Module(memory), [ScanStep.Offset(0x10), ScanStep.Within(0x20).Forward("90")]);

        Assert.That(found, Is.EqualTo([_base + 0x20]));
    }

    // An export step finds the export of the image the area starts at, with a module and with a bare range.
    [Test]
    public void Memory_Export_ReturnsTheExportPlusTheOffset()
    {
        var image = PeImage.Create(true, ["Alpha", "Beta"]);
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);
        var expected = _base + image.GetFunctionRva("Beta") + 2;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(AobScan.Memory(memory, Module(memory), [ScanStep.Export("Beta", 2)]), Is.EqualTo([expected]));
            Assert.That(AobScan.Memory(memory, memory.Range, [ScanStep.Export("Beta", 2)]), Is.EqualTo([expected]));
        }
    }

    // A global step on x64 adds the RIP-relative displacement to the end of the instruction, after the trailing bytes.
    [TestCase(0)]
    [TestCase(1)]
    public void Memory_GlobalOnX64_FollowsTheDisplacement(int trailing)
    {
        byte[] bytes = new byte[0x40];
        new byte[] { 0x48, 0x8B, 0x05 }.CopyTo(bytes, 0x10);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x13), 0x20);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Forward("48 8B 05", 3), ScanStep.Global(trailing: trailing)]);

        Assert.That(found, Is.EqualTo([_base + 0x13 + 4 + trailing + 0x20]));
    }

    // A global step on x86 returns the operand as the absolute address, whatever the trailing count is.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(7)]
    public void Memory_GlobalOnX86_ReturnsTheAbsoluteOperand(int trailing)
    {
        byte[] bytes = new byte[0x40];
        bytes[0x10] = 0xA1;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x11), 0x401000);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X86);

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Forward("A1", 1), ScanStep.Global(trailing: trailing)]);

        Assert.That(found, Is.EqualTo([new Address(0x401000)]));
    }

    // A global step on an 8-byte layout outside the catalog returns the absolute pointer, whatever the trailing count is.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(7)]
    public void Memory_GlobalOnAPlainEightByteLayout_ReturnsTheAbsolutePointer(int trailing)
    {
        byte[] bytes = new byte[0x40];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0x10), 0xDEAD0);
        BufferMemory memory = new(_base, bytes, new MemoryLayout<ulong>(ByteOrder.LittleEndian));

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Offset(0x10), ScanStep.Global(trailing: trailing)]);

        Assert.That(found, Is.EqualTo([new Address(0xDEAD0)]));
    }

    // A displacement step counts the distance from the end of the instruction, after the trailing bytes, and adds the offset
    // after the read.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void Memory_Displacement_CountsFromTheInstructionEnd(int trailing)
    {
        byte[] bytes = new byte[0x40];
        bytes[0x20] = 0xE8;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x21), -0x15);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Forward("E8", 1), ScanStep.Displacement(2, trailing)]);

        Assert.That(found, Is.EqualTo([_base + 0x21 + 4 + trailing - 0x15 + 2]));
    }

    // A pointer step reads the layout's pointer size and adds the offset after the read.
    [Test]
    public void Memory_Pointer_FollowsThePointerPlusTheOffset()
    {
        byte[] bytes = new byte[0x20];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0x10), 0xDEAD0);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Offset(0x10), ScanStep.Pointer(-0x10)]);

        Assert.That(found, Is.EqualTo([new Address(0xDEAC0)]));
    }

    // A match whose operand can't be read is skipped while the other match still comes back.
    [Test]
    public void Memory_AnUnreadableOperand_SkipsThatCandidate()
    {
        var memory = Memory((0x00, 0x90), (0x3C, 0x90));

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Forward("90"), ScanStep.Pointer()]);

        Assert.That(found, Is.EqualTo([new Address(0x90)]));
    }

    // A global step refuses a negative trailing count when it's created and takes 0.
    [Test]
    public void Global_NegativeTrailing_Throws()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => ScanStep.Global(trailing: -1),
                Throws.TypeOf<ArgumentOutOfRangeException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("trailing"));
            Assert.That(() => ScanStep.Global(trailing: 0), Throws.Nothing);
        }
    }

    // A displacement step refuses a negative trailing count when it's created and takes 0.
    [Test]
    public void Displacement_NegativeTrailing_Throws()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => ScanStep.Displacement(trailing: -1),
                Throws.TypeOf<ArgumentOutOfRangeException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("trailing"));
            Assert.That(() => ScanStep.Displacement(trailing: 0), Throws.Nothing);
        }
    }

    // A step that ignores the position before it fails both memory scans at the call, before anything is enumerated.
    [TestCaseSource(nameof(AreaSteps))]
    public void Memory_AreaStepAfterTheFirst_ThrowsAtTheCall(IScanStep<IMemory> step)
    {
        var memory = Memory();
        IScanStep<IMemory>[] steps = [ScanStep.Offset(1), step];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => AobScan.Memory(memory, memory.Range, steps),
                Throws.ArgumentException.With.Property(nameof(ArgumentException.ParamName)).EqualTo("steps"));
            Assert.That(
                () => AobScan.Memory(memory, Module(memory), steps),
                Throws.ArgumentException.With.Property(nameof(ArgumentException.ParamName)).EqualTo("steps"));
        }
    }

    // A step that ignores the position before it fails a follow at the call, before anything is enumerated.
    [TestCaseSource(nameof(AreaSteps))]
    public void Follow_AreaStepAfterTheFirst_ThrowsAtTheCall(IScanStep<IMemory> step)
    {
        var memory = Memory();

        Assert.That(
            () => AobScan.Follow(memory, new ScanArea(memory.Range), [ScanStep.Offset(1), step]),
            Throws.ArgumentException.With.Property(nameof(ArgumentException.ParamName)).EqualTo("steps"));
    }

    // A null step fails both memory scans and a follow at the call, before anything is enumerated. The message counts
    // its position from 1.
    [TestCaseSource(nameof(NullSteps))]
    public void Memory_NullStep_ThrowsAtTheCall(IScanStep<IMemory>[] steps, int position)
    {
        var memory = Memory();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                () => AobScan.Memory(memory, memory.Range, steps),
                Throws.ArgumentException
                    .With.Property(nameof(ArgumentException.ParamName)).EqualTo("steps")
                    .And.Message.StartsWith(SR.FormatScanStepNull(position)));
            Assert.That(
                () => AobScan.Memory(memory, Module(memory), steps),
                Throws.ArgumentException
                    .With.Property(nameof(ArgumentException.ParamName)).EqualTo("steps")
                    .And.Message.StartsWith(SR.FormatScanStepNull(position)));
            Assert.That(
                () => AobScan.Follow(memory, new ScanArea(memory.Range), steps),
                Throws.ArgumentException
                    .With.Property(nameof(ArgumentException.ParamName)).EqualTo("steps")
                    .And.Message.StartsWith(SR.FormatScanStepNull(position)));
        }
    }

    // A step that uses the position before it runs after the first step from the position that step reaches. A custom step
    // runs there too.
    [TestCaseSource(nameof(PositionSteps))]
    public void Memory_PositionStepAfterTheFirst_Runs(IScanStep<IMemory> step, Address expected)
    {
        var memory = Memory((0x0E, 0x90), (0x12, 0x90));

        Assert.That(AobScan.Memory(memory, memory.Range, [ScanStep.Offset(0x10), step]), Is.EqualTo([expected]));
    }

    // A step that needs a memory runs in a memory scan and gets the memory and the position.
    [Test]
    public void Memory_ACustomMemoryStep_Runs()
    {
        var memory = Memory();

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Offset(5), new PointerSizeStep()]);

        Assert.That(found, Is.EqualTo([_base + 5 + 8]));
    }

    // A search in a bare range fails with the pattern and the range.
    [Test]
    public void Follow_PatternNotInARange_ShowsThePatternAndTheRange()
    {
        var memory = Memory();

        var outcome = AobScan.Follow<IMemory>(memory, new ScanArea(new MemoryRange(_base, 0x10)), [ScanStep.Forward("AB CD")]).Single();

        Assert.That(outcome.Error!.Message, Is.EqualTo("'AB CD' isn't in the 16 bytes from 0x400000."));
    }

    // A step that only needs bytes runs in a memory scan and gets the area of the scan.
    [Test]
    public void Memory_ACustomBytesStep_Runs()
    {
        var memory = Memory();
        CountingStep counting = new();

        var found = AobScan.Memory(memory, Module(memory), [ScanStep.Offset(5), counting]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(found, Is.EqualTo([_base + 5]));
            Assert.That(counting.Positions, Is.EqualTo([_base + 5]));
            Assert.That(counting.Areas, Is.EqualTo([new ScanArea(Module(memory))]));
        }
    }

    // A memory that searches its own bytes gets the range, then the rest of it after the first match. It isn't read.
    [Test]
    public void Memory_AMemoryScanner_IsSearchedThroughIt()
    {
        ScannerMemory memory = new(new(_base, new byte[0x40], MemoryLayouts.X64), [_base + 0x10, _base + 0x18]);
        MemoryRange range = new(_base, 0x40);
        var pattern = ScanPattern.Parse("AB CD");

        var found = AobScan.Memory(memory, range, [ScanStep.Forward(pattern)]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(found, Is.EqualTo([_base + 0x10, _base + 0x18]));
            Assert.That(memory.Searches, Is.EqualTo([(range, pattern), (new MemoryRange(_base + 0x11, 0x2F), pattern)]));
            Assert.That(memory.Reads, Is.Zero);
        }
    }

    // A search step that found its first match disposes that search before it returns.
    [Test]
    public void Resolve_MatchesNotEnumerated_LeavesNoSearchOpen()
    {
        DisposalMemory memory = new(new(_base, new byte[0x40], MemoryLayouts.X64), [_base + 0x10, _base + 0x18]);

        _ = ScanStep.Forward("AB").Resolve(memory, new ScanArea(memory.Range), _base).Unwrap();

        Assert.That(memory.Disposals, Is.EqualTo(1));
    }

    // A window step on a memory that lists its regions skips a match in an unreadable region of the window.
    [Test]
    public void Memory_WindowOverListedRegions_SearchesOnlyReadableRegions()
    {
        var memory = Listing([0x00, 0x00, 0xCC, 0x00, 0x00, 0x00, 0xCC, 0x00]);
        memory.Regions.Add(new(new(_base, 4), MemoryProtection.None));
        memory.Regions.Add(new(new(_base + 4, 4), MemoryProtection.Read));

        var found = AobScan.Memory(memory, new MemoryRange(_base, 8), [ScanStep.Offset(1), ScanStep.Within(8).Forward("CC")]);

        Assert.That(found, Is.EqualTo([_base + 6]));
    }

    // The target of the first call after an export comes from the call's displacement, as in the readme.
    [Test]
    public void Memory_CallAfterAnExport_ReturnsTheCallTarget()
    {
        var image = PeImage.Create(true, ["Alpha", "Beta"]);
        uint rva = image.GetFunctionRva("Alpha");
        image.Bytes[rva + 2] = 0xE8;
        BinaryPrimitives.WriteInt32LittleEndian(image.Bytes.AsSpan((int)rva + 3), 0x40);
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);

        var target = AobScan.Memory(memory, memory.Range,
        [
            ScanStep.Export("Alpha"),
            ScanStep.Within(0x100).Forward("E8 ????????", 1),
            ScanStep.Displacement(),
        ]).FirstOrDefault();

        Assert.That(target, Is.EqualTo(_base + rva + 7 + 0x40));
    }

    // The scan stops reading once the caller takes the first match.
    [Test]
    public void Memory_TakingTheFirstMatch_StopsEarly()
    {
        CountingMemory memory = new(new(_base, new byte[PatternSearch.ChunkSize * 4], MemoryLayouts.X64));

        var first = AobScan.Memory(memory, new MemoryRange(_base, PatternSearch.ChunkSize * 4UL), [ScanStep.Forward("00")]).First();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(_base));
            Assert.That(memory.Reads, Is.EqualTo(1));
        }
    }

    // A memory that can't list its regions is searched by reading the range.
    [Test]
    public void Memory_RegionsNotListed_SearchesByReading()
    {
        byte[] bytes = new byte[0x10];
        bytes[1] = 0xAB;
        UnlistedMemory memory = new(new(_base, bytes, MemoryLayouts.X64));

        Assert.That(AobScan.Memory(memory, new MemoryRange(_base, 0x10), [ScanStep.Forward("AB")]), Is.EqualTo([_base + 1]));
    }

    // Only the readable regions are searched.
    [Test]
    public void Memory_RegionsOfMixedProtection_SearchesOnlyReadableRegions()
    {
        var memory = Listing([0xAB, 0x00, 0xAB, 0x00]);
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.None));
        memory.Regions.Add(new(new(_base + 2, 2), MemoryProtection.Read | MemoryProtection.Execute));

        Assert.That(Find(memory, new(_base, 0x10), "AB"), Is.EqualTo([_base + 2]));
    }

    // A match split across 2 adjacent readable regions is found once.
    [Test]
    public void Memory_MatchAcrossAdjacentRegions_IsFoundOnce()
    {
        var memory = Listing([0x00, 0xAB, 0xCD, 0x00]);
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base + 2, 2), MemoryProtection.Read | MemoryProtection.Write));

        Assert.That(Find(memory, new(_base, 0x10), "AB CD"), Is.EqualTo([_base + 1]));
    }

    // A range over 2 adjacent readable regions finds a match across both once.
    [Test]
    public void Memory_RangeAcrossAdjacentRegions_FindsAMatchAcrossThem()
    {
        var memory = Listing([0x00, 0xAB, 0xCD, 0xAB, 0xCD]);
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base + 2, 3), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base, 3), "AB CD"), Is.EqualTo([_base + 1]));
    }

    // A match across unmapped bytes between 2 readable regions isn't found.
    [Test]
    public void Memory_MatchAcrossAGapBetweenRegions_IsNotFound()
    {
        var memory = Listing([0x00, 0xAB, 0xCD, 0xEF, 0x00]);
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base + 3, 2), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base, 0x10), "AB CD EF"), Is.Empty);
    }

    // A region that starts before the range is cut at the range start, so a match before it isn't returned.
    [Test]
    public void Memory_RegionStartingBeforeTheRange_SkipsMatchesBeforeIt()
    {
        var memory = Listing([0xAB, 0x00, 0xAB, 0x00]);
        memory.Regions.Add(new(new(_base, 4), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base + 2, 2), "AB"), Is.EqualTo([_base + 2]));
    }

    // A match whose last byte is past the range end isn't returned, even though its region has it.
    [Test]
    public void Memory_MatchAcrossTheRangeEndInARegion_IsNotFound()
    {
        var memory = Listing([0x00, 0xAB, 0xCD, 0x00]);
        memory.Regions.Add(new(new(_base, 4), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base, 2), "AB CD"), Is.Empty);
    }

    // An unreadable region and a region past the range are skipped.
    [Test]
    public void Memory_RangeOverListedRegions_SearchesOnlyReadableRegions()
    {
        var memory = Listing([0xAB, 0x00, 0xAB, 0x00, 0xAB, 0x00]);
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.None));
        memory.Regions.Add(new(new(_base + 2, 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base + 4, 2), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base, 4), "AB"), Is.EqualTo([_base + 2]));
    }

    // A range whose end wraps to 0 is still cut and searched.
    [Test]
    public void Memory_RegionAtTheTopOfMemory_IsSearched()
    {
        Address top = new(ulong.MaxValue - 7);
        ListingMemory memory = new(new(top, [0xAB, 0x00, 0x00, 0x00, 0x00, 0x00, 0xAB, 0x00], MemoryLayouts.X64));
        memory.Regions.Add(new(new(top, 8), MemoryProtection.Read));

        Assert.That(Find(memory, new(top + 4, 4), "AB"), Is.EqualTo([top + 6]));
    }

    // A listed region that turns unreadable before the scan reaches it is skipped while the regions after it are searched.
    [Test]
    public void Memory_RegionUnreadableAfterTheListing_IsSkipped()
    {
        var memory = Listing([0x00, 0xAB]);
        memory.Regions.Add(new(new(new Address(0x100), 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.Read));

        Assert.That(Find(memory, new(Address.Zero, 0x500000), "AB"), Is.EqualTo([_base + 1]));
    }

    // A range of 0 bytes doesn't find anything, even inside a readable region with a match at its start.
    [Test]
    public void Memory_EmptyRangeInARegion_FindsNothing()
    {
        var memory = Listing([0xAB, 0xAB, 0xAB, 0xAB]);
        memory.Regions.Add(new(new(_base, 4), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base + 1, 0), "AB"), Is.Empty);
    }

    // A range between 2 regions that touches neither doesn't find anything.
    [Test]
    public void Memory_RangeBetweenRegions_FindsNothing()
    {
        var memory = Listing([0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB]);
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base + 4, 2), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base + 2, 2), "AB"), Is.Empty);
    }

    // A range inside 1 region is cut at both ends and still finds a match that ends on its last byte.
    [Test]
    public void Memory_RangeInsideARegion_FindsMatchesUpToTheLastByte()
    {
        var memory = Listing([0xAB, 0xCD, 0xAB, 0xCD, 0x00, 0xAB, 0xCD, 0xAB, 0xCD]);
        memory.Regions.Add(new(new(_base, 9), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base + 2, 5), "AB CD"), Is.EqualTo([_base + 2, _base + 5]));
    }

    // A range that starts before a region searches only the part of the region in the range.
    [Test]
    public void Memory_RangeStartingBeforeARegion_SearchesTheOverlap()
    {
        var memory = Listing([0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB]);
        memory.Regions.Add(new(new(_base + 2, 4), MemoryProtection.Read));

        Assert.That(Find(memory, new(_base, 4), "AB"), Is.EqualTo([_base + 2, _base + 3]));
    }

    // Matches from several regions come back in ascending order.
    [Test]
    public void Memory_MatchesInSeveralRegions_ReturnsThemInOrder()
    {
        var memory = Listing([0xAB, 0x00, 0xAB, 0x00, 0xAB, 0x00, 0xAB, 0x00]);
        memory.Regions.Add(new(new(_base, 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base + 2, 2), MemoryProtection.None));
        memory.Regions.Add(new(new(_base + 4, 2), MemoryProtection.Read));
        memory.Regions.Add(new(new(_base + 6, 2), MemoryProtection.Read | MemoryProtection.Write));

        Assert.That(Find(memory, new(_base, 8), "AB"), Is.EqualTo([_base, _base + 4, _base + 6]));
    }

    // Taking the first result disposes the search the scan started, which returns its rented buffers.
    [Test]
    public void Memory_AbandonedScan_DisposesTheSearch()
    {
        DisposalMemory memory = new(new(_base, new byte[0x40], MemoryLayouts.X64), [_base + 0x10, _base + 0x18]);

        var first = AobScan.Memory(memory, memory.Range, [ScanStep.Forward("AB")]).First();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(_base + 0x10));
            Assert.That(memory.Disposals, Is.EqualTo(1));
        }
    }

    // The matches of a search step come back whole on each enumeration, with the first one neither lost nor doubled.
    [Test]
    public void Memory_SearchStepEnumeratedTwice_ReturnsEveryMatchEachTime()
    {
        var buffer = Memory((0x08, 0x90), (0x20, 0x90));
        CountingMemory reading = new(buffer);
        var step = ScanStep.Forward("90", 1);

        var scanned = step.Resolve(buffer, new ScanArea(buffer.Range), _base).Unwrap();
        var read = step.Resolve(reading, new ScanArea(buffer.Range), _base).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(scanned.Concat(scanned), Is.EqualTo([_base + 0x09, _base + 0x21, _base + 0x09, _base + 0x21]));
            Assert.That(read.Concat(read), Is.EqualTo([_base + 0x09, _base + 0x21, _base + 0x09, _base + 0x21]));
        }
    }

    // A memory that searches its own bytes finds the same matches as reading the bytes, also for a range past its ends.
    [TestCase(0, 0x1000)]
    [TestCase(-0x10, 0x1020)]
    [TestCase(0xFF0, 0x100)]
    [TestCase(0x10, 0)]
    [TestCase(0x11, 0x7F)]
    [TestCase(0x11, 0x80)]
    public void Memory_ScannerAndReads_FindTheSameMatches(int start, int size)
    {
        byte[] bytes = new byte[0x1000];
        foreach (int at in (int[])[0x00, 0x10, 0x8F, 0xFFE])
        {
            bytes[at] = 0xAB;
            bytes[at + 1] = 0xCD;
        }

        BufferMemory scanner = new(_base, bytes, MemoryLayouts.X64);
        CountingMemory reading = new(scanner);
        MemoryRange range = new(_base + start, (ulong)size);

        Assert.That(Find(scanner, range, "AB CD"), Is.EqualTo(Find(reading, range, "AB CD")));
    }

    // A window step whose region listing fails after the first search still searches its window by reading.
    [Test]
    public void Memory_ListingFailsOnALaterSearch_SearchesTheWindowByReading()
    {
        var buffer = Memory((0x08, 0x90), (0x0C, 0xCC));
        FlakyListingMemory memory = new(buffer);

        var found = AobScan.Memory(memory, buffer.Range, [ScanStep.Forward("90"), ScanStep.Within(0x10).Forward("CC")]);

        Assert.That(found, Is.EqualTo([_base + 0x0C]));
    }

    // An export step in a range that starts inside an image returns an empty result.
    [Test]
    public void Memory_ExportInARangeNotAtAnImage_FindsNothing()
    {
        var image = PeImage.Create(true, ["Alpha", "Beta"]);
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);

        Assert.That(AobScan.Memory(memory, new MemoryRange(_base + 0x10, 0x100), [ScanStep.Export("Beta")]), Is.Empty);
    }

    // An offset below address 0 moves the position to the top of the address space, because address math is unchecked.
    [Test]
    public void Memory_OffsetBelowZero_WrapsToTheTop()
    {
        var memory = Memory();

        Assert.That(AobScan.Memory(memory, new MemoryRange(Address.Zero, 0), [ScanStep.Offset(-1)]), Is.EqualTo([new Address(ulong.MaxValue)]));
    }

    // A forward window that reaches the top of the address space includes its last byte.
    [Test]
    public void Memory_ForwardWindowAtTheTopOfMemory_ReachesTheLastByte()
    {
        Address top = new(ulong.MaxValue - 7);
        BufferMemory memory = new(top, [0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xAB], MemoryLayouts.X64);

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Offset(2), ScanStep.Within(0x100).Forward("AB")]);

        Assert.That(found, Is.EqualTo([new Address(ulong.MaxValue)]));
    }

    // A pointer step follows the byte order and the pointer size of the layout.
    [Test]
    public void Memory_PointerOnABigEndianLayout_ReadsInThatOrder()
    {
        byte[] bytes = new byte[0x40];
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(0x10), 0x401234);
        BufferMemory memory = new(_base, bytes, new MemoryLayout<uint>(ByteOrder.BigEndian));

        var found = AobScan.Memory(memory, memory.Range, [ScanStep.Offset(0x10), ScanStep.Pointer(4)]);

        Assert.That(found, Is.EqualTo([new Address(0x401238)]));
    }

    // An operand cut off by the end of the memory skips that match and doesn't throw.
    [Test]
    public void Memory_OperandInTheLastBytes_IsSkipped()
    {
        var memory = Memory((0x3C, 0xE8));

        Assert.That(AobScan.Memory(memory, memory.Range, [ScanStep.Forward("E8", 1), ScanStep.Displacement()]), Is.Empty);
    }

    private static IEnumerable<TestCaseData> AreaSteps()
    {
        yield return new TestCaseData(ScanStep.Backward("90")).SetArgDisplayNames("Backward");
        yield return new TestCaseData(ScanStep.Export("Beta")).SetArgDisplayNames("Export");
        yield return new TestCaseData(ScanStep.Forward("90")).SetArgDisplayNames("Forward");
    }

    private static IEnumerable<Address> Find(IMemory memory, MemoryRange range, string signature)
    {
        return AobScan.Memory(memory, range, [ScanStep.Forward(signature)]);
    }

    private static ListingMemory Listing(byte[] bytes)
    {
        return new(new(_base, bytes, MemoryLayouts.X64));
    }

    private static BufferMemory Memory(params (int At, byte Value)[] values)
    {
        byte[] bytes = new byte[0x40];
        foreach (var (at, value) in values)
        {
            bytes[at] = value;
        }

        return new(_base, bytes, MemoryLayouts.X64);
    }

    private static MemoryModule Module(BufferMemory memory)
    {
        return new("test.dll", null, memory.Range);
    }

    private static IEnumerable<TestCaseData> NullSteps()
    {
        yield return new TestCaseData(new IScanStep<IMemory>[] { null! }, 1).SetArgDisplayNames("First");
        yield return new TestCaseData(new IScanStep<IMemory>[] { ScanStep.Forward("90"), null! }, 2).SetArgDisplayNames("Second");
    }

    private static IEnumerable<TestCaseData> PositionSteps()
    {
        // The bytes from 0x10 are 00 00 90 00, so the operand and the pointer there are 0x900000.
        yield return new TestCaseData(new PointerSizeStep(), _base + 0x18).SetArgDisplayNames("Custom");
        yield return new TestCaseData(ScanStep.Displacement(), _base + 0x14 + 0x900000).SetArgDisplayNames("Displacement");
        yield return new TestCaseData(ScanStep.Global(), _base + 0x14 + 0x900000).SetArgDisplayNames("Global");
        yield return new TestCaseData(ScanStep.Offset(1), _base + 0x11).SetArgDisplayNames("Offset");
        yield return new TestCaseData(ScanStep.Pointer(), new Address(0x900000)).SetArgDisplayNames("Pointer");
        yield return new TestCaseData(ScanStep.Within(4).Backward("90"), _base + 0x0E).SetArgDisplayNames("WithinBackward");
        yield return new TestCaseData(ScanStep.Within(4).Forward("90"), _base + 0x12).SetArgDisplayNames("WithinForward");
    }
}

file sealed record ListingError : ResultError
{
    public override string Message => "The regions couldn't be listed.";
}

file sealed class UnlistedMemory(
    BufferMemory memory) : IMemory, IMemoryRegions
{
    public MemoryLayout Layout => memory.Layout;

    public Result Read(Address address, Span<byte> buffer)
    {
        return memory.Read(address, buffer);
    }

    public Result<IReadOnlyList<MemoryRegion>> GetRegions(MemoryRange range)
    {
        return new ListingError();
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

file sealed class DisposalMemory(
    BufferMemory memory,
    Address[] matches) : IMemory, IMemoryScanner
{
    public int Disposals { get; private set; }

    public MemoryLayout Layout => memory.Layout;

    public MemoryRange Range => memory.Range;

    public Result Read(Address address, Span<byte> buffer)
    {
        return memory.Read(address, buffer);
    }

    public IEnumerable<Address> Scan(MemoryRange range, ScanPattern pattern)
    {
        try
        {
            foreach (var match in matches)
            {
                yield return match;
            }
        }
        finally
        {
            Disposals++;
        }
    }
}

file sealed class FlakyListingMemory(
    BufferMemory memory) : IMemory, IMemoryRegions
{
    private int _listings;

    public MemoryLayout Layout => memory.Layout;

    public Result Read(Address address, Span<byte> buffer)
    {
        return memory.Read(address, buffer);
    }

    public Result<IReadOnlyList<MemoryRegion>> GetRegions(MemoryRange range)
    {
        if (++_listings > 1)
        {
            return new ListingError();
        }

        return new MemoryRegion[] { new(memory.Range, MemoryProtection.Read) };
    }
}

file sealed class PointerSizeStep : IScanStep<IMemory>
{
    public Result<IEnumerable<Address>> Resolve(IMemory source, ScanArea area, Address position)
    {
        return Result.Ok<IEnumerable<Address>>([position + source.Layout.PointerSize]);
    }
}

file sealed class ScannerMemory(
    BufferMemory memory,
    Address[] matches) : IMemory, IMemoryScanner
{
    public MemoryLayout Layout => memory.Layout;

    public int Reads { get; private set; }

    public List<(MemoryRange Range, ScanPattern Pattern)> Searches { get; } = [];

    public Result Read(Address address, Span<byte> buffer)
    {
        Reads++;
        return memory.Read(address, buffer);
    }

    public IEnumerable<Address> Scan(MemoryRange range, ScanPattern pattern)
    {
        Searches.Add((range, pattern));
        return matches.Where(range.Contains);
    }
}
