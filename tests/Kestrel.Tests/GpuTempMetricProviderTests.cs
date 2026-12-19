namespace Kestrel.Tests;

using Kestrel.Core.Models;
using Kestrel.Metrics;
using Xunit;

public sealed class GpuTempMetricProviderTests
{
    // ---------- Metadata ----------

    [Fact]
    public void Provider_Metadata_MatchSpec()
    {
        var provider = new GpuTempMetricProvider();

        Assert.Equal(MetricIds.GpuTemp, provider.Id);
        Assert.Equal("GPU Temp", provider.DisplayName);
        Assert.Equal("°C", provider.Unit);
    }

    // ---------- Absent library / unsupported backend ----------

    [Fact]
    public void AbsentBackend_IsSupportedFalse_ReturnsZero()
    {
        var provider = new GpuTempMetricProvider(new UnavailableGpuTemperatureBackend());
        provider.IsEnabled = true;

        Assert.False(provider.IsSupported);
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- Supported backend ----------

    [Fact]
    public void SupportedBackend_ReturnsTemperatureValues()
    {
        var fake = new FakeGpuTemperatureBackend(62.5, 70.25);
        var provider = new GpuTempMetricProvider(fake);
        provider.IsEnabled = true;

        Assert.True(provider.IsSupported);
        Assert.Equal(62.5, provider.GetCurrentValue(), 5);
        Assert.Equal(70.25, provider.GetCurrentValue(), 5);
    }

    [Fact]
    public void SupportedBackend_ShutdownOnStopAndDispose()
    {
        var fake = new FakeGpuTemperatureBackend(62.5);
        var provider = new GpuTempMetricProvider(fake);
        provider.IsEnabled = true;
        Assert.Equal(62.5, provider.GetCurrentValue(), 5);

        provider.Stop();
        Assert.Equal(1, fake.ShutdownCount);

        provider.Dispose();
        Assert.Equal(1, fake.ShutdownCount);
        Assert.False(provider.IsSupported);
    }

    // ---------- Query failures do not crash polling ----------

    [Fact]
    public void BackendThrows_ReturnsZeroAndUnsupported()
    {
        var provider = new GpuTempMetricProvider(new ThrowingGpuTemperatureBackend());
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.False(provider.IsSupported);
    }

    [Fact]
    public void BackendReturnsNull_ReturnsZeroAndUnsupported()
    {
        var provider = new GpuTempMetricProvider(new NullTemperatureBackend());
        provider.IsEnabled = true;

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.False(provider.IsSupported);
    }

    // ---------- Disabled provider does not sample ----------

    [Fact]
    public void DisabledProvider_DoesNotSample()
    {
        var fake = new FakeGpuTemperatureBackend(62.5);
        var provider = new GpuTempMetricProvider(fake);

        Assert.False(provider.IsEnabled);
        Assert.Equal(0.0, provider.GetCurrentValue());
    }

    // ---------- Start/Stop/Dispose safety ----------

    [Fact]
    public void StartStopDispose_CalledMultipleTimes_DoNotThrow()
    {
        var provider = new GpuTempMetricProvider(new FakeGpuTemperatureBackend(62.5));

        provider.Start();
        provider.Start();
        provider.Stop();
        provider.Stop();
        provider.Dispose();
        provider.Dispose();
        provider.Stop();
    }

    // ---------- Test doubles ----------

    private sealed class UnavailableGpuTemperatureBackend : IGpuTemperatureBackend
    {
        public bool IsSupported => false;

        public double? GetTemperature() => null;

        public void Shutdown() { }
    }

    private sealed class ThrowingGpuTemperatureBackend : IGpuTemperatureBackend
    {
        public bool IsSupported => true;

        public double? GetTemperature() => throw new InvalidOperationException("boom");

        public void Shutdown() { }
    }

    private sealed class NullTemperatureBackend : IGpuTemperatureBackend
    {
        public bool IsSupported => true;

        public double? GetTemperature() => null;

        public void Shutdown() { }
    }

    private sealed class FakeGpuTemperatureBackend : IGpuTemperatureBackend
    {
        private readonly Queue<double?> _temperatures;

        public int ShutdownCount { get; private set; }

        public FakeGpuTemperatureBackend(params double?[] temperatures)
        {
            _temperatures = new Queue<double?>(temperatures);
        }

        public bool IsSupported => true;

        public double? GetTemperature()
        {
            return _temperatures.Count > 0 ? _temperatures.Dequeue() : null;
        }

        public void Shutdown() => ShutdownCount++;
    }
}

/// <summary>
/// KES-3 tests: the provider must pass the backend's degree value
/// through unchanged (no milli-degree scaling).
/// </summary>
public sealed class GpuTempMetricProviderValueTests
{
    private sealed class StubGpuTemperatureBackend : IGpuTemperatureBackend
    {
        private readonly Queue<double?> _temperatures;

        public StubGpuTemperatureBackend(params double?[] temperatures)
        {
            _temperatures = new Queue<double?>(temperatures);
        }

        public bool IsSupported => true;

        public double? GetTemperature()
        {
            return _temperatures.Count > 0 ? _temperatures.Dequeue() : null;
        }

        public void Shutdown() { }
    }

    [Fact]
    public void SupportedBackend_UsesTemperatureVerbatim_NotDividedBy1000()
    {
        var fake = new StubGpuTemperatureBackend(50.0);
        var provider = new GpuTempMetricProvider(fake);
        provider.IsEnabled = true;

        Assert.Equal(50.0, provider.GetCurrentValue(), 5);
    }
}
