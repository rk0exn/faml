using System;
using System.Collections;
using System.Collections.Generic;

namespace TaskManager.Core.ViewModels;

/// <summary>
/// Fixed-capacity ring buffer of samples. The graph binds to the same instance for its whole life and redraws on
/// <see cref="Changed"/>, so adding a sample allocates nothing (no array copy per tick).
/// </summary>
public sealed class SampleHistory : IReadOnlyList<double>
{
    public const int DefaultCapacity = 60;
    private readonly double[] _values;
    private int _start, _count;

    public SampleHistory(int capacity = DefaultCapacity) => _values = new double[capacity];

    public event EventHandler? Changed;
    public int Count => _count;
    public int Capacity => _values.Length;
    public double this[int index] => (uint)index < (uint)_count ? _values[(_start + index) % _values.Length] : throw new ArgumentOutOfRangeException(nameof(index));

    public void Add(double value)
    {
        if (_count < _values.Length) _values[(_start + _count++) % _values.Length] = value;
        else { _values[_start] = value; _start = (_start + 1) % _values.Length; }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public double Max(double floor)
    {
        double max = floor;
        for (int i = 0; i < _count; i++) max = Math.Max(max, _values[i]);
        return max;
    }

    public IEnumerator<double> GetEnumerator() { for (int i = 0; i < _count; i++) yield return this[i]; }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
