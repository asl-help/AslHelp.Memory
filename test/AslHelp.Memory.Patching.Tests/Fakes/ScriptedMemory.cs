using System;
using System.Collections.Generic;

namespace AslHelp.Memory.Patching.Tests.Fakes;

/// <summary>
///     Serves the record of a capture, whose word can change from one read to the next.
/// </summary>
/// <param name="record">The address of the word. The values start 8 bytes after it.</param>
/// <param name="values">The bytes after the word.</param>
/// <param name="words">The result of each read of the word. The last one repeats.</param>
internal sealed class ScriptedMemory(
    Address record,
    byte[] values,
    params Result<ulong>[] words) : IMemoryBytes
{
    private readonly Queue<Result<ulong>> _words = new(words);

    /// <summary>
    ///     Gets the number of reads of the values.
    /// </summary>
    public int ValueReads { get; private set; }

    /// <summary>
    ///     Gets the number of reads of the word.
    /// </summary>
    public int WordReads { get; private set; }

    public Result Read(Address address, Span<byte> buffer)
    {
        if (address != record)
        {
            ValueReads++;
            values.AsSpan((int)(address - record) - sizeof(ulong), buffer.Length).CopyTo(buffer);
            return Result.Ok();
        }

        WordReads++;
        var next = _words.Count > 1 ? _words.Dequeue() : _words.Peek();
        if (!next.TryUnwrap(out ulong word, out var error))
        {
            return error;
        }

        BitConverter.GetBytes(word).CopyTo(buffer);
        return Result.Ok();
    }
}
