using NUnit.Framework;
using System;

namespace AslHelp.Memory.Tests;

public partial class MemoryReaderExtensionsTests
{
    // On X64 ReadRelativeAddress adds the displacement to the end of the instruction.
    [Test]
    public void ReadRelativeAddress_X64_AddsTheDisplacementToTheInstructionEnd()
    {
        BufferMemory memory = new(new Address(Base), [0x48, 0x8B, 0x05, 0x10, 0x00, 0x00, 0x00], MemoryLayouts.X64);

        var resolved = memory.ReadRelativeAddress(new Address(Base) + 3);

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(Base) + 7 + 0x10));
    }

    // On X64 a negative displacement moves back from the end of the instruction.
    [Test]
    public void ReadRelativeAddress_X64NegativeDisplacement_MovesBack()
    {
        BufferMemory memory = new(new Address(Base), [0x48, 0x8B, 0x05, 0xF0, 0xFF, 0xFF, 0xFF], MemoryLayouts.X64);

        var resolved = memory.ReadRelativeAddress(new Address(Base) + 3);

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(Base) + 7 - 0x10));
    }

    // On X86 ReadRelativeAddress reads the operand as an absolute address.
    [Test]
    public void ReadRelativeAddress_X86_ReadsTheAbsoluteAddress()
    {
        BufferMemory memory = new(new Address(Base), [0xA1, 0x78, 0x56, 0x34, 0x12], MemoryLayouts.X86);

        var resolved = memory.ReadRelativeAddress(new Address(Base) + 1);

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(0x12345678)));
    }

    // On a big-endian 32-bit layout ReadRelativeAddress reads the operand with its highest byte first.
    [Test]
    public void ReadRelativeAddress_BigEndian32_ReadsHighByteFirst()
    {
        BufferMemory memory = new(new Address(Base), [0x12, 0x34, 0x56, 0x78], new MemoryLayout<uint>(ByteOrder.BigEndian));

        var resolved = memory.ReadRelativeAddress(new Address(Base));

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(0x12345678)));
    }

    // A displacement that can't be read fails.
    [Test]
    public void ReadRelativeAddress_PastTheEnd_ReturnsAnError()
    {
        BufferMemory memory = new(new Address(Base), [0x48, 0x8B, 0x05], MemoryLayouts.X64);

        Assert.That(memory.ReadRelativeAddress(new Address(Base) + 3).IsErr, Is.True);
    }

    // On X86 ReadDisplacementAddress adds the distance to the end of the instruction.
    [Test]
    public void ReadDisplacementAddress_X86_AddsTheDistanceToTheInstructionEnd()
    {
        BufferMemory memory = new(new Address(Base), [0xE8, 0x20, 0x00, 0x00, 0x00], MemoryLayouts.X86);

        var resolved = memory.ReadDisplacementAddress(new Address(Base) + 1);

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(Base) + 5 + 0x20));
    }

    // ReadDisplacementAddress counts from the end of the given rest of the instruction.
    [Test]
    public void ReadDisplacementAddress_ALongerTail_CountsFromItsEnd()
    {
        BufferMemory memory = new(new Address(Base), [0x0F, 0x85, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00], MemoryLayouts.X64);

        var resolved = memory.ReadDisplacementAddress(new Address(Base) + 2, instructionRest: 6);

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(Base) + 8 + 8));
    }

    // On X86 a jump back across 0 and a jump forward past 4 GB wrap, as a 32-bit CPU computes them.
    [TestCase(0x1000u, -0x2000, 0xFFFF_F004u)]
    [TestCase(0xFFFF_0000u, 0x7FFF_FFFF, 0x7FFF_0003u)]
    public void ReadDisplacementAddress_X86PastTheAddressSpace_WrapsAt4Gb(uint operand, int displacement, uint expected)
    {
        byte[] bytes = BitConverter.GetBytes(displacement);
        BufferMemory memory = new(new Address(operand), bytes, MemoryLayouts.X86);

        var resolved = memory.ReadDisplacementAddress(new Address(operand));

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(expected)));
    }

    // On X64 the same distances don't wrap at 4 GB.
    [Test]
    public void ReadDisplacementAddress_X64PastFourGigabytes_DoesNotWrap()
    {
        BufferMemory memory = new(new Address(0xFFFF_0000), BitConverter.GetBytes(0x7FFF_FFFF), MemoryLayouts.X64);

        var resolved = memory.ReadDisplacementAddress(new Address(0xFFFF_0000));

        Assert.That(resolved.Unwrap(), Is.EqualTo(new Address(0x1_7FFF_0003)));
    }
}
