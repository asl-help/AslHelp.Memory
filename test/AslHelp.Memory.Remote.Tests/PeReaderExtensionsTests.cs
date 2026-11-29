using AslHelp.Memory.Pe;
using NUnit.Framework;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public partial class PeReaderExtensionsTests
{
    private MemoryModule _kernel32 = null!;
    private RemoteProcessMemory _memory = null!;
    private Process _process = null!;

    [SetUp]
    public void SetUp()
    {
        _process = Process.GetCurrentProcess();
        _memory = RemoteProcessMemory.Open(_process).Unwrap();
        _kernel32 = _memory.GetModule("kernel32.dll").Unwrap();
    }

    [TearDown]
    public void TearDown()
    {
        _memory.Dispose();
        _process.Dispose();
    }

    // FindExport finds names across kernel32's sorted table at the address the host's loader returns.
    [TestCase("GetProcAddress")]
    [TestCase("ActivateActCtx")]
    [TestCase("CloseHandle")]
    [TestCase("VirtualAlloc")]
    [TestCase("WriteFile")]
    [TestCase("lstrlenW")]
    public void FindExport_Kernel32Names_MatchTheHostLoader(string name)
    {
        nint expected = GetHostExport((nint)_kernel32.Range.Start.Value, name);

        Assert.That(_memory.FindExport(_kernel32, name).Unwrap(), Is.EqualTo(new Address((ulong)expected)));
    }

    // A forwarded kernel32 export returns an error instead of the address of its forwarder string.
    [Test]
    public void FindExport_AForwardedExport_ReturnsAnError()
    {
        var export = _memory.FindExport(_kernel32, "HeapAlloc");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(export.IsErr, Is.True);
            Assert.That(export.Error!.Message, Does.Contain("forwarded"));
        }
    }

    // A name kernel32 doesn't export returns an error.
    [Test]
    public void FindExport_AMissingName_ReturnsAnError()
    {
        Assert.That(_memory.FindExport(_kernel32, "NoSuchFunction").IsErr, Is.True);
    }

    // .NET resolves the export with GetProcAddress. .NET Framework has no NativeLibrary, so it calls GetProcAddress
    // itself.
    private static nint GetHostExport(nint module, string name)
    {
#if NET
        return NativeLibrary.GetExport(module, name);
#else
        return NativeMethods.GetProcAddress(module, name);
#endif
    }
}

#if !NET
file static class NativeMethods
{
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, BestFitMapping = false, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern nint GetProcAddress(nint module, [MarshalAs(UnmanagedType.LPStr)] string name);
}
#endif
