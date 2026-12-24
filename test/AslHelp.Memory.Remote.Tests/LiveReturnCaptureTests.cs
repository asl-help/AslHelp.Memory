using AslHelp.Memory.Patching;
using AslHelp.Memory.Patching.Errors;
using NUnit.Framework;
using System;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using static AslHelp.Memory.Remote.Tests.ReturnTarget;

namespace AslHelp.Memory.Remote.Tests;

[TestFixture]
[Platform("Win")]
[SupportedOSPlatform("windows")]
public class LiveReturnCaptureTests
{
    private static readonly float[] _floats = [1.5f, 2.5f, 3.5f, 4.5f];

    // There is no value before the first call has finished. The second call replaces the value of the first.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_AfterACall_ReadsTheReturnValue(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteArgumentReturner(child);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        var before = capture.ReadReturn().Unwrap();
        uint firstExitCode = Call(child, is32Bit, function, 42);
        var first = capture.ReadReturn().Unwrap();
        uint secondExitCode = Call(child, is32Bit, function, 43);
        var second = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Null);
            Assert.That(first?.Number, Is.EqualTo(1));
            Assert.That(first?.Read<int>(), Is.EqualTo(42));
            Assert.That(second?.Number, Is.EqualTo(2));
            Assert.That(second?.Read<int>(), Is.EqualTo(43));
            Assert.That(firstExitCode, Is.EqualTo(42));
            Assert.That(secondExitCode, Is.EqualTo(43));
        }
    }

    // Each thread returns to its own caller with its own value. Both halves of a value come from the same call, even when 2
    // threads return at the same moment or a call returns during a read.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_CallsFromSeveralThreadsAtOnce_NeverMixesValues(bool is32Bit)
    {
        const int Calls = 10_000;
        const int Threads = 4;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteSlowFunction(child, is32Bit);
        using PatchSession session = new(child.Memory);
        ReturnCapture[] captures =
        [
            session.CaptureReturns(function, ReturnValue.InRegister(8)).Unwrap(),
            session.CaptureReturns(function, ReturnValue.InFloatRegister(8)).Unwrap()
        ];
        var counter = session.CountCalls(function).Unwrap();
        CodeThread[] threads =
        [
            .. Enumerable.Range(1, Threads)
                .Select(id => CaptureTarget.CreateRegisters(rcx: (ulong)id))
                .Select(registers => CodeFunctions.WriteArgumentCaller(child, is32Bit, function, registers, [], [], Calls))
                .ToArray()
                .Select(caller => CodeThread.Start(child.Process, caller))
        ];

        ulong[] lastNumbers = new ulong[captures.Length];
        int captured = 0;
        bool hasEnded = SpinWait.SpinUntil(
            () =>
            {
                bool isLast = counter.ReadCount().Unwrap() == Calls * Threads;
                for (int i = 0; i < captures.Length; i++)
                {
                    if (!captures[i].ReadReturn().TryUnwrap(out var result, out var error))
                    {
                        Assert.That(error, Is.TypeOf<CaptureInProgressError>());
                        continue;
                    }

                    if (result is null)
                    {
                        continue;
                    }

                    ulong value = result.Read<ulong>();
                    using (Assert.EnterMultipleScope())
                    {
                        Assert.That(value & uint.MaxValue, Is.InRange(1, Threads));
                        Assert.That(value >> 32, Is.EqualTo(value & uint.MaxValue));
                        Assert.That(result.Number, Is.InRange(Math.Max(lastNumbers[i], 1), Calls * Threads));
                    }

                    captured += result.Number == lastNumbers[i] ? 0 : 1;
                    lastNumbers[i] = result.Number;
                }

                return isLast;
            },
            TimeSpan.FromSeconds(30));
        uint[] exitCodes = [.. threads.Select(thread => thread.WaitForExit())];
        foreach (var thread in threads)
        {
            thread.Dispose();
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(hasEnded, Is.True);
            Assert.That(exitCodes, Is.EqualTo(Enumerable.Range(1, Threads)));
            Assert.That(captured, Is.GreaterThan(captures.Length));
        }
    }

    // An x86 function returns a 64-bit integer in 2 registers.
    [Test]
    public void CaptureReturns_EightBytesInEdxEax_ReadsBothHalves()
    {
        using var child = FixtureChild.Start32Bit();
        byte[] code =
        [
            0xB8, 0x08, 0x07, 0x06, 0x05, // mov eax, 0x5060708
            0xBA, 0x04, 0x03, 0x02, 0x01, // mov edx, 0x1020304
            0xC3                          // ret
        ];
        var function = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(8)).Unwrap();

        _ = Call(child, is32Bit: true, function, 0);
        var result = capture.ReadReturn().Unwrap();

        Assert.That(result?.Read<ulong>(), Is.EqualTo(0x0102_0304_0506_0708));
    }

    // The register has 16 bytes, for example for a vector of 4 floats.
    [TestCase(false, 4)]
    [TestCase(false, 8)]
    [TestCase(false, 16)]
    [TestCase(true, 4)]
    [TestCase(true, 8)]
    [TestCase(true, 16)]
    public void CaptureReturns_FloatInXmm0_ReadsTheFloat(bool is32Bit, int size)
    {
        byte[] vector = [.. _floats.SelectMany(BitConverter.GetBytes)];
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            .. CodeFunctions.LoadRax(is32Bit, CodeFunctions.Write(child, vector)),
            0x0F, 0x10, 0x00, // movups xmm0, [rax]
            0xC3              // ret
        ];
        var function = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InFloatRegister(size)).Unwrap();

        _ = Call(child, is32Bit, function, 0);
        var result = capture.ReadReturn().Unwrap();

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result!.Read<float>(), Is.EqualTo(1.5f));
            Assert.That(result.Bytes.ToArray(), Is.EqualTo(vector.Take(size)));
        }
    }

    // The copy has the size of the capture. The caller still gets the value in st0 with its full precision.
    [TestCase(false, 4)]
    [TestCase(false, 8)]
    [TestCase(true, 4)]
    [TestCase(true, 8)]
    public void CaptureReturns_FloatOnTheX87Stack_ReadsTheFloat(bool is32Bit, int size)
    {
        const double Value = 1.1;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            .. CodeFunctions.LoadRax(is32Bit, CodeFunctions.Write(child, BitConverter.GetBytes(Value))),
            0xDD, 0x00, // fld qword [rax]
            0xC3        // ret
        ];
        byte[] after =
        [
            0x50,             // push rax
            0x50,             // push rax
            0xDD, 0x1C, 0x24, // fstp qword [rsp]
            0x58,             // pop rax
            0x59              // pop rcx
        ];
        var function = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.OnFloatStack(size)).Unwrap();

        uint exitCode = Call(child, is32Bit, function, 0, after);
        var result = capture.ReadReturn().Unwrap();

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(
                result!.Bytes.ToArray(),
                Is.EqualTo(size == sizeof(float) ? BitConverter.GetBytes((float)Value) : BitConverter.GetBytes(Value)));
            Assert.That(exitCode, Is.EqualTo(BitConverter.ToUInt32(BitConverter.GetBytes(Value), 0)));
        }
    }

    // Every nested call returns to its own caller. The outermost call is the last one to finish.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_FunctionThatCallsItself_ReadsTheOutermostValue(bool is32Bit)
    {
        const int Depth = 3;

        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            0x51,                         // push rcx
            0xFF, 0xC9,                   // dec ecx
            0x7E, 0x05,                   // jle over the call
            0xE8, 0xF6, 0xFF, 0xFF, 0xFF, // call to the start
            0x58,                         // pop rax (the ecx of this call)
            0xC3                          // ret
        ];
        var function = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        uint exitCode = Call(child, is32Bit, function, Depth);
        var result = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(Depth));
            Assert.That(result?.Number, Is.EqualTo(Depth));
            Assert.That(result?.Read<int>(), Is.EqualTo(Depth));
        }
    }

    // An x86 function can remove its arguments from the stack, so the stack pointer doesn't lead back to the place of the
    // return address.
    [Test]
    public void CaptureReturns_FunctionThatPopsItsArguments_ReturnsToTheCaller()
    {
        using var child = FixtureChild.Start32Bit();
        byte[] code =
        [
            0x8B, 0x44, 0x24, 0x08, // mov eax, [esp + 8]
            0x90,                   // nop
            0xC2, 0x08, 0x00        // ret 8
        ];
        var function = CodeFunctions.Write(child, code);
        byte[] callerCode =
        [
            0x53,       // push ebx
            0x89, 0xE3, // mov ebx, esp
            0x6A, 0x07, // push 7
            0x6A, 0x08, // push 8
            .. CodeFunctions.LoadRax(is32Bit: true, function),
            0xFF, 0xD0, // call eax
            0x29, 0xE3, // sub ebx, esp
            0x01, 0xD8, // add eax, ebx (adds 0 when the stack is balanced)
            0x5B,       // pop ebx
            .. CodeFunctions.Return(is32Bit: true)
        ];
        var caller = CodeFunctions.Write(child, callerCode);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        using var thread = CodeThread.Start(child.Process, caller);
        uint exitCode = thread.WaitForExit();
        var result = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(7));
            Assert.That(result?.Read<int>(), Is.EqualTo(7));
        }
    }

    // A function can take arguments in registers and read a flag that its caller set.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_RegistersAndFlagsSetBeforeTheCall_ReachTheFunction(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var (start, function, _) = CodeFunctions.WriteRegisterReader(child, is32Bit);
        using PatchSession session = new(child.Memory);
        var capture = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        using var thread = CodeThread.Start(child.Process, start);
        uint exitCode = thread.WaitForExit();
        var result = capture.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(CodeFunctions.RegisterReaderResult));
            Assert.That(result?.Number, Is.EqualTo(1));
        }
    }

    // A caller can use more than the return value, such as the second register of a struct or a flag.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_RegistersAndFlagsSetBeforeTheReturn_ReachTheCaller(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        byte[] code =
        [
            0xB9, 0x00, 0x00, 0x40, 0x00, // mov ecx, 0x400000
            0x66, 0x0F, 0x6E, 0xC1,       // movd xmm0, ecx
            0xB9, 0x00, 0x00, 0x00, 0x08, // mov ecx, 0x8000000
            0x66, 0x0F, 0x6E, 0xC9,       // movd xmm1, ecx
            0xB8, 0x01, 0xD7, 0x00, 0x00, // mov eax, 0xD701
            0xB9, 0x00, 0x00, 0x00, 0x10, // mov ecx, 0x10000000
            0xBA, 0x00, 0x00, 0x02, 0x00, // mov edx, 0x20000
            0xD9, 0xE8,                   // fld1
            0x9E,                         // sahf (sets 5 flags from the 0xD7 in ah)
            0xC3                          // ret
        ];
        byte[] after =
        [
            0x9F,                   // lahf
            0x01, 0xC8,             // add eax, ecx
            0x01, 0xD0,             // add eax, edx
            0x66, 0x0F, 0x7E, 0xC1, // movd ecx, xmm0
            0x01, 0xC8,             // add eax, ecx
            0x66, 0x0F, 0x7E, 0xC9, // movd ecx, xmm1
            0x01, 0xC8,             // add eax, ecx
            0x51,                   // push rcx
            0xDB, 0x1C, 0x24,       // fistp dword [rsp]
            0x59,                   // pop rcx
            0x01, 0xC8              // add eax, ecx
        ];
        var function = CodeFunctions.Write(child, code);
        using PatchSession session = new(child.Memory);
        ReturnCapture[] captures =
        [
            session.CaptureReturns(function, ReturnValue.InRegister(8)).Unwrap(),
            session.CaptureReturns(function, ReturnValue.InFloatRegister(16)).Unwrap(),
            session.CaptureReturns(function, ReturnValue.OnFloatStack(8)).Unwrap()
        ];

        uint exitCode = Call(child, is32Bit, function, 0, after);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(0x1842_D702));
            Assert.That(captures.Select(capture => capture.ReadReturn().Unwrap()?.Number), Has.All.EqualTo(1));
        }
    }

    // Each return capture finds the return address that the one before it left and passes it on.
    [TestCase(false)]
    [TestCase(true)]
    public void CaptureReturns_TwiceAtOneEntryAndWithACaptureAndACounter_AllRead(bool is32Bit)
    {
        using var child = is32Bit ? FixtureChild.Start32Bit() : FixtureChild.Start();
        var function = WriteArgumentReturner(child);
        using PatchSession session = new(child.Memory);
        var first = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();
        var arguments = session.CaptureCalls(function, CallArgument.InRegister(Register.Rcx, 4)).Unwrap();
        var counter = session.CountCalls(function).Unwrap();
        var last = session.CaptureReturns(function, ReturnValue.InRegister(4)).Unwrap();

        _ = Call(child, is32Bit, function, 42);
        uint exitCode = Call(child, is32Bit, function, 43);
        var firstReturn = first.ReadReturn().Unwrap();
        var lastReturn = last.ReadReturn().Unwrap();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.EqualTo(43));
            Assert.That(firstReturn?.Number, Is.EqualTo(2));
            Assert.That(firstReturn?.Read<int>(), Is.EqualTo(43));
            Assert.That(lastReturn?.Number, Is.EqualTo(2));
            Assert.That(lastReturn?.Read<int>(), Is.EqualTo(43));
            Assert.That(arguments.ReadCall().Unwrap()?.Read<int>(0), Is.EqualTo(43));
            Assert.That(counter.ReadCount().Unwrap(), Is.EqualTo(2));
        }
    }

    // Writes a function that returns its ecx in both halves of 8 bytes, in rax or edx:eax and in xmm0.
    private static Address WriteSlowFunction(FixtureChild child, bool is32Bit)
    {
        // Keeps a call running for longer than a read of the record takes, so that some reads end before the next return.
        const int Spins = 100_000;

        byte[] end = is32Bit
            ? [
                0x89, 0xC8,                  // mov eax, ecx
                0x89, 0xCA,                  // mov edx, ecx
                0x66, 0x0F, 0x6E, 0xC0,      // movd xmm0, eax
                0x66, 0x0F, 0x62, 0xC0       // punpckldq xmm0, xmm0
            ]
            : [
                0x48, 0x89, 0xC8,            // mov rax, rcx
                0x48, 0xC1, 0xE0, 0x20,      // shl rax, 32
                0x48, 0x09, 0xC8,            // or rax, rcx
                0x66, 0x48, 0x0F, 0x6E, 0xC0 // movq xmm0, rax
            ];
        byte[] code =
        [
            0xB8, .. BitConverter.GetBytes(Spins), // mov eax, Spins
            0xFF, 0xC8,                            // dec eax
            0x75, 0xFC,                            // jnz to the dec
            .. end,
            0xC3                                   // ret
        ];
        return CodeFunctions.Write(child, code);
    }
}
