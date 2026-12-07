using AslHelp.Logging;
using AslHelp.Memory.Locating.Errors;
using AslHelp.Memory.Scanning;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents named routes to one address, tried in order until one of them locates it.
/// </summary>
/// <remarks>
///     <para>
///         A game that ships in more than one build often needs a different pattern per build, so each build gets a
///         route of its own. A locator is read from JSON: an object whose keys are the route names and whose values are
///         arrays of steps, as in <c>{ "release": [ { "forward": "48 8B 05 ????????", "offset": 3 }, { "read": "global" } ] }</c>.
///     </para>
///     <para>
///         A step is an object with one key that names what it does. <c>forward</c> and <c>backward</c> search for a
///         signature, in the whole module or, with <c>within</c>, in a window of 0 or more bytes that starts or ends at
///         the address before. <c>export</c> finds a named export of the module. <c>read</c> reads the next address as
///         a <c>global</c>, a <c>displacement</c> or a <c>pointer</c>. A <c>global</c> or <c>displacement</c> read takes
///         <c>trailing</c>, the number of bytes of the instruction after its 4-byte operand, 0 or more and 0 when left
///         out. Every step takes an <c>offset</c>. A step with only an <c>offset</c> adds it to the address before.
///         Each key appears once in a step. A number is a 32-bit integer, written as a JSON number without a fraction
///         or an exponent, or as a <c>0x</c> or <c>-0x</c> hex string.
///     </para>
///     <para>
///         Each route is a list of scan steps over the module, built through <see cref="ScanStep"/>. A route succeeds
///         when every path through its steps that reaches the end reaches the same address.
///     </para>
///     <para>
///         A locator can't be written to JSON.
///     </para>
/// </remarks>
[JsonConverter(typeof(MemoryLocatorConverter))]
public sealed class MemoryLocator
{
    private readonly (string Name, IScanStep<IMemory>[] Steps)[] _routes;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MemoryLocator"/> class.
    /// </summary>
    /// <param name="routes">The routes to try in order, each with its own name.</param>
    internal MemoryLocator(params (string Name, IScanStep<IMemory>[] Steps)[] routes)
    {
        _routes = routes;
    }

    /// <summary>
    ///     Tries the routes until one of them locates the address.
    /// </summary>
    /// <param name="memory">The memory to read from.</param>
    /// <param name="module">The module the routes start at.</param>
    /// <param name="logger">The logger to write the outcome of each route to, or <see langword="null"/> to write nothing.</param>
    /// <returns>
    ///     The address, or an error that lists each route with its failure.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="memory"/> or <paramref name="module"/> is <see langword="null"/>.
    /// </exception>
    public Result<Address> Locate(IMemory memory, MemoryModule module, Logger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(module);

        List<string> failures = [with(_routes.Length)];

        foreach (var route in _routes)
        {
            if (LocateRoute(memory, module, route.Steps).TryUnwrap(out var address, out var error))
            {
                // Interpolates the message, because the handler skips the lookup when the level is off.
                logger?.Log(LogLevel.Debug, $"{SR.FormatLogRouteLocated(route.Name, address)}");
                return address;
            }

            logger?.Log(LogLevel.Trace, $"{SR.FormatLogRouteFailed(route.Name, error.Message)}");
            failures.Add(SR.FormatRouteFailure(route.Name, error.Message));
        }

        return new NoRouteLocatedError(failures);
    }

    /// <summary>
    ///     Runs the steps of 1 route from the base of <paramref name="module"/>.
    /// </summary>
    /// <param name="memory">The memory to read from.</param>
    /// <param name="module">The module the route starts at.</param>
    /// <param name="steps">The steps of the route.</param>
    /// <returns>
    ///     The address every path that reached the end agrees on, or the error of the last step that failed.
    /// </returns>
    internal static Result<Address> LocateRoute(IMemory memory, MemoryModule module, IScanStep<IMemory>[] steps)
    {
        Address? reached = null;
        ScanOutcome failure = default;

        foreach (var outcome in AobScan.Follow(memory, new ScanArea(module), steps))
        {
            // Keeps only the last failure, because a search can fail on many matches.
            if (outcome.Error is not null)
            {
                failure = outcome;
                continue;
            }

            if (reached is not { } first)
            {
                reached = outcome.Address;
            }
            else if (outcome.Address != first)
            {
                return new RouteAmbiguousError(first, outcome.Address);
            }
        }

        if (reached is { } located)
        {
            return located;
        }

        return new RouteStepError(failure.FailedStep, failure.Error!);
    }
}
