using AslHelp.Memory.Scanning;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AslHelp.Memory.Tests.Scanning;

[TestFixture]
public class AobScanBufferTests
{
    // A forward search returns every match in ascending order, overlapping ones included.
    [Test]
    public void Buffer_Forward_ReturnsEveryOffsetInOrder()
    {
        byte[] bytes = [0x00, 0xAA, 0xAA, 0xAA, 0x00];

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Forward("AA AA")]), Is.EqualTo([1, 2]));
    }

    // The offset of a search moves each match.
    [Test]
    public void Buffer_ForwardWithAnOffset_MovesEachMatch()
    {
        byte[] bytes = [0xAA, 0x00, 0xAA, 0x00];

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Forward("AA", 3)]), Is.EqualTo([3, 5]));
    }

    // A backward search without a window searches the whole buffer and returns the match nearest the end first.
    [Test]
    public void Buffer_Backward_ReturnsEveryOffsetNearestTheEndFirst()
    {
        byte[] bytes = [0xAA, 0x00, 0xAA, 0x00, 0xAA];

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Backward("AA")]), Is.EqualTo([4, 2, 0]));
    }

    // The offset of a backward search moves each match.
    [Test]
    public void Buffer_BackwardWithAnOffset_MovesEachMatch()
    {
        byte[] bytes = [0xAA, 0x00, 0xAA];

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Backward("AA", 1)]), Is.EqualTo([3, 1]));
    }

    // A search without a match returns an empty sequence.
    [Test]
    public void Buffer_NoMatch_IsEmpty()
    {
        byte[] bytes = [0x00, 0x11, 0x22];

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Forward("AB CD")]), Is.Empty);
    }

    // A buffer shorter than the pattern doesn't match anything.
    [Test]
    public void Buffer_ShorterThanThePattern_FindsNothing()
    {
        byte[] bytes = [0xAB];

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Forward("AB CD")]), Is.Empty);
    }

    // A lone offset step moves the start of the buffer, also below 0.
    [Test]
    public void Buffer_LoneOffsetStep_MovesThePosition()
    {
        byte[] bytes = new byte[8];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(3)]), Is.EqualTo([3]));
            Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(-1)]), Is.EqualTo([-1]));
        }
    }

    // A forward window only takes the match nearest after the position.
    [Test]
    public void Buffer_WithinForward_TakesTheNearestMatchAhead()
    {
        var bytes = Bytes((0x08, 0x90), (0x20, 0x90));

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(4), ScanStep.Within(0x30).Forward("90")]), Is.EqualTo([0x08]));
    }

    // A backward window only takes the match nearest before the position.
    [Test]
    public void Buffer_WithinBackward_TakesTheNearestMatchBehind()
    {
        var bytes = Bytes((0x08, 0x90), (0x20, 0x90));

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(0x30), ScanStep.Within(0x30).Backward("90")]), Is.EqualTo([0x20]));
    }

    // The offset of a backward window moves the match.
    [Test]
    public void Buffer_WithinBackwardWithAnOffset_MovesTheMatch()
    {
        var bytes = Bytes((0x08, 0x90), (0x20, 0x90));

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(0x30), ScanStep.Within(0x30).Backward("90", 2)]), Is.EqualTo([0x22]));
    }

    // A window that reaches past the end of the buffer still finds a match inside it.
    [Test]
    public void Buffer_WindowPastTheEnd_SearchesTheBytesThere()
    {
        var bytes = Bytes((0x3E, 0x90));

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(0x30), ScanStep.Within(0x100).Forward("90", 1)]), Is.EqualTo([0x3F]));
    }

    // Offsets count from the start of the slice the scan gets.
    [Test]
    public void Buffer_ASlice_CountsFromTheSlice()
    {
        byte[] bytes = [0xAB, 0xCD, 0x00, 0xAB, 0xCD];

        Assert.That(AobScan.Buffer(bytes.AsMemory(2), [ScanStep.Forward("AB ?D")]), Is.EqualTo([1]));
    }

    // Taking the first result runs the later steps only for the first match.
    [Test]
    public void Buffer_TakingTheFirstResult_ResolvesLaterStepsOnce()
    {
        byte[] bytes = [0x90, 0x90, 0x90];
        CountingStep counting = new();

        var first = AobScan.Buffer(bytes, [ScanStep.Forward("90"), counting]).First();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Zero);
            Assert.That(counting.Calls, Is.EqualTo(1));
        }
    }

    // A custom step gets the area and the position the step before it reached.
    [Test]
    public void Buffer_ACustomBytesStep_Runs()
    {
        byte[] bytes = new byte[0x10];
        CountingStep counting = new();

        var found = AobScan.Buffer(bytes, [ScanStep.Offset(5), counting]).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(found, Is.EqualTo([5]));
            Assert.That(counting.Positions, Is.EqualTo([new Address(5)]));
            Assert.That(counting.Areas, Is.EqualTo([new ScanArea(new MemoryRange(Address.Zero, 0x10))]));
        }
    }

    // A match whose window step fails is dropped while the other matches of the first step still come back.
    [Test]
    public void Buffer_EveryCandidateOfTheFirstStep_RunsThroughTheLaterSteps()
    {
        var bytes = Bytes((0x08, 0x90), (0x09, 0xCC), (0x20, 0x90), (0x30, 0x90), (0x31, 0xCC));

        var found = AobScan.Buffer(bytes, [ScanStep.Forward("90"), ScanStep.Offset(1), ScanStep.Within(1).Forward("CC")]);

        Assert.That(found, Is.EqualTo([0x09, 0x31]));
    }

    // A scan without steps returns the start, also over an empty buffer.
    [Test]
    public void Buffer_NoSteps_ReturnsTheStart()
    {
        Assert.That(AobScan.Buffer(ReadOnlyMemory<byte>.Empty, []), Is.EqualTo([0]));
    }

    // A change to the caller's list after the call doesn't change the steps the scan runs.
    [Test]
    public void Buffer_StepsChangedAfterTheCall_RunsTheStepsOfTheCall()
    {
        var bytes = Bytes((0x08, 0x90), (0x20, 0x90));
        List<IScanStep<IMemoryBytes>> steps = [ScanStep.Forward("90")];

        var found = AobScan.Buffer(bytes, steps);
        steps.Add(ScanStep.Offset(1));

        Assert.That(found, Is.EqualTo([0x08, 0x20]));
    }

    // Each enumeration of the result runs the scan again and returns the same offsets.
    [Test]
    public void Buffer_ResultEnumeratedTwice_ReturnsTheSameOffsets()
    {
        var bytes = Bytes((0x08, 0x90), (0x20, 0x90));

        var found = AobScan.Buffer(bytes, [ScanStep.Forward("90"), ScanStep.Offset(2)]);

        Assert.That(found.Concat(found), Is.EqualTo([0x0A, 0x22, 0x0A, 0x22]));
    }

    // A search without a window ignores the position before it, so it fails the scan at the call as a later step.
    [TestCaseSource(nameof(AreaSteps))]
    public void Buffer_AreaStepAfterTheFirst_ThrowsAtTheCall(IScanStep<IMemoryBytes> step)
    {
        Assert.That(
            () => AobScan.Buffer(new byte[8], [ScanStep.Offset(1), step]),
            Throws.ArgumentException.With.Property(nameof(ArgumentException.ParamName)).EqualTo("steps"));
    }

    // A step that uses the position before it runs after the first step from the position that step reaches. A custom step
    // runs there too.
    [TestCaseSource(nameof(PositionSteps))]
    public void Buffer_PositionStepAfterTheFirst_Runs(IScanStep<IMemoryBytes> step, int expected)
    {
        var bytes = Bytes((0x0E, 0x90), (0x12, 0x90));

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(0x10), step]), Is.EqualTo([expected]));
    }

    // A window of 0 bytes returns an empty result.
    [Test]
    public void Buffer_EmptyWindow_FindsNothing()
    {
        var bytes = Bytes((0x08, 0x90), (0x20, 0x90));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(0x10), ScanStep.Within(0).Forward("90")]), Is.Empty);
            Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(0x10), ScanStep.Within(0).Backward("90")]), Is.Empty);
        }
    }

    // A window can't span fewer than 0 bytes, so a negative size fails when the window is created.
    [TestCase(-1)]
    [TestCase(int.MinValue)]
    public void Within_NegativeSize_Throws(int size)
    {
        Assert.That(
            () => ScanStep.Within(size),
            Throws.TypeOf<ArgumentOutOfRangeException>().With.Property(nameof(ArgumentException.ParamName)).EqualTo("size"));
    }

    // A backward window larger than the distance to address 0 stops at address 0.
    [Test]
    public void Buffer_BackwardWindowPastTheStart_SearchesFromTheStart()
    {
        var bytes = Bytes((0x00, 0x90), (0x20, 0x90));

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(0x10), ScanStep.Within(0x1000).Backward("90")]), Is.EqualTo([0]));
    }

    // A window from a position below 0 reaches only the top of the address space, which the buffer isn't at.
    [Test]
    public void Buffer_WindowFromBelowTheStart_FindsNothing()
    {
        var bytes = Bytes((0x00, 0x90));

        Assert.That(AobScan.Buffer(bytes, [ScanStep.Offset(-1), ScanStep.Within(4).Forward("90")]), Is.Empty);
    }

    // An empty pattern doesn't match anything.
    [Test]
    public void Buffer_DefaultPattern_FindsNothing()
    {
        var bytes = Bytes((0x08, 0x90));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(AobScan.Buffer(bytes, [ScanStep.Forward(default(ScanPattern))]), Is.Empty);
            Assert.That(AobScan.Buffer(bytes, [ScanStep.Backward(default(ScanPattern))]), Is.Empty);
            Assert.That(AobScan.Buffer(bytes, [default(ScanWindow).Forward("90")]), Is.Empty);
        }
    }

    private static IEnumerable<TestCaseData> AreaSteps()
    {
        yield return new TestCaseData(ScanStep.Backward("90")).SetArgDisplayNames("Backward");
        yield return new TestCaseData(ScanStep.Forward("90")).SetArgDisplayNames("Forward");
    }

    private static byte[] Bytes(params (int At, byte Value)[] values)
    {
        byte[] bytes = new byte[0x40];
        foreach (var (at, value) in values)
        {
            bytes[at] = value;
        }

        return bytes;
    }

    private static IEnumerable<TestCaseData> PositionSteps()
    {
        yield return new TestCaseData(new CountingStep(), 0x10).SetArgDisplayNames("Custom");
        yield return new TestCaseData(ScanStep.Offset(1), 0x11).SetArgDisplayNames("Offset");
        yield return new TestCaseData(ScanStep.Within(4).Backward("90"), 0x0E).SetArgDisplayNames("WithinBackward");
        yield return new TestCaseData(ScanStep.Within(4).Forward("90"), 0x12).SetArgDisplayNames("WithinForward");
    }
}

/// <summary>
///     Records each call and returns the position it gets.
/// </summary>
internal sealed class CountingStep : IScanStep<IMemoryBytes>
{
    public List<ScanArea> Areas { get; } = [];

    public int Calls => Positions.Count;

    public List<Address> Positions { get; } = [];

    public Result<IEnumerable<Address>> Resolve(IMemoryBytes source, ScanArea area, Address position)
    {
        Areas.Add(area);
        Positions.Add(position);

        return Result.Ok<IEnumerable<Address>>([position]);
    }
}
