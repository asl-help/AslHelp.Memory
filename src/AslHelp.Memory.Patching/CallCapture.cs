using AslHelp.Memory.Patching.Errors;
using AslHelp.Memory.Patching.Stubs;

namespace AslHelp.Memory.Patching;

/// <summary>
///     Represents the arguments of the latest call of a function since <see cref="PatchSession.CaptureCalls"/> patched it.
/// </summary>
public sealed class CallCapture
{
    private readonly RecordReader<CapturedCall> _reader;

    internal CallCapture(IMemoryBytes memory, Address record, CaptureLayout layout)
    {
        _reader = new(memory, record, layout.ValuesSize, (number, values) => new(number, values, layout));
    }

    /// <summary>
    ///     Reads the arguments of the latest call.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The result is the same instance until the function is called again.
    ///     </para>
    ///     <para>
    ///         The <see cref="PatchSession"/> releases the arguments when it is disposed. A read after that can fail or return
    ///         other values.
    ///     </para>
    /// </remarks>
    /// <returns>
    ///     The call, or <see langword="null"/> if there was none since the patch. A <see cref="CaptureInProgressError"/> if
    ///     calls kept writing the arguments during the read, or the error of the read.
    /// </returns>
    public Result<CapturedCall?> ReadCall()
    {
        return _reader.Read();
    }
}
