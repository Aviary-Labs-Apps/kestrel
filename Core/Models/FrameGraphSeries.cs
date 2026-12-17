namespace Kestrel.Core.Models;

/// <summary>
/// A single normalized sparkline coordinate: <see cref="X"/> spans 0..width left-to-right
/// (oldest to newest sample), while <see cref="Y"/> is inverted for screen/WPF coordinates
/// (0 at top = max frame time, height at bottom = 0 ms).
/// </summary>
public readonly record struct SparklinePoint(double X, double Y);

/// <summary>
/// Fixed-capacity, low-allocation ring buffer of recent frame times (ms) that converts the
/// stored samples into normalized (X, Y) sparkline coordinates for the overlay.
/// Pure C#: no WPF types are referenced.
/// </summary>
public sealed class FrameGraphSeries
{
    /// <summary>Default ring capacity (number of retained frame times).</summary>
    public const int DefaultCapacity = 90;

    /// <summary>Minimum ring capacity after clamping.</summary>
    public const int MinCapacity = 16;

    /// <summary>Maximum ring capacity after clamping.</summary>
    public const int MaxCapacity = 240;

    /// <summary>Default frame-time ceiling (ms).</summary>
    public const double DefaultMaxFrameTimeMs = 50.0;

    /// <summary>Minimum frame-time ceiling (ms) after clamping.</summary>
    public const double MinMaxFrameTimeMs = 1.0;

    private readonly int _capacity;
    private readonly double _maxFrameTimeMs;
    private readonly double[] _frameTimes;
    private int _start;
    private int _count;

    public FrameGraphSeries(int capacity = DefaultCapacity, double maxFrameTimeMs = DefaultMaxFrameTimeMs)
    {
        _capacity = Math.Clamp(capacity, MinCapacity, MaxCapacity);
        _maxFrameTimeMs = Math.Max(maxFrameTimeMs, MinMaxFrameTimeMs);
        _frameTimes = new double[_capacity];
    }

    /// <summary>Gets the configured ring capacity.</summary>
    public int Capacity => _capacity;

    /// <summary>Gets the configured frame-time ceiling (ms).</summary>
    public double MaxFrameTimeMs => _maxFrameTimeMs;

    /// <summary>Gets the number of stored frame times (never more than Capacity).</summary>
    public int Count => _count;

    /// <summary>Append a frame time (ms), clamped to [0, MaxFrameTimeMs].</summary>
    public void Add(double frameTimeMs)
    {
        AddValue(frameTimeMs);
    }

    /// <summary>Append frame times (ms) from a span, each clamped to [0, MaxFrameTimeMs].</summary>
    public void AddRange(ReadOnlySpan<double> frameTimesMs)
    {
        foreach (double frameTimeMs in frameTimesMs)
        {
            Add(frameTimeMs);
        }
    }

    /// <summary>Append frame times (ms) from an enumerable, each clamped to [0, MaxFrameTimeMs].</summary>
    public void AddRange(IEnumerable<double> frameTimes)
    {
        foreach (double frameTimeMs in frameTimes)
        {
            Add(frameTimeMs);
        }
    }

    /// <summary>Remove all stored frame times.</summary>
    public void Clear()
    {
        _count = 0;
        _start = 0;
    }

    /// <summary>
    /// Gets the frame time at the given position (0 = oldest, Count-1 = newest).
    /// Throws <see cref="ArgumentOutOfRangeException"/> when index is out of range.
    /// </summary>
    public double this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _frameTimes[(_start + index) % _capacity];
        }
    }

    /// <summary>
    /// Copy normalized sparkline coordinates for up to <see cref="destination"/>.Length
    /// samples into the destination span. Samples are ordered oldest to newest; X spans
    /// 0..width left-to-right and Y is inverted for screen coordinates (0 at top =
    /// max frame time, height at bottom = 0 ms). When the destination is smaller than
    /// Count, only the first destination.Length samples are copied.
    /// </summary>
    /// <param name="destination">Destination span for the SparklinePoint values.</param>
    /// <param name="width">Target width; X spans 0..width.</param>
    /// <param name="height">Target height; Y spans 0..height.</param>
    public void CopyNormalizedPoints(Span<SparklinePoint> destination, double width = 1.0, double height = 1.0)
    {
        int count = Math.Min(Count, destination.Length);
        for (int i = 0; i < count; i++)
        {
            double frameTimeMs = _frameTimes[(_start + i) % _capacity];
            double x = Count > 1 ? width * (double)i / (Count - 1) : 0.0;
            double y = height - (frameTimeMs / _maxFrameTimeMs) * height;

            if (x < 0.0)
            {
                x = 0.0;
            }
            else if (x > width)
            {
                x = width;
            }

            if (y < 0.0)
            {
                y = 0.0;
            }
            else if (y > height)
            {
                y = height;
            }

            destination[i] = new SparklinePoint(x, y);
        }
    }

    private void AddValue(double frameTimeMs)
    {
        double value = frameTimeMs;
        if (double.IsNaN(value))
        {
            value = 0.0;
        }
        else if (value < 0.0)
        {
            value = 0.0;
        }
        else if (value > _maxFrameTimeMs)
        {
            value = _maxFrameTimeMs;
        }

        if (_count < _capacity)
        {
            _frameTimes[(_start + _count) % _capacity] = value;
            _count++;
        }
        else
        {
            // Ring is full: overwrite the oldest sample.
            _frameTimes[_start] = value;
            _start = (_start + 1) % _capacity;
        }
    }
}
