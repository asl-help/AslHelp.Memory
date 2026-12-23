using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Tests.Bodies;
using AslHelp.Memory.Patching.Tests.Fakes;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class PatchSessionTests
{
    // The process can call the function at any time, so the record and the stub are complete before the jump exists. The
    // threads stay suspended from before the jump until the last one of them was moved.
    [Test]
    public void Install_AtAnEntry_WritesTheRecordAndTheStubBeforeItSuspendsForTheJump()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();

        // The stub has 7 bytes for the body, 6 for the copy and 5 for the jump back.
        string[] expected =
        [
            $"write 4 at {FirstPool + FirstRecordOffset}",
            $"write 18 at {FirstPool}",
            "suspend",
            $"write 5 at {Entry}",
            $"move {Entry + 1}",
            "resume"
        ];
        Assert.That(memory.Calls, Is.EqualTo(expected));
    }

    // The displaced bytes after the jump keep their original code, because a relocated branch can go to them.
    [Test]
    public void Install_AtAnEntry_ChangesOnlyTheBytesOfTheJump()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();

        byte[] entry = memory.Read(Entry, FunctionCode.Length);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadJumpTarget(memory, Entry), Is.EqualTo(FirstPool));
            Assert.That(entry.Skip(5), Is.EqualTo(FunctionCode.Skip(5)));
        }
    }

    // A thread between 2 displaced instructions continues in the copy. A thread at the entry stays where it is, because it
    // runs the jump next and gets to the body.
    [Test]
    public void Install_ThreadsInTheDisplacedInstructions_MovesTheOnesAfterTheEntry()
    {
        var memory = CreateMemory();
        memory.Threads.InstructionPointers.AddRange([Entry, Entry + 1, Entry + 6]);
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();

        Assert.That(memory.Threads.InstructionPointers, Is.EqualTo([Entry, FirstPool + 8, Entry + 6]));
    }

    // A running thread could execute half of the jump, so nothing is written at the entry while one runs.
    [Test]
    public void Install_SuspensionFails_WritesNothingAtTheEntryAndReturnsTheError()
    {
        var memory = CreateMemory();
        memory.SuspendError = new ThreadNotSuspendedError(7);
        using PatchSession session = new(memory);

        var result = session.Install(Entry, new CountBody());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(new ThreadNotSuspendedError(7)));
            Assert.That(memory.Calls, Has.None.EndsWith($"at {Entry}"));
        }
    }

    // A failed install doesn't use up space in the pool, because a caller can retry it every tick.
    [Test]
    public void Install_AgainAfterAFailedSuspension_UsesTheSameSpace()
    {
        var memory = CreateMemory();
        memory.SuspendError = new ThreadNotSuspendedError(7);
        using PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody());
        memory.SuspendError = null;

        _ = session.Install(Entry, new CountBody()).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Allocated, Is.EqualTo([FirstPool]));
            Assert.That(memory.Calls.Count(call => call == $"write 18 at {FirstPool}"), Is.EqualTo(2));
        }
    }

    // A write can fail after some of its bytes arrived, so the original bytes go back before a thread runs them.
    [Test]
    public void Install_JumpWriteFails_WritesTheOriginalBytesBeforeTheResume()
    {
        var memory = CreateMemory();
        int entryWrites = 0;
        memory.RefusesWrite = address => address == Entry && ++entryWrites == 1;
        using PatchSession session = new(memory);

        var result = session.Install(Entry, new CountBody());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(new UnwritableError(Entry, 5)));
            Assert.That(memory.Calls.Skip(2), Is.EqualTo(["suspend", $"write 5 at {Entry}", $"write 5 at {Entry}", "resume"]));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // The function gets its code back, because a thread in the displaced bytes would run the middle of the jump.
    [Test]
    public void Install_MoveFails_WritesTheOriginalBytesAndReturnsTheError()
    {
        var memory = CreateMemory();
        memory.Threads.MoveError = new ThreadNotSuspendedError(7);
        using PatchSession session = new(memory);

        var result = session.Install(Entry, new CountBody());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(new ThreadNotSuspendedError(7)));
            Assert.That(memory.Calls.Skip(memory.Calls.Count - 2), Is.EqualTo([$"write 5 at {Entry}", "resume"]));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // The jump is still in place after both writes, so Dispose has to put the original bytes back.
    [Test]
    public void Install_WriteOfTheOriginalBytesFailsToo_LeavesTheEntryToDispose()
    {
        var memory = CreateMemory();
        int entryWrites = 0;
        memory.RefusesWrite = address => address == Entry && ++entryWrites == 2;
        memory.Threads.MoveError = new ThreadNotSuspendedError(7);
        PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody());
        byte firstByte = memory.Read(Entry, 1)[0];
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstByte, Is.EqualTo(0xE9));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // A missing body is a mistake in the calling code, so it's found before anything is written.
    [Test]
    public void Install_NullBody_ThrowsAndWritesNothing()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => session.Install(Entry, null!), Throws.ArgumentNullException);
            Assert.That(memory.Calls, Is.Empty);
        }
    }

    // Nothing would put the code back after an install in a disposed session.
    [Test]
    public void Install_AfterDispose_ReturnsAnErrorAndWritesNothing()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        session.Dispose();

        var result = session.Install(Entry, new CountBody());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr().Message, Is.EqualTo("The session is disposed."));
            Assert.That(memory.Calls, Is.Empty);
        }
    }

    // A pool has room for many patches, and its records and stubs don't overlap.
    [Test]
    public void Install_SecondEntryInReach_SharesThePool()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();
        memory.Calls.Clear();
        _ = session.Install(SecondEntry, new CountBody()).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Allocated, Is.EqualTo([FirstPool]));
            Assert.That(memory.Calls.Take(2), Is.EqualTo([$"write 4 at {FirstPool + SecondRecordOffset}", $"write 18 at {FirstPool + 18}"]));
        }
    }

    // A jump reaches 2 GB, so a function further away needs its own pool.
    [Test]
    public void Install_EntryOutOfReachOfThePool_AllocatesASecondPool()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();
        _ = session.Install(OutOfReachEntry, new CountBody()).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Allocated, Has.Count.EqualTo(2));
            Assert.That(memory.Allocated[1], Is.GreaterThan(OutOfReachEntry));
        }
    }

    // The jump reaches the first pool, but the copied instruction doesn't reach its operand from there.
    [Test]
    public void Install_OperandOutOfReachFromThePool_AllocatesAPoolCloserToTheEntry()
    {
        var memory = CreateMemory();
        var farEntry = Entry + 0x7000_0000;

        // mov rax, [rip+0x70000000]
        memory.Add(farEntry, [0x48, 0x8B, 0x05, 0x00, 0x00, 0x00, 0x70, .. new byte[0x20]]);
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();
        var result = session.Install(farEntry, new CountBody());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsOk, Is.True);
            Assert.That(memory.Allocated, Has.Count.EqualTo(2));
        }
    }

    // A caller branches on why a function can't be patched. The failed install releases the memory it allocated.
    [Test]
    public void Install_FunctionTooShort_ReturnsTheErrorAndReleasesTheNewPool()
    {
        var memory = CreateMemory([0xC3, 0x53]);
        using PatchSession session = new(memory);

        var result = session.Install(Entry, new CountBody());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(new FunctionTooShortError(Entry, 1)));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // The page after the function can be unreadable, but the copy doesn't need any code from there.
    [Test]
    public void Install_FunctionAtTheEndOfTheLastPage_ReadsUpToThePageBorder()
    {
        PatcherMemory memory = new(MemoryLayouts.X64);
        Address entry = new(0x1_0000_0FF9);
        memory.Add(entry, [.. FunctionCode]);
        using PatchSession session = new(memory);

        Assert.That(session.Install(entry, new CountBody()).IsOk, Is.True);
    }

    // Every install copies the jump of the one before it, so an install that reads the entry too early drops a patch.
    [Test]
    public void Install_SameEntryFromSeveralThreads_StacksEveryPatch()
    {
        const int Patches = 16;

        var memory = CreateMemory();
        PatchSession session = new(memory);

        _ = Parallel.For(0, Patches, _ => session.Install(Entry, new CallbackBody(() => Thread.Sleep(1))).Unwrap());

        // Each stub is the nop of the body and the copied jump to the stub of the patch before it.
        List<Address> stubs = [];
        var address = Entry;
        for (int i = 0; i < Patches; i++)
        {
            var stub = ReadJumpTarget(memory, address);
            stubs.Add(stub);
            address = stub + 1;
        }

        byte[] copy = memory.Read(address, CopyLength);
        var jumpBack = ReadJumpTarget(memory, address + CopyLength);
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(stubs, Is.Unique);
            Assert.That(copy, Is.EqualTo(FunctionCode.Take(CopyLength)));
            Assert.That(jumpBack, Is.EqualTo(Entry + CopyLength));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // The first session releases the stub that its jump goes to, so a copy of that jump would crash the process.
    [Test]
    public void Install_AnotherSessionRestoresTheEntryMeanwhile_CopiesTheRestoredCode()
    {
        var memory = CreateMemory();
        PatchSession first = new(memory);
        PatchSession second = new(memory);
        _ = first.Install(Entry, new CountBody()).Unwrap();

        _ = second.Install(Entry, new CallbackBody(first.Dispose)).Unwrap();

        // The stub is the nop of the body, the copy and the jump back.
        var copy = ReadJumpTarget(memory, Entry) + 1;
        byte[] copiedCode = memory.Read(copy, CopyLength);
        second.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(copiedCode, Is.EqualTo(FunctionCode.Take(CopyLength)));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // A Dispose that finishes during an install would leave the new jump in the function for good.
    [Test]
    public void Dispose_DuringAnInstallOnAnotherThread_RestoresTheNewPatch()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        var dispose = Task.CompletedTask;
        CallbackBody body = new(() =>
        {
            dispose = Task.Run(session.Dispose);
            _ = dispose.Wait(100);
        });

        var result = session.Install(Entry, body);
        dispose.Wait();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsOk, Is.True);
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }
}

// Writes a nop and runs a callback in the middle of the install.
file sealed class CallbackBody(
    Action callback) : IStubBody
{
    public int RecordSize => 0;

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        callback();
        writer.Emit([0x90]);
    }
}
