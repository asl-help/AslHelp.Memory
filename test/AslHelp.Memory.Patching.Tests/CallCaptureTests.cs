using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Fakes;
using NUnit.Framework;
using System;
using System.Linq;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class CallCaptureTests
{
    private static readonly Address _record = new(0x1000);

    // A wrong index or a type larger than the argument never returns the bytes of another argument.
    [Test]
    public void GetBytes_IndexOrTypeThatDoesNotFit_Throws()
    {
        ScriptedMemory memory = new(_record, new byte[16], 2);
        var layout = CaptureLayout
            .Create([CallArgument.InRegister(Register.Rcx, 4), CallArgument.InRegister(Register.Rdx, 4)], is64Bit: true)
            .Unwrap();

        var call = new CallCapture(memory, _record, layout).ReadCall().Unwrap()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => call.GetBytes(-1).Length, Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => call.GetBytes(2).Length, Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => call.Read<long>(0), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => call.ReadPointer(0), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }

    // A size smaller than the register keeps the low-order bytes. The other bytes of the slot don't belong to the argument.
    [Test]
    public void GetBytes_RegisterArgumentSmallerThanTheRegister_CutsToSize()
    {
        ScriptedMemory memory = new(_record, [1, 2, 3, 4, 5, 6, 7, 8], 2);

        var call = Capture(memory, CallArgument.InRegister(Register.Rcx, 3)).ReadCall().Unwrap();

        Assert.That(call!.GetBytes(0).ToArray(), Is.EqualTo([1, 2, 3]));
    }

    // The processor writes the word and every pointer in little-endian order, whatever order the layout has for data.
    [Test]
    public void ReadCall_BigEndianLayout_ReadsLittleEndianValuesAndPointers()
    {
        byte[] record = [0x02, 0x02, 0, 0, 0, 0, 0, 0, 0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01];
        BufferMemory memory = new(_record, record, new MemoryLayout<ulong>(ByteOrder.BigEndian));

        var call = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall().Unwrap()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(call.Number, Is.EqualTo(0x101));
            Assert.That(call.Read<ulong>(0), Is.EqualTo(0x0102_0304_0506_0708));
            Assert.That(call.ReadPointer(0), Is.EqualTo(new Address(0x0102_0304_0506_0708)));
        }
    }

    // The error of the first or the second read of the word comes back as it is.
    [TestCase(false)]
    [TestCase(true)]
    public void ReadCall_FailedRead_ReturnsTheError(bool isSecondRead)
    {
        UnreadableError error = new(_record, sizeof(ulong));
        ScriptedMemory memory = isSecondRead ? new(_record, new byte[8], 2, error) : new(_record, new byte[8], error);

        var result = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall();

        Assert.That(result.UnwrapErr(), Is.EqualTo(error));
    }

    // A failed read or a new call that is still copying doesn't replace the last call.
    [Test]
    public void ReadCall_FailuresAfterACall_ReturnsTheNextCallAndNotTheOldOne()
    {
        UnreadableError error = new(_record, sizeof(ulong));
        ScriptedMemory memory = new(_record, new byte[8], 2, 2, error, 2, 4, error, 4, 4);
        var capture = Capture(memory, CallArgument.InRegister(Register.Rcx, 8));

        var first = capture.ReadCall().Unwrap();
        var firstFailure = capture.ReadCall();
        var same = capture.ReadCall().Unwrap();
        var secondFailure = capture.ReadCall();
        var next = capture.ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstFailure.UnwrapErr(), Is.EqualTo(error));
            Assert.That(same, Is.SameAs(first));
            Assert.That(secondFailure.UnwrapErr(), Is.EqualTo(error));
            Assert.That(next!.Number, Is.EqualTo(2));
        }
    }

    // The last try counts too.
    [Test]
    public void ReadCall_FreeOnTheLastTry_ReturnsTheCall()
    {
        ScriptedMemory memory = new(_record, new byte[8], 1, 1, 1, 1, 1, 1, 1, 2);

        var call = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall().Unwrap();

        Assert.That(call!.Number, Is.EqualTo(1));
    }

    // A caller that polls can compare the instances to find out if the function was called again.
    [Test]
    public void ReadCall_SameWordAsLastRead_ReturnsTheSameInstanceWithoutReadingTheValues()
    {
        ScriptedMemory memory = new(_record, new byte[8], 2, 2, 2, 4);
        var capture = Capture(memory, CallArgument.InRegister(Register.Rcx, 8));

        var first = capture.ReadCall().Unwrap();
        var second = capture.ReadCall().Unwrap();
        int readsBeforeTheNextCall = memory.ValueReads;
        var third = capture.ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second, Is.SameAs(first));
            Assert.That(readsBeforeTheNextCall, Is.EqualTo(1));
            Assert.That(third, Is.Not.SameAs(first));
            Assert.That(third!.Number, Is.EqualTo(2));
        }
    }

    // The word can be readable when the values after it aren't.
    [Test]
    public void ReadCall_UnreadableValues_ReturnsTheError()
    {
        BufferMemory memory = new(_record, [2, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4], MemoryLayouts.X64);

        var result = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall();

        Assert.That(result.UnwrapErr(), Is.EqualTo(new UnreadableError(_record + sizeof(ulong), sizeof(ulong))));
    }

    // The bytes could be half from one call and half from the next when the word changed while they were read.
    [Test]
    public void ReadCall_WordChangedBetweenTheReads_ReadsAgain()
    {
        ScriptedMemory memory = new(_record, new byte[8], 2, 4, 4);

        var call = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(call!.Number, Is.EqualTo(2));
            Assert.That(memory.ValueReads, Is.EqualTo(2));
        }
    }

    // Every try reads whole values, but each time from another call than the word before them.
    [Test]
    public void ReadCall_WordChangedOnEveryTry_ReturnsCaptureInProgressError()
    {
        Result<ulong>[] words = [.. Enumerable.Range(1, 16).Select(i => Result.Ok((ulong)i * 2))];
        ScriptedMemory memory = new(_record, new byte[8], words);

        var result = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(new CaptureInProgressError(_record, 8)));
            Assert.That(memory.ValueReads, Is.EqualTo(8));
        }
    }

    // A call with arguments that are all 0 is a call too.
    [Test]
    public void ReadCall_WordEvenAndValuesZero_ReturnsACall()
    {
        ScriptedMemory memory = new(_record, new byte[8], 2);

        var call = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(call!.Number, Is.EqualTo(1));
            Assert.That(call.Read<ulong>(0), Is.Zero);
        }
    }

    // An odd word means that a call is writing the values. The read gives up after 8 tries instead of waiting forever.
    [Test]
    public void ReadCall_WordOddOnEveryRead_ReturnsCaptureInProgressError()
    {
        ScriptedMemory memory = new(_record, new byte[8], 3);

        var result = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(new CaptureInProgressError(_record, 8)));
            Assert.That(memory.WordReads, Is.EqualTo(8));
            Assert.That(memory.ValueReads, Is.Zero);
        }
    }

    // The record starts out as zeros, which no call has written.
    [Test]
    public void ReadCall_WordZero_ReturnsNull()
    {
        ScriptedMemory memory = new(_record, new byte[8], 0);

        var call = Capture(memory, CallArgument.InRegister(Register.Rcx, 8)).ReadCall().Unwrap();

        Assert.That(call, Is.Null);
    }

    private static CallCapture Capture(IMemoryBytes memory, CallArgument argument)
    {
        return new(memory, _record, CaptureLayout.Create([argument], is64Bit: true).Unwrap());
    }
}
