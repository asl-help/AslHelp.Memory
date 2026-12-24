using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Bodies;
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
public class LiveReturnCaptureEdgeTests
{
    // The call returns into the memory of the patch, which can be long after the session is gone.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_DisposeWhileACallRuns_CallReturnsAndPoolStays(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var stop = CodeFunctions.Write(child, [0]);
        var started = stop + sizeof(int);
        var function = WriteCountingWaiter(child, is32Bit, stop, started);
        byte[] original = ReadEntry(child, function);
        PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        using var thread = CodeThread.Start(child.Process, WriteCaller(child, is32Bit, function, 0));
        WaitForCount(child, started, 1);

        session.Dispose();
        byte[] restored = ReadEntry(child, function);
        child.Memory.Write(stop, [1]).Unwrap();
        uint exitCode = thread.WaitForExit();
        var result = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(restored, Is.EqualTo(original));
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(result?.Read<int>(), Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // The function runs as usual when there is no slot for its return address. The bytes after the slots belong to another
    // patch. Each slot is free again after its call.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_MoreCallsAtOnceThanSlots_AllReturnAndNothingIsWrittenPastTheSlots(bool is32Bit)
    {
        const int NeighborSize = 64;
        const int Threads = 4;
        const int Depth = (SlotCount / Threads) + 2;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var stop = CodeFunctions.Write(child, [0]);
        var started = stop + sizeof(int);
        var function = WriteCountingWaiter(child, is32Bit, stop, started);
        using PatchSession session = new(child.Memory);
        var neighbor = session.Install(WriteArgumentReturner(child), new SizedBody(NeighborSize, 0x90)).Unwrap().Record;
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        var caller = WriteCaller(child, is32Bit, function, Depth - 1);
        CodeThread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => CodeThread.Start(child.Process, caller))];
        WaitForCount(child, started, Threads);

        byte[] neighborBytes = new byte[NeighborSize];
        child.Memory.Read(neighbor, neighborBytes).Unwrap();
        child.Memory.Write(stop, [1]).Unwrap();
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        ulong number = capture.ReadReturn().Unwrap()?.Number ?? 0;
        _ = Call(child, is32Bit, function, 0);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(neighborBytes, Has.All.Zero);
            Assert.That(number, Is.InRange(1, SlotCount));
            Assert.That(capture.ReadReturn().Unwrap()?.Number, Is.EqualTo(number + 1));
        }
    }

    // The slot stays taken when an exception or a longjmp skips the return. A later call takes such a slot when the stack
    // pointer is the same as in the skipped call or higher.
    [TestCase(false, 0)]
    [TestCase(false, 16)]
    [TestCase(true, 0)]
    [TestCase(true, 16)]
    public void CaptureReturns_ReturnsSkippedByALongJump_ReusesTheirSlots(bool is32Bit, int distance)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            0x85, 0xC9,                               // test ecx, ecx
            0x74, 0x03,                               // jz to the mov
            0x59,                                     // pop rcx (removes the return address)
            0xFF, 0xE2,                               // jmp rdx
            0xB8, CodeFunctions.ReturnValue, 0, 0, 0, // mov eax, 42
            0xC3                                      // ret
        ];
        var function = CodeFunctions.Write(child, code);
        var caller = WriteSkippingCaller(child, is32Bit, function, SlotCount + 2, distance);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        using var thread = CodeThread.Start(child.Process, caller);
        uint exitCode = thread.WaitForExit();
        var result = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(result?.Number, Is.EqualTo(1));
            Assert.That(result?.Read<int>(), Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // Both functions run on 1 place of the stack and take a slot on every visit. The slots can't be reused after they run
    // out, because all of those calls still have to return.
    [TestCase(false, 2)]
    [TestCase(false, 4 * SlotCount)]
    [TestCase(true, 2)]
    [TestCase(true, 4 * SlotCount)]
    public void CaptureReturns_TailCallToAnotherCapturedFunction_CapturesBoth(bool is32Bit, int visits)
    {
        const int SecondOffset = 32;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code = new byte[2 * SecondOffset];
        EncodeTailCall(SecondOffset).CopyTo(code, 0);
        EncodeTailCall(-SecondOffset).CopyTo(code, SecondOffset);
        var first = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);
        var firstCapture = session.CaptureReturns(first, ReturnValue.InRegister(4)).Unwrap();
        var secondCapture = session.CaptureReturns(first + SecondOffset, ReturnValue.InRegister(4)).Unwrap();

        uint exitCode = Call(child, is32Bit, first, visits);
        var firstReturn = firstCapture.ReadReturn().Unwrap();
        var secondReturn = secondCapture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(firstReturn?.Number, Is.EqualTo(Math.Min(visits / 2, SlotCount)));
            Assert.That(firstReturn?.Read<int>(), Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(secondReturn?.Number, Is.EqualTo(Math.Min(visits / 2, SlotCount)));
            Assert.That(secondReturn?.Read<int>(), Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // The return address already goes to the exit code when the function jumps to its own start. The function returns once
    // and needs 1 slot.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_TailCallToItsOwnEntry_ReturnsOnce(bool is32Bit)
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
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        uint exitCode = Call(child, is32Bit, function, 3);
        var result = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(1));
            Assert.That(result?.Number, Is.EqualTo(1));
            Assert.That(result?.Read<int>(), Is.EqualTo(1));
        }
    }

    // The record looks as if another thread was in the middle of its copy. The call returns without waiting, leaves the value
    // as it was and still frees its slot.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_WordClaimedByAnotherThread_ReturnsWithoutAStore(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteArgumentReturner(child);
        var value = ReturnValue.InRegister(4);
        var layout = Create(value, !is32Bit).Unwrap();
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, value).Unwrap();

        // Is at the end of the memory of the session, because it belongs to the first patch.
        var record = CodeFunctions.ReadPoolEnd(child, function) - layout.RecordSize;
        byte[] claimed = [3, 0, 0, 0, 0, 0, 0, 0, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA];
        child.Memory.Write(record, claimed).Unwrap();

        uint exitCode = Call(child, is32Bit, function, 42);
        byte[] after = new byte[layout.RecordSize];
        child.Memory.Read(record, after).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(42));
            Assert.That(after.Take(layout.SlotsOffset), Is.EqualTo(claimed));
            Assert.That(BitConverter.ToUInt64(after, layout.SlotsOffset), Is.Zero, "The slot is still taken.");
            Assert.That(BitConverter.ToUInt64(after, layout.SlotsOffset + sizeof(ulong)), Is.Not.Zero, "The call took no slot.");
            Assert.That(capture.ReadReturn().UnwrapErr(), Is.EqualTo(new CaptureInProgressError(record, 8)));
        }
    }

    // Encodes a function that jumps over a distance from its own start until ecx is counted down to 0.
    private static byte[] EncodeTailCall(int distance)
    {
        const int JumpEnd = 8;

        return
        [
            0xFF, 0xC9,                                               // dec ecx
            0x0F, 0x8F, .. BitConverter.GetBytes(distance - JumpEnd), // jg over the distance
            0xB8, CodeFunctions.ReturnValue, 0, 0, 0,                 // mov eax, 42
            0xC3                                                      // ret
        ];
    }

    private static byte[] ReadEntry(FixtureChild child, Address function)
    {
        byte[] entry = new byte[16];
        child.Memory.Read(function, entry).Unwrap();
        return entry;
    }

    // Writes a function that calls itself ecx times. The last of these calls adds 1 to a number and waits until a byte
    // isn't 0 any more.
    private static Address WriteCountingWaiter(FixtureChild child, bool is32Bit, Address stop, Address started)
    {
        byte[] code =
        [
            0x85, 0xC9,                               // test ecx, ecx
            0x74, 0x08,                               // jz over the ret
            0xFF, 0xC9,                               // dec ecx
            0xE8, 0xF5, 0xFF, 0xFF, 0xFF,             // call to the start
            0xC3,                                     // ret
            .. EncodeWait(is32Bit, stop, started),
            0xB8, CodeFunctions.ReturnValue, 0, 0, 0, // mov eax, 42
            0xC3                                      // ret
        ];
        return CodeFunctions.Write(child, code);
    }

    // Writes a function that calls a second function in a loop. The second function gets the number of calls that are left in
    // ecx and an address in rdx, which it can jump to instead of a return. The stack pointer is higher by the distance in
    // each call.
    private static Address WriteSkippingCaller(FixtureChild child, bool is32Bit, Address function, int calls, int distance)
    {
        byte[] prefix = is32Bit ? [] : [0x48];
        byte[] call =
        [
            0x8D, 0x4B, 0xFF, // lea ecx, [rbx-1]
            .. CodeFunctions.LoadRax(is32Bit, function),
            0xFF, 0xD0        // call rax
        ];

        // The add changes the address of the pop to the one after the call.
        const int PopLength = 1;
        int addLength = prefix.Length + 3;
        byte callEnd = (byte)(PopLength + addLength + call.Length);
        byte[] loop =
        [
            0x69, 0xC3, .. BitConverter.GetBytes(distance), // imul eax, ebx, distance
            .. prefix, 0x29, 0xC4,                          // sub rsp, rax
            0xE8, 0x00, 0x00, 0x00, 0x00,                   // call to the pop
            0x5A,                                           // pop rdx
            .. prefix, 0x83, 0xC2, callEnd,                 // add rdx, callEnd
            .. call,
            .. prefix, 0x89, 0xEC,                          // mov rsp, rbp
            0xFF, 0xCB                                      // dec ebx
        ];
        byte[] code =
        [
            0x55,                                           // push rbp
            0x53,                                           // push rbx
            .. prefix, 0x89, 0xE5,                          // mov rbp, rsp
            0xBB, .. BitConverter.GetBytes(calls),          // mov ebx, calls
            .. loop,
            0x75, unchecked((byte)-(loop.Length + 2)),      // jnz to the imul
            0x5B,                                           // pop rbx
            0x5D,                                           // pop rbp
            .. CodeFunctions.Return(is32Bit)
        ];
        return CodeFunctions.Write(child, code);
    }
}
