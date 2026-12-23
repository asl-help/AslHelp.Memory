using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Bodies;
using AslHelp.Memory.Patching.Tests.Fakes;
using NUnit.Framework;
using System;
using System.Linq;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class PatchSessionExitedProcessTests
{
    private const int BodyLength = 7;

    private static readonly ProcessIdentity _exited = new(0x7FFF_FFFC, 0);
    private static readonly byte[] _original = FunctionCode.AsSpan(0, JumpLength).ToArray();

    // The new stub has the instructions of the function and not the jump of the old patch. The memory of the old patch stays,
    // because a thread can still be in it.
    [Test]
    public void Install_AtAPatchOfAnExitedProcess_CopiesTheOriginalInstructions()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, _exited);
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();
        byte[] copy = memory.Read(ReadJumpTarget(memory, Entry) + BodyLength, CopyLength);
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(copy, Is.EqualTo(FunctionCode.Take(CopyLength)));
            Assert.That(patch.Original, Is.EqualTo(_original));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo([SecondPool]));
        }
    }

    // The original bytes of the second patch are the jump of the first patch, which is replaced too.
    [Test]
    public void Install_AtTwoPatchesOfExitedProcesses_ReplacesBoth()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, ProcessIdentity.Current);
        var first = ReadJumpTarget(memory, Entry);
        InstallFromAnotherProcess(memory, _exited);
        SetInstaller(memory, first, _exited);
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(_original));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // Only the patch on top is replaced, so the function jumps to the running session's stub again after Dispose.
    [Test]
    public void Install_AtAnExitedPatchOverARunningOne_KeepsTheRunningOne()
    {
        var memory = CreateMemory();
        var running = new PatchSession(memory).Install(Entry, new CountBody()).Unwrap();
        InstallFromAnotherProcess(memory, _exited);
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(running.Jump));
            Assert.That(memory.Read(Entry, JumpLength), Is.EqualTo(running.Jump));
        }
    }

    // The running session restores the jump of the exited one itself, so nothing under its patch can change.
    [Test]
    public void Install_AtARunningPatchOverAnExitedOne_KeepsBoth()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, ProcessIdentity.Current);
        var exited = ReadJumpTarget(memory, Entry);
        var running = new PatchSession(memory).Install(Entry, new CountBody()).Unwrap();
        SetInstaller(memory, exited, _exited);
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(running.Jump));
            Assert.That(memory.Read(Entry, JumpLength), Is.EqualTo(running.Jump));
        }
    }

    // Windows uses the ID of an exited process again for a process that starts at another time.
    [Test]
    public void Install_AtAPatchWhoseProcessIdIsInUseAgain_ReplacesThePatch()
    {
        var memory = CreateMemory();
        var current = ProcessIdentity.Current;
        InstallFromAnotherProcess(memory, current with { StartTime = current.StartTime - 1 });
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();

        Assert.That(patch.Original, Is.EqualTo(_original));
    }

    // 2 sessions of a running process don't touch each other's patches.
    [Test]
    public void Install_AtAPatchOfARunningProcess_KeepsItsJump()
    {
        var memory = CreateMemory();
        var first = new PatchSession(memory).Install(Entry, new CountBody()).Unwrap();
        PatchSession session = new(memory);

        var second = session.Install(Entry, new CountBody()).Unwrap();

        Assert.That(second.Original, Is.EqualTo(first.Jump));
    }

    // The bytes before the target of another tool's jump can be anything, so 1 wrong byte in the marker, the version or the
    // entry address is enough to relocate the jump like any other instruction.
    [TestCase(0)]
    [TestCase(6)]
    [TestCase(7)]
    [TestCase(8)]
    [TestCase(15)]
    public void Install_AtAJumpWithoutAMatchingHeader_KeepsTheJump(int offset)
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, _exited);
        byte[] jump = memory.Read(Entry, JumpLength);
        var changed = ReadJumpTarget(memory, Entry) - HeaderLength + offset;
        byte value = memory.Read(changed, 1)[0];
        memory.Write(changed, [(byte)(value ^ 0xFF)]).Unwrap();
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(jump));
            Assert.That(memory.Read(Entry, JumpLength), Is.EqualTo(jump));
        }
    }

    // A failed read of the header isn't an error of the install.
    [Test]
    public void Install_AtAJumpToUnreadableMemory_KeepsTheJump()
    {
        byte[] jump = [0xE9, 0x00, 0x00, 0x00, 0x10];
        var memory = CreateMemory(jump);
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();

        Assert.That(patch.Original, Is.EqualTo(jump));
    }

    // The threads run on after the failure, so the entry needs code that works without the new stub.
    [Test]
    public void Install_JumpWriteFailsAtAPatchOfAnExitedProcess_LeavesTheOriginalCode()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, _exited);
        int writes = 0;
        memory.RefusesWrite = address => address == Entry && ++writes == 1;
        PatchSession session = new(memory);

        var error = session.Install(Entry, new CountBody()).UnwrapErr();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error, Is.TypeOf<UnwritableError>());
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // The old patch still works, because the threads are suspended before the entry changes.
    [Test]
    public void Install_SuspensionFailsAtAPatchOfAnExitedProcess_KeepsItsJump()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, _exited);
        byte[] jump = memory.Read(Entry, JumpLength);
        memory.SuspendError = new ThreadNotSuspendedError(7);
        PatchSession session = new(memory);

        var error = session.Install(Entry, new CountBody()).UnwrapErr();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error, Is.TypeOf<ThreadNotSuspendedError>());
            Assert.That(memory.Read(Entry, JumpLength), Is.EqualTo(jump));
        }
    }

    // A jump in a 32-bit process reaches every address, because its target wraps around at 4 GB.
    [Test]
    public void Install_JumpPastTheEndOf32BitMemory_FindsTheHeader()
    {
        Address entry = new(0xF000_0100);
        Address stub = new(0x1000_0000 + HeaderLength);
        StubHeader header = new(entry, _original, _exited);
        int distance = unchecked((int)(stub - (entry + JumpLength)));
        PatcherMemory memory = new(MemoryLayouts.X86);
        memory.Add(entry, [0xE9, .. BitConverter.GetBytes(distance), .. FunctionCode.Skip(JumpLength), .. new byte[EntrySpacing]]);
        memory.Add(stub - HeaderLength, header.ToArray());
        PatchSession session = new(memory);

        var patch = session.Install(entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(_original));
            Assert.That(memory.Read(entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // The code at the target is readable here, but the bytes before it, where a header would be, are not.
    [Test]
    public void Install_AtAJumpToTheStartOfAnAllocation_KeepsTheJump()
    {
        var memory = CreateMemory();
        var target = Entry + 0x1000;
        byte[] jump = StubAssembler.AssembleJump(Entry, target);
        memory.Write(Entry, jump).Unwrap();
        memory.Add(target, FunctionCode);
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();

        Assert.That(patch.Original, Is.EqualTo(jump));
    }

    // The function's own code can start with a jump, which isn't a patch.
    [Test]
    public void Install_AtAnExitedPatchOverAJumpOfTheFunction_KeepsTheJumpOfTheFunction()
    {
        var memory = CreateMemory();
        byte[] jump = StubAssembler.AssembleJump(Entry, SecondEntry);
        memory.Write(Entry, jump).Unwrap();
        InstallFromAnotherProcess(memory, _exited);
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(jump));
            Assert.That(memory.Read(Entry, JumpLength), Is.EqualTo(jump));
        }
    }

    // The session reads fewer bytes than usual here, because the function ends right before a page that isn't mapped.
    [Test]
    public void Install_AtAnExitedPatchAtTheEndOfTheLastPage_RestoresTheOriginalCodeOnDispose()
    {
        Address entry = new(0x1_0000_1000 - (ulong)FunctionCode.Length);
        PatcherMemory memory = new(MemoryLayouts.X64);
        memory.Add(entry, [.. FunctionCode]);
        _ = new PatchSession(memory).Install(entry, new CountBody()).Unwrap();
        SetInstaller(memory, ReadJumpTarget(memory, entry), _exited);
        PatchSession session = new(memory);

        var patch = session.Install(entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(_original));
            Assert.That(memory.Read(entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // Both sessions find the same old patch, but the second session has to stack on the patch that replaced it.
    [Test]
    public void Install_AnotherSessionReplacesTheExitedPatchMeanwhile_StacksOnTheNewPatch()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, _exited);
        PatchSession first = new(memory);
        PatchSession second = new(memory);
        CodePatch? replacement = null;
        CallbackBody body = new(() => replacement ??= first.Install(Entry, new CountBody()).Unwrap());

        var patch = second.Install(Entry, body).Unwrap();
        second.Dispose();
        byte[] jump = memory.Read(Entry, JumpLength);
        first.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patch.Original, Is.EqualTo(replacement?.Jump));
            Assert.That(jump, Is.EqualTo(replacement?.Jump));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // Dispose restores the new patch first, because its original code is the jump of the first patch.
    [Test]
    public void Install_AtAnExitedPatchOverAPatchOfTheSameSession_RestoresTheOriginalCodeOnDispose()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        var first = session.Install(Entry, new CountBody()).Unwrap();
        InstallFromAnotherProcess(memory, _exited);

        var second = session.Install(Entry, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(second.Original, Is.EqualTo(first.Jump));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // Dispose replaces the jump of the old patch too, because it is still at the entry after both writes failed.
    [Test]
    public void Dispose_BothEntryWritesFailedAtAPatchOfAnExitedProcess_RestoresTheOriginalCode()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, _exited);
        memory.RefusesWrite = address => address == Entry;
        PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).UnwrapErr();
        memory.RefusesWrite = _ => false;
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo([SecondPool]));
        }
    }

    // The failed install takes its own jump away again and doesn't bring the old patch back.
    [Test]
    public void Install_MoveFailsAtAPatchOfAnExitedProcess_LeavesTheOriginalCode()
    {
        var memory = CreateMemory();
        InstallFromAnotherProcess(memory, _exited);
        memory.Threads.MoveError = new ThreadNotSuspendedError(7);
        PatchSession session = new(memory);

        var error = session.Install(Entry, new CountBody()).UnwrapErr();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error, Is.TypeOf<ThreadNotSuspendedError>());
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // Leaves the patch without a Dispose, as a killed process does.
    private static void InstallFromAnotherProcess(PatcherMemory memory, ProcessIdentity installer)
    {
        _ = new PatchSession(memory).Install(Entry, new CountBody()).Unwrap();
        SetInstaller(memory, ReadJumpTarget(memory, Entry), installer);
    }

    private static void SetInstaller(PatcherMemory memory, Address stub, ProcessIdentity installer)
    {
        byte[] fields = [.. BitConverter.GetBytes(installer.Id), .. BitConverter.GetBytes(installer.StartTime)];
        memory.Write(stub - fields.Length, fields).Unwrap();
    }
}
