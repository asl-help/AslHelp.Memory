using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Describes where <see cref="PatchSession.CaptureCalls"/> finds an argument of a function and how many bytes it copies.
/// </summary>
public sealed class CallArgument
{
    private readonly int[] _offsets;

    private CallArgument(ArgumentSource source, int index, int size, int[] offsets)
    {
        Source = source;
        Index = index;
        Size = size;
        _offsets = offsets;
    }

    /// <summary>
    ///     Gets the offsets of the pointers to follow, or nothing if the argument is the value itself.
    /// </summary>
    public ReadOnlySpan<int> Offsets => _offsets;

    /// <summary>
    ///     Gets the number of bytes to copy.
    /// </summary>
    public int Size { get; }

    /// <summary>
    ///     Gets the number of the register or stack slot.
    /// </summary>
    internal int Index { get; }

    /// <summary>
    ///     Gets the kind of place the argument is in.
    /// </summary>
    internal ArgumentSource Source { get; }

    /// <summary>
    ///     Describes an argument in an <c>xmm</c> register, such as a <see langword="float"/>.
    /// </summary>
    /// <param name="index">The number of the register, for example 1 for <c>xmm1</c>.</param>
    /// <param name="size">The number of bytes, at most 16 without <see cref="Follow"/>.</param>
    /// <returns>
    ///     The argument.
    /// </returns>
    public static CallArgument InFloatRegister(int index, int size)
    {
        return new(ArgumentSource.FloatRegister, index, size, []);
    }

    /// <summary>
    ///     Describes an argument in a general-purpose register.
    /// </summary>
    /// <param name="register">The register.</param>
    /// <param name="size">The number of bytes, at most the size of a pointer without <see cref="Follow"/>.</param>
    /// <returns>
    ///     The argument.
    /// </returns>
    public static CallArgument InRegister(Register register, int size)
    {
        return new(ArgumentSource.Register, (int)register, size, []);
    }

    /// <summary>
    ///     Describes an argument on the stack.
    /// </summary>
    /// <remarks>
    ///     A slot is as large as a pointer. A Windows x64 function leaves slots 0 to 3 to the arguments in registers and has
    ///     its fifth argument in slot 4.
    /// </remarks>
    /// <param name="index">The number of the slot, where 0 is the one right after the return address.</param>
    /// <param name="size">The number of bytes, which can go on into the next slots.</param>
    /// <returns>
    ///     The argument.
    /// </returns>
    public static CallArgument OnStack(int index, int size)
    {
        return new(ArgumentSource.Stack, index, size, []);
    }

    /// <summary>
    ///     Describes the memory that the argument points to.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Every offset except the last leads to another pointer. The last one leads to the bytes to copy. A second call
    ///         appends its offsets.
    ///     </para>
    ///     <para>
    ///         Without any offsets, the argument stays the value itself, just as a <see cref="PointerPath"/> without offsets
    ///         stays at its start. Use an offset of 0 to copy from the address in the argument.
    ///     </para>
    ///     <para>
    ///         A <see langword="null"/> pointer on the way makes every byte 0. Any other pointer to memory that can't be read
    ///         crashes the process, because the function itself reads it.
    ///     </para>
    /// </remarks>
    /// <param name="offsets">The offset to add to each pointer.</param>
    /// <returns>
    ///     The new argument, with the same <see cref="Size"/>.
    /// </returns>
    public CallArgument Follow(params ReadOnlySpan<int> offsets)
    {
        return new(Source, Index, Size, [.. _offsets, .. offsets]);
    }

    /// <summary>
    ///     Formats the argument as its place, its size and its offsets, such as <c>rcx, 4 bytes + 0x18</c>.
    /// </summary>
    /// <returns>
    ///     The text.
    /// </returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Register names are lowercase.")]
    public override string ToString()
    {
        string place = Source switch
        {
            ArgumentSource.Register => ((Register)Index).ToString().ToLowerInvariant(),
            ArgumentSource.FloatRegister => $"xmm{Index}",
            _ => $"stack slot {Index}"
        };

        // Widens each offset first, because Math.Abs throws for the lowest int.
        var offsets = _offsets.Select(offset => $" {(offset < 0 ? '-' : '+')} 0x{Math.Abs((long)offset):X}");
        return $"{place}, {Size} bytes{string.Concat(offsets)}";
    }
}
