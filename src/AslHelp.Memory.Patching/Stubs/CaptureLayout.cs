using AslHelp.Memory.Patching.Errors;
using System;
using System.Collections.Generic;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Describes where the copy of each argument is in the record of a <see cref="CaptureBody"/>.
/// </summary>
/// <remarks>
///     The record starts with the word that changes with every call. The slots of the arguments come next, and then the zeros
///     that take the place of what a <see langword="null"/> pointer points to.
/// </remarks>
internal sealed class CaptureLayout
{
    /// <summary>
    ///     The offset of the first slot, right after the word.
    /// </summary>
    public const int ValuesOffset = sizeof(ulong);

    private const int FloatRegisterSize = 16;

    private CaptureLayout(CallArgument[] arguments, int[] slotOffsets, int zeroPadOffset, int recordSize, int pointerSize)
    {
        Arguments = arguments;
        SlotOffsets = slotOffsets;
        ZeroPadOffset = zeroPadOffset;
        RecordSize = recordSize;
        PointerSize = pointerSize;
    }

    /// <summary>
    ///     Gets the arguments in the order of their slots.
    /// </summary>
    public IReadOnlyList<CallArgument> Arguments { get; }

    /// <summary>
    ///     Gets the size of a pointer in the process.
    /// </summary>
    public int PointerSize { get; }

    /// <summary>
    ///     Gets the number of bytes in the record.
    /// </summary>
    public int RecordSize { get; }

    /// <summary>
    ///     Gets the offset of each slot from the start of the record.
    /// </summary>
    public IReadOnlyList<int> SlotOffsets { get; }

    /// <summary>
    ///     Gets the number of bytes in all slots.
    /// </summary>
    public int ValuesSize => ZeroPadOffset - ValuesOffset;

    /// <summary>
    ///     Gets the offset of the zeros from the start of the record, which is also the end of the slots.
    /// </summary>
    public int ZeroPadOffset { get; }

    /// <summary>
    ///     Computes the layout of arguments.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="is64Bit">Whether the process runs 64-bit code.</param>
    /// <returns>
    ///     The layout, or an <see cref="UnencodableArgumentError"/> if an argument can't be copied in the process.
    /// </returns>
    public static Result<CaptureLayout> Create(ReadOnlySpan<CallArgument> arguments, bool is64Bit)
    {
        int pointerSize = is64Bit ? sizeof(ulong) : sizeof(uint);
        int[] slotOffsets = new int[arguments.Length];
        int end = ValuesOffset;
        int zeroPadSize = 0;
        for (int i = 0; i < arguments.Length; i++)
        {
            var argument = arguments[i];
            bool isFollowed = !argument.Offsets.IsEmpty;
            int registerSize = argument.Source switch
            {
                ArgumentSource.Register => pointerSize,
                ArgumentSource.FloatRegister => FloatRegisterSize,
                _ => 0
            };

            // Only 64-bit code has more than 8 registers of a kind.
            if (registerSize > 0 && ((!is64Bit && argument.Index >= 8) || (!isFollowed && argument.Size > registerSize)))
            {
                return new UnencodableArgumentError(argument, pointerSize);
            }

            slotOffsets[i] = end;
            if (isFollowed)
            {
                end += Align(argument.Size);

                // Keeps room for a pointer in the zeros too, because the code reads the next pointer from them after a null.
                zeroPadSize = Math.Max(zeroPadSize, Align(Math.Max(argument.Size, pointerSize)));
            }
            else
            {
                // The code writes a register whole, even when the argument is smaller.
                end += Align(Math.Max(argument.Size, registerSize));
            }
        }

        return new CaptureLayout(arguments.ToArray(), slotOffsets, end, end + zeroPadSize, pointerSize);
    }

    /// <summary>
    ///     Returns the bytes of an argument.
    /// </summary>
    /// <param name="values">The bytes of all slots.</param>
    /// <param name="index">The index of the argument.</param>
    /// <returns>
    ///     The bytes, as many as the <see cref="CallArgument.Size"/> of the argument.
    /// </returns>
    public ReadOnlySpan<byte> GetBytes(ReadOnlySpan<byte> values, int index)
    {
        return values.Slice(SlotOffsets[index] - ValuesOffset, Arguments[index].Size);
    }

    // Rounds up to a multiple of 8.
    private static int Align(int size)
    {
        return (size + sizeof(ulong) - 1) & -sizeof(ulong);
    }
}
