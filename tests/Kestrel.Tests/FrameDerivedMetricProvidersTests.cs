namespace Kestrel.Tests;

using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Xunit;

public sealed class FrameDerivedMetricProvidersTests
{
    // ---------- Test doubles ----------

    private sealed class FakeFrameTelemetrySource : IFrameTelemetrySource
    {
        public FrameTelemetrySnapshot? Snapshot { get; set; }
        public List<(string MetricId, bool Enabled)> ConsumerCalls { get; } = new();
        public int? LastTargetPid { get; private set; }
        private readonly HashSet<string> _enabledConsumers = new();

        public FrameTelemetrySnapshot? CurrentSnapshot => Snapshot;

        public bool HasActiveConsumer => _enabledConsumers.Count > 0;
        public bool HasActiveTargetFrames => false;
        public string? CurrentTargetProcessName => null;

        public void RefreshSnapshot() { }

        public void ResetSessionMax() { }

        public void SetConsumerEnabled(string metricId, bool enabled)
        {
            if (enabled)
            {
                _enabledConsumers.Add(metricId);
            }
            else
            {
                _enabledConsumers.Remove(metricId);
            }

            ConsumerCalls.Add((metricId, enabled));
        }

        public void SetTargetProcess(int? pid, string? processName = null) => LastTargetPid = pid;
    }

    // ---------- Derived adapter value exposure ----------

    [Fact]
    public void DerivedProviders_ReturnExactSnapshotValues()
    {
        var source = new FakeFrameTelemetrySource();
        var snapshot = new FrameTelemetrySnapshot
        {
            AverageFps = 120.5,
            MaxFps = 240.0,
            OnePercentLowFps = 90.0,
            PointOnePercentLowFps = 45.5,
            AverageFrameTimeMs = 8.25,
            HasData = true
        };
        source.Snapshot = snapshot;

        var max = new MaxFpsMetricProvider(source);
        var low1 = new Low1FpsMetricProvider(source);
        var low01 = new Low01FpsMetricProvider(source);
        var frameTime = new FrameTimeMetricProvider(source);

        Assert.Equal(snapshot.MaxFps, max.GetCurrentValue());
        Assert.Equal(snapshot.OnePercentLowFps, low1.GetCurrentValue());
        Assert.Equal(snapshot.PointOnePercentLowFps, low01.GetCurrentValue());
        Assert.Equal(snapshot.AverageFrameTimeMs, frameTime.GetCurrentValue());
    }

    [Fact]
    public void DerivedProvider_IdDisplayNameAndUnit_MatchSpec()
    {
        var source = new FakeFrameTelemetrySource();

        var max = new MaxFpsMetricProvider(source);
        var low1 = new Low1FpsMetricProvider(source);
        var low01 = new Low01FpsMetricProvider(source);
        var frameTime = new FrameTimeMetricProvider(source);

        Assert.Equal(MetricIds.FpsMax, max.Id);
        Assert.Equal("Max FPS", max.DisplayName);
        Assert.Equal("FPS", max.Unit);

        Assert.Equal(MetricIds.FpsLow1, low1.Id);
        Assert.Equal("1% Low", low1.DisplayName);
        Assert.Equal("FPS", low1.Unit);

        Assert.Equal(MetricIds.FpsLow01, low01.Id);
        Assert.Equal("0.1% Low", low01.DisplayName);
        Assert.Equal("FPS", low01.Unit);

        Assert.Equal(MetricIds.FpsFrametime, frameTime.Id);
        Assert.Equal("Frame Time", frameTime.DisplayName);
        Assert.Equal("ms", frameTime.Unit);
    }

    // ---------- Consumer tracking ----------

    [Fact]
    public void EnablingDerivedProvider_UpdatesSourceConsumerTracking()
    {
        var source = new FakeFrameTelemetrySource();
        var max = new MaxFpsMetricProvider(source);
        var low1 = new Low1FpsMetricProvider(source);

        Assert.False(source.HasActiveConsumer);

        max.IsEnabled = true;
        Assert.True(source.HasActiveConsumer);
        Assert.Contains(source.ConsumerCalls, c => c.MetricId == MetricIds.FpsMax && c.Enabled);

        low1.IsEnabled = true;
        Assert.True(source.HasActiveConsumer);

        max.IsEnabled = false;
        // low1 is still enabled, so a consumer remains.
        Assert.True(source.HasActiveConsumer);

        low1.IsEnabled = false;
        Assert.False(source.HasActiveConsumer);
        Assert.Contains(source.ConsumerCalls, c => c.MetricId == MetricIds.FpsMax && !c.Enabled);
        Assert.Contains(source.ConsumerCalls, c => c.MetricId == MetricIds.FpsLow1 && !c.Enabled);
    }

    [Fact]
    public void DerivedProvider_SetTargetProcess_DelegatesToSource()
    {
        var source = new FakeFrameTelemetrySource();
        var max = new MaxFpsMetricProvider(source);

        max.SetTargetProcess(4242);
        Assert.Equal(4242, source.LastTargetPid);
    }

    // ---------- FpsMetricProvider as IFrameTelemetrySource ----------

    [Fact]
    public void FpsMetricProvider_IsFrameTelemetrySource_WithFpsAvgId()
    {
        using var provider = new FpsMetricProvider();
        IFrameTelemetrySource source = provider;

        Assert.Equal(MetricIds.FpsAvg, provider.Id);
        Assert.False(source.HasActiveConsumer);
    }

    [Fact]
    public void FpsMetricProvider_SetConsumerEnabled_TracksConsumers()
    {
        using var provider = new FpsMetricProvider();
        IFrameTelemetrySource source = provider;

        Assert.False(source.HasActiveConsumer);

        // A non-FPS metric id is tracked but does not drive the ETW session lifecycle.
        source.SetConsumerEnabled(MetricIds.CpuLoad, true);
        Assert.True(source.HasActiveConsumer);

        source.SetConsumerEnabled(MetricIds.CpuLoad, false);
        Assert.False(source.HasActiveConsumer);
    }
}
