namespace Kestrel.Metrics;

using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Interop;

/// <summary>
/// GPU 3D engine utilization metric (gpu.load), tracked via Windows
/// PDH telemetry without kernel drivers.
/// </summary>
public sealed class GpuLoadMetricProvider : IMetricProvider, IDisposable
{
    private readonly Func<IEnumerable<double?>?>? _counterValuesProvider;
    private readonly object _lock = new();
    private bool _isEnabled;
    private bool _isQueryOpen;
    private IntPtr? _queryHandle;
    private IntPtr? _counterHandle;
    private double _currentValue;

    /// <summary>
    /// Creates a GPU load metric provider.
    /// </summary>
    /// <param name="counterValuesProvider">
    /// Optional counter reader: invoked on each sample to obtain the utilization
    /// percentage of each engine/adapter instance for the current collection.
    /// It returns null (warm-up / no GPU data), an empty collection (zero
    /// instances), or a collection with one value per instance. When null,
    /// the live PDH path (query opened in <see cref="Start"/>) is used.
    /// </param>
    public GpuLoadMetricProvider(Func<IEnumerable<double?>?>? counterValuesProvider = null)
    {
        _counterValuesProvider = counterValuesProvider;
    }

    /// <summary>Gets the unique ID for this metric provider.</summary>
    public string Id => MetricIds.GpuLoad;

    /// <summary>Gets the display name for this metric.</summary>
    public string DisplayName => "GPU";

    /// <summary>Gets the unit of measurement.</summary>
    public string Unit => "%";

    /// <summary>Gets or sets whether this provider is enabled.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled == value)
            {
                return;
            }

            _isEnabled = value;
            // Live mode: opening/closing the PDH query follows the
            // enable transition so handles do not leak while disabled.
            if (value)
            {
                Start();
            }
            else
            {
                Stop();
            }
        }
    }

    /// <summary>
    /// Start the metric collection. In live (non-injected) mode this opens a
    /// PDH query for the GPU Engine utilization counter.
    /// </summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_isQueryOpen || _counterValuesProvider != null)
            {
                return;
            }

            var handles = Win32Native.OpenGpuEngineQuery();
            if (handles is null)
            {
                // Headless / PDH unavailable: no GPU data will be available.
                return;
            }

            _queryHandle = handles.Value.Query;
            _counterHandle = handles.Value.Counter;
            _isQueryOpen = true;
        }
    }

    /// <summary>
    /// Stop the metric collection and close the PDH query, if open.
    /// Safe to call multiple times.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (!_isQueryOpen)
            {
                return;
            }

            if (_queryHandle.HasValue)
            {
                Win32Native.CloseGpuEngineQuery(_queryHandle.Value);
            }

            _isQueryOpen = false;
            _queryHandle = null;
            _counterHandle = null;
            _currentValue = 0;
        }
    }

    /// <summary>Set the target process ID (unused for system-wide GPU load).</summary>
    public void SetTargetProcess(int? pid, string? processName = null) { }

    /// <summary>
    /// Samples the GPU engine utilization and returns the current load percentage.
    /// Warm-up (null/empty counter data, e.g. PDH_CSTATUS_INVALID_DATA on the
    /// first collect) keeps the current value (0 until the first valid sample).
    /// </summary>
    public double GetCurrentValue()
    {
        lock (_lock)
        {
            if (!_isEnabled)
            {
                return _currentValue;
            }

            IEnumerable<double?>? values;
            try
            {
                if (_counterValuesProvider != null)
                {
                    values = _counterValuesProvider();
                }
                else if (_queryHandle.HasValue && _counterHandle.HasValue)
                {
                    // Live PDH path: collect on demand.
                    values = Win32Native.CollectGpuEngineUtilizations(_queryHandle.Value, _counterHandle.Value);
                }
                else
                {
                    // Query was never opened (Start not called): open
                    // on demand, then collect if the query is available.
                    if (!_isQueryOpen)
                    {
                        Start();
                    }

                    if (_queryHandle.HasValue && _counterHandle.HasValue)
                    {
                        values = Win32Native.CollectGpuEngineUtilizations(_queryHandle.Value, _counterHandle.Value);
                    }
                    else
                    {
                        values = null;
                    }
                }
            }
            catch
            {
                // Reader/collect failure: report no data (warm-up).
                values = null;
            }

            // Warm-up / zero-instance / headless: no valid sample yet.
            if (values is null || !values.Any())
            {
                return _currentValue;
            }

            _currentValue = ComputeAggregate(values);
            return _currentValue;
        }
    }

    /// <summary>
    /// Aggregation choice: the maximum across engine/adapter instances is used,
    /// because each instance's Utilization Percentage is an independent engine
    /// utilization; the metric reports the peak engine load. The result is
    /// clamped to [0, 100]. Null (invalid) entries are skipped.
    /// </summary>
    public static double ComputeAggregate(IEnumerable<double?>? values)
    {
        if (values is null)
        {
            return 0.0;
        }

        double max = double.MinValue;
        foreach (double? value in values)
        {
            if (value.HasValue && value.Value > max)
            {
                max = value.Value;
            }
        }

        if (max == double.MinValue)
        {
            return 0.0;
        }

        if (max < 0.0)
        {
            max = 0.0;
        }
        else if (max > 100.0)
        {
            max = 100.0;
        }

        return max;
    }

    public void Dispose() => Stop();
}
