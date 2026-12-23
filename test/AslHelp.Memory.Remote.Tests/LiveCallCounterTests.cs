using AslHelp.Memory.Patching;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LiveCallCounterTests
{
    // Every call of the function since the install counts once.
    [TestCase(false)]
    [TestCase(true)]
    public void CountCalls_AtAnEntry_CountsEachCall(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        using PatchSession session = new(child.Memory);

        var counter = session.CountCalls(child.Tick).Unwrap();
        ulong before = counter.ReadCount().Unwrap();
        for (int i = 0; i < 3; i++)
        {
            _ = Call(child, child.Tick);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Zero);
            Assert.That(counter.ReadCount().Unwrap(), Is.EqualTo(3));
        }
    }

    // Threads that call the function at the same moment don't lose a call.
    [TestCase(false)]
    [TestCase(true)]
    public void CountCalls_CallsFromSeveralThreadsAtOnce_CountsEveryCall(bool is32Bit)
    {
        const int Calls = 100_000;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        var caller = CodeFunctions.WriteCaller(child, is32Bit, function, Calls);
        using PatchSession session = new(child.Memory);
        var counter = session.CountCalls(function).Unwrap();

        CodeThread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => CodeThread.Start(child.Process, caller))];
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(counter.ReadCount().Unwrap(), Is.EqualTo(Calls * Threads));
        }
    }

    // The count has 64 bits in a 32-bit process too, where a register only has half of them. The call after the largest
    // count sets the count to 0.
    [TestCase(false, 0U)]
    [TestCase(true, 0U)]
    [TestCase(false, 0x7FFF_FFFFU)]
    [TestCase(true, 0x7FFF_FFFFU)]
    [TestCase(false, uint.MaxValue)]
    [TestCase(true, uint.MaxValue)]
    public void CountCalls_LowerHalfFull_CarriesIntoTheUpperHalf(bool is32Bit, uint upperHalf)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        using PatchSession session = new(child.Memory);
        var counter = session.CountCalls(child.Tick).Unwrap();
        child.Memory.Write(FindFirstRecord(child, child.Tick), [0xFF, 0xFF, 0xFF, 0xFF, .. BitConverter.GetBytes(upperHalf)]).Unwrap();

        _ = Call(child, child.Tick);

        Assert.That(counter.ReadCount().Unwrap(), Is.EqualTo((ulong)unchecked(upperHalf + 1) << 32));
    }

    // A function that calls itself counts once per level.
    [TestCase(false)]
    [TestCase(true)]
    public void CountCalls_FunctionThatCallsItself_CountsEveryLevel(bool is32Bit)
    {
        const int Depth = 3;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteRecursion(child);
        var caller = CodeFunctions.WriteRecursionCaller(child, is32Bit, function, Depth);
        using PatchSession session = new(child.Memory);
        var counter = session.CountCalls(function).Unwrap();

        _ = Call(child, caller);

        Assert.That(counter.ReadCount().Unwrap(), Is.EqualTo(Depth));
    }

    // The second counter only counts the calls since its own install. The first one goes on counting.
    [TestCase(false)]
    [TestCase(true)]
    public void CountCalls_TwiceAtOneEntry_CountsOnTheirOwn(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        using PatchSession session = new(child.Memory);

        var first = session.CountCalls(child.Tick).Unwrap();
        _ = Call(child, child.Tick);
        var second = session.CountCalls(child.Tick).Unwrap();
        _ = Call(child, child.Tick);
        _ = Call(child, child.Tick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.ReadCount().Unwrap(), Is.EqualTo(3));
            Assert.That(second.ReadCount().Unwrap(), Is.EqualTo(2));
        }
    }

    // A function can take arguments in registers and read a flag that its caller set.
    [TestCase(false)]
    [TestCase(true)]
    public void CountCalls_RegistersAndFlagsSetBeforeTheCall_ReachTheFunction(bool is32Bit)
    {
        const int CallEnd = 27;
        const int FunctionOffset = 0x40;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var start = CodeFunctions.Write(
            child,
            [
                0x53,                                             // push rbx
                0xB8, 0x01, 0xD7, 0x00, 0x00,                     // mov eax, 0xD701
                0xBB, 0x00, 0x00, 0x02, 0x00,                     // mov ebx, 0x20000
                0xB9, 0x00, 0x00, 0x40, 0x00,                     // mov ecx, 0x400000
                0xBA, 0x00, 0x00, 0x00, 0x08,                     // mov edx, 0x8000000
                0x9E,                                             // sahf (sets 5 flags from the 0xD7 in ah)
                0xE8, FunctionOffset - CallEnd, 0x00, 0x00, 0x00, // call function
                0x5B,                                             // pop rbx
                .. CodeFunctions.Return(is32Bit)
            ]);
        var function = start + FunctionOffset;
        child.Memory
            .Write(
                function,
                [
                    0x9F,       // lahf
                    0x01, 0xD8, // add eax, ebx
                    0x01, 0xC8, // add eax, ecx
                    0x01, 0xD0, // add eax, edx
                    0xC3        // ret
                ])
            .Unwrap();
        using PatchSession session = new(child.Memory);

        var counter = session.CountCalls(function).Unwrap();
        uint exitCode = Call(child, start);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(0x842_D701));
            Assert.That(counter.ReadCount().Unwrap(), Is.EqualTo(1));
        }
    }

    // Threads can be anywhere in the code that counts, also between a failed exchange and the next try, when a session
    // patches or restores the function.
    [TestCase(false)]
    [TestCase(true)]
    public void CountCalls_WhileThreadsCallTheFunction_LeavesTheThreadsRunning(bool is32Bit)
    {
        const int Sessions = 5;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        var stop = CodeFunctions.Write(child, [0]);
        var caller = CodeFunctions.WriteCallerUntil(child, is32Bit, function, stop);
        CodeThread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => CodeThread.Start(child.Process, caller))];

        for (int i = 0; i < Sessions; i++)
        {
            using PatchSession session = new(child.Memory);
            var counter = session.CountCalls(function).Unwrap();
            bool hasCounted = SpinWait.SpinUntil(() => counter.ReadCount().Unwrap() > 0, TimeSpan.FromSeconds(10));
            Assert.That(hasCounted, Is.True, $"The counter of session {i} didn't count.");
        }

        child.Memory.Write(stop, [1]).Unwrap();
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        Assert.That(exitCodes, Has.All.EqualTo(CodeFunctions.ReturnValue));
    }

    // A read returns the count before a call or after it, never the lower half of one and the upper half of the other.
    [TestCase(false)]
    [TestCase(true)]
    public void ReadCount_WhileACallCarriesIntoTheUpperHalf_ReadsBothHalvesOfOneCount(bool is32Bit)
    {
        const ulong Carried = 0x1_0000_0000;
        const int MaxDistance = 1_000;
        const int Rounds = 10_000;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = CodeFunctions.WriteFunction(child, is32Bit);
        var stop = CodeFunctions.Write(child, [0]);
        var caller = CodeFunctions.WriteCallerUntil(child, is32Bit, function, stop);
        using PatchSession session = new(child.Memory);
        var counter = session.CountCalls(function).Unwrap();
        var record = FindFirstRecord(child, function);
        using var thread = CodeThread.Start(child.Process, caller);

        for (int i = 0; i < Rounds; i++)
        {
            // Starts at a different distance from the full lower half each round, so that some reads hit the call that goes
            // past it.
            ulong start = Carried - 1 - (ulong)(i % MaxDistance);
            child.Memory.Write(record, BitConverter.GetBytes(start)).Unwrap();

            ulong count;
            do
            {
                count = counter.ReadCount().Unwrap();
                Assert.That(count, Is.InRange(start, Carried + int.MaxValue), $"Round {i} read a mixed count.");
            } while (count < Carried);
        }

        child.Memory.Write(stop, [1]).Unwrap();
        Assert.That(thread.WaitForExit(), Is.EqualTo(CodeFunctions.ReturnValue));
    }

    private static uint Call(FixtureChild child, Address function)
    {
        using var thread = CodeThread.Start(child.Process, function);
        return thread.WaitForExit();
    }

    // The first stub of a session is at the start of its 64 KB of memory and the first record at the end.
    private static Address FindFirstRecord(FixtureChild child, Address function)
    {
        return CodeFunctions.ReadJumpTarget(child, function) + 0x1_0000 - sizeof(ulong);
    }
}
