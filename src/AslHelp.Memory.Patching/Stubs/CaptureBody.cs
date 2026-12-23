using System;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Copies the arguments of a call to the record.
/// </summary>
/// <remarks>
///     The lowest bit of the word at the start of the record is set while a call writes the arguments. The other bits are the
///     number of calls. A call skips the arguments when another thread has set the bit.
/// </remarks>
/// <param name="layout">The layout of the record.</param>
internal sealed class CaptureBody(
    CaptureLayout layout) : IStubBody
{
    // The return address is right before the first slot.
    private const int FirstSlot = PushedCount + 1;

    // The flags, rax, rcx and rdx are on the stack while the arguments are copied.
    private const int PushedCount = 4;

    private const byte Rex = 0x40;
    private const byte RexR = 0x04;
    private const byte RexW = 0x08;

    /// <inheritdoc/>
    public int RecordSize => layout.RecordSize;

    /// <inheritdoc/>
    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        // Writes the stores into a second writer first, because the jc over them needs their length and CodeWriter can't
        // change earlier bytes. Their address doesn't matter, because they don't have relative operands.
        CodeWriter stores = new(writer.Next);
        for (int i = 0; i < layout.Arguments.Count; i++)
        {
            EmitStore(stores, layout.Arguments[i], layout.SlotOffsets[i], is64Bit);
        }

        if (!is64Bit)
        {
            // Adds 1 to the upper half of the word when the inc, which only changes the lower half, wraps to 0.
            stores.Emit(0x8B, 0x0A);             // mov ecx, [edx]
            stores.Emit(0x83, 0xC1, 0x01);       // add ecx, 1
            stores.Emit(0x83, 0x52, 0x04, 0x00); // adc [edx + 4], 0
        }

        stores.Emit(0xF0);                       // lock inc [rdx]
        EmitWide(stores, is64Bit, 0xFF, 0x02);

        // Saves the flags around the copy, because the function can read a flag that its caller set.
        writer.Emit(0x9C);                       // pushf
        writer.Emit(0x50);                       // push rax
        writer.Emit(0x51);                       // push rcx
        writer.Emit(0x52);                       // push rdx
        if (is64Bit)
        {
            writer.Emit(0x48, 0x8D, 0x15);       // lea rdx, [record]
            writer.EmitRelative(record);
        }
        else
        {
            writer.Emit(0xBA);                   // mov edx, record
            writer.EmitAbsolute(record);
        }

        writer.Emit(0xF0);                       // lock bts [rdx], 0
        EmitWide(writer, is64Bit, 0x0F, 0xBA, 0x2A, 0x00);
        writer.Emit(0x0F, 0x82);                 // jc to the pop rdx
        writer.EmitInt32(stores.Length);
        writer.Emit(stores.ToArray());
        writer.Emit(0x5A);                       // pop rdx
        writer.Emit(0x59);                       // pop rcx
        writer.Emit(0x58);                       // pop rax
        writer.Emit(0x9D);                       // popf
    }

    // Copies the bytes at rax to a slot in the largest pieces that fit, because the bytes after them can be unreadable.
    private static void EmitCopy(CodeWriter writer, int size, int slotOffset, bool is64Bit)
    {
        int offset = 0;
        for (int piece = is64Bit ? sizeof(ulong) : sizeof(uint); piece > 0; piece /= 2)
        {
            byte[] prefix = piece switch
            {
                sizeof(ulong) => [Rex | RexW],
                sizeof(ushort) => [0x66],
                _ => []
            };
            byte byteForm = (byte)(piece == 1 ? 0 : 1);
            for (; offset + piece <= size; offset += piece)
            {
                writer.Emit([.. prefix, (byte)(0x8A | byteForm), 0x88]); // mov rcx, [rax + offset]
                writer.EmitInt32(offset);
                writer.Emit([.. prefix, (byte)(0x88 | byteForm), 0x8A]); // mov [rdx + slotOffset + offset], rcx
                writer.EmitInt32(slotOffset + offset);
            }
        }
    }

    // Moves the value that the function finds in a register or stack slot to rax.
    private static void EmitLoad(CodeWriter writer, CallArgument argument, bool is64Bit)
    {
        switch (argument.Source)
        {
            case ArgumentSource.FloatRegister:
            {
                // movq rax, xmm
                writer.Emit(0x66);
                if (is64Bit)
                {
                    writer.Emit((byte)(Rex | RexW | (argument.Index >= 8 ? RexR : 0)));
                }

                writer.Emit(0x0F, 0x7E, (byte)(0xC0 | ((argument.Index & 7) << 3)));
                break;
            }

            case ArgumentSource.Stack:
            {
                EmitStackOperand(writer, 0x8B, FirstSlot + argument.Index, is64Bit); // mov rax, [rsp + offset]
                break;
            }

            default:
            {
                EmitRegisterLoad(writer, argument.Index, is64Bit);
                break;
            }
        }
    }

    private static void EmitRegisterLoad(CodeWriter writer, int index, bool is64Bit)
    {
        switch ((Register)index)
        {
            case Register.Rax or Register.Rcx or Register.Rdx:
            {
                // Reads the pushed value, because the copy uses these registers itself.
                EmitStackOperand(writer, 0x8B, (int)Register.Rdx - index, is64Bit);
                break;
            }

            case Register.Rsp:
            {
                // lea rax, [rsp + offset]
                EmitStackOperand(writer, 0x8D, PushedCount, is64Bit);
                break;
            }

            default:
            {
                // mov rax, register
                if (is64Bit)
                {
                    writer.Emit((byte)(Rex | RexW | (index >= 8 ? RexR : 0)));
                }

                writer.Emit(0x89, (byte)(0xC0 | ((index & 7) << 3)));
                break;
            }
        }
    }

    // Uses the pointer-sized value at an index from the top of the stack as the operand.
    private static void EmitStackOperand(CodeWriter writer, byte opcode, int index, bool is64Bit)
    {
        EmitWide(writer, is64Bit, opcode, 0x84, 0x24);
        writer.EmitInt32(index * (is64Bit ? sizeof(ulong) : sizeof(uint)));
    }

    // Uses the full size of a register in 64-bit code.
    private static void EmitWide(CodeWriter writer, bool is64Bit, params ReadOnlySpan<byte> code)
    {
        if (is64Bit)
        {
            writer.Emit(Rex | RexW);
        }

        writer.Emit(code);
    }

    // Leaves the address of the bytes to copy in rax, or the address of the zeros after a null pointer.
    private void EmitFollow(CodeWriter writer, ReadOnlySpan<int> offsets, bool is64Bit)
    {
        for (int i = 0; i < offsets.Length; i++)
        {
            if (i > 0)
            {
                EmitWide(writer, is64Bit, 0x8B, 0x00);   // mov rax, [rax]
            }

            EmitWide(writer, is64Bit, 0x8D, 0x88);       // lea rcx, [rax + offset]
            writer.EmitInt32(offsets[i]);
            EmitWide(writer, is64Bit, 0x85, 0xC0);       // test rax, rax
            EmitWide(writer, is64Bit, 0x8D, 0x82);       // lea rax, [rdx + ZeroPadOffset]
            writer.EmitInt32(layout.ZeroPadOffset);
            EmitWide(writer, is64Bit, 0x0F, 0x45, 0xC1); // cmovne rax, rcx
        }
    }

    private void EmitStore(CodeWriter writer, CallArgument argument, int slotOffset, bool is64Bit)
    {
        if (!argument.Offsets.IsEmpty)
        {
            EmitLoad(writer, argument, is64Bit);
            EmitFollow(writer, argument.Offsets, is64Bit);
            EmitCopy(writer, argument.Size, slotOffset, is64Bit);
            return;
        }

        switch (argument.Source)
        {
            case ArgumentSource.FloatRegister:
            {
                // movups [rdx + slotOffset], xmm
                if (argument.Index >= 8)
                {
                    writer.Emit(Rex | RexR);
                }

                writer.Emit(0x0F, 0x11, (byte)(0x82 | ((argument.Index & 7) << 3)));
                writer.EmitInt32(slotOffset);
                break;
            }

            case ArgumentSource.Stack:
            {
                EmitStackOperand(writer, 0x8D, FirstSlot + argument.Index, is64Bit); // lea rax, [rsp + offset]
                EmitCopy(writer, argument.Size, slotOffset, is64Bit);
                break;
            }

            default:
            {
                EmitRegisterLoad(writer, argument.Index, is64Bit);
                EmitWide(writer, is64Bit, 0x89, 0x82);                               // mov [rdx + slotOffset], rax
                writer.EmitInt32(slotOffset);
                break;
            }
        }
    }
}
