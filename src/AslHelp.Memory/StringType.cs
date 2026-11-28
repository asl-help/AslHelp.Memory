namespace AslHelp.Memory;

/// <summary>
///     Specifies the encoding of a string in memory.
/// </summary>
public enum StringType
{
    /// <summary>
    ///     UTF-16 when the first two chars look like Latin text in UTF-16; otherwise, UTF-8.
    /// </summary>
    /// <remarks>
    ///     A read of a fixed length looks at its first four bytes and counts the length in the units of the encoding it
    ///     picks. When fewer than four bytes are readable, it reads the length as UTF-8. A read up to a terminator reads
    ///     UTF-8.
    /// </remarks>
    Auto,

    /// <summary>
    ///     ASCII, with one byte per character.
    /// </summary>
    Ascii,

    /// <summary>
    ///     UTF-8, with lengths counted in bytes.
    /// </summary>
    Utf8,

    /// <summary>
    ///     UTF-16 in the layout's byte order, with lengths counted in chars.
    /// </summary>
    Utf16,
}
