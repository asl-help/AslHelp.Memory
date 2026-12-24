using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class CodeWriterTests
{
    [Test]
    public void EmitInt32_NegativeValue_AppendsItsBytesInLittleEndian()
    {
        CodeWriter writer = new(new Address(0x1000));
        writer.Emit(0x90);

        writer.EmitInt32(-2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(writer.ToArray(), Is.EqualTo(new byte[] { 0x90, 0xFE, 0xFF, 0xFF, 0xFF }));
            Assert.That(writer.Next, Is.EqualTo(new Address(0x1005)));
        }
    }
}
