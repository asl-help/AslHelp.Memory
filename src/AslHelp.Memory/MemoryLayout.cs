using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AslHelp.Memory;

/// <summary>
///     Represents how a target lays out values in its memory and decodes them into the host's form.
/// </summary>
/// <remarks>
///     <see cref="MemoryLayout{TPointer}"/> covers a pointer of any size in either byte order. A target that packs
///     something else into its pointers, such as tag bits, derives from this class and decodes them itself.
/// </remarks>
public abstract class MemoryLayout
{
    /// <summary>
    ///     The page size in bytes of a layout that doesn't override <see cref="PageSize"/>.
    /// </summary>
    internal const int DefaultPageSize = 4096;

    /// <summary>
    ///     Gets the size of a target's memory page in bytes.
    /// </summary>
    /// <value>
    ///     A positive number of bytes, 4096 unless a derived layout overrides it.
    /// </value>
    /// <remarks>
    ///     Memory is readable per page, so a read that stops at a page border doesn't fail for the page after it.
    /// </remarks>
    public virtual int PageSize => DefaultPageSize;

    /// <summary>
    ///     Gets the size of a pointer in bytes.
    /// </summary>
    public abstract int PointerSize { get; }

    /// <summary>
    ///     Decodes a value of type <typeparamref name="T"/> from the first bytes of <paramref name="source"/>.
    /// </summary>
    /// <remarks>
    ///     A primitive number, <see langword="char"/>, <see langword="bool"/> or enum is turned into the host's byte
    ///     order. Any other struct is copied as raw bytes with no byte order applied to its fields.
    ///     <see langword="nint"/> and <see langword="nuint"/> span the host's pointer size here, unlike a typed read
    ///     on the memory. Use <see cref="ReadPointer(ReadOnlySpan{byte})"/> to decode a pointer of the layout.
    /// </remarks>
    /// <typeparam name="T">The unmanaged type to decode.</typeparam>
    /// <param name="source">The bytes to decode, at least as many as <typeparamref name="T"/> spans.</param>
    /// <returns>
    ///     The decoded value.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="source"/> is shorter than <typeparamref name="T"/>.
    /// </exception>
    public T Read<T>(ReadOnlySpan<byte> source)
        where T : unmanaged
    {
        Span<T> value = stackalloc T[1];
        source[..Unsafe.SizeOf<T>()].CopyTo(MemoryMarshal.AsBytes(value));

        ToHostOrder(value);
        return value[0];
    }

    /// <summary>
    ///     Returns the address that the operand of an instruction at <paramref name="operand"/> references.
    /// </summary>
    /// <remarks>
    ///     This reads the operand as an absolute pointer. A layout whose instructions address memory in another way,
    ///     like the RIP-relative operands of <see cref="MemoryLayouts.X64"/>, overrides it. A custom x64 layout
    ///     returns <c>memory.ReadDisplacementAddress(operand, trailing)</c> to keep the rule of
    ///     <see cref="MemoryLayouts.X64"/>.
    /// </remarks>
    /// <param name="memory">The memory the instruction is in.</param>
    /// <param name="operand">The address of the operand, such as a scan match plus the bytes before the operand.</param>
    /// <param name="trailing">The number of bytes of the instruction after its 4-byte operand.</param>
    /// <returns>
    ///     The referenced address, or the error of the read.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="memory"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     The layout rejects the value of <paramref name="trailing"/>, as <see cref="MemoryLayouts.X64"/> does for a
    ///     negative value.
    /// </exception>
    public virtual Result<Address> ReadCodeReference(IMemory memory, Address operand, int trailing)
    {
        ArgumentNullException.ThrowIfNull(memory);

        return memory.ReadPointer(operand);
    }

    /// <summary>
    ///     Decodes a pointer from the first <see cref="PointerSize"/> bytes of <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The bytes to decode, at least <see cref="PointerSize"/> of them.</param>
    /// <returns>
    ///     The decoded address.
    /// </returns>
    public abstract Address ReadPointer(ReadOnlySpan<byte> source);

    /// <summary>
    ///     Decodes consecutive pointers of <see cref="PointerSize"/> bytes each from <paramref name="source"/>.
    /// </summary>
    /// <remarks>
    ///     This calls <see cref="ReadPointer(ReadOnlySpan{byte})"/> for each pointer, so a layout that overrides only
    ///     <see cref="ReadPointer(ReadOnlySpan{byte})"/> decodes a run by the same rule.
    /// </remarks>
    /// <param name="source">The bytes to decode, at least <see cref="PointerSize"/> for each pointer.</param>
    /// <param name="pointers">The span to fill with 1 decoded address for each pointer.</param>
    public virtual void ReadPointers(ReadOnlySpan<byte> source, Span<Address> pointers)
    {
        int size = PointerSize;
        for (int i = 0; i < pointers.Length; i++)
        {
            pointers[i] = ReadPointer(source.Slice(i * size, size));
        }
    }

    /// <summary>
    ///     Turns each value of <paramref name="values"/> into the host's byte order in place.
    /// </summary>
    /// <remarks>
    ///     The rule of <see cref="Read{T}(ReadOnlySpan{byte})"/> picks the values that change, with
    ///     <see langword="nint"/> and <see langword="nuint"/> at the host's pointer size.
    /// </remarks>
    /// <typeparam name="T">The unmanaged element type.</typeparam>
    /// <param name="values">The values in the layout's byte order.</param>
    public void ToHostOrder<T>(Span<T> values)
        where T : unmanaged
    {
        if (ValueShape<T>.IsMultiByteScalar)
        {
            ToHostOrder(MemoryMarshal.AsBytes(values), Unsafe.SizeOf<T>());
        }
    }

    /// <summary>
    ///     Turns each scalar of <paramref name="scalarSize"/> bytes in <paramref name="scalars"/> into the host's byte
    ///     order in place.
    /// </summary>
    /// <param name="scalars">The bytes of consecutive scalars in the layout's byte order.</param>
    /// <param name="scalarSize">The size of each scalar in bytes.</param>
    public abstract void ToHostOrder(Span<byte> scalars, int scalarSize);

    /// <summary>
    ///     Cuts <paramref name="address"/> to the width the target computes addresses in.
    /// </summary>
    /// <param name="address">The address to cut.</param>
    /// <returns>
    ///     The address as the target's own arithmetic would leave it.
    /// </returns>
    public abstract Address Truncate(Address address);
}
