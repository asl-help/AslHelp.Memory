using AslHelp.Memory.Errors;
using System;
using System.Runtime.InteropServices;

namespace AslHelp.Memory;

/// <summary>
///     Provides the layouts of common targets, 1 instance each.
/// </summary>
public static class MemoryLayouts
{
    /// <summary>
    ///     Gets the layout of a 32-bit Arm target.
    /// </summary>
    /// <remarks>
    ///     Pointers are 4 bytes in little-endian order. <see cref="MemoryLayout.ReadCodeReference"/> reads the operand
    ///     as an absolute address.
    /// </remarks>
    public static MemoryLayout Arm { get; } = new MemoryLayout<uint>(ByteOrder.LittleEndian);

    /// <summary>
    ///     Gets the layout of a 64-bit Arm target.
    /// </summary>
    /// <remarks>
    ///     Pointers are 8 bytes in little-endian order. <see cref="MemoryLayout.ReadCodeReference"/> reads the operand
    ///     as an absolute address.
    /// </remarks>
    public static MemoryLayout Arm64 { get; } = new MemoryLayout<ulong>(ByteOrder.LittleEndian);

    /// <summary>
    ///     Gets the layout of a 64-bit x86 target.
    /// </summary>
    /// <remarks>
    ///     Pointers are 8 bytes in little-endian order. <see cref="MemoryLayout.ReadCodeReference"/> reads a signed
    ///     32-bit displacement from the end of the instruction, as RIP-relative addressing does. It throws an
    ///     <see cref="ArgumentOutOfRangeException"/> for a negative number of trailing bytes.
    /// </remarks>
    public static MemoryLayout X64 { get; } = new X64Layout();

    /// <summary>
    ///     Gets the layout of a 32-bit x86 target.
    /// </summary>
    /// <remarks>
    ///     Pointers are 4 bytes in little-endian order. <see cref="MemoryLayout.ReadCodeReference"/> reads the operand
    ///     as an absolute address.
    /// </remarks>
    public static MemoryLayout X86 { get; } = new MemoryLayout<uint>(ByteOrder.LittleEndian);

    /// <summary>
    ///     Returns the layout of a processor architecture.
    /// </summary>
    /// <param name="architecture">The processor architecture of the target.</param>
    /// <returns>
    ///     The layout of <paramref name="architecture"/> from this class, or a <see cref="LayoutNotMappedError"/> if this
    ///     class doesn't have a layout for it.
    /// </returns>
    public static Result<MemoryLayout> FromArchitecture(Architecture architecture)
    {
        return architecture switch
        {
            Architecture.X86 => X86,
            Architecture.X64 => X64,
            Architecture.Arm => Arm,
            Architecture.Arm64 => Arm64,
            _ => new LayoutNotMappedError(architecture),
        };
    }
}

file sealed class X64Layout() : MemoryLayout<ulong>(ByteOrder.LittleEndian)
{
    public override Result<Address> ReadCodeReference(IMemory memory, Address operand, int trailing)
    {
        return memory.ReadDisplacementAddress(operand, trailing);
    }
}
