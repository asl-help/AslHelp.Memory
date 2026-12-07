using AslHelp.Memory.Locating;
using AslHelp.Memory.Scanning;
using AslHelp.Memory.Tests.Pe;
using NUnit.Framework;
using System;
using System.Buffers.Binary;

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

        LocatorRoute route = new("release", new ExportStep("Beta", 2));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + image.GetFunctionRva("Beta") + 2));
    }

    // A missing export fails the step with the reason of the step.
    [Test]
    public void Locate_MissingExport_NamesTheStepAndTheReason()
    {
        var image = PeImage.Create(true, ["Alpha"]);
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);

        var located = new LocatorRoute("release", new ExportStep("Gamma", 0)).Locate(memory, Module(memory));

        Assert.That(located.Error!.Message, Is.EqualTo("Step 1 failed. 'test.dll' doesn't export 'Gamma'."));
    }

    // A forward window takes the match nearest after the previous address.
    [Test]
    public void Locate_ForwardStep_TakesTheNearestMatchAhead()
    {
        var memory = Memory((0x08, 0x90), (0x20, 0x90));

        LocatorRoute route = new("release", new OffsetStep(0x04), new ForwardSearchStep(ScanPattern.Parse("90"), 0x30, 0));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x08));
    }

    // A backward window takes the match nearest before the previous address.
    [Test]
    public void Locate_BackwardStep_TakesTheNearestMatchBehind()
    {
        var memory = Memory((0x08, 0x90), (0x20, 0x90));

        LocatorRoute route = new("release", new OffsetStep(0x30), new BackwardSearchStep(ScanPattern.Parse("90"), 0x30, 0));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x20));
    }

    // A window without the pattern fails with the step number, the pattern and the window.
    [Test]
    public void Locate_WindowWithoutAMatch_NamesThePatternAndTheWindow()
    {
        var memory = Memory();

        LocatorRoute route = new(
            "release",
            new OffsetStep(0),
            new ForwardSearchStep(ScanPattern.Parse("AB CD"), 0x10, 0));

        var located = route.Locate(memory, Module(memory));

        Assert.That(located.Error!.Message, Is.EqualTo("Step 2 failed. 'AB CD' isn't in the 16 bytes from 0x400000."));
    }

    // A whole-module search's offset moves each match.
    [Test]
    public void Locate_ModuleSearchWithAnOffset_MovesTheMatch()
    {
        var memory = Memory((0x08, 0x90));

        LocatorRoute route = new("release", new ModuleSearchStep(ScanPattern.Parse("90"), 3));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x0B));
    }

    // A whole-module search without a match fails the first step.
    [Test]
    public void Locate_ModuleSearchWithoutAMatch_NamesThePatternAndTheModule()
    {
        var memory = Memory();

        var located = new LocatorRoute("release", new ModuleSearchStep(ScanPattern.Parse("90"), 0)).Locate(memory, Module(memory));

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

        LocatorRoute route = new("release", new ModuleSearchStep(ScanPattern.Parse("48 8B 05"), 3), new ReadStep(ReadKind.Global, 4, 0));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x17 + 0x20));
    }

    // A global read at a pointer size of 4 returns the operand as the absolute address.
    [Test]
    public void Locate_GlobalReadOn32Bit_ReturnsTheAbsoluteOperand()
    {
        byte[] bytes = new byte[0x40];
        bytes[0x10] = 0xA1;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x11), 0x401000);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X86);

        LocatorRoute route = new("release", new ModuleSearchStep(ScanPattern.Parse("A1"), 1), new ReadStep(ReadKind.Global, 4, 0));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(new Address(0x401000)));
    }

    // A displacement read adds the signed distance to the end of the instruction.
    [Test]
    public void Locate_DisplacementRead_FollowsTheDistance()
    {
        byte[] bytes = new byte[0x40];
        bytes[0x20] = 0xE8;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x21), -0x15);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        LocatorRoute route = new("release", new ModuleSearchStep(ScanPattern.Parse("E8"), 1), new ReadStep(ReadKind.Displacement, 4, 0));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x10));
    }

    // A pointer read reads the target's pointer size and adds the offset.
    [Test]
    public void Locate_PointerRead_FollowsThePointerPlusTheOffset()
    {
        byte[] bytes = new byte[0x20];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0x10), 0xDEAD0);
        BufferMemory memory = new(_base, bytes, MemoryLayouts.X64);

        LocatorRoute route = new("release", new OffsetStep(0x10), new ReadStep(ReadKind.Pointer, 4, -0x10));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(new Address(0xDEAC0)));
    }

    // A whole-module search whose matches all lead to one address succeeds.
    [Test]
    public void Locate_ModuleMatchesThatAgree_Succeeds()
    {
        var memory = Memory((0x00, 0x90), (0x10, 0x90));

        LocatorRoute route = new("release", new ModuleSearchStep(ScanPattern.Parse("90"), 0), new ReadStep(ReadKind.Pointer, 4, 0));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(new Address(0x90)));
    }

    // A whole-module search with 2 matches that disagree fails with both addresses.
    [Test]
    public void Locate_ModuleMatchesThatDisagree_FailsWithBoth()
    {
        var memory = Memory((0x00, 0x90), (0x10, 0x90));

        var located = new LocatorRoute("release", new ModuleSearchStep(ScanPattern.Parse("90"), 0)).Locate(memory, Module(memory));

        Assert.That(located.Error!.Message, Does.Contain("0x400000").And.Contain("0x400010"));
    }

    // A match whose later step fails is dropped, so the match that gets through decides the address.
    [Test]
    public void Locate_AMatchWhoseLaterStepFails_IsDropped()
    {
        var memory = Memory((0x00, 0x90), (0x3C, 0x90));

        LocatorRoute route = new("release", new ModuleSearchStep(ScanPattern.Parse("90"), 0), new ReadStep(ReadKind.Pointer, 4, 0));

        Assert.That(route.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(new Address(0x90)));
    }

    // When every match fails at a later step, the route fails with the number of that step.
    [Test]
    public void Locate_EveryMatchFailsLater_NamesTheLaterStep()
    {
        var memory = Memory((0x3C, 0x90));

        LocatorRoute route = new(
            "release",
            new ModuleSearchStep(ScanPattern.Parse("90"), 0),
            new ReadStep(ReadKind.Pointer, 4, 0));

        var located = route.Locate(memory, Module(memory));

        Assert.That(located.Error!.Message, Does.StartWith("Step 2 failed."));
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
