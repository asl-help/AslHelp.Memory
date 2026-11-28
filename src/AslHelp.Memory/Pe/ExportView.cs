using System;

namespace AslHelp.Memory.Pe;

/// <summary>
///     Represents the bytes of a module's export directory, read at once, with the offset they start at.
/// </summary>
/// <param name="start">The offset of the first byte from the module's base address.</param>
/// <param name="bytes">The bytes of the export directory.</param>
internal readonly ref struct ExportView(
    uint start,
    ReadOnlySpan<byte> bytes)
{
    /// <summary>
    ///     Gets the bytes of the export directory.
    /// </summary>
    public ReadOnlySpan<byte> Bytes { get; } = bytes;

    /// <summary>
    ///     Returns the bytes from <paramref name="rva"/> to the end of the view.
    /// </summary>
    /// <param name="rva">The offset of the first byte from the module's base address.</param>
    /// <returns>
    ///     The bytes, or an empty span when <paramref name="rva"/> isn't inside the view.
    /// </returns>
    public ReadOnlySpan<byte> From(ulong rva)
    {
        return rva >= start && rva - start < (ulong)Bytes.Length
            ? Bytes[(int)(rva - start)..]
            : default;
    }

    /// <summary>
    ///     Takes the bytes at <paramref name="rva"/> when all of them are inside the view.
    /// </summary>
    /// <param name="rva">The offset of the first byte from the module's base address.</param>
    /// <param name="length">The number of bytes.</param>
    /// <param name="slice">When this method returns, contains the bytes, or an empty span when they aren't all inside.</param>
    /// <returns>
    ///     <see langword="true"/> if every byte is inside the view; otherwise, <see langword="false"/>.
    /// </returns>
    public bool TrySlice(ulong rva, int length, out ReadOnlySpan<byte> slice)
    {
        var rest = From(rva);
        if (length == 0 || rest.Length < length)
        {
            slice = default;
            return length == 0;
        }

        slice = rest[..length];
        return true;
    }
}
