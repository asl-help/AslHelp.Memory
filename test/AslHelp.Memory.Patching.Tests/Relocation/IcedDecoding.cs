using Iced.Intel;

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

    public static bool IsNearBranch(Instruction instruction)
    {
        return instruction.Op0Kind is OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64;
    }
}
