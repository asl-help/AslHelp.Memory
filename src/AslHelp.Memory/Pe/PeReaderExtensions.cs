using AslHelp.Memory.Pe.Errors;
using AslHelp.Memory.Pe.Native;
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using static AslHelp.Memory.Pe.PeFormat;

namespace AslHelp.Memory.Pe;

/// <summary>
///     Provides reads of the PE headers and exports of a loaded module over an <see cref="IMemory"/>.
/// </summary>
/// <remarks>
///     Every read stays inside the module's range. Each header is read as its PE structure in the host's byte order,
///     which matches the little-endian PE format on x86, x64 and ARM hosts.
/// </remarks>
public static class PeReaderExtensions
{
    private const int MaxAscii = 0x7F;

    // No real image has a larger export directory, so a larger one is only read up to this size.
    private const int MaxExportDirectoryBytes = 8 * 1024 * 1024;

    // No real image has more named exports, so a longer table is treated as a torn read.
    private const int MaxExportNames = 0x10000;

    // Fits an export name of up to 255 characters with its terminator.
    private const int NameStackBytes = 256;

    // Fits the name table of a module with up to 256 named exports.
    private const int NameTableStackBytes = 256 * sizeof(uint);

    extension(IMemory memory)
    {
        /// <summary>
        ///     Finds the address of the export called <paramref name="name"/> in <paramref name="module"/>.
        /// </summary>
        /// <remarks>
        ///     Names compare as ASCII bytes with case. A forwarded export fails, because its code is in another module,
        ///     and so does a function outside the image.
        /// </remarks>
        /// <param name="module">The loaded module to search.</param>
        /// <param name="name">The export name, such as <c>GetProcAddress</c>.</param>
        /// <returns>
        ///     The address of the export, or the reason it wasn't found.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The memory, <paramref name="module"/> or <paramref name="name"/> is <see langword="null"/>.
        /// </exception>
        public Result<Address> FindExport(MemoryModule module, string name)
        {
            ArgumentNullException.ThrowIfNull(memory);
            ArgumentNullException.ThrowIfNull(module);
            ArgumentNullException.ThrowIfNull(name);

            return FindExport(memory, module.Range, module.Name, name);
        }

        /// <summary>
        ///     Finds the address of the export called <paramref name="name"/> in the image at the start of
        ///     <paramref name="image"/>.
        /// </summary>
        /// <remarks>
        ///     It matches each export by its case-sensitive ASCII bytes, like the module overload. An error shows the start
        ///     address of the image in place of a module name.
        /// </remarks>
        /// <param name="image">The bytes the loaded image spans.</param>
        /// <param name="name">The export name, such as <c>GetProcAddress</c>.</param>
        /// <returns>
        ///     The address of the export, or the reason it wasn't found.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        ///     The memory or <paramref name="name"/> is <see langword="null"/>.
        /// </exception>
        public Result<Address> FindExport(MemoryRange image, string name)
        {
            ArgumentNullException.ThrowIfNull(memory);
            ArgumentNullException.ThrowIfNull(name);

            return FindExport(memory, image, image.Start.ToString(), name);
        }
    }

    private static Result<Address> FindExport(IMemory memory, MemoryRange image, string imageName, string name)
    {
        if (!ReadExportEntry(memory, image, imageName).TryUnwrap(out var directory, out var error))
        {
            return error;
        }

        if (directory.VirtualAddress == 0 || directory.Size == 0)
        {
            return PeError.NoExportDirectory(imageName);
        }

        // Reads the export directory once, up to 8 MiB, into a pooled array, so the name table, the names, the
        // ordinals and the functions inside it need no read of their own. Reads at least the table, so a directory
        // that claims to be smaller fails like a short image.
        ulong available = directory.VirtualAddress < image.Size ? image.Size - directory.VirtualAddress : 0;
        int size = (int)Math.Min(Math.Min(directory.Size, (ulong)MaxExportDirectoryBytes), available);
        size = Math.Max(size, Unsafe.SizeOf<ImageExportDirectory>());

        byte[] rented = ArrayPool<byte>.Shared.Rent(size);

        try
        {
            var bytes = rented.AsSpan(0, size);

            var read = ReadImage(memory, image, imageName, directory.VirtualAddress, bytes);
            if (read.IsErr)
            {
                return read.Error;
            }

            return FindExport(memory, image, imageName, directory, new ExportView(directory.VirtualAddress, bytes), name);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static Result<Address> FindExport(
        IMemory memory,
        MemoryRange image,
        string imageName,
        PeDataDirectory directory,
        ExportView view,
        string name)
    {
        var table = MemoryMarshal.Read<ImageExportDirectory>(view.Bytes);

        uint count = table.NumberOfNames;
        if (count > MaxExportNames)
        {
            return PeError.TooManyExportNames(imageName, count, MaxExportNames);
        }

        // The probe has room for one byte past the name, so a longer export name never compares as equal.
        using var target = new Scratch<byte>(stackalloc byte[NameStackBytes], name.Length + 1);
        using var probe = new Scratch<byte>(stackalloc byte[NameStackBytes], name.Length + 1);
        if (!TryEncodeAscii(name, target.Buffer))
        {
            return PeError.ExportNotFound(imageName, name);
        }

        int namesSize = (int)count * sizeof(uint);
        bool namesInView = view.TrySlice(table.AddressOfNames, namesSize, out var namesInDirectory);

        using var namesRead = new Scratch<byte>(stackalloc byte[NameTableStackBytes], namesInView ? 0 : namesSize);
        if (!namesInView)
        {
            var read = ReadImage(memory, image, imageName, table.AddressOfNames, namesRead.Buffer);
            if (read.IsErr)
            {
                return read.Error;
            }
        }

        var names = namesInView ? namesInDirectory : namesRead.Buffer;

        // Searches with a binary search first, because the linker sorts the name table, and then compares each name in
        // turn for an image whose table isn't sorted.
        int low = 0;
        int high = (int)count - 1;

        while (low <= high)
        {
            int middle = low + ((high - low) / 2);

            var read = CompareName(memory, image, imageName, view, NameRva(names, middle), target.Buffer, probe.Buffer, out int order);
            if (read.IsErr)
            {
                return read.Error;
            }

            if (order == 0)
            {
                return ExportAt(memory, image, imageName, directory, view, table, middle, name);
            }

            if (order < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        for (int i = 0; i < count; i++)
        {
            var read = CompareName(memory, image, imageName, view, NameRva(names, i), target.Buffer, probe.Buffer, out int order);
            if (read.IsErr)
            {
                return read.Error;
            }

            if (order == 0)
            {
                return ExportAt(memory, image, imageName, directory, view, table, i, name);
            }
        }

        return PeError.ExportNotFound(imageName, name);
    }

    // Reads the export entry of the data directory. An image with no entries returns an empty one.
    private static Result<PeDataDirectory> ReadExportEntry(IMemory memory, MemoryRange image, string imageName)
    {
        var dos = ReadImage<ImageDosHeader>(memory, image, imageName, 0);
        if (!dos.TryUnwrap(out var dosHeader, out var error))
        {
            return error;
        }

        if (dosHeader.Magic != IMAGE_DOS_SIGNATURE)
        {
            return PeError.BadDosSignature(imageName);
        }

        ulong ntOffset = dosHeader.Lfanew;

        var nt = ReadImage<ImageNtHeaders>(memory, image, imageName, ntOffset);
        if (!nt.TryUnwrap(out var ntHeaders, out error))
        {
            return error;
        }

        if (ntHeaders.Signature != IMAGE_NT_SIGNATURE)
        {
            return PeError.BadNtSignature(imageName);
        }

        // The optional header starts at its Magic, the last field of ImageNtHeaders.
        ulong optionalOffset = ntOffset + (ulong)Unsafe.SizeOf<ImageNtHeaders>() - sizeof(ushort);
        uint entryCount;
        ulong entriesOffset;

        switch (ntHeaders.Magic)
        {
            case IMAGE_NT_OPTIONAL_HDR32_MAGIC:
            {
                var optional = ReadImage<ImageOptionalHeader32>(memory, image, imageName, optionalOffset);
                if (!optional.TryUnwrap(out var header, out error))
                {
                    return error;
                }

                entryCount = header.NumberOfRvaAndSizes;
                entriesOffset = optionalOffset + (ulong)Unsafe.SizeOf<ImageOptionalHeader32>();
                break;
            }
            case IMAGE_NT_OPTIONAL_HDR64_MAGIC:
            {
                var optional = ReadImage<ImageOptionalHeader64>(memory, image, imageName, optionalOffset);
                if (!optional.TryUnwrap(out var header, out error))
                {
                    return error;
                }

                entryCount = header.NumberOfRvaAndSizes;
                entriesOffset = optionalOffset + (ulong)Unsafe.SizeOf<ImageOptionalHeader64>();
                break;
            }
            default:
            {
                return PeError.UnknownMagic(imageName, ntHeaders.Magic);
            }
        }

        if (entryCount <= IMAGE_DIRECTORY_ENTRY_EXPORT)
        {
            return default(PeDataDirectory);
        }

        ulong entryOffset = entriesOffset + (IMAGE_DIRECTORY_ENTRY_EXPORT * (ulong)Unsafe.SizeOf<ImageDataDirectory>());

        var entry = ReadImage<ImageDataDirectory>(memory, image, imageName, entryOffset);
        if (!entry.TryUnwrap(out var data, out error))
        {
            return error;
        }

        return new PeDataDirectory(data.VirtualAddress, data.Size);
    }

    private static Result<Address> ExportAt(
        IMemory memory,
        MemoryRange image,
        string imageName,
        PeDataDirectory directory,
        ExportView view,
        in ImageExportDirectory table,
        int index,
        string name)
    {
        var ordinalRead = ReadUInt16(memory, image, imageName, view, table.AddressOfNameOrdinals + ((ulong)index * sizeof(ushort)));
        if (!ordinalRead.TryUnwrap(out ushort ordinal, out var error))
        {
            return error;
        }

        if (ordinal >= table.NumberOfFunctions)
        {
            return PeError.OrdinalOutOfRange(imageName, name, ordinal);
        }

        var functionRead = ReadUInt32(memory, image, imageName, view, table.AddressOfFunctions + ((ulong)ordinal * sizeof(uint)));
        if (!functionRead.TryUnwrap(out uint function, out error))
        {
            return error;
        }

        // A function inside the export directory is a forwarder string such as "NTDLL.RtlAllocateHeap", not code.
        if (directory.Contains(function))
        {
            return PeError.ForwardedExport(imageName, name);
        }

        if (function == 0 || function >= image.Size)
        {
            return PeError.FunctionOutsideImage(imageName, name, function);
        }

        return image.Start + function;
    }

    // Compares the export name at `rva` to `target` the way an ordinal string comparison does, looking at only as many
    // bytes as `target` spans. Takes the name from the export directory when it's inside and reads it otherwise.
    private static Result CompareName(
        IMemory memory,
        MemoryRange image,
        string imageName,
        ExportView view,
        uint rva,
        ReadOnlySpan<byte> target,
        Span<byte> probe,
        out int order)
    {
        // A name that ends with the directory is still whole in it when its terminator is inside.
        var inDirectory = view.From(rva);
        inDirectory = inDirectory[..Math.Min(inDirectory.Length, target.Length)];
        if (inDirectory.Length == target.Length || inDirectory.IndexOf((byte)0) >= 0)
        {
            order = Compare(inDirectory, target);
            return Result.Ok();
        }

        order = 0;

        // A name close to the end of the image is read only up to the end.
        ulong left = rva < image.Size ? image.Size - rva : 0;
        int length = (int)Math.Min((ulong)probe.Length, left);

        var read = ReadImage(memory, image, imageName, rva, probe[..Math.Max(length, 1)]);
        if (read.IsErr)
        {
            return read;
        }

        order = Compare(probe[..length], target);
        return Result.Ok();
    }

    // Compares up to the first terminator. A name that ends before it reaches one runs to the end of the image, so it's
    // longer than the target, which ends with its terminator.
    private static int Compare(ReadOnlySpan<byte> name, ReadOnlySpan<byte> target)
    {
        for (int i = 0; i < name.Length; i++)
        {
            int order = name[i] - target[i];
            if (order != 0 || name[i] == 0)
            {
                return order;
            }
        }

        return 1;
    }

    private static Result ReadImage(IMemory memory, MemoryRange image, string imageName, ulong rva, Span<byte> buffer)
    {
        ulong size = image.Size;
        if (rva > size || (ulong)buffer.Length > size - rva)
        {
            return PeError.OutsideImage(imageName, rva, buffer.Length);
        }

        return memory.Read(image.Start + (long)rva, buffer);
    }

    private static Result<T> ReadImage<T>(IMemory memory, MemoryRange image, string imageName, ulong rva)
        where T : unmanaged
    {
        Span<byte> bytes = stackalloc byte[Unsafe.SizeOf<T>()];

        var read = ReadImage(memory, image, imageName, rva, bytes);
        if (read.IsErr)
        {
            return read.Error;
        }

        return MemoryMarshal.Read<T>(bytes);
    }

    private static bool TryEncodeAscii(string name, Span<byte> target)
    {
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c > MaxAscii)
            {
                return false;
            }

            target[i] = (byte)c;
        }

        target[name.Length] = 0;
        return true;
    }

    private static uint NameRva(ReadOnlySpan<byte> names, int index)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(names[(index * sizeof(uint))..]);
    }

    private static Result<ushort> ReadUInt16(IMemory memory, MemoryRange image, string imageName, ExportView view, ulong rva)
    {
        return view.TrySlice(rva, sizeof(ushort), out var bytes)
            ? BinaryPrimitives.ReadUInt16LittleEndian(bytes)
            : ReadImage<ushort>(memory, image, imageName, rva);
    }

    private static Result<uint> ReadUInt32(IMemory memory, MemoryRange image, string imageName, ExportView view, ulong rva)
    {
        return view.TrySlice(rva, sizeof(uint), out var bytes)
            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes)
            : ReadImage<uint>(memory, image, imageName, rva);
    }
}
