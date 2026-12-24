using System;

namespace AslHelp.Memory.Patching.Tests.Bodies;

/// <summary>
///     Throws an exception after its first byte of code.
/// </summary>
/// <param name="exception">The exception.</param>
internal sealed class ThrowingBody(
    Exception exception) : IStubBody
{
    public int RecordSize => sizeof(int);

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        writer.Emit(0x90); // nop
        throw exception;
    }
}
