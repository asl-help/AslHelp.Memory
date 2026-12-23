using System;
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
    ///     The return value of the function that <see cref="WriteFunction"/> writes.
    /// </summary>
    public const int ReturnValue = 42;

    private const int Size = 0x1000;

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

    private static byte[] LoadRax(bool is32Bit, Address value)
    {
        return is32Bit
            ? [0xB8, .. BitConverter.GetBytes((uint)value.Value)]  // mov eax, value
            : [0x48, 0xB8, .. BitConverter.GetBytes(value.Value)]; // mov rax, value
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
