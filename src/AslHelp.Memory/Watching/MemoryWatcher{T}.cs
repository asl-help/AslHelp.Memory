using System;

namespace AslHelp.Memory.Watching;

/// <summary>
///     Represents a watcher over a value of type <typeparamref name="T"/> at the end of a pointer path.
/// </summary>
/// <remarks>
///     A type that implements <see cref="IEquatable{T}"/> compares with its own <see cref="IEquatable{T}.Equals(T)"/>.
///     Any other struct compares its bytes, so two reads are compared without boxing.
/// </remarks>
/// <typeparam name="T">The unmanaged type to read.</typeparam>
public sealed class MemoryWatcher<T> : Watcher<T>
    where T : unmanaged
{
    private readonly Address _address;
    private readonly long[] _offsets;
    private readonly IMemoryReader _reader;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MemoryWatcher{T}"/> class.
    /// </summary>
    /// <param name="ticks">The tick counter that limits the watcher to one read per tick.</param>
    /// <param name="reader">The memory to read from.</param>
    /// <param name="address">The address the path starts at.</param>
    /// <param name="offsets">The offset to add after each pointer read.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="ticks"/>, <paramref name="reader"/> or <paramref name="offsets"/> is <see langword="null"/>.
    /// </exception>
    public MemoryWatcher(ITickCounter ticks, IMemoryReader reader, Address address, params long[] offsets)
        : base(ticks, UnmanagedComparer<T>.Instance)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(offsets);

        _reader = reader;
        _address = address;
        _offsets = offsets;
    }

    /// <summary>
    ///     Converts the watcher to its string representation.
    /// </summary>
    /// <returns>
    ///     The type the watcher reads and its pointer path, as in <c>Int32 at 0x1000 0x10</c>.
    /// </returns>
    public override string ToString()
    {
        return $"{typeof(T).Name} at {PointerPathFormatter.Format(_address, _offsets)}";
    }

    /// <inheritdoc/>
    protected override Result<T> Read()
    {
        if (!_reader.Deref(_address, _offsets).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return _reader.Read<T>(address);
    }
}
