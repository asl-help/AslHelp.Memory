using System.Collections.Generic;

namespace AslHelp.Memory.Patching.Tests.Fakes;

/// <summary>
///     Suspends threads that only exist as the addresses they stand at.
/// </summary>
internal sealed class FakeThreadSuspension(
    List<string> calls) : IThreadSuspension
{
    public ResultError? FindError { get; set; }

    /// <summary>
    ///     Gets the instruction pointer of every thread.
    /// </summary>
    public List<Address> InstructionPointers { get; } = [];

    public ResultError? MoveError { get; set; }

    public void Dispose()
    {
        calls.Add("resume");
    }

    public Result<bool> IsAnyThreadIn(MemoryRange range)
    {
        if (FindError is not null)
        {
            return FindError;
        }

        return InstructionPointers.Exists(range.Contains);
    }

    public Result MoveThreads(Address oldAddress, Address newAddress)
    {
        calls.Add($"move {oldAddress}");
        if (MoveError is not null)
        {
            return MoveError;
        }

        for (int i = 0; i < InstructionPointers.Count; i++)
        {
            if (InstructionPointers[i] == oldAddress)
            {
                InstructionPointers[i] = newAddress;
            }
        }

        return Result.Ok();
    }
}
