namespace Kestrel.Metrics;

using System.Diagnostics;
using Kestrel.Core.Models;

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

    /// <summary>Frame-time deltas below this value are treated as duplicate swapchain bursts.</summary>
    private const double MinValidFrameTimeMs = 0.2;

    /// <summary>Capacity of the bounded ring buffer of recent valid inter-frame times (ms).</summary>
    private const int FrameTimeBufferCapacity = 2000;

    /// <summary>Number of recent frame-time samples exposed on the snapshot (latest N samples).</summary>
    private const int RecentFrameTimeSampleCount = 120;

    private readonly long _windowTicks;
    private readonly long _staleTicks;
    private readonly Queue<long> _frameTimestamps = new();
    private readonly Queue<double> _frameTimeBuffer = new();
    private long _latestFrameTimestamp;
    private long _lastReceivedTick = -1;
    private bool _hasLatest;
    private long _lastValidFrameTimestamp;
    private bool _hasValidFrame;
    private double _sessionMaxFps;
    private double[] _percentileScratch = Array.Empty<double>();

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
        UpdateFrameTimeState(timestamp);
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
        return ComputeSnapshot(now)?.AverageFps;
    }

    /// <summary>
    /// Compute the full frame telemetry snapshot: average FPS, session-wide max FPS,
    /// 1% low, 0.1% low, average frame time, and the recent frame-time slice (capped to the latest 120 samples).
    /// Duplicate swapchain bursts (frame-time deltas below 0.2 ms) are excluded from
    /// frame-time deltas and percentiles.
    /// </summary>
    /// <param name="now">Current Stopwatch timestamp used only to detect stalled/idle processes.</param>
    /// <returns>The snapshot, or null if stale or fewer than two valid frames exist.</returns>
    public FrameTelemetrySnapshot? ComputeSnapshot(long now)
    {
        if (!_hasLatest || _lastReceivedTick < 0)
            return null;

        if (now - _lastReceivedTick > _staleTicks)
        {
            Reset();
            return null;
        }

        PruneExpired();

        List<long> validFrames = CollectValidFrameTimestamps();
        if (validFrames.Count < 2)
            return null;

        long minTimestamp = validFrames[0];
        long maxTimestamp = validFrames[0];
        foreach (long timestamp in validFrames)
        {
            if (timestamp < minTimestamp)
                minTimestamp = timestamp;
            if (timestamp > maxTimestamp)
                maxTimestamp = timestamp;
        }

        long spanTicks = maxTimestamp - minTimestamp;
        if (spanTicks <= 0)
            return null;

        int intervals = validFrames.Count - 1;
        double averageFrameTimeMs = (spanTicks * 1000.0 / Stopwatch.Frequency) / intervals;
        if (averageFrameTimeMs <= 0)
            return null;

        double averageFps = 1000.0 / averageFrameTimeMs;

        // Track the highest valid 1 s window AverageFps since the last Reset()/ResetSessionMax().
        if (averageFps > _sessionMaxFps)
            _sessionMaxFps = averageFps;

        double onePercentLowFrameTimeMs = GetFrameTimePercentile(0.01);
        if (double.IsNaN(onePercentLowFrameTimeMs))
            onePercentLowFrameTimeMs = averageFrameTimeMs;

        double pointOnePercentLowFrameTimeMs = GetFrameTimePercentile(0.001);
        if (double.IsNaN(pointOnePercentLowFrameTimeMs))
            pointOnePercentLowFrameTimeMs = averageFrameTimeMs;

        return new FrameTelemetrySnapshot
        {
            AverageFps = averageFps,
            MaxFps = _sessionMaxFps,
            OnePercentLowFps = 1000.0 / onePercentLowFrameTimeMs,
            PointOnePercentLowFps = 1000.0 / pointOnePercentLowFrameTimeMs,
            AverageFrameTimeMs = averageFrameTimeMs,
            RecentFrameTimesMs = GetRecentFrameTimes(RecentFrameTimeSampleCount),
            HasData = true,
        };
    }

    /// <summary>
    /// Return the latest <paramref name="limit"/> frame times from the buffer
    /// (oldest-to-newest order).
    /// </summary>
    private double[] GetRecentFrameTimes(int limit)
    {
        int count = _frameTimeBuffer.Count;
        if (count <= limit)
            return _frameTimeBuffer.ToArray();

        double[] recent = new double[limit];
        int firstKept = count - limit;
        int copied = 0;
        foreach (double frameTimeMs in _frameTimeBuffer)
        {
            if (copied >= firstKept)
                recent[copied - firstKept] = frameTimeMs;
            copied++;
        }

        return recent;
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
        _frameTimeBuffer.Clear();
        _latestFrameTimestamp = 0;
        _lastReceivedTick = -1;
        _hasLatest = false;
        _hasValidFrame = false;
        _lastValidFrameTimestamp = 0;
        _sessionMaxFps = 0;
    }

    /// <summary>
    /// Reset the session-wide maximum FPS tracking. Frame accumulation is unaffected.
    /// </summary>
    public void ResetSessionMax()
    {
        _sessionMaxFps = 0;
    }

    /// <summary>Gets the highest valid 1 s window AverageFps observed since the last reset.</summary>
    public double SessionMaxFps => _sessionMaxFps;

    /// <summary>
    /// Update the frame-time ring buffer for a frame arrival: frames whose inter-frame
    /// delta is below <see cref="MinValidFrameTimeMs"/> are duplicate swapchain bursts
    /// and are ignored (coalesced) rather than recorded as frame times.
    /// </summary>
    private void UpdateFrameTimeState(long timestamp)
    {
        if (!_hasValidFrame)
        {
            _lastValidFrameTimestamp = timestamp;
            _hasValidFrame = true;
            return;
        }

        double frameTimeMs = (timestamp - _lastValidFrameTimestamp) * 1000.0 / Stopwatch.Frequency;
        if (frameTimeMs < MinValidFrameTimeMs)
            return;

        _frameTimeBuffer.Enqueue(frameTimeMs);
        if (_frameTimeBuffer.Count > FrameTimeBufferCapacity)
            _frameTimeBuffer.Dequeue();
        _lastValidFrameTimestamp = timestamp;
    }

    /// <summary>
    /// Collect frame timestamps from the queued stream, dropping duplicate bursts
    /// (inter-frame deltas below <see cref="MinValidFrameTimeMs"/>).
    /// </summary>
    private List<long> CollectValidFrameTimestamps()
    {
        List<long> validFrames = new();
        long? lastValidTimestamp = null;
        foreach (long timestamp in _frameTimestamps)
        {
            if (lastValidTimestamp.HasValue)
            {
                double frameTimeMs = (timestamp - lastValidTimestamp.Value) * 1000.0 / Stopwatch.Frequency;
                if (frameTimeMs < MinValidFrameTimeMs)
                    continue;
            }

            validFrames.Add(timestamp);
            lastValidTimestamp = timestamp;
        }

        return validFrames;
    }

    /// <summary>
    /// Get a percentile of the buffered frame times (values sorted ascending).
    /// <paramref name="fraction"/> is the fraction of the worst samples included
    /// (0.01 for P99, 0.001 for P99.9): the returned value is the ceil(fraction*n)-th
    /// largest frame time.
    /// </summary>
    private double GetFrameTimePercentile(double fraction)
    {
        int count = _frameTimeBuffer.Count;
        if (count == 0)
            return double.NaN;

        EnsurePercentileScratchCapacity(count);
        int copied = 0;
        foreach (double frameTimeMs in _frameTimeBuffer)
            _percentileScratch[copied++] = frameTimeMs;

        Array.Sort(_percentileScratch, 0, copied);

        int index = count - (int)Math.Ceiling(fraction * count);
        if (index < 0)
            index = 0;
        if (index > count - 1)
            index = count - 1;

        return _percentileScratch[index];
    }

    private void EnsurePercentileScratchCapacity(int required)
    {
        if (_percentileScratch.Length >= required)
            return;

        int newCapacity = Math.Max(Math.Max(required, _percentileScratch.Length * 2), 16);
        Array.Resize(ref _percentileScratch, newCapacity);
    }
}
