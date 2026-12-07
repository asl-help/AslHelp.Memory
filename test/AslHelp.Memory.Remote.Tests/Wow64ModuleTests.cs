using NUnit.Framework;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class Wow64ModuleTests
{
    // A 32-bit process on 64-bit Windows loads its system modules from SysWOW64, so its kernel32 path points there.
    [Test]
    public void GetModules_Child32Bit_GivesSysWow64Paths()
    {
        IgnoreOn32BitWindows();

        using var child = FixtureChild.Start32Bit();
        string sysWow64 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);

        var kernel32 = child.Memory.GetModule("kernel32.dll").Unwrap();

        Assert.That(Path.GetDirectoryName(kernel32.Path), Is.EqualTo(sysWow64).IgnoreCase);
    }

    // A 32-bit process also has the 64-bit ntdll loaded, but only its 32-bit modules are listed, each once.
    [Test]
    public void GetModules_Child32Bit_ListsOnlyItsModulesOnce()
    {
        IgnoreOn32BitWindows();

        using var child = FixtureChild.Start32Bit();

        var modules = child.Memory.GetModules().Unwrap();
        var ntdll = child.Memory.GetModule("ntdll.dll").Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(modules.Select(module => module.Range.End.Value), Has.All.LessThanOrEqualTo((ulong)uint.MaxValue + 1));
            Assert.That(modules.Select(module => module.Name.ToUpperInvariant()), Is.Unique);
            Assert.That(ntdll.Range.Start.Value, Is.LessThanOrEqualTo(uint.MaxValue));
        }
    }

    // Open maps the machine of a 32-bit process to the x86 entry.
    [Test]
    public void Open_Child32Bit_GetsTheX86Layout()
    {
        using var child = FixtureChild.Start32Bit();

        Assert.That(child.Memory.Layout, Is.SameAs(MemoryLayouts.X86));
    }

    // A given 8-byte layout doesn't change which modules a 32-bit process lists, because the filter follows its machine.
    [Test]
    public void GetModules_Child32BitWithAGivenLayout_ListsOnlyItsModules()
    {
        IgnoreOn32BitWindows();

        using var child = FixtureChild.Start32Bit();
        using var memory = RemoteProcessMemory.Open(child.Process, MemoryLayouts.X64).Unwrap();

        var modules = memory.GetModules().Unwrap();

        Assert.That(modules.Select(module => module.Range.End.Value), Has.All.LessThanOrEqualTo((ulong)uint.MaxValue + 1));
    }

    private static void IgnoreOn32BitWindows()
    {
        if (!Environment.Is64BitOperatingSystem)
        {
            Assert.Ignore("Windows is 32-bit, so it has no SysWOW64 folder.");
        }
    }
}
