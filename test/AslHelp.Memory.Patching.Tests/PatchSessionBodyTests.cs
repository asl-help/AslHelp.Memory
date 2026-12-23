using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Pools;
using AslHelp.Memory.Patching.Tests.Bodies;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class PatchSessionBodyTests
{
    // The code of a body depends on where it runs, so each pool that the session tries needs its own code.
    [Test]
    public void Install_BodyRunsPerPoolTried_GetsTheAddressesOfEachPool()
    {
        var memory = CreateMemory();
        var farEntry = Entry + 0x7000_0000;

        // mov rax, [rip+0x70000000], which doesn't reach its operand from the first pool
        memory.Add(farEntry, [0x48, 0x8B, 0x05, 0x00, 0x00, 0x00, 0x70, .. new byte[0x20]]);
        SizedBody body = new(4, 0x90);
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new SizedBody(4, 0x90)).Unwrap();
        var patch = session.Install(farEntry, body).Unwrap();

        var newPool = memory.Allocated[1];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                body.Emitted,
                Is.EqualTo(
                    [
                        (FirstStub + 1 + StubRestLength + HeaderLength, FirstPool + SecondRecordOffset),
                        (newPool + HeaderLength, newPool + FirstRecordOffset)
                    ]));
            Assert.That(patch.Record, Is.EqualTo(newPool + FirstRecordOffset));
        }
    }

    // The caller gets the exception of its own body. The session releases the pool it allocated for the body.
    [Test]
    public void Install_BodyThrows_LeavesTheEntryAndReleasesTheNewPool()
    {
        var memory = CreateMemory();
        InvalidOperationException exception = new();
        using PatchSession session = new(memory);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => session.Install(Entry, new ThrowingBody(exception)), Throws.Exception.SameAs(exception));
            Assert.That(memory.Calls, Is.EqualTo([$"release at {FirstPool}"]));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // The next patch goes to the place where the failed one would have been.
    [Test]
    public void Install_BodyThrowsInAnExistingPool_TakesNoSpace()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        InvalidOperationException exception = new();
        SizedBody body = new(4, 0x90);

        Assert.That(() => session.Install(SecondEntry, new ThrowingBody(exception)), Throws.Exception.SameAs(exception));
        _ = session.Install(SecondEntry, body).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Allocated, Is.EqualTo([FirstPool]));
            Assert.That(memory.Released, Is.Empty);
            Assert.That(body.Emitted, Is.EqualTo([(FirstStub + 18 + HeaderLength, FirstPool + SecondRecordOffset)]));
        }
    }

    // There is nothing to zero without a record.
    [Test]
    public void Install_RecordSizeZero_WritesNoRecord()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new SizedBody(0, 0x90)).Unwrap();

        Assert.That(memory.Calls.Take(2), Is.EqualTo([$"write {HeaderLength + 1 + StubRestLength} at {FirstPool}", "suspend"]));
    }

    // A body can use 8-byte atomic instructions on its record, whatever the sizes of the records before it.
    [Test]
    public void Install_RecordsOfDifferentSizes_KeepEveryRecordAlignedToEight()
    {
        const ulong PageSize = 0x1000;

        var memory = CreateMemory();
        using PatchSession session = new(memory);
        List<MemoryRange> records = [];
        List<Address> stubs = [];

        int[] sizes = [1, 12, 8, 0, 20];
        for (int i = 0; i < sizes.Length; i++)
        {
            SizedBody body = new(sizes[i], 0x90);
            var patch = session.Install(Entry + (i * EntrySpacing), body).Unwrap();
            records.Add(new(patch.Record, (ulong)sizes[i]));
            stubs.Add(body.Emitted[0].Code);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(records.Select(record => record.Start.Value % 8), Has.All.Zero);
            Assert.That(records[0].End, Is.LessThanOrEqualTo(FirstPool + PatchPool.DefaultSize));
            Assert.That(records.Skip(1).Zip(records, (next, previous) => next.End <= previous.Start), Has.All.True);
            Assert.That(
                stubs.Select(stub => (stub + StubRestLength).Value / PageSize),
                Has.All.LessThan(records[^1].Start.Value / PageSize));
        }
    }

    // A body of any length gets a pool that it fits in. The pool that was too small goes away again.
    [Test]
    public void Install_BodyLargerThanAPool_AllocatesAPoolAsBigAsNeeded()
    {
        byte[] code = new byte[0x1_0000];
        code.AsSpan().Fill(0x90);
        var memory = CreateMemory();
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new SizedBody(4, code)).Unwrap();
        Address[] releasedBefore = [.. memory.Released];
        byte[] written = memory.Read(SecondPool + HeaderLength, code.Length);
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(releasedBefore, Is.EqualTo([FirstPool]));
            Assert.That(written, Is.EqualTo(code));
            Assert.That(patch.Record, Is.EqualTo(SecondPool + PatchPool.DefaultSize + FirstRecordOffset));
            Assert.That(memory.Released, Is.EqualTo([FirstPool, SecondPool]));
        }
    }

    // A record of any size gets a pool that it fits in too.
    [Test]
    public void Install_RecordLargerThanAPool_AllocatesAPoolAsBigAsNeeded()
    {
        const int RecordSize = 0x2_0000;

        var memory = CreateMemory();
        using PatchSession session = new(memory);

        var patch = session.Install(Entry, new SizedBody(RecordSize, 0x90)).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Released, Is.EqualTo([FirstPool]));
            Assert.That(patch.Record, Is.EqualTo(SecondPool + 0x1_0000));
            Assert.That(memory.Calls, Has.Member($"write {RecordSize} at {patch.Record}"));
        }
    }

    // The second stub takes the place of the first one at the entry and goes on with it.
    [Test]
    public void Install_SameEntryTwice_RunsTheNewBodyFirst()
    {
        var memory = CreateMemory();
        SizedBody firstBody = new(0, 0x90);
        SizedBody secondBody = new(0, 0x90);
        PatchSession session = new(memory);

        _ = session.Install(Entry, firstBody).Unwrap();
        byte[] firstJump = memory.Read(Entry, 5);
        _ = session.Install(Entry, secondBody).Unwrap();
        var target = ReadJumpTarget(memory, Entry);
        var copiedTarget = ReadJumpTarget(memory, secondBody.Emitted[0].Code + 1);
        List<byte[]> restored = [];
        memory.RefusesWrite = address =>
        {
            if (address == Entry)
            {
                restored.Add(memory.Read(Entry, 5));
            }

            return false;
        };
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(target, Is.EqualTo(secondBody.Emitted[0].Code));
            Assert.That(copiedTarget, Is.EqualTo(firstBody.Emitted[0].Code));

            // The last write finds the first jump, because the write before it put that one back.
            Assert.That(restored, Has.Count.EqualTo(2));
            Assert.That(restored[^1], Is.EqualTo(firstJump));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }

    // The original bytes of the second patch are the first jump, so that is what a failed install puts back.
    [Test]
    public void Install_SecondInstallAtAnEntryFails_LeavesTheFirstPatchWorking()
    {
        var memory = CreateMemory();
        PatchSession session = new(memory);
        _ = session.Install(Entry, new CountBody()).Unwrap();
        byte[] firstJump = memory.Read(Entry, 5);
        int entryWrites = 0;
        memory.RefusesWrite = address => address == Entry && ++entryWrites == 1;

        var error = session.Install(Entry, new CountBody()).UnwrapErr();
        byte[] entry = memory.Read(Entry, 5);
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(error, Is.EqualTo(new UnwritableError(Entry, 5)));
            Assert.That(entry, Is.EqualTo(firstJump));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
            Assert.That(memory.Released, Is.EqualTo(memory.Allocated));
        }
    }
}
