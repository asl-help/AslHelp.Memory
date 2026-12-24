using AslHelp.Memory.Patching.Relocation;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests.Relocation;

[TestFixture]
public class InstructionDecoderTests
{
    // A VEX instruction has the operand forms of the opcode map it selects.
    [TestCase(new byte[] { 0xC5, 0xF8, 0x10, 0x05, 0x78, 0x56, 0x34, 0x12 }, true, 8, 4)] // vmovups xmm0, [rip+disp32]
    [TestCase(new byte[] { 0xC4, 0xE3, 0x79, 0x0F, 0xC1, 0x08 }, true, 6, 0)]             // vpalignr xmm0, xmm0, xmm1, 8
    [TestCase(new byte[] { 0xC4, 0xE2, 0x79, 0x18, 0x45, 0x08 }, true, 6, 0)]             // vbroadcastss xmm0, [rbp+8]
    [TestCase(new byte[] { 0xC5, 0xF8, 0x77 }, true, 3, 0)]                               // vzeroupper
    [TestCase(new byte[] { 0xC5, 0xF8, 0x77 }, false, 3, 0)]                              // vzeroupper
    public void TryDecode_VexInstruction_ReturnsItsLengthAndRelativeOperand(byte[] code, bool is64Bit, int length, int operandOffset)
    {
        AssertDecodes(code, is64Bit, length, operandOffset);
    }

    // An EVEX instruction has the operand forms of the opcode map it selects.
    [TestCase(new byte[] { 0x62, 0xF1, 0x7C, 0x48, 0x10, 0x05, 0x78, 0x56, 0x34, 0x12 }, 10, 6)] // vmovups [rip]
    [TestCase(new byte[] { 0x62, 0xF3, 0x7D, 0x48, 0x1F, 0xC1, 0x08 }, 7, 0)]                    // vpcmpd
    [TestCase(new byte[] { 0x62, 0xF5, 0x7C, 0x48, 0x58, 0xC1 }, 6, 0)]                          // vaddph
    public void TryDecode_EvexInstruction_ReturnsItsLengthAndRelativeOperand(byte[] code, int length, int operandOffset)
    {
        AssertDecodes(code, is64Bit: true, length, operandOffset);
    }

    // In 32-bit code the VEX and EVEX escapes are LES, LDS and BOUND when a memory operand follows.
    [TestCase(new byte[] { 0xC4, 0x00 }, 2)]
    [TestCase(new byte[] { 0xC5, 0x45, 0x08 }, 3)]
    [TestCase(new byte[] { 0x62, 0x00 }, 2)]
    public void TryDecode_32BitLesAndBound_DecodeAsLegacy(byte[] code, int length)
    {
        AssertDecodes(code, is64Bit: false, length);
    }

    // B8 is the only opcode with an 8-byte immediate, and only with REX.W.
    [TestCase(new byte[] { 0x48, 0xB8 }, 10)]
    [TestCase(new byte[] { 0x66, 0xB8 }, 4)]
    [TestCase(new byte[] { 0xB8 }, 5)]
    [TestCase(new byte[] { 0x48, 0xC7, 0xC0 }, 7)]
    public void TryDecode_MovImmediate_Is8BytesOnlyForB8WithRexW(byte[] code, int length)
    {
        AssertDecodes(Pad(code), is64Bit: true, length);
    }

    // The absolute address of A0 to A3 is as wide as the address size.
    [TestCase(new byte[] { 0xA1 }, true, 9)]
    [TestCase(new byte[] { 0x67, 0xA1 }, true, 6)]
    [TestCase(new byte[] { 0xA1 }, false, 5)]
    [TestCase(new byte[] { 0x67, 0xA1 }, false, 4)]
    public void TryDecode_MovOffset_UsesAddressSize(byte[] code, bool is64Bit, int length)
    {
        AssertDecodes(Pad(code), is64Bit, length);
    }

    // The address size prefix selects the 16-bit ModRM forms in 32-bit code, whose displacement has 2 bytes.
    [Test]
    public void TryDecode_AddressSizePrefix_Selects16BitFormsIn32BitCode()
    {
        // mov eax, [0x5678] and mov eax, [bp+0x5678]
        AssertDecodes([0x67, 0x8B, 0x06, 0x78, 0x56], is64Bit: false, 5);
        AssertDecodes([0x67, 0x8B, 0x86, 0x78, 0x56], is64Bit: false, 5);
    }

    // The bytes 40 to 4F are inc and dec in 32-bit code and prefixes in 64-bit code.
    [Test]
    public void TryDecode_IncAndDecBytes_ArePrefixesIn64BitCode()
    {
        AssertDecodes([0x48, 0x89, 0xC0], is64Bit: false, 1);
        AssertDecodes([0x48, 0x89, 0xC0], is64Bit: true, 3);
    }

    // Fails for a REX prefix that isn't right before the opcode, because the CPU ignores it and assemblers don't write it.
    [Test]
    public void TryDecode_SecondRexPrefix_IsRefused()
    {
        AssertOnlyFirstDecodes([0x48, 0x89, 0xC0], [0x48, 0x48, 0x89, 0xC0], is64Bit: true);
    }

    // Fails for a relative branch with the operand size prefix, because its length depends on the CPU vendor.
    [TestCase(new byte[] { 0xE9 })]
    [TestCase(new byte[] { 0xE8 })]
    [TestCase(new byte[] { 0x0F, 0x84 })]
    [TestCase(new byte[] { 0xEB })]
    [TestCase(new byte[] { 0x74 })]
    [TestCase(new byte[] { 0xE2 })]
    public void TryDecode_Rel16Branch_IsRefused(byte[] code)
    {
        foreach (bool is64Bit in new[] { true, false })
        {
            AssertOnlyFirstDecodes(Pad(code), Pad([0x66, .. code]), is64Bit);
        }
    }

    // The relative form of C7 and the XOP forms of 8F have layouts the map doesn't describe.
    [Test]
    public void TryDecode_OtherFormsOfMovAndPop_AreRefused()
    {
        AssertOnlyFirstDecodes(Pad([0xC7, 0xC0]), Pad([0xC7, 0xF8]), is64Bit: true);
        AssertOnlyFirstDecodes(Pad([0x8F, 0xC0]), Pad([0x8F, 0xE8]), is64Bit: true);
    }

    // The CPU faults on an EVEX or VEX instruction after a REX, operand size, lock or repeat prefix.
    [TestCase((byte)0x48)]
    [TestCase((byte)0x66)]
    [TestCase((byte)0xF0)]
    [TestCase((byte)0xF2)]
    [TestCase((byte)0xF3)]
    public void TryDecode_VexAfterAPrefix_IsRefused(byte prefix)
    {
        AssertOnlyFirstDecodes([0xC5, 0xF8, 0x77], [prefix, 0xC5, 0xF8, 0x77], is64Bit: true);
    }

    // The maps of the APX extension have layouts of their own.
    [Test]
    public void TryDecode_ApxMaps_AreRefused()
    {
        AssertOnlyFirstDecodes(Pad([0x62, 0xF1, 0x7C, 0x48, 0x10, 0xC1]), Pad([0x62, 0xF4, 0x7C, 0x48, 0x10, 0xC1]), is64Bit: true);
        AssertOnlyFirstDecodes(Pad([0xD5, 0x00]), Pad([0xD5, 0x00]), is64Bit: false, refusedIs64Bit: true);
    }

    // Fails for an instruction that needs more bytes than the code has or more than the 15 a CPU accepts.
    [Test]
    public void TryDecode_CutOffOrTooLongInstruction_IsRefused()
    {
        AssertOnlyFirstDecodes([0x48, 0x8B, 0x45, 0x08], [0x48, 0x8B, 0x45], is64Bit: true);
        AssertOnlyFirstDecodes([0xC5, 0xF8, 0x77], [0xC5, 0xF8], is64Bit: true);
        AssertOnlyFirstDecodes(PadFront(14), PadFront(15), is64Bit: true);
        Assert.That(InstructionDecoder.TryDecode([], is64Bit: true, out _), Is.False);
    }

    // The kind follows from the opcode, and for FF from the ModRM reg field.
    [TestCase(new byte[] { 0xE8 }, nameof(InstructionKind.Call))]
    [TestCase(new byte[] { 0xFF, 0xD0 }, nameof(InstructionKind.Call))]
    [TestCase(new byte[] { 0xFF, 0x18 }, nameof(InstructionKind.Call))]
    [TestCase(new byte[] { 0x9A }, nameof(InstructionKind.Call))]
    [TestCase(new byte[] { 0xE9 }, nameof(InstructionKind.Jump))]
    [TestCase(new byte[] { 0xEB }, nameof(InstructionKind.Jump))]
    [TestCase(new byte[] { 0xFF, 0xE0 }, nameof(InstructionKind.Jump))]
    [TestCase(new byte[] { 0xFF, 0x28 }, nameof(InstructionKind.Jump))]
    [TestCase(new byte[] { 0xEA }, nameof(InstructionKind.Jump))]
    [TestCase(new byte[] { 0xFF, 0xF0 }, nameof(InstructionKind.Other))]
    [TestCase(new byte[] { 0x7F }, nameof(InstructionKind.ConditionalJump))]
    [TestCase(new byte[] { 0x0F, 0x8F }, nameof(InstructionKind.ConditionalJump))]
    [TestCase(new byte[] { 0xE0 }, nameof(InstructionKind.Loop))]
    [TestCase(new byte[] { 0xE3 }, nameof(InstructionKind.Loop))]
    [TestCase(new byte[] { 0xC2 }, nameof(InstructionKind.Return))]
    [TestCase(new byte[] { 0xC3 }, nameof(InstructionKind.Return))]
    [TestCase(new byte[] { 0xCB }, nameof(InstructionKind.Return))]
    [TestCase(new byte[] { 0xCC }, nameof(InstructionKind.Return))]
    [TestCase(new byte[] { 0xCF }, nameof(InstructionKind.Return))]
    [TestCase(new byte[] { 0x0F, 0x0B }, nameof(InstructionKind.Return))]
    public void TryDecode_BranchOrReturn_HasItsKind(byte[] code, string kind)
    {
        bool decoded = InstructionDecoder.TryDecode(Pad(code), is64Bit: false, out var instruction);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(decoded, Is.True);
            Assert.That(instruction.Kind.ToString(), Is.EqualTo(kind));
        }
    }

    private static void AssertDecodes(byte[] code, bool is64Bit, int length, int operandOffset = 0)
    {
        bool decoded = InstructionDecoder.TryDecode(code, is64Bit, out var instruction);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(decoded, Is.True);
            Assert.That(instruction.Length, Is.EqualTo(length));
            Assert.That(instruction.Kind, Is.EqualTo(InstructionKind.Other));
            Assert.That(instruction.OperandOffset, Is.EqualTo(operandOffset));
            Assert.That(IcedDecoding.Decode(code, 0x1000, is64Bit).Length, Is.EqualTo(length), "Iced's length");
        }
    }

    // Decodes a similar instruction first, so a decoder that always fails doesn't pass.
    private static void AssertOnlyFirstDecodes(byte[] accepted, byte[] refused, bool is64Bit, bool? refusedIs64Bit = null)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(InstructionDecoder.TryDecode(accepted, is64Bit, out _), Is.True);
            Assert.That(InstructionDecoder.TryDecode(refused, refusedIs64Bit ?? is64Bit, out _), Is.False);
        }
    }

    // Adds operand bytes after the opcode, enough for the longest instruction.
    private static byte[] Pad(byte[] code)
    {
        return [.. code, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x11];
    }

    // Puts segment prefixes in front of a nop.
    private static byte[] PadFront(int prefixes)
    {
        byte[] code = new byte[prefixes + 1];
        for (int i = 0; i < prefixes; i++)
        {
            code[i] = 0x2E;
        }

        code[prefixes] = 0x90;

        return code;
    }
}
