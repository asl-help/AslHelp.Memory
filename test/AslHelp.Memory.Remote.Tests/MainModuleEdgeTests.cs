using NUnit.Framework;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class MainModuleEdgeTests
{
    private FixtureChild _child = null!;

    [TearDown]
    public void TearDown()
    {
        // Skips what the test never started, because an inconclusive start leaves the field unset.
        _child?.Dispose();
    }

    // A child that already exited returns an error instead of throwing or returning a stale module.
    [Test]
    public void GetMainModule_ExitedChild_ReturnsAnError()
    {
        _child = FixtureChild.Start();
        _child.Process.StandardInput.Close();
        _child.Process.WaitForExit();

        Assert.That(_child.Memory.GetMainModule().IsErr, Is.True);
    }
}
