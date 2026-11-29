using System.Collections.Generic;

namespace AslHelp.Memory;

/// <summary>
///     Defines a listing of the modules loaded in a target's memory.
/// </summary>
public interface IMemoryModuleProvider
{
    /// <summary>
    ///     Gets the module of the target's executable, or the error of the lookup.
    /// </summary>
    Result<MemoryModule> MainModule { get; }

    /// <summary>
    ///     Gets the modules currently loaded in the target.
    /// </summary>
    /// <returns>
    ///     The modules, or the error of the listing.
    /// </returns>
    Result<IReadOnlyList<MemoryModule>> GetModules();
}
