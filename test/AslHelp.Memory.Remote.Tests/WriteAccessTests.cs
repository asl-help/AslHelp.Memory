using NUnit.Framework;
using System.Linq;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class WriteAccessTests
{
    // Matches PROCESS_VM_OPERATION | PROCESS_VM_WRITE.
    private const int WriteRights = 0x0008 | 0x0020;

    // A process that refuses the rights to write still opens and reads, but a write fails.
    [Test]
    public void Write_ProcessRefusesWriteRights_ReadsAndFailsTheWrite()
    {
        using var child = FixtureChild.Start();
        HandleSecurity.DenyToEveryone(child.Process.SafeHandle, WriteRights);

        // End as inconclusive when the host still gets the denied rights, because an enabled SeDebugPrivilege skips the
        // access check.
        using (var probe = PInvoke.OpenProcess_SafeHandle((PROCESS_ACCESS_RIGHTS)WriteRights, false, (uint)child.Process.Id))
        {
            if (!probe.IsInvalid)
            {
                Assert.Inconclusive("The test host opens the process with the denied rights anyway.");
            }
        }

        using var memory = RemoteProcessMemory.Open(child.Process).Unwrap();
        byte[] bytes = new byte[8];

        var read = memory.Read(child.Tick, bytes);
        var write = memory.Write(child.Tick, bytes);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.IsOk, Is.True);
            Assert.That(write.TryUnwrapErr(out var error), Is.True);
            Assert.That(error?.Message, Does.Contain("refused a handle for writes"));
        }
    }

    // A write to a read-only page lifts the protection for the write and puts it back, because Windows only lifts it
    // for code pages on its own.
    [Test]
    public void Write_ReadOnlyPage_WritesAndKeepsTheProtection()
    {
        using var child = FixtureChild.Start();
        var headers = child.Memory.MainModule.Unwrap().Range.Start;
        byte[] bytes = new byte[8];
        child.Memory.Read(headers, bytes).Unwrap();

        var before = ProtectionAt(child, headers);
        var write = child.Memory.Write(headers, bytes);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.EqualTo(MemoryProtection.Read));
            Assert.That(write.IsOk, Is.True);
            Assert.That(ProtectionAt(child, headers), Is.EqualTo(before));
        }
    }

    // A write across a data page and a code page writes both and puts the protection of each back.
    [Test]
    public void Write_AcrossADataPageAndACodePage_KeepsBothProtections()
    {
        const int PageSize = 0x1000;

        using var child = FixtureChild.Start();
        var headers = child.Memory.MainModule.Unwrap().Range.Start;
        var code = headers + PageSize;
        byte[] written = [1, 2, 3, 4, 5, 6, 7, 8];
        byte[] read = new byte[written.Length];
        using var suspension = child.Memory.SuspendThreads().Unwrap();

        var before = (ProtectionAt(child, headers), ProtectionAt(child, code));
        child.Memory.Write(code - (written.Length / 2), written).Unwrap();
        child.Memory.Read(code - (written.Length / 2), read).Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.EqualTo((MemoryProtection.Read, MemoryProtection.Read | MemoryProtection.Execute)));
            Assert.That(read, Is.EqualTo(written));
            Assert.That((ProtectionAt(child, headers), ProtectionAt(child, code)), Is.EqualTo(before));
        }
    }

    private static MemoryProtection ProtectionAt(FixtureChild child, Address address)
    {
        return child.Memory.GetRegions(new(address, 1)).Unwrap().Single(region => region.Range.Contains(address)).Protection;
    }
}
