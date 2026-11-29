using NUnit.Framework;
using System;

namespace AslHelp.Memory.Tests;

[TestFixture]
public class MemoryLayoutTests
{
    // A pointer is 4 or 8 bytes, so every other size is refused.
    [TestCase(0)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(9)]
    public void Constructor_ASizeOtherThan4Or8_Throws(byte pointerSize)
    {
        Assert.That(() => new MemoryLayout(pointerSize, ByteOrder.LittleEndian), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    // A big-endian layout keeps its byte order.
    [Test]
    public void Constructor_BigEndian_KeepsTheByteOrder()
    {
        MemoryLayout layout = new(4, ByteOrder.BigEndian);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(layout.PointerSize, Is.EqualTo(4));
            Assert.That(layout.ByteOrder, Is.EqualTo(ByteOrder.BigEndian));
        }
    }

    // The presets have the pointer size and byte order of their platform.
    [Test]
    public void Presets_Always_MatchTheirPlatform()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(MemoryLayout.X86, Is.EqualTo(new MemoryLayout(4, ByteOrder.LittleEndian)));
            Assert.That(MemoryLayout.X64, Is.EqualTo(new MemoryLayout(8, ByteOrder.LittleEndian)));
        }
    }
}
