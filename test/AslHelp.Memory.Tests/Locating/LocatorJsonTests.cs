using AslHelp.Memory.Locating;
using AslHelp.Memory.Tests.Pe;
using NUnit.Framework;
using System;
using System.Buffers.Binary;
using System.Text.Json;

namespace AslHelp.Memory.Tests.Locating;

[TestFixture]
public class LocatorJsonTests
{
    private const string SceneManager = """
        {
          "SceneManager_Get_Custom_PropSceneCount": [
            { "forward": [
                "48 8B 05 ????????",  // mov rax, [sceneManager]
                "8B 40 18",           // mov eax, [rax+0x18]
                "C3"                  // ret
              ], "offset": 3 },
            { "read": "global" }
          ]
        }
        """;

    private static readonly Address _base = new(0x400000);

    private static readonly JsonSerializerOptions _options = new() { ReadCommentHandling = JsonCommentHandling.Skip };

    // The readme's example joins the pieces of its signature and reads the global the instruction references.
    [Test]
    public void Deserialize_ReadmeExample_LocatesTheGlobal()
    {
        var memory = Memory(0x10, [0x48, 0x8B, 0x05, 0x20, 0x00, 0x00, 0x00, 0x8B, 0x40, 0x18, 0xC3]);

        Assert.That(Locate(SceneManager, memory).Unwrap(), Is.EqualTo(_base + 0x17 + 0x20));
    }

    // The routes are tried in the order of the document, and a failure names each of them.
    [Test]
    public void Deserialize_SeveralRoutes_TriesEachInOrder()
    {
        var memory = Memory(0x10, [0x91]);

        var located = Locate("""{ "2021.3 release": [ { "forward": "90" } ], "2021.3 master": [ { "forward": "92" } ] }""", memory);

        Assert.That(located.Error!.Message, Does.Contain("'2021.3 release': Step 1").And.Contain("'2021.3 master': Step 1"));
    }

    // A JSON number reads the same as a hex string, which can be negative.
    [TestCase("""{ "a": [ { "offset": 16 } ] }""")]
    [TestCase("""{ "a": [ { "offset": "0x10" } ] }""")]
    [TestCase("""{ "a": [ { "offset": "0x20" }, { "offset": "-0x10" } ] }""")]
    public void Deserialize_DecimalOrHexOffset_ReadsTheSame(string json)
    {
        var memory = Memory(0x00, []);

        Assert.That(Locate(json, memory).Unwrap(), Is.EqualTo(_base + 0x10));
    }

    // A number reaches both ends of a 32-bit integer, as a JSON number and as a hex string in either case.
    [TestCase("2147483647")]
    [TestCase("-2147483648")]
    [TestCase("\"0x7fffffff\"")]
    [TestCase("\"-0x80000000\"")]
    public void Deserialize_AnOffsetAtTheEndOfTheRange_Reads(string offset)
    {
        Assert.That(() => Parse($$"""{ "a": [ { "offset": {{offset}} } ] }"""), Throws.Nothing);
    }

    // Decimal text in a string, a fraction and an exponent fail, and so does a value past a 32-bit integer.
    [TestCase("\"16\"", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("\"-16\"", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("\"1.6e1\"", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("\"0X10\"", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("\" 0x10\"", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("\"0x\"", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("\"0x-10\"", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("true", "has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("16.0", "has to be written without a fraction or an exponent")]
    [TestCase("1.6e1", "has to be written without a fraction or an exponent")]
    [TestCase("2147483648", "doesn't fit a 32-bit integer")]
    [TestCase("\"0xFFFFFFFF\"", "doesn't fit a 32-bit integer")]
    [TestCase("\"-0x80000001\"", "doesn't fit a 32-bit integer")]
    public void Deserialize_AnOffsetInAnotherForm_Throws(string offset, string message)
    {
        Assert.That(
            () => Parse($$"""{ "a": [ { "offset": {{offset}} } ] }"""),
            Throws.InstanceOf<JsonException>().With.Message.Contains($"'offset' {message}"));
    }

    // A forward step with a window takes the first match in the window and adds its offset.
    [Test]
    public void Deserialize_ForwardWithin_SearchesTheWindow()
    {
        var memory = Memory(0x08, [0x90]);
        memory.Write(_base + 0x20, [0x90]).Unwrap();

        var located = Locate("""{ "a": [ { "offset": 4 }, { "forward": "90", "within": "0x30", "offset": 1 } ] }""", memory);

        Assert.That(located.Unwrap(), Is.EqualTo(_base + 0x09));
    }

    // A backward step with a window takes the last match in the window.
    [Test]
    public void Deserialize_BackwardWithin_SearchesTheWindowBehind()
    {
        var memory = Memory(0x08, [0x90]);
        memory.Write(_base + 0x20, [0x90]).Unwrap();

        var located = Locate("""{ "a": [ { "offset": "0x30" }, { "backward": "90", "within": "0x30" } ] }""", memory);

        Assert.That(located.Unwrap(), Is.EqualTo(_base + 0x20));
    }

    // A backward step without a window searches the whole module.
    [Test]
    public void Deserialize_BackwardWithoutWithin_SearchesTheModule()
    {
        var memory = Memory(0x08, [0x90]);

        Assert.That(Locate("""{ "a": [ { "backward": "90" } ] }""", memory).Unwrap(), Is.EqualTo(_base + 0x08));
    }

    // A backward step without a window fails with both addresses when 2 matches disagree.
    [Test]
    public void Deserialize_BackwardWithoutWithinOnMatchesThatDisagree_FailsWithBoth()
    {
        var memory = Memory(0x08, [0x90]);
        memory.Write(_base + 0x20, [0x90]).Unwrap();

        var located = Locate("""{ "a": [ { "backward": "90" } ] }""", memory);

        Assert.That(located.Error!.Message, Does.Contain("0x400008").And.Contain("0x400020"));
    }

    // A window above 16 MiB is read and searched like any other window.
    [Test]
    public void Deserialize_WithinAbove16MiB_Searches()
    {
        var memory = Memory(0x08, [0x90]);

        Assert.That(Locate("""{ "a": [ { "forward": "90", "within": "0x1000001" } ] }""", memory).Unwrap(), Is.EqualTo(_base + 0x08));
    }

    // A window of 0 bytes is read and doesn't find anything.
    [Test]
    public void Deserialize_WithinZero_FindsNothing()
    {
        var memory = Memory(0x08, [0x90]);

        var located = Locate("""{ "a": [ { "forward": "90", "within": 0 } ] }""", memory);

        Assert.That(located.Error!.Message, Does.Contain("isn't in the 0 bytes from 0x400000"));
    }

    // A displacement read counts from the end of the instruction, after the trailing bytes.
    [Test]
    public void Deserialize_DisplacementReadWithTrailing_CountsFromTheInstructionEnd()
    {
        var memory = Memory(0x20, [0xE8, 0x10, 0x00, 0x00, 0x00, 0x00]);

        var located = Locate("""{ "a": [ { "forward": "E8", "offset": 1 }, { "read": "displacement", "trailing": 1 } ] }""", memory);

        Assert.That(located.Unwrap(), Is.EqualTo(_base + 0x21 + 5 + 0x10));
    }

    // An explicit 0 and a hex string set the trailing bytes of a displacement read.
    [TestCase("0", 0)]
    [TestCase("\"0x1\"", 1)]
    public void Deserialize_DisplacementReadWithTrailingValue_ReadsTheCount(string trailingJson, int trailing)
    {
        var memory = Memory(0x20, [0xE8, 0x10, 0x00, 0x00, 0x00, 0x00]);

        var located = Locate($$"""{ "a": [ { "forward": "E8", "offset": 1 }, { "read": "displacement", "trailing": {{trailingJson}} } ] }""", memory);

        Assert.That(located.Unwrap(), Is.EqualTo(_base + 0x21 + 4 + trailing + 0x10));
    }

    // A global read adds the trailing bytes after the operand, as cmp byte ptr [rip+x], 0 has 1 of them.
    [Test]
    public void Deserialize_GlobalReadWithTrailing_CountsTheBytesAfterTheOperand()
    {
        var memory = Memory(0x20, [0x80, 0x3D, 0x10, 0x00, 0x00, 0x00, 0x00]);

        var located = Locate("""{ "a": [ { "forward": "80 3D", "offset": 2 }, { "read": "global", "trailing": 1 } ] }""", memory);

        Assert.That(located.Unwrap(), Is.EqualTo(_base + 0x22 + 4 + 1 + 0x10));
    }

    // A pointer read takes a negative offset as a JSON number.
    [Test]
    public void Deserialize_PointerReadWithANegativeOffset_MovesBack()
    {
        byte[] pointer = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(pointer, 0xDEAD0);
        var memory = Memory(0x10, pointer);

        var located = Locate("""{ "a": [ { "offset": "0x10" }, { "read": "pointer", "offset": -16 } ] }""", memory);

        Assert.That(located.Unwrap(), Is.EqualTo(new Address(0xDEAC0)));
    }

    // An export step finds the export and adds its offset.
    [Test]
    public void Deserialize_ExportStep_FindsTheExport()
    {
        var image = PeImage.Create(true, ["Alpha", "Beta"]);
        BufferMemory memory = new(_base, image.Bytes, MemoryLayouts.X64);

        var located = Locate("""{ "a": [ { "export": "Beta", "offset": 2 } ] }""", memory);

        Assert.That(located.Unwrap(), Is.EqualTo(_base + image.GetFunctionRva("Beta") + 2));
    }

    // The error of an invalid step includes the name of its route.
    [Test]
    public void Deserialize_InvalidStep_NamesTheRoute()
    {
        Assert.That(
            () => Parse("""{ "release": [ { "jump": "48" } ] }"""),
            Throws.InstanceOf<JsonException>().With.Message.Contains("The route 'release' is invalid.").And.Message.Contains("'jump'"));
    }

    // Each malformed document fails with its own message.
    [TestCase("""[ { "forward": "48 8B 0D" } ]""", "named routes")]
    [TestCase("""{ "a": [] }""", "at least 1 step")]
    [TestCase("""{}""", "at least 1 route")]
    [TestCase("""{ "a": "48" }""", "The route 'a' has to be an array of steps")]
    [TestCase("""{ "a": [ { "offset": 0 } ], "a": [ { "offset": 1 } ] }""", "2 routes are named 'a'")]
    [TestCase("""{ "a": [ { "export": "x", "read": "pointer" } ] }""", "2 steps")]
    [TestCase("""{ "a": [ { "within": "0x40" } ] }""", "needs 1 key")]
    [TestCase("""{ "a": [ { "read": "pointer", "trailing": 1 } ] }""", "doesn't take 'trailing'. Only 'global' and 'displacement'")]
    [TestCase("""{ "a": [ { "export": "x", "trailing": 1 } ] }""", "doesn't take 'trailing'")]
    [TestCase("""{ "a": [ { "read": "global", "size": 4 } ] }""", "'size' isn't a step or a step setting")]
    [TestCase("""{ "a": [ { "read": "absolute" } ] }""", "global, displacement or pointer")]
    [TestCase("""{ "a": [ { "read": "branch" } ] }""", "global, displacement or pointer")]
    [TestCase("""{ "a": [ { "forward": "48 8B 0", "within": 64 } ] }""", "isn't a signature")]
    [TestCase("""{ "a": [ { "forward": [], "within": 64 } ] }""", "empty array")]
    [TestCase("""{ "a": [ { "forward": "48", "within": -1 } ] }""", "Write 0 or more")]
    [TestCase("""{ "a": [ { "export": "x", "within": 64 } ] }""", "doesn't take 'within'")]
    [TestCase("""{ "a": [ { "offset": 1, "offset": 2 } ] }""", "The step has 'offset' twice")]
    [TestCase("""{ "a": [ { "forward": "90", "forward": "91" } ] }""", "The step has 'forward' twice")]
    [TestCase("""{ "a": [ { "forward": "48", "within": 4, "within": 8 } ] }""", "The step has 'within' twice")]
    [TestCase("""{ "a": [ { "read": "global", "trailing": -1 } ] }""", "'trailing' of the 'global' read is -1")]
    [TestCase("""{ "a": [ { "read": "displacement", "trailing": -1 } ] }""", "'trailing' of the 'displacement' read is -1")]
    [TestCase("""{ "a": [ { "offset": "10h" } ] }""", "'offset' has to be a number or a '0x' or '-0x' hex string")]
    [TestCase("""{ "a": [ { "offset": "0x80000000" } ] }""", "'offset' doesn't fit a 32-bit integer")]
    [TestCase("""{ "a": [ "48" ] }""", "A step has to be an object")]
    [TestCase("""{ "a": [ { "export": 5 } ] }""", "'export' has to be a string")]
    [TestCase("""{ "a": [ { "forward": 5 } ] }""", "'forward' has to be a signature string")]
    [TestCase("42", "A locator has to be an object")]
    [TestCase("""{ "a": [ { "read": "pointer" }, { "export": "x" } ] }""", "Step 2 of the route 'a'")]
    [TestCase("""{ "a": [ { "read": "pointer" }, { "forward": "48" } ] }""", "has to be the first step")]
    [TestCase("""{ "a": [ { "offset": 1 }, { "offset": 2 }, { "backward": "48" } ] }""", "Step 3 of the route 'a'")]
    [TestCase("""{ "a": [ { "offset": 1 }, { "offset": 2 }, { "export": "x" } ] }""", "Step 3 of the route 'a'")]
    public void Deserialize_MalformedDocument_Throws(string json, string message)
    {
        Assert.That(() => Parse(json), Throws.InstanceOf<JsonException>().With.Message.Contains(message));
    }

    // A locator is only read from JSON.
    [Test]
    public void Serialize_ALocator_Throws()
    {
        var locator = Parse("""{ "a": [ { "offset": 0 } ] }""");

        Assert.That(() => JsonSerializer.Serialize(locator), Throws.InstanceOf<NotSupportedException>());
    }

    private static MemoryLocator Parse(string json)
    {
        return JsonSerializer.Deserialize<MemoryLocator>(json, _options)!;
    }

    private static Result<Address> Locate(string json, BufferMemory memory)
    {
        return Parse(json).Locate(memory, new MemoryModule("test.dll", null, memory.Range));
    }

    private static BufferMemory Memory(int at, byte[] code)
    {
        byte[] bytes = new byte[0x40];
        code.CopyTo(bytes, at);

        return new(_base, bytes, MemoryLayouts.X64);
    }
}
