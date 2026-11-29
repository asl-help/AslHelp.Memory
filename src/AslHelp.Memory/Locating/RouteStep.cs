namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents one step of a <see cref="LocatorRoute"/>.
/// </summary>
/// <remarks>
///     A <see cref="ModuleSearchStep"/> can only run first and is the one step that reaches several addresses. Every
///     other step derives from <see cref="AddressStep"/>.
/// </remarks>
/// <param name="Offset">The number of bytes to add to each address the step reaches, negative to move back.</param>
internal abstract record RouteStep(
    int Offset);

/// <summary>
///     Represents a route step that turns the address the previous step reached into the next one.
/// </summary>
/// <param name="Offset">The number of bytes to add to the address the step reaches, negative to move back.</param>
internal abstract record AddressStep(
    int Offset) : RouteStep(Offset)
{
    /// <summary>
    ///     Resolves the address the previous step reached into the next one, before the offset is added.
    /// </summary>
    /// <param name="reader">The memory to read from.</param>
    /// <param name="module">The module the route starts at.</param>
    /// <param name="from">The address the previous step reached, or the base of the module for the first step.</param>
    /// <returns>
    ///     The next address, or the reason the step didn't reach one.
    /// </returns>
    public abstract Result<Address> Resolve(IMemoryReader reader, MemoryModule module, Address from);
}
