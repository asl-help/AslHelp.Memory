using AslHelp.Memory.Scanning.Errors;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Represents a window of bytes next to the position of a scan, which a search step looks in.
/// </summary>
/// <remarks>
///     A window may reach past the area of the scan. It only stops at the ends of the address space.
/// </remarks>
[SuppressMessage(
    "Performance",
    "CA1815:Override equals and operator equals on value types",
    Justification = "A window only creates steps and is never compared.")]
public readonly struct ScanWindow
{
    private readonly int _size;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScanWindow"/> struct.
    /// </summary>
    /// <param name="size">The number of bytes the window spans.</param>
    internal ScanWindow(int size)
    {
        _size = size;
    }

    /// <summary>
    ///     Creates the step that returns the last match of a signature in the window that ends at the position.
    /// </summary>
    /// <param name="signature">The signature to search for, as in <c>48 8B 05 ????????</c>.</param>
    /// <param name="offset">The number of bytes to add to the match.</param>
    /// <returns>
    ///     The step that reaches the last match of <paramref name="signature"/> plus <paramref name="offset"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="signature"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="FormatException">
    ///     <paramref name="signature"/> is empty or has an odd number of digits.
    /// </exception>
    public IScanStep<IMemoryBytes> Backward(string signature, int offset = 0)
    {
        return Backward(ScanPattern.Parse(signature), offset);
    }

    /// <summary>
    ///     Creates the step that returns the last match of a pattern in the window that ends at the position.
    /// </summary>
    /// <param name="pattern">The pattern to search for.</param>
    /// <param name="offset">The number of bytes to add to the match.</param>
    /// <returns>
    ///     The step that reaches the last match of <paramref name="pattern"/> plus <paramref name="offset"/>.
    /// </returns>
    public IScanStep<IMemoryBytes> Backward(ScanPattern pattern, int offset = 0)
    {
        return new WindowBackwardStep(pattern, _size, offset);
    }

    /// <summary>
    ///     Creates the step that returns the first match of a signature in the window that starts at the position.
    /// </summary>
    /// <param name="signature">The signature to search for, as in <c>48 8B 05 ????????</c>.</param>
    /// <param name="offset">The number of bytes to add to the match.</param>
    /// <returns>
    ///     The step that reaches the first match of <paramref name="signature"/> plus <paramref name="offset"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="signature"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="FormatException">
    ///     <paramref name="signature"/> is empty or has an odd number of digits.
    /// </exception>
    public IScanStep<IMemoryBytes> Forward(string signature, int offset = 0)
    {
        return Forward(ScanPattern.Parse(signature), offset);
    }

    /// <summary>
    ///     Creates the step that returns the first match of a pattern in the window that starts at the position.
    /// </summary>
    /// <param name="pattern">The pattern to search for.</param>
    /// <param name="offset">The number of bytes to add to the match.</param>
    /// <returns>
    ///     The step that reaches the first match of <paramref name="pattern"/> plus <paramref name="offset"/>.
    /// </returns>
    public IScanStep<IMemoryBytes> Forward(ScanPattern pattern, int offset = 0)
    {
        return new WindowForwardStep(pattern, _size, offset);
    }
}

file sealed class WindowBackwardStep(
    ScanPattern pattern,
    int size,
    int offset) : IScanStep<IMemoryBytes>
{
    public Result<IEnumerable<Address>> Resolve(IMemoryBytes source, ScanArea area, Address position)
    {
        // Treats a size below 0 as 0, because a window can't span fewer than 0 bytes.
        ulong bytes = (ulong)Math.Max(size, 0);
        MemoryRange window = bytes >= position.Value
            ? new(Address.Zero, position.Value)
            : new(new Address(position.Value - bytes), bytes);

        Address? nearest = null;
        foreach (var match in PatternSearch.Find(source, window, pattern))
        {
            nearest = match;
        }

        if (nearest is not { } found)
        {
            return new PatternNotFoundBeforeError(pattern, size, position);
        }

        return Result.Ok<IEnumerable<Address>>([found + offset]);
    }
}

file sealed class WindowForwardStep(
    ScanPattern pattern,
    int size,
    int offset) : IScanStep<IMemoryBytes>
{
    public Result<IEnumerable<Address>> Resolve(IMemoryBytes source, ScanArea area, Address position)
    {
        // Treats a size below 0 as 0, because a window can't span fewer than 0 bytes. Cuts the window at the top of the
        // address space, because a longer window would go on at address 0.
        ulong bytes = (ulong)Math.Max(size, 0);
        ulong last = ulong.MaxValue - position.Value;
        MemoryRange window = new(position, bytes <= last ? bytes : last + 1);

        foreach (var match in PatternSearch.Find(source, window, pattern))
        {
            return Result.Ok<IEnumerable<Address>>([match + offset]);
        }

        return new PatternNotFoundFromError(pattern, size, position);
    }
}
