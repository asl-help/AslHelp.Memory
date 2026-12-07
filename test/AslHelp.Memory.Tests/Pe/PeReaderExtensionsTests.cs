using AslHelp.Memory.Pe;
using AsmResolver.PE.File;
using NUnit.Framework;
using System;
using System.Buffers.Binary;

namespace AslHelp.Memory.Tests.Pe;

[TestFixture]
public class PeReaderExtensionsTests
{
    // The DOS header keeps the offset of the NT headers here, e_lfanew.
    private const int LfanewOffset = 0x3C;

    // The optional header's magic follows the 4-byte NT signature and the 20-byte file header.
    private const int MagicOffset = 24;

    // The offsets of NumberOfFunctions and AddressOfFunctions in IMAGE_EXPORT_DIRECTORY.
    private const int NumberOfFunctionsOffset = 20;
    private const int AddressOfFunctionsOffset = 28;

    private static readonly Address _base = new(0x7FF600000000);

    private static readonly string[] _sorted = ["Alpha", "Beta", "Delta", "Epsilon", "Gamma", "Zeta", "lower"];

    // Each name of a sorted table resolves through its ordinal, in a PE32 and in a PE32+ image.
    [Test]
    public void FindExport_EachNameOfASortedTable_ResolvesThroughItsOrdinal(
        [Values] bool is64Bit,
        [ValueSource(nameof(_sorted))] string name)
    {
        var image = PeImage.Create(is64Bit, _sorted);
        var (memory, module) = Load(image);

        Assert.That(memory.FindExport(module, name).Unwrap(), Is.EqualTo(_base + image.GetFunctionRva(name)));
    }

    // A name that isn't exported returns an error that names it.
    [TestCase("Aardvark")]
    [TestCase("Carrot")]
    [TestCase("Gamm")]
    [TestCase("Gammas")]
    [TestCase("zzz")]
    public void FindExport_AMissingName_ReturnsAnError(string name)
    {
        var (memory, module) = Load(PeImage.Create(true, _sorted));

        var export = memory.FindExport(module, name);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.IsErr, Is.True);
            Assert.That(export.Error!.Message, Does.Contain(name));
        }
    }

    // A name outside ASCII matches no export.
    [Test]
    public void FindExport_ANonAsciiName_ReturnsAnError()
    {
        var (memory, module) = Load(PeImage.Create(true, _sorted));

        Assert.That(memory.FindExport(module, "Bëta").IsErr, Is.True);
    }

    // A name the binary search misses in a table that isn't sorted is still found name by name.
    [Test]
    public void FindExport_AnUnsortedTable_FindsTheName()
    {
        var image = PeImage.Create(false, ["Zeta", "Alpha", "Gamma"]);
        var (memory, module) = Load(image);

        Assert.That(memory.FindExport(module, "Zeta").Unwrap(), Is.EqualTo(_base + image.GetFunctionRva("Zeta")));
    }

    // A range finds the export of the image it starts at, as the module of that range does.
    [Test]
    public void FindExport_ByRange_FindsTheExport()
    {
        var image = PeImage.Create(true, _sorted);
        var (memory, _) = Load(image);

        Assert.That(memory.FindExport(memory.Range, "Gamma").Unwrap(), Is.EqualTo(_base + image.GetFunctionRva("Gamma")));
    }

    // The error for a range without the export shows the start address of the image.
    [Test]
    public void FindExport_ByRangeMissingExport_ShowsTheStartOfTheImage()
    {
        var (memory, _) = Load(PeImage.Create(true, _sorted));

        var export = memory.FindExport(memory.Range, "Carrot");

        Assert.That(export.Error!.Message, Is.EqualTo("'0x7FF600000000' doesn't export 'Carrot'."));
    }

    // An export whose function points into the export directory is a forwarder and returns an error.
    [Test]
    public void FindExport_AForwardedExport_ReturnsAnError()
    {
        var (memory, module) = Load(PeImage.Create(true, _sorted, forwarded: "Delta"));

        var export = memory.FindExport(module, "Delta");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.IsErr, Is.True);
            Assert.That(export.Error!.Message, Does.Contain("forwarded"));
        }
    }

    // An image without an export directory returns an error.
    [Test]
    public void FindExport_NoExportDirectory_ReturnsAnError()
    {
        var image = PeImage.Create(
            true,
            _sorted,
            configure: file => file.OptionalHeader.SetDataDirectory(DataDirectoryIndex.ExportDirectory, default(DataDirectory)));
        var (memory, module) = Load(image);

        Assert.That(memory.FindExport(module, "Alpha").IsErr, Is.True);
    }

    // A bad DOS signature returns an error.
    [Test]
    public void FindExport_ABadDosSignature_ReturnsAnError()
    {
        var image = PeImage.Create(true, _sorted);
        image.Bytes[0] = (byte)'X';
        var (memory, module) = Load(image);

        var export = memory.FindExport(module, "Alpha");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.IsErr, Is.True);
            Assert.That(export.Error!.Message, Does.Contain("DOS"));
        }
    }

    // A bad NT signature returns an error.
    [Test]
    public void FindExport_ABadNtSignature_ReturnsAnError()
    {
        var image = PeImage.Create(false, _sorted);
        image.Bytes[image.File.DosHeader.NextHeaderOffset] = (byte)'X';
        var (memory, module) = Load(image);

        var export = memory.FindExport(module, "Alpha");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.IsErr, Is.True);
            Assert.That(export.Error!.Message, Does.Contain("NT"));
        }
    }

    // An unknown optional header magic returns an error.
    [Test]
    public void FindExport_AnUnknownMagic_ReturnsAnError()
    {
        var image = PeImage.Create(true, _sorted);
        image.Bytes[image.File.DosHeader.NextHeaderOffset + MagicOffset] = 0x07;
        var (memory, module) = Load(image);

        Assert.That(memory.FindExport(module, "Alpha").Error!.Message, Does.Contain("magic"));
    }

    // An NT header offset past the image or below 0 as a signed number returns an error instead of reading outside the
    // module.
    [Test]
    public void FindExport_AnNtOffsetPastTheImage_ReturnsAnError([Values(0x10000, -4, int.MinValue)] int offset)
    {
        var image = PeImage.Create(true, _sorted);
        BinaryPrimitives.WriteInt32LittleEndian(image.Bytes.AsSpan(LfanewOffset), offset);
        var (memory, module) = Load(image);

        Assert.That(memory.FindExport(module, "Alpha").Error!.Message, Does.Contain("past the image"));
    }

    // Any extreme value in a header field or in the export directory gives a result, never an exception, because a torn
    // read of a module that is unloading can put any value there.
    [Test]
    public void FindExport_AnExtremeValueInAnyField_ReturnsAResult(
        [Values] bool is64Bit,
        [Values(0x7FFF_FFFFu, 0x8000_0000u, 0xFFFF_FFFCu, 0xFFFF_FFFFu)] uint value)
    {
        var clean = PeImage.Create(is64Bit, _sorted);
        uint directory = clean.File.OptionalHeader.GetDataDirectory(DataDirectoryIndex.ExportDirectory).VirtualAddress;
        int headers = (int)clean.File.OptionalHeader.SizeOfHeaders;

        for (int offset = 0; offset + sizeof(uint) <= clean.Bytes.Length; offset += sizeof(uint))
        {
            bool inExports = offset >= directory && offset < directory + 0x100;
            if (offset >= headers && !inExports)
            {
                continue;
            }

            var image = PeImage.Create(is64Bit, _sorted);
            BinaryPrimitives.WriteUInt32LittleEndian(image.Bytes.AsSpan(offset), value);
            var (memory, module) = Load(image);

            Assert.That(() => memory.FindExport(module, "Gamma"), Throws.Nothing, $"0x{offset:X}");
        }
    }

    // An image whose data directory has no entries doesn't have an export table.
    [Test]
    public void FindExport_NoDataDirectoryEntries_ReturnsAnError([Values] bool is64Bit)
    {
        var image = PeImage.Create(is64Bit, _sorted, configure: file => file.OptionalHeader.NumberOfRvaAndSizes = 0);
        var (memory, module) = Load(image);

        Assert.That(memory.FindExport(module, "Alpha").Error!.Message, Does.Contain("export table"));
    }

    // An export whose function lies outside the image returns an error instead of an address past the module.
    [Test]
    public void FindExport_AFunctionOutsideTheImage_ReturnsAnError()
    {
        var image = PeImage.Create(true, _sorted);
        uint directory = image.File.OptionalHeader.GetDataDirectory(DataDirectoryIndex.ExportDirectory).VirtualAddress;
        int functionCount = BinaryPrimitives.ReadInt32LittleEndian(image.Bytes.AsSpan((int)directory + NumberOfFunctionsOffset));
        int functions = BinaryPrimitives.ReadInt32LittleEndian(image.Bytes.AsSpan((int)directory + AddressOfFunctionsOffset));

        for (int i = 0; i < functionCount; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(image.Bytes.AsSpan(functions + (i * sizeof(uint))), uint.MaxValue);
        }

        var (memory, module) = Load(image);

        Assert.That(memory.FindExport(module, "Alpha").Error!.Message, Does.Contain("outside the image"));
    }

    // A missing name costs the header reads and one read of the export directory, however many names the module has.
    [Test]
    public void FindExport_AMissingName_ReadsTheDirectoryOnce()
    {
        var (inner, module) = Load(PeImage.Create(true, _sorted));
        CountingMemory memory = new(inner);

        var export = memory.FindExport(module, "Carrot");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.IsErr, Is.True);

            // The DOS header, the NT headers, the optional header, the export entry and the export directory.
            Assert.That(memory.Reads, Is.EqualTo(5));
        }
    }

#if NET
    // A found export doesn't allocate anything once the code has run once.
    [Test]
    public void FindExport_AFoundName_DoesNotAllocate()
    {
        var (memory, module) = Load(PeImage.Create(true, _sorted));
        _ = memory.FindExport(module, "Gamma");

        long before = GC.GetAllocatedBytesForCurrentThread();
        var export = memory.FindExport(module, "Gamma");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.IsOk, Is.True);
            Assert.That(allocated, Is.Zero);
        }
    }
#endif

    private static (BufferMemory Memory, MemoryModule Module) Load(PeImage image)
    {
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);
        MemoryModule module = new("test.dll", null, memory.Range);

        return (memory, module);
    }
}

file sealed class CountingMemory(
    IMemory inner) : IMemory
{
    public MemoryLayout Layout => inner.Layout;

    public int Reads { get; private set; }

    public Result Read(Address address, Span<byte> buffer)
    {
        Reads++;
        return inner.Read(address, buffer);
    }
}
