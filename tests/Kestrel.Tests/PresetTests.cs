namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class PresetTests
{
    // ---------- STA thread helper ----------

    private static void RunOnSta(Action body)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(30));
        if (captured is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }

    // ---------- Test doubles ----------

    private sealed class EmptyScope : IServiceScope
    {
        public IServiceProvider ServiceProvider => new EmptyProvider();
        public void Dispose() { }
    }

    private sealed class EmptyProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class EmptyScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new EmptyScope();
    }

    private sealed class FakeFrameTelemetrySource : IFrameTelemetrySource
    {
        public FrameTelemetrySnapshot? CurrentSnapshot { get; set; }

        public bool HasActiveConsumer => false;

        public bool HasActiveTargetFrames => false;

        public string? CurrentTargetProcessName => null;

        public void RefreshSnapshot() { }

        public void ResetSessionMax() { }

        public void SetConsumerEnabled(string metricId, bool enabled) { }

        public void SetTargetProcess(int? pid, string? processName = null) { }
    }

    private sealed class StubMetricProvider : IMetricProvider
    {
        public StubMetricProvider(string id) => Id = id;

        public string Id { get; }

        public string DisplayName => Id;

        public string Unit => "FPS";

        public bool IsEnabled { get; set; }

        public void Start() { }

        public void Stop() { }

        public void SetTargetProcess(int? pid, string? processName = null) { }

        public double GetCurrentValue() => 0;

        public void Dispose() { }
    }

    private sealed class FakeFileDialogService : IFileDialogService
    {
        public string? SavePath { get; set; }
        public string? OpenPath { get; set; }

        public string? ShowSaveFileDialog(string filter) => SavePath;

        public string? ShowOpenFileDialog(string filter) => OpenPath;
    }

    // ---------- Harness ----------

    private sealed class PresetTestHarness : IDisposable
    {
        public required SettingsService SettingsService { get; init; }
        public required MainViewModel ViewModel { get; init; }

        public void Dispose()
        {
            try { File.Delete(SettingsPath); } catch { }
        }

        public string SettingsPath { get; init; }
    }

    private static PresetTestHarness BuildHarness(
        Action<AppSettings>? prepareSettings = null,
        StubMetricProvider[]? providers = null,
        IFileDialogService? fileDialogService = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_presettests_" + Guid.NewGuid().ToString("N"));
        var settingsService = new SettingsService(settingsPath);
        if (prepareSettings is not null)
        {
            prepareSettings(settingsService.Settings);
        }

        var engine = new TelemetryEngine(new EmptyScopeFactory());
        var overlayViewModel = new OverlayViewModel(settingsService, engine, null);
        var overlayWindow = new OverlayWindow(overlayViewModel, settingsService);
        var startup = new StartupService("kestrel.exe");
        var frameSource = new FakeFrameTelemetrySource();

        var providerList = (providers ?? Array.Empty<StubMetricProvider>()).ToList();
        var viewModel = new MainViewModel(
            settingsService,
            overlayWindow,
            startup,
            providerList,
            frameSource,
            null,
            null,
            fileDialogService);

        return new PresetTestHarness
        {
            SettingsPath = settingsPath,
            SettingsService = settingsService,
            ViewModel = viewModel
        };
    }

    private static SectionSettingsItemViewModel GetSection(MainViewModel vm, MetricSectionId sectionId) =>
        vm.Sections.First(s => s.SectionId == sectionId);

    private static MetricSettingsItemViewModel GetMetric(SectionSettingsItemViewModel section, string metricId) =>
        section.Metrics.First(m => m.MetricId == metricId);

    private static void SetUserPreferences(AppSettings settings)
    {
        settings.Theme = ApplicationTheme.Light;
        settings.HotkeyKey = 0x31;
        settings.HotkeyModifiers = HotkeyModifier.Alt;
        settings.TargetMode = TargetMode.Manual;
        settings.ManualTargetPid = 4242;
        settings.ManualTargetProcessName = "game.exe";
        settings.Monitor = new MonitorInfo { DeviceName = "\\\\.\\DISPLAY1" };
    }

    private static string CreateTempPath(string prefix = "kestrel_preset_") =>
        Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N") + ".json");

    // ---------- Preset application ----------

    [Fact]
    public void ApplyPreset_SteamMinimal_PreservesUserPreferencesAndEnablesOnlyFpsAvg()
    {
        var service = new SettingsService(CreateTempPath());
        SetUserPreferences(service.Settings);

        service.ApplyPreset(OverlayPreset.SteamMinimal);

        var s = service.Settings;
        // Preserved user preferences.
        Assert.Equal(ApplicationTheme.Light, s.Theme);
        Assert.Equal(0x31, s.HotkeyKey);
        Assert.Equal(HotkeyModifier.Alt, s.HotkeyModifiers);
        Assert.Equal(TargetMode.Manual, s.TargetMode);
        Assert.Equal(4242, s.ManualTargetPid);
        Assert.Equal("game.exe", s.ManualTargetProcessName);
        Assert.Equal("\\\\.\\DISPLAY1", s.Monitor.DeviceName);

        // Preset layout/style flags.
        Assert.Equal(OverlayLayoutOrientation.Vertical, s.LayoutOrientation);
        Assert.False(s.ShowFrametimeSparkline);
        Assert.False(s.ControlAllSectionsTogether);

        // Metric enablement: only fps.avg is enabled.
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsMax].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsLow1].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsLow01].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsFrametime].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuTemp].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Gpu].Metrics[MetricIds.GpuLoad].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Gpu].Metrics[MetricIds.GpuTemp].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Memory].Metrics[MetricIds.MemVram].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Memory].Metrics[MetricIds.MemRam].IsEnabled);
    }

    [Fact]
    public void ApplyPreset_EsportsFpsLows_EnablesFpsMetricsWithLows()
    {
        var service = new SettingsService(CreateTempPath());
        SetUserPreferences(service.Settings);

        service.ApplyPreset(OverlayPreset.EsportsFpsLows);

        var s = service.Settings;
        Assert.Equal(OverlayLayoutOrientation.Horizontal, s.LayoutOrientation);
        Assert.True(s.ShowFrametimeSparkline);
        Assert.False(s.ControlAllSectionsTogether);

        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsMax].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsLow1].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsLow01].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsFrametime].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuTemp].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Gpu].Metrics[MetricIds.GpuLoad].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Gpu].Metrics[MetricIds.GpuTemp].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Memory].Metrics[MetricIds.MemVram].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Memory].Metrics[MetricIds.MemRam].IsEnabled);
    }

    [Fact]
    public void ApplyPreset_FullHardwareHud_EnablesAllMetricsAndControlsAllSections()
    {
        var service = new SettingsService(CreateTempPath());
        SetUserPreferences(service.Settings);

        service.ApplyPreset(OverlayPreset.FullHardwareHud);

        var s = service.Settings;
        Assert.Equal(OverlayLayoutOrientation.Horizontal, s.LayoutOrientation);
        Assert.True(s.ShowFrametimeSparkline);
        Assert.True(s.ControlAllSectionsTogether);

        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsMax].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsLow1].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsLow01].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsFrametime].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuTemp].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Gpu].Metrics[MetricIds.GpuLoad].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Gpu].Metrics[MetricIds.GpuTemp].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Memory].Metrics[MetricIds.MemVram].IsEnabled);
        Assert.True(s.Sections[MetricSectionId.Memory].Metrics[MetricIds.MemRam].IsEnabled);
    }

    [Fact]
    public void ApplyPreset_PreservesUserMonitorTargetAndHotkeyAcrossAllPresets()
    {
        foreach (OverlayPreset preset in Enum.GetValues<OverlayPreset>())
        {
            var service = new SettingsService(CreateTempPath());
            SetUserPreferences(service.Settings);
            service.ApplyPreset(preset);

            var s = service.Settings;
            Assert.Equal(ApplicationTheme.Light, s.Theme);
            Assert.Equal(0x31, s.HotkeyKey);
            Assert.Equal(HotkeyModifier.Alt, s.HotkeyModifiers);
            Assert.Equal(TargetMode.Manual, s.TargetMode);
            Assert.Equal(4242, s.ManualTargetPid);
            Assert.Equal("game.exe", s.ManualTargetProcessName);
            Assert.Equal("\\\\.\\DISPLAY1", s.Monitor.DeviceName);
        }
    }

    // ---------- Export / Import ----------

    [Fact]
    public void ExportImport_RoundTrips()
    {
        var path = CreateTempPath();
        var service = new SettingsService(path);
        var settings = service.Settings;
        settings.Theme = ApplicationTheme.Light;
        settings.Padding = 20;
        settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled = false;

        string exportPath = CreateTempPath("kestrel_export_");
        service.ExportSettings(exportPath);

        var imported = new SettingsService(exportPath);
        Assert.Equal(ApplicationTheme.Light, imported.Settings.Theme);
        Assert.Equal(20, imported.Settings.Padding);
        Assert.False(imported.Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);

        // Import into the original service.
        service.ImportSettings(exportPath);
        Assert.Equal(ApplicationTheme.Light, service.Settings.Theme);
        Assert.Equal(20, service.Settings.Padding);
        Assert.False(service.Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);
    }

    [Fact]
    public void ImportSettings_InvalidJson_LeavesCurrentSettingsIntact()
    {
        var path = CreateTempPath();
        var service = new SettingsService(path);
        var before = service.Settings.Theme;

        string badPath = CreateTempPath("kestrel_bad_");
        File.WriteAllText(badPath, "{ not valid json");

        bool ok = service.TryImportSettings(badPath, out var error);
        Assert.False(ok);
        Assert.NotNull(error);

        Assert.Throws<SettingsImportException>(() => service.ImportSettings(badPath));

        // Non-object JSON.
        string arrayPath = CreateTempPath("kestrel_array_");
        File.WriteAllText(arrayPath, "[1,2,3]");
        Assert.False(service.TryImportSettings(arrayPath, out _));

        // Missing file.
        Assert.False(service.TryImportSettings(CreateTempPath("kestrel_missing_"), out _));

        // Current settings must be untouched.
        Assert.Equal(before, service.Settings.Theme);
        Assert.Equal(ApplicationTheme.Dark, service.Settings.Theme);
    }

    // ---------- MainViewModel integration ----------

    [Fact]
    public void ApplyPreset_RefreshesSectionViewModels()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness(prepareSettings: SetUserPreferences);
            var vm = h.ViewModel;

            vm.ApplyPreset(OverlayPreset.SteamMinimal);

            // Settings reflect the preset.
            Assert.Equal(OverlayLayoutOrientation.Vertical, h.SettingsService.Settings.LayoutOrientation);
            Assert.False(h.SettingsService.Settings.ShowFrametimeSparkline);
            Assert.False(h.SettingsService.Settings.ControlAllSectionsTogether);

            // Preserved preferences.
            Assert.Equal(ApplicationTheme.Light, h.SettingsService.Settings.Theme);
            Assert.Equal(0x31, h.SettingsService.Settings.HotkeyKey);

            // Section ViewModels were refreshed: only fps.avg enabled.
            var fps = GetSection(vm, MetricSectionId.Fps);
            Assert.True(GetMetric(fps, MetricIds.FpsAvg).IsEnabled);
            Assert.False(GetMetric(fps, MetricIds.FpsMax).IsEnabled);

            var cpu = GetSection(vm, MetricSectionId.Cpu);
            Assert.False(GetMetric(cpu, MetricIds.CpuLoad).IsEnabled);
        });
    }

    [Fact]
    public void ExportSettingsCommand_UsesInjectedFileDialog()
    {
        RunOnSta(() =>
        {
            var dialog = new FakeFileDialogService();
            string exportPath = CreateTempPath("kestrel_exportcmd_");
            dialog.SavePath = exportPath;

            using var h = BuildHarness(fileDialogService: dialog);

            h.ViewModel.ExportSettingsCommand.Execute(null);

            Assert.True(File.Exists(exportPath));
        });
    }

    [Fact]
    public void ImportSettingsCommand_AppliesImportedSettingsAndRefreshesViewModels()
    {
        RunOnSta(() =>
        {
            string exportPath = CreateTempPath("kestrel_exportimport_");

            using (var h = BuildHarness())
            {
                // Produce an export with a visible custom setting.
                h.SettingsService.Settings.Theme = ApplicationTheme.Light;
                h.SettingsService.Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled = false;
                h.SettingsService.ExportSettings(exportPath);
            }

            var dialog = new FakeFileDialogService();
            dialog.OpenPath = exportPath;

            using var h2 = BuildHarness(fileDialogService: dialog);

            h2.ViewModel.ImportSettingsCommand.Execute(null);

            // Imported settings were applied.
            Assert.Equal(ApplicationTheme.Light, h2.SettingsService.Settings.Theme);
            Assert.False(h2.SettingsService.Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);

            // Section ViewModels were refreshed to reflect the imported metric enablement.
            var fps = GetSection(h2.ViewModel, MetricSectionId.Fps);
            Assert.False(GetMetric(fps, MetricIds.FpsAvg).IsEnabled);
        });
    }

    [Fact]
    public void ImportSettings_LegacyJson_AppliesMigration()
    {
        string path = CreateTempPath();
        var service = new SettingsService(path);

        string legacyPath = CreateTempPath("kestrel_legacy_");
        string json = @"{
  ""fontColor"": ""#ABCDEF"",
  ""textOpacity"": 42,
  ""backgroundColor"": ""#102030"",
  ""backgroundOpacity"": 20,
  ""fontColorMode"": ""Dynamic"",
  ""showFpsLabel"": false
}";
        File.WriteAllText(legacyPath, json);

        service.ImportSettings(legacyPath);

        var s = service.Settings;
        // MasterAppearance seeded from legacy flat properties.
        Assert.Equal("#ABCDEF", s.MasterAppearance.FontColor);
        Assert.Equal(42, s.MasterAppearance.TextOpacity);
        Assert.Equal("#102030", s.MasterAppearance.BackgroundColor);
        Assert.Equal(20, s.MasterAppearance.BackgroundOpacity);
        Assert.Equal(FontColorMode.Dynamic, s.MasterAppearance.ColorMode);
        // Sections/metrics seeded.
        Assert.Equal(4, s.Sections.Count);
        Assert.Equal(5, s.Sections[MetricSectionId.Fps].Metrics.Count);
        // fps.avg enabled by default; label seeded from showFpsLabel (false).
        Assert.True(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);
        Assert.False(s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].ShowLabel);
    }
}
