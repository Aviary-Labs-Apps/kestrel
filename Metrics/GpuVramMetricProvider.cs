namespace Kestrel.Metrics;

using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Interop;

/// <summary>
/// GPU dedicated VRAM metric (<c>mem.vram</c>), reported in GB.
/// The value is the total dedicated VRAM usage obtained from the sample
/// (bytes) divided by GB; 0 when the query is unavailable or fails.
/// </summary>
public sealed class GpuVramMetricProvider : IMetricProvider, IDisposable
{
    private readonly Func<ulong?> _vramSample;
    private readonly object _lock = new();
    private bool _isEnabled;
    private double _currentValue;

    /// <summary>
    /// Creates a GPU VRAM metric provider.
    /// </summary>
    /// <param name="dedicatedVramSample">Optional sampler returning the
    /// dedicated VRAM usage in bytes, or null when unavailable.
    /// Defaults to <see cref="Win32Native.GetLocalDedicatedVramUsedBytes"/>.</param>
    public GpuVramMetricProvider(Func<ulong?>? dedicatedVramSample = null)
    {
        _vramSample = dedicatedVramSample ?? Win32Native.GetLocalDedicatedVramUsedBytes;
    }

    /// <summary>Gets the unique ID for this metric provider.</summary>
    public string Id => MetricIds.MemVram;

    /// <summary>Gets the display name for this metric.</summary>
    public string DisplayName => "VRAM";

    /// <summary>Gets the unit of measurement.</summary>
    public string Unit => "GB";

    /// <summary>Gets or sets whether this provider is enabled.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set => _isEnabled = value;
    }

    /// <summary>Start the metric collection (no-op; sampling happens on demand via GetCurrentValue).</summary>
    public void Start() { }

    /// <summary>Stop the metric collection.</summary>
    public void Stop() { }

    /// <summary>Set the target process ID (unused for VRAM).</summary>
    public void SetTargetProcess(int? pid, string? processName = null) { }

    /// <summary>
    /// Samples the dedicated VRAM usage and returns it in GB.
    /// The value is 0 when the provider is disabled, when the query is
    /// unavailable (null sample), or when the sample throws.
    /// </summary>
    public double GetCurrentValue()
    {
        lock (_lock)
        {
            if (!_isEnabled)
            {
                return _currentValue;
            }

            try
            {
                ulong? usedBytes = _vramSample();
                _currentValue = usedBytes.HasValue ? usedBytes.Value / (1024.0 * 1024.0 * 1024.0) : 0.0;
            }
            catch
            {
                // Query failure: report 0.
                _currentValue = 0;
            }

            return _currentValue;
        }
    }

    public void Dispose() { }
}