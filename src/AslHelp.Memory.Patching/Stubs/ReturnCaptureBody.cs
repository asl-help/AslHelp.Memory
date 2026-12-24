using static AslHelp.Memory.Patching.Stubs.RecordCode;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Copies the return value of a call to the record.
/// </summary>
/// <remarks>
///     <para>
///         The entry code runs before the function. It takes a slot, moves the return address there and puts the address of
///         the slot's exit code in its place on the stack. The function returns to that exit code, which copies the return
///         value, frees the slot and goes on to the caller.
///     </para>
///     <para>
///         A slot starts with the address on the stack where the return address was, with the lowest bit set. The bit alone
///         means that a call is about to write the rest. The slot is free when the address is 0.
///     </para>
/// </remarks>
/// <param name="layout">The layout of the record.</param>
internal sealed class ReturnCaptureBody(
    ReturnCaptureLayout layout) : IStubBody
{
    /// <inheritdoc/>
    public int RecordSize => layout.RecordSize;

    /// <inheritdoc/>
    public void Emit(CodeWriter writer, Address record, bool is64Bit)
    {
        // Writes the code twice, because the first jumps need the addresses of code after them. The length is the same both
        // times, because every jump has a 4-byte operand.
        ReturnCaptureEmitter emitter = new(layout, record, is64Bit);
        emitter.Emit(new(writer.Next));
        emitter.Emit(writer);
    }
}

/// <summary>
///     Writes the code of a <see cref="ReturnCaptureBody"/> and keeps the addresses that its jumps go to.
/// </summary>
/// <param name="layout">The layout of the record.</param>
/// <param name="record">The address of the record.</param>
/// <param name="is64Bit">Whether the code is 64-bit.</param>
file sealed class ReturnCaptureEmitter(
    ReturnCaptureLayout layout,
    Address record,
    bool is64Bit)
{
    private const byte JumpIfAbove = 0x87;
    private const byte JumpIfAboveOrEqual = 0x83;
    private const byte JumpIfBelow = 0x82;
    private const byte JumpIfEqual = 0x84;

    // The return address is right before the pushed values in the entry code. In the exit code, the index of the slot is
    // there, because the ret has popped the return address.
    private const int ReturnAddressIndex = PushedCount;

    private Address _claimSlot;
    private Address _commonExit;
    private Address _entry;
    private int _exitLength;
    private Address _exits;
    private Address _nextSlot;
    private Address _restore;
    private Address _reuseSlot;
    private Address _swap;

    // The offsets of the stack bounds in the thread information block. The start is the lowest address.
    private int StackEndOffset => is64Bit ? 0x08 : 0x04;
    private int StackStartOffset => is64Bit ? 0x10 : 0x08;

    public void Emit(CodeWriter writer)
    {
        StubAssembler.EmitJump(writer, _entry);
        EmitExits(writer);
        EmitCommonExit(writer);
        EmitEntry(writer);
    }

    private static void EmitJumpIf(CodeWriter writer, byte condition, Address target)
    {
        writer.Emit(0x0F, condition);
        writer.EmitRelative(target);
    }

    // Takes the first slot that no call has.
    private void EmitClaim(CodeWriter writer)
    {
        EmitFirstSlot(writer);
        _claimSlot = writer.Next;
        writer.Emit(0xF0);                             // lock bts [rdx], 0
        EmitWide(writer, is64Bit, 0x0F, 0xBA, 0x2A, 0x00);
        EmitJumpIf(writer, JumpIfAboveOrEqual, _swap); // jnc
        EmitNextSlot(writer, _claimSlot);
    }

    // Copies the return value, writes the return address back and frees the slot.
    private void EmitCommonExit(CodeWriter writer)
    {
        _commonExit = writer.Next;
        EmitSave(writer);

        // The address of the stores doesn't matter, because they don't have relative operands.
        CodeWriter stores = new(writer.Next);
        EmitStores(stores);
        EmitClaimedStores(writer, record, stores.ToArray(), is64Bit);

        EmitStackOperand(writer, 0x8B, ReturnAddressIndex, is64Bit); // mov rax, [rsp + offset]
        writer.Emit(0x69, 0xC0);                                     // imul eax, eax, SlotSize
        writer.EmitInt32(ReturnCaptureLayout.SlotSize);
        EmitWide(writer, is64Bit, 0x8D, 0x8C, 0x02);                 // lea rcx, [rdx + rax + SlotsOffset]
        writer.EmitInt32(layout.SlotsOffset);
        EmitWide(writer, is64Bit, 0x8B, 0x41, sizeof(ulong));        // mov rax, [rcx + 8]
        EmitStackOperand(writer, 0x89, ReturnAddressIndex, is64Bit); // mov [rsp + offset], rax

        // Frees the slot last, because another call can overwrite it from then on.
        EmitWide(writer, is64Bit, 0xC7, 0x01, 0, 0, 0, 0);           // mov [rcx], 0
        EmitRestore(writer);
        writer.Emit(0xC3);                                           // ret
    }

    private void EmitEntry(CodeWriter writer)
    {
        _entry = writer.Next;
        EmitSave(writer);

        // Keeps a return address that already goes to the exit code, because the function has jumped to its own entry then and
        // the slot from the first time is still taken.
        EmitStackOperand(writer, 0x8B, ReturnAddressIndex, is64Bit); // mov rax, [rsp + offset]
        EmitLoadAddress(writer, Register.Rcx, _exits, is64Bit);
        EmitWide(writer, is64Bit, 0x29, 0xC8);                       // sub rax, rcx
        EmitWide(writer, is64Bit, 0x3D);                             // cmp rax, SlotCount * _exitLength
        writer.EmitInt32(ReturnCaptureLayout.SlotCount * _exitLength);
        EmitJumpIf(writer, JumpIfBelow, _restore);

        EmitClaim(writer);
        EmitReuse(writer);
        EmitSwap(writer);
        _restore = writer.Next;
        EmitRestore(writer);
    }

    // Writes the exit code of each slot, which pushes the index of the slot for the common exit code.
    private void EmitExits(CodeWriter writer)
    {
        _exits = writer.Next;

        // Counts in an sbyte, because the push extends the sign of its operand.
        for (sbyte i = 0; i < ReturnCaptureLayout.SlotCount; i++)
        {
            writer.Emit(0x6A, (byte)i); // push i
            StubAssembler.EmitJump(writer, _commonExit);
        }

        _exitLength = (int)(writer.Next - _exits) / ReturnCaptureLayout.SlotCount;
    }

    private void EmitFirstSlot(CodeWriter writer)
    {
        EmitLoadAddress(writer, Register.Rdx, record + layout.SlotsOffset, is64Bit);
        writer.Emit(0x31, 0xC9); // xor ecx, ecx
    }

    private void EmitNextSlot(CodeWriter writer, Address loop)
    {
        EmitWide(writer, is64Bit, 0x81, 0xC2); // add rdx, SlotSize
        writer.EmitInt32(ReturnCaptureLayout.SlotSize);
        writer.Emit(0xFF, 0xC1);               // inc ecx
        writer.Emit(0x81, 0xF9);               // cmp ecx, SlotCount
        writer.EmitInt32(ReturnCaptureLayout.SlotCount);
        EmitJumpIf(writer, JumpIfBelow, loop);
    }

    // Takes the slot of a call whose return was skipped by an exception or a longjmp. Other threads don't take or free the
    // slot at the same time, because its return address was on the stack of this thread.
    private void EmitReuse(CodeWriter writer)
    {
        // Skips the search when the stack pointer is outside the bounds in the thread information block, for example on the
        // stack of a coroutine, because the bounds don't belong to that stack.
        EmitStackBoundCompare(writer, Register.Rsp, StackEndOffset);   // cmp rsp, end of the stack
        EmitJumpIf(writer, JumpIfAboveOrEqual, _restore);
        EmitStackBoundCompare(writer, Register.Rsp, StackStartOffset); // cmp rsp, start of the stack
        EmitJumpIf(writer, JumpIfBelow, _restore);

        EmitFirstSlot(writer);
        _reuseSlot = writer.Next;
        EmitWide(writer, is64Bit, 0x8B, 0x02);                         // mov rax, [rdx]
        EmitStackBoundCompare(writer, Register.Rax, StackStartOffset); // cmp rax, start of the stack
        EmitJumpIf(writer, JumpIfBelow, _nextSlot);

        // A call has ended when its return address was below the return address of this call. The slot has the lowest bit set.
        int markedOffset = (ReturnAddressIndex * layout.PointerSize) + 1;
        EmitWide(writer, is64Bit, 0x29, 0xE0);                         // sub rax, rsp
        EmitJumpIf(writer, JumpIfBelow, _swap);
        EmitWide(writer, is64Bit, 0x83, 0xF8, (byte)markedOffset);     // cmp rax, markedOffset
        EmitJumpIf(writer, JumpIfBelow, _swap);
        EmitJumpIf(writer, JumpIfAbove, _nextSlot);

        // A slot with the same place on the stack can still be in use, because this function can jump to another captured
        // function that jumps back. The return address goes to the exit code of the other function then and isn't equal to the
        // return address in the slot.
        EmitStackOperand(writer, 0x8B, ReturnAddressIndex, is64Bit);   // mov rax, [rsp + offset]
        EmitWide(writer, is64Bit, 0x3B, 0x42, sizeof(ulong));          // cmp rax, [rdx + 8]
        EmitJumpIf(writer, JumpIfEqual, _swap);
        _nextSlot = writer.Next;
        EmitNextSlot(writer, _reuseSlot);
        StubAssembler.EmitJump(writer, _restore);
    }

    // Compares one of the first 8 registers with a field of the thread information block.
    private void EmitStackBoundCompare(CodeWriter writer, Register register, int offset)
    {
        if (is64Bit)
        {
            writer.Emit(0x65, Rex | RexW, 0x3B, (byte)(0x04 | ((int)register << 3)), 0x25); // cmp register, gs:[offset]
        }
        else
        {
            writer.Emit(0x64, 0x3B, (byte)(0x05 | ((int)register << 3)));                   // cmp register, fs:[offset]
        }

        writer.EmitInt32(offset);
    }

    private void EmitStores(CodeWriter writer)
    {
        switch (layout.Value.Source)
        {
            case ReturnSource.FloatRegister:
            {
                writer.Emit(0x0F, 0x11, 0x82);                  // movups [rdx + ValuesOffset], xmm0
                writer.EmitInt32(ValuesOffset);
                break;
            }

            case ReturnSource.FloatStack:
            {
                // fst [rdx + ValuesOffset], which leaves the value on the x87 stack for the caller
                writer.Emit((byte)(layout.Value.Size == sizeof(float) ? 0xD9 : 0xDD), 0x92);
                writer.EmitInt32(ValuesOffset);
                break;
            }

            default:
            {
                EmitStackOperand(writer, 0x8B, 2, is64Bit);     // mov rax, pushed rax
                EmitWide(writer, is64Bit, 0x89, 0x82);          // mov [rdx + ValuesOffset], rax
                writer.EmitInt32(ValuesOffset);
                if (layout.Value.Size > layout.PointerSize)
                {
                    EmitStackOperand(writer, 0x8B, 0, is64Bit); // mov eax, pushed edx
                    writer.Emit(0x89, 0x82);                    // mov [edx + ValuesOffset + 4], eax
                    writer.EmitInt32(ValuesOffset + sizeof(uint));
                }

                break;
            }
        }
    }

    // Moves the return address to the slot at rdx, whose index is in ecx. The address of the exit code takes its place.
    private void EmitSwap(CodeWriter writer)
    {
        _swap = writer.Next;
        EmitStackOperand(writer, 0x8B, ReturnAddressIndex, is64Bit); // mov rax, [rsp + offset]
        EmitWide(writer, is64Bit, 0x89, 0x42, sizeof(ulong));        // mov [rdx + 8], rax
        EmitStackOperand(writer, 0x8D, ReturnAddressIndex, is64Bit); // lea rax, [rsp + offset]
        EmitWide(writer, is64Bit, 0x83, 0xC8, 0x01);                 // or rax, 1
        EmitWide(writer, is64Bit, 0x89, 0x02);                       // mov [rdx], rax
        writer.Emit(0x69, 0xC9);                                     // imul ecx, ecx, _exitLength
        writer.EmitInt32(_exitLength);
        EmitLoadAddress(writer, Register.Rax, _exits, is64Bit);
        EmitWide(writer, is64Bit, 0x01, 0xC8);                       // add rax, rcx
        EmitStackOperand(writer, 0x89, ReturnAddressIndex, is64Bit); // mov [rsp + offset], rax
    }
}
