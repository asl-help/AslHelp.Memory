using System;
using System.Collections.Generic;
using System.Runtime.Versioning;

namespace AslHelp.Memory.Remote.Tests;

/// <summary>
///     Writes small functions into a child for tests to patch and call.
/// </summary>
/// <remarks>
///     Every function can be the start of a thread, whose exit code is then the return value.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static class CodeFunctions
{
    /// <summary>
    ///     The return value of the function from <see cref="WriteRegisterReader"/> when every register and flag reaches it.
    /// </summary>
    public const int RegisterReaderResult = 0x842_D701;

    /// <summary>
    ///     The return value of the function that <see cref="WriteFunction"/> writes.
    /// </summary>
    public const int ReturnValue = 42;

    private const int Size = 0x1000;

    /// <summary>
    ///     Encodes the instruction that loads an address into <c>rax</c>, or <c>eax</c> in a 32-bit child.
    /// </summary>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="value">The address.</param>
    /// <returns>
    ///     The bytes of the instruction.
    /// </returns>
    public static byte[] LoadRax(bool is32Bit, Address value)
    {
        return is32Bit
            ? [0xB8, .. BitConverter.GetBytes((uint)value.Value)]  // mov eax, value
            : [0x48, 0xB8, .. BitConverter.GetBytes(value.Value)]; // mov rax, value
    }

    /// <summary>
    ///     Reads a 4-byte integer.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="address">The address of the integer.</param>
    /// <returns>
    ///     The value.
    /// </returns>
    public static int ReadInt32(FixtureChild child, Address address)
    {
        byte[] bytes = new byte[sizeof(int)];
        child.Memory.Read(address, bytes).Unwrap();
        return BitConverter.ToInt32(bytes, 0);
    }

    /// <summary>
    ///     Reads where the 5-byte jump at an address goes.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="address">The address of the jump.</param>
    /// <returns>
    ///     The target of the jump.
    /// </returns>
    public static Address ReadJumpTarget(FixtureChild child, Address address)
    {
        byte[] jump = new byte[5];
        child.Memory.Read(address, jump).Unwrap();
        return address + jump.Length + BitConverter.ToInt32(jump, 1);
    }

    /// <summary>
    ///     Finds the end of the memory that a patch uses, which has to be the default 64 KB.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="address">The address of the patched function.</param>
    /// <returns>
    ///     The address after the last byte, where the first record of the session ends.
    /// </returns>
    public static Address ReadPoolEnd(FixtureChild child, Address address)
    {
        return new((ReadJumpTarget(child, address).Value | 0xFFFF) + 1);
    }

    /// <summary>
    ///     Encodes the return of a function that a thread can start with.
    /// </summary>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <returns>
    ///     The bytes of the instruction.
    /// </returns>
    public static byte[] Return(bool is32Bit)
    {
        // Removes the parameter of the thread from the stack in a 32-bit child.
        return is32Bit ? [0xC2, 4, 0] : [0xC3];
    }

    /// <summary>
    ///     Writes code to new memory of a child.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="code">The code.</param>
    /// <returns>
    ///     The address of the code.
    /// </returns>
    public static Address Write(FixtureChild child, byte[] code)
    {
        var address = child.Memory.Allocate(child.Tick, Size).Unwrap();
        child.Memory.Write(address, code).Unwrap();
        return address;
    }

    /// <summary>
    ///     Writes a function that calls another one a number of times with a value in every register but the stack pointer and
    ///     returns its last return value.
    /// </summary>
    /// <remarks>
    ///     The function to call has to leave its arguments on the stack. The slot after the last stack argument has the
    ///     address right after that slot. A 32-bit child only uses the lower halves of the first 8 values.
    /// </remarks>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="function">The address of the function to call.</param>
    /// <param name="registers">The values of the 16 general-purpose registers. The one of the stack pointer isn't used.</param>
    /// <param name="floatRegisters">The lower halves of the first <c>xmm</c> registers.</param>
    /// <param name="stack">The value of each stack slot after the return address.</param>
    /// <param name="calls">The number of calls.</param>
    /// <returns>
    ///     The address of the calling function.
    /// </returns>
    public static Address WriteArgumentCaller(
        FixtureChild child,
        bool is32Bit,
        Address function,
        ulong[] registers,
        ulong[] floatRegisters,
        ulong[] stack,
        int calls)
    {
        const int CallLength = 5;
        const int LoopLength = 6;
        const int StackPointer = 4;

        // The registers that a function has to restore before it returns. A 64-bit child also has r12 to r15.
        byte[] push = is32Bit
            ? [0x53, 0x55, 0x56, 0x57]
            : [0x53, 0x55, 0x56, 0x57, 0x41, 0x54, 0x41, 0x55, 0x41, 0x56, 0x41, 0x57];
        byte[] pop = is32Bit
            ? [0x5F, 0x5E, 0x5D, 0x5B]
            : [0x41, 0x5F, 0x41, 0x5E, 0x41, 0x5D, 0x41, 0x5C, 0x5F, 0x5E, 0x5D, 0x5B];
        List<byte> code = [.. push, 0x68, .. BitConverter.GetBytes(calls)]; // push calls

        int loopOffset = code.Count;
        code.Add(0x54);                                                     // push rsp
        for (int i = stack.Length - 1; i >= 0; i--)
        {
            code.AddRange(LoadRax(is32Bit, new Address(stack[i])));
            code.Add(0x50);                                                 // push rax
        }

        for (int i = 0; i < floatRegisters.Length; i++)
        {
            byte operand = (byte)(0xC0 | ((i & 7) << 3));
            code.AddRange(LoadRax(is32Bit, new Address(floatRegisters[i])));
            code.AddRange(is32Bit
                ? [0x66, 0x0F, 0x6E, operand]                                // movd xmm, eax
                : [0x66, (byte)(i < 8 ? 0x48 : 0x4C), 0x0F, 0x6E, operand]); // movq xmm, rax
        }

        for (int i = 0; i < (is32Bit ? 8 : 16); i++)
        {
            if (i == StackPointer)
            {
                continue;
            }

            byte opcode = (byte)(0xB8 + (i & 7));
            code.AddRange(is32Bit
                ? [opcode, .. BitConverter.GetBytes(unchecked((uint)registers[i]))]               // mov r32, value
                : [(byte)(i < 8 ? 0x48 : 0x49), opcode, .. BitConverter.GetBytes(registers[i])]); // mov r64, value
        }

        var caller = child.Memory.Allocate(child.Tick, Size).Unwrap();
        int distance = (int)(function - (caller + code.Count + CallLength));
        int stackSize = (stack.Length + 1) * (is32Bit ? sizeof(uint) : sizeof(ulong));
        byte[] prefix = is32Bit ? [] : [0x48];
        code.AddRange([0xE8, .. BitConverter.GetBytes(distance)]);                   // call function
        code.AddRange([.. prefix, 0x81, 0xC4, .. BitConverter.GetBytes(stackSize)]); // add rsp, stackSize
        code.AddRange([0xFF, 0x0C, 0x24]);                                           // dec dword [rsp]

        distance = loopOffset - (code.Count + LoopLength);
        code.AddRange([0x0F, 0x85, .. BitConverter.GetBytes(distance)]);             // jnz to the push rsp
        code.AddRange([0x59, .. pop, .. Return(is32Bit)]);                           // pop rcx
        child.Memory.Write(caller, [.. code]).Unwrap();
        return caller;
    }

    /// <summary>
    ///     Writes a function that calls another one a number of times and returns its last return value.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="function">The address of the function to call.</param>
    /// <param name="calls">The number of calls.</param>
    /// <returns>
    ///     The address of the calling function.
    /// </returns>
    public static Address WriteCaller(FixtureChild child, bool is32Bit, Address function, int calls)
    {
        // dec ebx / jnz
        return WriteLoop(child, is32Bit, function, (ulong)calls, [0xFF, 0xCB, 0x75]);
    }

    /// <summary>
    ///     Writes a function that calls another one until a byte isn't 0 any more and returns its last return value.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="function">The address of the function to call.</param>
    /// <param name="stop">The address of the byte.</param>
    /// <returns>
    ///     The address of the calling function.
    /// </returns>
    public static Address WriteCallerUntil(FixtureChild child, bool is32Bit, Address function, Address stop)
    {
        // cmp byte [rbx], 0 / je
        return WriteLoop(child, is32Bit, function, stop.Value, [0x80, 0x3B, 0x00, 0x74]);
    }

    /// <summary>
    ///     Writes a function that saves a register, uses it for <see cref="ReturnValue"/> and restores it.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <returns>
    ///     The address of the function.
    /// </returns>
    public static Address WriteFunction(FixtureChild child, bool is32Bit)
    {
        byte[] code =
        [
            0x53,                       // push rbx
            0xBB, ReturnValue, 0, 0, 0, // mov ebx, 42
            0x89, 0xD8,                 // mov eax, ebx
            0x5B,                       // pop rbx
            .. Return(is32Bit)
        ];
        return Write(child, code);
    }

    /// <summary>
    ///     Writes a function that stores <see cref="ReturnValue"/> in a global with its first instruction and returns it.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="global">The address of the global.</param>
    /// <returns>
    ///     The address of the function.
    /// </returns>
    public static Address WriteGlobalWriter(FixtureChild child, bool is32Bit, Address global)
    {
        const int StoreLength = 10;

        var function = child.Memory.Allocate(child.Tick, Size).Unwrap();
        byte[] operand = is32Bit
            ? BitConverter.GetBytes((uint)global.Value)
            : BitConverter.GetBytes((int)(global - (function + StoreLength)));
        byte[] code =
        [
            0xC7, 0x05, .. operand, ReturnValue, 0, 0, 0, // mov dword [global], 42
            0xB8, ReturnValue, 0, 0, 0,                   // mov eax, 42
            .. Return(is32Bit)
        ];
        child.Memory.Write(function, code).Unwrap();
        return function;
    }

    /// <summary>
    ///     Writes a function that calls itself until the <c>ecx</c> it started with is counted down to 0.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <returns>
    ///     The address of the function.
    /// </returns>
    public static Address WriteRecursion(FixtureChild child)
    {
        byte[] code =
        [
            0xFF, 0xC9,                   // dec ecx
            0x7E, 0x05,                   // jle over the call
            0xE8, 0xF7, 0xFF, 0xFF, 0xFF, // call to the start
            0xC3                          // ret
        ];
        return Write(child, code);
    }

    /// <summary>
    ///     Writes a function that calls the function from <see cref="WriteRecursion"/>.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="function">The address of the function to call.</param>
    /// <param name="depth">How often the function runs, which includes the first call.</param>
    /// <returns>
    ///     The address of the calling function.
    /// </returns>
    public static Address WriteRecursionCaller(FixtureChild child, bool is32Bit, Address function, int depth)
    {
        byte[] code =
        [
            0xB9, .. BitConverter.GetBytes(depth), // mov ecx, depth
            .. LoadRax(is32Bit, function),
            0xFF, 0xD0,                            // call rax
            .. Return(is32Bit)
        ];
        return Write(child, code);
    }

    /// <summary>
    ///     Writes a function that adds up 4 registers and the flags and a second function that sets them and calls the first.
    /// </summary>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <returns>
    ///     The addresses of the calling function, of the function it calls and of the instruction after the call.
    /// </returns>
    public static (Address Start, Address Function, Address ReturnAddress) WriteRegisterReader(FixtureChild child, bool is32Bit)
    {
        const int CallEnd = 27;
        const int FunctionOffset = 0x40;

        var start = Write(
            child,
            [
                0x53,                                             // push rbx
                0xB8, 0x01, 0xD7, 0x00, 0x00,                     // mov eax, 0xD701
                0xBB, 0x00, 0x00, 0x02, 0x00,                     // mov ebx, 0x20000
                0xB9, 0x00, 0x00, 0x40, 0x00,                     // mov ecx, 0x400000
                0xBA, 0x00, 0x00, 0x00, 0x08,                     // mov edx, 0x8000000
                0x9E,                                             // sahf (sets 5 flags from the 0xD7 in ah)
                0xE8, FunctionOffset - CallEnd, 0x00, 0x00, 0x00, // call function
                0x5B,                                             // pop rbx
                .. Return(is32Bit)
            ]);
        var function = start + FunctionOffset;
        child.Memory
            .Write(
                function,
                [
                    0x9F,       // lahf
                    0x01, 0xD8, // add eax, ebx
                    0x01, 0xC8, // add eax, ecx
                    0x01, 0xD0, // add eax, edx
                    0xC3        // ret
                ])
            .Unwrap();
        return (start, function, start + CallEnd);
    }

    /// <summary>
    ///     Writes a function that sets a byte to 1 and then waits until another byte isn't 0 any more.
    /// </summary>
    /// <remarks>
    ///     The function only changes <c>rax</c> and the flags. A 32-bit thread can't start with it, because it leaves the
    ///     parameter of the thread on the stack.
    /// </remarks>
    /// <param name="child">The child.</param>
    /// <param name="is32Bit">Whether the child is 32-bit.</param>
    /// <param name="stop">The address of the byte to wait for.</param>
    /// <param name="started">The address of the byte to set.</param>
    /// <returns>
    ///     The address of the function.
    /// </returns>
    public static Address WriteWaiter(FixtureChild child, bool is32Bit, Address stop, Address started)
    {
        byte[] code =
        [
            .. LoadRax(is32Bit, started),
            0xC6, 0x00, 0x01, // mov byte [rax], 1
            .. LoadRax(is32Bit, stop),
            0x80, 0x38, 0x00, // cmp byte [rax], 0
            0x74, 0xFB,       // je to the cmp
            0xC3              // ret
        ];
        return Write(child, code);
    }

    // Writes a loop around a call. The condition ends with the opcode of a short branch and finds its operand in rbx.
    private static Address WriteLoop(FixtureChild child, bool is32Bit, Address function, ulong operand, byte[] condition)
    {
        byte[] start;
        byte[] call;
        byte[] end;
        if (is32Bit)
        {
            start =
            [
                0x53,                                                 // push ebx
                0xBB, .. BitConverter.GetBytes((uint)operand)         // mov ebx, operand
            ];
            call =
            [
                0x6A, 0x00,                                           // push 0
                0xB8, .. BitConverter.GetBytes((uint)function.Value), // mov eax, function
                0xFF, 0xD0                                            // call eax
            ];
            end =
            [
                0x5B                                                  // pop ebx
            ];
        }
        else
        {
            start =
            [
                0x53,                                                 // push rbx
                0x48, 0x83, 0xEC, 0x20,                               // sub rsp, 0x20
                0x48, 0xBB, .. BitConverter.GetBytes(operand)         // mov rbx, operand
            ];
            call =
            [
                0x48, 0xB8, .. BitConverter.GetBytes(function.Value), // mov rax, function
                0xFF, 0xD0                                            // call rax
            ];
            end =
            [
                0x48, 0x83, 0xC4, 0x20,                               // add rsp, 0x20
                0x5B                                                  // pop rbx
            ];
        }

        byte distance = unchecked((byte)-(call.Length + condition.Length + 1));
        return Write(child, [.. start, .. call, .. condition, distance, .. end, .. Return(is32Bit)]);
    }
}
