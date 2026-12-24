using AslHelp.Memory.Patching.Relocation;
using System;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Describes a patch in the bytes right before its stub, so that another process can remove the patch later.
/// </summary>
/// <remarks>
///     The size and the little-endian fields are the same for every kind of process.
/// </remarks>
/// <param name="Entry">The address of the patched function.</param>
/// <param name="Original">The code at the entry without the patch, as long as the jump.</param>
/// <param name="Installer">The process that installed the patch.</param>
internal sealed record StubHeader(
    Address Entry,
    byte[] Original,
    ProcessIdentity Installer)
{
    /// <summary>
    ///     The number of bytes in a header.
    /// </summary>
    public const int Size = StartTimeOffset + sizeof(long);

    private const int MarkerLength = 8;
    private const int EntryOffset = MarkerLength;
    private const int OriginalOffset = EntryOffset + sizeof(ulong);
    private const int ProcessIdOffset = OriginalOffset + InstructionRelocator.JumpLength;
    private const int StartTimeOffset = ProcessIdOffset + sizeof(int);

    // Ends with the version of the format, which has to change with the fields, because a process with another version of
    // this library can read the header.
    private static ReadOnlySpan<byte> Marker => "AslStub\u0001"u8;

    /// <summary>
    ///     Reads a header.
    /// </summary>
    /// <param name="bytes">The bytes, <see cref="Size"/> of them.</param>
    /// <param name="header">The header, or <see langword="null"/> if the bytes aren't one of this version.</param>
    /// <returns>
    ///     Whether the bytes are a header.
    /// </returns>
    public static bool TryRead(ReadOnlySpan<byte> bytes, [NotNullWhen(true)] out StubHeader? header)
    {
        if (!bytes.StartsWith(Marker))
        {
            header = null;
            return false;
        }

        Address entry = new(BinaryPrimitives.ReadUInt64LittleEndian(bytes[EntryOffset..]));
        byte[] original = bytes[OriginalOffset..ProcessIdOffset].ToArray();
        ProcessIdentity installer = new(
            BinaryPrimitives.ReadInt32LittleEndian(bytes[ProcessIdOffset..]),
            BinaryPrimitives.ReadInt64LittleEndian(bytes[StartTimeOffset..]));
        header = new(entry, original, installer);
        return true;
    }

    /// <summary>
    ///     Writes the header to an array.
    /// </summary>
    /// <returns>
    ///     The bytes, <see cref="Size"/> of them.
    /// </returns>
    public byte[] ToArray()
    {
        byte[] bytes = new byte[Size];
        Marker.CopyTo(bytes);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(EntryOffset), Entry.Value);
        Original.CopyTo(bytes, OriginalOffset);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(ProcessIdOffset), Installer.Id);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(StartTimeOffset), Installer.StartTime);
        return bytes;
    }
}
