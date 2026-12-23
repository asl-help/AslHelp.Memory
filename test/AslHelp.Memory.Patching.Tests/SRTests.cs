using AslHelp.Memory.Patching.Errors;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class SRTests
{
    // A property reads its text from the embedded resources.
    [Test]
    public void Property_AMessage_ReadsItsText()
    {
        Assert.That(SR.UndecodableInstruction, Is.EqualTo("Couldn't decode the instruction at {0}."));
    }

    // A log line starts with what happened and ends with its values.
    [Test]
    public void Message_EachSessionLogLine_WritesItsValues()
    {
        Address address = new(0x1000);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SR.FormatLogEntryChanged(address), Is.EqualTo("entry changed by something else: 0x1000"));
            Assert.That(SR.FormatLogEntryNotRestored(address, "reason"), Is.EqualTo("entry not restored: 0x1000: reason"));
            Assert.That(SR.FormatLogPoolNotReleased(address, "reason"), Is.EqualTo("pool not released: 0x1000: reason"));
            Assert.That(SR.FormatLogPoolStaysAllocated(address), Is.EqualTo("pool stays allocated: 0x1000"));
            Assert.That(SR.FormatLogThreadsNotFound(address, "reason"), Is.EqualTo("threads not found: 0x1000: reason"));
            Assert.That(SR.FormatLogThreadsNotSuspended("reason"), Is.EqualTo("threads not suspended: reason"));
        }
    }

    // An Address writes its own 0x prefix. The length is a plain number.
    [Test]
    public void Message_EachRelocationError_WritesItsValues()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                new BranchIntoInstructionError(new Address(0x1000), new Address(0x1003)).Message,
                Is.EqualTo("The branch at 0x1000 goes to 0x1003, the middle of an instruction."));
            Assert.That(
                new UndecodableInstructionError(new Address(0x1000)).Message,
                Is.EqualTo("Couldn't decode the instruction at 0x1000."));
            Assert.That(
                new TargetOutOfReachError(new Address(0x1000), new Address(0x2000)).Message,
                Is.EqualTo("The target 0x1000 is out of 32-bit reach of the copy at 0x2000."));
            Assert.That(
                new FunctionTooShortError(new Address(0x1000), 3).Message,
                Is.EqualTo("The function at 0x1000 ends after 3 bytes, before the 5 a jump needs."));
        }
    }
}
