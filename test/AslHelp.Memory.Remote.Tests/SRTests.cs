using NUnit.Framework;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class SRTests
{
    // A property reads its text from the embedded resources.
    [Test]
    public void Property_AMessage_ReadsItsText()
    {
        Assert.That(SR.ProcessClosed, Is.EqualTo("The handle to the process is closed."));
    }

    // A failed read of a real process formats its message when something reads it.
    [Test]
    public void Read_AnUnmappedAddress_HasTheText()
    {
        using var process = Process.GetCurrentProcess();
        using RemoteProcessMemory memory = new(process);

        // Matches ERROR_PARTIAL_COPY, which Windows gives for a page that isn't mapped.
        const int PartialCopy = 299;

        Assert.That(
            memory.Read<int>(new Address(0x10)).Error!.Message,
            Is.EqualTo($"Couldn't read 4 bytes at 0x10. {new Win32Exception(PartialCopy).Message}"));
    }
}
