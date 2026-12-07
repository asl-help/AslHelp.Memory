using System;
using System.Buffers;
using System.Collections.Generic;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Provides the pattern search that the search steps of a scan run.
/// </summary>
/// <remarks>
///     Matches come back lazily in ascending order, so taking the first match stops the search there. The pages of a
///     region that turn unreadable after the listing are skipped, because the target keeps running and can free or
///     protect them before the search reaches them.
/// </remarks>
internal static class PatternSearch
{
    /// <summary>
    ///     The number of bytes read at a time.
    /// </summary>
    public const int ChunkSize = 64 * 1024;

    /// <summary>
    ///     Searches <paramref name="range"/> of <paramref name="source"/> for <paramref name="pattern"/>.
    /// </summary>
    /// <remarks>
    ///     A source that implements <see cref="IMemoryScanner"/> searches its own bytes. A source that lists its regions
    ///     is searched only in its readable regions. When the listing fails, it's searched in chunks. Any other source is
    ///     searched in chunks.
    /// </remarks>
    /// <param name="source">The bytes to search.</param>
    /// <param name="range">The bytes to search. A match counts only when all of its bytes are inside it.</param>
    /// <param name="pattern">The pattern to search for.</param>
    /// <returns>
    ///     The addresses the pattern matches at.
    /// </returns>
    public static IEnumerable<Address> Find(IMemoryBytes source, MemoryRange range, ScanPattern pattern)
    {
        if (source is IMemoryScanner scanner)
        {
            return scanner.Scan(range, pattern);
        }

        return source is IMemoryRegions regions
            ? RegionsIterator(source, regions, range, pattern)
            : ScanRange(source, range, pattern);
    }

    /// <summary>
    ///     Searches the bytes of <paramref name="buffer"/> inside <paramref name="range"/> for <paramref name="pattern"/>.
    /// </summary>
    /// <param name="buffer">The bytes, mapped at <paramref name="baseAddress"/>.</param>
    /// <param name="baseAddress">The address of the first byte of <paramref name="buffer"/>.</param>
    /// <param name="range">The bytes to search. A match counts only when all of its bytes are inside it.</param>
    /// <param name="pattern">The pattern to search for.</param>
    /// <returns>
    ///     The addresses the pattern matches at.
    /// </returns>
    public static IEnumerable<Address> FindInBuffer(ReadOnlyMemory<byte> buffer, Address baseAddress, MemoryRange range, ScanPattern pattern)
    {
        if (pattern.Length == 0 || !TryClamp(new MemoryRange(baseAddress, (ulong)buffer.Length), range, out var part))
        {
            yield break;
        }

        int from = (int)(part.Start.Value - baseAddress.Value);
        int end = from + (int)part.Size;

        for (int match; (match = NextMatch(pattern, buffer.Span[..end], ref from)) >= 0;)
        {
            yield return baseAddress + match;
        }
    }

    /// <summary>
    ///     Searches <paramref name="range"/> of <paramref name="source"/> for <paramref name="pattern"/> in chunks of
    ///     <see cref="ChunkSize"/> bytes.
    /// </summary>
    /// <remarks>
    ///     A chunk whose read fails is searched only in its readable parts.
    /// </remarks>
    /// <param name="source">The bytes to read from.</param>
    /// <param name="range">The bytes to search. A match counts only when all of its bytes are inside it.</param>
    /// <param name="pattern">The pattern to search for.</param>
    /// <returns>
    ///     The addresses the pattern matches at in ascending order, overlapping matches included.
    /// </returns>
    public static IEnumerable<Address> ScanRange(IMemoryBytes source, MemoryRange range, ScanPattern pattern)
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

                if (source.Read(chunk.Start, buffer.AsSpan(0, taken)).IsOk)
                {
                    for (int from = 0, match; (match = NextMatch(pattern, buffer.AsSpan(0, taken), ref from)) >= 0;)
                    {
                        yield return chunk.Start + match;
                    }
                }
                else
                {
                    foreach (var (partStart, partEnd) in ReadParts(source, chunk, buffer))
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

    private static Result<IEnumerable<MemoryRange>> ReadableRanges(IMemoryRegions regions, MemoryRange range)
    {
        if (!regions.GetRegions(range).TryUnwrap(out var list, out var error))
        {
            return error;
        }

        return Result.Ok(list.MergeReadable());
    }

    private static IEnumerable<MemoryRange> ClampIterator(IEnumerable<MemoryRange> readable, MemoryRange range)
    {
        foreach (var merged in readable)
        {
            if (TryClamp(merged, range, out var part))
            {
                yield return part;
            }
        }
    }

    // Cuts a region to the range. Compares with offsets from the start of each, because End wraps to 0 for a range at
    // the top of memory.
    private static bool TryClamp(MemoryRange region, MemoryRange range, out MemoryRange part)
    {
        part = default;

        ulong skip = range.Start > region.Start ? range.Start.Value - region.Start.Value : 0;
        if (skip >= region.Size)
        {
            return false;
        }

        Address start = new(region.Start.Value + skip);
        ulong offset = start.Value - range.Start.Value;
        if (offset >= range.Size)
        {
            return false;
        }

        part = new(start, Math.Min(region.Size - skip, range.Size - offset));
        return true;
    }

    // Lists the regions when the first match is asked for, because the caller may never enumerate the search. Searches
    // the whole range in chunks when the listing fails, because a chunk read still finds the readable bytes.
    private static IEnumerable<Address> RegionsIterator(IMemoryBytes source, IMemoryRegions regions, MemoryRange range, ScanPattern pattern)
    {
        if (!ReadableRanges(regions, range).TryUnwrap(out var readable))
        {
            foreach (var match in ScanRange(source, range, pattern))
            {
                yield return match;
            }

            yield break;
        }

        foreach (var part in ClampIterator(readable, range))
        {
            foreach (var match in ScanRange(source, part, pattern))
            {
                yield return match;
            }
        }
    }

    // Reads the readable parts of a chunk whose one read failed, each as offsets into the buffer in ascending order.
    // Gets the regions when the source lists them, because that costs 1 call. Splits the failed read at page
    // borders otherwise, so one unreadable page costs only that page. Takes the page size of the layout when the
    // source is a memory, because only a memory has a layout.
    private static List<(int Start, int End)> ReadParts(IMemoryBytes source, MemoryRange chunk, byte[] buffer)
    {
        List<(int Start, int End)> parts = [];
        int pageSize = source is IMemory memory ? memory.Layout.PageSize : MemoryLayout.DefaultPageSize;

        if (source is IMemoryRegions regions && ReadableRanges(regions, chunk).TryUnwrap(out var readable))
        {
            foreach (var range in ClampIterator(readable, chunk))
            {
                int from = (int)(range.Start.Value - chunk.Start.Value);
                ReadOrSplit(source, chunk.Start, buffer, pageSize, from, from + (int)range.Size, parts);
            }

            return parts;
        }

        SplitPart(source, chunk.Start, buffer, pageSize, 0, (int)chunk.Size, parts);
        return parts;
    }

    // Adds the part when it reads and splits it otherwise. Joins a part to the one before when they touch, so a match
    // across both is found.
    private static void ReadOrSplit(
        IMemoryBytes source,
        Address start,
        byte[] buffer,
        int pageSize,
        int from,
        int to,
        List<(int Start, int End)> parts)
    {
        if (source.Read(start + from, buffer.AsSpan(from, to - from)).IsErr)
        {
            SplitPart(source, start, buffer, pageSize, from, to, parts);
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
    private static void SplitPart(IMemoryBytes source, Address start, byte[] buffer, int pageSize, int from, int to, List<(int Start, int End)> parts)
    {
        // Page borders sit at the offsets where offset + misalign is a multiple of the page size.
        long misalign = (long)(start.Value % (ulong)pageSize);
        long middle = from + ((to - from) / 2);
        long border = ((middle + misalign) / pageSize * pageSize) - misalign;
        if (border <= from)
        {
            border += pageSize;
        }

        if (border >= to)
        {
            return;
        }

        ReadOrSplit(source, start, buffer, pageSize, from, (int)border, parts);
        ReadOrSplit(source, start, buffer, pageSize, (int)border, to, parts);
    }
}
