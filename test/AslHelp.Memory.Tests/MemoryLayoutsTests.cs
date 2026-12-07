using AslHelp.Memory.Errors;
using NUnit.Framework;
using System.Runtime.InteropServices;

namespace AslHelp.Memory.Tests;

[TestFixture]
public class MemoryLayoutsTests
{
    // Doesn't match any member of Architecture on any target framework of the tests.
    private const Architecture Undefined = (Architecture)99;

    private static readonly TestCaseData[] _mappedArchitectures =
    [
        new(Architecture.X86, MemoryLayouts.X86),
        new(Architecture.X64, MemoryLayouts.X64),
        new(Architecture.Arm, MemoryLayouts.Arm),
        new(Architecture.Arm64, MemoryLayouts.Arm64),
    ];

    // The Arm entries have the pointer size of their platform and decode in little-endian order.
    [Test]
    public void ArmAndArm64_ReadPointer_DecodeLittleEndianInTheirWidth()
    {
        byte[] bytes = [0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(MemoryLayouts.Arm.PointerSize, Is.EqualTo(4));
            Assert.That(MemoryLayouts.Arm64.PointerSize, Is.EqualTo(8));
            Assert.That(MemoryLayouts.Arm.ReadPointer(bytes), Is.EqualTo(new Address(0x05060708)));
            Assert.That(MemoryLayouts.Arm64.ReadPointer(bytes), Is.EqualTo(new Address(0x0102030405060708)));
        }
    }

    // Each architecture with an entry maps to that 1 instance, so a consumer can compare layouts by reference.
    [TestCaseSource(nameof(_mappedArchitectures))]
    public void FromArchitecture_MappedArchitecture_ReturnsTheCatalogEntry(Architecture architecture, MemoryLayout expected)
    {
        Assert.That(MemoryLayouts.FromArchitecture(architecture).Unwrap(), Is.SameAs(expected));
    }

    // An architecture without an entry fails with an error that keeps the architecture.
    [Test]
    public void FromArchitecture_UnmappedArchitecture_ReturnsLayoutNotMappedError()
    {
        Assert.That(MemoryLayouts.FromArchitecture(Undefined).Error, Is.EqualTo(new LayoutNotMappedError(Undefined)));
    }
}
