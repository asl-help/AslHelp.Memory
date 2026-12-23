using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;
using System;
using System.Buffers.Binary;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents the arguments of the latest call of a function since <see cref="PatchSession.CaptureCalls"/> patched it.
/// </summary>
public sealed class CallCapture
{
    private const int MaxReads = 8;

    private readonly CaptureLayout _layout;
    private readonly IMemoryBytes _memory;
    private readonly Address _record;

    private CapturedCall? _lastCall;

    internal CallCapture(IMemoryBytes memory, Address record, CaptureLayout layout)
    {
        _memory = memory;
        _record = record;
        _layout = layout;
    }

    /// <summary>
    ///     Reads the arguments of the latest call.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The result is the same instance until the function is called again.
    ///     </para>
    ///     <para>
    ///         The <see cref="PatchSession"/> releases the arguments when it is disposed. A read after that can fail or return
    ///         other values.
    ///     </para>
    /// </remarks>
    /// <returns>
    ///     The call, or <see langword="null"/> if there was none since the patch. A <see cref="CaptureInProgressError"/> if
    ///     calls kept writing the arguments during the read, or the error of the read.
    /// </returns>
    public Result<CapturedCall?> ReadCall()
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
                return Result.Ok<CapturedCall?>(null);
            }

            // The lowest bit is set while a call writes the values.
            if ((word & 1) != 0)
            {
                continue;
            }

            ulong number = word >> 1;
            if (_lastCall?.Number == number)
            {
                return _lastCall;
            }

            values ??= new byte[_layout.ValuesSize];
            if (_memory.Read(_record + CaptureLayout.ValuesOffset, values.AsSpan()).TryUnwrapErr(out error))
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
                _lastCall = new(number, values, _layout);
                return _lastCall;
            }
        }

        return new CaptureInProgressError(_record, MaxReads);
    }

    private Result<ulong> ReadWord()
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        if (_memory.Read(_record, bytes).TryUnwrapErr(out var error))
        {
            return error;
        }

        // Ignores the byte order of the layout, because the processor always writes the word in little-endian order.
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }
}
