namespace AslHelp.Memory.Patching;

/// <summary>
///     Defines machine code that runs at the start of a patched function.
/// </summary>
/// <remarks>
///     <para>
///         The code runs on every call, right before the function's own instructions. It has to restore every register and
///         flag it changes and end with the stack pointer it started with. Several threads can run it at the same time
///         with the same record.
///     </para>
///     <para>
///         The code can call other functions. It can also replace the return address of the function with an address in the
///         code, which then has to go on to the original return address with a <c>ret</c>. The memory of the patch stays
///         allocated until the process exits in both cases, because a return address on a stack can point into it.
///     </para>
/// </remarks>
public interface IStubBody
{
    /// <summary>
    ///     Gets the number of bytes in the record, or 0 if the code doesn't use one.
    /// </summary>
    /// <remarks>
    ///     The record is memory in the process that belongs to 1 patch. It starts out as zeros at an address that is a
    ///     multiple of 8.
    /// </remarks>
    int RecordSize { get; }

    /// <summary>
    ///     Writes the code.
    /// </summary>
    /// <remarks>
    ///     <see cref="PatchSession.Install"/> can call this method several times, for example when the code doesn't fit in
    ///     the memory it tried first. Every call has to write all of the code for the addresses it gets.
    /// </remarks>
    /// <param name="writer">The writer, whose <see cref="CodeWriter.Next"/> starts out as the address of the code.</param>
    /// <param name="record">The address of the record, which isn't usable memory if <see cref="RecordSize"/> is 0.</param>
    /// <param name="is64Bit">Whether the process runs 64-bit code.</param>
    void Emit(CodeWriter writer, Address record, bool is64Bit);
}
