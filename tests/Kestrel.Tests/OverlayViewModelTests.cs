namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Microsoft.Extensions.DependencyInjection;
using Kestrel.ViewModels;
using Xunit;

public sealed class OverlayViewModelTests
{
    // ---------- STA thread helper ----------

    /// <summary>
    /// Runs <paramref name="body"/> on an STA thread (required to instantiate
    /// WPF brushes) and rethrows any exception on the test thread.
    /// </summary>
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

    // ---------- Harness ----------

    private sealed class OverlayTestHarness
    {
        public SettingsService SettingsService { get; init; }
        public TelemetryEngine Engine { get; init; }
        public OverlayViewModel ViewModel { get; init; }
    }

    private static OverlayTestHarness BuildHarness(IFrameTelemetrySource? source = null, Action<AppSettings>? prepareSettings = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_overlay_vmtests_" + Guid.NewGuid().ToString("N"));
        var settingsService = new SettingsService(settingsPath);
        if (prepareSettings != null)
        {
            prepareSettings(settingsService.Settings);
        }

        var engine = new TelemetryEngine(new EmptyScopeFactory());
        var viewModel = new OverlayViewModel(settingsService, engine, source);
        return new OverlayTestHarness
        {
            SettingsService = settingsService,
            Engine = engine,
            ViewModel = viewModel
        };
    }

    private static OverlaySectionViewModel GetFpsSection(OverlayViewModel vm)
        => vm.Sections.First(s => s.SectionId == MetricSectionId.Fps);

    private static OverlayMetricItemViewModel GetMetric(OverlaySectionViewModel section, string metricId)
        => section.Metrics.First(m => m.MetricId == metricId);

    // ---------- Tests ----------

    [Fact]
    public void Sections_ArePopulatedFromSettings()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            var vm = h.ViewModel;

            Assert.Equal(4, vm.Sections.Count);

            var fps = GetFpsSection(vm);
            Assert.Equal(5, fps.Metrics.Count);
            Assert.Equal("FPS", fps.Title);

            var avg = GetMetric(fps, MetricIds.FpsAvg);
            Assert.True(avg.IsVisible);
            Assert.True(avg.ShowLabel);
            Assert.Equal("FPS", avg.Label);
            Assert.Equal("FPS", avg.Unit);
            Assert.False(GetMetric(fps, MetricIds.FpsMax).IsVisible);
            Assert.False(GetMetric(fps, MetricIds.FpsFrametime).IsVisible);
        });
    }

    [Fact]
    public void ControlAllSectionsTogetherFalse_UsesSectionStyle()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            h.SettingsService.UpdateProperties(s => s.ControlAllSectionsTogether = false);
            h.SettingsService.UpdateProperties(s =>
            {
                var fps = s.Sections[MetricSectionId.Fps];
                fps.UseMasterStyle = false;
                fps.Style = new AppearanceStyle { FontColor = "#ABCDEF", TextOpacity = 55 };
            });

            var fps = GetFpsSection(h.ViewModel);
            var avg = GetMetric(fps, MetricIds.FpsAvg);

            Assert.Equal(0xAB, avg.FontColorBrush.Color.R);
            Assert.Equal(0xCD, avg.FontColorBrush.Color.G);
            Assert.Equal(0xEF, avg.FontColorBrush.Color.B);
            Assert.Equal(0.55, avg.TextOpacityValue);
        });
    }

    [Fact]
    public void SectionOverrideChildMetricsFalse_PerMetricOverrideWins()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            h.SettingsService.UpdateProperties(s =>
            {
                s.ControlAllSectionsTogether = false;
                var fps = s.Sections[MetricSectionId.Fps];
                fps.UseMasterStyle = false;
                fps.OverrideChildMetrics = false;
                fps.Metrics[MetricIds.FpsAvg].Style = new AppearanceStyle { FontColor = "#112233", TextOpacity = 70 };
            });

            var fps = GetFpsSection(h.ViewModel);
            var avg = GetMetric(fps, MetricIds.FpsAvg);
            var max = GetMetric(fps, MetricIds.FpsMax);

            Assert.Equal(0x11, avg.FontColorBrush.Color.R);
            Assert.Equal(0x22, avg.FontColorBrush.Color.G);
            Assert.Equal(0x33, avg.FontColorBrush.Color.B);
            Assert.Equal(0.7, avg.TextOpacityValue);
            // fps.max has no metric override, so the master style applies.
            Assert.Equal(0xFF, max.FontColorBrush.Color.R);
            Assert.Equal(0xFF, max.FontColorBrush.Color.G);
            Assert.Equal(0xFF, max.FontColorBrush.Color.B);
            Assert.Equal(1.0, max.TextOpacityValue);
        });
    }

    [Fact]
    public void ControlAllSectionsTogetherTrue_MasterStyleWins()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            h.SettingsService.UpdateProperties(s =>
            {
                s.ControlAllSectionsTogether = true;
                s.MasterAppearance = new AppearanceStyle { FontColor = "#00FF00", TextOpacity = 10 };
            });

            var fps = GetFpsSection(h.ViewModel);
            var avg = GetMetric(fps, MetricIds.FpsAvg);

            Assert.Equal(0x00, avg.FontColorBrush.Color.R);
            Assert.Equal(0xFF, avg.FontColorBrush.Color.G);
            Assert.Equal(0x00, avg.FontColorBrush.Color.B);
            Assert.Equal(0.1, avg.TextOpacityValue);
        });
    }

    [Fact]
    public void MetricVisibilityToggle_UpdatesItemAndSectionVisibility()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            h.SettingsService.UpdateProperties(s =>
            {
                var fps = s.Sections[MetricSectionId.Fps];
                fps.Metrics[MetricIds.FpsAvg].IsEnabled = false;
            });

            var fps = GetFpsSection(h.ViewModel);
            var avg = GetMetric(fps, MetricIds.FpsAvg);

            Assert.False(avg.IsVisible);
            Assert.False(fps.IsVisible);
        });
    }

    [Fact]
    public void ApplyUpdate_OnlyUpdatesWhenValueChanges()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            var fps = GetFpsSection(h.ViewModel);
            var avg = GetMetric(fps, MetricIds.FpsAvg);

            var brushBefore = avg.FontColorBrush;
            string hex = $"#{avg.FontColorBrush.Color.R:X2}{avg.FontColorBrush.Color.G:X2}{avg.FontColorBrush.Color.B:X2}";

            // Same values: no property or brush should change.
            avg.ApplyUpdate(
                label: avg.Label,
                formattedValue: avg.FormattedValue,
                isVisible: avg.IsVisible,
                showLabel: avg.ShowLabel,
                unit: avg.Unit,
                fontColor: hex,
                textOpacity: 100,
                backgroundColor: "#000000",
                showSparkline: avg.ShowSparkline,
                sparklinePoints: null);

            Assert.Same(brushBefore, avg.FontColorBrush);

            // Changed values: only those update.
            avg.ApplyUpdate(formattedValue: "60", showSparkline: true);
            Assert.Equal("60", avg.FormattedValue);
            Assert.True(avg.ShowSparkline);
        });
    }

    [Fact]
    public void FrameSparkline_UpdatesOnlyWhenFrametimeMetricEnabled()
    {
        RunOnSta(() =>
        {
            var snapshot = new FrameTelemetrySnapshot
            {
                AverageFps = 60,
                MaxFps = 90,
                OnePercentLowFps = 50,
                PointOnePercentLowFps = 40,
                AverageFrameTimeMs = 16.6,
                RecentFrameTimesMs = new List<double> { 16.5, 16.6, 16.7 },
                HasData = true
            };
            var source = new FakeFrameTelemetrySource { CurrentSnapshot = snapshot };

            // Frametime metric disabled: no sparkline.
            var hDisabled = BuildHarness(source: source);
            var fpsDisabled = GetFpsSection(hDisabled.ViewModel);
            var frametimeDisabled = GetMetric(fpsDisabled, MetricIds.FpsFrametime);
            Assert.False(frametimeDisabled.ShowSparkline);
            Assert.Empty(frametimeDisabled.SparklinePoints);

            // Frametime metric enabled: sparkline points are populated from the snapshot.
            var hEnabled = BuildHarness(
                source: source,
                prepareSettings: s => s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsFrametime].IsEnabled = true);
            var fpsEnabled = GetFpsSection(hEnabled.ViewModel);
            var frametime = GetMetric(fpsEnabled, MetricIds.FpsFrametime);

            Assert.True(frametime.ShowSparkline);
            Assert.True(frametime.IsVisible);
            Assert.Equal(3, frametime.SparklinePoints.Count);
            Assert.True(fpsEnabled.ShowSparkline);
        });
    }

    [Fact]
    public void DefaultMetricConfigs_HaveShowLabelTrue()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            var settings = h.SettingsService.Settings;
            // Every default metric config (fps.avg, fps.max, fps.low1, fps.low01,
            // fps.frametime, and the hardware metrics) shows its label.
            foreach (var section in settings.Sections.Values)
            {
                foreach (var config in section.Metrics.Values)
                {
                    Assert.True(config.ShowLabel);
                }
            }
        });
    }

    [Fact]
    public void OverlayMetricItemViewModel_UnitVisibility_FpsCountMetricsAlwaysCollapseUnit()
    {
        RunOnSta(() =>
        {
            // fps.avg with ShowLabel = true: label "FPS" visible, redundant "FPS" unit collapsed.
            var avgItem = new OverlayMetricItemViewModel(MetricSectionId.Fps, MetricIds.FpsAvg);
            avgItem.ApplyUpdate(label: "FPS", formattedValue: "153", unit: "FPS", showLabel: true);
            Assert.True(avgItem.ShowLabel);
            Assert.Equal(Visibility.Visible, avgItem.LabelVisibility);
            Assert.Equal(Visibility.Collapsed, avgItem.UnitVisibility);

            // ShowLabel = false: only the number renders (label and unit collapsed).
            avgItem.ApplyUpdate(showLabel: false);
            Assert.False(avgItem.ShowLabel);
            Assert.Equal(Visibility.Collapsed, avgItem.LabelVisibility);
            Assert.Equal(Visibility.Collapsed, avgItem.UnitVisibility);

            // Non-FPS metrics (fps.frametime) keep their unit visible even with ShowLabel = false.
            var ftItem = new OverlayMetricItemViewModel(MetricSectionId.Fps, MetricIds.FpsFrametime);
            ftItem.ApplyUpdate(label: "Frame Time", formattedValue: "16.6", unit: "ms", showLabel: true);
            Assert.Equal(Visibility.Visible, ftItem.UnitVisibility);
            ftItem.ApplyUpdate(showLabel: false);
            Assert.Equal(Visibility.Collapsed, ftItem.LabelVisibility);
            Assert.Equal(Visibility.Visible, ftItem.UnitVisibility);
        });
    }
}
