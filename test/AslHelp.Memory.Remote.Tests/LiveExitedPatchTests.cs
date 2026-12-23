using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Tests.Bodies;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LiveExitedPatchTests
{
    // Matches PROCESS_QUERY_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION.
    private const int QueryRights = 0x0400 | 0x1000;

    private const int UnusedId = 0x7FFF_FFFC;

    // A killed tool leaves its patch behind. The next session puts back the code from before that patch.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_AtAPatchOfAnExitedProcess_RestoresTheOriginalCodeOnDispose(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        byte[] original = ReadEntry(child, function);
        _ = InstallFromAnotherProcess(child, function, UnusedId, 0);
        PatchSession session = new(child.Memory);

        _ = session.Install(function, new CountBody()).Unwrap();
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadEntry(child, function), Is.EqualTo(original));
            Assert.That(Call(child, function), Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // Only the body of the new patch runs. The function still returns its value.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_AtAPatchOfAnExitedProcess_RunsOnlyTheNewBody(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        var exited = InstallFromAnotherProcess(child, function, UnusedId, 0);
        using PatchSession session = new(child.Memory);

        var patch = session.Install(function, new CountBody()).Unwrap();
        uint exitCode = Call(child, function);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(1));
            Assert.That(CodeFunctions.ReadInt32(child, exited.Record), Is.Zero);
        }
    }

    // Windows keeps the ID and the start time of an exited process for as long as somebody has a handle to it.
    [Test]
    public void Install_AtAPatchOfAnExitedProcessWithAnOpenHandle_ReplacesThePatch()
    {
        using var child = FixtureChild.Start();
        using var installer = FixtureChild.Start();
        long startTime = installer.Process.StartTime.ToFileTimeUtc();
        byte[] original = ReadEntry(child, child.Tick);
        _ = InstallFromAnotherProcess(child, child.Tick, installer.Process.Id, startTime);
        installer.Process.Kill();
        installer.Process.WaitForExit();
        PatchSession session = new(child.Memory);

        _ = session.Install(child.Tick, new CountBody()).Unwrap();
        session.Dispose();

        Assert.That(ReadEntry(child, child.Tick), Is.EqualTo(original));
    }

    // The patch of a process that runs stays, although this process didn't install it.
    [Test]
    public void Install_AtAPatchOfAnotherRunningProcess_KeepsThePatch()
    {
        using var child = FixtureChild.Start();
        using var installer = FixtureChild.Start();
        long startTime = installer.Process.StartTime.ToFileTimeUtc();
        var running = InstallFromAnotherProcess(child, child.Tick, installer.Process.Id, startTime);
        using PatchSession session = new(child.Memory);

        var patch = session.Install(child.Tick, new CountBody()).Unwrap();
        _ = Call(child, child.Tick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(1));
            Assert.That(CodeFunctions.ReadInt32(child, running.Record), Is.EqualTo(1));
        }
    }

    // The process counts as running despite the wrong start time, because the right start time is unreadable.
    [Test]
    public void Install_AtAPatchOfAProcessThatRefusesAccess_KeepsThePatch()
    {
        using var child = FixtureChild.Start();
        using var installer = FixtureChild.Start();
        int id = installer.Process.Id;
        HandleSecurity.DenyToEveryone(installer.Process.SafeHandle, QueryRights);

        // End as inconclusive when the host still gets the denied rights, because an enabled SeDebugPrivilege skips the
        // access check.
        using (var probe = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)id))
        {
            if (!probe.IsInvalid)
            {
                Assert.Inconclusive("The test host opens the process with the denied rights anyway.");
            }
        }

        var running = InstallFromAnotherProcess(child, child.Tick, id, 0);
        using PatchSession session = new(child.Memory);

        _ = session.Install(child.Tick, new CountBody()).Unwrap();
        _ = Call(child, child.Tick);

        Assert.That(CodeFunctions.ReadInt32(child, running.Record), Is.EqualTo(1));
    }

    // Only the patch on top is replaced, so the body of the running session below it still runs, also after the Dispose of
    // the new session.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_AtAnExitedPatchOverARunningOne_RunsTheNewAndTheRunningBody(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        byte[] original = ReadEntry(child, function);
        PatchSession runningSession = new(child.Memory);
        var running = runningSession.Install(function, new CountBody()).Unwrap();
        var exited = InstallFromAnotherProcess(child, function, UnusedId, 0);
        PatchSession session = new(child.Memory);

        var patch = session.Install(function, new CountBody()).Unwrap();
        uint patchedExitCode = Call(child, function);
        int calls = CodeFunctions.ReadInt32(child, patch.Record);
        session.Dispose();
        uint restoredExitCode = Call(child, function);
        int runningCalls = CodeFunctions.ReadInt32(child, running.Record);
        runningSession.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(patchedExitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(restoredExitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(runningCalls, Is.EqualTo(2));
            Assert.That(CodeFunctions.ReadInt32(child, exited.Record), Is.Zero);
            Assert.That(ReadEntry(child, function), Is.EqualTo(original));
        }
    }

    // The code of the old patch stays intact, because threads can still be in it while a new patch replaces it.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_AtAnExitedPatchWhileThreadsCallTheFunction_LeavesTheThreadsRunning(bool is32Bit)
    {
        const int Rounds = 20;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        byte[] original = ReadEntry(child, function);
        var stop = CodeFunctions.Write(child, [0]);
        var caller = CodeFunctions.WriteCallerUntil(child, is32Bit, function, stop);
        CodeThread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => CodeThread.Start(child.Process, caller))];

        // Replaces the patch of the round before each time.
        for (int i = 0; i < Rounds; i++)
        {
            var patch = InstallFromAnotherProcess(child, function, UnusedId, 0);
            bool hasCounted = SpinWait.SpinUntil(() => CodeFunctions.ReadInt32(child, patch.Record) != 0, TimeSpan.FromSeconds(10));
            Assert.That(hasCounted, Is.True, $"The body of round {i} didn't run.");
        }

        PatchSession session = new(child.Memory);
        _ = session.Install(function, new CountBody()).Unwrap();
        session.Dispose();
        child.Memory.Write(stop, [1]).Unwrap();
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(ReadEntry(child, function), Is.EqualTo(original));
        }
    }

    private static uint Call(FixtureChild child, Address function)
    {
        using var thread = CodeThread.Start(child.Process, function);
        return thread.WaitForExit();
    }

    // Leaves the patch without a Dispose, as a killed process does. The ID and the start time of the process that installed it
    // are right before the stub.
    private static CodePatch InstallFromAnotherProcess(FixtureChild child, Address function, int id, long startTime)
    {
        var patch = new PatchSession(child.Memory).Install(function, new CountBody()).Unwrap();
        byte[] installer = [.. BitConverter.GetBytes(id), .. BitConverter.GetBytes(startTime)];
        child.Memory.Write(CodeFunctions.ReadJumpTarget(child, function) - installer.Length, installer).Unwrap();
        return patch;
    }

    private static byte[] ReadEntry(FixtureChild child, Address function)
    {
        byte[] code = new byte[16];
        child.Memory.Read(function, code).Unwrap();
        return code;
    }
}
