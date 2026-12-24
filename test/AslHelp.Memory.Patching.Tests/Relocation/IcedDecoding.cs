using Iced.Intel;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using IcedRegister = Iced.Intel.Register;

namespace AslHelp.Memory.Patching.Tests.Relocation;

internal static class IcedDecoding
{
    public static Instruction Decode(byte[] code, ulong address, bool is64Bit)
    {
        return DecodeAll(code, address, is64Bit, 1)[0];
    }

    public static Instruction[] DecodeAll(byte[] code, ulong address, bool is64Bit, int count)
    {
        var decoder = Decoder.Create(is64Bit ? 64 : 32, new ByteArrayCodeReader(code));
        decoder.IP = address;

        var instructions = new Instruction[count];
        for (int i = 0; i < count; i++)
        {
            decoder.Decode(out instructions[i]);
        }

        return instructions;
    }

    public static Instruction[] DecodeBody(byte[] code, ulong address, bool is64Bit)
    {
        List<Instruction> instructions = [];
        for (int offset = 0; offset < code.Length; offset += instructions[^1].Length)
        {
            var instruction = Decode(code.AsSpan(offset).ToArray(), address + (ulong)offset, is64Bit);
            Assert.That(instruction.IsInvalid, Is.False, $"The instruction at {offset} is invalid.");
            instructions.Add(instruction);
        }

        return [.. instructions];
    }

    // Leaves out the stack pointer and what a push or a pop changes.
    public static HashSet<IcedRegister> GetChangedRegisters(Instruction[] instructions, bool is64Bit)
    {
        InstructionInfoFactory factory = new();
        return
        [
            .. instructions
                .Where(instruction => instruction.Mnemonic is not (Mnemonic.Push or Mnemonic.Pop))
                .SelectMany(instruction => factory.GetInfo(instruction).GetUsedRegisters())
                .Where(used => used.Access is not (OpAccess.Read or OpAccess.CondRead))
                .Select(used => is64Bit ? used.Register.GetFullRegister() : used.Register.GetFullRegister32())
                .Where(register => register is not (IcedRegister.ESP or IcedRegister.RSP))
        ];
    }

    public static bool IsNearBranch(Instruction instruction)
    {
        return instruction.Op0Kind is OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64;
    }
}
