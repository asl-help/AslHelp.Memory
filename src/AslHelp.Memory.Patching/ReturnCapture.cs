using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents the return value of the latest finished call of a function since
///     <see cref="PatchSession.CaptureReturns"/> patched it.
/// </summary>
public sealed class ReturnCapture
{
    private readonly RecordReader<CapturedReturn> _reader;

    internal ReturnCapture(IMemoryBytes memory, Address record, ReturnCaptureLayout layout)
    {
        _reader = new(memory, record, layout.Value.Size, (number, bytes) => new(number, bytes, layout.PointerSize));
    }

    /// <summary>
    ///     Reads the return value of the latest finished call.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The result is the same instance until the function returns again.
    ///     </para>
    ///     <para>
    ///         A call that runs while the <see cref="PatchSession"/> is disposed still writes its return value.
    ///     </para>
    /// </remarks>
    /// <returns>
    ///     The return value, or <see langword="null"/> if no call has finished since the patch. A
    ///     <see cref="CaptureInProgressError"/> if calls kept writing the return value during the read, or the error of the
    ///     read.
    /// </returns>
    public Result<CapturedReturn?> ReadReturn()
    {
        return _reader.Read();
    }
}
