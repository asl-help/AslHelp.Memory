using System;

namespace AslHelp.Memory.Patching.Tests.Bodies;

/// <summary>
///     Writes a nop and runs a callback in the middle of the install.
/// </summary>
/// <param name="callback">The callback.</param>
internal sealed class CallbackBody(
    Action callback) : IStubBody
{
    public int RecordSize => 0;

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        callback();
        writer.Emit(0x90); // nop
    }
}
