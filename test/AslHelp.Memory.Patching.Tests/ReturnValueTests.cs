using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class ReturnValueTests
{
    // The text is part of an error message.
    [Test]
    public void ToString_EachSource_NamesThePlace()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReturnValue.InRegister(4).ToString(), Is.EqualTo("rax, 4 bytes"));
            Assert.That(ReturnValue.InFloatRegister(16).ToString(), Is.EqualTo("xmm0, 16 bytes"));
            Assert.That(ReturnValue.OnFloatStack(8).ToString(), Is.EqualTo("st0, 8 bytes"));
        }
    }
}
