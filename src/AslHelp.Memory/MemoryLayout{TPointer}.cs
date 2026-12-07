using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AslHelp.Memory;

/// <summary>
///     Represents a layout whose pointers are the size of <typeparamref name="TPointer"/> in 1 byte order.
/// </summary>
/// <remarks>
///     A pointer of 1, 2, 4 or 8 bytes decodes as that unsigned number. Any other size up to 8 is put together byte by
///     byte in the layout's order. A larger pointer keeps its 8 low-order bytes.
/// </remarks>
/// <typeparam name="TPointer">The unmanaged type whose size is the size of a pointer.</typeparam>
/// <param name="byteOrder">The order of the bytes of a pointer and of every other multi-byte scalar.</param>
public class MemoryLayout<TPointer>(
    ByteOrder byteOrder) : MemoryLayout
    where TPointer : unmanaged
{
    private readonly bool _isBigEndian = byteOrder == ByteOrder.BigEndian;

    /// <inheritdoc/>
    public sealed override int PointerSize => Unsafe.SizeOf<TPointer>();

    /// <inheritdoc/>
    /// <remarks>
    ///     The size is a constant in each instantiation, so the JIT only keeps the branch of that size.
    /// </remarks>
    public override Address ReadPointer(ReadOnlySpan<byte> source)
    {
        int size = Unsafe.SizeOf<TPointer>();
        switch (size)
        {
            case sizeof(byte):
            {
                return new(source[0]);
            }

            case sizeof(ushort):
            {
                return new(_isBigEndian ? BinaryPrimitives.ReadUInt16BigEndian(source) : BinaryPrimitives.ReadUInt16LittleEndian(source));
            }

            case sizeof(uint):
            {
                return new(_isBigEndian ? BinaryPrimitives.ReadUInt32BigEndian(source) : BinaryPrimitives.ReadUInt32LittleEndian(source));
            }

            case sizeof(ulong):
            {
                return new(_isBigEndian ? BinaryPrimitives.ReadUInt64BigEndian(source) : BinaryPrimitives.ReadUInt64LittleEndian(source));
            }

            case > sizeof(ulong):
            {
                var low = _isBigEndian ? source.Slice(size - sizeof(ulong), sizeof(ulong)) : source;
                return new(_isBigEndian ? BinaryPrimitives.ReadUInt64BigEndian(low) : BinaryPrimitives.ReadUInt64LittleEndian(low));
            }

            default:
            {
                return new(Assemble(source[..size]));
            }
        }
    }

    /// <inheritdoc/>
    public override void ToHostOrder(Span<byte> scalars, int scalarSize)
    {
        if (_isBigEndian != BitConverter.IsLittleEndian)
        {
            return;
        }

        switch (scalarSize)
        {
            case sizeof(ushort):
            {
                foreach (ref ushort scalar in MemoryMarshal.Cast<byte, ushort>(scalars))
                {
                    scalar = BinaryPrimitives.ReverseEndianness(scalar);
                }

                break;
            }

            case sizeof(uint):
            {
                foreach (ref uint scalar in MemoryMarshal.Cast<byte, uint>(scalars))
                {
                    scalar = BinaryPrimitives.ReverseEndianness(scalar);
                }

                break;
            }

            case sizeof(ulong):
            {
                foreach (ref ulong scalar in MemoryMarshal.Cast<byte, ulong>(scalars))
                {
                    scalar = BinaryPrimitives.ReverseEndianness(scalar);
                }

                break;
            }

            case > sizeof(byte):
            {
                for (int i = 0; i + scalarSize <= scalars.Length; i += scalarSize)
                {
                    scalars.Slice(i, scalarSize).Reverse();
                }

                break;
            }
        }
    }

    /// <inheritdoc/>
    public override Address Truncate(Address address)
    {
        int size = Unsafe.SizeOf<TPointer>();
        return size >= sizeof(ulong) ? address : new(address.Value & ((1UL << (size * 8)) - 1));
    }

    private ulong Assemble(ReadOnlySpan<byte> bytes)
    {
        ulong value = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            int shift = _isBigEndian ? bytes.Length - 1 - i : i;
            value |= (ulong)bytes[i] << (shift * 8);
        }

        return value;
    }
}
