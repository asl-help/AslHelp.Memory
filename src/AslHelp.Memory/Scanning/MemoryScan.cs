using System;
using System.Buffers;
using System.Collections.Generic;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Provides pattern scans over the memory of a target and over a buffer.
/// </summary>
/// <remarks>
///     Matches come back lazily in ascending order, so taking the first match stops the scan there. A scan of a target
///     lists its regions when it's called and returns the error when the target can't list them. The pages of a region
///     that turn unreadable after the listing are skipped, because the target keeps running and can free or protect
///     them before the scan reaches them.
/// </remarks>
public static class MemoryScan
{
    // The number of bytes read at a time.
    internal const int ChunkSize = 64 * 1024;

    // The size a failed chunk read is split down to, because memory is readable per page.
    private const int PageSize = MemoryReaderExtensions.PageSize;

    /// <summary>
    ///     Searches <paramref name="buffer"/> for <paramref name="pattern"/>.
    /// </summary>
    /// <param name="buffer">The bytes to search.</param>
    /// <param name="pattern">The pattern to search for.</param>
    /// <returns>
    ///     The offsets in <paramref name="buffer"/> the pattern matches at, overlapping matches included.
    /// </returns>
    public static IEnumerable<int> ScanBuffer(ReadOnlyMemory<byte> buffer, ScanPattern pattern)
    {
        if (pattern.Length == 0)
        {
            yield break;
        }

        for (int from = 0, match; (match = NextMatch(pattern, buffer.Span, ref from)) >= 0;)
        {
            yield return match;
        }
    }

    /// <summary>
    ///     Searches the readable regions of <paramref name="reader"/> inside <paramref name="range"/> for
    ///     <paramref name="pattern"/>.
    /// </summary>
    /// <remarks>
    ///     Each region is cut to <paramref name="range"/>, so a match is only found when all of its bytes are inside the
    ///     range. Adjacent readable regions are searched as one range, so a match that spans two of them is found.
    /// </remarks>
    /// <typeparam name="TReader">The type of memory that reads bytes and lists its regions.</typeparam>
    /// <param name="reader">The memory to read from.</param>
    /// <param name="range">The bytes to search.</param>
    /// <param name="pattern">The pattern to search for.</param>
    /// <returns>
    ///     The addresses the pattern matches at, or the error of the failed region listing.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="reader"/> is <see langword="null"/>.
    /// </exception>
    public static Result<IEnumerable<Address>> ScanRegions<TReader>(TReader reader, MemoryRange range, ScanPattern pattern)
        where TReader : IMemoryReader, IMemoryRegionProvider
    {
        ArgumentNullException.ThrowIfNull(reader);

        if (!ReadableRanges(reader, range).TryUnwrap(out var readable, out var error))
        {
            return error;
        }

        return Result.Ok(RangesIterator(reader, ClampIterator(readable, range), pattern));
    }

    /// <summary>
    ///     Searches <paramref name="range"/> for <paramref name="pattern"/> in chunks of <see cref="ChunkSize"/> bytes,
    ///     and only searches the readable parts of a chunk whose read fails.
    /// </summary>
    internal static IEnumerable<Address> ScanRange(IMemoryReader reader, MemoryRange range, ScanPattern pattern)
    {
        int length = pattern.Length;
        if (length == 0 || range.Size < (ulong)length)
        {
            yield break;
        }

        // Each chunk repeats the last bytes of the one before it, one fewer than the pattern spans. A match across the
        // seam is then whole in exactly one chunk, and a match that starts in the repeated bytes is only found in the
        // later chunk.
        int overlap = length - 1;
        int bufferSize = (int)Math.Min(range.Size, (ulong)Math.Max(ChunkSize, 2L * length));

        // One rented buffer serves every chunk of the range, so the scan allocates no array per chunk.
        byte[] buffer = ArrayPool<byte>.Shared.Rent(bufferSize);

        try
        {
            for (ulong offset = 0; ;)
            {
                int taken = (int)Math.Min((ulong)bufferSize, range.Size - offset);
                MemoryRange chunk = new(new Address(unchecked(range.Start.Value + offset)), (ulong)taken);

                if (reader.Read(chunk.Start, buffer.AsSpan(0, taken)).IsOk)
                {
                    for (int from = 0, match; (match = NextMatch(pattern, buffer.AsSpan(0, taken), ref from)) >= 0;)
                    {
                        yield return chunk.Start + match;
                    }
                }
                else
                {
                    foreach (var (partStart, partEnd) in ReadParts(reader, chunk, buffer))
                    {
                        for (int from = partStart, match; (match = NextMatch(pattern, buffer.AsSpan(0, partEnd), ref from)) >= 0;)
                        {
                            yield return chunk.Start + match;
                        }
                    }
                }

                if (offset + (ulong)taken >= range.Size)
                {
                    yield break;
                }

                offset += (ulong)(taken - overlap);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // Returns the offset of the next match at or after from and moves from past it. Returns -1 when no match is left.
    private static int NextMatch(ScanPattern pattern, ReadOnlySpan<byte> data, ref int from)
    {
        if (data.Length - from < pattern.Length)
        {
            return -1;
        }

        int hit = pattern.IndexOf(data[from..]);
        if (hit < 0)
        {
            from = data.Length;
            return -1;
        }

        int match = from + hit;
        from = match + 1;
        return match;
    }

    private static Result<IEnumerable<MemoryRange>> ReadableRanges<TReader>(TReader reader, MemoryRange range)
        where TReader : IMemoryRegionProvider
    {
        if (!reader.GetRegions(range).TryUnwrap(out var regions, out var error))
        {
            return error;
        }

        return Result.Ok(regions.MergeReadable());
    }

    // Cuts with offsets from the start of each range, because End wraps to 0 for a range at the top of memory.
    private static IEnumerable<MemoryRange> ClampIterator(IEnumerable<MemoryRange> readable, MemoryRange range)
    {
        foreach (var merged in readable)
        {
            ulong skip = range.Start > merged.Start ? range.Start.Value - merged.Start.Value : 0;
            if (skip >= merged.Size)
            {
                continue;
            }

            Address start = new(merged.Start.Value + skip);
            ulong offset = start.Value - range.Start.Value;
            if (offset >= range.Size)
            {
                continue;
            }

            yield return new(start, Math.Min(merged.Size - skip, range.Size - offset));
        }
    }

    private static IEnumerable<Address> RangesIterator(IMemoryReader reader, IEnumerable<MemoryRange> ranges, ScanPattern pattern)
    {
        foreach (var range in ranges)
        {
            foreach (var match in ScanRange(reader, range, pattern))
            {
                yield return match;
            }
        }
    }

    // Reads the readable parts of a chunk whose one read failed, each as offsets into the buffer in ascending order.
    // Asks for the regions when the reader lists them, because that costs one call. Splits the failed read at page
    // borders otherwise, so one unreadable page costs only that page.
    private static List<(int Start, int End)> ReadParts(IMemoryReader reader, MemoryRange chunk, byte[] buffer)
    {
        List<(int Start, int End)> parts = [];

        if (reader is IMemoryRegionProvider provider && ReadableRanges(provider, chunk).TryUnwrap(out var readable))
        {
            foreach (var range in ClampIterator(readable, chunk))
            {
                int from = (int)(range.Start.Value - chunk.Start.Value);
                ReadOrSplit(reader, chunk.Start, buffer, from, from + (int)range.Size, parts);
            }

            return parts;
        }

        SplitPart(reader, chunk.Start, buffer, 0, (int)chunk.Size, parts);
        return parts;
    }

    // Adds the part when it reads and splits it otherwise. Joins a part to the one before when they touch, so a match
    // across both is found.
    private static void ReadOrSplit(IMemoryReader reader, Address start, byte[] buffer, int from, int to, List<(int Start, int End)> parts)
    {
        if (reader.Read(start + from, buffer.AsSpan(from, to - from)).IsErr)
        {
            SplitPart(reader, start, buffer, from, to, parts);
            return;
        }

        if (parts.Count > 0 && parts[^1].End == from)
        {
            parts[^1] = (parts[^1].Start, to);
        }
        else
        {
            parts.Add((from, to));
        }
    }

    // Splits a part that failed to read at the page border nearest its middle, because memory is readable per page. A
    // part inside one page is left out.
    private static void SplitPart(IMemoryReader reader, Address start, byte[] buffer, int from, int to, List<(int Start, int End)> parts)
    {
        // Page borders sit at the offsets where offset + misalign is a multiple of PageSize.
        long misalign = (long)(start.Value & (PageSize - 1));
        long middle = from + ((to - from) / 2);
        long border = ((middle + misalign) / PageSize * PageSize) - misalign;
        if (border <= from)
        {
            border += PageSize;
        }

        if (border >= to)
        {
            return;
        }

        ReadOrSplit(reader, start, buffer, from, (int)border, parts);
        ReadOrSplit(reader, start, buffer, (int)border, to, parts);
    }
}
