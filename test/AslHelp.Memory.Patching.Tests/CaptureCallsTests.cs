using AslHelp.Memory.Patching.Errors;
using NUnit.Framework;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class CaptureCallsTests
{
    // A session that is disposed can't patch any more.
    [Test]
    public void CaptureCalls_AfterDispose_ReturnsTheErrorOfInstall()
    {
        PatchSession session = new(CreateMemory());
        session.Dispose();

        var result = session.CaptureCalls(Entry, CallArgument.InRegister(Register.Rcx, 8));

        Assert.That(result.UnwrapErr(), Is.EqualTo(PatchError.SessionDisposed()));
    }

    // The error of the install comes back as it is.
    [Test]
    public void CaptureCalls_FunctionTooShort_ReturnsTheErrorOfInstall()
    {
        // ret, with the code of another function right after it
        using PatchSession session = new(CreateMemory([0xC3, 0x55, 0x8B, 0xEC, 0x5D, 0xC3]));

        var result = session.CaptureCalls(Entry, CallArgument.InRegister(Register.Rcx, 8));

        Assert.That(result.UnwrapErr(), Is.EqualTo(new FunctionTooShortError(Entry, 1)));
    }

    // The arguments are checked before anything happens in the process.
    [Test]
    public void CaptureCalls_UnencodableArgument_WritesNothing()
    {
        var memory = CreateMemory();
        var argument = CallArgument.InRegister(Register.Rcx, 9);
        using PatchSession session = new(memory);

        var result = session.CaptureCalls(Entry, CallArgument.InRegister(Register.Rdx, 8), argument);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(new UnencodableArgumentError(argument, sizeof(ulong))));
            Assert.That(memory.Allocated, Is.Empty);
            Assert.That(memory.Calls, Is.Empty);
        }
    }
}
