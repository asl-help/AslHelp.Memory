using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Bodies;
using AslHelp.Memory.Patching.Tests.Relocation;
using Iced.Intel;
using NUnit.Framework;
using System;

namespace AslHelp.Memory.Patching.Tests.Stubs;

[TestFixture]
public class StubAssemblerTests
{
    private static readonly Address _entry = new(0x1000);
    private static readonly MemoryRange _record = new(new Address(0x8FF8), sizeof(int));
    private static readonly Address _stub = new(0x8000);

    // A stub runs the body and the copy and goes on after the displaced instructions.
    [Test]
    public void Assemble_X64_DecodesAsBodyThenCopyThenJump()
    {
        // mov [rsp+8], rbx / ret
        byte[] code = [0x48, 0x89, 0x5C, 0x24, 0x08, 0xC3];

        var stub = StubAssembler.Assemble(code, _entry, _stub, _record, new CountBody(), is64Bit: true).Unwrap();
        var instructions = IcedDecoding.DecodeAll(stub.Code, _stub.Value, is64Bit: true, 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(instructions[0].Code, Is.EqualTo(Code.Inc_rm32));
            Assert.That(instructions[0].HasLockPrefix, Is.True);
            Assert.That(instructions[0].IPRelativeMemoryAddress, Is.EqualTo(_record.Start.Value));
            Assert.That(instructions[1].IP, Is.EqualTo((_stub + stub.CopyOffset).Value));
            Assert.That(instructions[1].Code, Is.EqualTo(Code.Mov_rm64_r64));
            Assert.That(instructions[2].Code, Is.EqualTo(Code.Jmp_rel32_64));
            Assert.That(instructions[2].NearBranchTarget, Is.EqualTo((_entry + 5).Value));
            Assert.That(instructions[2].NextIP, Is.EqualTo((_stub + stub.Code.Length).Value));
        }
    }

    // A 32-bit body refers to its record with an absolute address.
    [Test]
    public void Assemble_X86_DecodesAsBodyThenCopyThenJump()
    {
        // push ebp / mov ebp, esp / sub esp, 8
        byte[] code = [0x55, 0x8B, 0xEC, 0x83, 0xEC, 0x08];
        Mnemonic[] expected = [Mnemonic.Inc, Mnemonic.Push, Mnemonic.Mov, Mnemonic.Sub, Mnemonic.Jmp];

        var stub = StubAssembler.Assemble(code, _entry, _stub, _record, new CountBody(), is64Bit: false).Unwrap();
        var instructions = IcedDecoding.DecodeAll(stub.Code, _stub.Value, is64Bit: false, 5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Array.ConvertAll(instructions, instruction => instruction.Mnemonic), Is.EqualTo(expected));
            Assert.That(instructions[0].HasLockPrefix, Is.True);
            Assert.That(instructions[0].MemoryDisplacement32, Is.EqualTo((uint)_record.Start.Value));
            Assert.That(instructions[1].IP, Is.EqualTo((_stub + stub.CopyOffset).Value));
            Assert.That(instructions[4].NearBranchTarget, Is.EqualTo((_entry + 6).Value));
        }
    }

    // A return address of a call in the body points into the stub. Code that can't be decoded could have a call too.
    [TestCase(new byte[] { 0x90, 0xE8, 0, 0, 0, 0, 0x90 }, true, true)] // nop / call / nop
    [TestCase(new byte[] { 0x90, 0xFF, 0xD0 }, false, true)]            // nop / call eax
    [TestCase(new byte[] { 0x90, 0x06 }, true, true)]                   // nop, then push es, which x64 doesn't have
    [TestCase(new byte[] { 0x90, 0x06 }, false, false)]                 // nop / push es
    [TestCase(new byte[] { 0x90, 0xB8, 0 }, true, true)]                // nop, then a mov eax that is cut off
    [TestCase(new byte[] { 0xB8, 0xE8, 0, 0, 0 }, true, false)]         // mov eax, 0xE8
    [TestCase(new byte[0], true, false)]
    public void Assemble_BodyWithACall_MarksTheStub(byte[] body, bool is64Bit, bool expected)
    {
        // push rbx / sub esp, 8 / ret
        byte[] code = [0x53, 0x83, 0xEC, 0x08, 0x90, 0xC3];

        var stub = StubAssembler.Assemble(code, _entry, _stub, _record, new SizedBody(0, body), is64Bit).Unwrap();

        Assert.That(stub.KeepsReturnAddresses, Is.EqualTo(expected));
    }

    // A body with a ret can be the code that a replaced return address goes to.
    [TestCase(new byte[] { 0xEB, 0x01, 0xC3, 0x90 }, true)]             // jmp +1 / ret / nop
    [TestCase(new byte[] { 0xEB, 0x03, 0xC2, 0x04, 0x00, 0x90 }, true)] // jmp +3 / ret 4 / nop
    [TestCase(new byte[] { 0xB8, 0xC3, 0, 0, 0 }, false)]               // mov eax, 0xC3
    public void Assemble_BodyWithAReturn_MarksTheStub(byte[] body, bool expected)
    {
        // push rbx / sub esp, 8 / ret
        byte[] code = [0x53, 0x83, 0xEC, 0x08, 0x90, 0xC3];

        var stub = StubAssembler.Assemble(code, _entry, _stub, _record, new SizedBody(0, body), is64Bit: true).Unwrap();

        Assert.That(stub.KeepsReturnAddresses, Is.EqualTo(expected));
    }

    // The return address of a running call goes to the exit code in the body.
    [TestCase(false)]
    [TestCase(true)]
    public void Assemble_ReturnCaptureBody_MarksTheStub(bool is64Bit)
    {
        // push rbx / sub esp, 8 / ret
        byte[] code = [0x53, 0x83, 0xEC, 0x08, 0x90, 0xC3];
        ReturnCaptureBody body = new(ReturnCaptureLayout.Create(ReturnValue.InRegister(4), is64Bit).Unwrap());
        MemoryRange record = new(_record.Start, (ulong)body.RecordSize);

        var stub = StubAssembler.Assemble(code, _entry, _stub, record, body, is64Bit).Unwrap();

        Assert.That(stub.KeepsReturnAddresses, Is.True);
    }

    // Data after a jump can decode together with the start of the code behind it, which hides a call there. That can't
    // happen when every branch goes to a decoded instruction.
    [TestCase(new byte[] { 0xEB, 0x01, 0xB8, 0xFF, 0xD0, 0x90, 0x90 }, true)]        // jmp +1 / data / call rax / nops
    [TestCase(new byte[] { 0x74, 0x01, 0xB8, 0xFF, 0xD0, 0x90, 0x90 }, true)]        // je +1 / data / call rax / nops
    [TestCase(new byte[] { 0xFF, 0xE0, 0xB8, 0xFF, 0xD0, 0x90, 0x90 }, true)]        // jmp rax / data / call rax / nops
    [TestCase(new byte[] { 0xEB, 0x01, 0x90, 0xFF, 0xC9, 0x75, 0xFC, 0x90 }, false)] // jmp +1 / nop / dec ecx / jne -4 / nop
    [TestCase(new byte[] { 0x85, 0xC9, 0x74, 0x01, 0x90 }, false)]                   // test ecx, ecx / je to the copy / nop
    public void Assemble_BodyWithABranch_MarksTheStubWhenACallCanHide(byte[] body, bool expected)
    {
        // push rbx / sub esp, 8 / ret
        byte[] code = [0x53, 0x83, 0xEC, 0x08, 0x90, 0xC3];

        var stub = StubAssembler.Assemble(code, _entry, _stub, _record, new SizedBody(0, body), is64Bit: true).Unwrap();

        Assert.That(stub.KeepsReturnAddresses, Is.EqualTo(expected));
    }

    // A branch in the copy can go past the return, and the code there continues in the function.
    [Test]
    public void Assemble_CopyEndingInAReturn_AppendsTheJumpBack()
    {
        // test ecx, ecx / je +1 / ret / nop
        byte[] code = [0x85, 0xC9, 0x74, 0x01, 0xC3, 0x90];

        var stub = StubAssembler.Assemble(code, _entry, _stub, _record, new CountBody(), is64Bit: true).Unwrap();
        var instructions = IcedDecoding.DecodeAll(stub.Code, _stub.Value, is64Bit: true, 5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(instructions[3].Mnemonic, Is.EqualTo(Mnemonic.Ret));
            Assert.That(instructions[4].Mnemonic, Is.EqualTo(Mnemonic.Jmp));
            Assert.That(instructions[4].NearBranchTarget, Is.EqualTo((_entry + 5).Value));
        }
    }

    // The error of the relocation comes back as it is, because a caller branches on it.
    [Test]
    public void Assemble_EntryThatCantBeCopied_ReturnsTheRelocationError()
    {
        // ret, with other code right after it
        byte[] code = [0xC3, 0x55, 0x8B, 0xEC, 0x5D, 0xC3];

        var result = StubAssembler.Assemble(code, _entry, _stub, _record, new CountBody(), is64Bit: true);

        Assert.That(result.UnwrapErr(), Is.EqualTo(new FunctionTooShortError(_entry, 1)));
    }

    // The jump at the entry is 5 bytes long in both directions.
    [TestCase(0x8000)]
    [TestCase(0x100)]
    public void AssembleJump_ATarget_DecodesAsAJumpToIt(long target)
    {
        byte[] jump = StubAssembler.AssembleJump(_entry, new((ulong)target));
        var instruction = IcedDecoding.Decode(jump, _entry.Value, is64Bit: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(jump, Has.Length.EqualTo(5));
            Assert.That(instruction.NearBranchTarget, Is.EqualTo((ulong)target));
        }
    }
}
