namespace Kestrel.Tests;

using Kestrel.Core.Models;
using Kestrel.Metrics;
using Xunit;

public sealed class CpuTempMetricProviderTests
{
    // ---------- Metadata ----------

    [Fact]
    public void Provider_Metadata_MatchSpec()
    {
        var provider = new CpuTempMetricProvider(new AppSettings());

        Assert.Equal(MetricIds.CpuTemp, provider.Id);
        Assert.Equal("CPU Temp", provider.DisplayName);
        Assert.Equal("°C", provider.Unit);
    }

    // ---------- Disabled by default: source never queried ----------

    [Fact]
    public void DisabledByDefault_SourceNeverQueriedAndValueZero()
    {
        var fake = new FakeCpuTemperatureSource(2881); // would be a valid 14.95 C reading
        var provider = new CpuTempMetricProvider(new AppSettings(), fake)
        {
            IsEnabled = true
        };

        // EnableCpuTemperatureSensor defaults to false: the thermal source must not be queried.
        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(0, fake.QueryCount);
        Assert.False(provider.IsSupported);
    }

    [Fact]
    public void ProviderDisabled_SourceNeverQueried()
    {
        var settings = new AppSettings { EnableCpuTemperatureSensor = true };
        var fake = new FakeCpuTemperatureSource(2881);
        var provider = new CpuTempMetricProvider(settings, fake);

        // Provider is disabled (IsEnabled defaults to false).
        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(0, fake.QueryCount);
    }

    // ---------- Opt-in enabled: deci-Kelvin conversion ----------

    [Fact]
    public void OptInEnabled_ValidRaw_ConvertsDeciKelvinAndQuerriesSource()
    {
        var fake = new FakeCpuTemperatureSource(2881); // 2881 deci-Kelvin -> ~14.95 C
        var settings = new AppSettings { EnableCpuTemperatureSensor = true };
        var provider = new CpuTempMetricProvider(settings, fake)
        {
            IsEnabled = true
        };

        var value = provider.GetCurrentValue();
        Assert.Equal(14.95, value, 5);
        Assert.True(provider.IsSupported);
        Assert.Equal(1, fake.QueryCount);
    }

    [Fact]
    public void OptInEnabled_NullRaw_ReturnsZeroWithoutException()
    {
        var fake = new FakeCpuTemperatureSource((double?)null);
        var settings = new AppSettings { EnableCpuTemperatureSensor = true };
        var provider = new CpuTempMetricProvider(settings, fake)
        {
            IsEnabled = true
        };

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(1, fake.QueryCount);
    }

    // ---------- Out-of-range filtering ----------

    [Fact]
    public void OptInEnabled_OutOfRangeRaws_AreIgnoredSafely()
    {
        // 0 deci-Kelvin -> -273.15 C (invalid); 4000 -> 126.85 C (invalid).
        var fake = new FakeCpuTemperatureSource(0, 4000);
        var settings = new AppSettings { EnableCpuTemperatureSensor = true };
        var provider = new CpuTempMetricProvider(settings, fake)
        {
            IsEnabled = true
        };

        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(0.0, provider.GetCurrentValue());
        Assert.Equal(2, fake.QueryCount);
    }

    [Fact]
    public void TryConvertDeciKelvinToCelsius_ConversionAndRangeFiltering()
    {
        Assert.True(CpuTempMetricProvider.TryConvertDeciKelvinToCelsius(2881, out var c1));
        Assert.Equal(14.95, c1, 5);

        Assert.True(CpuTempMetricProvider.TryConvertDeciKelvinToCelsius(2832, out var c2));
        Assert.Equal(10.05, c2, 5);

        Assert.False(CpuTempMetricProvider.TryConvertDeciKelvinToCelsius(0, out var c3));
        Assert.False(CpuTempMetricProvider.TryConvertDeciKelvinToCelsius(4000, out var c4));
        Assert.False(CpuTempMetricProvider.TryConvertDeciKelvinToCelsius(2820, out var c5));
    }

    // ---------- AppSettings default and reset ----------

    [Fact]
    public void AppSettings_EnableCpuTemperatureSensor_DefaultsToFalse()
    {
        var settings = new AppSettings();

        Assert.False(settings.EnableCpuTemperatureSensor);
    }

    [Fact]
    public void AppSettings_ResetToDefaults_ClearsEnableCpuTemperatureSensor()
    {
        var settings = new AppSettings { EnableCpuTemperatureSensor = true };

        settings.ResetToDefaults();

        Assert.False(settings.EnableCpuTemperatureSensor);
    }

    // ---------- Test doubles ----------

    private sealed class FakeCpuTemperatureSource : ICpuTemperatureSource
    {
        private readonly Queue<double?> _raws;

        public int QueryCount { get; private set; }

        public FakeCpuTemperatureSource(params double?[] raws)
        {
            _raws = new Queue<double?>(raws);
        }

        public bool IsSupported => true;

        public double? GetTemperatureDeciKelvin()
        {
            QueryCount++;
            return _raws.Count > 0 ? _raws.Dequeue() : null;
        }
    }
}
