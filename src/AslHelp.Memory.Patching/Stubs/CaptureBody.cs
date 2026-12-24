using System;
using static AslHelp.Memory.Patching.Stubs.RecordCode;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Copies the arguments of a call to the record.
/// </summary>
/// <param name="layout">The layout of the record.</param>
internal sealed class CaptureBody(
    CaptureLayout layout) : IStubBody
{
    // The return address is right before the first slot.
    private const int FirstSlot = PushedCount + 1;

    /// <inheritdoc/>
    public int RecordSize => layout.RecordSize;

    /// <inheritdoc/>
    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        // The address of the stores doesn't matter, because they don't have relative operands.
        CodeWriter stores = new(writer.Next);
        for (int i = 0; i < layout.Arguments.Count; i++)
        {
            EmitStore(stores, layout.Arguments[i], layout.SlotOffsets[i], is64Bit);
        }

        // Saves the flags around the copy, because the function can read a flag that its caller set.
        EmitSave(writer);
        EmitClaimedStores(writer, record, stores.ToArray(), is64Bit);
        EmitRestore(writer);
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
