using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Fakes;
using NUnit.Framework;
using System;
using System.Linq;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class ReturnCaptureTests
{
    private static readonly Address _record = new(0x1000);

    // The whole register is in the record. The bytes after the size don't belong to the return value.
    [Test]
    public void Bytes_ValueSmallerThanTheRegister_CutsToSize()
    {
        ScriptedMemory memory = new(_record, [1, 2, 3, 4, 5, 6, 7, 8], 2);

        var result = Capture(memory, ReturnValue.InRegister(3)).ReadReturn().Unwrap();

        Assert.That(result?.Bytes.ToArray(), Is.EqualTo([1, 2, 3]));
    }

    // A type larger than the return value never reads the bytes after it.
    [Test]
    public void Read_TypeThatDoesNotFit_Throws()
    {
        ScriptedMemory memory = new(_record, new byte[8], 2);

        var result = Capture(memory, ReturnValue.InRegister(4)).ReadReturn().Unwrap();

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => result!.Read<int>(), Throws.Nothing);
            Assert.That(() => result!.Read<long>(), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => result!.ReadPointer(), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }

    // The processor writes the word and every pointer in little-endian order, whatever order the layout has for data.
    [Test]
    public void ReadReturn_BigEndianLayout_ReadsLittleEndianValuesAndPointers()
    {
        byte[] record = [0x02, 0x02, 0, 0, 0, 0, 0, 0, 0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01];
        BufferMemory memory = new(_record, record, new MemoryLayout<ulong>(ByteOrder.BigEndian));

        var result = Capture(memory, ReturnValue.InRegister(8)).ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result?.Number, Is.EqualTo(0x101));
            Assert.That(result?.Read<ulong>(), Is.EqualTo(0x0102_0304_0506_0708));
            Assert.That(result?.ReadPointer(), Is.EqualTo(new Address(0x0102_0304_0506_0708)));
        }
    }

    // The error of the first or the second read of the word comes back as it is.
    [TestCase(false)]
    [TestCase(true)]
    public void ReadReturn_FailedRead_ReturnsTheError(bool isSecondRead)
    {
        UnreadableError error = new(_record, sizeof(ulong));
        ScriptedMemory memory = isSecondRead ? new(_record, new byte[8], 2, error) : new(_record, new byte[8], error);

        var result = Capture(memory, ReturnValue.InRegister(8)).ReadReturn();

        Assert.That(result.UnwrapErr(), Is.EqualTo(error));
    }

    // A caller that polls can compare the instances to find out if the function returned again.
    [Test]
    public void ReadReturn_SameWordAsLastRead_ReturnsTheSameInstanceWithoutReadingTheValue()
    {
        ScriptedMemory memory = new(_record, new byte[8], 2, 2, 2, 4);
        var capture = Capture(memory, ReturnValue.InRegister(8));

        var first = capture.ReadReturn().Unwrap();
        var second = capture.ReadReturn().Unwrap();
        int readsBeforeTheNextReturn = memory.ValueReads;
        var third = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first?.Number, Is.EqualTo(1));
            Assert.That(second, Is.SameAs(first));
            Assert.That(readsBeforeTheNextReturn, Is.EqualTo(1));
            Assert.That(third?.Number, Is.EqualTo(2));
        }
    }

    // An x86 process has 4-byte pointers in the same register.
    [Test]
    public void ReadReturn_X86Pointer_Reads4Bytes()
    {
        ScriptedMemory memory = new(_record, [0xFF, 0xFF, 0xFF, 0xFF, 1, 1, 1, 1], 2);
        var layout = ReturnCaptureLayout.Create(ReturnValue.InRegister(4), is64Bit: false).Unwrap();

        var result = new ReturnCapture(memory, _record, layout).ReadReturn().Unwrap();

        Assert.That(result?.ReadPointer(), Is.EqualTo(new Address(0xFFFF_FFFF)));
    }

    // The value could be half from one return and half from the next when the word changed while it was read.
    [Test]
    public void ReadReturn_WordChangedBetweenTheReads_ReadsAgain()
    {
        ScriptedMemory memory = new(_record, new byte[8], 2, 4, 4);

        var result = Capture(memory, ReturnValue.InRegister(8)).ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result?.Number, Is.EqualTo(2));
            Assert.That(memory.ValueReads, Is.EqualTo(2));
        }
    }

    // Every try reads a whole value, but each time from another return than the word before it.
    [Test]
    public void ReadReturn_WordChangedOnEveryTry_ReturnsCaptureInProgressError()
    {
        Result<ulong>[] words = [.. Enumerable.Range(1, 16).Select(i => Result.Ok((ulong)i * 2))];
        ScriptedMemory memory = new(_record, new byte[8], words);

        var result = Capture(memory, ReturnValue.InRegister(8)).ReadReturn();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsErr, Is.True);
            Assert.That(memory.ValueReads, Is.EqualTo(8));
        }

        Assert.That(result.UnwrapErr(), Is.EqualTo(new CaptureInProgressError(_record, 8)));
    }

    // An odd word means that a call is writing the value. The read gives up after 8 tries instead of waiting forever.
    [Test]
    public void ReadReturn_WordOddOnEveryRead_ReturnsCaptureInProgressError()
    {
        ScriptedMemory memory = new(_record, new byte[8], 3);

        var result = Capture(memory, ReturnValue.InRegister(8)).ReadReturn();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.WordReads, Is.EqualTo(8));
            Assert.That(memory.ValueReads, Is.Zero);
        }

        Assert.That(result.UnwrapErr(), Is.EqualTo(new CaptureInProgressError(_record, 8)));
    }

    // The record starts out as zeros. A function that returned 0 has changed the word.
    [Test]
    public void ReadReturn_WordZero_ReturnsNullUntilAReturn()
    {
        ScriptedMemory memory = new(_record, new byte[8], 0, 2);
        var capture = Capture(memory, ReturnValue.InRegister(8));

        var before = capture.ReadReturn().Unwrap();
        var after = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Null);
            Assert.That(after?.Number, Is.EqualTo(1));
            Assert.That(after?.Read<ulong>(), Is.Zero);
        }
    }

    private static ReturnCapture Capture(IMemoryBytes memory, ReturnValue value)
    {
        return new(memory, _record, ReturnCaptureLayout.Create(value, is64Bit: true).Unwrap());
    }
}
