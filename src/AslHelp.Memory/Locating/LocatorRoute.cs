using AslHelp.Memory.Locating.Errors;
using System.Linq;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents a named list of steps from the base of a module to an address.
/// </summary>
/// <remarks>
///     The route starts at the base of the module and each step turns the address before it into the next one. A
///     <see cref="ModuleSearchStep"/> as the first step can match several times. Each match then runs through the
///     later steps on its own. The route succeeds when every match that gets through reaches the same address.
/// </remarks>
internal sealed class LocatorRoute
{
    private readonly ModuleSearchStep? _search;
    private readonly AddressStep[] _steps;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LocatorRoute"/> class.
    /// </summary>
    /// <param name="name">The name of the route, such as the build it was written for.</param>
    /// <param name="steps">
    ///     The steps to run in order. Only the first step can be a <see cref="ModuleSearchStep"/>.
    /// </param>
    public LocatorRoute(string name, params RouteStep[] steps)
    {
        Name = name;
        _search = steps[0] as ModuleSearchStep;
        _steps = [.. steps.Skip(_search is null ? 0 : 1).Cast<AddressStep>()];
    }

    /// <summary>
    ///     Gets the name of the route.
    /// </summary>
    public string Name { get; }

    /// <summary>
    ///     Runs the steps from the base of <paramref name="module"/>.
    /// </summary>
    /// <param name="reader">The memory to read from.</param>
    /// <param name="module">The module the route starts at.</param>
    /// <returns>
    ///     The address the route reached, or the error of the step that failed.
    /// </returns>
    public Result<Address> Locate(IMemoryReader reader, MemoryModule module)
    {
        if (_search is null)
        {
            return Follow(reader, module, module.Range.Start, out int failedStep).TryUnwrap(out var address, out var error)
                ? address
                : LocatorError.StepFailed(failedStep, error);
        }

        Address? reached = null;
        ResultError? failure = null;
        int failureStep = 0;

        foreach (var match in _search.FindMatches(reader, module))
        {
            // Keep the reason without its step, because a search can fail on many matches and only the last is shown.
            if (!Follow(reader, module, match + _search.Offset, out int failedStep).TryUnwrap(out var address, out var error))
            {
                failure = error;
                failureStep = failedStep;
                continue;
            }

            if (reached is not { } first)
            {
                reached = address;
            }
            else if (address != first)
            {
                return LocatorError.Ambiguous(first, address);
            }
        }

        if (reached is { } located)
        {
            return located;
        }

        return failure is not null
            ? LocatorError.StepFailed(failureStep, failure)
            : LocatorError.StepFailed(1, LocatorError.NotFoundInModule(_search.Pattern, module));
    }

    // Returns the reason of a failed step as it is, with the number of that step in failedStep.
    private Result<Address> Follow(IMemoryReader reader, MemoryModule module, Address address, out int failedStep)
    {
        int firstNumber = _search is null ? 1 : 2;
        failedStep = 0;

        for (int i = 0; i < _steps.Length; i++)
        {
            var step = _steps[i];
            if (!step.Resolve(reader, module, address).TryUnwrap(out var resolved, out var error))
            {
                failedStep = firstNumber + i;
                return error;
            }

            address = resolved + step.Offset;
        }

        return address;
    }
}
