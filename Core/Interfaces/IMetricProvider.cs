namespace Kestrel.Core.Interfaces;

/// <summary>
/// Abstract telemetry provider contract for metrics collection.
/// Implemented by FpsMetricProvider and can be extended for Frametime, CPU Load, GPU Temp, etc.
/// </summary>
public interface IMetricProvider : IDisposable
{
    /// <summary>
    /// Unique identifier for this metric provider.
    /// </summary>
    string Id { get; }

    /// <summary>
    /// Human-readable display name for the metric.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Unit of measurement (e.g., "FPS", "ms", "%", "°C").
    /// </summary>
    string Unit { get; }

    /// <summary>
    /// Whether this metric provider is currently enabled.
    /// </summary>
    bool IsEnabled { get; set; }

    /// <summary>
    /// Start the metric collection.
    /// </summary>
    void Start();

    /// <summary>
    /// Stop the metric collection.
    /// </summary>
    void Stop();

    /// <summary>
    /// Set the target process ID for metrics collection.
    /// </summary>
    /// <param name="pid">Process ID, or null for auto-detection (foreground window).</param>
    /// <param name="processName">Optional process name for manual targets; used to re-match the target when the PID has exited.</param>
    void SetTargetProcess(int? pid, string? processName = null);

    /// <summary>
    /// Get the current metric value.
    /// </summary>
    /// <returns>The current metric value.</returns>
    double GetCurrentValue();
}
