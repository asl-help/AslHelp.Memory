using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class CallArgumentTests
{
    // Each call goes further along the pointers and leaves the argument it started from as it was.
    [Test]
    public void Follow_Twice_AppendsTheOffsets()
    {
        var once = CallArgument.InRegister(Register.Rcx, 4).Follow(0x18);

        var twice = once.Follow(0x20, 0x28);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(once.Offsets.ToArray(), Is.EqualTo([0x18]));
            Assert.That(twice.Offsets.ToArray(), Is.EqualTo([0x18, 0x20, 0x28]));
            Assert.That(twice.Size, Is.EqualTo(4));
        }
    }

    // The text is part of an error message.
    [Test]
    public void ToString_EachSource_NamesTheLocation()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CallArgument.InRegister(Register.Rcx, 8).ToString(), Is.EqualTo("rcx, 8 bytes"));
            Assert.That(CallArgument.InFloatRegister(1, 4).ToString(), Is.EqualTo("xmm1, 4 bytes"));
            Assert.That(CallArgument.OnStack(4, 12).ToString(), Is.EqualTo("stack slot 4, 12 bytes"));
            Assert.That(
                CallArgument.InRegister(Register.R8, 4).Follow(0x18, -0x8).ToString(),
                Is.EqualTo("r8, 4 bytes + 0x18 - 0x8"));
        }
    }
}
