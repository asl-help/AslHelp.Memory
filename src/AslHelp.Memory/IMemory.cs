namespace AslHelp.Memory;

/// <summary>
///     Defines the raw bytes of a target's memory together with the layout that decodes them.
/// </summary>
public interface IMemory : IMemoryBytes
{
    /// <summary>
    ///     Gets the layout that decodes the values of the memory.
    /// </summary>
    MemoryLayout Layout { get; }
}
