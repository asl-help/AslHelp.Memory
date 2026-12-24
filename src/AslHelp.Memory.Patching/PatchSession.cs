using AslHelp.Logging;
using AslHelp.Memory.Errors;
using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Pools;
using AslHelp.Memory.Patching.Relocation;
using AslHelp.Memory.Patching.Stubs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents a session that runs the code of an <see cref="IStubBody"/> at the start of functions in a running x86 or
///     x64 process and puts the original code back on <see cref="Dispose"/>.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="CaptureCalls"/>, <see cref="CaptureReturns"/>, <see cref="CountCalls"/>, <see cref="Install"/> and
///         <see cref="Dispose"/> can be called from several threads at the same time.
///     </para>
///     <para>
///         Several sessions can patch the same function. Dispose the last session first, because a session doesn't restore
///         a function that something else patched after it.
///     </para>
/// </remarks>
public sealed class PatchSession : IDisposable
{
    private readonly bool _is64Bit;

    // Includes a patch whose install failed when its original bytes couldn't be written back.
    private readonly List<CodePatch> _jumps = [];
    private readonly object _lock = new();
    private readonly Logger _logger;
    private readonly IMemoryPatcher _memory;
    private readonly List<PatchPool> _pools = [];

    private bool _isDisposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PatchSession"/> class.
    /// </summary>
    /// <param name="memory">The memory of the process.</param>
    /// <param name="logger">The logger for what <see cref="Dispose"/> has to leave in the process.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="memory"/> is <see langword="null"/>.
    /// </exception>
    public PatchSession(IMemoryPatcher memory, Logger? logger = null)
    {
        _memory = memory ?? throw new ArgumentNullException(nameof(memory));
        _logger = logger ?? new Logger();
        _is64Bit = memory.Layout.PointerSize == sizeof(ulong);
    }

    /// <summary>
    ///     Patches a function so that it copies the arguments of its latest call.
    /// </summary>
    /// <remarks>
    ///     A call from one thread isn't captured while the arguments of a call from another thread are being copied.
    /// </remarks>
    /// <param name="entry">The address of the first instruction of the function.</param>
    /// <param name="arguments">The arguments to copy.</param>
    /// <returns>
    ///     The capture, an <see cref="UnencodableArgumentError"/> if an argument is in a register that the process doesn't have
    ///     or larger than its register, or the error of <see cref="Install"/>.
    /// </returns>
    public Result<CallCapture> CaptureCalls(Address entry, params ReadOnlySpan<CallArgument> arguments)
    {
        if (!CaptureLayout.Create(arguments, _is64Bit).TryUnwrap(out var layout, out var error)
            || !Install(entry, new CaptureBody(layout)).TryUnwrap(out var patch, out error))
        {
            return error;
        }

        return new CallCapture(_memory, patch.Record, layout);
    }

    /// <summary>
    ///     Patches a function so that it copies the return value of its latest finished call.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The patch changes the return address of every call. An exception that leaves the function probably crashes an
    ///         x64 process, so don't use this for a function that throws to its caller.
    ///     </para>
    ///     <para>
    ///         A return isn't captured while another thread is copying its own return value. The same goes for a call that
    ///         starts while 64 others are running. The function runs as usual in both cases.
    ///     </para>
    ///     <para>
    ///         The memory of the patch stays allocated until the process exits, because a running call returns into it.
    ///     </para>
    /// </remarks>
    /// <param name="entry">The address of the first instruction of the function.</param>
    /// <param name="value">The return value to copy.</param>
    /// <returns>
    ///     The capture, an <see cref="UnencodableReturnValueError"/> if the register can't have a value of that size, or the
    ///     error of <see cref="Install"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="value"/> is <see langword="null"/>.
    /// </exception>
    public Result<ReturnCapture> CaptureReturns(Address entry, ReturnValue value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!ReturnCaptureLayout.Create(value, _is64Bit).TryUnwrap(out var layout, out var error)
            || !Install(entry, new ReturnCaptureBody(layout)).TryUnwrap(out var patch, out error))
        {
            return error;
        }

        return new ReturnCapture(_memory, patch.Record, layout);
    }

    /// <summary>
    ///     Patches a function so that it counts its calls.
    /// </summary>
    /// <remarks>
    ///     A function that calls itself counts those calls too. Several counters of 1 function count on their own.
    /// </remarks>
    /// <param name="entry">The address of the first instruction of the function.</param>
    /// <returns>
    ///     The counter, or the error of <see cref="Install"/>.
    /// </returns>
    public Result<CallCounter> CountCalls(Address entry)
    {
        if (!Install(entry, new CallCountBody()).TryUnwrap(out var patch, out var error))
        {
            return error;
        }

        return new CallCounter(_memory, patch.Record);
    }

    /// <summary>
    ///     Patches a function so that it runs the code of a body first on every call.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A function can have several patches. The body of the last one runs first.
    ///     </para>
    ///     <para>
    ///         The threads of the process are suspended while the entry of the function is overwritten. A failed install puts
    ///         the original code back, and <see cref="Dispose"/> tries that again if the write fails. An exception of
    ///         <see cref="IStubBody.Emit"/> reaches the caller before the function is changed.
    ///     </para>
    ///     <para>
    ///         The new patch replaces every patch that a process left at the entry when it exited without a call of
    ///         <see cref="Dispose"/>. The replaced patches stay in memory until the patched process exits.
    ///     </para>
    /// </remarks>
    /// <param name="entry">The address of the first instruction of the function.</param>
    /// <param name="body">The code to run.</param>
    /// <returns>
    ///     The patch, or the error if the function couldn't be patched. That is an
    ///     <see cref="UndecodableInstructionError"/>, a <see cref="BranchIntoInstructionError"/>, a
    ///     <see cref="FunctionTooShortError"/> or a <see cref="TargetOutOfReachError"/> if the first instructions can't be
    ///     copied, a <see cref="ThreadNotSuspendedError"/> if a thread couldn't be suspended, or the error of a call on the
    ///     memory.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="body"/> is <see langword="null"/>.
    /// </exception>
    public Result<CodePatch> Install(Address entry, IStubBody body)
    {
        ArgumentNullException.ThrowIfNull(body);

        lock (_lock)
        {
            if (_isDisposed)
            {
                return PatchError.SessionDisposed();
            }

            // Repeats until the stub has a copy of the code that the jump overwrites, because another session can change
            // the entry while the stub is built.
            while (true)
            {
                if (!ReadCode(entry).TryUnwrap(out byte[]? code, out var error)
                    || !PlaceStub(entry, RemoveExitedPatches(entry, code), body).TryUnwrap(out var placed, out error))
                {
                    return error;
                }

                var (pool, stub) = placed;
                byte[] replaced = code.AsSpan(0, InstructionRelocator.JumpLength).ToArray();
                byte[] jump = StubAssembler.AssembleJump(entry, stub.Address);
                CodePatch patch = new(entry, stub.Record.Start, stub.Header.Original, replaced, jump, pool);
                if (!WriteJump(patch, stub, code).TryUnwrap(out bool isWritten, out error))
                {
                    return error;
                }

                if (isWritten)
                {
                    return patch;
                }
            }
        }
    }

    /// <summary>
    ///     Puts the original code of every patched function back and releases the memory of the patches.
    /// </summary>
    /// <remarks>
    ///     Memory that a thread can still run code in stays allocated until the process exits. A function that something
    ///     else changed after the install isn't restored. Another call tries again when the threads of the process couldn't
    ///     be suspended or found, or when a write failed.
    /// </remarks>
    public void Dispose()
    {
        lock (_lock)
        {
            _isDisposed = true;
            if (_pools.Count == 0)
            {
                return;
            }

            if (!_memory.SuspendThreads().TryUnwrap(out var suspension, out var error))
            {
                _logger.Log(LogLevel.Warning, $"{SR.FormatLogThreadsNotSuspended(error.Message)}");
                return;
            }

            List<PatchPool> unusedPools;
            using (suspension)
            {
                RestoreEntries();
                unusedPools = TakeUnusedPools(suspension);
            }

            foreach (var pool in unusedPools)
            {
                ReleaseOrKeep(pool);
            }
        }
    }

    // Leaves a thread at the entry itself where it is, because it runs the jump next and gets to the body. Includes
    // the instructions at branch targets, because a branch can take a thread into the middle of another instruction.
    private static Result MoveThreads(IThreadSuspension suspension, Address entry, Stub stub)
    {
        var copy = stub.Address + stub.CopyOffset;
        foreach (var (oldOffset, newOffset) in stub.Copy.Instructions.Union(stub.Copy.BranchedInstructions))
        {
            if (oldOffset != 0 && suspension.MoveThreads(entry + oldOffset, copy + newOffset).TryUnwrapErr(out var error))
            {
                return error;
            }
        }

        return Result.Ok();
    }

    // Includes the code from before the patch, because the jump of an exited process's patch is still at the entry when
    // both writes of an install failed.
    private static bool NeedsRestore(CodePatch patch, ReadOnlySpan<byte> current)
    {
        return !current.SequenceEqual(patch.Original)
            && (current.SequenceEqual(patch.Jump) || current.SequenceEqual(patch.Replaced));
    }

    private Result<Stub> Assemble(PatchPool pool, Address entry, byte[] code, IStubBody body)
    {
        return StubAssembler.Assemble(code, entry, pool.NextCode, pool.GetNextRecord(body.RecordSize), body, _is64Bit);
    }

    // Returns null when the code doesn't start with the jump of a patch at this entry.
    private StubHeader? FindHeader(Address entry, byte[] code)
    {
        if (!StubAssembler.TryReadJump(code, entry, out var stub))
        {
            return null;
        }

        // Cuts the address off at 32 bits in a 32-bit process, where a jump can wrap around.
        byte[] bytes = new byte[StubHeader.Size];
        return _memory.Read(_memory.Layout.Truncate(stub - StubHeader.Size), bytes).IsOk
            && StubHeader.TryRead(bytes, out var header)
            && header.Entry == entry
                ? header
                : null;
    }

    // Writes the stub to the first pool it fits in and allocates a pool near the function if there is none.
    private Result<(PatchPool Pool, Stub Stub)> PlaceStub(Address entry, byte[] code, IStubBody body)
    {
        foreach (var pool in _pools)
        {
            if (!pool.CanReach(entry))
            {
                continue;
            }

            if (!Assemble(pool, entry, code, body).TryUnwrap(out var stub, out var stubError))
            {
                // Tries the next pool, because a pool closer to the function can reach what the copied instructions
                // refer to.
                if (stubError is TargetOutOfReachError)
                {
                    continue;
                }

                return stubError;
            }

            if (pool.Fits(stub))
            {
                return WriteStub(pool, stub);
            }
        }

        return PlaceStubInNewPool(entry, code, body);
    }

    // Repeats with a larger pool until the stub fits, because the length of the body can change with the addresses it
    // gets.
    private Result<(PatchPool Pool, Stub Stub)> PlaceStubInNewPool(Address entry, byte[] code, IStubBody body)
    {
        int size = PatchPool.DefaultSize;
        while (true)
        {
            if (!_memory.Allocate(entry, size).TryUnwrap(out var start, out var error))
            {
                return error;
            }

            PatchPool pool = new(start, size, _memory.Layout.PageSize);
            bool isKept = false;
            try
            {
                if (!Assemble(pool, entry, code, body).TryUnwrap(out var stub, out error))
                {
                    return error;
                }

                if (pool.Fits(stub))
                {
                    _pools.Add(pool);
                    isKept = true;
                    return WriteStub(pool, stub);
                }

                size = PatchPool.SizeFor(stub.Code.Length, (int)stub.Record.Size, _memory.Layout.PageSize);
            }
            finally
            {
                // Runs after an exception of the body too, so that the pool doesn't stay behind.
                if (!isKept)
                {
                    ReleaseOrKeep(pool);
                }
            }
        }
    }

    private Result<byte[]> ReadCode(Address entry)
    {
        byte[] code = new byte[InstructionRelocator.MaxDisplacedLength];
        if (!_memory.Read(entry, code).TryUnwrapErr(out var error))
        {
            return code;
        }

        // Tries again without the next page, because a function can end right before one that isn't mapped.
        int pageSize = _memory.Layout.PageSize;
        int pageRest = pageSize - (int)(entry.Value % (ulong)pageSize);
        if (pageRest >= code.Length)
        {
            return error;
        }

        code = new byte[pageRest];
        if (_memory.Read(entry, code).TryUnwrapErr(out error))
        {
            return error;
        }

        return code;
    }

    // Keeps a pool that couldn't be released, so that another Dispose tries again.
    private void ReleaseOrKeep(PatchPool pool)
    {
        if (_memory.Release(pool.Range.Start).TryUnwrapErr(out var error))
        {
            _logger.Log(LogLevel.Warning, $"{SR.FormatLogPoolNotReleased(pool.Range.Start, error.Message)}");
            _pools.Add(pool);
        }
    }

    // Returns the code that the entry had before the patches of exited processes. Stops at the first patch of a running
    // process, because its session still uses it.
    private byte[] RemoveExitedPatches(Address entry, byte[] code)
    {
        while (FindHeader(entry, code) is { } header && !header.Installer.IsRunning())
        {
            code = [.. header.Original, .. code.AsSpan(InstructionRelocator.JumpLength)];
        }

        return code;
    }

    private void RestoreEntries()
    {
        Span<byte> current = stackalloc byte[InstructionRelocator.JumpLength];

        // Starts with the last patch, because its original bytes can be the jump of an earlier patch.
        for (int i = _jumps.Count - 1; i >= 0; i--)
        {
            var patch = _jumps[i];

            // Skips an entry whose later patch couldn't be restored, because the jump of that patch is still there.
            if (_jumps.FindLastIndex(jump => jump.Entry == patch.Entry) != i)
            {
                continue;
            }

            if (_memory.Read(patch.Entry, current).TryUnwrapErr(out var error)
                || (NeedsRestore(patch, current) && _memory.Write(patch.Entry, patch.Original).TryUnwrapErr(out error)))
            {
                _logger.Log(LogLevel.Warning, $"{SR.FormatLogEntryNotRestored(patch.Entry, error.Message)}");
                continue;
            }

            // Leaves the entry to whatever changed it and keeps the pool, because that code can still jump to the stub.
            if (!NeedsRestore(patch, current) && !current.SequenceEqual(patch.Original))
            {
                _logger.Log(LogLevel.Warning, $"{SR.FormatLogEntryChanged(patch.Entry)}");
                patch.Pool.StaysAllocated = true;
            }

            _jumps.RemoveAt(i);
        }
    }

    // Removes every pool that no jump of this session goes to any more and returns the ones no thread can get into. Keeps
    // a pool when the threads can't be found, so that another Dispose tries again.
    private List<PatchPool> TakeUnusedPools(IThreadSuspension suspension)
    {
        List<PatchPool> unused = [];
        for (int i = _pools.Count - 1; i >= 0; i--)
        {
            var pool = _pools[i];
            if (_jumps.Exists(patch => patch.Pool == pool))
            {
                continue;
            }

            bool isUsed = pool.StaysAllocated;
            if (!isUsed && !suspension.IsAnyThreadIn(pool.Range).TryUnwrap(out isUsed, out var error))
            {
                _logger.Log(LogLevel.Warning, $"{SR.FormatLogThreadsNotFound(pool.Range.Start, error.Message)}");
                continue;
            }

            _pools.RemoveAt(i);
            if (isUsed)
            {
                _logger.Log(LogLevel.Warning, $"{SR.FormatLogPoolStaysAllocated(pool.Range.Start)}");
                continue;
            }

            unused.Add(pool);
        }

        return unused;
    }

    // Writes the jump and moves the threads, or puts the original bytes back before any thread resumes. Returns false
    // without a write when the entry no longer has the code that the stub was built from.
    private Result<bool> WriteJump(CodePatch patch, Stub stub, byte[] code)
    {
        if (!_memory.SuspendThreads().TryUnwrap(out var suspension, out var error))
        {
            return error;
        }

        using (suspension)
        {
            if (!ReadCode(patch.Entry).TryUnwrap(out byte[]? current, out error))
            {
                return error;
            }

            if (!current.AsSpan().SequenceEqual(code))
            {
                return false;
            }

            patch.Pool.Take(stub);

            var written = _memory.Write(patch.Entry, patch.Jump);
            var result = written.IsOk ? MoveThreads(suspension, patch.Entry, stub) : written;
            bool isRestored = result.IsErr && _memory.Write(patch.Entry, patch.Original).IsOk;
            if (!isRestored)
            {
                _jumps.Add(patch);
            }

            // Keeps the pool allocated once a thread can be in the copy, because the return address of a call in the copy
            // points into the pool while the called function runs. A failed move can leave earlier threads there.
            if (written.IsOk || !isRestored)
            {
                patch.Pool.StaysAllocated |= stub.KeepsReturnAddresses;
            }

            if (result.TryUnwrapErr(out error))
            {
                return error;
            }

            return true;
        }
    }

    private Result<(PatchPool Pool, Stub Stub)> WriteStub(PatchPool pool, Stub stub)
    {
        if ((stub.Record.Size != 0
                && _memory.Write(stub.Record.Start, new byte[stub.Record.Size]).TryUnwrapErr(out var error))
            || _memory.Write(stub.Address - StubHeader.Size, [.. stub.Header.ToArray(), .. stub.Code]).TryUnwrapErr(out error))
        {
            return error;
        }

        return (pool, stub);
    }
}
