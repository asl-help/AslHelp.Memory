using AslHelp.Memory.Patching.Stubs;
using NUnit.Framework;
using System.Diagnostics;

namespace AslHelp.Memory.Patching.Tests.Stubs;

[TestFixture]
public class ProcessIdentityTests
{
    // Another process has to find the same values for this process.
    [Test]
    public void Current_InThisProcess_HasItsIdAndStartTime()
    {
        using var process = Process.GetCurrentProcess();

        Assert.That(ProcessIdentity.Current, Is.EqualTo(new ProcessIdentity(process.Id, process.StartTime.ToFileTimeUtc())));
    }

    // Both values have to match, because Windows uses the ID of an exited process again.
    [TestCase(0, 0L, true)]
    [TestCase(0, 1L, false)]
    [TestCase(0, -1L, false)]
    [TestCase(0x4000_0000, 0L, false)]
    public void IsRunning_IdAndStartTime_ReturnsWhetherBothBelongToAProcess(int idOffset, long timeOffset, bool expected)
    {
        var current = ProcessIdentity.Current;
        ProcessIdentity identity = new(current.Id + idOffset, current.StartTime + timeOffset);

        Assert.That(identity.IsRunning(), Is.EqualTo(expected));
    }
}
