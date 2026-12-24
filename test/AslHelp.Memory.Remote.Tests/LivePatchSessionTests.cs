using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Tests.Bodies;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LivePatchSessionTests
{
    // The body runs before the first instruction of the function, so it still finds the value that the function replaces.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_WithABody_RunsItBeforeTheFunction(bool is32Bit)
    {
        const int Before = 7;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var global = CodeFunctions.Write(child, BitConverter.GetBytes(Before));
        var function = CodeFunctions.WriteGlobalWriter(child, is32Bit, global);
        using PatchSession session = new(child.Memory);

        var patch = session.Install(function, new CopyBody(global)).Unwrap();
        uint exitCode = Call(child, function);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(Before));
            Assert.That(CodeFunctions.ReadInt32(child, global), Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // The second body copies the record of the first body, which is still 0 at that moment. Dispose removes both jumps.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_TwoBodiesAtOneEntry_RunsBothNewestFirst(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        byte[] original = ReadEntry(child, function);
        PatchSession session = new(child.Memory);

        var first = session.Install(function, new CountBody()).Unwrap();
        var second = session.Install(function, new CopyBody(first.Record)).Unwrap();
        child.Memory.Write(second.Record, BitConverter.GetBytes(-1)).Unwrap();
        uint exitCode = Call(child, function);
        int firstRecord = CodeFunctions.ReadInt32(child, first.Record);
        int secondRecord = CodeFunctions.ReadInt32(child, second.Record);
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(firstRecord, Is.EqualTo(1));
            Assert.That(secondRecord, Is.Zero);
            Assert.That(ReadEntry(child, function), Is.EqualTo(original));
            Assert.That(Call(child, function), Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // Every call of the function since the install runs the body once.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_AtAnEntry_RunsTheBodyOnEachCall(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        using PatchSession session = new(child.Memory);

        var patch = session.Install(child.Tick, new CountBody()).Unwrap();
        int before = CodeFunctions.ReadInt32(child, patch.Record);
        for (int i = 0; i < 3; i++)
        {
            _ = Call(child, child.Tick);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Zero);
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(3));
        }
    }

    // Threads that call the function at the same moment all run the body.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_CallsFromSeveralThreadsAtOnce_RunsTheBodyOnEveryCall(bool is32Bit)
    {
        const int Calls = 10_000;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        var caller = CodeFunctions.WriteCaller(child, is32Bit, function, Calls);
        using PatchSession session = new(child.Memory);
        var patch = session.Install(function, new CountBody()).Unwrap();

        CodeThread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => CodeThread.Start(child.Process, caller))];
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(Calls * Threads));
        }
    }

    // A function that calls itself runs the body once per level, also when that call is one of the copied instructions.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_FunctionThatCallsItself_RunsTheBodyOnEveryLevel(bool is32Bit)
    {
        const int Depth = 3;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteRecursion(child);
        var caller = CodeFunctions.WriteRecursionCaller(child, is32Bit, function, Depth);
        using PatchSession session = new(child.Memory);
        var patch = session.Install(function, new CountBody()).Unwrap();

        _ = Call(child, caller);

        Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(Depth));
    }

    // The function runs its own code again after Dispose, and the memory of the patch is gone.
    [TestCase(false)]
    [TestCase(true)]
    public void Dispose_InstalledPatch_RestoresTheFunctionAndReleasesTheMemory(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        byte[] original = ReadEntry(child, function);
        PatchSession session = new(child.Memory);
        var patch = session.Install(function, new CountBody()).Unwrap();
        _ = Call(child, function);

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReadEntry(child, function), Is.EqualTo(original));
            Assert.That(Call(child, function), Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(child.Memory.Read(patch.Record, new byte[sizeof(int)]).IsErr, Is.True);
        }
    }

    // The function that the body called returns into the stub after Dispose, so the stub still has to be there.
    [TestCase(false)]
    [TestCase(true)]
    public void Dispose_WhileTheBodyCallsAFunction_KeepsTheStubForItsReturn(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        byte[] original = ReadEntry(child, function);
        var stop = CodeFunctions.Write(child, [0]);
        var started = stop + sizeof(int);
        var waiter = CodeFunctions.WriteWaiter(child, is32Bit, stop, started);
        PatchSession session = new(child.Memory);
        _ = session.Install(function, new CallBody(waiter)).Unwrap();
        using var thread = CodeThread.Start(child.Process, function);
        bool hasStarted = SpinWait.SpinUntil(() => CodeFunctions.ReadInt32(child, started) != 0, TimeSpan.FromSeconds(10));
        Assert.That(hasStarted, Is.True, "The body didn't call the function.");

        session.Dispose();
        byte[] restored = ReadEntry(child, function);
        child.Memory.Write(stop, [1]).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(restored, Is.EqualTo(original));
            Assert.That(thread.WaitForExit(), Is.EqualTo(CodeFunctions.ReturnValue));
        }
    }

    // A pool for this record would need more bytes than an int can count.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_RecordTooLargeForAnyPool_ReturnsAnError(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] original = ReadEntry(child, child.Tick);
        using PatchSession session = new(child.Memory);

        var result = session.Install(child.Tick, new SizedBody(int.MaxValue, 0x90));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsErr, Is.True);
            Assert.That(ReadEntry(child, child.Tick), Is.EqualTo(original));
        }
    }

    // A thread can stand anywhere in the function or in the stub while a session comes or goes, and runs on either way.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_WhileAThreadCallsTheFunction_LeavesTheThreadRunning(bool is32Bit)
    {
        const int Sessions = 10;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        var stop = CodeFunctions.Write(child, [0]);
        var caller = CodeFunctions.WriteCallerUntil(child, is32Bit, function, stop);
        using var thread = CodeThread.Start(child.Process, caller);

        for (int i = 0; i < Sessions; i++)
        {
            using PatchSession session = new(child.Memory);
            var patch = session.Install(function, new CountBody()).Unwrap();
            bool hasRun = SpinWait.SpinUntil(() => CodeFunctions.ReadInt32(child, patch.Record) > 0, TimeSpan.FromSeconds(10));
            Assert.That(hasRun, Is.True, $"The body of session {i} didn't run.");
        }

        child.Memory.Write(stop, [1]).Unwrap();
        Assert.That(thread.WaitForExit(), Is.EqualTo(CodeFunctions.ReturnValue));
    }

    // Patches of 1 session share their memory but have their own records.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_TwoEntriesInOneSession_KeepsARecordForEachInTheSamePool(bool is32Bit)
    {
        const ulong AllocationGranularity = 0x1_0000;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var first = CodeFunctions.WriteFunction(child, is32Bit);
        var second = CodeFunctions.WriteFunction(child, is32Bit);
        using PatchSession session = new(child.Memory);

        var firstPatch = session.Install(first, new CountBody()).Unwrap();
        var secondPatch = session.Install(second, new CountBody()).Unwrap();
        _ = Call(child, first);
        _ = Call(child, second);
        _ = Call(child, second);

        ulong firstPool = CodeFunctions.ReadJumpTarget(child, first).Value / AllocationGranularity;
        ulong secondPool = CodeFunctions.ReadJumpTarget(child, second).Value / AllocationGranularity;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CodeFunctions.ReadInt32(child, firstPatch.Record), Is.EqualTo(1));
            Assert.That(CodeFunctions.ReadInt32(child, secondPatch.Record), Is.EqualTo(2));
            Assert.That(secondPool, Is.EqualTo(firstPool));
        }
    }

    // A script that restarts installs the same patch again. The new record starts out as zeros.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_AfterAnotherSessionWasDisposed_StartsWithAnEmptyRecord(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        using (PatchSession first = new(child.Memory))
        {
            _ = first.Install(child.Tick, new CountBody()).Unwrap();
            _ = Call(child, child.Tick);
            _ = Call(child, child.Tick);
        }

        using PatchSession second = new(child.Memory);
        var patch = second.Install(child.Tick, new CountBody()).Unwrap();
        _ = Call(child, child.Tick);

        Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(1));
    }

    private static uint Call(FixtureChild child, Address function)
    {
        using var thread = CodeThread.Start(child.Process, function);
        return thread.WaitForExit();
    }

    private static byte[] ReadEntry(FixtureChild child, Address function)
    {
        byte[] code = new byte[16];
        child.Memory.Read(function, code).Unwrap();
        return code;
    }
}

// Saves rax and the flags, the only state that the called function changes.
file sealed class CallBody(
    Address function) : IStubBody
{
    public int RecordSize => 0;

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        writer.Emit(0x9C);           // pushf
        writer.Emit(0x50);           // push rax
        if (is64Bit)
        {
            writer.Emit(0x48, 0xB8); // mov rax, function
            writer.Emit(BitConverter.GetBytes(function.Value));
        }
        else
        {
            writer.Emit(0xB8);       // mov eax, function
            writer.EmitAbsolute(function);
        }

        writer.Emit(0xFF, 0xD0);     // call rax
        writer.Emit(0x58);           // pop rax
        writer.Emit(0x9D);           // popf
    }
}
