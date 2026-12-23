namespace AslHelp.Memory.Patching.Tests.Bodies;

/// <summary>
///     Counts the calls of a function in a record of 4 bytes.
/// </summary>
/// <remarks>
///     The code changes the flags, so it's only right for functions that don't read them before they set them.
/// </remarks>
internal sealed class CountBody : IStubBody
{
    public int RecordSize => sizeof(int);

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        writer.Emit(0xF0, 0xFF, 0x05); // lock inc dword [record]
        if (is64Bit)
        {
            writer.EmitRelative(record);
        }
        else
        {
            writer.EmitAbsolute(record);
        }
    }
}
