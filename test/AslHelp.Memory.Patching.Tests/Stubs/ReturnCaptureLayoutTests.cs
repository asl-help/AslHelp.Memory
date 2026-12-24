using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests.Stubs;

[TestFixture]
public class ReturnCaptureLayoutTests
{
    // A register is written whole, so there is room for all of it before the slots.
    [Test]
    public void Create_EachSizeAndBitness_ComputesSlotOffsets([Values] bool is64Bit)
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (int size in new[] { 0, 1, 4, 8 })
            {
                AssertLayout(ReturnValue.InRegister(size), is64Bit, slotsOffset: 16);
            }

            foreach (int size in new[] { 0, 4, 8, 16 })
            {
                AssertLayout(ReturnValue.InFloatRegister(size), is64Bit, slotsOffset: 24);
            }

            AssertLayout(ReturnValue.OnFloatStack(4), is64Bit, slotsOffset: 16);
            AssertLayout(ReturnValue.OnFloatStack(8), is64Bit, slotsOffset: 16);
        }
    }

    // An x86 process has 8 bytes for the value too, in 2 registers. The x87 stack only converts to a float or a double here.
    [Test]
    public void Create_SizeTheRegisterCantHave_ReturnsUnencodableReturnValueError([Values] bool is64Bit)
    {
        int pointerSize = is64Bit ? sizeof(ulong) : sizeof(uint);
        ReturnValue[] values =
        [
            ReturnValue.InRegister(-1),
            ReturnValue.InRegister(9),
            ReturnValue.InFloatRegister(-1),
            ReturnValue.InFloatRegister(17),
            ReturnValue.OnFloatStack(0),
            ReturnValue.OnFloatStack(3),
            ReturnValue.OnFloatStack(10)
        ];

        using (Assert.EnterMultipleScope())
        {
            foreach (var value in values)
            {
                var result = ReturnCaptureLayout.Create(value, is64Bit);

                Assert.That(result.IsErr, Is.True, $"{value}");
                if (result.TryUnwrapErr(out var error))
                {
                    Assert.That(error, Is.EqualTo(new UnencodableReturnValueError(value, pointerSize)));
                }
            }
        }
    }

    private static void AssertLayout(ReturnValue value, bool is64Bit, int slotsOffset)
    {
        int pointerSize = is64Bit ? sizeof(ulong) : sizeof(uint);
        var layout = ReturnCaptureLayout.Create(value, is64Bit).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(layout.Value, Is.SameAs(value));
            Assert.That(layout.PointerSize, Is.EqualTo(pointerSize), $"{value}");
            Assert.That(layout.SlotsOffset, Is.EqualTo(slotsOffset), $"{value}");
            Assert.That(layout.RecordSize, Is.EqualTo(slotsOffset + (64 * 16)), $"{value}");
        }
    }
}
