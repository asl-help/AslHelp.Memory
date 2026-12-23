using System.Collections.Generic;

namespace AslHelp.Memory.Patching.Tests.Bodies;

/// <summary>
///     Writes given code, uses a record of a given size and remembers the addresses it was written for.
/// </summary>
/// <param name="recordSize">The number of bytes in the record.</param>
/// <param name="code">The code.</param>
internal sealed class SizedBody(
    int recordSize,
    params byte[] code) : IStubBody
{
    /// <summary>
    ///     Gets the address of the code and of the record for every call of <see cref="Emit"/>.
    /// </summary>
    public List<(Address Code, Address Record)> Emitted { get; } = [];

    public int RecordSize => recordSize;

    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        Emitted.Add((writer.Next, record));
        writer.Emit(code);
    }
}
