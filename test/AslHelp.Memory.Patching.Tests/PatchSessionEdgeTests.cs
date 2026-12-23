using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Tests.Bodies;
using AslHelp.Memory.Patching.Tests.Fakes;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class PatchSessionEdgeTests
{
    // The length of the CountBody code at the start of a stub, in front of the copy.
    private const int BodyLength = 7;

    // A branch can take a thread into the middle of an instruction. The jump overwrites the bytes it would run next there.
    [TestCase(new byte[] { 0x74, 0x01, 0xF0, 0x0F, 0xB1, 0x0A }, 3, 7)]             // cmpxchg in lock cmpxchg [rdx], ecx
    [TestCase(new byte[] { 0x74, 0x01, 0x2E, 0x74, 0x10 }, 3, 6)]                   // je without its cs prefix
    [TestCase(new byte[] { 0x74, 0x02, 0x48, 0xC7, 0xC0, 1, 0, 0, 0 }, 4, 8)]       // rol in mov rax, 1
    [TestCase(new byte[] { 0x74, 0x01, 0xB8, 0x90, 0x90, 0x90, 0x90, 0xC3 }, 4, 8)] // second nop in mov eax, 0x90909090
    public void Install_ThreadAtABranchTargetInsideAnInstruction_MovesItToTheSameByteOfTheCopy(byte[] code, int oldOffset, int newOffset)
    {
        var memory = CreateMemory(code);
        memory.Threads.InstructionPointers.Add(Entry + oldOffset);
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();

        Assert.That(memory.Threads.InstructionPointers, Is.EqualTo([FirstStub + BodyLength + newOffset]));
    }

    // The last displaced instruction can start at the last byte of the jump. The code after the displaced bytes is still
    // there, so a thread at its first byte stays.
    [Test]
    public void Install_ThreadsAroundTheEndOfTheDisplacedBytes_MovesTheOneInFrontOfIt()
    {
        // 4 nops / mov eax, 1 / ret
        var memory = CreateMemory([0x90, 0x90, 0x90, 0x90, 0xB8, 1, 0, 0, 0, 0xC3]);
        memory.Threads.InstructionPointers.AddRange([Entry + 4, Entry + 9]);
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new CountBody()).Unwrap();

        Assert.That(memory.Threads.InstructionPointers, Is.EqualTo([FirstStub + BodyLength + 4, Entry + 9]));
    }

    // The jump also covers the padding after a function under 5 bytes. Dispose puts that back too.
    [TestCase(new byte[] { 0xC3, 0xCC, 0xCC, 0xCC, 0xCC })]
    [TestCase(new byte[] { 0x33, 0xC0, 0xC3, 0x90, 0x90 })]
    public void Dispose_FunctionEndingInPadding_RestoresThePadding(byte[] code)
    {
        var memory = CreateMemory(code);
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        byte jump = memory.Read(Entry, 1)[0];

        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(jump, Is.EqualTo(0xE9));
            Assert.That(memory.Read(Entry, 5), Is.EqualTo(code));
        }
    }

    // Fewer bytes than a jump needs can be left in front of a page that isn't mapped.
    [Test]
    public void Install_LessThanAJumpInFrontOfAnUnreadablePage_ReturnsTheRelocationError()
    {
        PatcherMemory memory = new(MemoryLayouts.X64);
        Address returning = new(0x1_0000_0FFE);
        Address truncated = new(0x1_0000_1FFE);
        memory.Add(returning, [0xC3, 0xCC]);
        memory.Add(truncated, [0x53, 0x48]);
        using PatchSession session = new(memory);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(session.Install(returning, new CountBody()).UnwrapErr(), Is.EqualTo(new FunctionTooShortError(returning, 1)));
            Assert.That(session.Install(truncated, new CountBody()).UnwrapErr(), Is.EqualTo(new UndecodableInstructionError(truncated + 1)));
        }
    }

    // A process never jumps to a stub that isn't complete. A retry uses the same space.
    [TestCase(FirstRecordOffset)]
    [TestCase(0)]
    public void Install_WriteToThePoolFails_LeavesTheEntryAloneAndUsesTheSameSpaceAgain(int offset)
    {
        var memory = CreateMemory();
        memory.RefusesWrite = address => address == FirstPool + offset;
        using PatchSession session = new(memory);

        var error = session.Install(Entry, new CountBody()).UnwrapErr();
        byte[] entry = memory.Read(Entry, FunctionCode.Length);
        memory.RefusesWrite = _ => false;
        _ = session.Install(Entry, new CountBody()).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error, Is.TypeOf<UnwritableError>());
            Assert.That(entry, Is.EqualTo(FunctionCode));
            Assert.That(memory.Allocated, Is.EqualTo([FirstPool]));
            Assert.That(ReadStub(memory, Entry), Is.EqualTo((FirstStub, FirstPool + FirstRecordOffset)));
        }
    }

    // The session only allocates another pool once the last pool is full. Code and records are on separate pages. Every patch
    // has bytes of its own.
    [TestCase(0x1000)]
    [TestCase(0x4000)]
    public void Install_MorePatchesThanAPoolHolds_FillsASecondPoolWithoutOverlaps(int pageSize)
    {
        const int Functions = 1_500;
        const int StubLength = HeaderLength + BodyLength + StubRestLength;

        PatcherMemory memory = new(new PagedLayout(pageSize));
        byte[] functions = new byte[Functions * EntrySpacing];
        for (int i = 0; i < Functions; i++)
        {
            FunctionCode.CopyTo(functions, i * EntrySpacing);
        }

        memory.Add(Entry, [.. functions]);
        PatchSession session = new(memory);
        List<Address> stubs = [];
        List<Address> records = [];
        for (int i = 0; i < Functions; i++)
        {
            var entry = Entry + (i * EntrySpacing);
            _ = session.Install(entry, new CountBody()).Unwrap();
            var (stub, record) = ReadStub(memory, entry);
            stubs.Add(stub - HeaderLength);
            records.Add(record);
        }

        int poolCount = memory.Allocated.Count;
        ulong[] codePages = [.. stubs.SelectMany(stub => new[] { stub.Value / (ulong)pageSize, (stub.Value + StubLength - 1) / (ulong)pageSize })];
        ulong[] sortedStubs = [.. stubs.Select(stub => stub.Value).OrderBy(address => address)];
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(poolCount, Is.EqualTo(2));
            Assert.That(codePages.Intersect(records.Select(record => record.Value / (ulong)pageSize)), Is.Empty);
            Assert.That(records.Distinct().Count(), Is.EqualTo(Functions));
            Assert.That(sortedStubs.Zip(sortedStubs.Skip(1), (first, second) => second - first).Min(), Is.EqualTo(StubLength));
            Assert.That(memory.Read(Entry, functions.Length), Is.EqualTo(functions));
            Assert.That(memory.Released, Is.EquivalentTo(memory.Allocated));
        }
    }

    // A session that couldn't restore its functions yet is disposed all the same.
    [Test]
    public void Install_AfterADisposeWithoutSuspension_ReturnsAnErrorAndLeavesTheRestToDispose()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        memory.SuspendError = new ThreadNotSuspendedError(7);
        session.Dispose();
        memory.SuspendError = null;

        var result = session.Install(Entry, new CountBody());
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.UnwrapErr(), Is.EqualTo(PatchError.SessionDisposed()));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // The retry finds the jump that the failed install left behind and takes it for the original code. Dispose still
    // restores the code from before both, even when it needs a second attempt.
    [Test]
    public void Dispose_RestoreFailsAfterARetriedInstall_RestoresTheOriginalCodeNextTime()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        memory.Threads.MoveError = new ThreadNotSuspendedError(7);
        int writes = 0;
        memory.RefusesWrite = address => address == Entry && ++writes == 2;
        _ = session.Install(Entry, new CountBody()).UnwrapErr();
        memory.Threads.MoveError = null;
        _ = session.Install(Entry, new CountBody()).Unwrap();

        memory.RefusesWrite = address => address == Entry;
        session.Dispose();
        int releasedBefore = memory.Released.Count;
        memory.RefusesWrite = _ => false;
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(releasedBefore, Is.Zero);
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // A pool stays in the session until its release succeeds.
    [Test]
    public void Dispose_ReleaseFails_ReleasesThePoolNextTime()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        memory.ReleaseError = new UnwritableError(FirstPool, 0);

        session.Dispose();
        int releasedBefore = memory.Released.Count;
        memory.ReleaseError = null;
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(releasedBefore, Is.Zero);
            Assert.That(memory.Released, Is.EqualTo([FirstPool]));
        }
    }

    // Follows the jump at the entry to the stub, which starts with a lock inc of the record.
    private static (Address Stub, Address Record) ReadStub(PatcherMemory memory, Address entry)
    {
        var stub = ReadJumpTarget(memory, entry);
        var record = stub + BodyLength + BitConverter.ToInt32(memory.Read(stub, BodyLength), 3);
        return (stub, record);
    }
}

file sealed class PagedLayout(
    int pageSize) : MemoryLayout<ulong>(ByteOrder.LittleEndian)
{
    public override int PageSize { get; } = pageSize;
}
