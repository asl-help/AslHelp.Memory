using AslHelp.Memory.Patching.Errors;
using NUnit.Framework;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class CaptureReturnsTests
{
    // A session that is disposed can't patch any more.
    [Test]
    public void CaptureReturns_AfterDispose_ReturnsTheErrorOfInstall()
    {
        PatchSession session = new(CreateMemory());
        session.Dispose();

        var result = session.CaptureReturns(Entry, ReturnValue.InRegister(4));

        Assert.That(result.UnwrapErr(), Is.EqualTo(PatchError.SessionDisposed()));
    }

    // The size is checked before anything happens in the process.
    [Test]
    public void CaptureReturns_SizeTheRegisterCantHave_WritesNothing()
    {
        var memory = CreateMemory();
        var value = ReturnValue.InRegister(9);
        using PatchSession session = new(memory);

        var result = session.CaptureReturns(Entry, value);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsErr, Is.True);
            Assert.That(memory.Allocated, Is.Empty);
            Assert.That(memory.Calls, Is.Empty);
        }

        Assert.That(result.UnwrapErr(), Is.EqualTo(new UnencodableReturnValueError(value, sizeof(ulong))));
    }
}
