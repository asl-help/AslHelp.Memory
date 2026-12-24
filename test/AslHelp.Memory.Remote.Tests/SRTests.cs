using AslHelp.Memory.Errors;
using AslHelp.Memory.Remote.Errors;
using NUnit.Framework;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Windows.Win32.System.SystemInformation;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class SRTests
{
    // Matches ERROR_ACCESS_DENIED.
    private const int AccessDenied = 5;

    // A property reads its text from the embedded resources.
    [Test]
    public void Property_AMessage_ReadsItsText()
    {
        Assert.That(SR.ProcessClosed, Is.EqualTo("The handle to the process is closed."));
    }

    // An Address argument writes its own 0x prefix and the system message follows a colon.
    [Test]
    public void Message_AnAddressAndAReason_WritesBoth()
    {
        Assert.That(
            RemoteMemoryError.RegionsUnavailable(new Address(0x1000), AccessDenied).Message,
            Is.EqualTo($"Couldn't list the regions at 0x1000: {new Win32Exception(AccessDenied).Message}"));
    }

    // A machine without a built-in layout is written as 4 hex digits after its 0x prefix.
    [Test]
    public void Message_AnUnmappedMachine_WritesItsHexDigits()
    {
        Assert.That(
            RemoteMemoryError.MachineNotMapped(42, IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_IA64).Message,
            Is.EqualTo("Process 42 runs on machine 0x0200, which doesn't have a built-in memory layout. Pass a layout to Open."));
    }

    // A Win32 reason formats the system message after a colon. Each code keeps one instance.
    [Test]
    public void Message_AReadWithAWin32Reason_HasTheSystemMessage()
    {
        var reason = Win32Error.FromCode(AccessDenied);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                new UnreadableError(new Address(0x1000), 8, reason).Message,
                Is.EqualTo($"Couldn't read 8 bytes at 0x1000: {new Win32Exception(AccessDenied).Message}"));
            Assert.That(Win32Error.FromCode(AccessDenied), Is.SameAs(reason));
        }
    }

    // A thread that couldn't be suspended writes its ID, and the system message follows a colon.
    [Test]
    public void Message_AThreadNotSuspendedWithAReason_WritesIdAndReason()
    {
        Assert.That(
            new ThreadNotSuspendedError(42, Win32Error.FromCode(AccessDenied)).Message,
            Is.EqualTo($"Couldn't suspend thread 42: {new Win32Exception(AccessDenied).Message}"));
    }

    // Without a reason, the message ends after the ID of the thread.
    [Test]
    public void Message_AThreadNotSuspendedWithoutAReason_WritesTheId()
    {
        Assert.That(new ThreadNotSuspendedError(42).Message, Is.EqualTo("Couldn't suspend thread 42."));
    }

    // A failed read of a real process formats its message when something reads it.
    [Test]
    public void Read_AnUnmappedAddress_HasTheText()
    {
        using var process = Process.GetCurrentProcess();
        using var memory = RemoteProcessMemory.Open(process).Unwrap();

        // Matches ERROR_PARTIAL_COPY, which Windows gives for a page that isn't mapped.
        const int PartialCopy = 299;

        Assert.That(
            memory.Read<int>(new Address(0x10)).Error!.Message,
            Is.EqualTo($"Couldn't read 4 bytes at 0x10: {new Win32Exception(PartialCopy).Message}"));
    }
}
