using System;

namespace AslHelp.Memory;

/// <summary>
///     Defines reads of raw bytes from a target's memory.
/// </summary>
public interface IMemoryReader
{
    /// <summary>
    ///     Gets the layout that decodes the values of the memory.
    /// </summary>
    MemoryLayout Layout { get; }

    /// <summary>
    ///     Reads bytes starting at an address until a buffer is full.
    /// </summary>
    /// <param name="address">The address of the first byte.</param>
    /// <param name="buffer">The buffer to fill.</param>
    /// <returns>
    ///     A successful result if every byte was read; otherwise, the error of the read.
    /// </returns>
    Result Read(Address address, Span<byte> buffer);
}
