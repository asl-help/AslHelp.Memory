using AslHelp.Memory.Errors;
using AslHelp.Memory.Scanning.Errors;
using System;
using System.Collections.Generic;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Provides scans that run a list of steps over a buffer or over the memory of a target.
/// </summary>
/// <remarks>
///     The position starts at the start of the area. Each step turns 1 position into the positions it reaches. Each of
///     those runs through the later steps before the next one does. Results come back lazily in the order of the first
///     step's matches, so taking the first result stops the scan there. A position whose step fails is skipped. Results
///     aren't deduplicated. A scan without steps returns the start of the area. A step that ignores the position before it
///     has to be the first step.
/// </remarks>
public static class AobScan
{
    /// <summary>
    ///     Runs <paramref name="steps"/> over <paramref name="buffer"/>.
    /// </summary>
    /// <param name="buffer">The bytes to search.</param>
    /// <param name="steps">The steps to run in order. A step that needs a memory doesn't convert to this type.</param>
    /// <returns>
    ///     The offsets in <paramref name="buffer"/> that the steps reach.
    /// </returns>
    /// <exception cref="ArgumentException">
    ///     A step is <see langword="null"/>. A step after the first one ignores the position before it.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="steps"/> is <see langword="null"/>.
    /// </exception>
    public static IEnumerable<int> Buffer(ReadOnlyMemory<byte> buffer, IEnumerable<IScanStep<IMemoryBytes>> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);

        IScanStep<IMemoryBytes>[] copied = [.. steps];
        ThrowIfStepInvalid(copied);

        return BufferIterator(buffer, copied);
    }

    /// <summary>
    ///     Runs <paramref name="steps"/> over <paramref name="range"/> of <paramref name="memory"/>.
    /// </summary>
    /// <param name="memory">The memory to read from.</param>
    /// <param name="range">The bytes to search.</param>
    /// <param name="steps">The steps to run in order.</param>
    /// <returns>
    ///     The addresses the steps reach.
    /// </returns>
    /// <exception cref="ArgumentException">
    ///     A step is <see langword="null"/>. A step after the first one ignores the position before it.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="memory"/> or <paramref name="steps"/> is <see langword="null"/>.
    /// </exception>
    public static IEnumerable<Address> Memory(IMemory memory, MemoryRange range, IEnumerable<IScanStep<IMemory>> steps)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(steps);

        IScanStep<IMemory>[] copied = [.. steps];
        ThrowIfStepInvalid(copied);

        return MemoryIterator(memory, new ScanArea(range), copied);
    }

    /// <summary>
    ///     Runs <paramref name="steps"/> over the image of <paramref name="module"/> in <paramref name="memory"/>.
    /// </summary>
    /// <param name="memory">The memory to read from.</param>
    /// <param name="module">The module whose image to search.</param>
    /// <param name="steps">The steps to run in order.</param>
    /// <returns>
    ///     The addresses the steps reach.
    /// </returns>
    /// <exception cref="ArgumentException">
    ///     A step is <see langword="null"/>. A step after the first one ignores the position before it.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="memory"/>, <paramref name="module"/> or <paramref name="steps"/> is <see langword="null"/>.
    /// </exception>
    public static IEnumerable<Address> Memory(IMemory memory, MemoryModule module, IEnumerable<IScanStep<IMemory>> steps)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(steps);

        IScanStep<IMemory>[] copied = [.. steps];
        ThrowIfStepInvalid(copied);

        return MemoryIterator(memory, new ScanArea(module), copied);
    }

    /// <summary>
    ///     Runs <paramref name="steps"/> from the start of <paramref name="area"/> and returns the end of every path.
    /// </summary>
    /// <typeparam name="TSource">The type of bytes or memory the steps read from.</typeparam>
    /// <param name="source">The bytes or the memory to read from.</param>
    /// <param name="area">The area to search.</param>
    /// <param name="steps">The steps to run in order.</param>
    /// <returns>
    ///     An outcome for each path, with the address it reached or the step that failed.
    /// </returns>
    /// <exception cref="ArgumentException">
    ///     A step is <see langword="null"/>. A step after the first one ignores the position before it.
    /// </exception>
    internal static IEnumerable<ScanOutcome> Follow<TSource>(TSource source, ScanArea area, IScanStep<TSource>[] steps)
        where TSource : IMemoryBytes
    {
        ThrowIfStepInvalid(steps);

        return FollowFrom(source, area, steps, 0, area.Range.Start);
    }

    private static IEnumerable<int> BufferIterator(ReadOnlyMemory<byte> buffer, IScanStep<IMemoryBytes>[] steps)
    {
        BufferSource source = new(buffer);
        ScanArea area = new(new MemoryRange(Address.Zero, (ulong)buffer.Length));

        foreach (var outcome in FollowFrom(source, area, steps, 0, area.Range.Start))
        {
            if (outcome.Error is null)
            {
                // Wraps the 64-bit position to an int, because a step can move it below 0 or past int.MaxValue.
                yield return unchecked((int)outcome.Address.Value);
            }
        }
    }

    // Runs the step at index on 1 position and each position it reaches through the later steps, depth first.
    private static IEnumerable<ScanOutcome> FollowFrom<TSource>(
        TSource source,
        ScanArea area,
        IScanStep<TSource>[] steps,
        int index,
        Address position)
        where TSource : IMemoryBytes
    {
        if (index == steps.Length)
        {
            yield return new(position, 0, null);
            yield break;
        }

        if (!steps[index].Resolve(source, area, position).TryUnwrap(out var reached, out var error))
        {
            yield return new(default, index + 1, error);
            yield break;
        }

        bool any = false;
        foreach (var next in reached)
        {
            any = true;

            foreach (var outcome in FollowFrom(source, area, steps, index + 1, next))
            {
                yield return outcome;
            }
        }

        if (!any)
        {
            yield return new(default, index + 1, new ScanStepEmptyError());
        }
    }

    private static IEnumerable<Address> MemoryIterator(IMemory memory, ScanArea area, IScanStep<IMemory>[] steps)
    {
        foreach (var outcome in FollowFrom(memory, area, steps, 0, area.Range.Start))
        {
            if (outcome.Error is null)
            {
                yield return outcome.Address;
            }
        }
    }

    // Checks the steps at the call and not in the iterator, because a wrong list has to fail before anything is
    // enumerated. Skips a custom step in the position check, because only a built-in step marks that it ignores the
    // position.
    private static void ThrowIfStepInvalid<TSource>(IScanStep<TSource>[] steps)
        where TSource : IMemoryBytes
    {
        for (int i = 0; i < steps.Length; i++)
        {
            if (steps[i] is null)
            {
                throw new ArgumentException(SR.FormatScanStepNull(i + 1), nameof(steps));
            }

            if (i > 0 && steps[i] is IAreaStep)
            {
                throw new ArgumentException(SR.FormatScanStepNotFirst(i + 1), nameof(steps));
            }
        }
    }
}

/// <summary>
///     Represents a buffer as bytes at address 0, which a scan searches in place.
/// </summary>
/// <param name="bytes">The bytes.</param>
file sealed class BufferSource(
    ReadOnlyMemory<byte> bytes) : IMemoryBytes, IMemoryScanner
{
    public Result Read(Address address, Span<byte> buffer)
    {
        ulong length = (ulong)bytes.Length;
        if (address.Value > length || (ulong)buffer.Length > length - address.Value)
        {
            return new UnreadableError(address, buffer.Length);
        }

        bytes.Span.Slice((int)address.Value, buffer.Length).CopyTo(buffer);
        return Result.Ok();
    }

    public IEnumerable<Address> Scan(MemoryRange range, ScanPattern pattern)
    {
        return PatternSearch.FindInBuffer(bytes, Address.Zero, range, pattern);
    }
}
