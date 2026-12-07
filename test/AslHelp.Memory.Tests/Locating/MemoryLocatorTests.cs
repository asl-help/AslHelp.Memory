using AslHelp.Logging;
using AslHelp.Memory.Locating;
using AslHelp.Memory.Scanning;
using NUnit.Framework;
using System.Collections.Generic;

namespace AslHelp.Memory.Tests.Locating;

[TestFixture]
public class MemoryLocatorTests
{
    private static readonly Address _base = new(0x400000);

    private static readonly MemoryLocator _locator = new(
        new LocatorRoute("release", new ModuleSearchStep(ScanPattern.Parse("90"), 0)),
        new LocatorRoute("master", new ModuleSearchStep(ScanPattern.Parse("91"), 0)));

    // A route that succeeds gives the address.
    [Test]
    public void Locate_ARouteSucceeds_TakesIt()
    {
        var memory = Memory(0x08, 0x90);

        Assert.That(_locator.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x08));
    }

    // A failed route is skipped for one that succeeds.
    [Test]
    public void Locate_ARouteFails_TriesAnother()
    {
        var memory = Memory(0x08, 0x91);

        Assert.That(_locator.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x08));
    }

    // A whole-module search with disagreeing matches is skipped for another route.
    [Test]
    public void Locate_FirstRouteIsAmbiguous_FallsThroughToTheNext()
    {
        var memory = Memory(0x00, 0x90);
        memory.Write(_base + 0x10, [0x90]).Unwrap();
        memory.Write(_base + 0x20, [0x91]).Unwrap();

        Assert.That(_locator.Locate(memory, Module(memory)).Unwrap(), Is.EqualTo(_base + 0x20));
    }

    // A failure lists every route by name with its error.
    [Test]
    public void Locate_EveryRouteFails_NamesEachRoute()
    {
        var memory = Memory(0x00, 0x00);

        Assert.That(
            _locator.Locate(memory, Module(memory)).Error!.Message,
            Is.EqualTo(
                "No route located the address. "
                + "'release': Step 1 failed. '90' isn't in 'test.dll'. "
                + "'master': Step 1 failed. '91' isn't in 'test.dll'."));
    }

    // The logger gets the failed route and the route that located the address.
    [Test]
    public void Locate_WithALogger_WritesEachRoute()
    {
        var memory = Memory(0x08, 0x91);
        RecordingSink sink = new();
        using Logger logger = new();
        logger.AddSink(sink);

        _ = _locator.Locate(memory, Module(memory), logger);

        Assert.That(sink.Messages, Has.Some.StartsWith("route failed: release: ").And.Some.EqualTo("route located: master: 0x400008"));
    }

    private static BufferMemory Memory(int at, byte value)
    {
        byte[] bytes = new byte[0x40];
        bytes[at] = value;

        return new(_base, bytes, MemoryLayouts.X64);
    }

    private static MemoryModule Module(BufferMemory memory)
    {
        return new("test.dll", null, memory.Range);
    }
}

file sealed class RecordingSink : ILogSink
{
    public List<string> Messages { get; } = [];

    public LogLevel MinimumLevel => LogLevel.Trace;

    public void Write(in LogEvent logEvent)
    {
        Messages.Add(logEvent.Message);
    }

    public void Dispose()
    {
    }
}
