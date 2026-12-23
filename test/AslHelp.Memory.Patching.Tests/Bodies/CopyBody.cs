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
        writer.Emit(0x50);           // push rax
        if (is64Bit)
        {
            writer.Emit(0x8B, 0x05); // mov eax, [source]
            writer.EmitRelative(source);
            writer.Emit(0x89, 0x05); // mov [record], eax
            writer.EmitRelative(record);
        }
        else
        {
            writer.Emit(0xA1);       // mov eax, [source]
            writer.EmitAbsolute(source);
            writer.Emit(0xA3);       // mov [record], eax
            writer.EmitAbsolute(record);
        }

        writer.Emit(0x58);           // pop rax
    }
}
