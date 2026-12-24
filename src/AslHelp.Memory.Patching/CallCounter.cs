using System;
using System.Buffers.Binary;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents the number of calls of a function since <see cref="PatchSession.CountCalls"/> patched it.
/// </summary>
public sealed class CallCounter
{
    private readonly IMemoryBytes _memory;
    private readonly Address _record;

    internal CallCounter(IMemoryBytes memory, Address record)
    {
        _memory = memory;
        _record = record;
    }

    /// <summary>
    ///     Reads the number of calls.
    /// </summary>
    /// <remarks>
    ///     The <see cref="PatchSession"/> releases the count when it is disposed. A read after that can fail or return
    ///     another number.
    /// </remarks>
    /// <returns>
    ///     The number of calls, or the error of the read.
    /// </returns>
    public Result<ulong> ReadCount()
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        if (_memory.Read(_record, bytes).TryUnwrapErr(out var error))
        {
            return error;
        }

        // Ignores the byte order of the layout, because the processor always writes the count in little-endian order.
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }
}
