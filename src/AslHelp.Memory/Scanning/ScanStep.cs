using AslHelp.Memory.Pe;
using AslHelp.Memory.Scanning.Errors;
using System;
using System.Collections.Generic;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Provides the steps of a scan.
/// </summary>
/// <remarks>
///     A step that returns <c>IScanStep&lt;IMemoryBytes&gt;</c> runs in <see cref="Scan.Buffer"/> and in
///     <see cref="Scan.Memory(IMemory, MemoryRange, IEnumerable{IScanStep{IMemory}})"/>. A step that returns
///     <c>IScanStep&lt;IMemory&gt;</c> needs a layout, so it only runs in a memory scan.
/// </remarks>
public static class ScanStep
{
    /// <summary>
    ///     The number of bytes of a 32-bit operand, which ends most instructions that reference an address.
    /// </summary>
    internal const int OperandSize = sizeof(int);

    /// <summary>
    ///     Creates the step that returns the address of every match of a signature in the area, nearest the end first.
    /// </summary>
    /// <remarks>
    ///     The step searches the whole area and ignores the position before it.
    /// </remarks>
    /// <param name="signature">The signature to search for, as in <c>48 8B 05 ????????</c>.</param>
    /// <param name="offset">The number of bytes to add to each match.</param>
    /// <returns>
    ///     The step that reaches every match of <paramref name="signature"/> plus <paramref name="offset"/>, highest first.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="signature"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="FormatException">
    ///     <paramref name="signature"/> is empty or has an odd number of digits.
    /// </exception>
    public static IScanStep<IMemoryBytes> Backward(string signature, int offset = 0)
    {
        return Backward(ScanPattern.Parse(signature), offset);
    }

    /// <summary>
    ///     Creates the step that returns the address of every match of a pattern in the area, nearest the end first.
    /// </summary>
    /// <remarks>
    ///     The step searches the whole area and ignores the position before it.
    /// </remarks>
    /// <param name="pattern">The pattern to search for.</param>
    /// <param name="offset">The number of bytes to add to each match.</param>
    /// <returns>
    ///     The step that reaches every match of <paramref name="pattern"/> plus <paramref name="offset"/>, highest first.
    /// </returns>
    public static IScanStep<IMemoryBytes> Backward(ScanPattern pattern, int offset = 0)
    {
        return new BackwardStep(pattern, offset);
    }

    /// <summary>
    ///     Creates the step that returns the address of an export of the image the area starts at.
    /// </summary>
    /// <remarks>
    ///     The step ignores the position before it. An error shows the module of the area, or the start of a bare range.
    /// </remarks>
    /// <param name="name">The name of the export, such as <c>mono_get_root_domain</c>.</param>
    /// <param name="offset">The number of bytes to add to the address of the export.</param>
    /// <returns>
    ///     The step that reaches the export plus <paramref name="offset"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="name"/> is <see langword="null"/>.
    /// </exception>
    public static IScanStep<IMemory> Export(string name, int offset = 0)
    {
        ArgumentNullException.ThrowIfNull(name);

        return new ExportStep(name, offset);
    }

    /// <summary>
    ///     Creates the step that returns the address of every match of a signature in the area, in ascending order.
    /// </summary>
    /// <remarks>
    ///     The step searches the whole area and ignores the position before it.
    /// </remarks>
    /// <param name="signature">The signature to search for, as in <c>48 8B 05 ????????</c>.</param>
    /// <param name="offset">The number of bytes to add to each match.</param>
    /// <returns>
    ///     The step that reaches every match of <paramref name="signature"/> plus <paramref name="offset"/>, lowest first.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="signature"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="FormatException">
    ///     <paramref name="signature"/> is empty or has an odd number of digits.
    /// </exception>
    public static IScanStep<IMemoryBytes> Forward(string signature, int offset = 0)
    {
        return Forward(ScanPattern.Parse(signature), offset);
    }

    /// <summary>
    ///     Creates the step that returns the address of every match of a pattern in the area, in ascending order.
    /// </summary>
    /// <remarks>
    ///     The step searches the whole area and ignores the position before it.
    /// </remarks>
    /// <param name="pattern">The pattern to search for.</param>
    /// <param name="offset">The number of bytes to add to each match.</param>
    /// <returns>
    ///     The step that reaches every match of <paramref name="pattern"/> plus <paramref name="offset"/>, lowest first.
    /// </returns>
    public static IScanStep<IMemoryBytes> Forward(ScanPattern pattern, int offset = 0)
    {
        return new ForwardStep(pattern, offset);
    }

    /// <summary>
    ///     Creates the step that adds a number of bytes to the position, without reading anything.
    /// </summary>
    /// <param name="offset">The number of bytes to add, negative to move back.</param>
    /// <returns>
    ///     The step that reaches the position plus <paramref name="offset"/>.
    /// </returns>
    public static IScanStep<IMemoryBytes> Offset(int offset)
    {
        return new OffsetStep(offset);
    }

    /// <summary>
    ///     Creates the step that reads the address the operand at the position refers to.
    /// </summary>
    /// <param name="read">How the operand encodes the address.</param>
    /// <param name="offset">The number of bytes to add to the address that was read.</param>
    /// <param name="instructionRest">The number of bytes from the operand to the end of its instruction.</param>
    /// <returns>
    ///     The step that reaches the address that was read plus <paramref name="offset"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="read"/> is <see langword="null"/>.
    /// </exception>
    public static IScanStep<IMemory> Read(ScanRead read, int offset = 0, int instructionRest = OperandSize)
    {
        ArgumentNullException.ThrowIfNull(read);

        return new ReadStep(read, offset, instructionRest);
    }

    /// <summary>
    ///     Starts a step that searches a window of <paramref name="size"/> bytes next to the position.
    /// </summary>
    /// <param name="size">The number of bytes the window spans.</param>
    /// <returns>
    ///     The window, whose methods create the step.
    /// </returns>
    public static ScanWindow Within(int size)
    {
        return new(size);
    }
}

file sealed class BackwardStep(
    ScanPattern pattern,
    int offset) : IScanStep<IMemoryBytes>
{
    // Collects every match, because the search only runs in ascending order.
    public Result<IEnumerable<Address>> Resolve(IMemoryBytes source, ScanArea area, Address position)
    {
        List<Address> matches = [];
        foreach (var match in PatternSearch.Find(source, area.Range, pattern))
        {
            matches.Add(match + offset);
        }

        if (matches.Count == 0)
        {
            return new PatternNotFoundError(pattern, area);
        }

        matches.Reverse();
        return Result.Ok<IEnumerable<Address>>(matches);
    }
}

file sealed class ExportStep(
    string name,
    int offset) : IScanStep<IMemory>
{
    public Result<IEnumerable<Address>> Resolve(IMemory source, ScanArea area, Address position)
    {
        var export = area.Module is { } module
            ? source.FindExport(module, name)
            : source.FindExport(area.Range, name);

        if (!export.TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return Result.Ok<IEnumerable<Address>>([address + offset]);
    }
}

file sealed class ForwardStep(
    ScanPattern pattern,
    int offset) : IScanStep<IMemoryBytes>
{
    // Finds the first match before it returns, because a pattern that isn't in the area fails the step. Ends that search
    // there, so a caller that never enumerates the matches doesn't keep a rented buffer.
    public Result<IEnumerable<Address>> Resolve(IMemoryBytes source, ScanArea area, Address position)
    {
        foreach (var first in PatternSearch.Find(source, area.Range, pattern))
        {
            return Result.Ok(Matches(source, area.Range, first));
        }

        return new PatternNotFoundError(pattern, area);
    }

    // Searches the rest of the range after the first match only on the second MoveNext.
    private IEnumerable<Address> Matches(IMemoryBytes source, MemoryRange range, Address first)
    {
        yield return first + offset;

        ulong skipped = first.Value - range.Start.Value + 1;
        foreach (var match in PatternSearch.Find(source, new MemoryRange(first + 1, range.Size - skipped), pattern))
        {
            yield return match + offset;
        }
    }
}

file sealed class OffsetStep(
    int offset) : IScanStep<IMemoryBytes>
{
    public Result<IEnumerable<Address>> Resolve(IMemoryBytes source, ScanArea area, Address position)
    {
        return Result.Ok<IEnumerable<Address>>([position + offset]);
    }
}

file sealed class ReadStep(
    ScanRead read,
    int offset,
    int instructionRest) : IScanStep<IMemory>
{
    public Result<IEnumerable<Address>> Resolve(IMemory source, ScanArea area, Address position)
    {
        if (!read.Read(source, position, instructionRest).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return Result.Ok<IEnumerable<Address>>([address + offset]);
    }
}
