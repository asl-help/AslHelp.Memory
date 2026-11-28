using System;
using System.Globalization;

namespace AslHelp.Memory;

/// <summary>
///     Represents an address in a target's memory, independent of the host's pointer size.
/// </summary>
/// <remarks>
///     Arithmetic wraps around at the ends of the 64-bit range.
/// </remarks>
/// <param name="Value">The address as an unsigned 64-bit number.</param>
public readonly record struct Address(
    ulong Value) : IComparable<Address>, IFormattable
{
    /// <summary>
    ///     Gets the address zero.
    /// </summary>
    public static Address Zero { get; }

    /// <summary>
    ///     Moves an address forward by a number of bytes.
    /// </summary>
    /// <param name="address">The address to move.</param>
    /// <param name="offset">The number of bytes to move by, negative to move back.</param>
    /// <returns>
    ///     The moved address.
    /// </returns>
    public static Address operator +(Address address, long offset)
    {
        return new(unchecked(address.Value + (ulong)offset));
    }

    /// <summary>
    ///     Moves an address back by a number of bytes.
    /// </summary>
    /// <param name="address">The address to move.</param>
    /// <param name="offset">The number of bytes to move back by, negative to move forward.</param>
    /// <returns>
    ///     The moved address.
    /// </returns>
    public static Address operator -(Address address, long offset)
    {
        return new(unchecked(address.Value - (ulong)offset));
    }

    /// <summary>
    ///     Returns the number of bytes from one address to another.
    /// </summary>
    /// <param name="left">The address to measure to.</param>
    /// <param name="right">The address to measure from.</param>
    /// <returns>
    ///     The distance in bytes, negative when <paramref name="left"/> is lower than <paramref name="right"/>.
    /// </returns>
    public static long operator -(Address left, Address right)
    {
        return unchecked((long)(left.Value - right.Value));
    }

    /// <summary>
    ///     Determines whether one address is lower than another.
    /// </summary>
    /// <param name="left">The first address to compare.</param>
    /// <param name="right">The second address to compare.</param>
    /// <returns>
    ///     <see langword="true"/> if <paramref name="left"/> is lower than <paramref name="right"/>; otherwise,
    ///     <see langword="false"/>.
    /// </returns>
    public static bool operator <(Address left, Address right)
    {
        return left.Value < right.Value;
    }

    /// <summary>
    ///     Determines whether one address is higher than another.
    /// </summary>
    /// <param name="left">The first address to compare.</param>
    /// <param name="right">The second address to compare.</param>
    /// <returns>
    ///     <see langword="true"/> if <paramref name="left"/> is higher than <paramref name="right"/>; otherwise,
    ///     <see langword="false"/>.
    /// </returns>
    public static bool operator >(Address left, Address right)
    {
        return left.Value > right.Value;
    }

    /// <summary>
    ///     Determines whether one address is lower than or equal to another.
    /// </summary>
    /// <param name="left">The first address to compare.</param>
    /// <param name="right">The second address to compare.</param>
    /// <returns>
    ///     <see langword="true"/> if <paramref name="left"/> is lower than or equal to <paramref name="right"/>;
    ///     otherwise, <see langword="false"/>.
    /// </returns>
    public static bool operator <=(Address left, Address right)
    {
        return left.Value <= right.Value;
    }

    /// <summary>
    ///     Determines whether one address is higher than or equal to another.
    /// </summary>
    /// <param name="left">The first address to compare.</param>
    /// <param name="right">The second address to compare.</param>
    /// <returns>
    ///     <see langword="true"/> if <paramref name="left"/> is higher than or equal to <paramref name="right"/>;
    ///     otherwise, <see langword="false"/>.
    /// </returns>
    public static bool operator >=(Address left, Address right)
    {
        return left.Value >= right.Value;
    }

    /// <summary>
    ///     Converts a native pointer to an address.
    /// </summary>
    /// <remarks>
    ///     The bits are kept as an unsigned number of the host's pointer size, so <c>-1</c> is <c>0xFFFFFFFF</c> on a
    ///     32-bit host.
    /// </remarks>
    /// <param name="value">The native pointer to convert.</param>
    /// <returns>
    ///     The address.
    /// </returns>
    public static explicit operator Address(nint value)
    {
        return new(unchecked((nuint)value));
    }

    /// <summary>
    ///     Converts an address to a native pointer.
    /// </summary>
    /// <remarks>
    ///     The bits are kept, so an address in the upper half of the host's pointer range becomes a negative number.
    /// </remarks>
    /// <param name="address">The address to convert.</param>
    /// <returns>
    ///     The native pointer.
    /// </returns>
    /// <exception cref="OverflowException">
    ///     <paramref name="address"/> doesn't fit the host's pointer size.
    /// </exception>
    public static explicit operator nint(Address address)
    {
        return address.TryToHostPointer(out nint pointer) ? pointer : throw new OverflowException();
    }

    /// <summary>
    ///     Compares this address to another address by value.
    /// </summary>
    /// <param name="other">The address to compare to.</param>
    /// <returns>
    ///     A negative number, zero or a positive number if this address is lower than, equal to or higher than
    ///     <paramref name="other"/>.
    /// </returns>
    public int CompareTo(Address other)
    {
        return Value.CompareTo(other.Value);
    }

    /// <summary>
    ///     Converts the address to its string representation.
    /// </summary>
    /// <returns>
    ///     <c>0x</c> followed by the value in uppercase hex, as in <c>0x7FF6A000</c>.
    /// </returns>
    public override string ToString()
    {
        return ToString(null, null);
    }

    /// <summary>
    ///     Converts the value of the address to its string representation in a numeric format.
    /// </summary>
    /// <param name="format">
    ///     A numeric format string, as in <c>X8</c> for <c>7FF6A000</c>. <see langword="null"/> or empty formats as
    ///     <see cref="ToString()"/> does.
    /// </param>
    /// <param name="formatProvider">
    ///     The culture-specific format information, or <see langword="null"/> for the invariant culture.
    /// </param>
    /// <returns>
    ///     The string representation of the address.
    /// </returns>
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        formatProvider ??= CultureInfo.InvariantCulture;

        return string.IsNullOrEmpty(format)
            ? "0x" + Value.ToString("X", formatProvider)
            : Value.ToString(format, formatProvider);
    }

    /// <summary>
    ///     Converts the address to a native pointer when it fits the host's pointer size.
    /// </summary>
    /// <param name="result">
    ///     When this method returns, contains the native pointer with the bits of the address, or zero if the address
    ///     doesn't fit.
    /// </param>
    /// <returns>
    ///     <see langword="true"/> if the address fits the host's pointer size; otherwise, <see langword="false"/>.
    /// </returns>
    public bool TryToHostPointer(out nint result)
    {
        if (IntPtr.Size == sizeof(uint) && Value > uint.MaxValue)
        {
            result = 0;
            return false;
        }

        result = unchecked((nint)(nuint)Value);
        return true;
    }
}
