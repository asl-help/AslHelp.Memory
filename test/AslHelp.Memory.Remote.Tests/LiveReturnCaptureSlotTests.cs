using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Stubs;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;
using static AslHelp.Memory.Patching.Stubs.ReturnCaptureLayout;
using static AslHelp.Memory.Remote.Tests.ReturnTarget;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LiveReturnCaptureSlotTests
{
    // The arguments of the function from WriteParkingFunction.
    private const int ReturnAtOnce = 0;
    private const int SkipTheReturn = 1;
    private const int WaitForTheStop = 2;

    // A call that started before the patch returns without the exit code, because its return address is still on the stack.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_CallRunsDuringTheInstall_IsNotCaptured(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var stop = CodeFunctions.Write(child, [0]);
        var started = stop + sizeof(int);
        var function = WriteParkingFunction(child, is32Bit, stop, started);
        using var thread = CodeThread.Start(child.Process, WriteCaller(child, is32Bit, function, WaitForTheStop));
        WaitForCount(child, started, 1);
        using PatchSession session = new(child.Memory);

        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        child.Memory.Write(stop, [1]).Unwrap();
        uint exitCode = thread.WaitForExit();
        var before = capture.ReadReturn().Unwrap();
        _ = Call(child, is32Bit, function, ReturnAtOnce);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(before, Is.Null);
            Assert.That(capture.ReadReturn().Unwrap()?.Number, Is.EqualTo(1));
        }
    }

    // Each call is deeper than there are slots, so every thread looks for a slot while the others take and free theirs. A
    // call would return to the wrong caller if another call had the same slot.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_DeepCallsFromSeveralThreads_ReturnToTheirCallersAndFreeEverySlot(bool is32Bit)
    {
        const int Calls = 500;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            0x51,                         // push rcx
            0xFF, 0xC9,                   // dec ecx
            0x7E, 0x05,                   // jle over the call
            0xE8, 0xF6, 0xFF, 0xFF, 0xFF, // call to the start
            0x58,                         // pop rax (the ecx of this call)
            0xC3                          // ret
        ];
        var function = CodeFunctions.Write(child, code);
        int[] depths = [.. Enumerable.Range(SlotCount + 1, Threads)];
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        CodeThread[] threads =
        [
            .. depths
                .Select(depth => CaptureTarget.CreateRegisters(rcx: (ulong)depth))
                .Select(registers => CodeFunctions.WriteArgumentCaller(child, is32Bit, function, registers, [], [], Calls))
                .ToArray()
                .Select(caller => CodeThread.Start(child.Process, caller))
        ];
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        ulong number = capture.ReadReturn().Unwrap()?.Number ?? 0;
        byte[] places = ReadPlaces(child, function);
        _ = Call(child, is32Bit, function, 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCodes, Is.EqualTo(depths));
            Assert.That(number, Is.InRange(1, depths.Sum() * Calls));
            Assert.That(places, Has.All.Zero, "A slot is still taken.");
            Assert.That(capture.ReadReturn().Unwrap()?.Number, Is.EqualTo(number + 1));
        }
    }

    // The call goes through the exit code of both captures, although the session is gone by then. A call after the dispose
    // only runs the original function.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_DisposeOfTwoCapturesWhileACallRuns_CallReturnsThroughBoth(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var stop = CodeFunctions.Write(child, [0]);
        var started = stop + sizeof(int);
        var function = WriteParkingFunction(child, is32Bit, stop, started);
        PatchSession session = new(child.Memory);
        var first = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        var arguments = session.CaptureCalls(function, CallArgument.InRegister(Register.Rcx, 4)).Unwrap();
        var last = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        using var thread = CodeThread.Start(child.Process, WriteCaller(child, is32Bit, function, WaitForTheStop));
        WaitForCount(child, started, 1);

        session.Dispose();
        child.Memory.Write(stop, [1]).Unwrap();
        uint exitCode = thread.WaitForExit();
        uint exitCodeAfterDispose = Call(child, is32Bit, function, ReturnAtOnce);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(exitCodeAfterDispose, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(first.ReadReturn().Unwrap()?.Number, Is.EqualTo(1));
            Assert.That(last.ReadReturn().Unwrap()?.Number, Is.EqualTo(1));
            Assert.That(arguments.ReadCall().Unwrap()?.Read<int>(0), Is.EqualTo(WaitForTheStop));
        }
    }

    // One call after the other frees its slot, so the slots don't run out. The x86 function removes its argument from the
    // stack.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_MoreCallsInARowThanSlots_CapturesEveryCall(bool is32Bit)
    {
        const int Calls = (3 * SlotCount) + 1;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        using var thread = CodeThread.Start(child.Process, CodeFunctions.WriteCaller(child, is32Bit, function, Calls));
        uint exitCode = thread.WaitForExit();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(capture.ReadReturn().Unwrap()?.Number, Is.EqualTo(Calls));
            Assert.That(ReadPlaces(child, function), Has.All.Zero, "A slot is still taken.");
        }
    }

    // A return value of 0 bytes is enough to count the returns.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_NoBytes_CountsTheReturns(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteArgumentReturner(child);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(0)).Unwrap();

        _ = Call(child, is32Bit, function, 42);
        var result = capture.ReadReturn().Unwrap();

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result!.Number, Is.EqualTo(1));
            Assert.That(result.Bytes.Length, Is.Zero);
        }
    }

    // The slots of skipped returns can't be reused for a call at a lower place on the stack, because those calls could still
    // be running. They can't be reused on the stack of a coroutine either, because its addresses are outside the stack of the
    // thread. The function runs as usual in both cases. The next call at a higher place is captured again.
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void CaptureReturns_SkippedReturnsAndThenACallElsewhere_ReturnsWithoutACapture(bool is32Bit, bool isOnOtherStack)
    {
        const int Distance = 0x800;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteParkingFunction(child, is32Bit, child.Tick, child.Tick);
        byte[] prefix = is32Bit ? [] : [0x48];
        byte[] call =
        [
            0x31, 0xC9,                                                      // xor ecx, ecx
            .. CodeFunctions.LoadRax(is32Bit, function),
            0xFF, 0xD0                                                       // call rax
        ];
        byte[] moveStack = isOnOtherStack
            ? [
                .. CodeFunctions.LoadRax(is32Bit, CodeFunctions.Write(child, [0]) + Distance),
                .. prefix, 0x89, 0xC4                                        // mov rsp, rax
            ]
            : [
                .. prefix, 0x81, 0xEC, .. BitConverter.GetBytes(Distance)    // sub rsp, Distance
            ];
        byte[] end =
        [
            .. prefix, 0x89, 0xE5,                                           // mov rbp, rsp
            .. moveStack,
            .. call,
            0x89, 0xC3,                                                      // mov ebx, eax
            .. prefix, 0x89, 0xEC,                                           // mov rsp, rbp
            .. call,
            0x01, 0xD8                                                       // add eax, ebx
        ];
        var caller = WriteSkippingCaller(child, is32Bit, function, SlotCount, end);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        using var thread = CodeThread.Start(child.Process, caller);
        uint exitCode = thread.WaitForExit();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(2 * CodeFunctions.ReturnValue));
            Assert.That(capture.ReadReturn().Unwrap()?.Number, Is.EqualTo(1));
        }
    }

    // A thread only reuses slots with a place on its own stack. The waiting calls of the other threads keep theirs and
    // return to their own callers.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_SkippedReturnsWhileOtherThreadsWait_LeavesTheirSlots(bool is32Bit)
    {
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var stop = CodeFunctions.Write(child, [0]);
        var started = stop + sizeof(int);
        var function = WriteParkingFunction(child, is32Bit, stop, started);
        byte[] end =
        [
            0x31, 0xC9,                                  // xor ecx, ecx
            .. CodeFunctions.LoadRax(is32Bit, function),
            0xFF, 0xD0                                   // call rax
        ];
        var skippingCaller = WriteSkippingCaller(child, is32Bit, function, 2 * SlotCount, end);
        var waitingCaller = WriteCaller(child, is32Bit, function, WaitForTheStop);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        CodeThread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => CodeThread.Start(child.Process, waitingCaller))];
        WaitForCount(child, started, Threads);

        using var skippingThread = CodeThread.Start(child.Process, skippingCaller);
        uint skippingExitCode = skippingThread.WaitForExit();
        var whileWaiting = capture.ReadReturn().Unwrap();
        child.Memory.Write(stop, [1]).Unwrap();
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        // A thread that returns while another one copies its value isn't captured.
        ulong? number = capture.ReadReturn().Unwrap()?.Number;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(skippingExitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(whileWaiting?.Number, Is.EqualTo(1));
            Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(number, Is.InRange(2, 1 + Threads));
        }
    }

    // Each capture finds the exit code of the other one instead of its own when the function jumps to its start, so it takes
    // a slot every time until there is none left.
    [TestCase(false, 3)]
    [TestCase(false, 4 * SlotCount)]
    [TestCase(true, 3)]
    [TestCase(true, 4 * SlotCount)]
    public void CaptureReturns_TailCallToItsOwnEntryWithTwoCaptures_ReturnsToTheCaller(bool is32Bit, int visits)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            0x89, 0xC8, // mov eax, ecx
            0xFF, 0xC9, // dec ecx
            0x90,       // nop
            0x7F, 0xF9, // jg to the start
            0xC3        // ret
        ];
        var function = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);
        var first = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        var last = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        uint firstExitCode = Call(child, is32Bit, function, visits);
        uint secondExitCode = Call(child, is32Bit, function, 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstExitCode, Is.EqualTo(1));
            Assert.That(secondExitCode, Is.EqualTo(1));
            Assert.That(first.ReadReturn().Unwrap()?.Read<int>(), Is.EqualTo(1));
            Assert.That(last.ReadReturn().Unwrap()?.Read<int>(), Is.EqualTo(1));
            Assert.That(ReadPlaces(child, function), Has.All.Zero, "A slot is still taken.");
        }
    }

    // A call that can't copy its value because of another thread frees its slot too, so the slots don't run out.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_WordClaimedForMoreCallsThanSlots_CapturesTheNextCall(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        var manyCalls = CodeFunctions.WriteCaller(child, is32Bit, function, 2 * SlotCount);
        var oneCall = CodeFunctions.WriteCaller(child, is32Bit, function, 1);
        var value = ReturnValue.InRegister(4);
        int recordSize = Create(value, !is32Bit).Unwrap().RecordSize;
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, value).Unwrap();
        var record = CodeFunctions.ReadPoolEnd(child, function) - recordSize;
        child.Memory.Write(record, [1]).Unwrap();

        using var claimedThread = CodeThread.Start(child.Process, manyCalls);
        uint claimedExitCode = claimedThread.WaitForExit();
        int claimedWord = CodeFunctions.ReadInt32(child, record);
        child.Memory.Write(record, [2]).Unwrap();
        using var thread = CodeThread.Start(child.Process, oneCall);
        uint exitCode = thread.WaitForExit();
        var result = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(claimedExitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(claimedWord, Is.EqualTo(1));
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(result?.Number, Is.EqualTo(2));
            Assert.That(result?.Read<int>(), Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // Reads the first half of each slot of the first capture in a session, which is 0 when the slot is free. The slots are
    // at the end of the memory of the session.
    private static byte[] ReadPlaces(FixtureChild child, Address function)
    {
        byte[] slots = new byte[SlotCount * SlotSize];
        child.Memory.Read(CodeFunctions.ReadPoolEnd(child, function) - slots.Length, slots).Unwrap();
        return [.. slots.Where((_, offset) => offset % SlotSize < sizeof(ulong))];
    }

    // Writes a function that returns at once, jumps to rdx instead of a return, or adds 1 to a number and waits until a byte
    // isn't 0 any more.
    private static Address WriteParkingFunction(FixtureChild child, bool is32Bit, Address stop, Address started)
    {
        const int SkipLength = 5;

        byte[] wait = EncodeWait(is32Bit, stop, started);
        byte[] code =
        [
            0x83, 0xF9, SkipTheReturn,                // cmp ecx, SkipTheReturn
            0x72, (byte)(SkipLength + wait.Length),   // jb to the mov
            0x75, 0x03,                               // jne to the wait
            0x59,                                     // pop rcx (removes the return address)
            0xFF, 0xE2,                               // jmp rdx
            .. wait,
            0xB8, CodeFunctions.ReturnValue, 0, 0, 0, // mov eax, 42
            0xC3                                      // ret
        ];
        return CodeFunctions.Write(child, code);
    }

    // Writes a function that calls the function from WriteParkingFunction a number of times without a return and then runs
    // more code, which can change rbx and rbp. That code has a higher stack pointer than the calls, so a call from there
    // proves that they have ended.
    private static Address WriteSkippingCaller(FixtureChild child, bool is32Bit, Address function, int calls, byte[] end)
    {
        const int Distance = 0x20;
        const int PopLength = 1;

        byte[] prefix = is32Bit ? [] : [0x48];
        byte[] call =
        [
            0xB9, SkipTheReturn, 0, 0, 0,              // mov ecx, SkipTheReturn
            .. CodeFunctions.LoadRax(is32Bit, function),
            0xFF, 0xD0                                 // call rax
        ];

        // The add changes the address of the pop to the one after the call.
        int addLength = prefix.Length + 3;
        byte callEnd = (byte)(PopLength + addLength + call.Length);
        byte[] loop =
        [
            0xE8, 0x00, 0x00, 0x00, 0x00,              // call to the pop
            0x5A,                                      // pop rdx
            .. prefix, 0x83, 0xC2, callEnd,            // add rdx, callEnd
            .. call,
            0xFF, 0xCB                                 // dec ebx
        ];
        byte[] code =
        [
            0x55,                                      // push rbp
            0x53,                                      // push rbx
            .. prefix, 0x83, 0xEC, Distance,           // sub rsp, Distance
            0xBB, .. BitConverter.GetBytes(calls),     // mov ebx, calls
            .. loop,
            0x75, unchecked((byte)-(loop.Length + 2)), // jnz to the call to the pop
            .. prefix, 0x83, 0xC4, Distance,           // add rsp, Distance
            .. end,
            0x5B,                                      // pop rbx
            0x5D,                                      // pop rbp
            .. CodeFunctions.Return(is32Bit)
        ];
        return CodeFunctions.Write(child, code);
    }
}
