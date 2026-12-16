namespace Kestrel.Tests;

using Kestrel.Core.Models;
using Kestrel.Services;
using Xunit;

public sealed class MetricStyleResolverTests
{
    // ---------- ResolveEffectiveStyle: cascade levels ----------

    [Fact]
    public void ResolveEffectiveStyle_ControlAllSectionsTogether_ReturnsMasterAppearance()
    {
        var settings = AppSettings.CreateDefault();
        var masterStyle = new AppearanceStyle { FontColor = "#MASTER" };
        settings.MasterAppearance = masterStyle;

        // Section and metric overrides are present but must be ignored (Level 1 wins).
        var fps = settings.Sections[MetricSectionId.Fps];
        fps.UseMasterStyle = false;
        fps.OverrideChildMetrics = true;
        fps.Style = new AppearanceStyle { FontColor = "#SECTION" };
        fps.Metrics[MetricIds.FpsAvg].Style = new AppearanceStyle { FontColor = "#METRIC" };

        var resolved = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Fps, MetricIds.FpsAvg);

        Assert.Same(masterStyle, resolved);
    }

    [Fact]
    public void ResolveEffectiveStyle_SectionDefersToMaster_ReturnsMasterAppearance()
    {
        var settings = AppSettings.CreateDefault();
        settings.ControlAllSectionsTogether = false;

        var masterStyle = new AppearanceStyle { FontColor = "#MASTER" };
        settings.MasterAppearance = masterStyle;

        // Section defaults: UseMasterStyle = true (section defers to the master).
        var fps = settings.Sections[MetricSectionId.Fps];
        fps.Style = new AppearanceStyle { FontColor = "#SECTION" };
        fps.Metrics[MetricIds.FpsAvg].Style = new AppearanceStyle { FontColor = "#METRIC" };

        var resolved = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Fps, MetricIds.FpsAvg);

        Assert.Same(masterStyle, resolved);
    }

    [Fact]
    public void ResolveEffectiveStyle_SectionOverridesChildMetrics_ReturnsSectionStyle()
    {
        var settings = AppSettings.CreateDefault();
        settings.ControlAllSectionsTogether = false;

        var fps = settings.Sections[MetricSectionId.Fps];
        fps.UseMasterStyle = false;
        fps.OverrideChildMetrics = true;

        var sectionStyle = new AppearanceStyle { FontColor = "#SECTION" };
        fps.Style = sectionStyle;
        // Metric-level override must be ignored when the section overrides child metrics.
        fps.Metrics[MetricIds.FpsAvg].Style = new AppearanceStyle { FontColor = "#METRIC" };

        var resolved = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Fps, MetricIds.FpsAvg);

        Assert.Same(sectionStyle, resolved);
    }

    [Fact]
    public void ResolveEffectiveStyle_MetricOverrideUsed_WhenSectionDoesNotOverrideChildMetrics()
    {
        var settings = AppSettings.CreateDefault();
        settings.ControlAllSectionsTogether = false;

        var fps = settings.Sections[MetricSectionId.Fps];
        fps.UseMasterStyle = false;
        fps.OverrideChildMetrics = false;

        var sectionStyle = new AppearanceStyle { FontColor = "#SECTION" };
        fps.Style = sectionStyle;
        var metricStyle = new AppearanceStyle { FontColor = "#METRIC" };
        fps.Metrics[MetricIds.FpsAvg].Style = metricStyle;

        var resolved = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Fps, MetricIds.FpsAvg);

        Assert.Same(metricStyle, resolved);
    }

    [Fact]
    public void ResolveEffectiveStyle_MissingSection_FallsBackToMasterAppearance()
    {
        var settings = AppSettings.CreateDefault();
        settings.ControlAllSectionsTogether = false;

        var masterStyle = new AppearanceStyle { FontColor = "#MASTER" };
        settings.MasterAppearance = masterStyle;
        settings.Sections.Remove(MetricSectionId.Cpu);

        var resolved = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Cpu, MetricIds.CpuLoad);

        Assert.Same(masterStyle, resolved);
    }

    [Fact]
    public void ResolveEffectiveStyle_MissingMetricKey_FallsBackToMasterAppearance()
    {
        var settings = AppSettings.CreateDefault();
        settings.ControlAllSectionsTogether = false;

        var masterStyle = new AppearanceStyle { FontColor = "#MASTER" };
        settings.MasterAppearance = masterStyle;

        var fps = settings.Sections[MetricSectionId.Fps];
        fps.UseMasterStyle = false;
        fps.OverrideChildMetrics = false;
        fps.Metrics.Remove(MetricIds.FpsMax);

        var resolved = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Fps, MetricIds.FpsMax);

        Assert.Same(masterStyle, resolved);
    }

    [Fact]
    public void ResolveEffectiveStyle_NullMasterAndMissingSection_ReturnsDefaultStyle()
    {
        var settings = AppSettings.CreateDefault();
        settings.ControlAllSectionsTogether = false;
        settings.MasterAppearance = null!;
        settings.Sections.Remove(MetricSectionId.Cpu);

        var resolved = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Cpu, MetricIds.CpuLoad);

        Assert.NotNull(resolved);
        Assert.Equal("#FFFFFF", resolved.FontColor);
    }

    // ---------- GetDefaultPolarity ----------

    [Theory]
    [InlineData(MetricIds.FpsAvg, ThresholdPolarity.HigherIsBetter)]
    [InlineData(MetricIds.FpsMax, ThresholdPolarity.HigherIsBetter)]
    [InlineData(MetricIds.FpsLow1, ThresholdPolarity.HigherIsBetter)]
    [InlineData(MetricIds.FpsLow01, ThresholdPolarity.HigherIsBetter)]
    [InlineData(MetricIds.FpsFrametime, ThresholdPolarity.LowerIsBetter)]
    [InlineData(MetricIds.CpuLoad, ThresholdPolarity.LowerIsBetter)]
    [InlineData(MetricIds.CpuTemp, ThresholdPolarity.LowerIsBetter)]
    [InlineData(MetricIds.GpuLoad, ThresholdPolarity.LowerIsBetter)]
    [InlineData(MetricIds.GpuTemp, ThresholdPolarity.LowerIsBetter)]
    [InlineData(MetricIds.MemVram, ThresholdPolarity.LowerIsBetter)]
    [InlineData(MetricIds.MemRam, ThresholdPolarity.LowerIsBetter)]
    [InlineData("custom.metric", ThresholdPolarity.LowerIsBetter)]
    public void GetDefaultPolarity_MapsMetricIds(string metricId, ThresholdPolarity expected)
    {
        Assert.Equal(expected, MetricStyleResolver.GetDefaultPolarity(metricId));
    }

    // ---------- ResolveEffectiveTextColor: static mode ----------

    [Fact]
    public void ResolveEffectiveTextColor_StaticMode_ReturnsFontColor()
    {
        var style = new AppearanceStyle { ColorMode = FontColorMode.Static, FontColor = "#ABCDEF" };

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, 42.0, ThresholdPolarity.HigherIsBetter);

        Assert.Equal("#ABCDEF", color);
    }

    [Fact]
    public void ResolveEffectiveTextColor_StaticMode_NullFontColor_FallsBackToWhite()
    {
        var style = new AppearanceStyle { ColorMode = FontColorMode.Static, FontColor = null! };

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, 42.0, ThresholdPolarity.HigherIsBetter);

        Assert.Equal("#FFFFFF", color);
    }

    // ---------- ResolveEffectiveTextColor: dynamic mode, HigherIsBetter ----------

    [Theory]
    [InlineData(10.0, "#FF453A")]
    [InlineData(29.9, "#FF453A")]
    [InlineData(30.0, "#FFD60A")]
    [InlineData(59.9, "#FFD60A")]
    [InlineData(60.0, "#32D74B")]
    [InlineData(120.0, "#32D74B")]
    public void ResolveEffectiveTextColor_Dynamic_HigherIsBetter_Bands(double value, string expected)
    {
        var style = CreateDynamicStyle(ThresholdPolarity.HigherIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, value, ThresholdPolarity.HigherIsBetter);

        Assert.Equal(expected, color);
    }

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_HigherIsBetter_NaN_UsesLowestBand()
    {
        var style = CreateDynamicStyle(ThresholdPolarity.HigherIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, double.NaN, ThresholdPolarity.HigherIsBetter);

        Assert.Equal("#FF453A", color);
    }

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_HigherIsBetter_Infinity_UsesFinalBand()
    {
        var style = CreateDynamicStyle(ThresholdPolarity.HigherIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, double.PositiveInfinity, ThresholdPolarity.HigherIsBetter);

        Assert.Equal("#32D74B", color);
    }

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_HigherIsBetter_NegativeInfinity_UsesLowestBand()
    {
        var style = CreateDynamicStyle(ThresholdPolarity.HigherIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, double.NegativeInfinity, ThresholdPolarity.HigherIsBetter);

        Assert.Equal("#FF453A", color);
    }

    // ---------- ResolveEffectiveTextColor: dynamic mode, LowerIsBetter ----------

    [Theory]
    [InlineData(50.0, "#32D74B")]
    [InlineData(70.0, "#32D74B")]
    [InlineData(75.0, "#FFD60A")]
    [InlineData(90.0, "#FFD60A")]
    [InlineData(95.0, "#FF453A")]
    public void ResolveEffectiveTextColor_Dynamic_LowerIsBetter_Bands(double value, string expected)
    {
        var style = CreateDynamicStyle(ThresholdPolarity.LowerIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, value, ThresholdPolarity.LowerIsBetter);

        Assert.Equal(expected, color);
    }

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_LowerIsBetter_NaN_UsesLowestBand()
    {
        var style = CreateDynamicStyle(ThresholdPolarity.LowerIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, double.NaN, ThresholdPolarity.LowerIsBetter);

        Assert.Equal("#32D74B", color);
    }

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_LowerIsBetter_Infinity_UsesFinalBand()
    {
        var style = CreateDynamicStyle(ThresholdPolarity.LowerIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, double.PositiveInfinity, ThresholdPolarity.LowerIsBetter);

        Assert.Equal("#FF453A", color);
    }

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_LowerIsBetter_NegativeInfinity_UsesLowestBand()
    {
        var style = CreateDynamicStyle(ThresholdPolarity.LowerIsBetter);

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, double.NegativeInfinity, ThresholdPolarity.LowerIsBetter);

        Assert.Equal("#32D74B", color);
    }

    // ---------- ResolveEffectiveTextColor: custom breakpoints / config fallback ----------

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_CustomBreakpoints_UsesBreakpointColors()
    {
        var style = new AppearanceStyle
        {
            ColorMode = FontColorMode.Dynamic,
            Thresholds = ColorThresholdConfig.FromRules(
                new[] { new ThresholdRule(50, "#111111"), new ThresholdRule(100, "#222222") },
                ThresholdPolarity.HigherIsBetter,
                "#333333")
        };

        Assert.Equal("#111111", MetricStyleResolver.ResolveEffectiveTextColor(style, 10.0, ThresholdPolarity.HigherIsBetter));
        Assert.Equal("#222222", MetricStyleResolver.ResolveEffectiveTextColor(style, 60.0, ThresholdPolarity.HigherIsBetter));
        Assert.Equal("#333333", MetricStyleResolver.ResolveEffectiveTextColor(style, 150.0, ThresholdPolarity.HigherIsBetter));
    }

    [Fact]
    public void ResolveEffectiveTextColor_Dynamic_WithNullThresholds_FallsBackToDefaults()
    {
        var style = new AppearanceStyle { ColorMode = FontColorMode.Dynamic, Thresholds = null! };

        var color = MetricStyleResolver.ResolveEffectiveTextColor(style, 40.0, ThresholdPolarity.HigherIsBetter);

        Assert.Equal("#FFD60A", color);
    }

    private static AppearanceStyle CreateDynamicStyle(ThresholdPolarity polarity)
        => new() { ColorMode = FontColorMode.Dynamic, Thresholds = ColorThresholdConfig.CreateDefault(polarity) };
}
