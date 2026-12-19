namespace Kestrel.Tests;

using Kestrel.Core.Models;
using Kestrel.Metrics;
using Xunit;

public sealed class GpuLoadMetricProviderTests
{
    // ---------- Metadata ----------

    [Fact]
    public void Provider_Metadata_MatchSpec()
    {
        var provider = new GpuLoadMetricProvider();

        Assert.Equal(MetricIds.GpuLoad, provider.Id);
        Assert.Equal("GPU", provider.DisplayName);
        Assert.Equal("%", provider.Unit);
    }

    // ---------- Warm-up handling ----------

    [Fact]
    public void WarmUp_NullCounterData_ReturnsZero()
    {
        var provider = new GpuLoadMetricProvider(() => null);
        provider.IsEnabled = true;

        // First sample (PDH_CSTATUS_INVALID_DATA warm-up) keeps the value at 0.
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    [Fact]
    public void WarmUp_NullThenValues_UpdatesOnSecondSample()
    {
        var call = 0;
        var provider = new GpuLoadMetricProvider(() => call++ == 0 ? null : new List<double?> { 42.0 });
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(42.0, provider.GetCurrentValue(), 5);
    }

    // ---------- Zero-instance fallback ----------

    [Fact]
    public void ZeroInstances_EmptyCollection_ReturnsZero()
    {
        var provider = new GpuLoadMetricProvider(() => new List<double?>());
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- Multi-engine aggregation and clamping ----------

    [Fact]
    public void MultiEngineAggregation_TakesMax()
    {
        // Choice: max across engine/adapter instances (peak engine load).
        var provider = new GpuLoadMetricProvider(() => new List<double?> { 30.0, 70.0, 45.0 });
        provider.IsEnabled = true;

        Assert.Equal(70.0, provider.GetCurrentValue(), 5);
    }

    [Fact]
    public void Aggregation_ClampsAbove100()
    {
        Assert.Equal(100.0, GpuLoadMetricProvider.ComputeAggregate(new List<double?> { 150.0, 120.0 }));
    }

    [Fact]
    public void Aggregation_ClampsBelowZero()
    {
        Assert.Equal(0.0, GpuLoadMetricProvider.ComputeAggregate(new List<double?> { -5.0, -1.0 }));
    }

    [Fact]
    public void Aggregation_SkipsNullEntries()
    {
        Assert.Equal(50.0, GpuLoadMetricProvider.ComputeAggregate(new List<double?> { null, 50.0, null }));
    }

    [Fact]
    public void Aggregation_NullValues_ReturnsZero()
    {
        Assert.Equal(0.0, GpuLoadMetricProvider.ComputeAggregate(null));
    }

    [Fact]
    public void Provider_ClampsOutOfRangeValues()
    {
        var provider = new GpuLoadMetricProvider(() => new List<double?> { 150.0 });
        provider.IsEnabled = true;

        Assert.Equal(100.0, provider.GetCurrentValue(), 5);
    }

    // ---------- Reader failure ----------

    [Fact]
    public void ReaderThrows_ReturnsZero()
    {
        var provider = new GpuLoadMetricProvider(Throw);
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    private static IEnumerable<double?>? Throw() => throw new InvalidOperationException("boom");

    // ---------- Disabled provider does not sample ----------

    [Fact]
    public void DisabledProvider_DoesNotSample()
    {
        var called = false;
        var provider = new GpuLoadMetricProvider(() =>
        {
            called = true;
            return new List<double?> { 50.0 };
        });

        Assert.False(provider.IsEnabled);
        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.False(called);
    }

    // ---------- Start/Stop/Dispose safety ----------

    [Fact]
    public void StartStopDispose_CalledMultipleTimes_DoNotThrow()
    {
        var provider = new GpuLoadMetricProvider(() => null);

        provider.Start();
        provider.Start();
        provider.Stop();
        provider.Stop();
        provider.Dispose();
        provider.Dispose();
        provider.Stop();
    }
}

/// <summary>
/// KES-3 tests for the live (non-injected) GpuLoadMetricProvider lifecycle:
/// enabling the provider opens the PDH query via Start, and sampling
/// must not throw when PDH/GPU data is unavailable.
/// </summary>
public sealed class GpuLoadMetricProviderLiveTests
{
    [Fact]
    public void LiveProvider_StartStop_DoNotThrow()
    {
        var provider = new GpuLoadMetricProvider();
        provider.Start();
        provider.Stop();
    }

    [Fact]
    public void LiveProvider_IsEnabledTrue_ThenSampling_DoesNotThrow()
    {
        var provider = new GpuLoadMetricProvider();
        provider.IsEnabled = true;
        double value = provider.GetCurrentValue();
        Assert.InRange(value, 0.0, 100.0);
    }

    [Fact]
    public void LiveProvider_IsEnabledToggle_RestartDoesNotThrow()
    {
        var provider = new GpuLoadMetricProvider();
        provider.IsEnabled = true;
        provider.IsEnabled = false;
        provider.IsEnabled = true;
        provider.GetCurrentValue();
        provider.Stop();
    }
}
