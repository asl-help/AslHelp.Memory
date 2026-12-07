using System;

namespace AslHelp.Memory.Watching;

/// <summary>
///     Represents a watcher over a string of a fixed length at the end of a pointer path, cut at its first terminator.
/// </summary>
/// <remarks>
///     The watcher reads as <c>ReadFixedString</c> does. A read with the same text keeps the string of the read before,
///     so an unchanged value allocates nothing.
/// </remarks>
public sealed class StringWatcher : Watcher<string>
{
    private readonly int _length;
    private readonly IMemory _memory;
    private readonly PointerPath _path;
    private readonly StringType _type;

    // The string handed out by the latest read, which a later read with the same text returns again.
    private string? _latest;

    /// <summary>
    ///     Initializes a new instance of the <see cref="StringWatcher"/> class.
    /// </summary>
    /// <param name="ticks">The tick counter that limits the watcher to one read per tick.</param>
    /// <param name="memory">The memory to read from.</param>
    /// <param name="path">The pointer path to the string.</param>
    /// <param name="type">The encoding of the string.</param>
    /// <param name="length">
    ///     The number of units to read, counted in bytes for <see cref="StringType.Ascii"/> and
    ///     <see cref="StringType.Utf8"/>, in chars for <see cref="StringType.Utf16"/> and in the units of the picked
    ///     encoding for <see cref="StringType.Auto"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="ticks"/> or <paramref name="memory"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="length"/> is negative or above <see cref="int.MaxValue"/> / 2, or <paramref name="type"/> isn't a
    ///     defined value.
    /// </exception>
    public StringWatcher(
        ITickCounter ticks,
        IMemory memory,
        PointerPath path,
        StringType type,
        int length)
        : base(ticks)
    {
        ArgumentNullException.ThrowIfNull(memory);
        MemoryReadExtensions.ThrowIfNotFixedString(type, length);

        _memory = memory;
        _path = path;
        _type = type;
        _length = length;
    }

    /// <summary>
    ///     Converts the watcher to its string representation.
    /// </summary>
    /// <returns>
    ///     The encoding the watcher reads and its pointer path, as in <c>Utf8 string at 0x1000 0x10</c>.
    /// </returns>
    public override string ToString()
    {
        return $"{_type} string at {_path}";
    }

    /// <inheritdoc/>
    protected override Result<string> Read()
    {
        if (!_path.Resolve(_memory).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        var read = MemoryReadExtensions.ReadFixedStringReusing(_memory, address, _type, _length, _latest);
        if (read.IsOk)
        {
            _latest = read.Value;
        }

        return read;
    }
}
