using NUnit.Framework;
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class PatcherAllocationTests
{
    private const int Size = 0x1000;

    private RemoteProcessMemory _memory = null!;
    private Process _process = null!;

    [SetUp]
    public void SetUp()
    {
        _process = Process.GetCurrentProcess();
        _memory = RemoteProcessMemory.Open(_process).Unwrap();
    }

    [TearDown]
    public void TearDown()
    {
        _memory.Dispose();
        _process.Dispose();
    }

    // A 32-bit displacement from the given address reaches the first and the last byte of memory that can run code.
    [Test]
    public void Allocate_NearAnAddress_ReturnsMemoryInRel32Reach()
    {
        var near = _memory.MainModule.Unwrap().Range.Start;

        var allocation = _memory.Allocate(near, Size).Unwrap();

        try
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Math.Abs(allocation - near), Is.LessThanOrEqualTo(int.MaxValue));
                Assert.That(Math.Abs(allocation + Size - near), Is.LessThanOrEqualTo(int.MaxValue));
                Assert.That(
                    ProtectionAt(allocation),
                    Is.EqualTo(MemoryProtection.Read | MemoryProtection.Write | MemoryProtection.Execute));
            }
        }
        finally
        {
            _memory.Release(allocation).Unwrap();
        }
    }

    // A released allocation is free memory again, which a read fails on.
    [Test]
    public void Release_AnAllocation_FreesIt()
    {
        var allocation = _memory.Allocate(_memory.MainModule.Unwrap().Range.Start, Size).Unwrap();
        var before = ProtectionAt(allocation);

        var release = _memory.Release(allocation);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Not.Null);
            Assert.That(release.IsOk, Is.True);
            Assert.That(ProtectionAt(allocation), Is.Null);
            Assert.That(_memory.Read(allocation, new byte[1]).IsOk, Is.False);
        }
    }

    // A read returns the bytes that a write put into the allocation.
    [Test]
    public void Write_IntoAnAllocation_ReadsBackTheBytes()
    {
        byte[] bytes = [0xEB, 0xFE, 0x90, 0xC3];
        byte[] read = new byte[bytes.Length];
        var allocation = _memory.Allocate(_memory.MainModule.Unwrap().Range.Start, Size).Unwrap();

        try
        {
            var write = _memory.Write(allocation, bytes);
            _ = _memory.Read(allocation, read);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(write.IsOk, Is.True);
                Assert.That(read, Is.EqualTo(bytes));
            }
        }
        finally
        {
            _memory.Release(allocation).Unwrap();
        }
    }

    // Returns null where nothing is mapped.
    private MemoryProtection? ProtectionAt(Address address)
    {
        return _memory
            .GetRegions(new(address, 1))
            .Unwrap()
            .Where(region => region.Range.Contains(address))
            .Select(region => (MemoryProtection?)region.Protection)
            .SingleOrDefault();
    }
}
