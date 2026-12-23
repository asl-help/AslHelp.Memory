using AslHelp.Memory.Errors;
using NUnit.Framework;
using System.Linq;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class ThreadSuspensionTests
{
    private const int Size = 0x1000;

    // Jumps to itself, so a thread that a failed test leaves there does nothing until the child ends.
    private static readonly byte[] _loop = [0xEB, 0xFE];

    // Every thread of the target is suspended once, not only the main thread.
    [Test]
    public void SuspendThreads_RunningChild_SuspendsEveryThread()
    {
        using var child = FixtureChild.Start();

        using var suspension = child.Memory.SuspendThreads().Unwrap();

        Assert.That(ThreadProbe.SuspendCounts(child.Process).Values, Has.All.EqualTo(1));
    }

    // Dispose lowers each suspend count by the 1 that the suspension added.
    [Test]
    public void SuspendThreads_Dispose_ResumesEveryThread()
    {
        using var child = FixtureChild.Start();
        var suspension = child.Memory.SuspendThreads().Unwrap();
        var during = ThreadProbe.SuspendCounts(child.Process);

        suspension.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(during.Values, Has.All.EqualTo(1));
            Assert.That(ThreadProbe.SuspendCounts(child.Process).Values, Has.All.Zero);
        }
    }

    // The error has the ID of the thread that couldn't be suspended. The threads suspended before it run again.
    [Test]
    public void SuspendThreads_ThreadRefusesSuspendRights_ReturnsItsIdAndResumesTheRest()
    {
        // Matches READ_CONTROL | WRITE_DAC.
        const THREAD_ACCESS_RIGHTS AccessRules = (THREAD_ACCESS_RIGHTS)0x0006_0000;
        const THREAD_ACCESS_RIGHTS Denied = THREAD_ACCESS_RIGHTS.THREAD_SUSPEND_RESUME;

        using var child = FixtureChild.Start();

        // Takes the last thread, because the others are suspended before it.
        int refusing = ThreadProbe.ThreadIds(child.Process).Last();

        using (var thread = ThreadProbe.Open(refusing, AccessRules))
        {
            HandleSecurity.DenyToEveryone(thread, (int)Denied);
        }

        // Ends as inconclusive when the host still gets the denied right, because an enabled SeDebugPrivilege skips the
        // access check.
        using (var probe = PInvoke.OpenThread_SafeHandle(Denied, false, (uint)refusing))
        {
            if (!probe.IsInvalid)
            {
                Assert.Inconclusive("The test host opens the thread with the denied right anyway.");
            }
        }

        var result = child.Memory.SuspendThreads();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((result.Error as ThreadNotSuspendedError)?.ThreadId, Is.EqualTo(refusing));
            Assert.That(ThreadProbe.SuspendCounts(child.Process, except: refusing).Values, Has.All.Zero);
        }
    }

    // A thread at the first byte of a range is in it. One at the first byte after a range isn't.
    [Test]
    public void IsAnyThreadIn_ThreadInTheRange_ReturnsTrue()
    {
        using var child = FixtureChild.Start();
        var block = child.Memory.Allocate(child.Tick, Size).Unwrap();
        child.Memory.Write(block + 0x10, _loop).Unwrap();

        using var suspension = child.Memory.SuspendThreads().Unwrap();
        var address = ThreadProbe.InstructionPointers(child.Process, isWow64: false).Values.First();

        suspension.MoveThreads(address, block + 0x10).Unwrap();
        var inside = suspension.IsAnyThreadIn(new(block + 0x10, 1));
        var before = suspension.IsAnyThreadIn(new(block, 0x10));
        var after = suspension.IsAnyThreadIn(new(block + 0x11, 0x10));
        suspension.MoveThreads(block + 0x10, address).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(inside.Unwrap(), Is.True);
            Assert.That(before.Unwrap(), Is.False);
            Assert.That(after.Unwrap(), Is.False);
        }
    }

    // Only a thread at the address gets a new instruction pointer.
    [Test]
    public void MoveThreads_ThreadAtTheAddress_SetsItsInstructionPointer()
    {
        using var child = FixtureChild.Start();
        var block = child.Memory.Allocate(child.Tick, Size).Unwrap();
        child.Memory.Write(block, _loop).Unwrap();

        using var suspension = child.Memory.SuspendThreads().Unwrap();
        var before = ThreadProbe.InstructionPointers(child.Process, isWow64: false);
        var address = before.Values.First();

        var move = suspension.MoveThreads(address, block);
        var after = ThreadProbe.InstructionPointers(child.Process, isWow64: false);
        suspension.MoveThreads(block, address).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(move.IsOk, Is.True);
            Assert.That(after, Is.EqualTo(before.ToDictionary(pair => pair.Key, pair => pair.Value == address ? block : pair.Value)));
        }
    }

    // A move from an address no thread is at succeeds and leaves every instruction pointer as it was.
    [Test]
    public void MoveThreads_NoThreadAtTheAddress_ChangesNothing()
    {
        using var child = FixtureChild.Start();
        var block = child.Memory.Allocate(child.Tick, Size).Unwrap();
        child.Memory.Write(block, _loop).Unwrap();

        using var suspension = child.Memory.SuspendThreads().Unwrap();
        var address = ThreadProbe.InstructionPointers(child.Process, isWow64: false).Values.First();

        // Moves every thread away from the address, because the second move has to start from one without a thread.
        suspension.MoveThreads(address, block).Unwrap();
        var before = ThreadProbe.InstructionPointers(child.Process, isWow64: false);

        var move = suspension.MoveThreads(address, block + _loop.Length);
        var after = ThreadProbe.InstructionPointers(child.Process, isWow64: false);
        suspension.MoveThreads(block, address).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(move.IsOk, Is.True);
            Assert.That(before.Values, Does.Not.Contain(address));
            Assert.That(after, Is.EqualTo(before));
        }
    }
}
