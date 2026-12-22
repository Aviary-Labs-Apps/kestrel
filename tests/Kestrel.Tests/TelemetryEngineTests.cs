namespace Kestrel.Tests;

using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class TelemetryEngineTests
{
    // ---------- Test doubles ----------

    private class MockMetricProvider : IMetricProvider
    {
        public string Id { get; set; } = "Mock";
        public string DisplayName => "Mock";
        public string Unit => "count";
        public bool IsEnabled { get; set; } = true;
        public int GetCurrentValueCallCount { get; private set; }
        public double Value { get; set; }
        public Action? OnGetCurrentValue { get; set; }

        public void Start() { }
        public void Stop() { }
        public void SetTargetProcess(int? pid, string? processName = null) { }
        public double GetCurrentValue()
        {
            GetCurrentValueCallCount++;
            OnGetCurrentValue?.Invoke();
            return Value;
        }
        public void Dispose() { }
    }

    private sealed class IntervalAwareMockProvider : MockMetricProvider, IPollingIntervalAware
    {
        public int? LastIntervalMs { get; private set; }

        public void SetPollingInterval(int pollIntervalMs) => LastIntervalMs = pollIntervalMs;
    }

    private sealed class TestScope : IServiceScope
    {
        private readonly IServiceProvider _provider;

        public TestScope(IServiceProvider provider) => _provider = provider;

        public IServiceProvider ServiceProvider => _provider;

        public void Dispose() { }
    }

    private sealed class TestScopeFactory : IServiceScopeFactory
    {
        private readonly IServiceProvider _provider;

        public TestScopeFactory(IServiceProvider provider) => _provider = provider;

        public IServiceScope CreateScope() => new TestScope(_provider);
    }

    // ---------- Helpers ----------

    private static TelemetryEngine CreateEngine(IEnumerable<IMetricProvider> providers, SettingsService? settingsService = null)
    {
        var services = new ServiceCollection();
        foreach (var provider in providers)
        {
            services.AddSingleton(provider);
        }

        var serviceProvider = services.BuildServiceProvider();
        return new TelemetryEngine(new TestScopeFactory(serviceProvider), settingsService);
    }

    // ---------- TelemetryEngine behavior ----------

    [Fact]
    public void DisabledProvider_GetCurrentValue_IsNeverCalled()
    {
        var disabled = new MockMetricProvider { IsEnabled = false };
        var engine = CreateEngine(new[] { disabled });
        engine.SetPollingInterval(250);
        engine.Start();
        Thread.Sleep(600);
        engine.Stop();

        Assert.Equal(0, disabled.GetCurrentValueCallCount);
    }

    [Fact]
    public void TryGetCurrentValue_ReturnsFalseBeforePollingAndTrueWithValueAfterPolling()
    {
        var provider = new MockMetricProvider { Value = 42 };
        var engine = CreateEngine(new[] { provider });
        engine.SetPollingInterval(250);
        engine.Start();

        Assert.False(engine.TryGetCurrentValue(provider.Id, out double beforePolling));
        Assert.Equal(0, beforePolling);

        Thread.Sleep(600);

        Assert.True(engine.TryGetCurrentValue(provider.Id, out double afterPolling));
        Assert.Equal(42, afterPolling);

        engine.Stop();
    }

    [Fact]
    public void SetPollingInterval_WhileRunning_RecreatesTimerWithoutExceptions()
    {
        using var polled = new ManualResetEventSlim();
        var provider = new MockMetricProvider
        {
            Value = 5,
            OnGetCurrentValue = () => polled.Set()
        };
        using var engine = CreateEngine(new[] { provider });
        engine.SetPollingInterval(250);
        engine.Start();
        engine.SetPollingInterval(500);

        Assert.Equal(500, engine.PollingIntervalMs);

        polled.Reset();
        Assert.True(polled.Wait(TimeSpan.FromSeconds(5)), "The recreated timer did not poll the provider.");

        engine.Stop();
    }

    [Fact]
    public void SettingsServiceSettingsChanged_UpdatesPollingInterval()
    {
        var settings = new SettingsService();
        // Force the known default so the test does not depend on persisted state.
        settings.UpdateProperty(s => s.PollingIntervalMs, 1000);
        var engine = CreateEngine(Array.Empty<IMetricProvider>(), settings);

        Assert.Equal(1000, engine.PollingIntervalMs);

        settings.UpdateProperty(s => s.PollingIntervalMs, 250);
        Assert.Equal(250, engine.PollingIntervalMs);
    }

    [Fact]
    public void DisabledProvider_StaleValue_IsCleared()
    {
        var provider = new MockMetricProvider { Value = 1 };
        var engine = CreateEngine(new[] { provider });
        engine.SetPollingInterval(250);
        engine.Start();
        Thread.Sleep(600);
        Assert.True(engine.TryGetCurrentValue(provider.Id, out _));

        provider.IsEnabled = false;
        Thread.Sleep(600);
        Assert.False(engine.TryGetCurrentValue(provider.Id, out _));

        engine.Stop();
    }

    [Fact]
    public void TelemetryEngine_PropagatesPollingIntervalToIntervalAwareProviders()
    {
        var provider = new IntervalAwareMockProvider();
        var engine = CreateEngine(new[] { provider });
        engine.SetPollingInterval(250);
        engine.Start();
        Thread.Sleep(600);
        engine.Stop();

        Assert.Equal(250, provider.LastIntervalMs);
    }

    [Fact]
    public void TelemetryEngine_CanBeResolvedViaDi()
    {
        var services = new ServiceCollection();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<TelemetryEngine>();
        var provider = services.BuildServiceProvider();

        var engine = provider.GetRequiredService<TelemetryEngine>();
        Assert.NotNull(engine);
    }

    // ---------- AppSettings polling interval ----------

    [Fact]
    public void AppSettings_PollingIntervalMs_DefaultsTo1000()
    {
        var settings = new AppSettings();
        Assert.Equal(1000, settings.PollingIntervalMs);
    }

    [Theory]
    [InlineData(250)]
    [InlineData(500)]
    [InlineData(1000)]
    public void AppSettings_PollingIntervalMs_KeepsSupportedValues(int intervalMs)
    {
        var settings = new AppSettings();
        settings.PollingIntervalMs = intervalMs;
        Assert.Equal(intervalMs, settings.PollingIntervalMs);
    }

    [Theory]
    [InlineData(0, 250)]
    [InlineData(1234, 1000)]
    [InlineData(750, 1000)]
    public void AppSettings_NormalizePollingIntervalMs_MapsInvalidValuesToNearestAllowed(int input, int expected)
    {
        Assert.Equal(expected, AppSettings.NormalizePollingIntervalMs(input));
    }

    [Fact]
    public void AppSettings_ResetToDefaults_ResetsPollingIntervalMs()
    {
        var settings = new AppSettings();
        settings.PollingIntervalMs = 250;
        settings.ResetToDefaults();
        Assert.Equal(1000, settings.PollingIntervalMs);
    }

    // ---------- FpsMetricProvider debounce ----------

    [Fact]
    public void FpsMetricProvider_MinimumPollDebounce_DefaultsTo500()
    {
        var provider = new FpsMetricProvider();
        Assert.Equal(500, provider.GetMinimumPollDebounceMs());
        Assert.Equal(500, FpsMetricProvider.ResolveMinimumPollDebounceMs(null));
    }

    [Theory]
    [InlineData(250, 125)]
    [InlineData(500, 200)]
    [InlineData(1000, 200)]
    public void FpsMetricProvider_MinimumPollDebounce_RespectsConfiguredPollInterval(int pollIntervalMs, int expected)
    {
        var provider = new FpsMetricProvider();
        provider.SetPollingInterval(pollIntervalMs);

        Assert.Equal(expected, provider.GetMinimumPollDebounceMs());
        Assert.Equal(expected, FpsMetricProvider.ResolveMinimumPollDebounceMs(pollIntervalMs));
    }
}
