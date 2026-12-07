using AslHelp.Memory.Errors;
using NUnit.Framework;
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace AslHelp.Memory.Tests;

[TestFixture]
public class SRTests
{
    private const int FailedReads = 1000;

    // A read fails with an object and formats nothing, so this stays well under the shortest message.
    private const int MaxBytesPerFailedRead = 64;

    private static readonly Address _base = new(0x1000);
    private static readonly Address _missing = new(0x10);

    // A property reads its text from the embedded resources.
    [Test]
    public void Property_AMessage_ReadsItsText()
    {
        Assert.That(SR.StringTypeNotDefined, Is.EqualTo("The string type isn't defined."));
    }

    // Every message in the resx loads at run time.
    [Test]
    public void Property_EveryMessage_LoadsText()
    {
        var properties = typeof(SR)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(property => property.PropertyType == typeof(string))
            .ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(properties, Is.Not.Empty);

            foreach (var property in properties)
            {
                Assert.That(property.GetValue(null), Is.Not.Null.And.Not.Empty, property.Name);
            }
        }
    }

    // A format method fills every placeholder.
    [Test]
    public void Message_AnErrorWithValues_FormatsItsText()
    {
        Assert.That(
            new ModuleNotFoundError("game.dll").Message,
            Is.EqualTo("No module named 'game.dll' is loaded."));
    }

    // Braces and angle brackets in a message survive the resx unformatted.
    [Test]
    public void Property_AMessageWithBraces_KeepsThem()
    {
        Assert.That(
            SR.LocatorHasSteps,
            Is.EqualTo("""A locator has named routes, not steps. Write it as { "<route name>": [ <steps> ] }."""));
    }

    // A failed read formats its message when something reads it.
    [Test]
    public void Read_OutsideTheMemory_HasTheText()
    {
        BufferMemory memory = new(_base, new byte[4], MemoryLayouts.X64);

        Assert.That(memory.Read(_missing, new byte[4]).Error!.Message, Is.EqualTo("Couldn't read 4 bytes at 0x10."));
    }

    // A failed write has its own text.
    [Test]
    public void Write_OutsideTheMemory_HasTheText()
    {
        BufferMemory memory = new(_base, new byte[4], MemoryLayouts.X64);

        Assert.That(memory.Write(_missing, new byte[4]).Error!.Message, Is.EqualTo("Couldn't write 4 bytes at 0x10."));
    }

    // A failed read with a reason has the reason's message after a colon, with no text that depends on the host.
    [Test]
    public void Message_AReadWithAReason_HasTheReason()
    {
        Assert.That(
            new UnreadableError(_base, 8, new ReasonError()).Message,
            Is.EqualTo("Couldn't read 8 bytes at 0x1000: The page is gone."));
    }

    // A failed write with a reason has the reason's message after a colon, with no text that depends on the host.
    [Test]
    public void Message_AWriteWithAReason_HasTheReason()
    {
        Assert.That(
            new UnwritableError(_base, 8, new ReasonError()).Message,
            Is.EqualTo("Couldn't write 8 bytes at 0x1000: The page is gone."));
    }

    // A pointer too wide for a host-sized type has the pointer and the type's name in its text.
    [Test]
    public void Read_APointerTooWideForTheHost_HasTheText()
    {
        Assert.That(
            new HostSizedTypeError(typeof(nint), new Address(0x1_0000_0000)).Message,
            Is.EqualTo("The pointer 0x100000000 doesn't fit in 'IntPtr' on this host. Use ReadPointer instead."));
    }

    // A missing layout has the architecture's name in its text.
    [Test]
    public void Message_ALayoutNotMapped_HasTheArchitectureName()
    {
        Assert.That(
            new LayoutNotMappedError(Architecture.X86).Message,
            Is.EqualTo("The X86 architecture doesn't have a built-in memory layout. Create a layout for it."));
    }

    // An architecture value outside the enum has its number in the text.
    [Test]
    public void Message_ALayoutNotMappedForAnUndefinedValue_HasTheNumber()
    {
        Assert.That(
            new LayoutNotMappedError((Architecture)99).Message,
            Is.EqualTo("The 99 architecture doesn't have a built-in memory layout. Create a layout for it."));
    }

    // Two failed reads of the same bytes compare equal.
    [Test]
    public void Read_SameBytesTwice_ComparesEqual()
    {
        BufferMemory memory = new(_base, new byte[4], MemoryLayouts.X64);

        var first = memory.Read(_missing, new byte[4]).Error;
        var second = memory.Read(_missing, new byte[4]).Error;

        Assert.That(first, Is.EqualTo(second));
    }

    // The neutral text is the fallback under a UI culture without its own resources.
    [Test]
    [SetUICulture("de-DE")]
    public void Message_AnotherUiCulture_FallsBackToTheNeutralText()
    {
        Assert.That(new ModuleNotFoundError("game.dll").Message, Is.EqualTo("No module named 'game.dll' is loaded."));
    }

    // A script's reads run per tick and fail often, so a failed read must not format its message.
    [Test]
    public void Read_ManyFailures_AllocatesNoMessage()
    {
        BufferMemory memory = new(_base, new byte[4], MemoryLayouts.X64);
        long failures = FailRepeatedly(memory);

        long before = GC.GetAllocatedBytesForCurrentThread();
        failures += FailRepeatedly(memory);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failures, Is.EqualTo(2 * FailedReads));
            Assert.That(allocated / FailedReads, Is.LessThanOrEqualTo(MaxBytesPerFailedRead));
        }
    }

    private static long FailRepeatedly(BufferMemory memory)
    {
        long failures = 0;
        for (int i = 0; i < FailedReads; i++)
        {
            failures += memory.Read<int>(_missing).IsErr ? 1 : 0;
        }

        return failures;
    }
}

file sealed record ReasonError : ResultError
{
    public override string Message => "The page is gone.";
}
