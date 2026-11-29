using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace AslHelp.Memory.Watching;

/// <summary>
///     Represents a value of type <typeparamref name="T"/> that is read at most once per tick and compared across reads.
/// </summary>
/// <remarks>
///     Derive from it and override <see cref="Read"/> for a watcher over any source, such as a delegate or another
///     watcher. Two reads are compared with the default comparer of <typeparamref name="T"/>.
/// </remarks>
/// <typeparam name="T">The type of the value.</typeparam>
public abstract class Watcher<T> : Watcher
{
    // Reads IsValueType once, because it's a reflection call on .NET Framework.
    private static readonly bool _isValueType = typeof(T).IsValueType;

    // Marks a struct whose equal values can keep one box though their bits differ, like two equal strings in a struct. A
    // primitive keeps its box only with equal bits, because -0.0 equals 0.0 but has to box as -0.0.
    private readonly bool _boxesEqualValues;
    private readonly IEqualityComparer<T?> _comparer;

    private T? _current;
    private object? _currentBox;
    private bool _filled;
    private T? _old;
    private object? _oldBox;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Watcher{T}"/> class.
    /// </summary>
    /// <param name="ticks">The tick counter that limits the watcher to one read per tick.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="ticks"/> is <see langword="null"/>.
    /// </exception>
    protected Watcher(ITickCounter ticks)
        : this(ticks, EqualityComparer<T?>.Default)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="Watcher{T}"/> class with a comparer for two reads.
    /// </summary>
    /// <param name="ticks">The tick counter that limits the watcher to one read per tick.</param>
    /// <param name="comparer">The comparer for two reads.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="ticks"/> is <see langword="null"/>.
    /// </exception>
    private protected Watcher(ITickCounter ticks, IEqualityComparer<T?> comparer)
        : base(ticks)
    {
        _comparer = comparer;
        _boxesEqualValues = comparer == EqualityComparer<T?>.Default
            && typeof(T).IsValueType && !typeof(T).IsPrimitive && !typeof(T).IsEnum;
    }

    /// <summary>
    ///     Gets the value from the latest read.
    /// </summary>
    public new T? Current
    {
        get
        {
            EnsureFresh();
            return _current;
        }
    }

    /// <summary>
    ///     Gets the value from the read before the latest one, however many ticks ago it was.
    /// </summary>
    public new T? Old
    {
        get
        {
            EnsureFresh();
            return _old;
        }
    }

    /// <summary>
    ///     Determines whether the value changed to a given value.
    /// </summary>
    /// <param name="value">The value to compare the latest one to.</param>
    /// <returns>
    ///     <see langword="true"/> if the value changed and the latest one equals <paramref name="value"/>; otherwise,
    ///     <see langword="false"/>.
    /// </returns>
    public bool ChangedTo(T value)
    {
        return Changed && _comparer.Equals(_current, value);
    }

    /// <summary>
    ///     Determines whether the value changed from a given value.
    /// </summary>
    /// <param name="value">The value to compare the previous one to.</param>
    /// <returns>
    ///     <see langword="true"/> if the value changed and the previous one equals <paramref name="value"/>; otherwise,
    ///     <see langword="false"/>.
    /// </returns>
    public bool ChangedFrom(T value)
    {
        return Changed && _comparer.Equals(_old, value);
    }

    /// <summary>
    ///     Runs a comparison on the previous and the latest value.
    /// </summary>
    /// <param name="compare">The comparison, which gets the previous value and then the latest one.</param>
    /// <returns>
    ///     The result of <paramref name="compare"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="compare"/> is <see langword="null"/>.
    /// </exception>
    public bool Check(Func<T?, T?, bool> compare)
    {
        ArgumentNullException.ThrowIfNull(compare);

        EnsureFresh();
        return compare(_old, _current);
    }

    /// <summary>
    ///     Reads the value.
    /// </summary>
    /// <returns>
    ///     The value, or the error of the read.
    /// </returns>
    protected abstract Result<T> Read();

    private protected sealed override object? BoxCurrent()
    {
        // Boxes a value type once per value. A reference type is already an object.
        return _isValueType ? _currentBox ??= _current : _current;
    }

    private protected sealed override object? BoxOld()
    {
        return _isValueType ? _oldBox ??= _old : _old;
    }

    private protected sealed override void Refresh()
    {
        Result<T> result;
        bool changed;
        try
        {
            result = Read();

            // Compare before the values move, because a comparer that throws then leaves the values to FailAction.
            changed = result.IsOk && _filled && !_comparer.Equals(_current, result.Value);
        }
        catch (Exception ex)
        {
            Fail(ExceptionError.FromException(ex));
            throw;
        }

        if (!result.TryUnwrap(out var value, out var error))
        {
            Fail(error);
            return;
        }

        bool filled = _filled;
        _old = _current;
        _oldBox = _currentBox;
        _current = value;

        // Keeps the box of an equal struct, because untyped access would box it again. A custom comparer can take
        // different values as equal, so only equal bits or the default comparer on a struct keep the box.
        bool keepsBox = _isValueType && (HasSameBits(_old, _current) || (_boxesEqualValues && filled && !changed));
        if (!keepsBox)
        {
            _currentBox = null;
        }

        Changed = changed;
        _filled = true;
        Error = null;
    }

    private static bool HasSameBits(T? x, T? y)
    {
        ref byte xBytes = ref Unsafe.As<T?, byte>(ref x);
        ref byte yBytes = ref Unsafe.As<T?, byte>(ref y);

        for (int i = 0; i < Unsafe.SizeOf<T?>(); i++)
        {
            if (Unsafe.Add(ref xBytes, i) != Unsafe.Add(ref yBytes, i))
            {
                return false;
            }
        }

        return true;
    }

    private void Fail(ResultError error)
    {
        Error = error;
        Changed = false;

        if (FailAction == FailAction.Clear)
        {
            _old = default;
            _oldBox = null;
            _current = default;
            _currentBox = null;
            _filled = false;
        }
    }
}
