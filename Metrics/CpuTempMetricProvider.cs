namespace Kestrel.Metrics;

using System.Management;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;

/// <summary>
/// Seam for CPU temperature backends. Backends expose raw deci-Kelvin
/// thermal zone readings (e.g., MSAcpi_ThermalZoneTemperature values).
/// </summary>
public interface ICpuTemperatureSource
{
    /// <summary>Gets a value indicating whether this source is supported.</summary>
    bool IsSupported { get; }

    /// <summary>Gets the current raw deci-Kelvin temperature, or null when unavailable.</summary>
    double? GetTemperatureDeciKelvin();
}

/// <summary>
/// Default driverless OS thermal source: reads MSAcpi_ThermalZoneTemperature
/// values (deci-Kelvin) via WMI (root\wmi, class __ThermalZoneTemperature).
/// Returns null when the WMI thermal zone query is unavailable.
/// </summary>
public sealed class WmiCpuTemperatureSource : ICpuTemperatureSource
{
    private double? _temperature;
    private bool _isSupported;

    /// <summary>
    /// Attempts to create the default WMI thermal zone source by probing the
    /// WMI query once. Returns null when the query is unavailable.
    /// </summary>
    public static WmiCpuTemperatureSource? TryCreate()
    {
        try
        {
            var source = new WmiCpuTemperatureSource();
            source.TryRefresh();
            return source.IsSupported ? source : null;
        }
        catch
        {
            return null;
        }
    }

    /// <inheritdoc />
    public bool IsSupported => _isSupported;

    /// <inheritdoc />
    public double? GetTemperatureDeciKelvin()
    {
        if (!_isSupported)
        {
            TryRefresh();
            if (!_isSupported)
            {
                return null;
            }
        }

        return _temperature;
    }

    /// <summary>
    /// Queries the MSAcpi thermal zone temperatures (deci-Kelvin) via WMI.
    /// The first zone with a positive raw value is cached as the current reading.
    /// Never throws.
    /// </summary>
    private void TryRefresh()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT ThermalZoneTemperature FROM __ThermalZoneTemperature");
            foreach (ManagementObject zone in searcher.Get())
            {
                if (zone["ThermalZoneTemperature"] is uint raw && raw > 0)
                {
                    _temperature = raw;
                    _isSupported = true;
                    return;
                }
            }

            _isSupported = false;
        }
        catch
        {
            // WMI unavailable: unsupported.
        }
    }
}

/// <summary>
/// CPU temperature metric provider (cpu.temp), reported in degrees Celsius.
/// The thermal source is never probed unless the opt-in setting
/// (<see cref="AppSettings.EnableCpuTemperatureSensor"/>) is enabled and
/// the provider is enabled. Safe driverless OS thermal sources (WMI) or an
/// injected <see cref="ICpuTemperatureSource"/> are used when opted in.
/// </summary>
public sealed class CpuTempMetricProvider : IMetricProvider, IDisposable
{
    // Plausible temperature range in degrees Celsius.
    private const double MinSupportedCelsius = 10.0;
    private const double MaxSupportedCelsius = 115.0;

    private readonly AppSettings? _settings;
    private readonly ICpuTemperatureSource? _source;
    private readonly object _lock = new();
    private bool _isEnabled;
    private bool _isSupported;
    private double _currentValue;
    private ICpuTemperatureSource? _defaultSource;
    private bool _defaultSourceAttempted;

    /// <summary>
    /// Creates a CPU temperature metric provider.
    /// </summary>
    /// <param name="settings">The application settings; the opt-in gate reads <c>EnableCpuTemperatureSensor</c>.</param>
    /// <param name="source">Optional explicit thermal source (overrides the default WMI source).</param>
    public CpuTempMetricProvider(AppSettings? settings = null, ICpuTemperatureSource? source = null)
    {
        _settings = settings;
        _source = source;
    }

    /// <inheritdoc />
    public string Id => MetricIds.CpuTemp;

    /// <inheritdoc />
    public string DisplayName => "CPU Temp";

    /// <inheritdoc />
    public string Unit => "°C";

    /// <summary>Gets a value indicating whether this provider is currently supported.</summary>
    public bool IsSupported => _isSupported;

    /// <summary>Gets or sets whether this provider is enabled.</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set => _isEnabled = value;
    }

    /// <summary>Start the metric collection (no-op; sampling happens on demand via GetCurrentValue).</summary>
    public void Start() { }

    /// <summary>Stop the metric collection (no-op).</summary>
    public void Stop() { }

    /// <summary>Set the target process ID (unused for system-wide CPU temperature).</summary>
    public void SetTargetProcess(int? pid, string? processName = null) { }

    /// <summary>
    /// Samples the CPU temperature and returns it in degrees Celsius.
    /// The thermal source is never probed unless the opt-in setting is enabled
    /// and the provider is enabled; otherwise 0 is returned. Invalid readings
    /// (unavailable or outside the plausible 10..115 °C range) are ignored safely.
    /// </summary>
    public double GetCurrentValue()
    {
        lock (_lock)
        {
            if (!IsOptInEnabled() || !_isEnabled)
            {
                // Never probe the thermal backend unless explicitly opted in
                // and the provider is enabled; report 0.
                return 0.0;
            }

            ICpuTemperatureSource? source = ResolveSource();
            if (source is null || !source.IsSupported)
            {
                // Thermal source unavailable: unsupported, report 0.
                _isSupported = false;
                _currentValue = 0.0;
                return _currentValue;
            }

            _isSupported = true;

            double? raw;
            try
            {
                raw = source.GetTemperatureDeciKelvin();
            }
            catch
            {
                // Query failure: treat as no reading.
                raw = null;
            }

            if (raw is null || !TryConvertDeciKelvinToCelsius(raw.Value, out double celsius))
            {
                // No valid reading: ignore safely, keep the last valid value.
                return _currentValue;
            }

            _currentValue = celsius;
            return _currentValue;
        }
    }

    /// <summary>
    /// Converts a raw deci-Kelvin value to degrees Celsius: celsius = raw / 10.0 - 273.15.
    /// Returns false when the value is outside the plausible range (10..115 °C).
    /// </summary>
    /// <param name="deciKelvin">Raw temperature in deci-Kelvin.</param>
    /// <param name="celsius">The converted temperature in degrees Celsius.</param>
    public static bool TryConvertDeciKelvinToCelsius(double deciKelvin, out double celsius)
    {
        celsius = deciKelvin / 10.0 - 273.15;
        return celsius >= MinSupportedCelsius && celsius <= MaxSupportedCelsius;
    }

    /// <summary>Gets a value indicating whether the opt-in setting is enabled.</summary>
    private bool IsOptInEnabled()
    {
        return _settings is not null && _settings.EnableCpuTemperatureSensor;
    }

    /// <summary>
    /// Resolves the thermal source: the explicit injected source, or the
    /// default WMI source (created lazily, only after the opt-in gate passes).
    /// </summary>
    private ICpuTemperatureSource? ResolveSource()
    {
        if (_source is not null)
        {
            return _source;
        }

        if (!_defaultSourceAttempted)
        {
            _defaultSourceAttempted = true;
            _defaultSource = WmiCpuTemperatureSource.TryCreate();
        }

        return _defaultSource;
    }

    public void Dispose() { }
}
