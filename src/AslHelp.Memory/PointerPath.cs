using System;
using System.Text;

namespace AslHelp.Memory;

/// <summary>
///     Represents a pointer path, which is a start address and the offset to add after each pointer read.
/// </summary>
/// <remarks>
///     <c>default(PointerPath)</c> is the path at address 0 without any offsets. It resolves to address 0.
/// </remarks>
public readonly struct PointerPath : IEquatable<PointerPath>
{
    // Stays null in the default path. Every member reads a null array as an empty span.
    private readonly long[]? _offsets;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PointerPath"/> struct.
    /// </summary>
    /// <remarks>
    ///     The offsets are copied, so a later change to the array or span of the caller doesn't change the path.
    /// </remarks>
    /// <param name="start">The address the path starts at.</param>
    /// <param name="offsets">The offset to add after each pointer read.</param>
    public PointerPath(Address start, params ReadOnlySpan<long> offsets)
    {
        Start = start;
        _offsets = offsets.ToArray();
    }

    /// <summary>
    ///     Gets the offset to add after each pointer read.
    /// </summary>
    public ReadOnlySpan<long> Offsets => _offsets;

    /// <summary>
    ///     Gets the address the path starts at.
    /// </summary>
    public Address Start { get; }

    /// <summary>
    ///     Determines whether 2 paths have the same start and the same offsets.
    /// </summary>
    /// <param name="left">The first path to compare.</param>
    /// <param name="right">The second path to compare.</param>
    /// <returns>
    ///     <see langword="true"/> if the paths are equal, or <see langword="false"/> if they differ.
    /// </returns>
    public static bool operator ==(PointerPath left, PointerPath right)
    {
        return left.Equals(right);
    }

    /// <summary>
    ///     Determines whether 2 paths differ in their start or their offsets.
    /// </summary>
    /// <param name="left">The first path to compare.</param>
    /// <param name="right">The second path to compare.</param>
    /// <returns>
    ///     <see langword="true"/> if the paths differ, or <see langword="false"/> if they're equal.
    /// </returns>
    public static bool operator !=(PointerPath left, PointerPath right)
    {
        return !left.Equals(right);
    }

    /// <summary>
    ///     Determines whether this path and <paramref name="other"/> have the same start and the same offsets.
    /// </summary>
    /// <param name="other">The path to compare with this path.</param>
    /// <returns>
    ///     <see langword="true"/> if the paths are equal, or <see langword="false"/> if they differ.
    /// </returns>
    public bool Equals(PointerPath other)
    {
        return Start == other.Start
            && Offsets.SequenceEqual(other.Offsets);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is PointerPath other && Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Start);
        foreach (long offset in Offsets)
        {
            hash.Add(offset);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    ///     Follows the path in <paramref name="memory"/>, as <c>Deref</c> does with the same start and offsets.
    /// </summary>
    /// <param name="memory">The memory to read the pointers from.</param>
    /// <returns>
    ///     The final address, or the error of the first read that failed.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="memory"/> is <see langword="null"/>.
    /// </exception>
    public Result<Address> Resolve(IMemory memory)
    {
        // Checks memory here as well, because CA1062 doesn't see the same check inside the Deref extension member.
        ArgumentNullException.ThrowIfNull(memory);

        return memory.Deref(Start, Offsets);
    }

    /// <summary>
    ///     Converts the path to its string representation.
    /// </summary>
    /// <returns>
    ///     The start followed by each offset, as in <c>0x1000 0x10 -0x8</c>.
    /// </returns>
    public override string ToString()
    {
        StringBuilder path = new(Start.ToString());
        foreach (long offset in Offsets)
        {
            // Negates in unchecked ulong, because negating long.MinValue overflows.
            ulong magnitude = offset < 0 ? unchecked(0UL - (ulong)offset) : (ulong)offset;
            _ = path.Append(offset < 0 ? " -" : " ").Append(new Address(magnitude));
        }

        return path.ToString();
    }
}
