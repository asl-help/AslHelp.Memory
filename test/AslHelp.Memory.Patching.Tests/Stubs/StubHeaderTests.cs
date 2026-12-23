using AslHelp.Memory.Patching.Stubs;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests.Stubs;

[TestFixture]
public class StubHeaderTests
{
    private static readonly StubHeader _header = new(
        new(0x1122_3344_5566_7788),
        [0x53, 0x48, 0x89, 0x4C, 0x24],
        new(0x0102_0304, 0x1112_1314_1516_1718));

    private static readonly byte[] _bytes =
    [
        .. "AslStub"u8, 1,
        0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11,
        0x53, 0x48, 0x89, 0x4C, 0x24,
        0x04, 0x03, 0x02, 0x01,
        0x18, 0x17, 0x16, 0x15, 0x14, 0x13, 0x12, 0x11
    ];

    // Another version of the library reads these bytes, so a change of them needs a new version number.
    [Test]
    public void ToArray_AHeader_HasTheMarkerTheVersionAndTheFields()
    {
        Assert.That(_header.ToArray(), Is.EqualTo(_bytes));
    }

    // Every field comes back with the value it was written with.
    [Test]
    public void TryRead_BytesOfAHeader_ReturnsItsFields()
    {
        bool isHeader = StubHeader.TryRead(_bytes, out var header);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isHeader, Is.True);
            Assert.That(header?.Entry, Is.EqualTo(_header.Entry));
            Assert.That(header?.Original, Is.EqualTo(_header.Original));
            Assert.That(header?.Installer, Is.EqualTo(_header.Installer));
        }
    }
}
