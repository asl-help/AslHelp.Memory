using AslHelp.Memory.Patching.Stubs;
using System;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents the return value of 1 call of a function, copied when the function returned.
/// </summary>
public sealed class CapturedReturn
{
    private readonly byte[] _bytes;
    private readonly int _pointerSize;

    internal CapturedReturn(ulong number, byte[] bytes, int pointerSize)
    {
        Number = number;
        _bytes = bytes;
        _pointerSize = pointerSize;
    }

    /// <summary>
    ///     Gets the bytes of the return value, as many as its <see cref="ReturnValue.Size"/>.
    /// </summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>
    ///     Gets the number of the return, where the first captured one is 1.
    /// </summary>
    /// <remarks>
    ///     A return that isn't captured isn't counted here. Use <see cref="PatchSession.CountCalls"/> to count every call.
    /// </remarks>
    public ulong Number { get; }

    /// <summary>
    ///     Reads the return value as a value.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <returns>
    ///     The value.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     The return value is smaller than <typeparamref name="T"/>.
    /// </exception>
    public T Read<T>()
        where T : unmanaged
    {
        return CapturedBytes.Read<T>(_bytes);
    }

    /// <summary>
    ///     Reads the return value as a pointer of the process.
    /// </summary>
    /// <returns>
    ///     The address.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     The return value is smaller than a pointer.
    /// </exception>
    public Address ReadPointer()
    {
        return CapturedBytes.ReadPointer(_bytes, _pointerSize);
    }
}
