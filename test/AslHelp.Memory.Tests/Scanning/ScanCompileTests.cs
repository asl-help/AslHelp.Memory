#if NET
using AslHelp.Memory.Scanning;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;
using System;
using System.IO;
using System.Linq;

namespace AslHelp.Memory.Tests.Scanning;

[TestFixture]
public class ScanCompileTests
{
    // A step that needs a memory doesn't convert to a step of a buffer scan, so the call doesn't compile.
    [Test]
    public void Buffer_AMemoryStep_FailsWithCS0029()
    {
        string[] errors = Compile("_ = Scan.Buffer(bytes, [ScanStep.Forward(\"AA\"), ScanStep.Read(ScanRead.Global)]);");

        Assert.That(errors, Is.EqualTo(["CS0029"]));
    }

    // A custom step typed for a memory doesn't convert to a step of a buffer scan either.
    [Test]
    public void Buffer_ACustomMemoryStep_FailsWithCS0029()
    {
        string[] errors = Compile("IScanStep<IMemory> custom = null!; _ = Scan.Buffer(bytes, [custom]);");

        Assert.That(errors, Is.EqualTo(["CS0029"]));
    }

    // A step that only needs bytes converts to a step of a memory scan, also from a kept array.
    [Test]
    public void Memory_ABufferStep_Compiles()
    {
        string[] errors = Compile(
            """
            _ = Scan.Memory(memory, range, [ScanStep.Forward("AA"), ScanStep.Read(ScanRead.Global)]);
            IScanStep<IMemoryBytes>[] kept = [ScanStep.Forward("AA")];
            _ = Scan.Memory(memory, range, kept);
            """);

        Assert.That(errors, Is.Empty);
    }

    // Returns the ids of the errors of a method body that has bytes, memory and range in scope.
    private static string[] Compile(string body)
    {
        string source =
            $$"""
            using AslHelp.Memory;
            using AslHelp.Memory.Scanning;
            using System;

            internal static class Probe
            {
                internal static void Run(ReadOnlyMemory<byte> bytes, IMemory memory, MemoryRange range)
                {
                    {{body}}
                }
            }
            """;

        // Takes the references from the running framework, as the source generator tests of dotnet/runtime do.
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Append(typeof(Scan).Assembly.Location)
            .Append(typeof(Result).Assembly.Location)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            "Probe",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        return [.. compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id)];
    }
}
#endif
