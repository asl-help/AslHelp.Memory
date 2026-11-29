using AslHelp.Memory.Pe;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents the step that finds a named export of the module the route starts at.
/// </summary>
/// <remarks>
///     The step ignores the address before it, so it can only run first.
/// </remarks>
/// <param name="Name">The name of the export, such as <c>mono_get_root_domain</c>.</param>
/// <param name="Offset">The number of bytes to add to the address of the export.</param>
internal sealed record ExportStep(
    string Name,
    int Offset) : AddressStep(Offset)
{
    /// <inheritdoc/>
    public override Result<Address> Resolve(IMemoryReader reader, MemoryModule module, Address from)
    {
        return reader.FindExport(module, Name);
    }
}
