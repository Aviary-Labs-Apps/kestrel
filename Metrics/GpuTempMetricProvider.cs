namespace Kestrel.Metrics;

using System.Runtime.InteropServices;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Interop;

/// <summary>
/// Seam for GPU temperature backends. Backends wrap user-mode vendor libraries
/// (NVML for NVIDIA, AMD ADL, Intel IGCL) and are injected into
/// <see cref="GpuTempMetricProvider"/> so tests can supply fakes.
/// </summary>
public interface IGpuTemperatureBackend
{
    /// <summary>Gets a value indicating whether this backend is supported.</summary>
    bool IsSupported { get; }

    /// <summary>Gets the current GPU temperature in degrees Celsius, or null when unavailable.</summary>
    double? GetTemperature();

    /// <summary>Shuts down and releases the backend's native resources. Safe to call multiple times.</summary>
    void Shutdown();
}

/// <summary>
/// NVML (NVIDIA) backend: dynamically loads nvml.dll (user-mode vendor library) via
/// <see cref="NativeLibrary.TryLoad"/> and resolves the NVML entry points
/// nvmlInit_v2, nvmlDeviceGetHandleByIndex_v2, nvmlDeviceGetTemperature, nvmlShutdown.
/// The entry points are then invoked through P/Invoke stubs (Cdecl) declared in
/// <see cref="Kestrel.Interop.Win32Native"/>.
/// </summary>
internal sealed class NvmlGpuTemperatureBackend : IGpuTemperatureBackend
{
    // NVML_TEMPERATURE_GPU sensor type (nvml.h).
    private const int NvmlTemperatureSensorGpu = 0;

    private static readonly string[] RequiredSymbols =
    {
        "nvmlInit_v2",
        "nvmlDeviceGetHandleByIndex_v2",
        "nvmlDeviceGetTemperature",
        "nvmlShutdown"
    };

    private IntPtr _libraryHandle;
    private bool _isNvmlInitialized;
    private bool _isInitialized;
    private IntPtr _device;

    /// <summary>
    /// Probes for nvml.dll and resolves the required NVML entry points.
    /// Returns null when nvml.dll or any required export is unavailable.
    /// </summary>
    public static NvmlGpuTemperatureBackend? TryCreate()
    {
        try
        {
            if (!NativeLibrary.TryLoad("nvml.dll", out IntPtr libraryHandle) || libraryHandle == IntPtr.Zero)
            {
                return null;
            }

            foreach (string symbol in RequiredSymbols)
            {
                if (NativeLibrary.GetExport(libraryHandle, symbol) == IntPtr.Zero)
                {
                    NativeLibrary.Free(libraryHandle);
                    return null;
                }
            }

            return new NvmlGpuTemperatureBackend
            {
                _libraryHandle = libraryHandle
            };
        }
        catch
        {
            return null;
        }
    }

    /// <inheritdoc />
    public bool IsSupported => _isInitialized;

    /// <summary>
    /// Gets the current GPU temperature in degrees Celsius, polling
    /// nvmlDeviceGetTemperature on every call (no cached startup reading).
    /// Returns null when the backend is not initialized or the NVML call
    /// fails.
    /// </summary>
    public double? GetTemperature()
    {
        if (!_isInitialized || _device == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            uint temp;
            if (NvmlStubs.NvmlDeviceGetTemperature(_device, NvmlTemperatureSensorGpu, out temp) != 0)
            {
                return null;
            }

            // nvmlDeviceGetTemperature returns the temperature in
            // whole degrees Celsius (nvml.h), not milli-degrees.
            return (double)temp;
        }
        catch
        {
            // Never throw.
            return null;
        }
    }

    /// <summary>
    /// Attempts to initialize NVML (nvmlInit_v2) and locate the device
    /// handle for device index 0 (nvmlDeviceGetHandleByIndex_v2).
    /// Never throws; failures leave the backend unsupported.
    /// </summary>
    internal void TryInitialize()
    {
        if (_isInitialized || _isNvmlInitialized)
        {
            return;
        }

        try
        {
            // nvmlInit_v2 must succeed before any device query.
            if (NvmlStubs.NvmlInit_v2() != 0)
            {
                return;
            }

            _isNvmlInitialized = true;

            // nvmlDeviceGetHandleByIndex_v2: acquire the handle for device index 0.
            IntPtr device;
            if (NvmlStubs.NvmlDeviceGetHandleByIndex_v2(0, out device) != 0 || device == IntPtr.Zero)
            {
                return;
            }

            _device = device;
            _isInitialized = true;
        }
        catch
        {
            // Any failure leaves the backend unsupported.
        }
    }

    /// <summary>
    /// Shuts down and frees the loaded library and function pointers.
    /// Safe to call multiple times.
    /// </summary>
    public void Shutdown()
    {
        try
        {
            if (_isNvmlInitialized)
            {
                NvmlStubs.NvmlShutdown();
            }
        }
        catch
        {
            // Shutdown must never throw.
        }

        try
        {
            if (_libraryHandle != IntPtr.Zero)
            {
                NativeLibrary.Free(_libraryHandle);
                _libraryHandle = IntPtr.Zero;
            }
        }
        catch
        {
            // Ignore free failures; the library handle is dropped either way.
        }

        _isNvmlInitialized = false;
        _isInitialized = false;
        _device = IntPtr.Zero;
    }
}

/// <summary>
/// GPU temperature metric provider (gpu.temp), reported in degrees Celsius.
/// </summary>
public sealed class GpuTempMetricProvider : IMetricProvider, IDisposable
{
    private IGpuTemperatureBackend? _backend;
    private readonly bool _createsDefaultBackend;
    private readonly object _lock = new();
    private bool _isEnabled;
    private bool _isSupported;
    private bool _defaultBackendCreated;
    private double _currentValue;

    /// <summary>
    /// Creates a provider that probes for user-mode vendor libraries (nvml.dll for NVIDIA) automatically.
    /// </summary>
    public GpuTempMetricProvider() : this(null)
    {
    }

    /// <summary>
    /// Creates a provider over the supplied backend (or null when unsupported).
    /// </summary>
    public GpuTempMetricProvider(IGpuTemperatureBackend? backend)
    {
        _backend = backend;
        _isSupported = backend?.IsSupported ?? false;
        _createsDefaultBackend = backend == null;
    }

    /// <summary>
    /// Creates the default backend by probing user-mode vendor libraries (nvml.dll for NVIDIA).
    /// </summary>
    public static IGpuTemperatureBackend? CreateDefaultBackend()
    {
        try
        {
            var backend = NvmlGpuTemperatureBackend.TryCreate();
            if (backend is null)
            {
                return null;
            }

            // Attempt an eager initialization so IsSupported reflects actual availability.
            backend.TryInitialize();
            return backend;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Gets the unique ID for this metric provider.</summary>
    public string Id => MetricIds.GpuTemp;

    /// <summary>Gets the display name for this metric.</summary>
    public string DisplayName => "GPU Temp";

    /// <summary>Gets the unit of measurement.</summary>
    public string Unit => "°C";

    /// <summary>Gets a value indicating whether this provider is currently supported.</summary>
    public bool IsSupported => _isSupported;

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
            // Live (default) backend: re-create on enable, shut down on
            // disable so handles do not leak while disabled.
            if (value)
            {
                EnsureBackend();
            }
            else
            {
                ShutdownBackend();
            }
        }
    }

    /// <summary>Start the metric collection (ensures the default backend exists).</summary>
    public void Start() => EnsureBackend();

    /// <summary>
    /// Stop the metric collection and shut down the backend, if any.
    /// Safe to call multiple times.
    /// </summary>
    public void Stop() => ShutdownBackend();

    /// <summary>Set the target process ID (unused for GPU temperature).</summary>
    public void SetTargetProcess(int? pid, string? processName = null) { }

    /// <summary>
    /// Samples the GPU temperature and returns it in degrees Celsius.
    /// When the provider is unsupported or the query fails, IsSupported becomes false
    /// and 0 is returned without throwing.
    /// </summary>
    public double GetCurrentValue()
    {
        lock (_lock)
        {
            if (!_isEnabled)
            {
                return _currentValue;
            }

            if (!_isSupported || _backend is null)
            {
                // Try to (re-)create the default backend lazily.
                EnsureBackend();
            }

            if (!_isSupported || _backend is null)
            {
                return 0.0;
            }

            try
            {
                double? temperature = _backend.GetTemperature();
                if (temperature is null || !temperature.HasValue || temperature.Value < 0.0)
                {
                    // Query failed: unsupported from now on, report 0.
                    _isSupported = false;
                    _currentValue = 0.0;
                    return _currentValue;
                }

                _currentValue = temperature.Value;
                return _currentValue;
            }
            catch
            {
                // Query failure: unsupported from now on, report 0.
                _isSupported = false;
                _currentValue = 0.0;
                return _currentValue;
            }
        }
    }

    public void Dispose() => ShutdownBackend();

    private void ShutdownBackend()
    {
        var backend = _backend;
        _backend = null;
        _isSupported = false;
        try
        {
            backend?.Shutdown();
        }
        catch
        {
            // Shutdown must never throw.
        }

        if (_createsDefaultBackend)
        {
            // Allow the default backend to be re-created when re-enabled.
            _defaultBackendCreated = false;
        }
    }

    /// <summary>
    /// Creates the default backend (probes nvml.dll) on first use.
    /// Injected backends are never re-created.
    /// </summary>
    private void EnsureBackend()
    {
        if (_backend is not null || !_createsDefaultBackend || _defaultBackendCreated)
        {
            return;
        }

        _defaultBackendCreated = true;
        _backend = CreateDefaultBackend();
        _isSupported = _backend?.IsSupported ?? false;
    }
}
