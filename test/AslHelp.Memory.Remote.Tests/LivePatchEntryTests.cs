using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Tests.Bodies;
using NUnit.Framework;
using System;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LivePatchEntryTests
{
    // The copy is at another address, so its operand is encoded again for the same global.
    [Test]
    public void Install_EntryWithARipRelativeOperand_ReadsTheSameGlobal()
    {
        const int GlobalOffset = 0x100;
        const int Value = 1234;

        using var child = FixtureChild.Start();

        // mov eax, [rip+0xFA] / ret
        var function = CodeFunctions.Write(child, [0x8B, 0x05, GlobalOffset - 6, 0, 0, 0, 0xC3]);
        child.Memory.Write(function + GlobalOffset, BitConverter.GetBytes(Value)).Unwrap();
        using PatchSession session = new(child.Memory);

        var patch = session.Install(function, new CountBody()).Unwrap();

        AssertCall(child, patch, Value);
    }

    // The called function returns to the copy. A return address can be on a stack without a thread in the pool, so the
    // pool stays allocated.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_EntryWithACall_ReturnsThroughTheCopyAndKeepsThePool(bool is32Bit)
    {
        const int CalledOffset = 0x10;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();

        // call function+0x10 / ret
        byte[] code = [0xE8, CalledOffset - 5, 0, 0, 0, .. CodeFunctions.Return(is32Bit)];
        var function = CodeFunctions.Write(child, code);

        // mov eax, 42 / ret
        child.Memory.Write(function + CalledOffset, [0xB8, CodeFunctions.ReturnValue, 0, 0, 0, 0xC3]).Unwrap();
        PatchSession session = new(child.Memory);

        var patch = session.Install(function, new CountBody()).Unwrap();

        AssertCall(child, patch, CodeFunctions.ReturnValue);
        session.Dispose();
        byte[] restored = new byte[code.Length];
        child.Memory.Read(function, restored).Unwrap();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(restored, Is.EqualTo(code));
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(1));
        }
    }

    // A short branch in the copy doesn't reach the function any more, so it's encoded as a near branch.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_EntryWithAShortBranch_TakesTheBranch(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            0x31, 0xC0,                            // xor eax, eax
            0x74, 0x06,                            // jz +6
            0xB8, 0x01, 0, 0, 0,                   // mov eax, 1
            0x90,                                  // nop
            0x83, 0xC0, CodeFunctions.ReturnValue, // add eax, 42
            .. CodeFunctions.Return(is32Bit)
        ];
        var function = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);

        var patch = session.Install(function, new CountBody()).Unwrap();

        AssertCall(child, patch, CodeFunctions.ReturnValue);
    }

    // The jump overwrites the instruction that the thread would run next, so the thread continues in the copy and
    // returns from there.
    [TestCase(false)]
    [TestCase(true)]
    public void Install_ThreadInTheDisplacedInstructions_ContinuesInTheCopy(bool is32Bit)
    {
        const int LoopOffset = 2;
        const int NearBranchLength = 6;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            0x31, 0xC0,                      // xor eax, eax
            0x74, 0xFE,                      // jz to itself
            0xB0, CodeFunctions.ReturnValue, // mov al, 42
            .. CodeFunctions.Return(is32Bit)
        ];
        var function = CodeFunctions.Write(child, code);
        using var thread = CodeThread.Start(child.Process, function);
        ThreadProbe.SuspendAt(child, is32Bit, function + LoopOffset, thread).Dispose();
        using PatchSession session = new(child.Memory);

        var patch = session.Install(function, new CountBody()).Unwrap();

        Address moved;
        using (var suspension = child.Memory.SuspendThreads().Unwrap())
        {
            moved = ThreadProbe.InstructionPointers(child.Process, is32Bit && Environment.Is64BitProcess)[thread.Id];

            // Ends the loop, because nothing in the function does.
            suspension.MoveThreads(moved, moved + NearBranchLength).Unwrap();
        }

        byte[] branch = new byte[NearBranchLength];
        child.Memory.Read(moved, branch).Unwrap();
        using (Assert.EnterMultipleScope())
        {
            // jz to itself
            Assert.That(branch, Is.EqualTo([0x0F, 0x84, 0xFA, 0xFF, 0xFF, 0xFF]));
            Assert.That(moved, Is.GreaterThan(CodeFunctions.ReadJumpTarget(child, function)));
            Assert.That(thread.WaitForExit(), Is.EqualTo(CodeFunctions.ReturnValue));
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.Zero);
        }
    }

    private static void AssertCall(FixtureChild child, CodePatch patch, int returnValue)
    {
        using var thread = CodeThread.Start(child.Process, patch.Entry);
        uint exitCode = thread.WaitForExit();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(returnValue));
            Assert.That(CodeFunctions.ReadInt32(child, patch.Record), Is.EqualTo(1));
        }
    }
}
