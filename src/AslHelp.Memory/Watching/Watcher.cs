using System;
using System.Runtime.ExceptionServices;

namespace AslHelp.Memory.Watching;

/// <summary>
///     Represents a value that is read at most once per tick and compared across reads.
/// </summary>
/// <remarks>
///     A watcher reads only when one of its values is accessed, and at most once per tick of its tick counter.
/// </remarks>
public abstract class Watcher
{
    private ExceptionDispatchInfo? _failure;
    private bool _isFresh;
    private long _readTick;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Watcher"/> class.
    /// </summary>
    /// <param name="ticks">The tick counter that limits the watcher to one read per tick.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="ticks"/> is <see langword="null"/>.
    /// </exception>
    private protected Watcher(ITickCounter ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);

        Ticks = ticks;
    }

    /// <summary>
    ///     Gets a value indicating whether the latest read differs from the one before it.
    /// </summary>
    /// <remarks>
    ///     The first successful read only fills the values and isn't a change.
    /// </remarks>
    public bool Changed
    {
        get
        {
            EnsureFresh();
            return field;
        }
        private protected set;
    }

    /// <summary>
    ///     Gets the value from the latest read as an object.
    /// </summary>
    /// <remarks>
    ///     A value type is boxed on the first access, and the box is reused while the value keeps the same bits, so an
    ///     unchanged value doesn't allocate on each tick.
    /// </remarks>
    public object? Current
    {
        get
        {
            EnsureFresh();
            return BoxCurrent();
        }
    }

    /// <summary>
    ///     Gets or sets a value indicating whether the watcher reads.
    /// </summary>
    /// <remarks>
    ///     A disabled watcher keeps its values and reports no change. Enabling a watcher drops this tick's read, so the
    ///     next access reads in the same tick.
    /// </remarks>
    public bool Enabled
    {
        get;
        set
        {
            // Ends a change of this tick when the watcher turns off, because a disabled watcher reports no change.
            if (!value && field)
            {
                Changed = false;
            }

            if (value && !field)
            {
                Invalidate();
            }

            field = value;
        }
    } = true;

    /// <summary>
    ///     Gets the error of the latest read, or <see langword="null"/> if the read succeeded.
    /// </summary>
    /// <remarks>
    ///     Getting it doesn't read, so a check can look at a watcher without moving its values. A read that threw sets
    ///     it to an <see cref="ExceptionError"/> with the exception. A disabled watcher keeps the error of its latest
    ///     read.
    /// </remarks>
    public ResultError? Error { get; private protected set; }

    /// <summary>
    ///     Gets or sets what happens to the values when a read fails.
    /// </summary>
    /// <remarks>
    ///     The default is <see cref="FailAction.Clear"/>. A read that throws fails too and throws its exception again
    ///     under every action.
    /// </remarks>
    public FailAction FailAction { get; set; }

    /// <summary>
    ///     Gets the value from the read before the latest one as an object, however many ticks ago it was.
    /// </summary>
    /// <remarks>
    ///     The object is the same one <see cref="Current"/> returned before the change.
    /// </remarks>
    public object? Old
    {
        get
        {
            EnsureFresh();
            return BoxOld();
        }
    }

    /// <summary>
    ///     Gets the tick counter that limits the watcher to one read per tick.
    /// </summary>
    protected ITickCounter Ticks { get; }

    /// <summary>
    ///     Reads the value on the first call in the current tick.
    /// </summary>
    /// <remarks>
    ///     Later calls in the same tick reuse that read. A disabled watcher skips it. A read that threw throws again on
    ///     every later call in the same tick while the watcher is enabled, because each access in one tick has to get
    ///     the same answer.
    /// </remarks>
    protected void EnsureFresh()
    {
        long tick = Ticks.Value;
        if (_isFresh && _readTick == tick)
        {
            // Skip the failure of a read before Enabled turned false, because a disabled watcher skips the read.
            if (Enabled)
            {
                _failure?.Throw();
            }

            return;
        }

        _isFresh = true;
        _readTick = tick;
        _failure = null;

        if (!Enabled)
        {
            Changed = false;
            return;
        }

        try
        {
            Refresh();
        }
        catch (Exception ex)
        {
            _failure = ExceptionDispatchInfo.Capture(ex);
            throw;
        }
    }

    /// <summary>
    ///     Drops this tick's read, so the next access reads again in the same tick.
    /// </summary>
    /// <remarks>
    ///     Use it for a watcher whose read can start to work partway through a tick, such as one over memory that is
    ///     written in the middle of a tick.
    /// </remarks>
    protected void Invalidate()
    {
        _isFresh = false;
        _failure = null;
    }

    private protected abstract object? BoxCurrent();

    private protected abstract object? BoxOld();

    private protected abstract void Refresh();
}
