namespace AslHelp.Memory;

/// <summary>
///     Provides the layouts of common targets, 1 instance each.
/// </summary>
public static class MemoryLayouts
{
    /// <summary>
    ///     Gets the layout of a 64-bit x86 target.
    /// </summary>
    /// <remarks>
    ///     Pointers are 8 bytes in little-endian order. <see cref="MemoryLayout.ReadCodeReference"/> reads a signed
    ///     32-bit displacement from the end of the instruction, as RIP-relative addressing does.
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
}

file sealed class X64Layout() : MemoryLayout<ulong>(ByteOrder.LittleEndian)
{
    public override Result<Address> ReadCodeReference(IMemoryReader reader, Address operand, int instructionRest)
    {
        return reader.ReadDisplacementAddress(operand, instructionRest);
    }
}
