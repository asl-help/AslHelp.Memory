using AslHelp.Memory.Scanning;
using System.Collections.Generic;

namespace AslHelp.Memory.Locating.Errors;

/// <summary>
///     Represents a route or locator that didn't reach an address.
/// </summary>
internal sealed record LocatorError : ResultError
{
    private LocatorError(string message)
    {
        Message = message;
    }

    /// <inheritdoc/>
    public override string Message { get; }

    /// <summary>
    ///     Creates the error for a whole-module search whose matches reach different addresses.
    /// </summary>
    public static LocatorError Ambiguous(Address first, Address other)
    {
        return new(SR.FormatLocatorAmbiguous(first, other));
    }

    /// <summary>
    ///     Creates the error for a locator whose routes all failed, from each route's failure.
    /// </summary>
    public static LocatorError NoRouteLocated(IEnumerable<string> failures)
    {
        return new(SR.FormatLocatorNoRouteLocated(string.Join(" ", failures)));
    }

    /// <summary>
    ///     Creates the error for a pattern that isn't in the window before an address.
    /// </summary>
    public static LocatorError NotFoundBefore(ScanPattern pattern, int within, Address anchor)
    {
        return new(SR.FormatLocatorNotFoundBefore(pattern, within, anchor));
    }

    /// <summary>
    ///     Creates the error for a pattern that isn't in the window from an address.
    /// </summary>
    public static LocatorError NotFoundFrom(ScanPattern pattern, int within, Address anchor)
    {
        return new(SR.FormatLocatorNotFoundFrom(pattern, within, anchor));
    }

    /// <summary>
    ///     Creates the error for a pattern that isn't in a module.
    /// </summary>
    public static LocatorError NotFoundInModule(ScanPattern pattern, MemoryModule module)
    {
        return new(SR.FormatLocatorNotFoundInModule(pattern, module.Name));
    }

    /// <summary>
    ///     Creates the error for the step of a route that didn't reach an address.
    /// </summary>
    public static LocatorError StepFailed(int number, ResultError reason)
    {
        return new(SR.FormatLocatorStepFailed(number, reason.Message));
    }
}
