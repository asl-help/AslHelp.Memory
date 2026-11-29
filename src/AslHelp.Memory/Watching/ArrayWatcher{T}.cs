using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AslHelp.Memory.Watching;

/// <summary>
///     Represents a watcher over a fixed number of consecutive values of type <typeparamref name="T"/> at the end of a
///     pointer path, read as one array.
/// </summary>
/// <remarks>
///     The element count is fixed when the watcher is created, because a native array doesn't store its length. Two
///     reads are compared element by element, as <see cref="MemoryWatcher{T}"/> compares one value. A read with the
///     same elements keeps the array of the read before, so an unchanged value allocates nothing. A changed value gets a
///     new array, so an array the watcher handed out is never written again.
/// </remarks>
/// <typeparam name="T">The unmanaged element type.</typeparam>
public sealed class ArrayWatcher<T> : Watcher<T[]>
    where T : unmanaged
{
    private readonly Address _address;
    private readonly int _count;
    private readonly long[] _offsets;
    private readonly IMemoryReader _reader;

    // The array handed out by the latest read, which a later read with the same elements returns again.
    private T[]? _latest;

    // The array the next read fills, never handed out until its elements differ from the latest ones.
    private T[]? _spare;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ArrayWatcher{T}"/> class.
    /// </summary>
    /// <param name="ticks">The tick counter that limits the watcher to one read per tick.</param>
    /// <param name="reader">The memory to read from.</param>
    /// <param name="count">The number of elements to read.</param>
    /// <param name="address">The address the path starts at.</param>
    /// <param name="offsets">The offset to add after each pointer read.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="ticks"/>, <paramref name="reader"/> or <paramref name="offsets"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="count"/> is negative.
    /// </exception>
    public ArrayWatcher(
        ITickCounter ticks,
        IMemoryReader reader,
        int count,
        Address address,
        params long[] offsets)
        : base(ticks, ContentsComparer<T>.Instance)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentNullException.ThrowIfNull(offsets);

        _reader = reader;
        _count = count;
        _address = address;
        _offsets = offsets;
    }

    /// <summary>
    ///     Converts the watcher to its string representation.
    /// </summary>
    /// <returns>
    ///     The element type, the element count and the pointer path of the watcher, as in
    ///     <c>Int32[4] at 0x1000 0x10</c>.
    /// </returns>
    public override string ToString()
    {
        return $"{typeof(T).Name}[{_count}] at {PointerPathFormatter.Format(_address, _offsets)}";
    }

    /// <inheritdoc/>
    protected override Result<T[]> Read()
    {
        if (!_reader.Deref(_address, _offsets).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        var spare = _spare ??= new T[_count];

        var read = MemoryReaderExtensions.ReadArrayInto(_reader, address, spare.AsSpan());
        if (read.IsErr)
        {
            return read.Error;
        }

        if (_latest is not null && ContentsComparer<T>.Instance.Equals(_latest, spare))
        {
            return _latest;
        }

        _latest = spare;
        _spare = null;
        return spare;
    }
}

// Compares arrays element by element, or as one span of bytes when that gives the same answer, because a changed read
// creates a new array and the default comparer compares only the references.
file sealed class ContentsComparer<T> : IEqualityComparer<T[]?>
    where T : unmanaged
{
    public static readonly ContentsComparer<T> Instance = new();

    public bool Equals(T[]? x, T[]? y)
    {
        if (ReferenceEquals(x, y))
        {
            return true;
        }

        if (x is null || y is null || x.Length != y.Length)
        {
            return false;
        }

        if (UnmanagedComparer<T>.EqualsByBytes)
        {
            return MemoryMarshal.AsBytes(x.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(y.AsSpan()));
        }

        var comparer = UnmanagedComparer<T>.Instance;
        for (int i = 0; i < x.Length; i++)
        {
            if (!comparer.Equals(x[i], y[i]))
            {
                return false;
            }
        }

        return true;
    }

    public int GetHashCode(T[]? obj)
    {
        if (obj is null)
        {
            return 0;
        }

        var comparer = UnmanagedComparer<T>.Instance;
        int hash = 17;
        foreach (var element in obj)
        {
            hash = unchecked((hash * 31) + comparer.GetHashCode(element));
        }

        return hash;
    }
}
