using System;

namespace AslHelp.Memory.Patching.Tests.Bodies;

/// <summary>
///     Copies 4 bytes of the process to a record on every call of a function.
/// </summary>
/// <param name="source">The address of the bytes.</param>
internal sealed class CopyBody(
    Address source) : IStubBody
{
    public int RecordSize => sizeof(int);

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        // Uses the same opcodes in x86 and x64 code, because only the form of the address after them differs.
        Action<Address> emitOperand = is64Bit ? writer.EmitRelative : writer.EmitAbsolute;

        writer.Emit(0x50);       // push rax
        writer.Emit(0x8B, 0x05); // mov eax, [source]
        emitOperand(source);
        writer.Emit(0x89, 0x05); // mov [record], eax
        emitOperand(record);
        writer.Emit(0x58);       // pop rax
    }
}
