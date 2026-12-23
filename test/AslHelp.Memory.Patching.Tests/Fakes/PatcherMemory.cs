using AslHelp.Memory.Errors;
using System;
using System.Collections.Generic;

namespace AslHelp.Memory.Patching.Tests.Fakes;

/// <summary>
///     Serves code and allocations from host buffers and records every call that changes the target.
/// </summary>
internal sealed class PatcherMemory(
    MemoryLayout layout) : IMemoryPatcher
{
    private readonly List<BufferMemory> _segments = [];

    public List<Address> Allocated { get; } = [];

    /// <summary>
    ///     Gets every write, move, suspend, resume and release in the order it happened.
    /// </summary>
    public List<string> Calls { get; } = [];

    public MemoryLayout Layout { get; } = layout;

    /// <summary>
    ///     Gets or sets the writes that fail.
    /// </summary>
    public Predicate<Address> RefusesWrite { get; set; } = _ => false;

    public List<Address> Released { get; } = [];

    public ResultError? ReleaseError { get; set; }

    public ResultError? SuspendError { get; set; }

    public FakeThreadSuspension Threads => field ??= new(Calls);

    public void Add(Address address, byte[] bytes)
    {
        _segments.Add(new(address, bytes, Layout));
    }

    public Result<Address> Allocate(Address near, int size)
    {
        Address allocation = new((near.Value & ~0xFFFFUL) + (0x10_0000UL * (ulong)(Allocated.Count + 1)));
        Allocated.Add(allocation);
        Add(allocation, new byte[size]);
        return allocation;
    }

    public Result Read(Address address, Span<byte> buffer)
    {
        return _segments.Find(segment => segment.Range.Contains(address)) is { } segment
            ? segment.Read(address, buffer)
            : new UnreadableError(address, buffer.Length);
    }

    public byte[] Read(Address address, int size)
    {
        byte[] bytes = new byte[size];
        Read(address, bytes).Unwrap();
        return bytes;
    }

    public Result Release(Address allocation)
    {
        Calls.Add($"release at {allocation}");
        if (ReleaseError is not null)
        {
            return ReleaseError;
        }

        Released.Add(allocation);
        return Result.Ok();
    }

    public Result<IThreadSuspension> SuspendThreads()
    {
        if (SuspendError is not null)
        {
            return SuspendError;
        }

        Calls.Add("suspend");
        return Threads;
    }

    public Result Write(Address address, ReadOnlySpan<byte> buffer)
    {
        Calls.Add($"write {buffer.Length} at {address}");
        if (RefusesWrite(address))
        {
            return new UnwritableError(address, buffer.Length);
        }

        return _segments.Find(segment => segment.Range.Contains(address)) is { } segment
            ? segment.Write(address, buffer)
            : new UnwritableError(address, buffer.Length);
    }
}
