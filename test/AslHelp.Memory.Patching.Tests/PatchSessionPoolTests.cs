using AslHelp.Memory.Patching.Tests.Bodies;
using NUnit.Framework;
using System;
using static AslHelp.Memory.Patching.Tests.Fakes.SessionTarget;

namespace AslHelp.Memory.Patching.Tests;

[TestFixture]
public class PatchSessionPoolTests
{
    // The length of a body can depend on its addresses, so the pool sized for one attempt can be too small for the next.
    [Test]
    public void Install_BodyGrowsWithEachPool_AllocatesUntilItFits()
    {
        const int Length = 0x2_0000;

        var memory = CreateMemory();
        PatchSession session = new(memory);

        var patch = session.Install(Entry, new GrowingBody(Length / 2, Length, Length)).Unwrap();
        var target = ReadJumpTarget(memory, Entry);
        var jumpBack = ReadJumpTarget(memory, ThirdPool + HeaderLength + Length + StubRestLength - JumpLength);
        Address[] releasedBefore = [.. memory.Released];
        session.Dispose();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(releasedBefore, Is.EqualTo([FirstPool, SecondPool]));
            Assert.That(target, Is.EqualTo(ThirdPool + HeaderLength));
            Assert.That(jumpBack, Is.EqualTo(Entry + CopyLength));
            Assert.That(patch.Record, Is.GreaterThanOrEqualTo(ThirdPool + HeaderLength + Length + StubRestLength));
            Assert.That(memory.Released, Is.EqualTo([FirstPool, SecondPool, ThirdPool]));
            Assert.That(memory.Read(Entry, FunctionCode.Length), Is.EqualTo(FunctionCode));
        }
    }

    // A body that doesn't fit in the pool of an earlier patch gets its own. The earlier stub stays as it is, and later
    // patches still use the rest of its pool.
    [Test]
    public void Install_LargeBodyAfterASmallOne_LeavesTheFirstPoolUsable()
    {
        byte[] largeCode = new byte[0x1_0000];
        largeCode.AsSpan().Fill(0x90);
        var memory = CreateMemory();
        using PatchSession session = new(memory);
        SizedBody lastBody = new(8, 0x90);

        _ = session.Install(Entry, new SizedBody(0, 0x90)).Unwrap();
        byte[] firstStub = memory.Read(FirstPool, HeaderLength + 1 + StubRestLength);
        _ = session.Install(SecondEntry, new SizedBody(8, largeCode)).Unwrap();
        _ = session.Install(SecondEntry + EntrySpacing, lastBody).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Allocated, Is.EqualTo([FirstPool, SecondPool, ThirdPool]));
            Assert.That(memory.Released, Is.EqualTo([SecondPool]));
            Assert.That(ReadJumpTarget(memory, SecondEntry), Is.EqualTo(ThirdPool + HeaderLength));
            Assert.That(memory.Read(FirstPool, firstStub.Length), Is.EqualTo(firstStub));
            Assert.That(lastBody.Emitted, Is.EqualTo([(FirstStub + firstStub.Length, FirstPool + FirstRecordOffset)]));
        }
    }

    // The body has already run for the first pool when it throws. The new pool is released. The next patch starts where the
    // failed one would have been.
    [Test]
    public void Install_BodyThrowsInTheSecondPoolTried_TakesAndKeepsNothing()
    {
        // mov rax, [rip+0x70000000], which doesn't reach its operand from the first pool
        byte[] farCode = [0x48, 0x8B, 0x05, 0x00, 0x00, 0x00, 0x70, .. new byte[0x20]];
        var farEntry = Entry + 0x7000_0000;
        var memory = CreateMemory();
        memory.Add(farEntry, farCode);
        using PatchSession session = new(memory);
        SizedBody nextBody = new(4, 0x90);
        _ = session.Install(Entry, new SizedBody(4, 0x90)).Unwrap();

        Assert.That(() => session.Install(farEntry, new GrowingBody(1)), Throws.TypeOf<IndexOutOfRangeException>());
        _ = session.Install(SecondEntry, nextBody).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Allocated, Has.Count.EqualTo(2));
            Assert.That(memory.Released, Is.EqualTo([memory.Allocated[1]]));
            Assert.That(memory.Read(farEntry, farCode.Length), Is.EqualTo(farCode));
            Assert.That(nextBody.Emitted, Is.EqualTo([(FirstStub + 1 + StubRestLength + HeaderLength, FirstPool + SecondRecordOffset)]));
        }
    }

    // A stub without a body is only the copy and the jump back.
    [Test]
    public void Install_BodyWithoutCode_WritesTheCopyAndTheJump()
    {
        var memory = CreateMemory();
        using PatchSession session = new(memory);

        _ = session.Install(Entry, new SizedBody(0)).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memory.Calls[0], Is.EqualTo($"write {HeaderLength + StubRestLength} at {FirstPool}"));
            Assert.That(ReadJumpTarget(memory, Entry), Is.EqualTo(FirstStub));
            Assert.That(memory.Read(FirstStub, CopyLength), Is.EqualTo(FunctionCode.AsSpan(0, CopyLength).ToArray()));
            Assert.That(ReadJumpTarget(memory, FirstStub + CopyLength), Is.EqualTo(Entry + CopyLength));
        }
    }
}

// Writes nops. The first length is for the first call, the second length for the second call and so on.
file sealed class GrowingBody(
    params int[] lengths) : IStubBody
{
    private int _calls;

    public int RecordSize => sizeof(int);

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        byte[] code = new byte[lengths[_calls++]];
        code.AsSpan().Fill(0x90);
        writer.Emit(code);
    }
}
