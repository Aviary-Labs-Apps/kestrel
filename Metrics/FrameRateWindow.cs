namespace Kestrel.Metrics;

using System.Diagnostics;

/// <summary>
/// Sliding-window frame rate estimator modeled on Intel PresentMon's FPS algorithm,
/// which Steam-style counters approximate: frame timestamps are kept in a QPC-based
/// window (~1000 ms), and the reported rate is 1000 / average inter-frame time.
/// Not thread-safe; callers must synchronize access.
/// </summary>
public sealed class FrameRateWindow
{
    private const double WindowMilliseconds = 1000.0;
    private const double StaleMilliseconds = 3000.0;

    private readonly long _windowTicks;
    private readonly long _staleTicks;
    private readonly Queue<long> _frameTimestamps = new();
    private long _latestFrameTimestamp;
    private long _lastReceivedTick = -1;
    private bool _hasLatest;

    public FrameRateWindow()
    {
        _windowTicks = (long)(Stopwatch.Frequency * WindowMilliseconds / 1000.0);
        _staleTicks = (long)(Stopwatch.Frequency * StaleMilliseconds / 1000.0);
    }

    /// <summary>
    /// Gets whether at least one frame has been recorded since the last reset.
    /// </summary>
    public bool HasFrames => _frameTimestamps.Count > 0;

    /// <summary>
    /// Record a frame presentation timestamp using the current Stopwatch time as arrival time.
    /// </summary>
    /// <param name="timestamp">QPC/Stopwatch-aligned timestamp of the present.</param>
    public void AddFrame(long timestamp)
    {
        AddFrame(timestamp, Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Record a frame presentation timestamp along with the wall-clock tick when ETW delivered it.
    /// </summary>
    /// <param name="timestamp">QPC/Stopwatch-aligned timestamp of the present.</param>
    /// <param name="receivedTick">Stopwatch timestamp when the event was received by the consumer.</param>
    public void AddFrame(long timestamp, long receivedTick)
    {
        if (_hasLatest && timestamp < _latestFrameTimestamp - _windowTicks)
            return;

        if (!_hasLatest || timestamp > _latestFrameTimestamp)
        {
            _latestFrameTimestamp = timestamp;
            _hasLatest = true;
        }

        _lastReceivedTick = receivedTick;
        _frameTimestamps.Enqueue(timestamp);
        PruneExpired();
    }

    /// <summary>
    /// Compute the FPS for frames presented in the ~1 s window ending at the latest delivered frame.
    /// Anchoring to the latest event timestamp (with a separate arrival staleness check) avoids
    /// discarding all samples when ETW real-time buffer delivery lags behind wall-clock time.
    /// </summary>
    /// <param name="now">Current Stopwatch timestamp used only to detect stalled/idle processes.</param>
    /// <returns>The average FPS over in-window frames, or null if stale or fewer than two frames exist.</returns>
    public double? ComputeFps(long now)
    {
        if (!_hasLatest || _lastReceivedTick < 0)
            return null;

        if (now - _lastReceivedTick > _staleTicks)
        {
            Reset();
            return null;
        }

        PruneExpired();

        if (_frameTimestamps.Count < 2)
            return null;

        long minTimestamp = long.MaxValue;
        long maxTimestamp = long.MinValue;
        foreach (long timestamp in _frameTimestamps)
        {
            if (timestamp < minTimestamp)
                minTimestamp = timestamp;
            if (timestamp > maxTimestamp)
                maxTimestamp = timestamp;
        }

        long spanTicks = maxTimestamp - minTimestamp;
        if (spanTicks <= 0)
            return null;

        int intervals = _frameTimestamps.Count - 1;
        double averageFrameTimeMs = (spanTicks * 1000.0 / Stopwatch.Frequency) / intervals;

        return averageFrameTimeMs > 0 ? 1000.0 / averageFrameTimeMs : null;
    }

    private void PruneExpired()
    {
        if (!_hasLatest)
            return;

        long oldest = _latestFrameTimestamp - _windowTicks;
        while (_frameTimestamps.Count > 0 && _frameTimestamps.Peek() < oldest)
        {
            _frameTimestamps.Dequeue();
        }
    }

    /// <summary>
    /// Clear accumulated frame samples and timestamps.
    /// </summary>
    public void Reset()
    {
        _frameTimestamps.Clear();
        _latestFrameTimestamp = 0;
        _lastReceivedTick = -1;
        _hasLatest = false;
    }
}