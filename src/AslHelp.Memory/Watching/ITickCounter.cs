namespace AslHelp.Memory.Watching;

/// <summary>
///     Defines a count of the ticks that have passed, so a watcher reads at most once per tick.
/// </summary>
public interface ITickCounter
{
    /// <summary>
    ///     Gets the number of ticks that have passed.
    /// </summary>
    long Value { get; }
}
