namespace AslHelp.Memory.Errors;

/// <summary>
///     Represents a module that isn't loaded in a target.
/// </summary>
/// <param name="Name">The name of the module.</param>
internal sealed record ModuleNotFoundError(
    string Name) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatModuleNotFound(Name);
}
