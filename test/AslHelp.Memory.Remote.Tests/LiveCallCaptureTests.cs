using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Errors;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using static AslHelp.Memory.Remote.Tests.CaptureTarget;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LiveCallCaptureTests
{
    // Keeps a call running for longer than a read of the record takes, so that some reads end before the next call.
    private const int Spins = 100_000;

    // An argument can be in a register, in an xmm register or on the stack. The second call replaces the first.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_AfterACall_ReadsItsArguments(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        using PatchSession session = new(child.Memory);
        var capture = session
            .CaptureCalls(
                function,
                CallArgument.InRegister(Register.Rcx, 4),
                CallArgument.InFloatRegister(1, 4),
                CallArgument.OnStack(1, 4))
            .Unwrap();

        CallWith(child, is32Bit, function, CreateRegisters(rcx: 7), [0, ToBits(1.5f)], [3, 4]);
        var first = capture.ReadCall().Unwrap();
        CallWith(child, is32Bit, function, CreateRegisters(rcx: 8), [0, ToBits(2.5f)], [5, 6]);
        var second = capture.ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first!.Number, Is.EqualTo(1));
            Assert.That(first.Read<int>(0), Is.EqualTo(7));
            Assert.That(first.Read<float>(1), Is.EqualTo(1.5f));
            Assert.That(first.Read<int>(2), Is.EqualTo(4));
            Assert.That(second!.Number, Is.EqualTo(2));
            Assert.That(second.Read<int>(0), Is.EqualTo(8));
            Assert.That(second.Read<float>(1), Is.EqualTo(2.5f));
            Assert.That(second.Read<int>(2), Is.EqualTo(6));
        }
    }

    // The arguments of 2 calls are never mixed, neither by 2 threads that call at the same moment nor by a read during a
    // call.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_CallsFromSeveralThreadsAtOnce_ReadsTheArgumentsOfOneCall(bool is32Bit)
    {
        const int Calls = 10_000;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteSlowFunction(child, [0xC3]);
        using PatchSession session = new(child.Memory);
        var capture = session
            .CaptureCalls(
                function,
                CallArgument.InRegister(Register.Rcx, 4),
                CallArgument.InFloatRegister(1, 4),
                CallArgument.OnStack(0, 4))
            .Unwrap();
        var counter = session.CountCalls(function).Unwrap();
        CodeThread[] threads =
        [
            .. Enumerable
                .Range(1, Threads)
                .Select(i => (ulong)i)
                .Select(i => CodeFunctions.WriteArgumentCaller(child, is32Bit, function, CreateRegisters(rcx: i), [0, i], [i], Calls))
                .ToArray()
                .Select(caller => CodeThread.Start(child.Process, caller))
        ];

        ulong lastNumber = 0;
        int captured = 0;
        bool hasEnded = SpinWait.SpinUntil(
            () =>
            {
                // Checks the count first, so that the last read comes after the last call.
                bool isLast = counter.ReadCount().Unwrap() == Calls * Threads;
                if (!capture.ReadCall().TryUnwrap(out var call, out var error))
                {
                    Assert.That(error, Is.TypeOf<CaptureInProgressError>());
                    return isLast;
                }

                if (call is not null)
                {
                    using (Assert.EnterMultipleScope())
                    {
                        Assert.That(call.Read<int>(0), Is.InRange(1, Threads));
                        Assert.That(call.Read<int>(1), Is.EqualTo(call.Read<int>(0)));
                        Assert.That(call.Read<int>(2), Is.EqualTo(call.Read<int>(0)));
                        Assert.That(call.Number, Is.InRange(Math.Max(lastNumber, 1), Calls * Threads));
                    }

                    captured += call.Number == lastNumber ? 0 : 1;
                    lastNumber = call.Number;
                }

                return isLast;
            },
            TimeSpan.FromSeconds(30));
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(hasEnded, Is.True);
            Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(captured, Is.GreaterThan(1));
            Assert.That(capture.ReadCall().Unwrap()!.Number, Is.EqualTo(lastNumber));
        }
    }

    // The code uses registers of its own, and the stack pointer moves while it runs. Neither shows in the values.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_EveryGeneralRegister_ReadsTheValueAtEntry(bool is32Bit)
    {
        int pointerSize = is32Bit ? sizeof(uint) : sizeof(ulong);
        ulong[] registers = [.. Enumerable.Range(1, 16).Select(i => 0x0101_0101_0101_0101 * (ulong)i)];
        CallArgument[] arguments =
        [
            .. Enumerable.Range(0, is32Bit ? 8 : 16).Select(i => CallArgument.InRegister((Register)i, pointerSize)),
            CallArgument.OnStack(1, pointerSize)
        ];

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureCalls(function, arguments).Unwrap();

        CallWith(child, is32Bit, function, registers, [], [0]);
        var call = capture.ReadCall().Unwrap();

        Assert.That(call, Is.Not.Null);

        ulong[] values = [.. Enumerable.Range(0, arguments.Length).Select(i => call!.ReadPointer(i).Value)];
        ulong[] expected =
        [
            .. registers.Take(arguments.Length - 1).Select(value => is32Bit ? unchecked((uint)value) : value),

            // The return address and 2 slots are between the stack pointer at the entry and the address in slot 1.
            values[(int)Register.Rsp] + (ulong)(3 * pointerSize)
        ];
        expected[(int)Register.Rsp] = values[(int)Register.Rsp];
        Assert.That(values, Is.EqualTo(expected));
    }

    // Without offsets, the register itself is copied. Each offset goes through 1 more pointer. The first pointer can be in any
    // of the 3 places.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_FollowWithZeroOneAndTwoOffsets_ReadsThroughThePointers(bool is32Bit)
    {
        const int OuterOffset = 0x18;
        const int Value = 0x1234;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        var inner = CodeFunctions.Write(child, BitConverter.GetBytes(Value));
        var outer = CodeFunctions.Write(child, [.. new byte[OuterOffset], .. BitConverter.GetBytes((inner + 8).Value)]);
        using PatchSession session = new(child.Memory);
        var capture = session
            .CaptureCalls(
                function,
                CallArgument.InRegister(Register.Rcx, 4).Follow(),
                CallArgument.InRegister(Register.Rcx, 4).Follow(OuterOffset),
                CallArgument.InRegister(Register.Rcx, 4).Follow(OuterOffset, -8),
                CallArgument.InFloatRegister(1, 4).Follow(OuterOffset, -8),
                CallArgument.OnStack(0, 4).Follow(OuterOffset, -8))
            .Unwrap();

        CallWith(child, is32Bit, function, CreateRegisters(rcx: outer.Value), [0, outer.Value], [outer.Value]);
        var call = capture.ReadCall().Unwrap();

        Assert.That(call, Is.Not.Null);
        int[] values = [.. Enumerable.Range(0, 5).Select(i => call!.Read<int>(i))];
        Assert.That(
            values,
            Is.EqualTo([unchecked((int)outer.Value), unchecked((int)(inner + 8).Value), Value, Value, Value]));
    }

    // An object often isn't there yet. The first pointer or the one it points to can be null, and the bytes of the call
    // before don't stay behind.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_NullPointerOnTheWay_ReadsZeros(bool is32Bit)
    {
        const int Size = 12;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        var inner = CodeFunctions.Write(child, [.. Enumerable.Repeat((byte)0xFF, 0x40)]);
        var outer = CodeFunctions.Write(child, BitConverter.GetBytes(inner.Value));
        var pointerToNull = CodeFunctions.Write(child, new byte[8]);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureCalls(function, CallArgument.InRegister(Register.Rcx, Size).Follow(0, 0x10)).Unwrap();

        foreach (var pointer in new[] { pointerToNull, default })
        {
            CallWith(child, is32Bit, function, CreateRegisters(rcx: outer.Value), [], []);
            var before = capture.ReadCall().Unwrap();
            CallWith(child, is32Bit, function, CreateRegisters(rcx: pointer.Value), [], []);
            var call = capture.ReadCall().Unwrap();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(before!.GetBytes(0).ToArray(), Is.EqualTo(Enumerable.Repeat((byte)0xFF, Size)));
                Assert.That(call!.GetBytes(0).ToArray(), Is.EqualTo(new byte[Size]));
            }
        }
    }

    // The result is null only before the first call. A call whose arguments are all 0 still has a result.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_NoCallYet_ReturnsNull(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureCalls(function, CallArgument.InRegister(Register.Rcx, 4)).Unwrap();

        var before = capture.ReadCall().Unwrap();
        CallWith(child, is32Bit, function, new ulong[16], [], []);
        var after = capture.ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Null);
            Assert.That(after, Is.Not.Null);
        }
    }

    // A function can take arguments in registers and read a flag that its caller set.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_RegistersAndFlagsSetBeforeTheCall_ReachTheFunction(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var (start, function, returnAddress) = CodeFunctions.WriteRegisterReader(child, is32Bit);
        using PatchSession session = new(child.Memory);

        var capture = session
            .CaptureCalls(
                function,
                CallArgument.InRegister(Register.Rax, 4),
                CallArgument.InRegister(Register.Rcx, 4),
                CallArgument.InRegister(Register.Rdx, 4),
                CallArgument.InRegister(Register.Rsp, 4).Follow(0))
            .Unwrap();
        using var thread = CodeThread.Start(child.Process, start);
        uint exitCode = thread.WaitForExit();
        var call = capture.ReadCall().Unwrap();

        Assert.That(call, Is.Not.Null);
        int[] values = [.. Enumerable.Range(0, 4).Select(i => call!.Read<int>(i))];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.RegisterReaderResult));
            Assert.That(values, Is.EqualTo([0xD701, 0x40_0000, 0x800_0000, unchecked((int)returnAddress.Value)]));
        }
    }

    // A struct passed by value takes as many slots as it needs.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_TwelveByteStackArgument_CopiesEveryByte(bool is32Bit)
    {
        byte[] expected = [.. Enumerable.Range(1, 12).Select(i => (byte)i)];
        ulong[] stack = is32Bit
            ? [.. Enumerable.Range(0, 3).Select(i => (ulong)BitConverter.ToUInt32(expected, i * sizeof(uint)))]
            : [BitConverter.ToUInt64(expected, 0), BitConverter.ToUInt32(expected, sizeof(ulong))];

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureCalls(function, CallArgument.OnStack(0, 12)).Unwrap();

        CallWith(child, is32Bit, function, new ulong[16], [], stack);
        var call = capture.ReadCall().Unwrap();

        Assert.That(call!.GetBytes(0).ToArray(), Is.EqualTo(expected));
    }

    // Each patch runs before the ones installed earlier and leaves the arguments to them as they were.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_TwiceAtOneEntryAndWithACounter_AllGetTheArguments(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteFunction(child);
        using PatchSession session = new(child.Memory);
        var first = session
            .CaptureCalls(function, CallArgument.InRegister(Register.Rcx, 4), CallArgument.OnStack(0, 4))
            .Unwrap();
        var counter = session.CountCalls(function).Unwrap();
        var second = session
            .CaptureCalls(function, CallArgument.OnStack(0, 4), CallArgument.InRegister(Register.Rcx, 4))
            .Unwrap();

        CallWith(child, is32Bit, function, CreateRegisters(rcx: 7), [], [9]);
        var firstCall = first.ReadCall().Unwrap();
        var secondCall = second.ReadCall().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstCall!.Read<int>(0), Is.EqualTo(7));
            Assert.That(firstCall.Read<int>(1), Is.EqualTo(9));
            Assert.That(secondCall!.Read<int>(0), Is.EqualTo(9));
            Assert.That(secondCall.Read<int>(1), Is.EqualTo(7));
            Assert.That(counter.ReadCount().Unwrap(), Is.EqualTo(1));
        }
    }

    // Threads can be anywhere in the code that copies the arguments when a session patches or restores the function.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureCalls_WhileThreadsCallTheFunction_LeavesTheThreadsRunning(bool is32Bit)
    {
        const int Sessions = 5;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteSlowFunction(child, CodeFunctions.Return(is32Bit));
        var stop = CodeFunctions.Write(child, [0]);

        // Has the address of the byte in rbx.
        var caller = CodeFunctions.WriteCallerUntil(child, is32Bit, function, stop);
        CodeThread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => CodeThread.Start(child.Process, caller))];

        for (int i = 0; i < Sessions; i++)
        {
            using PatchSession session = new(child.Memory);
            var capture = session
                .CaptureCalls(
                    function,
                    CallArgument.InRegister(Register.Rbx, is32Bit ? sizeof(uint) : sizeof(ulong)),
                    CallArgument.InRegister(Register.Rbx, 1).Follow(0))
                .Unwrap();
            CapturedCall? call = null;
            _ = SpinWait.SpinUntil(() => capture.ReadCall().TryUnwrap(out call) && call is not null, TimeSpan.FromSeconds(10));
            Assert.That(call, Is.Not.Null, $"The capture of session {i} has no call.");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(call!.ReadPointer(0), Is.EqualTo(stop));
                Assert.That(call.Read<byte>(1), Is.Zero);
            }
        }

        child.Memory.Write(stop, [1]).Unwrap();
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
    }

    private static ulong ToBits(float value)
    {
        return BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);
    }

    private static Address WriteSlowFunction(FixtureChild child, byte[] end)
    {
        return CodeFunctions.Write(
            child,
            [
                0x53,                                     // push rbx
                0xBB, .. BitConverter.GetBytes(Spins),    // mov ebx, Spins
                0xFF, 0xCB,                               // dec ebx
                0x75, 0xFC,                               // jnz to the dec
                0xB8, CodeFunctions.ReturnValue, 0, 0, 0, // mov eax, 42
                0x5B,                                     // pop rbx
                .. end
            ]);
    }
}
