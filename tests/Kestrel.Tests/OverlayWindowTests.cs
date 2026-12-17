namespace Kestrel.Tests;

using System;
using System.IO;
using System.Threading;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Microsoft.Extensions.DependencyInjection;
using Kestrel.ViewModels;
using Xunit;

public sealed class OverlayWindowTests
{
    // ---------- STA thread helper ----------

    /// <summary>
    /// Runs <paramref name="body"/> on an STA thread (required to instantiate
    /// WPF brushes and windows) and rethrows any exception on the test thread.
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

    // ---------- Harness ----------

    private sealed class TestHarness
    {
        public required SettingsService SettingsService { get; init; }
        public required TelemetryEngine Engine { get; init; }
        public required OverlayViewModel ViewModel { get; init; }
    }

    private static TestHarness BuildHarness()
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_overlaywindowtests_" + Guid.NewGuid().ToString("N"));
        var settingsService = new SettingsService(settingsPath);
        var engine = new TelemetryEngine(new EmptyScopeFactory());
        var viewModel = new OverlayViewModel(settingsService, engine);
        return new TestHarness
        {
            SettingsService = settingsService,
            Engine = engine,
            ViewModel = viewModel
        };
    }

    private static OverlaySectionViewModel GetSection(OverlayViewModel vm, MetricSectionId sectionId)
        => vm.Sections.First(s => s.SectionId == sectionId);

    private static OverlayMetricItemViewModel GetMetric(OverlaySectionViewModel section, string metricId)
        => section.Metrics.First(m => m.MetricId == metricId);

    // ---------- Tests ----------

    [Fact]
    public void AppSettings_LayoutOrientation_AndSparklineDefault()
    {
        var settings = AppSettings.CreateDefault();
        Assert.Equal(OverlayLayoutOrientation.Horizontal, settings.LayoutOrientation);
        Assert.False(settings.ShowFrametimeSparkline);
    }

    [Fact]
    public void ResetToDefaults_ResetsOverlayLayoutSettings()
    {
        var settings = AppSettings.CreateDefault();
        settings.LayoutOrientation = OverlayLayoutOrientation.Vertical;
        settings.ShowFrametimeSparkline = true;
        settings.ResetToDefaults();
        Assert.Equal(OverlayLayoutOrientation.Horizontal, settings.LayoutOrientation);
        Assert.False(settings.ShowFrametimeSparkline);
    }

    [Fact]
    public void OverlayWindow_CanBeConstructed_WithViewModelAndSettingsService()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            var window = new Kestrel.Views.OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                Assert.Same(h.ViewModel, window.DataContext);
            }
            finally
            {
                window.Close();
                h.ViewModel.Dispose();
            }
        });
    }

    [Fact]
    public void Orientation_Switching_UpdatesViewModelSettingsAndSections()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            try
            {
                Assert.Equal(OverlayLayoutOrientation.Horizontal, h.ViewModel.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Horizontal, h.SettingsService.Settings.LayoutOrientation);

                h.ViewModel.LayoutOrientation = OverlayLayoutOrientation.Vertical;

                Assert.Equal(OverlayLayoutOrientation.Vertical, h.ViewModel.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Vertical, h.SettingsService.Settings.LayoutOrientation);
                foreach (var section in h.ViewModel.Sections)
                {
                    Assert.Equal(OverlayLayoutOrientation.Vertical, section.LayoutOrientation);
                }
            }
            finally
            {
                h.ViewModel.Dispose();
            }
        });
    }

    [Fact]
    public void ShowFrametimeSparkline_EnablesFpsSectionSparkline()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            try
            {
                var fps = GetSection(h.ViewModel, MetricSectionId.Fps);
                Assert.False(fps.ShowSparkline);

                h.ViewModel.ShowFrametimeSparkline = true;

                Assert.True(h.SettingsService.Settings.ShowFrametimeSparkline);
                Assert.True(fps.ShowSparkline);
            }
            finally
            {
                h.ViewModel.Dispose();
            }
        });
    }

    [Fact]
    public void MetricBrushes_RemainIsolatedFromOverlayViewModelBrushes()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness();
            try
            {
                var fps = GetSection(h.ViewModel, MetricSectionId.Fps);
                var avg = GetMetric(fps, MetricIds.FpsAvg);

                // Per-metric brushes are created per metric item and are frozen,
                // and are not shared with the overlay-level (view model) brushes.
                Assert.NotSame(h.ViewModel.BackgroundColorBrush, avg.BackgroundColorBrush);
                Assert.NotSame(h.ViewModel.FontColorBrush, avg.FontColorBrush);
                Assert.True(avg.BackgroundColorBrush.IsFrozen);
                Assert.True(avg.FontColorBrush.IsFrozen);

                // Per-metric font size / weight mirror the settings values.
                Assert.Equal(h.SettingsService.Settings.FontSize, avg.FontSize);
                Assert.Equal(h.SettingsService.Settings.FontWeight, avg.FontWeight);
            }
            finally
            {
                h.ViewModel.Dispose();
            }
        });
    }
}
