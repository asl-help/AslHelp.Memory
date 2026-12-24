using AslHelp.Memory.Patching.Relocation;
using AslHelp.Memory.Patching.Stubs;
using System;

namespace AslHelp.Memory.Patching.Pools;

/// <summary>
///     Represents an allocation that the stubs and records of several patches share.
/// </summary>
/// <remarks>
///     Code grows from the start and records grow down from the end. Code and records never share a page, because a write
///     near running code flushes the pipeline of the processor.
/// </remarks>
/// <param name="start">The address of the first byte of the allocation.</param>
/// <param name="size">The number of bytes in the allocation.</param>
/// <param name="pageSize">The number of bytes of a page in the process.</param>
internal sealed class PatchPool(
    Address start,
    int size,
    int pageSize)
{
    /// <summary>
    ///     The number of bytes in an allocation, unless 1 stub and its record need more.
    /// </summary>
    public const int DefaultSize = 0x1_0000;

    /// <summary>
    ///     The number that the address of every record is a multiple of.
    /// </summary>
    /// <remarks>
    ///     It is 8, because the processor only guarantees that an 8-byte access is atomic at such an address (Intel SDM,
    ///     volume 3A, "Guaranteed Atomic Operations").
    /// </remarks>
    public const int RecordAlignment = sizeof(ulong);

    // Leaves room for the displaced instructions, because the jump back goes to the end of them.
    private const long Reach = int.MaxValue - InstructionRelocator.MaxDisplacedLength;

    private int _codeEnd;
    private int _recordStart = size;

    /// <summary>
    ///     Gets the address of the first instruction of the next stub. The <see cref="StubHeader"/> goes right before it.
    /// </summary>
    public Address NextCode => Range.Start + _codeEnd + StubHeader.Size;

    /// <summary>
    ///     Gets the memory of the allocation.
    /// </summary>
    public MemoryRange Range { get; } = new(start, (ulong)size);

    /// <summary>
    ///     Gets or sets a value indicating whether the allocation has to stay until the process exits, because the process
    ///     can still get into its code when no thread stands in it.
    /// </summary>
    public bool StaysAllocated { get; set; }

    /// <summary>
    ///     Calculates the size of an allocation that a stub, its header and its record fit in.
    /// </summary>
    /// <param name="codeLength">The number of bytes in the stub.</param>
    /// <param name="recordSize">The number of bytes in the record.</param>
    /// <param name="pageSize">The number of bytes of a page in the process.</param>
    /// <returns>
    ///     The number of bytes, a multiple of <see cref="DefaultSize"/>, or <see cref="int.MaxValue"/> if that
    ///     number is too large for an <see langword="int"/>. An allocation of <see cref="int.MaxValue"/> bytes always fails,
    ///     because a function can't reach all of it.
    /// </returns>
    public static int SizeFor(int codeLength, int recordSize, int pageSize)
    {
        long size = RoundUp(RoundUp((long)StubHeader.Size + codeLength, pageSize) + RoundUp(recordSize, pageSize), DefaultSize);
        return (int)Math.Min(size, int.MaxValue);
    }

    /// <summary>
    ///     Checks whether a 32-bit displacement reaches from a function entry to every byte of the pool and back.
    /// </summary>
    /// <param name="entry">The address of the function.</param>
    /// <returns>
    ///     Whether every byte is in reach.
    /// </returns>
    public bool CanReach(Address entry)
    {
        return Range.Start - entry >= -Reach && Range.End - entry <= Reach;
    }

    /// <summary>
    ///     Calculates where the next record of a size goes.
    /// </summary>
    /// <param name="recordSize">The number of bytes in the record.</param>
    /// <returns>
    ///     The memory of the record, which starts at a multiple of 8.
    /// </returns>
    public MemoryRange GetNextRecord(int recordSize)
    {
        return new(Range.Start + ((_recordStart - recordSize) & -RecordAlignment), (ulong)recordSize);
    }

    /// <summary>
    ///     Checks whether a stub at <see cref="NextCode"/> and its record at <see cref="GetNextRecord"/> fit without a
    ///     page that has code and records.
    /// </summary>
    /// <param name="stub">The stub.</param>
    /// <returns>
    ///     Whether both fit.
    /// </returns>
    public bool Fits(Stub stub)
    {
        return GetCodeEnd(stub) <= (GetOffset(stub.Record.Start) & -pageSize);
    }

    /// <summary>
    ///     Takes the space of a stub that <see cref="Fits"/> and of its record.
    /// </summary>
    /// <param name="stub">The stub.</param>
    public void Take(Stub stub)
    {
        _codeEnd = GetCodeEnd(stub);
        _recordStart = GetOffset(stub.Record.Start);
    }

    // Expects a power of 2 as the multiple.
    private static long RoundUp(long value, int multiple)
    {
        return (value + multiple - 1) & -multiple;
    }

    private int GetCodeEnd(Stub stub)
    {
        return GetOffset(stub.Address) + stub.Code.Length;
    }

    private int GetOffset(Address address)
    {
        return (int)(address - Range.Start);
    }
}
