using System.Runtime.CompilerServices;

namespace AslHelp.Memory;

/// <summary>
///     Provides how a value of type <typeparamref name="T"/> is read, decided once for each type.
/// </summary>
/// <remarks>
///     The fields are set by the static constructor of each instantiation, so a read doesn't check the type again.
/// </remarks>
/// <typeparam name="T">The unmanaged type to read.</typeparam>
internal static class ValueShape<T>
    where T : unmanaged
{
    /// <summary>
    ///     Indicates whether <typeparamref name="T"/> is <see langword="nint"/> or <see langword="nuint"/>, which follow
    ///     the host's pointer size.
    /// </summary>
    public static readonly bool IsHostSized = typeof(T) == typeof(nint) || typeof(T) == typeof(nuint);

    /// <summary>
    ///     Indicates whether <typeparamref name="T"/> is a primitive or an enum wider than 1 byte, whose bytes follow the
    ///     layout's byte order.
    /// </summary>
    /// <remarks>
    ///     A 1-byte scalar is left out because the byte order doesn't change it.
    /// </remarks>
    public static readonly bool IsMultiByteScalar = (typeof(T).IsPrimitive || typeof(T).IsEnum) && Unsafe.SizeOf<T>() > 1;
}
