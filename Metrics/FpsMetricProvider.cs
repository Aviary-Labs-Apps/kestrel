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

    /// <summary>
    /// Gets a value indicating whether the current resolved target has recent
    /// non-stale frames and is not excluded (used for auto-hide).
    /// </summary>
    bool HasActiveTargetFrames { get; }

    /// <summary>
    /// Gets the process name of the current resolved target, or null when
    /// the target cannot be resolved.
    /// </summary>
    string? CurrentTargetProcessName { get; }

    /// <summary>Recomputes the cached snapshot for the current target process.</summary>
    void RefreshSnapshot();

    /// <summary>Resets the session-wide maximum FPS tracking without clearing frame accumulation.</summary>
    void ResetSessionMax();

    /// <summary>Registers or unregisters a metric consumer by metric id.</summary>
    void SetConsumerEnabled(string metricId, bool enabled);

    /// <summary>Sets the target process ID for FPS tracking.</summary>
    /// <param name="pid">Process ID, or null for auto-detection (foreground window).</param>
    /// <param name="processName">Optional process name for manual targets; used to re-match the target when the PID has exited.</param>
    void SetTargetProcess(int? pid, string? processName = null);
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

    // Microsoft-Windows-DXGIKernel provider GUID: kernel-side DXGIs (OpenGL/legacy,
    // and D3D via the kernel) that are consumed only as a fallback.
    private static readonly Guid DxgKrnlProviderGuid = new("802EC45A-1E99-4B83-9920-87C98277BA9D");

    // Frame-time deltas below this value are duplicate swapchain bursts and are
    // not reported as valid frame deltas (mirrors FrameRateWindow.MinValidFrameTimeMs).
    private const double MinValidFrameTimeMs = 0.2;

    // Microsoft-Windows-DXGI event IDs: Present_Start and PresentMultiplaneOverlay_Start.
    private const int DxgiPresentStartId = 42;
    private const int DxgiPresentMpoStartId = 55;

    // Microsoft-Windows-DxgKrnl event IDs for present/flip/blit Info events.
    private const int DxgKrnlPresentInfoId = 0x00B8;
    private const int DxgKrnlFlipInfoId = 0x00A8;
    private const int DxgKrnlBlitInfoId = 0x00A6;

    private readonly object _lock = new();
    private readonly object _countsLock = new();
    private readonly object _frameDeltaLock = new();
    private readonly object _consumerLock = new();
    private readonly Dictionary<int, FrameRateWindow> _frameWindows = new();
    private readonly Dictionary<int, FrameRateWindow> _dxgKrnlWindows = new();
    private readonly Dictionary<int, long> _lastFrameTicksByPid = new();
    private readonly HashSet<string> _activeConsumers = new();

    /// <summary>
    /// Event invoked when a valid inter-frame time (frame delta) is observed for a
    /// target PID. Arguments are the target PID and the frame time in milliseconds.
    /// Used by the benchmark capture to record exact frame deltas from the same
    /// ETW session (no second session is created).
    /// </summary>
    public event Action<int, double>? FrameDeltaOccurred;

    private TraceEventSession? _session;
    private Thread? _processingThread;
    private int? _targetPid;
    private string? _manualTargetProcessName;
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
    /// Excluded process name entries used to gate <see cref="HasActiveTargetFrames"/>.
    /// Matched case-insensitively with or without the ".exe" suffix.
    /// </summary>
    public IReadOnlyList<string>? ExcludedProcesses { get; set; }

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

                // The DXGI runtime provider is consumed directly. Kernel-side DxgKrnl
                // events (Present/Flip/Blit Info) describe the same presents for
                // non-DXGI titles; they are recorded separately and only used as a
                // fallback, so DXGI presents are never double-counted.
                session.EnableProvider(
                    DxgiProviderGuid,
                    TraceEventLevel.Informational,
                    0xFFFFFFFFFFFFFFFF
                );

                session.EnableProvider(
                    DxgKrnlProviderGuid,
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
            _dxgKrnlWindows.Clear();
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
    /// <param name="processName">Optional process name for manual targets; used to re-match the target when the PID has exited.</param>
    public void SetTargetProcess(int? pid, string? processName = null)
    {
        lock (_lock)
        {
            _targetPid = pid;
            _manualTargetProcessName = processName;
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
    /// Gets a value indicating whether the current resolved target has recent
    /// non-stale frames and is not excluded. Used for auto-hide decisions.
    /// </summary>
    public bool HasActiveTargetFrames
    {
        get
        {
            lock (_lock)
            {
                int? targetPid = ResolveTargetPid();
                if (targetPid is not int pid || pid <= 0)
                {
                    return false;
                }

                string? processName = ResolveTargetProcessName(pid);
                if (processName is null || ProcessExclusions.IsExcluded(processName, ExcludedProcesses))
                {
                    return false;
                }

                lock (_countsLock)
                {
                    if (!_frameWindows.ContainsKey(pid) && !_dxgKrnlWindows.ContainsKey(pid))
                    {
                        return false;
                    }

                    FrameRateWindow? dxgiWindow = _frameWindows.TryGetValue(pid, out var dxgi) ? dxgi : null;
                    FrameRateWindow? dxgKrnlWindow = _dxgKrnlWindows.TryGetValue(pid, out var dxgKrnl) ? dxgKrnl : null;
                    FrameRateWindow? selected = SelectWindowForTarget(dxgiWindow, dxgKrnlWindow);
                    if (selected is null)
                    {
                        return false;
                    }

                    // ComputeSnapshot returns null when frames are stale or
                    // fewer than two valid frames exist.
                    return selected.ComputeSnapshot(Stopwatch.GetTimestamp()) is not null;
                }
            }
        }
    }

    /// <summary>
    /// Gets the process name of the current resolved target, or null.
    /// </summary>
    public string? CurrentTargetProcessName
    {
        get
        {
            lock (_lock)
            {
                int? targetPid = ResolveTargetPid();
                if (targetPid is not int pid || pid <= 0)
                {
                    return null;
                }

                if (!string.IsNullOrEmpty(_manualTargetProcessName))
                {
                    return _manualTargetProcessName;
                }

                return TryGetProcessName(pid);
            }
        }
    }

    /// <summary>
    /// Resolves the process name for a target PID: the manual target name
    /// when set, otherwise the live process name for the PID.
    /// </summary>
    private string? ResolveTargetProcessName(int pid)
    {
        if (!string.IsNullOrEmpty(_manualTargetProcessName))
        {
            return _manualTargetProcessName;
        }

        return TryGetProcessName(pid);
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
                FrameRateWindow window = GetOrCreateTargetWindowLocked(targetPid);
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
        if (!_isStarted || data.ProcessID <= 0)
            return;

        bool isDxgi = data.ProviderGuid == DxgiProviderGuid;
        bool isDxgkrnl = data.ProviderGuid == DxgKrnlProviderGuid;
        if (!isDxgi && !isDxgkrnl)
            return;

        int eventId = (int)data.ID;
        if (isDxgi)
        {
            if (eventId != DxgiPresentStartId && eventId != DxgiPresentMpoStartId)
                return;
        }
        else
        {
            // DxgKrnl is a fallback source: record its frames into the separate
            // window dictionary; they are never added to the DXGI windows.
            if (eventId != DxgKrnlPresentInfoId && eventId != DxgKrnlFlipInfoId && eventId != DxgKrnlBlitInfoId)
                return;
        }

        // Convert the event's QPC timestamp to Stopwatch ticks so it is directly comparable
        // with Stopwatch.GetTimestamp() used for staleness checks.
#pragma warning disable CS0618 // TimeStampQPC is flagged discouraged but remains the raw QPC source.
        long qpc = data.TimeStampQPC;
#pragma warning restore CS0618

        long eventTick;
        lock (_countsLock)
        {
            long timestamp = ToStopwatchTicksLocked(qpc);
            eventTick = timestamp;
            long receivedTick = Stopwatch.GetTimestamp();

            if (isDxgi)
            {
                FrameRateWindow window = GetOrCreateWindow(data.ProcessID);
                window.AddFrame(timestamp, receivedTick);
            }
            else
            {
                FrameRateWindow window = GetOrCreateDxgKrnlWindowLocked(data.ProcessID);
                window.AddFrame(timestamp, receivedTick);
            }
        }

        // Surface valid inter-frame deltas for this PID (used by the benchmark
        // capture) without creating a second ETW session.
        TrackFrameDelta(data.ProcessID, eventTick);
    }

    /// <summary>
    /// Tracks the last frame tick per PID and raises <see cref="FrameDeltaOccurred"/>
    /// with the inter-frame time (ms) for valid deltas (>= MinValidFrameTimeMs).
    /// Duplicate swapchain bursts (deltas below the minimum) are coalesced: the
    /// last tick is not advanced, matching FrameRateWindow frame-time semantics.
    /// </summary>
    private void TrackFrameDelta(int pid, long tick)
    {
        lock (_frameDeltaLock)
        {
            if (_lastFrameTicksByPid.TryGetValue(pid, out long last) && tick > last)
            {
                double frameTimeMs = (tick - last) * 1000.0 / Stopwatch.Frequency;
                if (frameTimeMs >= MinValidFrameTimeMs)
                {
                    FrameDeltaOccurred?.Invoke(pid, frameTimeMs);
                    _lastFrameTicksByPid[pid] = tick;
                }
            }
            else
            {
                _lastFrameTicksByPid[pid] = tick;
            }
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
        {
            // Manual mode: trust the saved PID when it matches a running process
            // with the saved process name; otherwise re-match by process name.
            int? resolved = ResolveManualTargetPid(manualPid.Value);
            return resolved ?? 0;
        }

        int? autoPid = ResolveAutoTargetPid();
        return autoPid ?? 0;
    }

    /// <summary>
    /// Resolve a manual target PID: the saved PID wins when it is alive and matches
    /// the saved process name; otherwise the target is re-matched by process name.
    /// Extracted as a pure helper so it can be unit tested without live Win32 access.
    /// </summary>
    /// <param name="manualPid">The saved manual target PID, or null.</param>
    /// <param name="manualProcessName">The saved manual target process name, or null.</param>
    /// <param name="pidToProcessName">Snapshot mapping of PID to process name.</param>
    /// <param name="pidIsRunning">Predicate reporting whether the given PID is running.</param>
    /// <returns>The resolved target PID, or null when no match is found.</returns>
    public static int? ResolveManualTarget(int? manualPid, string? manualProcessName,
        IReadOnlyDictionary<int, string?>? pidToProcessName, Func<int, bool>? pidIsRunning)
    {
        if (manualPid.HasValue)
        {
            bool pidAlive = pidIsRunning is null || pidIsRunning(manualPid.Value);
            if (pidAlive)
            {
                if (string.IsNullOrEmpty(manualProcessName))
                {
                    return manualPid;
                }

                if (pidToProcessName is not null &&
                    pidToProcessName.TryGetValue(manualPid.Value, out var savedName) &&
                    string.Equals(savedName, manualProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    return manualPid;
                }
            }
        }

        if (!string.IsNullOrEmpty(manualProcessName) && pidToProcessName is not null)
        {
            foreach (var (pid, name) in pidToProcessName)
            {
                if (string.Equals(name, manualProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    return pid;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Resolve the target PID for manual mode: build a live PID-to-process-name
    /// snapshot and apply <see cref="ResolveManualTarget"/> so a saved PID that
    /// exited is re-matched by the saved process name.
    /// </summary>
    private int? ResolveManualTargetPid(int manualPid)
    {
        var pidToProcessName = GetProcessNameSnapshot();
        Func<int, bool> pidIsRunning = pid => pidToProcessName.ContainsKey(pid);
        return ResolveManualTarget(manualPid, _manualTargetProcessName, pidToProcessName, pidIsRunning);
    }

    /// <summary>
    /// Snapshot the PID-to-process-name mapping of all running processes.
    /// Used to re-match a manual target by process name when its saved PID is gone.
    /// </summary>
    private static Dictionary<int, string?> GetProcessNameSnapshot()
    {
        var map = new Dictionary<int, string?>();
        foreach (var process in System.Diagnostics.Process.GetProcesses())
        {
            try
            {
                map[process.Id] = process.ProcessName;
            }
            catch
            {
                // Skip processes we can't access
            }
            finally
            {
                process.Dispose();
            }
        }

        return map;
    }

    /// <summary>
    /// Get the process name for a PID, or null when the process is not running.
    /// </summary>
    private static string? TryGetProcessName(int pid)
    {
        try
        {
            return System.Diagnostics.Process.GetProcessById(pid)?.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Enumerate the child windows of a parent window, recording each child's
    /// class name and owning PID.
    /// </summary>
    private static List<WindowInfo> EnumerateChildWindows(nint parentHwnd)
    {
        var windows = new List<WindowInfo>();
        foreach (nint childHwnd in Win32Native.EnumChildWindowHandles(parentHwnd))
        {
            string? className = Win32Native.GetClassNameSafe(childHwnd);
            int pid = 0;
            if (Win32Native.GetWindowThreadProcessId(childHwnd, out pid) && pid > 0)
            {
                windows.Add(new WindowInfo(childHwnd, className, pid));
            }
        }

        return windows;
    }

    /// <summary>
    /// Resolve the target PID in auto mode: the foreground window's PID, with a
    /// UWP / ApplicationFrameHost hosted CoreWindow PID taking precedence.
    /// </summary>
    private int? ResolveAutoTargetPid()
    {
        nint foregroundHwnd = Win32Native.GetForegroundWindow();
        if (foregroundHwnd == IntPtr.Zero)
            return null;

        if (!Win32Native.GetWindowThreadProcessId(foregroundHwnd, out int pid) || pid <= 0)
            return null;

        // UWP / Microsoft Store / Game Pass games host their content under
        // ApplicationFrameHost.exe; resolve the hosted CoreWindow PID.
        string? foregroundProcessName = TryGetProcessName(pid);
        if (foregroundProcessName is not null && IsApplicationFrameHostProcess(foregroundProcessName))
        {
            List<WindowInfo> childWindows = EnumerateChildWindows(foregroundHwnd);
            int? hostedPid = ResolveHostedChildPid(foregroundProcessName, childWindows);
            if (hostedPid.HasValue)
                return hostedPid;
        }

        return pid;
    }

    /// <summary>
    /// Returns true when the process name indicates an ApplicationFrameHost-hosted
    /// (UWP / Microsoft Store / Game Pass) process.
    /// </summary>
    public static bool IsApplicationFrameHostProcess(string? processName)
    {
        if (string.IsNullOrEmpty(processName))
            return false;

        return processName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) ||
               processName.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolve the hosted CoreWindow PID for an ApplicationFrameHost foreground
    /// process by inspecting child windows for a "Windows.UI.Core.CoreWindow".
    /// </summary>
    /// <param name="foregroundProcessName">The foreground process name.</param>
    /// <param name="childWindows">Child windows of the ApplicationFrameHost window.</param>
    /// <returns>The hosted CoreWindow PID, or null when none is found.</returns>
    public static int? ResolveHostedChildPid(string? foregroundProcessName, IReadOnlyList<WindowInfo> childWindows)
    {
        if (!IsApplicationFrameHostProcess(foregroundProcessName) || childWindows.Count == 0)
            return null;

        WindowInfo? coreWindow = childWindows.FirstOrDefault(w =>
            string.Equals(w.ClassName, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase));
        return coreWindow?.Pid;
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
                FrameRateWindow window = GetOrCreateTargetWindowLocked(targetPid);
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
    /// Gets or creates the frame window for the given target PID, preferring
    /// DXGI frame windows and falling back to DxgKrnl windows only when the
    /// target has no fresh DXGI samples.
    /// Caller must hold <see cref="_countsLock"/>.
    /// </summary>
    private FrameRateWindow GetOrCreateTargetWindowLocked(int targetPid)
    {
        FrameRateWindow? dxgiWindow = null;
        if (_frameWindows.TryGetValue(targetPid, out var existingDxgi))
        {
            dxgiWindow = existingDxgi;
        }

        FrameRateWindow? dxgkrnlWindow = null;
        if (_dxgKrnlWindows.TryGetValue(targetPid, out var existingDxgkrnl))
        {
            dxgkrnlWindow = existingDxgkrnl;
        }

        FrameRateWindow? selected = SelectWindowForTarget(dxgiWindow, dxgkrnlWindow);
        if (selected != null)
        {
            return selected;
        }

        return GetOrCreateWindow(targetPid);
    }

    /// <summary>
    /// Select the frame window for a target: DXGI windows take precedence;
    /// DxgKrnl windows are a fallback used only when the target has no fresh
    /// DXGI samples. This guarantees DXGI presents are never double-counted.
    /// Extracted as a pure helper so it can be unit tested without live Win32 windows.
    /// </summary>
    /// <param name="dxgiWindow">The target PID's DXGI frame window, or null.</param>
    /// <param name="dxgkrnlWindow">The target PID's DxgKrnl frame window, or null.</param>
    /// <returns>The selected frame window, or null when neither has frames.</returns>
    public static FrameRateWindow? SelectWindowForTarget(FrameRateWindow? dxgiWindow, FrameRateWindow? dxgkrnlWindow)
    {
        if (dxgiWindow != null && dxgiWindow.HasFrames)
        {
            return dxgiWindow;
        }

        if (dxgkrnlWindow != null && dxgkrnlWindow.HasFrames)
        {
            return dxgkrnlWindow;
        }

        return null;
    }

    /// <summary>
    /// Gets or creates the DxgKrnl frame window for the given process ID.
    /// Caller must hold <see cref="_countsLock"/>.
    /// </summary>
    private FrameRateWindow GetOrCreateDxgKrnlWindowLocked(int pid)
    {
        if (!_dxgKrnlWindows.TryGetValue(pid, out FrameRateWindow? window))
        {
            window = new FrameRateWindow();
            _dxgKrnlWindows[pid] = window;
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

/// <summary>
/// Window info for a top-level or child window, used to locate hosted
/// CoreWindow windows without accessing process memory.
/// </summary>
/// <param name="Hwnd">Window handle.</param>
/// <param name="ClassName">Window class name, or null when unavailable.</param>
/// <param name="Pid">Owning process ID.</param>
public sealed record WindowInfo(nint Hwnd, string? ClassName, int Pid);
