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
    private readonly IMemory _memory;
    private readonly PointerPath _path;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MemoryWatcher{T}"/> class.
    /// </summary>
    /// <param name="ticks">The tick counter that limits the watcher to one read per tick.</param>
    /// <param name="memory">The memory to read from.</param>
    /// <param name="path">The pointer path to the value.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="ticks"/> or <paramref name="memory"/> is <see langword="null"/>.
    /// </exception>
    public MemoryWatcher(ITickCounter ticks, IMemory memory, PointerPath path)
        : base(ticks, UnmanagedComparer<T>.Instance)
    {
        ArgumentNullException.ThrowIfNull(memory);

        _memory = memory;
        _path = path;
    }

    /// <summary>
    ///     Converts the watcher to its string representation.
    /// </summary>
    /// <returns>
    ///     The type the watcher reads and its pointer path, as in <c>Int32 at 0x1000 0x10</c>.
    /// </returns>
    public override string ToString()
    {
        return $"{typeof(T).Name} at {_path}";
    }

    /// <inheritdoc/>
    protected override Result<T> Read()
    {
        if (!_path.Resolve(_memory).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return _memory.Read<T>(address);
    }
}
