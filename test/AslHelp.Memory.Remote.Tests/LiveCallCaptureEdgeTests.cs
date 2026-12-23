using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Errors;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;
using static AslHelp.Memory.Remote.Tests.CaptureTarget;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LiveCallCaptureEdgeTests
{
    // The registers from xmm8 on need a prefix with an extra bit, both for the value itself and for a pointer in them.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_EveryFloatRegister_ReadsTheValueAndWhatItPointsTo(bool is32Bit)
    {
        int count = is32Bit ? 8 : 16;
        int[] targets = [.. Enumerable.Range(100, count)];

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        var table = CodeFunctions.Write(child, [.. targets.SelectMany(BitConverter.GetBytes)]);
        ulong[] pointers = [.. Enumerable.Range(0, count).Select(i => (table + (i * sizeof(int))).Value)];
        using PatchSession session = new(child.Memory);
        CallArgument[] arguments =
        [
            .. Enumerable.Range(0, count).Select(i => CallArgument.InFloatRegister(i, sizeof(ulong))),
            .. Enumerable.Range(0, count).Select(i => CallArgument.InFloatRegister(i, sizeof(int)).Follow(0))
        ];
        var capture = session.CaptureCalls(function, arguments).Unwrap();

        CallWith(child, is32Bit, function, new ulong[16], pointers, []);
        var call = capture.ReadCall().Unwrap()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Enumerable.Range(0, count).Select(call.Read<ulong>), Is.EqualTo(pointers));
            Assert.That(Enumerable.Range(count, count).Select(call.Read<int>), Is.EqualTo(targets));
        }
    }

    // The code and the record are larger than the 64 KB of memory that small patches share.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_LargeCopy_ReadsEveryByte(bool is32Bit)
    {
        const int Size = 0x8000;

        byte[] expected = [.. Enumerable.Range(0, Size).Select(i => (byte)((i % 251) + 1))];
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        var block = child.Memory.Allocate(child.Tick, Size).Unwrap();
        child.Memory.Write(block, expected).Unwrap();
        using PatchSession session = new(child.Memory);
        var capture = session
            .CaptureCalls(function, CallArgument.InRegister(Register.Rcx, Size).Follow(0), CallArgument.OnStack(0, 4))
            .Unwrap();

        CallWith(child, is32Bit, function, CreateRegisters(rcx: block.Value), [], [7]);
        var call = capture.ReadCall().Unwrap()!;
        CallWith(child, is32Bit, function, CreateRegisters(rcx: 0), [], [8]);
        var callWithNull = capture.ReadCall().Unwrap()!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(call.GetBytes(0).SequenceEqual(expected), Is.True);
            Assert.That(call.Read<int>(1), Is.EqualTo(7));
            Assert.That(callWithNull.GetBytes(0).SequenceEqual(new byte[Size]), Is.True);
            Assert.That(callWithNull.Read<int>(1), Is.EqualTo(8));
        }
    }

    // The word has 64 bits in a 32-bit process too. A word of 32 bits is 0 again after 2^31 calls, as if there was no call.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_LowerHalfOfTheWordFull_CarriesIntoTheUpperHalf(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureCalls(function, CallArgument.InRegister(Register.Rcx, 4)).Unwrap();
        child.Memory.Write(FindRecord(child, function), BitConverter.GetBytes(0xFFFF_FFFEUL)).Unwrap();

        CallWith(child, is32Bit, function, CreateRegisters(rcx: 7), [], []);
        var first = capture.ReadCall().Unwrap();
        CallWith(child, is32Bit, function, CreateRegisters(rcx: 8), [], []);
        var second = capture.ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first?.Number, Is.EqualTo(0x8000_0000));
            Assert.That(first?.Read<int>(0), Is.EqualTo(7));
            Assert.That(second?.Number, Is.EqualTo(0x8000_0001));
            Assert.That(second?.Read<int>(0), Is.EqualTo(8));
        }
    }

    // A caller can use a capture only to find out that the function was called.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_NoArguments_ReturnsEachCall(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureCalls(function).Unwrap();

        var before = capture.ReadCall().Unwrap();
        CallWith(child, is32Bit, function, new ulong[16], [], []);
        var after = capture.ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Null);
            Assert.That(after?.Number, Is.EqualTo(1));
        }
    }

    // The memory after the bytes isn't mapped, so a copy that reads 1 byte too many crashes the child.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_PointerToTheEndOfMappedMemory_ReadsNothingAfterIt(bool is32Bit)
    {
        const int MaxSize = 17;

        // Allocates 1 page, because nothing else can use the rest of its 64 KB.
        const int PageSize = 0x1000;

        byte[] bytes = [.. Enumerable.Range(1, MaxSize).Select(i => (byte)i)];
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        var end = child.Memory.Allocate(child.Tick, PageSize).Unwrap() + PageSize;
        child.Memory.Write(end - MaxSize, bytes).Unwrap();
        Assert.That(child.Memory.Read(end, new byte[1]).IsErr, Is.True, "The memory after the page is mapped.");
        using PatchSession session = new(child.Memory);
        CallArgument[] arguments =
        [
            .. Enumerable.Range(1, MaxSize).Select(size => CallArgument.InRegister(Register.Rcx, size).Follow(-size))
        ];
        var capture = session.CaptureCalls(function, arguments).Unwrap();

        CallWith(child, is32Bit, function, CreateRegisters(rcx: end.Value), [], []);
        var call = capture.ReadCall().Unwrap()!;

        using (Assert.EnterMultipleScope())
        {
            for (int size = 1; size <= MaxSize; size++)
            {
                Assert.That(call.GetBytes(size - 1).ToArray(), Is.EqualTo(bytes.Skip(MaxSize - size)));
            }
        }
    }

    // The record looks as if another thread was in the middle of its copy. The call still gets every register and flag, and
    // it leaves the record as it was.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_WordClaimedByAnotherThread_GoesOnWithoutACopy(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var (start, function, _) = CodeFunctions.WriteRegisterReader(child, is32Bit);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureCalls(function, CallArgument.InRegister(Register.Rcx, 4)).Unwrap();
        var record = FindRecord(child, function);
        byte[] claimed = [3, 0, 0, 0, 0, 0, 0, 0, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA];
        child.Memory.Write(record, claimed).Unwrap();

        using var thread = CodeThread.Start(child.Process, start);
        uint exitCode = thread.WaitForExit();
        byte[] after = new byte[claimed.Length];
        child.Memory.Read(record, after).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.RegisterReaderResult));
            Assert.That(after, Is.EqualTo(claimed));
            Assert.That(capture.ReadCall().UnwrapErr(), Is.EqualTo(new CaptureInProgressError(record, 8)));
        }
    }

    // Only works for a capture of 1 register that is the first patch of its session. Its code is at the start of the 64 KB of
    // memory of the session, and its record, the word and 1 slot, at the end.
    private static Address FindRecord(FixtureChild child, Address function)
    {
        return CodeFunctions.ReadJumpTarget(child, function) + 0x1_0000 - (2 * sizeof(ulong));
    }
}
