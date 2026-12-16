namespace Kestrel.Tests;

using System.IO;
using Kestrel.Core.Models;
using Kestrel.Services;
using Xunit;

public sealed class SettingsMigrationTests
{
    private static string CreateTempPath()
    {
        return Path.Combine(Path.GetTempPath(), "kestrel-settings-" + Guid.NewGuid().ToString("N") + ".json");
    }

    [Fact]
    public void LoadLegacySettings_MigratesMasterAppearanceAndSeedsSections()
    {
        string path = CreateTempPath();
        string json = @"{
  ""fontColor"": ""#ABCDEF"",
  ""textOpacity"": 42,
  ""backgroundColor"": ""#102030"",
  ""backgroundOpacity"": 20,
  ""fontColorMode"": ""Dynamic"",
  ""showFpsLabel"": false
}";
        File.WriteAllText(path, json);

        var service = new SettingsService(path);
        var settings = service.Settings;

        // Legacy flat properties are preserved.
        Assert.Equal("#ABCDEF", settings.FontColor);
        Assert.Equal(42, settings.TextOpacity);
        Assert.Equal("#102030", settings.BackgroundColor);
        Assert.Equal(20, settings.BackgroundOpacity);
        Assert.Equal(FontColorMode.Dynamic, settings.FontColorMode);
        Assert.False(settings.ShowFpsLabel);

        // MasterAppearance is seeded from the legacy flat properties.
        Assert.Equal("#ABCDEF", settings.MasterAppearance.FontColor);
        Assert.Equal(42, settings.MasterAppearance.TextOpacity);
        Assert.Equal("#102030", settings.MasterAppearance.BackgroundColor);
        Assert.Equal(20, settings.MasterAppearance.BackgroundOpacity);
        Assert.Equal(FontColorMode.Dynamic, settings.MasterAppearance.ColorMode);
        Assert.Equal(ThresholdPolarity.HigherIsBetter, settings.MasterAppearance.Thresholds.Polarity);

        // All 4 sections and 11 metric ids are seeded.
        Assert.Equal(4, settings.Sections.Count);
        Assert.Equal(5, settings.Sections[MetricSectionId.Fps].Metrics.Count);
        Assert.Equal(2, settings.Sections[MetricSectionId.Cpu].Metrics.Count);
        Assert.Equal(2, settings.Sections[MetricSectionId.Gpu].Metrics.Count);
        Assert.Equal(2, settings.Sections[MetricSectionId.Memory].Metrics.Count);
        Assert.Equal(11, settings.Sections.Values.Sum(section => section.Metrics.Count));

        // fps.avg is enabled by default; other metrics are ready but disabled.
        Assert.True(settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);
        Assert.False(settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsMax].IsEnabled);

        // fps.avg.ShowLabel is seeded from ShowFpsLabel (false here).
        Assert.False(settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].ShowLabel);
    }

    [Fact]
    public void SaveAndReload_PreservesCustomSectionAndMetricOverrides()
    {
        string path = CreateTempPath();
        var service = new SettingsService(path);
        var settings = service.Settings;

        settings.ControlAllSectionsTogether = false;
        var fps = settings.Sections[MetricSectionId.Fps];
        fps.UseMasterStyle = false;
        fps.OverrideChildMetrics = false;
        var fpsAvg = fps.Metrics[MetricIds.FpsAvg];
        fpsAvg.IsEnabled = false;
        fpsAvg.ShowLabel = false;
        fpsAvg.Style.FontColor = "#112233";
        service.SaveSettings();

        var reloaded = new SettingsService(path);
        var reloadedSettings = reloaded.Settings;

        Assert.False(reloadedSettings.ControlAllSectionsTogether);
        Assert.Equal(4, reloadedSettings.Sections.Count);

        var reloadedFps = reloadedSettings.Sections[MetricSectionId.Fps];
        Assert.False(reloadedFps.UseMasterStyle);
        Assert.False(reloadedFps.OverrideChildMetrics);

        var reloadedFpsAvg = reloadedFps.Metrics[MetricIds.FpsAvg];
        Assert.False(reloadedFpsAvg.IsEnabled);
        Assert.False(reloadedFpsAvg.ShowLabel);
        Assert.Equal("#112233", reloadedFpsAvg.Style.FontColor);

        // Unmodified metric entries are preserved too (other metrics stay disabled).
        Assert.False(reloadedFps.Metrics[MetricIds.FpsMax].IsEnabled);
    }

    [Fact]
    public void Constructor_WithMissingPath_CreatesDefaultSettingsFile()
    {
        string path = CreateTempPath();
        Assert.False(File.Exists(path));

        var service = new SettingsService(path);

        Assert.True(File.Exists(path));
        var settings = service.Settings;
        Assert.NotNull(settings.MasterAppearance);
        Assert.Equal(4, settings.Sections.Count);
    }
}
