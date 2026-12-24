using AslHelp.Memory.Patching.Pools;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents a patch that makes a function run the code of an <see cref="IStubBody"/> before its own.
/// </summary>
public sealed class CodePatch
{
    internal CodePatch(Address entry, Address record, byte[] original, byte[] replaced, byte[] jump, PatchPool pool)
    {
        Entry = entry;
        Jump = jump;
        Original = original;
        Pool = pool;
        Record = record;
        Replaced = replaced;
    }

    /// <summary>
    ///     Gets the address of the function.
    /// </summary>
    public Address Entry { get; }

    /// <summary>
    ///     Gets the address of the record of the <see cref="IStubBody"/>.
    /// </summary>
    /// <remarks>
    ///     The <see cref="PatchSession"/> releases the record when it is disposed. A read after that can fail or return
    ///     other data.
    /// </remarks>
    public Address Record { get; }

    /// <summary>
    ///     Gets the bytes that the patch writes at the entry.
    /// </summary>
    internal byte[] Jump { get; }

    /// <summary>
    ///     Gets the code that <see cref="Jump"/> replaces, without the patches of exited processes.
    /// </summary>
    internal byte[] Original { get; }

    /// <summary>
    ///     Gets the allocation that the jump goes to.
    /// </summary>
    internal PatchPool Pool { get; }

    /// <summary>
    ///     Gets the code that <see cref="Jump"/> replaces, which is the jump of an exited process's patch if there is one.
    /// </summary>
    internal byte[] Replaced { get; }
}
