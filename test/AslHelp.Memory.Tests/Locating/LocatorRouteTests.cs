using AslHelp.Memory.Locating;
using AslHelp.Memory.Scanning;
using AslHelp.Memory.Tests.Pe;
using NUnit.Framework;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace AslHelp.Memory.Tests.Locating;

[TestFixture]
public class LocatorRouteTests
{
    private static readonly Address _base = new(0x400000);

    // An export step returns the export's address plus its offset.
    [Test]
    public void Locate_ExportStep_ReturnsTheExportPlusTheOffset()
    {
        var image = PeImage.Create(true, ["Alpha", "Beta"]);
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);

        IScanStep<IMemory>[] route = [ScanStep.Export("Beta", 2)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(_base + image.GetFunctionRva("Beta") + 2));
    }

    // A missing export fails the step with the reason of the step.
    [Test]
    public void Locate_MissingExport_NamesTheStepAndTheReason()
    {
        var image = PeImage.Create(true, ["Alpha"]);
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);

        var located = MemoryLocator.LocateRoute(memory, Module(memory), [ScanStep.Export("Gamma")]);

        Assert.That(located.Error!.Message, Is.EqualTo("Step 1 failed. 'test.dll' doesn't export 'Gamma'."));
    }

    // A forward window takes the match nearest after the previous address.
    [Test]
    public void Locate_ForwardStep_TakesTheNearestMatchAhead()
    {
        var memory = Memory((0x08, 0x90), (0x20, 0x90));

        IScanStep<IMemory>[] route = [ScanStep.Offset(0x04), ScanStep.Within(0x30).Forward("90")];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(_base + 0x08));
    }

    // A backward window takes the match nearest before the previous address.
    [Test]
    public void Locate_BackwardStep_TakesTheNearestMatchBehind()
    {
        var memory = Memory((0x08, 0x90), (0x20, 0x90));

        IScanStep<IMemory>[] route = [ScanStep.Offset(0x30), ScanStep.Within(0x30).Backward("90")];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(_base + 0x20));
    }

    // A window without the pattern fails with the step number, the pattern and the window.
    [Test]
    public void Locate_WindowWithoutAMatch_NamesThePatternAndTheWindow()
    {
        var memory = Memory();

        IScanStep<IMemory>[] route =
        [
            ScanStep.Offset(0),
            ScanStep.Within(0x10).Forward("AB CD"),
        ];

        var located = MemoryLocator.LocateRoute(memory, Module(memory), route);

        Assert.That(located.Error!.Message, Is.EqualTo("Step 2 failed. 'AB CD' isn't in the 16 bytes from 0x400000."));
    }

    // A backward window without the pattern fails with the step number, the pattern and the window.
    [Test]
    public void Locate_BackwardWindowWithoutAMatch_ShowsThePatternAndTheWindow()
    {
        var memory = Memory();

        IScanStep<IMemory>[] route = [ScanStep.Offset(0x10), ScanStep.Within(0x10).Backward("AB CD")];

        var located = MemoryLocator.LocateRoute(memory, Module(memory), route);

        Assert.That(located.Error!.Message, Is.EqualTo("Step 2 failed. 'AB CD' isn't in the 16 bytes before 0x400010."));
    }

    // A whole-module search's offset moves each match.
    [Test]
    public void Locate_ModuleSearchWithAnOffset_MovesTheMatch()
    {
        var memory = Memory((0x08, 0x90));

        IScanStep<IMemory>[] route = [ScanStep.Forward("90", 3)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(_base + 0x0B));
    }

    // A whole-module search without a match fails the first step.
    [Test]
    public void Locate_ModuleSearchWithoutAMatch_NamesThePatternAndTheModule()
    {
        var memory = Memory();

        var located = MemoryLocator.LocateRoute(memory, Module(memory), [ScanStep.Forward("90")]);

        Assert.That(located.Error!.Message, Is.EqualTo("Step 1 failed. '90' isn't in 'test.dll'."));
    }

    // A global read adds the RIP-relative displacement to the end of the instruction.
    [Test]
    public void Locate_GlobalRead_FollowsTheDisplacement()
    {
        byte[] bytes = new byte[0x40];
        new byte[] { 0x48, 0x8B, 0x05 }.CopyTo(bytes, 0x10);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x13), 0x20);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        IScanStep<IMemory>[] route = [ScanStep.Forward("48 8B 05", 3), ScanStep.Read(ScanRead.Global)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(_base + 0x17 + 0x20));
    }

    // A global read at a pointer size of 4 returns the operand as the absolute address.
    [Test]
    public void Locate_GlobalReadOn32Bit_ReturnsTheAbsoluteOperand()
    {
        byte[] bytes = new byte[0x40];
        bytes[0x10] = 0xA1;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x11), 0x401000);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X86);

        IScanStep<IMemory>[] route = [ScanStep.Forward("A1", 1), ScanStep.Read(ScanRead.Global)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(new Address(0x401000)));
    }

    // A displacement read adds the signed distance to the end of the instruction.
    [Test]
    public void Locate_DisplacementRead_FollowsTheDistance()
    {
        byte[] bytes = new byte[0x40];
        bytes[0x20] = 0xE8;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x21), -0x15);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        IScanStep<IMemory>[] route = [ScanStep.Forward("E8", 1), ScanStep.Read(ScanRead.Displacement)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(_base + 0x10));
    }

    // A pointer read reads the target's pointer size and adds the offset.
    [Test]
    public void Locate_PointerRead_FollowsThePointerPlusTheOffset()
    {
        byte[] bytes = new byte[0x20];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0x10), 0xDEAD0);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        IScanStep<IMemory>[] route = [ScanStep.Offset(0x10), ScanStep.Read(ScanRead.Pointer, -0x10)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(new Address(0xDEAC0)));
    }

    // A whole-module search whose matches all lead to one address succeeds.
    [Test]
    public void Locate_ModuleMatchesThatAgree_Succeeds()
    {
        var memory = Memory((0x00, 0x90), (0x10, 0x90));

        IScanStep<IMemory>[] route = [ScanStep.Forward("90"), ScanStep.Read(ScanRead.Pointer)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(new Address(0x90)));
    }

    // A whole-module search with 2 matches that disagree fails with both addresses.
    [Test]
    public void Locate_ModuleMatchesThatDisagree_FailsWithBoth()
    {
        var memory = Memory((0x00, 0x90), (0x10, 0x90));

        var located = MemoryLocator.LocateRoute(memory, Module(memory), [ScanStep.Forward("90")]);

        Assert.That(located.Error!.Message, Does.Contain("0x400000").And.Contain("0x400010"));
    }

    // A match whose later step fails is dropped, so the match that gets through decides the address.
    [Test]
    public void Locate_AMatchWhoseLaterStepFails_IsDropped()
    {
        var memory = Memory((0x00, 0x90), (0x3C, 0x90));

        IScanStep<IMemory>[] route = [ScanStep.Forward("90"), ScanStep.Read(ScanRead.Pointer)];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(new Address(0x90)));
    }

    // When every match fails at a later step, the route fails with the number of that step.
    [Test]
    public void Locate_EveryMatchFailsLater_NamesTheLaterStep()
    {
        var memory = Memory((0x3C, 0x90));

        IScanStep<IMemory>[] route =
        [
            ScanStep.Forward("90"),
            ScanStep.Read(ScanRead.Pointer),
        ];

        var located = MemoryLocator.LocateRoute(memory, Module(memory), route);

        Assert.That(located.Error!.Message, Does.StartWith("Step 2 failed."));
    }

    // When the matches fail at different steps, the route fails with the step of the last match.
    [TestCase(0x00, 0x30, "Step 3 failed.")]
    [TestCase(0x30, 0x00, "Step 2 failed.")]
    public void Locate_MatchesFailingAtDifferentSteps_ShowsTheStepOfTheLastMatch(int failsAtWindow, int failsAtLast, string expected)
    {
        // The match at failsAtLast finds its CC, then fails to find a DD. The match at failsAtWindow fails to find a CC.
        var memory = Memory((failsAtWindow, 0x90), (failsAtLast, 0x90), (failsAtLast + 0x0C, 0xCC));

        IScanStep<IMemory>[] route =
        [
            ScanStep.Forward("90"),
            ScanStep.Within(0x0D).Forward("CC"),
            ScanStep.Within(1).Forward("DD"),
        ];

        var located = MemoryLocator.LocateRoute(memory, Module(memory), route);

        Assert.That(located.Error!.Message, Does.StartWith(expected));
    }

    // A matching address reached by 2 matches counts as 1 address.
    [Test]
    public void Locate_SameAddressReachedTwice_Succeeds()
    {
        var memory = Memory((0x00, 0x90), (0x08, 0x90), (0x20, 0xCC));

        IScanStep<IMemory>[] route = [ScanStep.Forward("90"), ScanStep.Within(0x30).Forward("CC")];

        Assert.That(MemoryLocator.LocateRoute(memory, Module(memory), route).Unwrap(), Is.EqualTo(_base + 0x20));
    }

    // A custom step that returns neither an address nor an error fails the route with its step number.
    [Test]
    public void Locate_StepReturningNothing_ShowsTheStep()
    {
        var memory = Memory();

        IScanStep<IMemory>[] route = [ScanStep.Offset(4), new EmptyStep()];

        var located = MemoryLocator.LocateRoute(memory, Module(memory), route);

        Assert.That(located.Error!.Message, Is.EqualTo("Step 2 failed. The step returned neither an address nor an error."));
    }

    private static BufferMemory Memory(params (int At, byte Value)[] bytes)
    {
        byte[] buffer = new byte[0x40];
        foreach (var (at, value) in bytes)
        {
            buffer[at] = value;
        }

        return new(_base, buffer, MemoryLayouts.X64);
    }

    private static MemoryModule Module(BufferMemory memory)
    {
        return new("test.dll", null, memory.Range);
    }
}

file sealed class EmptyStep : IScanStep<IMemoryBytes>
{
    public Result<IEnumerable<Address>> Resolve(IMemoryBytes source, ScanArea area, Address position)
    {
        return Result.Ok<IEnumerable<Address>>([]);
    }
}
