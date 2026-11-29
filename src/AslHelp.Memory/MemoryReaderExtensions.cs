using AslHelp.Memory.Errors;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AslHelp.Memory;

/// <summary>
///     Provides typed reads over an <see cref="IMemoryReader"/> in the reader's layout.
/// </summary>
public static partial class MemoryReaderExtensions
{
    // The size memory is readable in, so a read that stops at a multiple of it doesn't cross into another page.
    internal const int PageSize = 4 * 1024;

    // The number of pointers a read keeps on the stack.
    private const int StackPointers = 8;

    private static ByteOrder HostByteOrder => BitConverter.IsLittleEndian ? ByteOrder.LittleEndian : ByteOrder.BigEndian;

    extension(IMemoryReader reader)
    {
        /// <summary>
        ///     Reads a value of type <typeparamref name="T"/> at <paramref name="address"/>.
        /// </summary>
        /// <remarks>
        ///     A primitive number, <see langword="char"/> or <see langword="bool"/> is read in the layout's byte order.
        ///     <see langword="nint"/> and <see langword="nuint"/> are read as a zero-extended pointer of the layout's
        ///     pointer size, like <c>ReadPointer</c>. Any other struct is read as raw bytes with no byte order applied to
        ///     its fields.
        /// </remarks>
        /// <typeparam name="T">The unmanaged type to read.</typeparam>
        /// <param name="address">The address of the value.</param>
        /// <returns>
        ///     The value, or the error of the read.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader is <see langword="null"/>.
        /// </exception>
        public Result<T> Read<T>(Address address)
            where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(reader);

            if (IsHostSized<T>())
            {
                return reader.ReadPointer(address).TryUnwrap(out var pointer, out var error) ? ToHostSized<T>(pointer) : error;
            }

            Span<T> value = stackalloc T[1];
            var bytes = MemoryMarshal.AsBytes(value);

            var read = reader.Read(address, bytes);
            if (read.IsErr)
            {
                return read.Error;
            }

            ApplyByteOrder<T>(bytes, reader.Layout.ByteOrder);
            return value[0];
        }

        /// <summary>
        ///     Reads <paramref name="count"/> consecutive values of type <typeparamref name="T"/> at
        ///     <paramref name="address"/>.
        /// </summary>
        /// <remarks>
        ///     Each element follows the same byte order rule as <c>Read</c>.
        /// </remarks>
        /// <typeparam name="T">The unmanaged element type.</typeparam>
        /// <param name="address">The address of the first element.</param>
        /// <param name="count">The number of elements.</param>
        /// <returns>
        ///     The elements, or the error of the read.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     <paramref name="count"/> is negative.
        /// </exception>
        public Result<T[]> ReadArray<T>(Address address, int count)
            where T : unmanaged
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentOutOfRangeException.ThrowIfNegative(count);

            if (count == 0)
            {
                return Array.Empty<T>();
            }

            var values = new T[count];

            var read = ReadArrayInto(reader, address, values.AsSpan());
            if (read.IsErr)
            {
                return read.Error;
            }

            return values;
        }

        /// <summary>
        ///     Reads a pointer of the layout's pointer size at <paramref name="address"/> in the layout's byte order.
        /// </summary>
        /// <param name="address">The address of the pointer.</param>
        /// <returns>
        ///     The zero-extended pointer, or the error of the read.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader is <see langword="null"/>.
        /// </exception>
        public Result<Address> ReadPointer(Address address)
        {
            ArgumentNullException.ThrowIfNull(reader);

            Span<Address> pointer = stackalloc Address[1];

            var read = ReadPointers(reader, address, pointer);
            if (read.IsErr)
            {
                return read.Error;
            }

            return pointer[0];
        }

        /// <summary>
        ///     Follows a pointer chain from <paramref name="address"/>, reading a pointer and adding the next offset to
        ///     it at each step.
        /// </summary>
        /// <remarks>
        ///     At a pointer size of 4 each address wraps at 4 GB, as the target computes it.
        /// </remarks>
        /// <param name="address">The address of the first pointer.</param>
        /// <param name="offsets">The offset to add after each pointer read.</param>
        /// <returns>
        ///     The final address, or the error of the first read that failed.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader or <paramref name="offsets"/> is <see langword="null"/>.
        /// </exception>
        public Result<Address> Deref(Address address, params long[] offsets)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(offsets);

            foreach (long offset in offsets)
            {
                var pointer = reader.ReadPointer(address);
                if (!pointer.TryUnwrap(out address, out var error))
                {
                    return error;
                }

                address = Wrap(address + offset, reader.Layout);
            }

            return address;
        }
    }

    /// <summary>
    ///     Reads consecutive values as <c>ReadArray</c> does, into <paramref name="values"/>.
    /// </summary>
    internal static Result ReadArrayInto<T>(IMemoryReader reader, Address address, Span<T> values)
        where T : unmanaged
    {
        if (IsHostSized<T>())
        {
            return ReadHostSized(reader, address, values);
        }

        var bytes = MemoryMarshal.AsBytes(values);

        var read = reader.Read(address, bytes);
        if (read.IsErr)
        {
            return read.Error;
        }

        ApplyByteOrder<T>(bytes, reader.Layout.ByteOrder);
        return Result.Ok();
    }

    // Reads pointers of the layout's size, because nint and nuint follow the host and not the target.
    private static Result ReadHostSized<T>(IMemoryReader reader, Address address, Span<T> values)
        where T : unmanaged
    {
        using var scratch = new Scratch<Address>(stackalloc Address[StackPointers], values.Length);
        var pointers = scratch.Buffer;

        var read = ReadPointers(reader, address, pointers);
        if (read.IsErr)
        {
            return read.Error;
        }

        for (int i = 0; i < values.Length; i++)
        {
            if (!ToHostSized<T>(pointers[i]).TryUnwrap(out values[i], out var error))
            {
                return error;
            }
        }

        return Result.Ok();
    }

    // Reads all pointers in one read, each zero-extended from the layout's pointer size.
    private static Result ReadPointers(IMemoryReader reader, Address address, Span<Address> pointers)
    {
        var layout = reader.Layout;
        int size = layout.PointerSize;
        using var scratch = new Scratch<byte>(stackalloc byte[StackPointers * sizeof(ulong)], checked(size * pointers.Length));
        var bytes = scratch.Buffer;

        var read = reader.Read(address, bytes);
        if (read.IsErr)
        {
            return read.Error;
        }

        for (int i = 0; i < pointers.Length; i++)
        {
            pointers[i] = new(Assemble(bytes.Slice(i * size, size), layout.ByteOrder));
        }

        return Result.Ok();
    }

    // Wraps an address at 4 GB for 4-byte pointers, as the target's own arithmetic does.
    private static Address Wrap(Address address, MemoryLayout layout)
    {
        return layout.PointerSize == sizeof(uint) ? new(address.Value & uint.MaxValue) : address;
    }

    private static Result<T> ToHostSized<T>(Address pointer)
        where T : unmanaged
    {
        if (!pointer.TryToHostPointer(out nint value))
        {
            return new HostSizedTypeError(typeof(T), pointer);
        }

        return Unsafe.As<nint, T>(ref value);
    }

    private static bool IsHostSized<T>()
    {
        return typeof(T) == typeof(nint) || typeof(T) == typeof(nuint);
    }

    private static void ApplyByteOrder<T>(Span<byte> bytes, ByteOrder order)
        where T : unmanaged
    {
        int size = Unsafe.SizeOf<T>();
        if (order == HostByteOrder || size == 1 || !typeof(T).IsPrimitive)
        {
            return;
        }

        for (int i = 0; i < bytes.Length; i += size)
        {
            bytes.Slice(i, size).Reverse();
        }
    }

    private static ulong Assemble(ReadOnlySpan<byte> bytes, ByteOrder order)
    {
        ulong value = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            int shift = order == ByteOrder.LittleEndian ? i : bytes.Length - 1 - i;
            value |= (ulong)bytes[i] << (shift * 8);
        }

        return value;
    }
}
