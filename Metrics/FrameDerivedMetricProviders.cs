namespace Kestrel.Metrics;

using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;

/// <summary>
/// Base class for derived metric adapters that read their value from a shared
/// <see cref="IFrameTelemetrySource"/> snapshot. Derived adapters never create
/// threads or ETW sessions; they only observe consumer enablement on the source
/// and delegate target-process changes to it.
/// </summary>
public abstract class FrameDerivedMetricProvider : IMetricProvider
{
    private bool _isEnabled;

    protected FrameDerivedMetricProvider(IFrameTelemetrySource source)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
    }

    protected IFrameTelemetrySource Source { get; }

    public abstract string Id { get; }

    public abstract string DisplayName { get; }

    public abstract string Unit { get; }

    /// <summary>
    /// Gets or sets whether this provider is enabled.
    /// Setting this notifies the source of the consumer state.
    /// </summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isEnabled != value)
            {
                _isEnabled = value;
                Source.SetConsumerEnabled(Id, value);
            }
        }
    }

    public void Start() { }

    public void Stop() { }

    /// <summary>
    /// Delegates target-process changes to the shared source without duplicating work.
    /// </summary>
    public void SetTargetProcess(int? pid, string? processName = null) => Source.SetTargetProcess(pid, processName);

    /// <summary>
    /// Refreshes the source snapshot and returns the adapter's value for the current snapshot.
    /// </summary>
    public double GetCurrentValue()
    {
        Source.RefreshSnapshot();
        FrameTelemetrySnapshot? snapshot = Source.CurrentSnapshot;
        return snapshot is null ? 0 : ValueFrom(snapshot);
    }

    protected abstract double ValueFrom(FrameTelemetrySnapshot snapshot);

    public void Dispose() { }
}

/// <summary>Adapter exposing the session-wide max FPS as <c>fps.max</c>.</summary>
public sealed class MaxFpsMetricProvider : FrameDerivedMetricProvider
{
    public MaxFpsMetricProvider(IFrameTelemetrySource source) : base(source) { }

    public override string Id => MetricIds.FpsMax;

    public override string DisplayName => "Max FPS";

    public override string Unit => "FPS";

    protected override double ValueFrom(FrameTelemetrySnapshot snapshot) => snapshot.MaxFps;
}

/// <summary>Adapter exposing the 1% low FPS as <c>fps.low1</c>.</summary>
public sealed class Low1FpsMetricProvider : FrameDerivedMetricProvider
{
    public Low1FpsMetricProvider(IFrameTelemetrySource source) : base(source) { }

    public override string Id => MetricIds.FpsLow1;

    public override string DisplayName => "1% Low";

    public override string Unit => "FPS";

    protected override double ValueFrom(FrameTelemetrySnapshot snapshot) => snapshot.OnePercentLowFps;
}

/// <summary>Adapter exposing the 0.1% low FPS as <c>fps.low01</c>.</summary>
public sealed class Low01FpsMetricProvider : FrameDerivedMetricProvider
{
    public Low01FpsMetricProvider(IFrameTelemetrySource source) : base(source) { }

    public override string Id => MetricIds.FpsLow01;

    public override string DisplayName => "0.1% Low";

    public override string Unit => "FPS";

    protected override double ValueFrom(FrameTelemetrySnapshot snapshot) => snapshot.PointOnePercentLowFps;
}

/// <summary>Adapter exposing the average frame time in ms as <c>fps.frametime</c>.</summary>
public sealed class FrameTimeMetricProvider : FrameDerivedMetricProvider
{
    public FrameTimeMetricProvider(IFrameTelemetrySource source) : base(source) { }

    public override string Id => MetricIds.FpsFrametime;

    public override string DisplayName => "Frame Time";

    public override string Unit => "ms";

    protected override double ValueFrom(FrameTelemetrySnapshot snapshot) => snapshot.AverageFrameTimeMs;
}
