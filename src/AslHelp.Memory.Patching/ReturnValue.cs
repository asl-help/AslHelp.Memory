namespace AslHelp.Memory.Patching;

/// <summary>
///     Describes where <see cref="PatchSession.CaptureReturns"/> finds the return value of a function and how many bytes it
///     copies.
/// </summary>
public sealed class ReturnValue
{
    private ReturnValue(ReturnSource source, int size)
    {
        Source = source;
        Size = size;
    }

    /// <summary>
    ///     Gets the number of bytes to copy.
    /// </summary>
    public int Size { get; }

    /// <summary>
    ///     Gets the kind of place the return value is in.
    /// </summary>
    internal ReturnSource Source { get; }

    /// <summary>
    ///     Describes a return value in <c>xmm0</c>, such as a <see langword="float"/> in an x64 process.
    /// </summary>
    /// <param name="size">The number of bytes, at most 16.</param>
    /// <returns>
    ///     The return value.
    /// </returns>
    public static ReturnValue InFloatRegister(int size)
    {
        return new(ReturnSource.FloatRegister, size);
    }

    /// <summary>
    ///     Describes a return value in <c>rax</c>, or <c>eax</c> in an x86 process, such as an <see langword="int"/> or a
    ///     pointer.
    /// </summary>
    /// <remarks>
    ///     An x86 function returns the upper half of a value with more than 4 bytes in <c>edx</c>, which is copied too.
    /// </remarks>
    /// <param name="size">The number of bytes, at most 8.</param>
    /// <returns>
    ///     The return value.
    /// </returns>
    public static ReturnValue InRegister(int size)
    {
        return new(ReturnSource.Register, size);
    }

    /// <summary>
    ///     Describes a return value in <c>st0</c>, where most x86 functions return a <see langword="float"/> or a
    ///     <see langword="double"/>.
    /// </summary>
    /// <param name="size">The number of bytes to convert the value to, 4 or 8.</param>
    /// <returns>
    ///     The return value.
    /// </returns>
    public static ReturnValue OnFloatStack(int size)
    {
        return new(ReturnSource.FloatStack, size);
    }

    /// <summary>
    ///     Formats the return value as its place and its size, such as <c>rax, 4 bytes</c>.
    /// </summary>
    /// <returns>
    ///     The text.
    /// </returns>
    public override string ToString()
    {
        string place = Source switch
        {
            ReturnSource.FloatRegister => "xmm0",
            ReturnSource.FloatStack => "st0",
            _ => "rax"
        };
        return $"{place}, {Size} bytes";
    }
}
