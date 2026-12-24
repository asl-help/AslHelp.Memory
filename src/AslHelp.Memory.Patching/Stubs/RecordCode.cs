using System;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Writes the instructions that the code of a <see cref="CaptureBody"/> and a <see cref="ReturnCaptureBody"/> share.
/// </summary>
/// <remarks>
///     The lowest bit of the word at the start of a record is set while a call writes the values after the word. The other
///     bits are the number of calls that wrote them. A call skips the values when another thread has set the bit.
/// </remarks>
internal static class RecordCode
{
    /// <summary>
    ///     The number of bytes in <c>xmm0</c> and the other floating-point registers.
    /// </summary>
    public const int FloatRegisterSize = 16;

    /// <summary>
    ///     The number of values on the stack after <see cref="EmitSave"/>. From the top they are <c>rdx</c>, <c>rcx</c>,
    ///     <c>rax</c> and the flags.
    /// </summary>
    public const int PushedCount = 4;

    /// <summary>
    ///     The prefix of an instruction that uses a register of 64-bit code.
    /// </summary>
    public const byte Rex = 0x40;

    /// <summary>
    ///     The bit in <see cref="Rex"/> for a second operand of <c>r8</c> or <c>xmm8</c> and higher.
    /// </summary>
    public const byte RexR = 0x04;

    /// <summary>
    ///     The bit in <see cref="Rex"/> for 8-byte operands.
    /// </summary>
    public const byte RexW = 0x08;

    /// <summary>
    ///     The offset of the values from the start of a record, right after the word.
    /// </summary>
    public const int ValuesOffset = sizeof(ulong);

    /// <summary>
    ///     Writes the code that sets the bit in the word, runs the stores and changes the word to the next number.
    /// </summary>
    /// <remarks>
    ///     The code changes <c>rcx</c> and leaves the address of the record in <c>rdx</c>. It skips the stores and the
    ///     release when another thread has set the bit.
    /// </remarks>
    /// <param name="writer">The writer of the code.</param>
    /// <param name="record">The address of the record.</param>
    /// <param name="stores">The code that writes the values, which can't have relative operands to addresses outside it.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    public static void EmitClaimedStores(CodeWriter writer, Address record, ReadOnlySpan<byte> stores, bool is64Bit)
    {
        // Writes the release into a second writer first, because the jc over it needs its length and CodeWriter can't change
        // earlier bytes. Its address doesn't matter, because it doesn't have relative operands.
        CodeWriter release = new(writer.Next);
        if (!is64Bit)
        {
            // Adds 1 to the upper half of the word when the inc, which only changes the lower half, wraps to 0.
            release.Emit(0x8B, 0x0A);             // mov ecx, [edx]
            release.Emit(0x83, 0xC1, 0x01);       // add ecx, 1
            release.Emit(0x83, 0x52, 0x04, 0x00); // adc [edx + 4], 0
        }

        release.Emit(0xF0);                       // lock inc [rdx]
        EmitWide(release, is64Bit, 0xFF, 0x02);

        EmitLoadAddress(writer, Register.Rdx, record, is64Bit);
        writer.Emit(0xF0);                        // lock bts [rdx], 0
        EmitWide(writer, is64Bit, 0x0F, 0xBA, 0x2A, 0x00);
        writer.Emit(0x0F, 0x82);                  // jc over the stores and the release
        writer.EmitInt32(stores.Length + release.Length);
        writer.Emit(stores);
        writer.Emit(release.ToArray());
    }

    /// <summary>
    ///     Writes the instruction that loads an address into a register.
    /// </summary>
    /// <param name="writer">The writer of the code.</param>
    /// <param name="register">The register, one of the first 8.</param>
    /// <param name="address">The address.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    public static void EmitLoadAddress(CodeWriter writer, Register register, Address address, bool is64Bit)
    {
        if (is64Bit)
        {
            writer.Emit(Rex | RexW, 0x8D, (byte)(0x05 | ((int)register << 3))); // lea register, [address]
            writer.EmitRelative(address);
        }
        else
        {
            writer.Emit((byte)(0xB8 | (int)register));                          // mov register, address
            writer.EmitAbsolute(address);
        }
    }

    /// <summary>
    ///     Writes the code that takes the values of <see cref="EmitSave"/> back from the stack.
    /// </summary>
    /// <param name="writer">The writer of the code.</param>
    public static void EmitRestore(CodeWriter writer)
    {
        writer.Emit(0x5A); // pop rdx
        writer.Emit(0x59); // pop rcx
        writer.Emit(0x58); // pop rax
        writer.Emit(0x9D); // popf
    }

    /// <summary>
    ///     Writes the code that saves the flags and the registers that the rest of the code changes.
    /// </summary>
    /// <param name="writer">The writer of the code.</param>
    public static void EmitSave(CodeWriter writer)
    {
        writer.Emit(0x9C); // pushf
        writer.Emit(0x50); // push rax
        writer.Emit(0x51); // push rcx
        writer.Emit(0x52); // push rdx
    }

    /// <summary>
    ///     Writes an instruction with <c>rax</c> and a pointer-sized value on the stack as its operands.
    /// </summary>
    /// <param name="writer">The writer of the code.</param>
    /// <param name="opcode">The opcode.</param>
    /// <param name="index">The index of the value from the top of the stack.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    public static void EmitStackOperand(CodeWriter writer, byte opcode, int index, bool is64Bit)
    {
        EmitWide(writer, is64Bit, opcode, 0x84, 0x24);
        writer.EmitInt32(index * (is64Bit ? sizeof(ulong) : sizeof(uint)));
    }

    /// <summary>
    ///     Writes an instruction that uses the full size of a register in 64-bit code.
    /// </summary>
    /// <param name="writer">The writer of the code.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    /// <param name="code">The bytes of the 32-bit instruction.</param>
    public static void EmitWide(CodeWriter writer, bool is64Bit, params ReadOnlySpan<byte> code)
    {
        if (is64Bit)
        {
            writer.Emit(Rex | RexW);
        }

        writer.Emit(code);
    }
}
