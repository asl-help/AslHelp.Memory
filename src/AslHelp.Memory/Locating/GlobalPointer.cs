using AslHelp.Logging;
using System;
using System.Diagnostics;

namespace AslHelp.Memory.Locating;

/// <summary>
///     Represents a pointer the game stores in a global, located once and read fresh on each access.
/// </summary>
/// <remarks>
///     A failed locate is tried again once <paramref name="retryAfter"/> has passed, so a game that sets the code up
///     late is still found. The wait is measured in time, so reading the global many times in one tick doesn't search
///     again. Once the global is located, <see cref="ReadPointer"/> doesn't allocate anything. This type is not thread
///     safe.
/// </remarks>
/// <param name="reader">The memory to read from.</param>
/// <param name="module">The module the routes start at.</param>
/// <param name="locator">The routes to the global.</param>
/// <param name="retryAfter">
///     The time to wait after a failed locate before the next one. <see cref="TimeSpan.Zero"/> locates again on each
///     access, and <see cref="TimeSpan.MaxValue"/> never locates again.
/// </param>
/// <param name="logger">The logger to write the outcome of each locate to, or <see langword="null"/> to write nothing.</param>
/// <exception cref="ArgumentNullException">
///     <paramref name="reader"/>, <paramref name="module"/> or <paramref name="locator"/> is <see langword="null"/>.
/// </exception>
/// <exception cref="ArgumentOutOfRangeException">
///     <paramref name="retryAfter"/> is negative.
/// </exception>
public sealed class GlobalPointer(
    IMemoryReader reader,
    MemoryModule module,
    MemoryLocator locator,
    TimeSpan retryAfter,
    Logger? logger = null)
{
    private readonly MemoryLocator _locator = locator ?? throw new ArgumentNullException(nameof(locator));
    private readonly MemoryModule _module = module ?? throw new ArgumentNullException(nameof(module));
    private readonly IMemoryReader _reader = reader ?? throw new ArgumentNullException(nameof(reader));
    private readonly long _retryTicks = ToTimestampTicks(retryAfter);

    private ResultError? _error;
    private Address _global;
    private bool _isLocated;
    private long _retryAt;

    /// <summary>
    ///     Returns the address of the global, and locates it first when it isn't located yet and the wait has passed.
    /// </summary>
    /// <returns>
    ///     The address of the global, or the error of the last locate.
    /// </returns>
    public Result<Address> Locate()
    {
        if (_isLocated)
        {
            return _global;
        }

        if (_error is not null && Stopwatch.GetTimestamp() < _retryAt)
        {
            return _error;
        }

        if (!_locator.Locate(_reader, _module, logger).TryUnwrap(out _global, out _error))
        {
            long now = Stopwatch.GetTimestamp();
            _retryAt = _retryTicks > long.MaxValue - now ? long.MaxValue : now + _retryTicks;
            return _error;
        }

        _isLocated = true;
        return _global;
    }

    /// <summary>
    ///     Reads the pointer in the global.
    /// </summary>
    /// <returns>
    ///     The pointer, or the error of the locate or the read.
    /// </returns>
    public Result<Address> ReadPointer()
    {
        if (!Locate().TryUnwrap(out var address, out var error))
        {
            return error;
        }

        return _reader.ReadPointer(address);
    }

    // Converts to Stopwatch ticks and caps the result, because a wait of TimeSpan.MaxValue doesn't fit them.
    private static long ToTimestampTicks(TimeSpan retryAfter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(retryAfter, TimeSpan.Zero);

        double ticks = retryAfter.TotalSeconds * Stopwatch.Frequency;
        return ticks >= long.MaxValue ? long.MaxValue : (long)ticks;
    }
}
