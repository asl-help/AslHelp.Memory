using AslHelp.Memory.Remote.Win32;
using NUnit.Framework;
using System.Runtime.InteropServices;
using Windows.Win32.System.SystemInformation;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
public class ProcessMachineTests
{
    // A WOW64 process on a 64-bit system runs x86 code.
    [Test]
    public void FromWow64Flag_Wow64On64BitSystem_ReturnsI386()
    {
        Assert.That(ProcessMachine.FromWow64Flag(true, true), Is.EqualTo(IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386));
    }

    // A process outside WOW64 on a 64-bit system runs x64 code.
    [Test]
    public void FromWow64Flag_NativeOn64BitSystem_ReturnsAmd64()
    {
        Assert.That(ProcessMachine.FromWow64Flag(false, true), Is.EqualTo(IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_AMD64));
    }

    // A process outside WOW64 reports the UNKNOWN process machine and runs the native machine.
    [Test]
    public void FromWow64Machines_UnknownProcessMachine_ReturnsNativeMachine()
    {
        Assert.That(
            ProcessMachine.FromWow64Machines(IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_UNKNOWN, IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARM64),
            Is.EqualTo(IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARM64));
    }

    // A WOW64 process runs its own machine instead of the native machine.
    [Test]
    public void FromWow64Machines_Wow64ProcessMachine_ReturnsProcessMachine()
    {
        Assert.That(
            ProcessMachine.FromWow64Machines(IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386, IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_AMD64),
            Is.EqualTo(IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386));
    }

    // Each machine Windows runs processes on maps to its member of Architecture.
    [TestCase((ushort)IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_I386, Architecture.X86)]
    [TestCase((ushort)IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_AMD64, Architecture.X64)]
    [TestCase((ushort)IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARMNT, Architecture.Arm)]
    [TestCase((ushort)IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_ARM64, Architecture.Arm64)]
    public void ToArchitecture_MappedMachine_ReturnsItsArchitecture(ushort machine, Architecture expected)
    {
        Assert.That(ProcessMachine.ToArchitecture((IMAGE_FILE_MACHINE)machine), Is.EqualTo(expected));
    }

    // A machine without a member of Architecture maps to nothing.
    [Test]
    public void ToArchitecture_Itanium_ReturnsNull()
    {
        Assert.That(ProcessMachine.ToArchitecture(IMAGE_FILE_MACHINE.IMAGE_FILE_MACHINE_IA64), Is.Null);
    }
}
