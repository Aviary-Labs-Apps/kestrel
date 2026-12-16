namespace Kestrel.Metrics;

using System.Diagnostics;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Interop;

/// <summary>
/// Contract for a frame telemetry source that caches <see cref="FrameTelemetrySnapshot"/>
/// values derived from a single ETW session.
/// </summary>
public interface IFrameTelemetrySource
{
    /// <summary>Gets the latest cached frame telemetry snapshot, or null when none is available.</summary>
    FrameTelemetrySnapshot? CurrentSnapshot { get; }

    /// <summary>Gets a value indicating whether at least one metric consumer is enabled.</summary>
    bool HasActiveConsumer { get; }

    /// <summary>Recomputes the cached snapshot for the current target process.</summary>
    void RefreshSnapshot();

    /// <summary>Resets the session-wide maximum FPS tracking without clearing frame accumulation.</summary>
    void ResetSessionMax();

    /// <summary>Registers or unregisters a metric consumer by metric id.</summary>
    void SetConsumerEnabled(string metricId, bool enabled);

    /// <summary>Sets the target process ID for FPS tracking.</summary>
    /// <param name="pid">Process ID, or null for auto-detection (foreground window).</param>
    void SetTargetProcess(int? pid);
}

/// <summary>
/// FPS metric provider using ETW to capture frame presentation events from DXGI.
/// The measurement pipeline mirrors Intel PresentMon (the reference implementation for
/// present-based FPS meters): per-target-PID DXGI Present events are timestamped with QPC,
/// aggregated in a sliding ~1 second window, and reported as 1000 / average frame time.
/// Supports both automatic (foreground window) and manual (selected process) modes.
/// The provider doubles as the frame telemetry source: it caches a <see cref="FrameTelemetrySnapshot"/>
/// (average FPS, max FPS, 1%/0.1% lows, average frame time) derived from the same ETW
/// session, and derived metric adapters read from that snapshot.
/// </summary>
public class FpsMetricProvider : IMetricProvider, IPollingIntervalAware, IFrameTelemetrySource, IDisposable
{
    private const string SessionName = "Kestrel-ETW-Session";
    private static readonly Guid DxgiProviderGuid = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");

    // Microsoft-Windows-DXGI event IDs: Present_Start and PresentMultiplaneOverlay_Start.
    private const int DxgiPresentStartId = 42;
    private const int DxgiPresentMpoStartId = 55;

    private readonly object _lock = new();
    private readonly object _countsLock = new();
    private readonly object _consumerLock = new();
    private readonly Dictionary<int, FrameRateWindow> _frameWindows = new();
    private readonly HashSet<string> _activeConsumers = new();

    private TraceEventSession? _session;
    private Thread? _processingThread;
    private int? _targetPid;
    private bool _isEnabled;
    private bool _isStarted;
    private double _fps;
    private long _lastPollTick = -1;
    private long _qpcBase = -1;
    private long _stopwatchBase = -1;
    private int? _pollIntervalMs;
    private FrameTelemetrySnapshot? _cachedSnapshot;
    private int? _lastTargetPid;

    /// <summary>
    /// Gets the unique ID for this metric provider.
    /// </summary>
    public string Id => MetricIds.FpsAvg;

    /// <summary>
    /// Gets the display name for this metric.
    /// </summary>
    public string DisplayName => "FPS";

    /// <summary>
    /// Gets the unit of measurement.
    /// </summary>
    public string Unit => "FPS";

    /// <summary>
    /// Gets or sets whether this provider is enabled.
    /// Setting this also registers the provider's own metric id as a consumer,
    /// which drives the ETW session start/stop lifecycle.
    /// </summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            lock (_lock)
            {
                if (_isEnabled == value)
                    return;
                _isEnabled = value;
            }

            // The provider is itself a consumer of the shared source; registering it
            // also drives the ETW session start/stop lifecycle.
            SetConsumerEnabled(Id, value);
        }
    }

    /// <summary>
    /// Start the ETW session and register for DXGI Present events.
    /// </summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_isStarted)
                return;

            try
            {
                CleanupExistingSession();

                var session = new TraceEventSession(SessionName, null)
                {
                    StopOnDispose = true
                };

                // Only the DXGI runtime provider is consumed. Kernel-side DxgKrnl events
                // (Blit/Present_Info) describe the same presents and would double-count
                // frames if added; PresentMon uses them only for correlation, not counting.
                session.EnableProvider(
                    DxgiProviderGuid,
                    TraceEventLevel.Informational,
                    0xFFFFFFFFFFFFFFFF
                );

                session.Source.Dynamic.All += OnDynamicEvent;

                _session = session;
                _isStarted = true;

                _processingThread = new Thread(() => ProcessEvents(session))
                {
                    IsBackground = true,
                    Name = "Kestrel-ETW-Consumer"
                };
                _processingThread.Start();
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Failed to start FPS metric provider: {ex.Message}");
                Stop();
            }
        }
    }

    /// <summary>
    /// Stop the ETW session and cleanup resources.
    /// </summary>
    public void Stop()
    {
        TraceEventSession? sessionToStop;
        Thread? threadToJoin;

        lock (_lock)
        {
            if (!_isStarted && _session == null)
                return;

            _isStarted = false;
            sessionToStop = _session;
            _session = null;
            threadToJoin = _processingThread;
            _processingThread = null;
        }

        try
        {
            sessionToStop?.Source?.StopProcessing();
            sessionToStop?.Stop(noThrow: true);
            sessionToStop?.Dispose();
            threadToJoin?.Join(TimeSpan.FromSeconds(1));
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Failed to stop FPS metric provider: {ex.Message}");
        }

        lock (_countsLock)
        {
            _frameWindows.Clear();
            _fps = 0;
            _lastPollTick = -1;
            _qpcBase = -1;
            _stopwatchBase = -1;
            _cachedSnapshot = null;
            _lastTargetPid = null;
        }
    }

    /// <summary>
    /// Set the target process ID for FPS tracking.
    /// </summary>
    /// <param name="pid">Process ID, or null for auto-detection (foreground window).</param>
    public void SetTargetProcess(int? pid)
    {
        lock (_lock)
        {
            _targetPid = pid;
        }
    }

    /// <summary>
    /// Sets the polling interval (in milliseconds) used to derive the minimum
    /// poll debounce for <see cref="UpdateFps"/>. When called, the debounce
    /// becomes Math.Min(200, pollIntervalMs / 2); otherwise the historical
    /// default of 500 ms applies.
    /// </summary>
    /// <param name="pollIntervalMs">The polling interval in milliseconds.</param>
    public void SetPollingInterval(int pollIntervalMs)
    {
        lock (_lock)
        {
            _pollIntervalMs = pollIntervalMs;
        }
    }

    /// <summary>
    /// Gets the minimum poll debounce in milliseconds derived from the
    /// configured polling interval (500 ms when unset).
    /// </summary>
    public int GetMinimumPollDebounceMs()
    {
        lock (_lock)
        {
            return ResolveMinimumPollDebounceMs(_pollIntervalMs);
        }
    }

    /// <summary>
    /// Computes the minimum poll debounce in milliseconds for a configured
    /// poll interval: Math.Min(200, pollIntervalMs / 2) when a poll interval
    /// is configured; otherwise the historical default of 500 ms.
    /// </summary>
    /// <param name="pollIntervalMs">The configured polling interval, or null when unset.</param>
    /// <returns>The minimum poll debounce in milliseconds.</returns>
    public static int ResolveMinimumPollDebounceMs(int? pollIntervalMs)
    {
        if (pollIntervalMs.HasValue)
        {
            return Math.Min(200, pollIntervalMs.Value / 2);
        }

        return 500;
    }

    /// <summary>
    /// Compute and return the latest FPS value for the active target process.
    /// </summary>
    public double GetCurrentValue()
    {
        return UpdateFps();
    }

    // ----- IFrameTelemetrySource implementation -----

    /// <summary>
    /// Gets the latest cached frame telemetry snapshot, or null when none is available.
    /// </summary>
    public FrameTelemetrySnapshot? CurrentSnapshot
    {
        get
        {
            lock (_countsLock)
            {
                return _cachedSnapshot;
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether at least one metric consumer is enabled.
    /// </summary>
    public bool HasActiveConsumer
    {
        get
        {
            lock (_consumerLock)
            {
                return _activeConsumers.Count > 0;
            }
        }
    }

    /// <summary>
    /// Recomputes the cached snapshot for the current target process.
    /// </summary>
    public void RefreshSnapshot()
    {
        long now = Stopwatch.GetTimestamp();
        int targetPid = ResolveTargetPid();
        lock (_countsLock)
        {
            if (targetPid > 0)
            {
                FrameRateWindow window = GetOrCreateWindow(targetPid);
                if (targetPid != _lastTargetPid)
                {
                    // A new target process starts with fresh session-max tracking.
                    window.ResetSessionMax();
                    _lastTargetPid = targetPid;
                }

                _cachedSnapshot = window.ComputeSnapshot(now);
            }
            else
            {
                _cachedSnapshot = null;
            }
        }
    }

    /// <summary>
    /// Resets the session-wide maximum FPS tracking without clearing frame accumulation.
    /// </summary>
    public void ResetSessionMax()
    {
        lock (_countsLock)
        {
            foreach (FrameRateWindow window in _frameWindows.Values)
            {
                window.ResetSessionMax();
            }
        }

        // Recompute the cached snapshot so MaxFps reflects the reset.
        RefreshSnapshot();
    }

    /// <summary>
    /// Registers or unregisters a metric consumer by metric id.
    /// When no FPS-section consumer remains enabled, the ETW session is stopped.
    /// </summary>
    public void SetConsumerEnabled(string metricId, bool enabled)
    {
        lock (_consumerLock)
        {
            if (enabled)
            {
                _activeConsumers.Add(metricId);
            }
            else
            {
                _activeConsumers.Remove(metricId);
            }
        }

        SyncSessionWithConsumers();
    }

    private void SyncSessionWithConsumers()
    {
        bool anyFpsConsumer;
        lock (_consumerLock)
        {
            anyFpsConsumer = false;
            foreach (string metricId in _activeConsumers)
            {
                if (IsFpsMetricId(metricId))
                {
                    anyFpsConsumer = true;
                    break;
                }
            }
        }

        lock (_lock)
        {
            if (anyFpsConsumer && !_isStarted)
            {
                Start();
            }
            else if (!anyFpsConsumer && _isStarted)
            {
                Stop();
            }
        }
    }

    private static bool IsFpsMetricId(string metricId)
    {
        switch (metricId)
        {
            case MetricIds.FpsAvg:
            case MetricIds.FpsMax:
            case MetricIds.FpsLow1:
            case MetricIds.FpsLow01:
            case MetricIds.FpsFrametime:
                return true;
            default:
                return false;
        }
    }

    private void ProcessEvents(TraceEventSession session)
    {
        try
        {
            session.Source.Process();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"ETW event processing stopped: {ex.Message}");
        }
    }

    private void OnDynamicEvent(TraceEvent data)
    {
        if (!_isStarted || data.ProcessID <= 0 || data.ProviderGuid != DxgiProviderGuid)
            return;

        int eventId = (int)data.ID;
        if (eventId != DxgiPresentStartId && eventId != DxgiPresentMpoStartId)
            return;

        // Convert the event's QPC timestamp to Stopwatch ticks so it is directly comparable
        // with Stopwatch.GetTimestamp() used for staleness checks.
#pragma warning disable CS0618 // TimeStampQPC is flagged discouraged but remains the raw QPC source.
        long qpc = data.TimeStampQPC;
#pragma warning restore CS0618

        lock (_countsLock)
        {
            long timestamp = ToStopwatchTicksLocked(qpc);
            long receivedTick = Stopwatch.GetTimestamp();

            FrameRateWindow window = GetOrCreateWindow(data.ProcessID);
            window.AddFrame(timestamp, receivedTick);
        }
    }

    /// <summary>
    /// Convert a raw QPC event timestamp to Stopwatch ticks by anchoring the two clocks
    /// together: on first use, sample QueryPerformanceCounter() and Stopwatch.GetTimestamp()
    /// at the same instant and keep both as origins. Both clocks tick at Stopwatch.Frequency
    /// on Windows (Stopwatch is a thin wrapper over QPC), so the conversion is a pure offset
    /// subtraction with no frequency estimate involved. Caller must hold <see cref="_countsLock"/>.
    /// </summary>
    private long ToStopwatchTicksLocked(long qpc)
    {
        if (_qpcBase < 0 || _stopwatchBase < 0)
        {
            _qpcBase = Win32Native.GetQpcCounter();
            _stopwatchBase = Stopwatch.GetTimestamp();
        }

        return _stopwatchBase + (qpc - _qpcBase);
    }

    private void FlushSession()
    {
        TraceEventSession? session;
        lock (_lock)
        {
            if (!_isStarted)
                return;

            session = _session;
        }

        if (session == null)
            return;

        try
        {
            session.Flush();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Failed to flush ETW session: {ex.Message}");
        }
    }

    private static void CleanupExistingSession()
    {
        try
        {
            using var existing = TraceEventSession.GetActiveSession(SessionName);
            existing?.Stop(noThrow: true);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private int ResolveTargetPid()
    {
        int? manualPid;
        lock (_lock)
        {
            manualPid = _targetPid;
        }

        if (manualPid.HasValue)
            return manualPid.Value;

        nint foregroundHwnd = Win32Native.GetForegroundWindow();
        if (foregroundHwnd != IntPtr.Zero &&
            Win32Native.GetWindowThreadProcessId(foregroundHwnd, out int pid) &&
            pid > 0)
        {
            return pid;
        }

        return 0;
    }

    /// <summary>
    /// Update FPS by flushing pending ETW buffers and evaluating the target process's sliding
    /// frame-time window. Frames are averaged per PresentMon (1000 / mean inter-frame time);
    /// when a process presents nothing in the window, the last value is held instead of dropping to zero.
    /// The computed snapshot is cached for derived metric adapters.
    /// </summary>
    /// <returns>The current FPS value.</returns>
    public double UpdateFps()
    {
        long now = Stopwatch.GetTimestamp();

        lock (_countsLock)
        {
            if (_lastPollTick < 0)
            {
                _lastPollTick = now;
                return _fps;
            }

            // Skip windows shorter than the configured minimum poll debounce to avoid noisy readings.
            double elapsedMs = (now - _lastPollTick) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < ResolveMinimumPollDebounceMs(_pollIntervalMs))
                return _fps;

            _lastPollTick = now;
        }

        // Flush kernel ETW buffers so low-rate Present streams aren't held past the poll boundary.
        FlushSession();

        int targetPid = ResolveTargetPid();
        now = Stopwatch.GetTimestamp();

        lock (_countsLock)
        {
            FrameTelemetrySnapshot? snapshot = null;
            if (targetPid > 0)
            {
                FrameRateWindow window = GetOrCreateWindow(targetPid);
                if (targetPid != _lastTargetPid)
                {
                    // A new target process starts with fresh session-max tracking.
                    window.ResetSessionMax();
                    _lastTargetPid = targetPid;
                }

                snapshot = window.ComputeSnapshot(now);
                _cachedSnapshot = snapshot;
            }

            if (snapshot != null)
            {
                _fps = snapshot.AverageFps;
            }
            // No frames in the window: hold the last value, like PresentMon does for
            // processes that pause rendering (minimized/paused games).

            return _fps;
        }
    }

    /// <summary>
    /// Gets or creates the frame window for the given process ID.
    /// Caller must hold <see cref="_countsLock"/>.
    /// </summary>
    private FrameRateWindow GetOrCreateWindow(int pid)
    {
        if (!_frameWindows.TryGetValue(pid, out FrameRateWindow? window))
        {
            window = new FrameRateWindow();
            _frameWindows[pid] = window;
        }

        return window;
    }

    /// <summary>
    /// Dispose the provider and stop the ETW session.
    /// </summary>
    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}
