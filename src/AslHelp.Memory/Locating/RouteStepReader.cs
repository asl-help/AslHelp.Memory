using AslHelp.Memory.Scanning;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Reads a scan step of a route from JSON. The step is an object with 1 key for what it does and the settings it
///     takes next to that key.
/// </summary>
/// <remarks>
///     For example <c>{ "forward": "48 8B 0D", "within": "0x100", "offset": 3 }</c>. A number is a 32-bit integer,
///     written as a JSON number without a fraction or an exponent, or as a <c>0x</c> or <c>-0x</c> hex string. An object
///     with only <c>offset</c> is the step of <see cref="ScanStep.Offset"/>.
/// </remarks>
internal static class RouteStepReader
{
    // Bounds the bytes a window search reads, because a route document can ask for any size.
    private const int MaxWithin = 16 * 1024 * 1024;

    /// <summary>
    ///     Reads the step object that <paramref name="reader"/> stands at.
    /// </summary>
    /// <param name="reader">The reader, at the start of the step object.</param>
    /// <param name="ignoresPosition">
    ///     When this method returns, <see langword="true"/> for a step that ignores the address before it. A route
    ///     allows such a step only as the first step.
    /// </param>
    /// <returns>
    ///     The step.
    /// </returns>
    /// <exception cref="JsonException">
    ///     The object isn't a step.
    /// </exception>
    public static IScanStep<IMemory> Read(ref Utf8JsonReader reader, out bool ignoresPosition)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException(SR.StepNotObject);
        }

        string? kind = null;
        string? value = null;
        int? within = null;
        int? size = null;
        int? offset = null;

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string key = reader.GetString()!;
            _ = reader.Read();

            switch (key)
            {
                case "export" or "read":
                {
                    kind = SetKindOnce(kind, key);
                    value = ReadText(ref reader, key);
                    break;
                }
                case "forward" or "backward":
                {
                    kind = SetKindOnce(kind, key);
                    value = ReadSignature(ref reader, key);
                    break;
                }
                case "within":
                {
                    within = SetNumberOnce(within, ReadNumber(ref reader, key), key);
                    break;
                }
                case "size":
                {
                    size = SetNumberOnce(size, ReadNumber(ref reader, key), key);
                    break;
                }
                case "offset":
                {
                    offset = SetNumberOnce(offset, ReadNumber(ref reader, key), key);
                    break;
                }
                default:
                {
                    throw new JsonException(SR.FormatStepKeyUnknown(key));
                }
            }
        }

        kind ??= offset is not null ? "offset" : throw new JsonException(SR.StepKindMissing);

        ThrowIfPresent(kind, "within", within is not null && kind is not ("forward" or "backward"));
        ThrowIfPresent(kind, "size", size is not null && kind is not "read");

        ignoresPosition = kind == "export" || (kind is "forward" or "backward" && within is null);

        return kind switch
        {
            "export" => ScanStep.Export(value!, offset ?? 0),
            "forward" or "backward" => CreateSearch(kind, value!, within, offset ?? 0),
            "read" => ScanStep.Read(ParseRead(value!, size), offset ?? 0, size ?? ScanStep.OperandSize),
            _ => ScanStep.Offset(offset!.Value),
        };
    }

    private static string SetKindOnce(string? kind, string key)
    {
        if (kind == key)
        {
            throw new JsonException(SR.FormatStepKeyRepeated(key));
        }

        return kind is null
            ? key
            : throw new JsonException(SR.FormatStepHasTwoKinds(kind, key));
    }

    private static string ReadText(ref Utf8JsonReader reader, string key)
    {
        return reader.TokenType == JsonTokenType.String
            ? reader.GetString()!
            : throw new JsonException(SR.FormatKeyNotString(key));
    }

    // A signature is one string or an array of pieces, so a document can put each instruction on its own line.
    private static string ReadSignature(ref Utf8JsonReader reader, string key)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return reader.GetString()!;
        }

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException(SR.FormatKeyNotSignature(key));
        }

        List<string> pieces = [];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            pieces.Add(ReadText(ref reader, key));
        }

        return pieces.Count > 0
            ? string.Join(" ", pieces)
            : throw new JsonException(SR.FormatKeyEmptyArray(key));
    }

    // Refuses decimal text in a string, so a quoted number can't hide a missing "0x".
    private static int ReadNumber(ref Utf8JsonReader reader, string key)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt32(out int number))
            {
                return number;
            }

            throw new JsonException(HasFractionOrExponent(ref reader)
                ? SR.FormatKeyNotWholeNumber(key)
                : SR.FormatKeyNotInt32(key));
        }

        if (reader.TokenType != JsonTokenType.String || !TryParseHex(reader.GetString()!, out long hex))
        {
            throw new JsonException(SR.FormatKeyNotNumber(key));
        }

        return hex is >= int.MinValue and <= int.MaxValue
            ? (int)hex
            : throw new JsonException(SR.FormatKeyNotInt32(key));
    }

    private static bool HasFractionOrExponent(ref Utf8JsonReader reader)
    {
        var number = reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan;
        return number.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0;
    }

    // Parses the digits as a uint, so the value is in range for every int and for the values just past one.
    private static bool TryParseHex(string text, out long value)
    {
        bool negative = text.StartsWith("-", StringComparison.Ordinal);
        string digits = negative ? text[1..] : text;

        if (!digits.StartsWith("0x", StringComparison.Ordinal)
            || !uint.TryParse(digits[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint magnitude))
        {
            value = 0;
            return false;
        }

        value = negative ? -magnitude : magnitude;
        return true;
    }

    private static int SetNumberOnce(int? number, int value, string key)
    {
        return number is null
            ? value
            : throw new JsonException(SR.FormatStepKeyRepeated(key));
    }

    private static void ThrowIfPresent(string kind, string key, bool present)
    {
        if (present)
        {
            throw new JsonException(SR.FormatStepKeyNotTaken(kind, key));
        }
    }

    // Without a window, a search goes through the whole module in either direction.
    private static IScanStep<IMemoryBytes> CreateSearch(string kind, string signature, int? within, int offset)
    {
        if (!ScanPattern.TryParse(signature, out var pattern))
        {
            throw new JsonException(SR.FormatStepSignatureInvalid(signature, kind));
        }

        if (within is not { } size)
        {
            return kind == "backward"
                ? ScanStep.Backward(pattern, offset)
                : ScanStep.Forward(pattern, offset);
        }

        if (size <= 0)
        {
            throw new JsonException(SR.FormatStepWithinInvalid(kind, size));
        }

        if (size > MaxWithin)
        {
            throw new JsonException(SR.FormatStepWithinTooLarge(kind, size, MaxWithin));
        }

        return kind == "backward"
            ? ScanStep.Within(size).Backward(pattern, offset)
            : ScanStep.Within(size).Forward(pattern, offset);
    }

    private static ScanRead ParseRead(string value, int? size)
    {
        var read = value switch
        {
            "global" => ScanRead.Global,
            "displacement" => ScanRead.Displacement,
            "pointer" when size is not null => throw new JsonException(SR.PointerReadTakesNoSize),
            "pointer" => ScanRead.Pointer,
            _ => throw new JsonException(SR.FormatReadKindUnknown(value)),
        };

        // Refuses a size below the operand, because the instruction ends after its 4-byte operand.
        if (size < ScanStep.OperandSize)
        {
            throw new JsonException(SR.FormatStepSizeTooSmall(value, size));
        }

        return read;
    }
}
