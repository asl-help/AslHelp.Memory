using System;
using System.Buffers.Binary;

namespace AslHelp.Memory;

public static partial class MemoryReaderExtensions
{
    // The number of bytes of a 32-bit operand, which ends most instructions that reference an address.
    private const int OperandSize = sizeof(int);

    extension(IMemoryReader reader)
    {
        /// <summary>
        ///     Reads the address that the operand of an instruction at <paramref name="operand"/> references.
        /// </summary>
        /// <remarks>
        ///     At a pointer size of 8 the operand is a signed 32-bit displacement from the end of the instruction, as
        ///     RIP-relative addressing reads it. At a pointer size of 4 the operand is the absolute address, read as an
        ///     unsigned 32-bit number, so <paramref name="instructionRest"/> isn't used.
        /// </remarks>
        /// <param name="operand">The address of the operand, such as a scan match plus the bytes before the operand.</param>
        /// <param name="instructionRest">The number of bytes from the operand to the end of the instruction.</param>
        /// <returns>
        ///     The referenced address, or the error of the read.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader is <see langword="null"/>.
        /// </exception>
        public Result<Address> ReadRelativeAddress(Address operand, int instructionRest = OperandSize)
        {
            ArgumentNullException.ThrowIfNull(reader);

            return reader.Layout.PointerSize == sizeof(ulong)
                ? ReadDisplacement(reader, operand, instructionRest)
                : ReadAbsolute(reader, operand);
        }

        /// <summary>
        ///     Reads the address that the signed 32-bit distance of a near call or jump at <paramref name="operand"/>
        ///     leads to.
        /// </summary>
        /// <remarks>
        ///     The distance counts from the end of the instruction at any pointer size. At a pointer size of 4 the address
        ///     wraps at 4 GB, as the target computes it.
        /// </remarks>
        /// <param name="operand">The address of the distance, such as a scan match plus the bytes before the distance.</param>
        /// <param name="instructionRest">The number of bytes from the distance to the end of the instruction.</param>
        /// <returns>
        ///     The address the instruction leads to, or the error of the read.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The reader is <see langword="null"/>.
        /// </exception>
        public Result<Address> ReadDisplacementAddress(Address operand, int instructionRest = OperandSize)
        {
            ArgumentNullException.ThrowIfNull(reader);

            return ReadDisplacement(reader, operand, instructionRest);
        }
    }

    private static Result<Address> ReadDisplacement(IMemoryReader reader, Address operand, int instructionRest)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];

        var read = reader.Read(operand, bytes);
        if (read.IsErr)
        {
            return read.Error;
        }

        int displacement = reader.Layout.ByteOrder == ByteOrder.BigEndian
            ? BinaryPrimitives.ReadInt32BigEndian(bytes)
            : BinaryPrimitives.ReadInt32LittleEndian(bytes);

        return Wrap(operand + ((long)instructionRest + displacement), reader.Layout);
    }

    private static Result<Address> ReadAbsolute(IMemoryReader reader, Address operand)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];

        var read = reader.Read(operand, bytes);
        if (read.IsErr)
        {
            return read.Error;
        }

        uint address = reader.Layout.ByteOrder == ByteOrder.BigEndian
            ? BinaryPrimitives.ReadUInt32BigEndian(bytes)
            : BinaryPrimitives.ReadUInt32LittleEndian(bytes);

        return new Address(address);
    }

    // Wraps an address at 4 GB for 4-byte pointers, as the target's own arithmetic does.
    private static Address Wrap(Address address, MemoryLayout layout)
    {
        return layout.PointerSize == sizeof(uint) ? new(address.Value & uint.MaxValue) : address;
    }
}
