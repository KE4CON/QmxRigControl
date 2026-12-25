namespace QmxRigControl.Dsp;

/// <summary>
/// The last <see cref="Capacity"/> spectrum lines, newest first, each tagged with the I/Q centre
/// frequency it was captured at, so after a retune old lines can still be drawn in the right place.
/// Not thread-safe: add and read on the UI thread.
/// </summary>
public sealed class WaterfallHistory
{
    public readonly record struct Line(float[] Db, long CenterHz);

    private readonly Line[] _ring;
    private int _newest = -1;

    public WaterfallHistory(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        _ring = new Line[capacity];
    }

    public int Capacity => _ring.Length;
    public int Count { get; private set; }

    /// <summary>Bumped on every change, so a view can tell whether it is up to date.</summary>
    public long Version { get; private set; }

    public void Add(float[] db, long centerHz)
    {
        _newest = (_newest + 1) % _ring.Length;
        _ring[_newest] = new Line(db, centerHz);
        if (Count < _ring.Length) Count++;
        Version++;
    }

    /// <summary>Line <paramref name="age"/> (0 = newest).</summary>
    public Line this[int age]
    {
        get
        {
            if (age < 0 || age >= Count) throw new ArgumentOutOfRangeException(nameof(age));
            return _ring[(_newest - age + _ring.Length) % _ring.Length];
        }
    }

    public Line? Newest => Count == 0 ? null : this[0];

    public void Clear()
    {
        Array.Clear(_ring);
        Count = 0;
        _newest = -1;
        Version++;
    }
}
