using AslHelp.Memory.Patching.Relocation;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace AslHelp.Memory.Patching.Stubs;

/// <summary>
///     Provides the code that a patched function jumps to.
/// </summary>
internal static class StubAssembler
{
    private const byte JumpOpcode = 0xE9;

    /// <summary>
    ///     Assembles a stub that runs the body and the copied instructions and jumps back to the function.
    /// </summary>
    /// <param name="code">The bytes at the entry of the function.</param>
    /// <param name="entry">The address of the function.</param>
    /// <param name="address">The address the stub will run at.</param>
    /// <param name="record">The memory of the record.</param>
    /// <param name="body">The code that runs before the function.</param>
    /// <param name="is64Bit">Whether the code is 64-bit.</param>
    /// <returns>
    ///     The stub, or the error of <see cref="InstructionRelocator.Relocate"/>.
    /// </returns>
    public static Result<Stub> Assemble(ReadOnlySpan<byte> code, Address entry, Address address, MemoryRange record, IStubBody body, bool is64Bit)
    {
        CodeWriter writer = new(address);
        body.Emit(writer, record.Start, is64Bit);
        int copyOffset = writer.Length;
        if (!InstructionRelocator.Relocate(code, entry, writer.Next, is64Bit).TryUnwrap(out var copy, out var error))
        {
            return error;
        }

        writer.Emit(copy.Code);

        // Appends the jump back after a copy that ends in a return too, because a branch in the copy can go past the
        // return.
        EmitJump(writer, entry + copy.DisplacedLength);

        byte[] stubCode = writer.ToArray();
        bool keepsReturnAddresses = copy.ContainsCall || CanBeReturnedTo(stubCode.AsSpan(0, copyOffset), is64Bit);
        StubHeader header = new(entry, code[..InstructionRelocator.JumpLength].ToArray(), ProcessIdentity.Current);
        return new Stub(address, header, record, stubCode, copyOffset, copy, keepsReturnAddresses);
    }

    /// <summary>
    ///     Assembles the jump that is written at the entry of a function.
    /// </summary>
    /// <param name="entry">The address of the function.</param>
    /// <param name="target">The address to jump to.</param>
    /// <returns>
    ///     The bytes of the jump, <see cref="InstructionRelocator.JumpLength"/> of them.
    /// </returns>
    public static byte[] AssembleJump(Address entry, Address target)
    {
        CodeWriter writer = new(entry);
        EmitJump(writer, target);
        return writer.ToArray();
    }

    /// <summary>
    ///     Writes a jump with a 32-bit displacement.
    /// </summary>
    /// <param name="writer">The writer of the code.</param>
    /// <param name="target">The address to jump to.</param>
    public static void EmitJump(CodeWriter writer, Address target)
    {
        writer.Emit(JumpOpcode);
        writer.EmitRelative(target);
    }

    /// <summary>
    ///     Decodes a jump like the ones of <see cref="AssembleJump"/>.
    /// </summary>
    /// <param name="code">The bytes at the entry of a function.</param>
    /// <param name="entry">The address of the function.</param>
    /// <param name="target">The address that the jump goes to, or 0 if the code starts with something else.</param>
    /// <returns>
    ///     Whether the code starts with such a jump.
    /// </returns>
    public static bool TryReadJump(ReadOnlySpan<byte> code, Address entry, out Address target)
    {
        if (code.Length < InstructionRelocator.JumpLength || code[0] != JumpOpcode)
        {
            target = default;
            return false;
        }

        target = entry + InstructionRelocator.JumpLength + BinaryPrimitives.ReadInt32LittleEndian(code[sizeof(byte)..]);
        return true;
    }

    // Returns true for code with a call or a ret, because the code before a ret can be what a replaced return address points
    // to. Code that can't be decoded counts too, because there could be a call or a ret in the rest of it. The same goes for
    // a branch to an address where no decoded instruction starts and for an indirect jump, whose target isn't in the code:
    // data before the target can decode together with the instructions there and hide a call or a ret.
    private static bool CanBeReturnedTo(ReadOnlySpan<byte> code, bool is64Bit)
    {
        HashSet<long> starts = [];
        List<long> targets = [];
        int offset = 0;
        while (offset < code.Length)
        {
            var rest = code[offset..];
            if (!InstructionDecoder.TryDecode(rest, is64Bit, out var instruction)
                || instruction.Kind is InstructionKind.Call or InstructionKind.Return
                || (instruction.Kind == InstructionKind.Jump && !instruction.IsRelativeBranch))
            {
                return true;
            }

            starts.Add(offset);
            offset += instruction.Length;
            if (instruction.IsRelativeBranch)
            {
                targets.Add(offset + instruction.ReadDisplacement(rest));
            }
        }

        int length = code.Length;
        return targets.Exists(target => target >= 0 && target < length && !starts.Contains(target));
    }
}
