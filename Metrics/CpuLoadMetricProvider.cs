namespace Kestrel.Metrics;

using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Interop;

/// <summary>
/// CPU utilization metric (<c>cpu.load</c>) sampled via Win32 <c>GetSystemTimes</c>.
/// The first sample initializes a baseline; subsequent samples compute the
/// percentage of time the system was busy: total CPU time is (kernelDelta + userDelta)
/// and busy time is (kernelDelta - idleDelta) + userDelta. Because kernelTime includes
/// idleTime, the utilization is busy / total, clamped to [0, 100].
/// </summary>
public sealed class CpuLoadMetricProvider : IMetricProvider, IDisposable
{
    private readonly Func<(ulong Idle, ulong Kernel, ulong User)> _samplingDelegate;
    private readonly object _lock = new();
    private bool _isEnabled;
    private bool _hasBaseline;
    private (ulong Idle, ulong Kernel, ulong User) _lastSample;
    private double _currentValue;

    /// <summary>
    /// Creates a CPU load metric provider.
    /// </summary>
    /// <param name="samplingDelegate">Optional sampler returning system CPU times
    /// (100 ns ticks since 1601). Defaults to <see cref="Win32Native.GetSystemTimes"/>.</param>
    public CpuLoadMetricProvider(Func<(ulong Idle, ulong Kernel, ulong User)>? samplingDelegate = null)
    {
        _samplingDelegate = samplingDelegate ?? Win32Native.GetSystemTimes;
    }

    /// <summary>Gets the unique ID for this metric provider.</summary>
    public string Id => MetricIds.CpuLoad;

    /// <summary>Gets the display name for this metric.</summary>
    public string DisplayName => "CPU";

    /// <summary>Gets the unit of measurement.</summary>
    public string Unit => "%";

    /// <summary>Gets or sets whether this provider is enabled.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set => _isEnabled = value;
    }

    /// <summary>Start the metric collection (no-op; sampling happens on demand via GetCurrentValue).</summary>
    public void Start() { }

    /// <summary>Stop the metric collection and reset the baseline.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _hasBaseline = false;
            _lastSample = default;
            _currentValue = 0;
        }
    }

    /// <summary>Set the target process ID (unused for system-wide CPU load).</summary>
    public void SetTargetProcess(int? pid, string? processName = null) { }

    /// <summary>
    /// Samples the system and returns the current CPU load percentage.
    /// The first sample after start initializes the baseline and returns 0.
    /// </summary>
    public double GetCurrentValue()
    {
        lock (_lock)
        {
            if (!_isEnabled)
            {
                return _currentValue;
            }

            (ulong Idle, ulong Kernel, ulong User) sample = _samplingDelegate();

            if (!_hasBaseline)
            {
                _lastSample = sample;
                _hasBaseline = true;
                return 0;
            }

            ulong idleDelta = SafeDelta(sample.Idle, _lastSample.Idle);
            ulong kernelDelta = SafeDelta(sample.Kernel, _lastSample.Kernel);
            ulong userDelta = SafeDelta(sample.User, _lastSample.User);

            // Total CPU time = kernelDelta + userDelta (kernel includes idle).
            ulong total = unchecked(kernelDelta + userDelta);

            double load = 0.0;
            if (total > 0)
            {
                ulong kernelExcludingIdle = kernelDelta >= idleDelta ? kernelDelta - idleDelta : 0;
                ulong busy = unchecked(kernelExcludingIdle + userDelta);

                load = (busy / (double)total) * 100.0;
                if (load < 0.0)
                {
                    load = 0.0;
                }
                else if (load > 100.0)
                {
                    load = 100.0;
                }
            }

            _currentValue = load;
            _lastSample = sample;
            return _currentValue;
        }
    }

    /// <summary>
    /// Computes a non-negative time delta, treating counter wraparound
    /// (current below previous) as zero delta.
    /// </summary>
    private static ulong SafeDelta(ulong current, ulong previous)
    {
        return current >= previous ? current - previous : 0;
    }

    public void Dispose() { }
}
