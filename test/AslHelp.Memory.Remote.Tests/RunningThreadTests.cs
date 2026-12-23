using AslHelp.Memory.Errors;
using AslHelp.Memory.Pe;
using AslHelp.Memory.Remote.Threads;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class RunningThreadTests
{
    private const int ExitCode = 42;
    private const int ExitOffset = 0x10;
    private const int Size = 0x1000;

    // 2 threads in a loop leave it once they were moved out of it and resumed.
    [TestCase(false)]
    [TestCase(true)]
    public void MoveThreads_TwoThreadsInALoop_RunTheNewCodeAfterDispose(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var loop = WriteLoop(child, is32Bit);
        using var first = CodeThread.Start(child.Process, loop);
        using var second = CodeThread.Start(child.Process, loop);

        using (var suspension = SuspendInside(child, is32Bit, loop, first, second))
        {
            suspension.MoveThreads(loop, loop + ExitOffset).Unwrap();
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.WaitForExit(), Is.EqualTo(ExitCode));
            Assert.That(second.WaitForExit(), Is.EqualTo(ExitCode));
        }
    }

    // A move to the same address leaves the threads there.
    [TestCase(false)]
    [TestCase(true)]
    public void MoveThreads_ToTheSameAddress_KeepsTheThreadsThere(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var loop = WriteLoop(child, is32Bit);
        using var first = CodeThread.Start(child.Process, loop);
        using var second = CodeThread.Start(child.Process, loop);
        using var suspension = SuspendInside(child, is32Bit, loop, first, second);
        var before = Pointers(child, is32Bit);

        var move = suspension.MoveThreads(loop, loop);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(move.IsOk, Is.True);
            Assert.That(Pointers(child, is32Bit), Is.EqualTo(before));
        }
    }

    // An address above 4 GB doesn't fit a 32-bit thread, so the move fails and leaves the thread where it was.
    [Test]
    public void MoveThreads_Child32BitToAnAddressAbove4GB_ReturnsAnError()
    {
        using var child = FixtureChild.Start32Bit();
        using var suspension = child.Memory.SuspendThreads().Unwrap();
        var before = Pointers(child, is32Bit: true);

        var move = suspension.MoveThreads(before.Values.First(), new(0x1_0000_0000));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(move.Error?.Message, Is.EqualTo("The address 0x100000000 is above the 4 GB of a 32-bit process."));
            Assert.That(Pointers(child, is32Bit: true), Is.EqualTo(before));
        }
    }

    // A disposed suspension is empty, so neither a move nor a second Dispose changes a thread.
    [Test]
    public void Dispose_Twice_LeavesTheSuspensionOfAnotherCallAlone()
    {
        using var child = FixtureChild.Start();
        var first = child.Memory.SuspendThreads().Unwrap();
        using var second = child.Memory.SuspendThreads().Unwrap();
        var both = ThreadProbe.SuspendCounts(child.Process);
        var before = Pointers(child, is32Bit: false);

        first.Dispose();
        first.Dispose();
        var move = first.MoveThreads(before.Values.First(), child.Tick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(both.Values, Has.All.EqualTo(2));
            Assert.That(ThreadProbe.SuspendCounts(child.Process).Values, Has.All.EqualTo(1));
            Assert.That(move.IsOk, Is.True);
            Assert.That(Pointers(child, is32Bit: false), Is.EqualTo(before));
        }
    }

    // A thread at the highest suspend count fails the suspension, which puts back the count of every other thread.
    [TestCase(false)]
    [TestCase(true)]
    public void SuspendThreads_ThreadAtTheHighestCount_ReturnsItsIdAndResumesTheRest(bool is32Bit)
    {
        // Matches MAXIMUM_SUSPEND_COUNT.
        const int MaximumCount = 127;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        int full = ThreadProbe.ThreadIds(child.Process).Last();
        using var thread = ThreadProbe.Open(full, THREAD_ACCESS_RIGHTS.THREAD_SUSPEND_RESUME);

        foreach (int count in Enumerable.Range(0, MaximumCount))
        {
            Assert.That(PInvoke.SuspendThread(thread), Is.EqualTo(count));
        }

        var result = child.Memory.SuspendThreads();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((result.Error as ThreadNotSuspendedError)?.ThreadId, Is.EqualTo(full));
            Assert.That(ThreadProbe.SuspendCounts(child.Process, except: full).Values, Has.All.Zero);
            Assert.That(PInvoke.ResumeThread(thread), Is.EqualTo(MaximumCount));
        }
    }

    // A thread that exited isn't an error while an open handle still keeps its ID.
    [Test]
    public void SuspendThreads_ExitedThreadWithAnOpenHandle_SuspendsTheRest()
    {
        using var child = FixtureChild.Start();
        var code = WriteLoop(child, is32Bit: false) + ExitOffset;
        using var exited = CodeThread.Start(child.Process, code);
        _ = exited.WaitForExit();

        using var suspension = child.Memory.SuspendThreads().Unwrap();

        Assert.That(ThreadProbe.SuspendCounts(child.Process, except: exited.Id).Values, Has.All.EqualTo(1));
    }

    // Threads that start a successor and exit reuse the IDs of earlier ones, but none runs after the call.
    [Test]
    public void SuspendThreads_ThreadsThatReplaceThemselves_LeavesNoneRunning()
    {
        const int Chains = 64;

        using var child = FixtureChild.Start();
        var code = WriteChain(child);

        foreach (int _ in Enumerable.Range(0, Chains))
        {
            CodeThread.Start(child.Process, code).Dispose();
        }

        using var suspension = child.Memory.SuspendThreads().Unwrap();

        Assert.That(ThreadProbe.SuspendCounts(child.Process).Values, Has.All.EqualTo(1));
    }

    // A listed ID can belong to a thread of another process by the time it's opened, because Windows reuses the ID of an
    // exited thread in any process.
    [Test]
    public void ReadOpenError_ThreadOfAnotherProcess_ReturnsInvalidParameter()
    {
        using var child = FixtureChild.Start();
        using var other = FixtureChild.Start();

        uint id = (uint)ThreadProbe.ThreadIds(other.Process).First();
        using var thread = PInvoke.OpenThread_SafeHandle(THREAD_ACCESS_RIGHTS.THREAD_QUERY_LIMITED_INFORMATION, false, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RemoteThreadSuspension.ReadOpenError((uint)other.Process.Id, thread), Is.EqualTo(WIN32_ERROR.ERROR_SUCCESS));
            Assert.That(RemoteThreadSuspension.ReadOpenError((uint)child.Process.Id, thread), Is.EqualTo(WIN32_ERROR.ERROR_INVALID_PARAMETER));
        }
    }

    // An exited target doesn't have a thread to suspend, which isn't an error.
    [Test]
    public void SuspendThreads_ExitedChild_ReturnsAnEmptySuspension()
    {
        using var child = FixtureChild.Start();
        child.Process.StandardInput.Close();
        child.Process.WaitForExit();

        using var suspension = child.Memory.SuspendThreads().Unwrap();

        Assert.That(suspension.MoveThreads(child.Tick, child.Tick).IsOk, Is.True);
    }

    private static Dictionary<int, Address> Pointers(FixtureChild child, bool is32Bit)
    {
        return ThreadProbe.InstructionPointers(child.Process, is32Bit && Environment.Is64BitProcess);
    }

    // Suspends again until every thread arrived at the loop, because a new thread runs system code first.
    private static IThreadSuspension SuspendInside(FixtureChild child, bool is32Bit, Address loop, params CodeThread[] threads)
    {
        IThreadSuspension? suspension = null;

        bool arrived = SpinWait.SpinUntil(
            () =>
            {
                suspension?.Dispose();
                suspension = child.Memory.SuspendThreads().Unwrap();
                var pointers = Pointers(child, is32Bit);

                return threads.All(thread => pointers[thread.Id] == loop);
            },
            TimeSpan.FromSeconds(10));

        Assert.That(arrived, Is.True, "The threads didn't arrive at the loop.");
        return suspension!;
    }

    // Writes code that starts the next thread at its own address and exits. After 128 threads, the next one sleeps until
    // the child ends instead, so the chain has a thread left that a suspension has to find.
    private static Address WriteChain(FixtureChild child)
    {
        var kernel32 = child.Memory.GetModule("kernel32.dll").Unwrap();
        var code = child.Memory.Allocate(child.Tick, Size).Unwrap();

        byte[] bytes =
        [
            0x53,                                                 // push rbx
            0x48, 0x83, 0xEC, 0x30,                               // sub rsp, 0x30
            0x89, 0xCB,                                           // mov ebx, ecx
            0x31, 0xC9,                                           // xor ecx, ecx
            0xB8, 0xFF, 0xFF, 0xFF, 0xFF,                         // mov eax, INFINITE
            0xF7, 0xC3, 0x80, 0x00, 0x00, 0x00,                   // test ebx, 0x80
            0x0F, 0x45, 0xC8,                                     // cmovnz ecx, eax
            0x48, 0xB8, .. export("Sleep"),                       // mov rax, Sleep
            0xFF, 0xD0,                                           // call rax
            0x48, 0xC7, 0x44, 0x24, 0x20, 0x00, 0x00, 0x00, 0x00, // mov qword [rsp+0x20], 0
            0x48, 0xC7, 0x44, 0x24, 0x28, 0x00, 0x00, 0x00, 0x00, // mov qword [rsp+0x28], 0
            0x31, 0xC9,                                           // xor ecx, ecx
            0x31, 0xD2,                                           // xor edx, edx
            0x49, 0xB8, .. BitConverter.GetBytes(code.Value),     // mov r8, code
            0x44, 0x8D, 0x4B, 0x01,                               // lea r9d, [rbx+1]
            0x48, 0xB8, .. export("CreateThread"),                // mov rax, CreateThread
            0xFF, 0xD0,                                           // call rax
            0x48, 0x89, 0xC1,                                     // mov rcx, rax
            0x48, 0xB8, .. export("CloseHandle"),                 // mov rax, CloseHandle
            0xFF, 0xD0,                                           // call rax
            0x48, 0x83, 0xC4, 0x30,                               // add rsp, 0x30
            0x5B,                                                 // pop rbx
            0x31, 0xC0,                                           // xor eax, eax
            0xC3,                                                 // ret
        ];

        child.Memory.Write(code, bytes).Unwrap();
        return code;

        byte[] export(string name)
        {
            return BitConverter.GetBytes(child.Memory.FindExport(kernel32, name).Unwrap().Value);
        }
    }

    // Writes a jump to itself, and code at the exit offset that ends the thread.
    private static Address WriteLoop(FixtureChild child, bool is32Bit)
    {
        var loop = child.Memory.Allocate(child.Tick, Size).Unwrap();

        // Returns with ret 4 in a 32-bit thread, because its stack has the parameter of the thread.
        byte[] exit = is32Bit ? [0xB8, ExitCode, 0, 0, 0, 0xC2, 4, 0] : [0xB8, ExitCode, 0, 0, 0, 0xC3];

        child.Memory.Write(loop, [0xEB, 0xFE]).Unwrap();
        child.Memory.Write(loop + ExitOffset, exit).Unwrap();
        return loop;
    }
}
