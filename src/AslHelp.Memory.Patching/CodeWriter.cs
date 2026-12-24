using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Collects the bytes of machine code that will run at a known address.
/// </summary>
public sealed class CodeWriter
{
    private readonly List<byte> _code = [];

    internal CodeWriter(Address start)
    {
        Next = start;
    }

    /// <summary>
    ///     Gets the number of bytes so far.
    /// </summary>
    public int Length => _code.Count;

    /// <summary>
    ///     Gets the address the next byte will run at.
    /// </summary>
    public Address Next { get; private set; }

    /// <summary>
    ///     Appends bytes.
    /// </summary>
    /// <param name="code">The bytes.</param>
    public void Emit(params ReadOnlySpan<byte> code)
    {
        foreach (byte value in code)
        {
            _code.Add(value);
        }

        Next += code.Length;
    }

    /// <summary>
    ///     Appends the 4 bytes of an absolute address in 32-bit code.
    /// </summary>
    /// <param name="address">The address.</param>
    public void EmitAbsolute(Address address)
    {
        EmitInt32(unchecked((int)address.Value));
    }

    /// <summary>
    ///     Appends the 4 bytes of an integer.
    /// </summary>
    /// <param name="value">The integer.</param>
    public void EmitInt32(int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        Emit(bytes);
    }

    /// <summary>
    ///     Appends the 32-bit displacement at the end of a jump, a call or an instruction with a RIP-relative operand.
    /// </summary>
    /// <param name="target">The address the instruction refers to, within 2 GB of the code.</param>
    public void EmitRelative(Address target)
    {
        EmitInt32(unchecked((int)(target - (Next + sizeof(int)))));
    }

    /// <summary>
    ///     Copies the bytes so far to an array.
    /// </summary>
    /// <returns>
    ///     The machine code.
    /// </returns>
    internal byte[] ToArray()
    {
        return [.. _code];
    }
}
