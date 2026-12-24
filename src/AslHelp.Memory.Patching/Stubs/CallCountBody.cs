namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Adds 1 to the 64-bit integer in the record on every call.
/// </summary>
internal sealed class CallCountBody : IStubBody
{
    /// <inheritdoc/>
    public int RecordSize => sizeof(ulong);

    /// <inheritdoc/>
    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        // Saves the flags around the count, because the function can read a flag that its caller set.
        writer.Emit(0x9C);                       // pushf
        if (is64Bit)
        {
            writer.Emit(0xF0, 0x48, 0xFF, 0x05); // lock inc qword [record]
            writer.EmitRelative(record);
        }
        else
        {
            EmitExchange(writer, record);
        }

        writer.Emit(0x9D);                       // popf
    }

    // Writes both halves at once with cmpxchg8b. An add and an adc in memory would let a reader see the new
    // lower half with the old upper half.
    private static void EmitExchange(CodeWriter writer, Address record)
    {
        writer.Emit(0x50);                   // push eax
        writer.Emit(0x53);                   // push ebx
        writer.Emit(0x51);                   // push ecx
        writer.Emit(0x52);                   // push edx
        writer.Emit(0xA1);                   // mov eax, [record]
        writer.EmitAbsolute(record);
        writer.Emit(0x8B, 0x15);             // mov edx, [record + 4]
        writer.EmitAbsolute(record + sizeof(uint));

        // Starts the next try here, because a failed exchange loads the current count into edx:eax.
        int retryOffset = writer.Length;
        writer.Emit(0x8B, 0xD8);             // mov ebx, eax
        writer.Emit(0x8B, 0xCA);             // mov ecx, edx
        writer.Emit(0x83, 0xC3, 0x01);       // add ebx, 1
        writer.Emit(0x83, 0xD1, 0x00);       // adc ecx, 0
        writer.Emit(0xF0, 0x0F, 0xC7, 0x0D); // lock cmpxchg8b [record]
        writer.EmitAbsolute(record);
        writer.Emit(0x75);                   // jne retry
        writer.Emit(unchecked((byte)(retryOffset - (writer.Length + 1))));

        writer.Emit(0x5A);                   // pop edx
        writer.Emit(0x59);                   // pop ecx
        writer.Emit(0x5B);                   // pop ebx
        writer.Emit(0x58);                   // pop eax
    }
}
