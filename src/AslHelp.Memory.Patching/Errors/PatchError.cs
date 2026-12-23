namespace AslHelp.Memory.Patching.Errors;

/// <summary>
///     Represents a failed call on a <see cref="PatchSession"/>.
/// </summary>
internal sealed record PatchError : ResultError
{
    private PatchError(string message)
    {
        Message = message;
    }

    /// <inheritdoc/>
    public override string Message { get; }

    /// <summary>
    ///     Creates the error for a call after <see cref="PatchSession.Dispose"/>.
    /// </summary>
    public static PatchError SessionDisposed()
    {
        return new(SR.SessionDisposed);
    }
}
