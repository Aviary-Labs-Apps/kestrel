namespace Kestrel.Core.Models;

/// <summary>
/// Immutable snapshot of frame telemetry statistics computed from a frame-rate session.
/// </summary>
public sealed record FrameTelemetrySnapshot
{
    /// <summary>Gets or sets the average FPS over the current ~1 s window.</summary>
    public double AverageFps { get; init; }

    /// <summary>Gets or sets the session-wide maximum FPS observed over valid 1 s windows.</summary>
    public double MaxFps { get; init; }

    /// <summary>Gets or sets the 1% low FPS (1000 / P99 frame time).</summary>
    public double OnePercentLowFps { get; init; }

    /// <summary>Gets or sets the 0.1% low FPS (1000 / P99.9 frame time).</summary>
    public double PointOnePercentLowFps { get; init; }

    /// <summary>Gets or sets the average frame time in milliseconds over the current ~1 s window.</summary>
    public double AverageFrameTimeMs { get; init; }

    /// <summary>Gets or sets the recent valid inter-frame times in milliseconds.</summary>
    public IReadOnlyList<double> RecentFrameTimesMs { get; init; } = Array.Empty<double>();

    /// <summary>Gets or sets whether the snapshot contains any frame data.</summary>
    public bool HasData { get; init; }
}
