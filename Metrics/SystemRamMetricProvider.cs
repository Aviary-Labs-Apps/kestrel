namespace Kestrel.Metrics;

using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Interop;

/// <summary>
/// System RAM metric (<c>mem.ram</c>) sampled via Win32 <c>GlobalMemoryStatusEx</c>.
/// The reported value is the used memory in GB:
/// <c>used GB = (ullTotalPhys - ullAvailPhys) / (1024.0 * 1024 * 1024)</c>.
/// Falls back to 0 when the memory status is unavailable or the sample is invalid.
/// </summary>
public sealed class SystemRamMetricProvider : IMetricProvider, IDisposable
{
    private readonly Func<(ulong TotalPhys, ulong AvailPhys)> _samplingDelegate;
    private readonly object _lock = new();
    private bool _isEnabled;
    private double _currentValue;

    /// <summary>
    /// Creates a System RAM metric provider.
    /// </summary>
    /// <param name="samplingDelegate">Optional sampler returning
    /// <c>(ullTotalPhys, ullAvailPhys)</c>. Defaults to <see cref="Win32Native.GetMemoryStatus"/>.</param>
    public SystemRamMetricProvider(Func<(ulong TotalPhys, ulong AvailPhys)>? samplingDelegate = null)
    {
        _samplingDelegate = samplingDelegate ?? GetSystemRamSample;
    }

    /// <summary>Gets the unique ID for this metric provider.</summary>
    public string Id => MetricIds.MemRam;

    /// <summary>Gets the display name for this metric.</summary>
    public string DisplayName => "RAM";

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

    /// <summary>Set the target process ID (unused for system-wide RAM).</summary>
    public void SetTargetProcess(int? pid, string? processName = null) { }

    /// <summary>
    /// Samples the system memory and returns the used RAM in GB.
    /// The value is 0 when the provider is disabled, when the API fails,
    /// or when the sample is invalid (zero total or avail greater than total).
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
                (ulong totalPhys, ulong availPhys) = _samplingDelegate();
                _currentValue = ComputeUsedGb(totalPhys, availPhys);
            }
            catch
            {
                // API failure or invalid sample: report 0.
                _currentValue = 0;
            }

            return _currentValue;
        }
    }

    /// <summary>
    /// Converts a memory sample to used GB:
    /// <c>used GB = (ullTotalPhys - ullAvailPhys) / (1024.0 * 1024 * 1024)</c>.
    /// Invalid samples (zero total, or avail greater than total) yield 0.
    /// </summary>
    public static double ComputeUsedGb(ulong totalPhys, ulong availPhys)
    {
        if (totalPhys == 0 || availPhys > totalPhys)
        {
            return 0.0;
        }

        ulong used = totalPhys - availPhys;
        return used / (1024.0 * 1024.0 * 1024.0);
    }

    /// <summary>Samples the system memory via Win32 <c>GlobalMemoryStatusEx</c>.</summary>
    private static (ulong TotalPhys, ulong AvailPhys) GetSystemRamSample()
    {
        var status = Win32Native.GetMemoryStatus();
        if (status is null)
        {
            return (0, 0);
        }

        return (status.Value.ullTotalPhys, status.Value.ullAvailPhys);
    }

    public void Dispose() { }
}
