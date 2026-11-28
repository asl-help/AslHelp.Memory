namespace AslHelp.Memory.Watching;

/// <summary>
///     Specifies what happens to a watcher's values when a read fails.
/// </summary>
public enum FailAction
{
    /// <summary>
    ///     Resets both values to their defaults, so the next successful read fills them and doesn't count as a change.
    /// </summary>
    Clear,

    /// <summary>
    ///     Keeps the values from the last successful read.
    /// </summary>
    /// <remarks>
    ///     <see cref="Watcher.Changed"/> is <see langword="false"/> after a failed read, but <c>Old</c> and
    ///     <c>Current</c> keep their last values, so a comparison of the two still sees the last change.
    /// </remarks>
    KeepOld,
}
