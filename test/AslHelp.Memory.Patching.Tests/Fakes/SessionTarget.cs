using AslHelp.Memory.Patching.Pools;
using AslHelp.Memory.Patching.Relocation;
using AslHelp.Memory.Patching.Stubs;
using AslHelp.Memory.Patching.Tests.Relocation;
using Iced.Intel;
using NUnit.Framework;

namespace AslHelp.Memory.Patching.Tests.Fakes;

/// <summary>
///     Provides fake memory with functions to patch and the addresses that patches in it get.
/// </summary>
internal static class SessionTarget
{
    /// <summary>
    ///     The number of bytes in the copy of the instructions of <see cref="FunctionCode"/> that a jump overwrites.
    /// </summary>
    public const int CopyLength = 6;

    /// <summary>
    ///     The number of bytes from one function to the next.
    /// </summary>
    public const int EntrySpacing = 0x20;

    /// <summary>
    ///     The offset of the first record in a pool of the default size, for a record of 1 to 8 bytes.
    /// </summary>
    public const int FirstRecordOffset = PatchPool.DefaultSize - PatchPool.RecordAlignment;

    /// <summary>
    ///     The number of bytes in the header right before each stub.
    /// </summary>
    public const int HeaderLength = StubHeader.Size;

    /// <summary>
    ///     The number of bytes in a jump.
    /// </summary>
    public const int JumpLength = InstructionRelocator.JumpLength;

    /// <summary>
    ///     The offset of the record after <see cref="FirstRecordOffset"/>, for a record of 1 to 8 bytes.
    /// </summary>
    public const int SecondRecordOffset = FirstRecordOffset - PatchPool.RecordAlignment;

    /// <summary>
    ///     The number of bytes in a stub after the code of the body, which are the copy and the jump back.
    /// </summary>
    public const int StubRestLength = CopyLength + JumpLength;

    public static readonly Address Entry = new(0x1_0000_0100);
    public static readonly Address FirstPool = new(0x1_0010_0000);

    /// <summary>
    ///     The address that the jump of the first patch goes to.
    /// </summary>
    public static readonly Address FirstStub = FirstPool + HeaderLength;

    /// <summary>
    ///     The code of every function, which is push rbx / mov [rsp+8], rcx / ret.
    /// </summary>
    public static readonly byte[] FunctionCode = [0x53, 0x48, 0x89, 0x4C, 0x24, 0x08, 0xC3];

    /// <summary>
    ///     The address of a function that a jump from a pool near <see cref="Entry"/> can't reach.
    /// </summary>
    public static readonly Address OutOfReachEntry = new(0x9_0000_0100);

    public static readonly Address SecondEntry = Entry + EntrySpacing;
    public static readonly Address SecondPool = FirstPool + 0x10_0000;
    public static readonly Address ThirdPool = SecondPool + 0x10_0000;

    /// <summary>
    ///     Creates memory with 16 functions from <see cref="Entry"/> on and 1 at <see cref="OutOfReachEntry"/>.
    /// </summary>
    public static PatcherMemory CreateMemory()
    {
        byte[] functions = new byte[16 * EntrySpacing];
        for (int offset = 0; offset < functions.Length; offset += EntrySpacing)
        {
            FunctionCode.CopyTo(functions, offset);
        }

        PatcherMemory memory = new(MemoryLayouts.X64);
        memory.Add(Entry, functions);
        memory.Add(OutOfReachEntry, [.. FunctionCode, .. new byte[EntrySpacing]]);
        return memory;
    }

    /// <summary>
    ///     Creates memory with 1 function at <see cref="Entry"/>.
    /// </summary>
    /// <param name="code">The code of the function.</param>
    public static PatcherMemory CreateMemory(byte[] code)
    {
        PatcherMemory memory = new(MemoryLayouts.X64);
        memory.Add(Entry, [.. code, .. new byte[EntrySpacing]]);
        return memory;
    }

    /// <summary>
    ///     Reads the jump at an address and returns where it goes.
    /// </summary>
    /// <param name="memory">The memory.</param>
    /// <param name="address">The address of the jump.</param>
    public static Address ReadJumpTarget(PatcherMemory memory, Address address)
    {
        var jump = IcedDecoding.Decode(memory.Read(address, JumpLength), address.Value, is64Bit: true);
        Assert.That(jump.Code, Is.EqualTo(Code.Jmp_rel32_64));
        return new(jump.NearBranchTarget);
    }
}
