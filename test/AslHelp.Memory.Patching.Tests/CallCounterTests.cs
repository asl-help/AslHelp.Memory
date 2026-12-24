using AslHelp.Memory.Patching.Errors;
using NUnit.Framework;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class CallCounterTests
{
    private static readonly Address _record = new(0x1000);

    // The error of the install comes back as it is.
    [Test]
    public void CountCalls_FunctionTooShort_ReturnsTheErrorOfInstall()
    {
        // ret, with the code of another function right after it
        using PatchSession session = new(CreateMemory([0xC3, 0x55, 0x8B, 0xEC, 0x5D, 0xC3]));

        var result = session.CountCalls(Entry);

        Assert.That(result.UnwrapErr(), Is.EqualTo(new FunctionTooShortError(Entry, 1)));
    }

    // The processor writes the count in little-endian order, whatever order the layout has for data.
    [Test]
    public void ReadCount_BigEndianLayout_ReadsALittleEndianCount()
    {
        BufferMemory memory = new(_record, [0x02, 0x01, 0, 0, 0, 0, 0, 0], new MemoryLayout<ulong>(ByteOrder.BigEndian));

        ulong count = new CallCounter(memory, _record).ReadCount().Unwrap();

        Assert.That(count, Is.EqualTo(0x102));
    }

    // A count needs all 8 of its bytes.
    [Test]
    public void ReadCount_OnlySevenReadableBytes_ReturnsAnError()
    {
        BufferMemory memory = new(_record, new byte[7], MemoryLayouts.X64);

        var result = new CallCounter(memory, _record).ReadCount();

        Assert.That(result.IsErr, Is.True);
    }
}
