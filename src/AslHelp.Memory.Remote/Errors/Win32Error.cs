using System.Collections.Concurrent;
using System.ComponentModel;

namespace AslHelp.Memory.Remote.Errors;

/// <summary>
///     Represents an error code Windows gave for a call, with the system message for it.
/// </summary>
/// <remarks>
///     The message is formatted on access. Each code keeps one instance, because a read that fails every tick gives the
///     same code each time.
/// </remarks>
internal sealed record Win32Error : ResultError
{
    private static readonly ConcurrentDictionary<int, Win32Error> _errors = new();

    private Win32Error(int code)
    {
        Code = code;
    }

    /// <summary>
    ///     Gets the Win32 error code.
    /// </summary>
    public int Code { get; }

    /// <inheritdoc/>
    public override string Message => new Win32Exception(Code).Message;

    /// <summary>
    ///     Returns the error for a Win32 error code.
    /// </summary>
    public static Win32Error FromCode(int code)
    {
        return _errors.GetOrAdd(code, static code => new(code));
    }
}
