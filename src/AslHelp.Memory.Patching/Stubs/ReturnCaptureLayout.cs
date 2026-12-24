using AslHelp.Memory.Patching.Errors;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Describes where the return value and the return addresses are in the record of a <see cref="ReturnCaptureBody"/>.
/// </summary>
/// <remarks>
///     The record starts with the word that changes with every captured return. The return value comes next, and then the
///     slots, which have the return address of each running call.
/// </remarks>
internal sealed class ReturnCaptureLayout
{
    /// <summary>
    ///     The number of calls that can run at the same time and still be captured.
    /// </summary>
    /// <remarks>
    ///     A program has tens of threads, of which few are in the same function at once. The code and the slots of 1 capture
    ///     take about 2 KB, so 30 captures fit in the 64 KB that the patches of a session share.
    /// </remarks>
    public const int SlotCount = 64;

    /// <summary>
    ///     The size of a slot, which has the place of a return address on the stack and then the return address.
    /// </summary>
    public const int SlotSize = 2 * sizeof(ulong);

    private ReturnCaptureLayout(ReturnValue value, int slotsOffset, int pointerSize)
    {
        Value = value;
        SlotsOffset = slotsOffset;
        PointerSize = pointerSize;
    }

    /// <summary>
    ///     Gets the size of a pointer in the process.
    /// </summary>
    public int PointerSize { get; }

    /// <summary>
    ///     Gets the number of bytes in the record.
    /// </summary>
    public int RecordSize => SlotsOffset + (SlotCount * SlotSize);

    /// <summary>
    ///     Gets the offset of the first slot from the start of the record.
    /// </summary>
    public int SlotsOffset { get; }

    /// <summary>
    ///     Gets the return value.
    /// </summary>
    public ReturnValue Value { get; }

    /// <summary>
    ///     Computes the layout for a return value.
    /// </summary>
    /// <param name="value">The return value.</param>
    /// <param name="is64Bit">Whether the process runs 64-bit code.</param>
    /// <returns>
    ///     The layout, or an <see cref="UnencodableReturnValueError"/> if the register can't have a value of that size.
    /// </returns>
    public static Result<ReturnCaptureLayout> Create(ReturnValue value, bool is64Bit)
    {
        int pointerSize = is64Bit ? sizeof(ulong) : sizeof(uint);
        bool fits = value.Source switch
        {
            ReturnSource.FloatRegister => value.Size is >= 0 and <= RecordCode.FloatRegisterSize,
            ReturnSource.FloatStack => value.Size is sizeof(float) or sizeof(double),
            _ => value.Size is >= 0 and <= sizeof(ulong)
        };
        if (!fits)
        {
            return new UnencodableReturnValueError(value, pointerSize);
        }

        // The code writes a register whole, even when the return value is smaller.
        int valueSize = value.Source == ReturnSource.FloatRegister ? RecordCode.FloatRegisterSize : sizeof(ulong);
        return new ReturnCaptureLayout(value, RecordCode.ValuesOffset + valueSize, pointerSize);
    }
}
