using AslHelp.Memory.Pe;
using AslHelp.Memory.Scanning.Errors;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace AslHelp.Memory.Scanning;

/// <summary>
///     Provides the steps of a scan.
/// </summary>
/// <remarks>
///     A step that returns <c>IScanStep&lt;IMemoryBytes&gt;</c> runs in <see cref="AobScan.Buffer"/> and in
///     <see cref="AobScan.Memory(IMemory, MemoryRange, IEnumerable{IScanStep{IMemory}})"/>. A step that returns
///     <c>IScanStep&lt;IMemory&gt;</c> needs a layout, so it only runs in a memory scan. Another instruction form is a
///     custom <c>IScanStep&lt;IMemory&gt;</c>.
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
    ///     The step searches the whole area and ignores the position before it, so it only runs as the first step.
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
    ///     The step searches the whole area and ignores the position before it, so it only runs as the first step.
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
    ///     Creates the step that reads the signed 32-bit distance of a near call or jump at the position.
    /// </summary>
    /// <remarks>
    ///     The distance counts from the end of the instruction, which is <paramref name="instructionRest"/> bytes after
    ///     the position.
    /// </remarks>
    /// <param name="offset">The number of bytes to add to the address that was read.</param>
    /// <param name="instructionRest">The number of bytes from the operand to the end of its instruction.</param>
    /// <returns>
    ///     The step that reaches the target of the call or jump plus <paramref name="offset"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="instructionRest"/> is less than 4.
    /// </exception>
    public static IScanStep<IMemory> Displacement(int offset = 0, int instructionRest = OperandSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(instructionRest, OperandSize);

        return new DisplacementStep(offset, instructionRest);
    }

    /// <summary>
    ///     Creates the step that returns the address of an export of the image the area starts at.
    /// </summary>
    /// <remarks>
    ///     The step ignores the position before it, so it only runs as the first step. An error shows the module of the
    ///     area, or the start of a bare range.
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
    ///     The step searches the whole area and ignores the position before it, so it only runs as the first step.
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
    ///     The step searches the whole area and ignores the position before it, so it only runs as the first step.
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
    ///     Creates the step that reads the address of the global the operand at the position refers to.
    /// </summary>
    /// <remarks>
    ///     The step reads through <see cref="MemoryLayout.ReadCodeReference"/>. On <see cref="MemoryLayouts.X64"/> the
    ///     operand is a signed 32-bit displacement from the end of the instruction. On a layout that doesn't override the
    ///     rule, it's the absolute address.
    /// </remarks>
    /// <param name="offset">The number of bytes to add to the address that was read.</param>
    /// <param name="instructionRest">The number of bytes from the operand to the end of its instruction.</param>
    /// <returns>
    ///     The step that reaches the global plus <paramref name="offset"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="instructionRest"/> is less than 4.
    /// </exception>
    public static IScanStep<IMemory> Global(int offset = 0, int instructionRest = OperandSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(instructionRest, OperandSize);

        return new GlobalStep(offset, instructionRest);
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
    ///     Creates the step that reads the pointer at the position.
    /// </summary>
    /// <remarks>
    ///     The pointer has the pointer size and the byte order of the layout.
    /// </remarks>
    /// <param name="offset">The number of bytes to add to the pointer that was read.</param>
    /// <returns>
    ///     The step that reaches the pointer plus <paramref name="offset"/>.
    /// </returns>
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "A route document spells this read 'pointer'.")]
    public static IScanStep<IMemory> Pointer(int offset = 0)
    {
        return new PointerStep(offset);
    }

    /// <summary>
    ///     Starts a step that searches a window of <paramref name="size"/> bytes next to the position.
    /// </summary>
    /// <param name="size">The number of bytes the window spans.</param>
    /// <returns>
    ///     The window, whose methods create the step.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="size"/> is negative.
    /// </exception>
    public static ScanWindow Within(int size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);

        return new(size);
    }
}

file sealed class BackwardStep(
    ScanPattern pattern,
    int offset) : IScanStep<IMemoryBytes>, IAreaStep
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

file sealed class DisplacementStep(
    int offset,
    int instructionRest) : IScanStep<IMemory>
{
    public Result<IEnumerable<Address>> Resolve(IMemory source, ScanArea area, Address position)
    {
        if (!source.ReadDisplacementAddress(position, instructionRest).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return Result.Ok<IEnumerable<Address>>([address + offset]);
    }
}

file sealed class ExportStep(
    string name,
    int offset) : IScanStep<IMemory>, IAreaStep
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
    int offset) : IScanStep<IMemoryBytes>, IAreaStep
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

file sealed class GlobalStep(
    int offset,
    int instructionRest) : IScanStep<IMemory>
{
    public Result<IEnumerable<Address>> Resolve(IMemory source, ScanArea area, Address position)
    {
        if (!source.Layout.ReadCodeReference(source, position, instructionRest).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return Result.Ok<IEnumerable<Address>>([address + offset]);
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

file sealed class PointerStep(
    int offset) : IScanStep<IMemory>
{
    public Result<IEnumerable<Address>> Resolve(IMemory source, ScanArea area, Address position)
    {
        if (!source.ReadPointer(position).TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return Result.Ok<IEnumerable<Address>>([address + offset]);
    }
}
