using System;
using System.Collections.Generic;

namespace AslHelp.Memory.Watching;

/// <summary>
///     Provides the comparer a watcher uses for two reads of an unmanaged type.
/// </summary>
/// <remarks>
///     A type that implements <see cref="IEquatable{T}"/> uses the default comparer. The primitives and
///     <see langword="decimal"/> do, the floating point types included, so <c>NaN</c> and <c>-0.0</c> compare as
///     <see cref="IEquatable{T}.Equals(T)"/> does. Any other struct, an enum included, compares its bytes, because the
///     default comparer would box it on each comparison. A floating point field of such a struct then compares by its
///     bits, and padding bytes count.
/// </remarks>
/// <typeparam name="T">The unmanaged type to compare.</typeparam>
internal static class UnmanagedComparer<T>
    where T : unmanaged
{
    /// <summary>
    ///     Gets the comparer for <typeparamref name="T"/>, picked once per type.
    /// </summary>
    public static IEqualityComparer<T> Instance { get; } = typeof(IEquatable<T>).IsAssignableFrom(typeof(T))
        ? EqualityComparer<T>.Default
        : new BitwiseComparer<T>();

    /// <summary>
    ///     Gets a value indicating whether two values are equal exactly when their bytes are.
    /// </summary>
    /// <remarks>
    ///     That is the case for the types <see cref="Instance"/> compares by their bytes and for every primitive except
    ///     <see langword="float"/> and <see langword="double"/>, so a run of values can be compared as one span of bytes.
    /// </remarks>
    public static bool EqualsByBytes { get; } = Instance is BitwiseComparer<T>
        || (typeof(T).IsPrimitive && typeof(T) != typeof(float) && typeof(T) != typeof(double));
}

// Compares the bytes of two values, so a struct without IEquatable<T> isn't boxed.
file sealed unsafe class BitwiseComparer<T> : IEqualityComparer<T>
    where T : unmanaged
{
    public bool Equals(T x, T y)
    {
        return new ReadOnlySpan<byte>(&x, sizeof(T)).SequenceEqual(new ReadOnlySpan<byte>(&y, sizeof(T)));
    }

    public int GetHashCode(T obj)
    {
        HashCode hash = default;
        foreach (byte b in new ReadOnlySpan<byte>(&obj, sizeof(T)))
        {
            hash.Add(b);
        }

        return hash.ToHashCode();
    }
}
