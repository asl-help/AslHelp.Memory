using AslHelp.Memory.Patching.Stubs;
using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents the arguments of 1 call of a function, copied before the function ran.
/// </summary>
public sealed class CapturedCall
{
    private readonly CaptureLayout _layout;
    private readonly byte[] _values;

    internal CapturedCall(ulong number, byte[] values, CaptureLayout layout)
    {
        Number = number;
        _values = values;
        _layout = layout;
    }

    /// <summary>
    ///     Gets the number of the call, where the first captured one is 1.
    /// </summary>
    /// <remarks>
    ///     A call isn't captured or counted here while another thread is copying the arguments of its own call. Use
    ///     <see cref="PatchSession.CountCalls"/> to count every call.
    /// </remarks>
    public ulong Number { get; }

    /// <summary>
    ///     Returns the bytes of an argument.
    /// </summary>
    /// <param name="index">The index of the argument in the call of <see cref="PatchSession.CaptureCalls"/>.</param>
    /// <returns>
    ///     The bytes, as many as the <see cref="CallArgument.Size"/> of the argument.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     There is no argument at <paramref name="index"/>.
    /// </exception>
    public ReadOnlySpan<byte> GetBytes(int index)
    {
        return _layout.GetBytes(_values, index);
    }

    /// <summary>
    ///     Reads an argument as a value.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="index">The index of the argument in the call of <see cref="PatchSession.CaptureCalls"/>.</param>
    /// <returns>
    ///     The value.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     There is no argument at <paramref name="index"/>, or it is smaller than <typeparamref name="T"/>.
    /// </exception>
    public T Read<T>(int index)
        where T : unmanaged
    {
        // Ignores the byte order of the layout, because the processor always writes the values in little-endian order.
        return MemoryMarshal.Read<T>(GetBytes(index));
    }

    /// <summary>
    ///     Reads an argument as a pointer of the process.
    /// </summary>
    /// <param name="index">The index of the argument in the call of <see cref="PatchSession.CaptureCalls"/>.</param>
    /// <returns>
    ///     The address.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     There is no argument at <paramref name="index"/>, or it is smaller than a pointer.
    /// </exception>
    public Address ReadPointer(int index)
    {
        var bytes = GetBytes(index);
        return new(_layout.PointerSize == sizeof(ulong)
            ? BinaryPrimitives.ReadUInt64LittleEndian(bytes)
            : BinaryPrimitives.ReadUInt32LittleEndian(bytes));
    }
}
