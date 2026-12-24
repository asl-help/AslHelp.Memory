using AslHelp.Logging;
using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Tests.Bodies;
using AslHelp.Memory.Patching.Tests.Fakes;
using NUnit.Framework;
using System.Collections.Generic;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class PatchSessionDisposeTests
{
    // Every entry is restored under 1 suspension. The memory is only released after that, once no jump goes to it.
    [Test]
    public void Dispose_TwoPatches_RestoresBothUnderOneSuspensionAndReleasesThePools()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        _ = session.Install(OutOfReachEntry, new CountBody()).Unwrap();
        memory.Calls.Clear();

        session.Dispose();

        string[] expected =
        [
            "suspend",
            $"write 5 at {OutOfReachEntry}",
            $"write 5 at {Entry}",
            "resume",
            $"release at {memory.Allocated[1]}",
            $"release at {memory.Allocated[0]}"
        ];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Calls, Is.EqualTo(expected));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Read(OutOfReachEntry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EquivalentTo(memory.Allocated));
        }
    }

    // The first Dispose restored and released everything already.
    [Test]
    public void Dispose_Twice_RestoresAndReleasesOnce()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        session.Dispose();
        int calls = memory.Calls.Count;

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Calls, Has.Count.EqualTo(calls));
            Assert.That(memory.Released, Has.Count.EqualTo(1));
        }
    }

    // A session that never patched anything doesn't suspend the process.
    [Test]
    public void Dispose_WithoutAnInstall_DoesNothing()
    {
        var memory = CreateMemory();

        new PatchSession(memory).Dispose();

        Assert.That(memory.Calls, Is.Empty);
    }

    // Another tool that patched the function after the session has to find its own jump there, and its copy of the
    // entry can go to the stub.
    [Test]
    public void Dispose_EntryChangedBySomethingElse_LeavesTheEntryAndItsPool()
    {
        var memory = CreateMemory();
        RecordingSink sink = new();
        using Logger logger = new();
        logger.AddSink(sink);
        PatchSession session = new(memory, logger);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        byte[] otherJump = [0xE9, 1, 2, 3, 4];
        _ = memory.Write(Entry, otherJump);

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, 5), Is.EqualTo(otherJump));
            Assert.That(memory.Released, Is.Empty);
            Assert.That(
                sink.Messages,
                Is.EqualTo([$"entry changed by something else: {Entry}", $"pool stays allocated: {memory.Allocated[0]}"]));
        }
    }

    // The original bytes are back already, so there is nothing to write and nothing that goes to the pool.
    [Test]
    public void Dispose_EntryAlreadyRestored_ReleasesThePool()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        _ = memory.Write(Entry, FunctionCode);
        memory.Calls.Clear();

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Calls, Is.EqualTo(["suspend", "resume", $"release at {memory.Allocated[0]}"]));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // A running thread could execute half of the restored bytes, so everything stays until another Dispose can suspend
    // the threads.
    [Test]
    public void Dispose_SuspensionFails_KeepsEverythingForTheNextDispose()
    {
        var memory = CreateMemory();
        RecordingSink sink = new();
        using Logger logger = new();
        logger.AddSink(sink);
        PatchSession session = new(memory, logger);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        memory.Calls.Clear();
        memory.SuspendError = new ThreadNotSuspendedError(7);

        session.Dispose();
        int callsBefore = memory.Calls.Count;
        int releasedBefore = memory.Released.Count;
        memory.SuspendError = null;
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(callsBefore, Is.Zero);
            Assert.That(releasedBefore, Is.Zero);
            Assert.That(sink.Messages, Is.EqualTo([$"threads not suspended: {new ThreadNotSuspendedError(7).Message}"]));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // The jump still goes to the pool after a failed write, so the pool stays until another Dispose can restore the
    // entry.
    [Test]
    public void Dispose_RestoreFails_KeepsTheEntryAndItsPoolForTheNextDispose()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        _ = session.Install(OutOfReachEntry, new CountBody()).Unwrap();
        memory.RefusesWrite = address => address == Entry;

        session.Dispose();
        Address[] releasedBefore = [.. memory.Released];
        memory.RefusesWrite = _ => false;
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(releasedBefore, Is.EqualTo([memory.Allocated[1]]));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo([memory.Allocated[1], memory.Allocated[0]]));
        }
    }

    // A thread that stands in released memory crashes the process.
    [Test]
    public void Dispose_ThreadInAPool_ReleasesOnlyTheOtherPool()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        _ = session.Install(OutOfReachEntry, new CountBody()).Unwrap();
        memory.Threads.InstructionPointers.Add(memory.Allocated[0] + 8);

        session.Dispose();

        Assert.That(memory.Released, Is.EqualTo([memory.Allocated[1]]));
    }

    // The return address of a copied call is on a stack while no thread stands in the pool.
    [Test]
    public void Dispose_StubWithACall_KeepsThePool()
    {
        var memory = CreateMemoryWithACall();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, 5), Is.EqualTo([0x53, 0xE8, 0, 0, 0]));
            Assert.That(memory.Released, Is.Empty);
        }
    }

    // The return address of a call in the body is on a stack the same way. A byte that can't be decoded could be part of
    // a call.
    [TestCase(new byte[] { 0xFF, 0xD0 })] // call rax
    [TestCase(new byte[] { 0x90, 0x06 })] // nop, then an instruction that 64-bit code doesn't have
    public void Dispose_BodyThatCanCall_KeepsThePool(byte[] code)
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new SizedBody(0, code)).Unwrap();

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.Empty);
        }
    }

    // A call that still runs returns to the exit code in the pool.
    [Test]
    public void Dispose_ReturnCapture_KeepsThePool()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.CaptureReturns(Entry, ReturnValue.InRegister(4)).Unwrap();

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.Empty);
        }
    }

    // No thread ran the call in the copy, because the jump was never there.
    [Test]
    public void Dispose_StubWithACallWhoseJumpWriteFailed_ReleasesThePool()
    {
        var memory = CreateMemoryWithACall();
        int entryWrites = 0;
        memory.RefusesWrite = address => address == Entry && ++entryWrites == 1;
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).UnwrapErr();

        session.Dispose();

        Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
    }

    // Some threads can be in the copy already when the move of another one fails, and they run the call in it.
    [Test]
    public void Dispose_StubWithACallWhoseMoveFailed_KeepsThePool()
    {
        var memory = CreateMemoryWithACall();
        memory.Threads.MoveError = new ThreadNotSuspendedError(7);
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).UnwrapErr();

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, 6), Is.EqualTo([0x53, 0xE8, 0, 0, 0, 0]));
            Assert.That(memory.Released, Is.Empty);
        }
    }

    // The jump can be at the entry even when its write failed, so a thread can run the call before Dispose restores the
    // entry.
    [Test]
    public void Dispose_StubWithACallWhoseRestoreFailed_KeepsThePool()
    {
        var memory = CreateMemoryWithACall();
        memory.RefusesWrite = address => address == Entry;
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).UnwrapErr();
        memory.RefusesWrite = _ => false;

        session.Dispose();

        Assert.That(memory.Released, Is.Empty);
    }

    // A thread that can't be found could stand in the pool, so the pool stays until another Dispose can look again.
    [Test]
    public void Dispose_FindingThreadsFails_KeepsThePoolForTheNextDispose()
    {
        var memory = CreateMemory();
        RecordingSink sink = new();
        using Logger logger = new();
        logger.AddSink(sink);
        PatchSession session = new(memory, logger);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        memory.Threads.FindError = new ThreadNotSuspendedError(7);

        session.Dispose();
        byte[] entry = memory.Read(Entry, FunctionCode.Length);
        int releasedBefore = memory.Released.Count;
        memory.Threads.FindError = null;
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry, Is.EqualTo(FunctionCode));
            Assert.That(releasedBefore, Is.Zero);
            Assert.That(
                sink.Messages,
                Is.EqualTo([$"threads not found: {memory.Allocated[0]}: {new ThreadNotSuspendedError(7).Message}"]));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // The second session restores the jump of the first session, which restores the original code.
    [Test]
    public void Dispose_TwoSessionsAtOneEntryInReverseOrder_RestoresTheOriginalCode()
    {
        var memory = CreateMemory();
        PatchSession first = new(memory);
        PatchSession second = new(memory);
        _ = first.Install(Entry, new CountBody()).Unwrap();
        _ = second.Install(Entry, new CountBody()).Unwrap();

        second.Dispose();
        first.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EquivalentTo(memory.Allocated));
        }
    }

    // The first session finds the jump of the second one at the entry and leaves it. Its pool has to stay, because the
    // second session puts the first jump back.
    [Test]
    public void Dispose_TwoSessionsAtOneEntryInInstallOrder_LeavesTheFirstJumpAndItsPool()
    {
        var memory = CreateMemory();
        PatchSession first = new(memory);
        PatchSession second = new(memory);
        _ = first.Install(Entry, new CountBody()).Unwrap();
        byte[] firstJump = memory.Read(Entry, 5);
        _ = second.Install(Entry, new CountBody()).Unwrap();

        first.Dispose();
        second.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, 5), Is.EqualTo(firstJump));
            Assert.That(memory.Released, Is.EqualTo([memory.Allocated[1]]));
        }
    }

    // Each patch at an entry has the jump of the one before it as its original code. A failed write leaves the patches
    // before it waiting, whichever of the writes it is.
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void Dispose_RestoreOfThreePatchesAtOneEntryFails_RestoresTheRestNextTime(int failedWrite)
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        List<byte[]> codes = [FunctionCode];
        for (int i = 0; i < 3; i++)
        {
            _ = session.Install(Entry, new CountBody()).Unwrap();
            codes.Add(memory.Read(Entry, FunctionCode.Length));
        }

        int writes = 0;
        memory.RefusesWrite = address => address == Entry && ++writes == failedWrite;

        session.Dispose();
        byte[] afterFailure = memory.Read(Entry, FunctionCode.Length);
        int releasedBefore = memory.Released.Count;
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterFailure, Is.EqualTo(codes[4 - failedWrite]));
            Assert.That(releasedBefore, Is.Zero);
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // The first session removes only its last jump, because the jump of the second session is under it. That session puts
    // the oldest jump back, so the code it goes to has to stay.
    [Test]
    public void Dispose_PatchesOfTwoSessionsInTurns_KeepsThePoolThatTheEntryUses()
    {
        var memory = CreateMemory();
        PatchSession first = new(memory);
        PatchSession second = new(memory);
        _ = first.Install(Entry, new CountBody()).Unwrap();
        byte[] firstJump = memory.Read(Entry, 5);
        _ = second.Install(Entry, new CountBody()).Unwrap();
        _ = first.Install(Entry, new CountBody()).Unwrap();

        first.Dispose();
        second.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, 5), Is.EqualTo(firstJump));
            Assert.That(memory.Released, Is.EqualTo([memory.Allocated[1]]));
        }
    }

    private static PatcherMemory CreateMemoryWithACall()
    {
        // push rbx / call +0
        return CreateMemory([0x53, 0xE8, 0, 0, 0, 0]);
    }
}

file sealed class RecordingSink : ILogSink
{
    public List<string> Messages { get; } = [];

    public LogLevel MinimumLevel => LogLevel.Trace;

    public void Write(in LogEvent logEvent)
    {
        Messages.Add(logEvent.Message);
    }

    public void Dispose()
    {
    }
}
