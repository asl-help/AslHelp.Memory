using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests.Stubs;

[TestFixture]
public class CaptureLayoutTests
{
    // A register is written whole, so its slot has room for all of it. Every slot starts at a multiple of 8. The zeros are
    // as long as the longest copy through a pointer.
    [TestCase(false)]
    [TestCase(true)]
    public void Create_Arguments_ComputesSlotOffsetsAndRecordSize(bool is64Bit)
    {
        CallArgument[] arguments =
        [
            CallArgument.InRegister(Register.Rcx, 1),
            CallArgument.InFloatRegister(1, 4),
            CallArgument.OnStack(0, 12),
            CallArgument.InRegister(Register.Rdx, 20).Follow(0x18),
            CallArgument.InRegister(Register.Rax, 4)
        ];

        var layout = CaptureLayout.Create(arguments, is64Bit).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(layout.SlotOffsets, Is.EqualTo([8, 16, 32, 48, 72]));
            Assert.That(layout.ZeroPadOffset, Is.EqualTo(80));
            Assert.That(layout.RecordSize, Is.EqualTo(80 + 24));
        }
    }

    // An argument can fill its register, up to the last register of each kind. A copy through a pointer can be larger than
    // the register.
    [TestCase(false, Register.Rdi, 4, 7)]
    [TestCase(true, Register.R15, 8, 15)]
    public void Create_LastRegistersAtTheirFullSize_ReturnsTheLayout(bool is64Bit, Register register, int size, int floatRegister)
    {
        CallArgument[] arguments =
        [
            CallArgument.InRegister(register, size),
            CallArgument.InFloatRegister(floatRegister, 16),
            CallArgument.InRegister(register, 100).Follow(0),
            CallArgument.InFloatRegister(floatRegister, 100).Follow(0)
        ];

        var result = CaptureLayout.Create(arguments, is64Bit);

        Assert.That(result.IsOk, Is.True);
    }

    // A 32-bit process has 8 registers of each kind. An argument can't be larger than its register, and Follow without
    // offsets still copies the register.
    [Test]
    public void Create_RegisterTheProcessCantHave_ReturnsUnencodableArgumentError()
    {
        using (Assert.EnterMultipleScope())
        {
            AssertUnencodable(CallArgument.InRegister(Register.R8, 4), is64Bit: false);
            AssertUnencodable(CallArgument.InRegister(Register.R8, 4).Follow(0), is64Bit: false);
            AssertUnencodable(CallArgument.InFloatRegister(8, 4), is64Bit: false);
            AssertUnencodable(CallArgument.InRegister(Register.Rcx, 5), is64Bit: false);
            AssertUnencodable(CallArgument.InRegister(Register.Rcx, 9), is64Bit: true);
            AssertUnencodable(CallArgument.InRegister(Register.Rcx, 9).Follow(), is64Bit: true);
            AssertUnencodable(CallArgument.InFloatRegister(0, 17), is64Bit: true);
            Assert.That(CaptureLayout.Create([CallArgument.InRegister(Register.R8, 8)], is64Bit: true).IsOk, Is.True);
        }
    }

    // The record only has zeros when a pointer is followed. They are at least as long as a pointer, because the code can read
    // the next pointer from them.
    [Test]
    public void Create_SmallCopies_KeepsZerosForAPointerOnlyWhenOneIsFollowed()
    {
        var argument = CallArgument.InRegister(Register.Rcx, 4);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(CaptureLayout.Create([argument], is64Bit: true).Unwrap().RecordSize, Is.EqualTo(16));
            Assert.That(CaptureLayout.Create([argument.Follow(0)], is64Bit: true).Unwrap().RecordSize, Is.EqualTo(24));
        }
    }

    private static void AssertUnencodable(CallArgument argument, bool is64Bit)
    {
        var result = CaptureLayout.Create([argument], is64Bit);

        Assert.That(result.IsErr, Is.True, $"{argument}");
        if (result.TryUnwrapErr(out var error))
        {
            Assert.That(error, Is.EqualTo(new UnencodableArgumentError(argument, is64Bit ? sizeof(ulong) : sizeof(uint))));
        }
    }
}
