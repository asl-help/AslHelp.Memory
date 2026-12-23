using AslHelp.Memory.Errors;

namespace AslHelp.Memory;

/// <summary>
///     Defines the memory of a target whose code can be patched, with allocations of executable memory and the suspension
///     of its threads.
/// </summary>
public interface IMemoryPatcher : IMemory, IMemoryWriter
{
    /// <summary>
    ///     Allocates writable memory that the target can run code from.
    /// </summary>
    /// <param name="near">The address whose 32-bit displacements have to reach every byte of the memory.</param>
    /// <param name="size">The number of bytes.</param>
    /// <returns>
    ///     The address of the first byte, or the error if no free memory is in reach or the allocation failed.
    /// </returns>
    Result<Address> Allocate(Address near, int size);

    /// <summary>
    ///     Releases memory that <see cref="Allocate"/> returned.
    /// </summary>
    /// <param name="allocation">The address of the first byte.</param>
    /// <returns>
    ///     A successful result, or the error if the memory couldn't be released.
    /// </returns>
    Result Release(Address allocation);

    /// <summary>
    ///     Suspends every thread of the target.
    /// </summary>
    /// <remarks>
    ///     A thread that exits during the call is skipped. A failed call resumes the threads it suspended.
    /// </remarks>
    /// <returns>
    ///     The suspension, which resumes the threads on <see cref="System.IDisposable.Dispose"/>, or a
    ///     <see cref="ThreadNotSuspendedError"/> if a thread couldn't be suspended.
    /// </returns>
    Result<IThreadSuspension> SuspendThreads();
}
