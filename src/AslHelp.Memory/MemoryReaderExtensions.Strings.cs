using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace AslHelp.Memory;

public static partial class MemoryReaderExtensions
{
    /// <summary>
    ///     Represents the number of units <c>ReadString</c> reads before the terminator when no maximum is given.
    /// </summary>
    public const int DefaultMaxLength = 512;

    // Keeps a UTF-16 length in bytes within an int.
    private const int MaxUnits = int.MaxValue / sizeof(char);

    // Sized so a UTF-16 string of the default length with its terminator stays on the stack.
    private const int StackBytes = (DefaultMaxLength + 1) * sizeof(char);

    // Sized so the chars of StackBytes UTF-8 bytes stay on the stack.
    private const int StackChars = StackBytes;

    extension(IMemoryReader reader)
    {
        /// <summary>
        ///     Reads a string at <paramref name="address"/> up to its terminator.
        /// </summary>
        /// <remarks>
        ///     The read goes up to each page border in turn, so a string that ends right before unreadable memory still
        ///     reads. After a failed read it goes on unit by unit, so an unreadable address costs two reads. A string
        ///     without a terminator within <paramref name="maxLength"/> units is cut after <paramref name="maxLength"/>
        ///     units.
        /// </remarks>
        /// <param name="address">The address of the first character.</param>
        /// <param name="type">The encoding of the string.</param>
        /// <param name="maxLength">
        ///     The largest number of units before the terminator, counted in chars for <see cref="StringType.Utf16"/>
        ///     and in bytes for the other types. <see cref="StringType.Auto"/> reads UTF-8.
        /// </param>
        /// <returns>
        ///     The string, or the error of the read.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     <paramref name="maxLength"/> is negative or above <see cref="int.MaxValue"/> / 2 - 1, or
        ///     <paramref name="type"/> isn't a defined value.
        /// </exception>
        public Result<string> ReadString(Address address, StringType type, int maxLength = DefaultMaxLength)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(maxLength, MaxUnits - 1);

            // Reads UTF-8, because a read without a length can't look ahead at bytes past the terminator.
            if (type == StringType.Auto)
            {
                type = StringType.Utf8;
            }

            int unit = UnitSize(type);
            var order = reader.Layout.ByteOrder;

            // Reserves room for the terminator after the longest accepted string.
            int end = (maxLength + 1) * unit;
            using var scratch = new Scratch<byte>(stackalloc byte[StackBytes], end);
            var bytes = scratch.Buffer;

            int filled = 0;
            int scanned = 0;
            bool unitByUnit = false;

            while (filled < end)
            {
                var start = address + filled;
                int toPageEnd = PageSize - (int)(start.Value & (PageSize - 1));
                int size = unitByUnit ? unit - (filled % unit) : Math.Min(toPageEnd, end - filled);

                var read = reader.Read(start, bytes.Slice(filled, size));
                if (read.IsErr)
                {
                    // Goes on unit by unit after the first failed read, because a reader whose memory ends inside a page
                    // still has the units before that end. Each of those reads ends at a unit border, because the read up
                    // to a page border can stop inside a UTF-16 char. An unreadable address costs two reads.
                    if (!unitByUnit && size > unit)
                    {
                        unitByUnit = true;

                        continue;
                    }

                    // Cuts a string that fills maxLength at the end of readable memory, because only its terminator is
                    // missing.
                    return filled >= maxLength * unit
                        ? Decode(bytes, maxLength, type, order, null)
                        : read.Error;
                }

                filled += size;

                // Only scans whole units, because a page border can split a UTF-16 char.
                int whole = filled - (filled % unit);
                int found = IndexOfTerminator(bytes[scanned..whole], unit);
                if (found != -1)
                {
                    return Decode(bytes, (scanned / unit) + found, type, order, null);
                }

                scanned = whole;
            }

            return Decode(bytes, maxLength, type, order, null);
        }

        /// <summary>
        ///     Reads a string of a fixed length at <paramref name="address"/>, cut at the first terminator inside it.
        /// </summary>
        /// <param name="address">The address of the first character.</param>
        /// <param name="type">The encoding of the string.</param>
        /// <param name="length">
        ///     The number of units to read, counted in bytes for <see cref="StringType.Ascii"/> and
        ///     <see cref="StringType.Utf8"/>, in chars for <see cref="StringType.Utf16"/> and in the units of the
        ///     picked encoding for <see cref="StringType.Auto"/>.
        /// </param>
        /// <returns>
        ///     The string, or the error of the read.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        ///     <paramref name="length"/> is negative or above <see cref="int.MaxValue"/> / 2, or <paramref name="type"/>
        ///     isn't a defined value.
        /// </exception>
        public Result<string> ReadFixedString(Address address, StringType type, int length)
        {
            ArgumentNullException.ThrowIfNull(reader);

            return ReadFixedStringReusing(reader, address, type, length, null);
        }
    }

    /// <summary>
    ///     Reads a string of a fixed length as <c>ReadFixedString</c> does, and returns <paramref name="previous"/>
    ///     instead of a new string when the text is the same.
    /// </summary>
    internal static Result<string> ReadFixedStringReusing(
        IMemoryReader reader,
        Address address,
        StringType type,
        int length,
        string? previous)
    {
        ThrowIfNotFixedString(type, length);

        var order = reader.Layout.ByteOrder;

        if (type == StringType.Auto)
        {
            return ReadAuto(reader, address, length, order, previous);
        }

        int unit = UnitSize(type);
        using var scratch = new Scratch<byte>(stackalloc byte[StackBytes], length * unit);
        var bytes = scratch.Buffer;

        var read = reader.Read(address, bytes);
        if (read.IsErr)
        {
            return read.Error;
        }

        int units = IndexOfTerminator(bytes, unit);
        return Decode(bytes, units == -1 ? length : units, type, order, previous);
    }

    /// <summary>
    ///     Throws when <c>ReadFixedString</c> can't read <paramref name="length"/> units of <paramref name="type"/>.
    /// </summary>
    internal static void ThrowIfNotFixedString(StringType type, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaxUnits);

        if (type is not (StringType.Auto or StringType.Ascii or StringType.Utf8 or StringType.Utf16))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, SR.StringTypeNotDefined);
        }
    }

    private static int UnitSize(StringType type)
    {
        return type switch
        {
            StringType.Ascii or StringType.Utf8 => sizeof(byte),
            StringType.Utf16 => sizeof(char),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, SR.StringTypeNotDefined),
        };
    }

    private static Result<string> ReadAuto(
        IMemoryReader reader,
        Address address,
        int length,
        ByteOrder order,
        string? previous)
    {
        // Looks at the first two chars, which take four bytes in UTF-16.
        const int Sniffed = 2 * sizeof(char);

        using var scratch = new Scratch<byte>(stackalloc byte[StackBytes], Math.Max(length * sizeof(char), Sniffed));
        var bytes = scratch.Buffer;

        int sniffed = length >= sizeof(char) ? Math.Max(length, Sniffed) : length;
        var read = reader.Read(address, bytes[..sniffed]);

        // Reads only the length as UTF-8 when the four bytes run past readable memory, because a short string can end
        // there.
        if (read.IsErr && sniffed > length)
        {
            sniffed = length;
            read = reader.Read(address, bytes[..sniffed]);
        }

        if (read.IsErr)
        {
            return read.Error;
        }

        var type = LooksLikeUtf16(bytes[..sniffed], order) ? StringType.Utf16 : StringType.Utf8;
        int size = length * UnitSize(type);

        // Reads the rest of a UTF-16 string only after the guess, because a UTF-8 string can end at the end of readable
        // memory.
        if (size > sniffed)
        {
            read = reader.Read(address + sniffed, bytes[sniffed..size]);
            if (read.IsErr)
            {
                return read.Error;
            }
        }

        bytes = bytes[..size];
        int units = IndexOfTerminator(bytes, UnitSize(type));
        return Decode(bytes, units == -1 ? length : units, type, order, previous);
    }

    // Takes UTF-16 when the first two chars have a 0 high byte and a non-zero low byte, because Latin text in UTF-16
    // looks like that and UTF-8 text never does before its terminator.
    private static bool LooksLikeUtf16(ReadOnlySpan<byte> bytes, ByteOrder order)
    {
        return order == ByteOrder.LittleEndian
            ? bytes is [not 0, 0, not 0, 0, ..]
            : bytes is [0, not 0, 0, not 0, ..];
    }

    // Searches UTF-16 as chars, because a zero char is zero in either byte order.
    private static int IndexOfTerminator(ReadOnlySpan<byte> bytes, int unit)
    {
        return unit == sizeof(byte)
            ? bytes.IndexOf((byte)0)
            : MemoryMarshal.Cast<byte, char>(bytes).IndexOf('\0');
    }

    // Decodes into scratch space first, so an unchanged string costs no allocation when `previous` has the same text.
    // UTF-16 in the host's byte order needs no decoding, so it's compared right in the read bytes.
    private static string Decode(
        ReadOnlySpan<byte> bytes,
        int units,
        StringType type,
        ByteOrder order,
        string? previous)
    {
        bytes = bytes[..(units * UnitSize(type))];
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        if (type == StringType.Utf16 && order == HostByteOrder)
        {
            return ReuseOrCreate(MemoryMarshal.Cast<byte, char>(bytes), previous);
        }

        using var scratch = new Scratch<char>(stackalloc char[StackChars], CharCount(bytes, type));
        var chars = scratch.Buffer;
        DecodeInto(bytes, type, order, chars);

        return ReuseOrCreate(chars, previous);
    }

    private static string ReuseOrCreate(ReadOnlySpan<char> chars, string? previous)
    {
        return previous is not null && chars.SequenceEqual(previous.AsSpan())
            ? previous
            : chars.ToString();
    }

    private static unsafe int CharCount(ReadOnlySpan<byte> bytes, StringType type)
    {
        if (type == StringType.Utf16)
        {
            return bytes.Length / sizeof(char);
        }

        fixed (byte* first = bytes)
        {
            return ByteEncoding(type).GetCharCount(first, bytes.Length);
        }
    }

    private static unsafe void DecodeInto(ReadOnlySpan<byte> bytes, StringType type, ByteOrder order, Span<char> chars)
    {
        if (type != StringType.Utf16)
        {
            fixed (byte* first = bytes)
            fixed (char* firstChar = chars)
            {
                _ = ByteEncoding(type).GetChars(first, bytes.Length, firstChar, chars.Length);
            }

            return;
        }

        for (int i = 0; i < chars.Length; i++)
        {
            var span = bytes.Slice(i * sizeof(char), sizeof(char));
            chars[i] = (char)(order == ByteOrder.LittleEndian
                ? BinaryPrimitives.ReadUInt16LittleEndian(span)
                : BinaryPrimitives.ReadUInt16BigEndian(span));
        }
    }

    private static Encoding ByteEncoding(StringType type)
    {
        return type == StringType.Ascii ? Encoding.ASCII : Encoding.UTF8;
    }
}
