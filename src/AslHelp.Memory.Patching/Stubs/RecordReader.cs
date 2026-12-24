using AslHelp.Memory.Patching.Errors;
using System;
using System.Buffers.Binary;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Reads the values that <see cref="RecordCode"/> stores in a record.
/// </summary>
/// <typeparam name="T">The type of the result.</typeparam>
/// <param name="memory">The memory of the process.</param>
/// <param name="record">The address of the record.</param>
/// <param name="valuesSize">The number of bytes to read after the word.</param>
/// <param name="create">Creates the result from the number of the store and the bytes.</param>
internal sealed class RecordReader<T>(
    IMemoryBytes memory,
    Address record,
    int valuesSize,
    Func<ulong, byte[], T> create)
    where T : class
{
    private const int MaxReads = 8;

    private T? _last;
    private ulong _lastNumber;

    /// <summary>
    ///     Reads the values of the latest store.
    /// </summary>
    /// <returns>
    ///     The result, which is the same instance until the next store, or <see langword="null"/> if there was none. A
    ///     <see cref="CaptureInProgressError"/> if the values were being written in each try, or the error of the read.
    /// </returns>
    public Result<T?> Read()
    {
        byte[]? values = null;
        for (int i = 0; i < MaxReads; i++)
        {
            if (!ReadWord().TryUnwrap(out ulong word, out var error))
            {
                return error;
            }

            if (word == 0)
            {
                return Result.Ok<T?>(null);
            }

            // The lowest bit is set while a call writes the values.
            if ((word & 1) != 0)
            {
                continue;
            }

            ulong number = word >> 1;
            if (_lastNumber == number)
            {
                return _last;
            }

            values ??= new byte[valuesSize];
            if (memory.Read(record + RecordCode.ValuesOffset, values.AsSpan()).TryUnwrapErr(out error))
            {
                return error;
            }

            if (!ReadWord().TryUnwrap(out ulong wordAfter, out error))
            {
                return error;
            }

            // A call that wrote values during the read has changed the word.
            if (wordAfter == word)
            {
                _last = create(number, values);
                _lastNumber = number;
                return _last;
            }
        }

        return new CaptureInProgressError(record, MaxReads);
    }

    private Result<ulong> ReadWord()
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        if (memory.Read(record, bytes).TryUnwrapErr(out var error))
        {
            return error;
        }

        // Ignores the byte order of the layout, because the processor always writes the word in little-endian order.
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }
}
