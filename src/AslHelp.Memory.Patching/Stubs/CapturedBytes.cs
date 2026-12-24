using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Converts bytes that the code of a patch copied.
/// </summary>
/// <remarks>
///     The byte order of the memory layout doesn't matter here, because the processor always writes the bytes in
///     little-endian order.
/// </remarks>
internal static class CapturedBytes
{
    /// <summary>
    ///     Converts the bytes to a value.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="bytes">The bytes.</param>
    /// <returns>
    ///     The value.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     There are fewer bytes than <typeparamref name="T"/> has.
    /// </exception>
    public static T Read<T>(ReadOnlySpan<byte> bytes)
        where T : unmanaged
    {
        return MemoryMarshal.Read<T>(bytes);
    }

    /// <summary>
    ///     Converts the bytes to a pointer of the process.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="pointerSize">The size of a pointer in the process.</param>
    /// <returns>
    ///     The address.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     There are fewer bytes than a pointer has.
    /// </exception>
    public static Address ReadPointer(ReadOnlySpan<byte> bytes, int pointerSize)
    {
        return new(pointerSize == sizeof(ulong)
            ? BinaryPrimitives.ReadUInt64LittleEndian(bytes)
            : BinaryPrimitives.ReadUInt32LittleEndian(bytes));
    }
}
