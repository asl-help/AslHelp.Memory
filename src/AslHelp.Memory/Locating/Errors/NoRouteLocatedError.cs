using System.Collections.Generic;

namespace AslHelp.Memory.Locating.Errors;

/// <summary>
///     Represents a locator whose routes all failed.
/// </summary>
/// <param name="Failures">The failure of each route, with the name of the route.</param>
internal sealed record NoRouteLocatedError(
    IReadOnlyList<string> Failures) : ResultError
{
    /// <inheritdoc/>
    public override string Message => SR.FormatLocatorNoRouteLocated(string.Join(" ", Failures));
}
