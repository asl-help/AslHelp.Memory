using System;

namespace AslHelp.Memory;

/// <summary>
///     Defines writes of raw bytes to a target's memory.
/// </summary>
public interface IMemoryWriter
{
    /// <summary>
    ///     Writes bytes starting at an address.
    /// </summary>
    /// <param name="address">The address of the first byte.</param>
    /// <param name="buffer">The bytes to write.</param>
    /// <returns>
    ///     A successful result if every byte was written; otherwise, the error of the write.
    /// </returns>
    Result Write(Address address, ReadOnlySpan<byte> buffer);
}
