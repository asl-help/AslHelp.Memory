using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class Wow64PatcherTests
{
    private const int Size = 0x1000;

    // The memory is in the user space of the 32-bit child, which ends at 2 GB.
    [Test]
    public void Allocate_Child32Bit_ReturnsMemoryBelow2GB()
    {
        using var child = FixtureChild.Start32Bit();
        var near = child.Memory.MainModule.Unwrap().Range.Start;

        var allocation = child.Memory.Allocate(near, Size).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(allocation, Is.Not.EqualTo(Address.Zero));
            Assert.That((allocation + Size).Value, Is.LessThanOrEqualTo(0x8000_0000));
            Assert.That(Math.Abs(allocation - near), Is.LessThanOrEqualTo(int.MaxValue));
        }
    }

    // The last block below 2 GB is taken for an address there, and every byte of it can be written.
    [Test]
    public void Allocate_Child32BitNearTheEndOfUserMemory_ReturnsMemoryBelow2GB()
    {
        const int Large = 0x1_0001;

        using var child = FixtureChild.Start32Bit();

        var allocation = child.Memory.Allocate(new(0x7FFF_0000), Large).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((allocation + Large).Value, Is.LessThanOrEqualTo(0x7FFF_0000));
            Assert.That(child.Memory.Write(allocation + Large - 1, [0xC3]).IsOk, Is.True);
        }
    }

    // The 32-bit instruction pointer is compared, not the one of the 64-bit code that WOW64 runs the thread in.
    [Test]
    public void IsAnyThreadIn_Child32BitThreadInTheRange_ReturnsTrue()
    {
        using var child = FixtureChild.Start32Bit();
        var block = child.Memory.Allocate(child.Tick, Size).Unwrap();

        // Writes a jump to itself, so a thread that a failed test leaves there does nothing until the child ends.
        child.Memory.Write(block, [0xEB, 0xFE]).Unwrap();

        using var suspension = child.Memory.SuspendThreads().Unwrap();
        var address = ThreadProbe.InstructionPointers(child.Process, Environment.Is64BitProcess).Values.First();

        suspension.MoveThreads(address, block).Unwrap();
        var inside = suspension.IsAnyThreadIn(new(block, Size));
        var after = suspension.IsAnyThreadIn(new(block + Size, Size));
        suspension.MoveThreads(block, address).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(inside.Unwrap(), Is.True);
            Assert.That(after.Unwrap(), Is.False);
        }
    }

    // The 32-bit instruction pointer is moved, not the one of the 64-bit code that WOW64 runs the thread in.
    [Test]
    public void MoveThreads_Child32Bit_SetsItsInstructionPointer()
    {
        using var child = FixtureChild.Start32Bit();
        bool isWow64 = Environment.Is64BitProcess;
        var block = child.Memory.Allocate(child.Tick, Size).Unwrap();

        // Writes a jump to itself, so a thread that a failed test leaves there does nothing until the child ends.
        child.Memory.Write(block, [0xEB, 0xFE]).Unwrap();

        using var suspension = child.Memory.SuspendThreads().Unwrap();
        var before = ThreadProbe.InstructionPointers(child.Process, isWow64);
        var address = before.Values.First();

        var move = suspension.MoveThreads(address, block);
        var after = ThreadProbe.InstructionPointers(child.Process, isWow64);
        suspension.MoveThreads(block, address).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(move.IsOk, Is.True);
            Assert.That(after, Is.EqualTo(before.ToDictionary(pair => pair.Key, pair => pair.Value == address ? block : pair.Value)));
        }
    }

    // Every thread of a 32-bit child is suspended once, and Dispose resumes it.
    [Test]
    public void SuspendThreads_Child32Bit_SuspendsEveryThread()
    {
        using var child = FixtureChild.Start32Bit();
        var suspension = child.Memory.SuspendThreads().Unwrap();
        var during = ThreadProbe.SuspendCounts(child.Process);

        suspension.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(during.Values, Has.All.EqualTo(1));
            Assert.That(ThreadProbe.SuspendCounts(child.Process).Values, Has.All.Zero);
        }
    }
}
