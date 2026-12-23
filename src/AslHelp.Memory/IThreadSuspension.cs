using System;

namespace AslHelp.Memory;

/// <summary>
///     Defines the suspended threads of a target. <see cref="IDisposable.Dispose"/> resumes them.
/// </summary>
public interface IThreadSuspension : IDisposable
{
    /// <summary>
    ///     Moves every suspended thread whose instruction pointer is at one address to another address.
    /// </summary>
    /// <param name="oldAddress">The address the instruction pointer has to be at.</param>
    /// <param name="newAddress">The address the instruction pointer is set to.</param>
    /// <returns>
    ///     A successful result, also when no thread is at <paramref name="oldAddress"/>, or the error if the instruction
    ///     pointer of a thread couldn't be read or set.
    /// </returns>
    Result MoveThreads(Address oldAddress, Address newAddress);
}
