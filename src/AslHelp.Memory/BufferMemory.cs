using AslHelp.Memory.Errors;
using AslHelp.Memory.Scanning;
using System;
using System.Collections.Generic;

namespace AslHelp.Memory;

/// <summary>
///     Represents a byte array mapped at a base address as a target's memory.
/// </summary>
/// <remarks>
///     The array isn't copied, so a write through this memory changes the caller's array. A read or write that
///     reaches outside the array fails.
/// </remarks>
/// <param name="baseAddress">The address of the first byte.</param>
/// <param name="bytes">The bytes the memory consists of.</param>
/// <param name="layout">The layout that decodes the values of the memory.</param>
/// <exception cref="ArgumentNullException">
///     <paramref name="bytes"/> or <paramref name="layout"/> is <see langword="null"/>.
/// </exception>
public sealed class BufferMemory(
    Address baseAddress,
    byte[] bytes,
    MemoryLayout layout) : IMemory, IMemoryScanner, IMemoryWriter
{
    private readonly byte[] _bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));

    /// <inheritdoc/>
    public MemoryLayout Layout { get; } = layout ?? throw new ArgumentNullException(nameof(layout));

    /// <summary>
    ///     Gets the bytes the memory is mapped at.
    /// </summary>
    public MemoryRange Range { get; } = new(baseAddress, (ulong)bytes.Length);

    /// <inheritdoc/>
    public Result Read(Address address, Span<byte> buffer)
    {
        if (!TryFindOffset(address, buffer.Length, out int offset))
        {
            return new UnreadableError(address, buffer.Length);
        }

        _bytes.AsSpan(offset, buffer.Length).CopyTo(buffer);
        return Result.Ok();
    }

    /// <inheritdoc/>
    public IEnumerable<Address> Scan(MemoryRange range, ScanPattern pattern)
    {
        return PatternSearch.FindInBuffer(_bytes, Range.Start, range, pattern);
    }

    /// <inheritdoc/>
    public Result Write(Address address, ReadOnlySpan<byte> buffer)
    {
        if (!TryFindOffset(address, buffer.Length, out int offset))
        {
            return new UnwritableError(address, buffer.Length);
        }

        buffer.CopyTo(_bytes.AsSpan(offset));
        return Result.Ok();
    }

    private bool TryFindOffset(Address address, int size, out int offset)
    {
        offset = 0;

        ulong start = Range.Start.Value;
        ulong mapped = (ulong)_bytes.Length;
        if (address.Value < start || (ulong)size > mapped || address.Value - start > mapped - (ulong)size)
        {
            return false;
        }

        offset = (int)(address.Value - start);
        return true;
    }
}
