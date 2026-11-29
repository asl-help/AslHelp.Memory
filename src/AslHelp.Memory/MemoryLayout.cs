using System;

namespace AslHelp.Memory;

/// <summary>
///     Represents the pointer size and byte order of a target's memory.
/// </summary>
/// <remarks>
///     A pointer is four or eight bytes, so every pointer read can rely on the size without checking it.
/// </remarks>
public sealed record MemoryLayout
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="MemoryLayout"/> class.
    /// </summary>
    /// <param name="pointerSize">The size of a pointer in bytes, four or eight.</param>
    /// <param name="byteOrder">The order of the bytes of a multi-byte value.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="pointerSize"/> is neither four nor eight.
    /// </exception>
    public MemoryLayout(byte pointerSize, ByteOrder byteOrder)
    {
        if (pointerSize is not (sizeof(uint) or sizeof(ulong)))
        {
            throw new ArgumentOutOfRangeException(nameof(pointerSize), pointerSize, SR.PointerSizeOutOfRange);
        }

        PointerSize = pointerSize;
        ByteOrder = byteOrder;
    }

    /// <summary>
    ///     Gets the order of the bytes of a multi-byte value.
    /// </summary>
    public ByteOrder ByteOrder { get; }

    /// <summary>
    ///     Gets the size of a pointer in bytes.
    /// </summary>
    public byte PointerSize { get; }

    /// <summary>
    ///     Gets the layout of a 64-bit x86 target.
    /// </summary>
    public static MemoryLayout X64 { get; } = new(sizeof(ulong), ByteOrder.LittleEndian);

    /// <summary>
    ///     Gets the layout of a 32-bit x86 target.
    /// </summary>
    public static MemoryLayout X86 { get; } = new(sizeof(uint), ByteOrder.LittleEndian);
}
