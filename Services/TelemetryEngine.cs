namespace Kestrel.Services;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// High-precision telemetry engine that polls enabled metric providers on a
/// configurable interval (250 ms / 500 ms / 1000 ms, default 1000 ms).
/// Marshals lightweight value updates to the UI thread with minimal allocations.
/// </summary>
public class TelemetryEngine : INotifyPropertyChanged, IDisposable
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SettingsService? _settingsService;
    private readonly object _lock = new();

    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private Task? _pollingTask;
    private readonly ConcurrentDictionary<string, double> _currentValues = new();
    private bool _isRunning;
    private int _pollingIntervalMs = AppSettings.DefaultPollingIntervalMs;
    private Dispatcher? _dispatcher;

    public TelemetryEngine(IServiceScopeFactory scopeFactory, SettingsService? settingsService = null)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _settingsService = settingsService;
        if (_settingsService != null)
        {
            _pollingIntervalMs = _settingsService.Settings.PollingIntervalMs;
            _settingsService.SettingsChanged += OnSettingsChanged;
        }
    }

    /// <summary>
    /// Event triggered when a metric value changes.
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets the current polling interval in milliseconds.
    /// </summary>
    public int PollingIntervalMs => _pollingIntervalMs;

    /// <summary>
    /// Gets the current value of a metric by provider ID.
    /// </summary>
    /// <param name="providerId">The provider ID.</param>
    /// <param name="value">The current value, or 0 if not found.</param>
    /// <returns>True if the value was found; otherwise false.</returns>
    public bool TryGetCurrentValue(string providerId, out double value)
    {
        return _currentValues.TryGetValue(providerId, out value);
    }

    /// <summary>
    /// Gets the current value of a metric by provider ID.
    /// </summary>
    /// <param name="providerId">The provider ID.</param>
    /// <returns>The current value, or 0 if not found.</returns>
    public double GetCurrentValue(string providerId)
    {
        return _currentValues.TryGetValue(providerId, out double value) ? value : 0;
    }

    /// <summary>
    /// Start the telemetry polling loop.
    /// </summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_isRunning)
                return;

            _isRunning = true;
            _pollingIntervalMs = ResolvePollingInterval();
            _dispatcher = Application.Current?.Dispatcher;
            var cts = _cts = new CancellationTokenSource();
            var timer = _timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_pollingIntervalMs));
            _pollingTask = Task.Run(() => PollMetricsAsync(timer, cts.Token));
        }
    }

    /// <summary>
    /// Stop the telemetry polling loop.
    /// </summary>
    public void Stop()
    {
        Task? taskToWait;
        PeriodicTimer? timerToDispose;
        CancellationTokenSource? ctsToCancel;

        lock (_lock)
        {
            if (!_isRunning)
                return;

            _isRunning = false;
            ctsToCancel = _cts;
            _cts = null;
            timerToDispose = _timer;
            _timer = null;
            taskToWait = _pollingTask;
            _pollingTask = null;
        }

        try
        {
            ctsToCancel?.Cancel();
            timerToDispose?.Dispose();
            taskToWait?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Error stopping telemetry engine: {ex.Message}");
        }
        finally
        {
            ctsToCancel?.Dispose();
        }
    }

    /// <summary>
    /// Sets the polling interval (250, 500, or 1000 ms; invalid values are
    /// normalized). When the engine is running, the polling loop is recreated
    /// so the timer picks up the new cadence without leaking timers.
    /// </summary>
    /// <param name="intervalMs">The polling interval in milliseconds.</param>
    public void SetPollingInterval(int intervalMs)
    {
        int normalized = AppSettings.NormalizePollingIntervalMs(intervalMs);
        lock (_lock)
        {
            if (_pollingIntervalMs == normalized)
                return;
            _pollingIntervalMs = normalized;
        }

        if (_isRunning)
        {
            // Recreate the polling loop so the timer uses the new interval.
            Stop();
            Start();
        }
    }

    /// <summary>
    /// Resolves the configured polling interval, preferring the injected
    /// settings when available.
    /// </summary>
    private int ResolvePollingInterval()
    {
        return _settingsService?.Settings.PollingIntervalMs ?? _pollingIntervalMs;
    }

    /// <summary>
    /// Reacts to settings changes (e.g., a new PollingIntervalMs) by
    /// propagating the configured interval to the polling loop.
    /// </summary>
    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_settingsService != null)
        {
            SetPollingInterval(_settingsService.Settings.PollingIntervalMs);
        }
    }

    /// <summary>
    /// Poll all enabled metric providers and update current values.
    /// </summary>
    private async Task PollMetricsAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                PollOnceAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when timer is cancelled or disposed
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Telemetry engine error: {ex.Message}");
        }
    }

    /// <summary>
    /// Poll the providers resolved from a fresh DI scope and apply the
    /// freshly collected values.
    /// </summary>
    private void PollOnceAsync(CancellationToken cancellationToken)
    {
        var valuesToUpdate = new Dictionary<string, double>();

        using var scope = _scopeFactory.CreateScope();
        var metricProviders = scope.ServiceProvider.GetServices<IMetricProvider>();

        foreach (var provider in metricProviders)
        {
            // Propagate the configured polling interval to providers that
            // support it (e.g., FpsMetricProvider derives its debounce from it).
            if (provider is IPollingIntervalAware intervalAware)
            {
                intervalAware.SetPollingInterval(_pollingIntervalMs);
            }

            if (!provider.IsEnabled)
            {
                // Disabled providers are skipped: no polling, and any stale
                // cached value is cleared so disabled providers report nothing.
                _currentValues.TryRemove(provider.Id, out _);
                continue;
            }

            try
            {
                double value = provider.GetCurrentValue();
                valuesToUpdate[provider.Id] = value;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Error getting value from {provider.Id}: {ex.Message}");
            }
        }

        if (cancellationToken.IsCancellationRequested)
            return;

        if (_dispatcher != null)
        {
            // Use BeginInvoke to prevent shutdown deadlocks with the UI thread.
            _dispatcher.BeginInvoke(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                foreach (var kvp in valuesToUpdate)
                {
                    _currentValues[kvp.Key] = kvp.Value;
                    OnPropertyChanged(kvp.Key);
                }
            });
        }
        else
        {
            // Headless (no UI dispatcher): apply inline so values are
            // immediately visible to callers.
            foreach (var kvp in valuesToUpdate)
            {
                _currentValues[kvp.Key] = kvp.Value;
                OnPropertyChanged(kvp.Key);
            }
        }
    }

    /// <summary>
    /// Notify listeners of property changes.
    /// </summary>
    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Dispose the engine and stop polling.
    /// </summary>
    public void Dispose()
    {
        Stop();
        _currentValues.Clear();
        GC.SuppressFinalize(this);
    }
}
