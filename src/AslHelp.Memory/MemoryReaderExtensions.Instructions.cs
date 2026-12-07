using System;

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
        ///     The layout's <see cref="MemoryLayout.ReadCodeReference"/> picks the rule. On <see cref="MemoryLayouts.X64"/>
        ///     the operand is a signed 32-bit displacement from the end of the instruction, as RIP-relative addressing reads
        ///     it. On any other layout that doesn't override the rule, the operand is an absolute pointer, so
        ///     <paramref name="instructionRest"/> isn't used.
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

            return reader.Layout.ReadCodeReference(reader, operand, instructionRest);
        }

        /// <summary>
        ///     Reads the address that the signed 32-bit distance of a near call or jump at <paramref name="operand"/>
        ///     leads to.
        /// </summary>
        /// <remarks>
        ///     The distance counts from the end of the instruction at any pointer size. The address is cut to the layout's
        ///     width, as the target computes it.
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

            if (!reader.Read<int>(operand).TryUnwrap(out int displacement, out var error))
            {
                return error;
            }

            return reader.Layout.Truncate(operand + ((long)instructionRest + displacement));
        }
    }
}
