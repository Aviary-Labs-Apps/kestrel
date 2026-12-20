namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Polyline = System.Windows.Shapes.Polyline;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Markup;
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
        private readonly IServiceProvider _provider;
        public EmptyScope(IServiceProvider provider) => _provider = provider;
        public IServiceProvider ServiceProvider => _provider;
        public void Dispose() { }
    }

    private sealed class EmptyProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class EmptyScopeFactory : IServiceScopeFactory
    {
        private readonly IServiceProvider _provider = new EmptyProvider();
        public IServiceScope CreateScope() => new EmptyScope(_provider);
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

    private sealed class StubFpsProvider : IMetricProvider
    {
        private readonly Func<double> _valueFactory;

        public StubFpsProvider(Func<double> valueFactory) => _valueFactory = valueFactory;

        public string Id => MetricIds.FpsAvg;
        public string DisplayName => "FPS";
        public string Unit => "FPS";
        public bool IsEnabled { get; set; } = true;
        public void Start() { }
        public void Stop() { }
        public void SetTargetProcess(int? pid, string? processName = null) { }
        public double GetCurrentValue() => _valueFactory();
        public void Dispose() { }
    }

    private sealed class StubScope : IServiceScope
    {
        public StubScope(IServiceProvider provider) => ServiceProvider = provider;
        public IServiceProvider ServiceProvider { get; }
        public void Dispose() { }
    }

    private sealed class StubProvider : IServiceProvider
    {
        private readonly IMetricProvider[] _providers;
        public StubProvider(params IMetricProvider[] providers) => _providers = providers;
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IEnumerable<IMetricProvider>) ? _providers : null;
    }

    private sealed class StubScopeFactory : IServiceScopeFactory
    {
        private readonly IServiceProvider _provider;
        public StubScopeFactory(params IMetricProvider[] providers) => _provider = new StubProvider(providers);
        public IServiceScope CreateScope() => new StubScope(_provider);
    }

    private sealed class BindingErrorListener : TraceListener
    {
        public List<string> Errors { get; } = new();
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrEmpty(message) &&
                (message.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
                 message.Contains("Cannot", StringComparison.OrdinalIgnoreCase)))
            {
                Errors.Add(message);
            }
        }
    }

    // ---------- Harness ----------

    private sealed class TestHarness : IDisposable
    {
        public required string SettingsPath { get; init; }
        public required SettingsService SettingsService { get; init; }
        public required TelemetryEngine Engine { get; init; }
        public required OverlayViewModel ViewModel { get; init; }

        public void Dispose()
        {
            ViewModel.Dispose();
            Engine.Dispose();
            try { File.Delete(SettingsPath); } catch { }
        }
    }

    private static TestHarness BuildHarness(
        IFrameTelemetrySource? frameSource = null,
        Action<AppSettings>? prepareSettings = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_overlaywindowtests_" + Guid.NewGuid().ToString("N"));
        var settingsService = new SettingsService(settingsPath);
        if (prepareSettings is not null)
        {
            prepareSettings(settingsService.Settings);
        }

        var engine = new TelemetryEngine(new EmptyScopeFactory());
        var viewModel = new OverlayViewModel(settingsService, engine, frameSource);
        return new TestHarness
        {
            SettingsPath = settingsPath,
            SettingsService = settingsService,
            Engine = engine,
            ViewModel = viewModel
        };
    }

    private static OverlaySectionViewModel GetSection(OverlayViewModel vm, MetricSectionId sectionId)
        => vm.Sections.First(s => s.SectionId == sectionId);

    private static OverlayMetricItemViewModel GetMetric(OverlaySectionViewModel section, string metricId)
        => section.Metrics.First(m => m.MetricId == metricId);

    private static void PumpDispatcher(Window window)
    {
        window.UpdateLayout();
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        window.UpdateLayout();
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static T? FindVisualChild<T>(DependencyObject root, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        foreach (T child in FindVisualChildren<T>(root))
        {
            if (predicate is null || predicate(child))
            {
                return child;
            }
        }

        return null;
    }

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
            using var h = BuildHarness();
            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                Assert.Same(h.ViewModel, window.DataContext);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Orientation_Switching_UpdatesViewModelSettingsAndSections()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

                var rootPanel = FindVisualChild<StackPanel>(window, sp => sp.Name == "RootItemsPanel");
                Assert.NotNull(rootPanel);
                Assert.Equal(Orientation.Horizontal, rootPanel!.Orientation);

                Assert.Equal(OverlayLayoutOrientation.Horizontal, h.ViewModel.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Horizontal, h.SettingsService.Settings.LayoutOrientation);

                h.ViewModel.LayoutOrientation = OverlayLayoutOrientation.Vertical;
                PumpDispatcher(window);

                Assert.Equal(OverlayLayoutOrientation.Vertical, h.ViewModel.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Vertical, h.SettingsService.Settings.LayoutOrientation);
                Assert.Equal(Orientation.Vertical, rootPanel.Orientation);

                foreach (var section in h.ViewModel.Sections)
                {
                    Assert.Equal(OverlayLayoutOrientation.Vertical, section.LayoutOrientation);
                    Assert.Equal(Orientation.Vertical, section.PanelOrientation);
                }

                var sectionPanels = FindVisualChildren<StackPanel>(rootPanel)
                    .Where(sp => sp.Name == "SectionContainerPanel")
                    .ToList();
                Assert.Equal(4, sectionPanels.Count);
                Assert.All(sectionPanels, sp => Assert.Equal(Orientation.Vertical, sp.Orientation));

                var metricsPanels = FindVisualChildren<StackPanel>(rootPanel)
                    .Where(sp => sp.Name == "SectionMetricsPanel")
                    .ToList();
                Assert.NotEmpty(metricsPanels);
                Assert.All(metricsPanels, sp => Assert.Equal(Orientation.Vertical, sp.Orientation));

                h.ViewModel.LayoutOrientation = OverlayLayoutOrientation.Horizontal;
                PumpDispatcher(window);
                Assert.Equal(Orientation.Horizontal, rootPanel.Orientation);
                Assert.All(sectionPanels, sp => Assert.Equal(Orientation.Horizontal, sp.Orientation));
                Assert.All(metricsPanels, sp => Assert.Equal(Orientation.Horizontal, sp.Orientation));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void OverlayWindow_RendersPerMetricPills_AndCollapsesDisabledSectionsAndMetrics()
    {
        RunOnSta(() =>
        {
            var bindingListener = new BindingErrorListener();
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(bindingListener);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

            using var h = BuildHarness();
            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

                Assert.Empty(bindingListener.Errors);

                var sectionStacks = FindVisualChildren<StackPanel>(window)
                    .Where(sp => sp.Name == "SectionContainerPanel")
                    .ToList();
                Assert.Equal(4, sectionStacks.Count);

                var fpsStack = sectionStacks.Single(sp => ((OverlaySectionViewModel)sp.DataContext).SectionId == MetricSectionId.Fps);
                Assert.Equal(Visibility.Visible, fpsStack.Visibility);
                foreach (var other in sectionStacks.Where(sp => !ReferenceEquals(sp, fpsStack)))
                {
                    Assert.Equal(Visibility.Collapsed, other.Visibility);
                }

                var metricPills = FindVisualChildren<Border>(window)
                    .Where(b => b.DataContext is OverlayMetricItemViewModel)
                    .ToList();
                Assert.Equal(5, metricPills.Count);

                var visiblePills = metricPills.Where(b => b.Visibility == Visibility.Visible).ToList();
                var avgPill = Assert.Single(visiblePills);
                var avgItem = Assert.IsType<OverlayMetricItemViewModel>(avgPill.DataContext);
                Assert.Equal(MetricIds.FpsAvg, avgItem.MetricId);
                Assert.Equal(165, avgItem.BackgroundColorBrush.Color.A); // 65% opacity -> 165
                Assert.Same(avgItem.BackgroundColorBrush, avgPill.Background);

                // For fps.avg with ShowLabel=true, Label ("FPS") and value ("0") are visible while redundant Unit ("FPS") is collapsed.
                var avgTexts = FindVisualChildren<TextBlock>(avgPill).ToList();
                Assert.Equal(3, avgTexts.Count);
                Assert.Equal(Visibility.Visible, avgTexts[0].Visibility);
                Assert.Equal("FPS", avgTexts[0].Text);
                Assert.Equal(Visibility.Visible, avgTexts[1].Visibility);
                Assert.Equal("0", avgTexts[1].Text);
                Assert.Equal(Visibility.Collapsed, avgTexts[2].Visibility);

                // Enable a CPU metric and fps.frametime (without label) and verify live pill & section updates.
                h.SettingsService.UpdateProperties(s =>
                {
                    s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled = true;
                    s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].ShowLabel = true;
                    s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsFrametime].IsEnabled = true;
                    s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsFrametime].ShowLabel = false;
                });
                PumpDispatcher(window);

                var cpuStack = sectionStacks.Single(sp => ((OverlaySectionViewModel)sp.DataContext).SectionId == MetricSectionId.Cpu);
                Assert.Equal(Visibility.Visible, cpuStack.Visibility);

                metricPills = FindVisualChildren<Border>(window)
                    .Where(b => b.DataContext is OverlayMetricItemViewModel)
                    .ToList();
                Assert.Equal(7, metricPills.Count);

                var cpuPill = metricPills.Single(b => ((OverlayMetricItemViewModel)b.DataContext).MetricId == MetricIds.CpuLoad);
                Assert.Equal(Visibility.Visible, cpuPill.Visibility);
                var cpuTexts = FindVisualChildren<TextBlock>(cpuPill).ToList();
                Assert.Equal(Visibility.Visible, cpuTexts[0].Visibility);
                Assert.Equal("CPU Load", cpuTexts[0].Text);
                Assert.Equal(Visibility.Visible, cpuTexts[2].Visibility);
                Assert.Equal("%", cpuTexts[2].Text);

                var ftPill = metricPills.Single(b => ((OverlayMetricItemViewModel)b.DataContext).MetricId == MetricIds.FpsFrametime);
                Assert.Equal(Visibility.Visible, ftPill.Visibility);
                var ftTexts = FindVisualChildren<TextBlock>(ftPill).ToList();
                Assert.Equal(Visibility.Collapsed, ftTexts[0].Visibility);
                Assert.Equal(Visibility.Visible, ftTexts[2].Visibility);
                Assert.Equal("ms", ftTexts[2].Text);

                Assert.Empty(bindingListener.Errors);
            }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingListener);
                window.Close();
            }
        });
    }

    [Fact]
    public void ShowFrametimeSparkline_EnablesAndRendersFpsSectionPolyline()
    {
        RunOnSta(() =>
        {
            var frameSource = new FakeFrameTelemetrySource
            {
                CurrentSnapshot = new FrameTelemetrySnapshot
                {
                    AverageFps = 60,
                    MaxFps = 90,
                    OnePercentLowFps = 50,
                    PointOnePercentLowFps = 40,
                    AverageFrameTimeMs = 16.6,
                    RecentFrameTimesMs = new List<double> { 10.0, 25.0, 50.0 },
                    HasData = true
                }
            };

            using var h = BuildHarness(frameSource: frameSource);
            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

                var fps = GetSection(h.ViewModel, MetricSectionId.Fps);
                Assert.False(fps.ShowSparkline);

                var polyline = FindVisualChild<Polyline>(window);
                Assert.NotNull(polyline);
                var sparklineBorder = VisualTreeHelper.GetParent(polyline!) as Border;
                Assert.NotNull(sparklineBorder);
                Assert.Equal(Visibility.Collapsed, sparklineBorder!.Visibility);

                h.ViewModel.ShowFrametimeSparkline = true;
                PumpDispatcher(window);

                Assert.True(h.SettingsService.Settings.ShowFrametimeSparkline);
                Assert.True(fps.ShowSparkline);
                Assert.Equal(Visibility.Visible, sparklineBorder.Visibility);
                Assert.Equal(3, polyline.Points.Count);
                Assert.Equal(0.0, polyline.Points[0].X);
                Assert.Equal(OverlayViewModel.SparklineWidth, polyline.Points[2].X);
                Assert.Equal(0.0, polyline.Points[2].Y); // 50 ms ceiling -> top (0)
                Assert.Same(fps.SparklineStrokeBrush, polyline.Stroke);
                Assert.Same(fps.SparklineBackgroundBrush, sparklineBorder.Background);

                // UI-thread snapshot update refreshes the bound Polyline.Points dynamically.
                frameSource.CurrentSnapshot = new FrameTelemetrySnapshot
                {
                    AverageFps = 120,
                    MaxFps = 144,
                    OnePercentLowFps = 100,
                    PointOnePercentLowFps = 80,
                    AverageFrameTimeMs = 8.33,
                    RecentFrameTimesMs = new List<double> { 8.0, 8.3, 8.5, 16.0 },
                    HasData = true
                };
                h.SettingsService.UpdateProperties(_ => { });
                PumpDispatcher(window);
                Assert.Equal(4, polyline.Points.Count);

                // Live TelemetryEngine poll updates OverlayViewModel metric values and sparkline points.
                frameSource.CurrentSnapshot = new FrameTelemetrySnapshot
                {
                    AverageFps = 120,
                    MaxFps = 144,
                    OnePercentLowFps = 100,
                    PointOnePercentLowFps = 80,
                    AverageFrameTimeMs = 8.33,
                    RecentFrameTimesMs = new List<double> { 8.0, 8.3, 8.5, 16.0, 20.0 },
                    HasData = true
                };

                using var polled = new ManualResetEventSlim(false);
                var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_sparklinelive_" + Guid.NewGuid().ToString("N"));
                var liveSettings = new SettingsService(settingsPath);
                liveSettings.UpdateProperties(s =>
                {
                    s.PollingIntervalMs = 250;
                    s.ShowFrametimeSparkline = true;
                });
                using var liveEngine = new TelemetryEngine(
                    new StubScopeFactory(new StubFpsProvider(() => 120.0)));
                using var liveVm = new OverlayViewModel(liveSettings, liveEngine, frameSource);
                liveEngine.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == MetricIds.FpsAvg)
                    {
                        polled.Set();
                    }
                };
                try
                {
                    var liveFps = GetSection(liveVm, MetricSectionId.Fps);
                    Assert.Equal(5, liveFps.SparklinePointsCollection.Count);

                    frameSource.CurrentSnapshot = new FrameTelemetrySnapshot
                    {
                        AverageFps = 120,
                        MaxFps = 144,
                        OnePercentLowFps = 100,
                        PointOnePercentLowFps = 80,
                        AverageFrameTimeMs = 8.33,
                        RecentFrameTimesMs = new List<double> { 8.0, 8.3, 8.5, 16.0, 20.0, 25.0 },
                        HasData = true
                    };
                    liveEngine.Start();
                    Assert.True(polled.Wait(TimeSpan.FromSeconds(5)));
                    liveEngine.Stop();

                    Assert.Equal("120", GetMetric(liveFps, MetricIds.FpsAvg).FormattedValue);
                    Assert.Equal(6, liveFps.SparklinePointsCollection.Count);
                }
                finally
                {
                    try { File.Delete(settingsPath); } catch { }
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void MetricBrushes_RemainIsolatedFromOverlayViewModelBrushesAndThemeChanges()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness(prepareSettings: s =>
            {
                s.ControlAllSectionsTogether = false;
                s.Sections[MetricSectionId.Fps].UseMasterStyle = false;
                s.Sections[MetricSectionId.Fps].OverrideChildMetrics = false;
                s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].Style = new AppearanceStyle
                {
                    FontColor = "#12AB34",
                    TextOpacity = 75,
                    BackgroundColor = "#223344",
                    BackgroundOpacity = 80,
                    ColorMode = FontColorMode.Static
                };
            });

            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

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

                var avgPill = FindVisualChildren<Border>(window)
                    .Single(b => ReferenceEquals(b.DataContext, avg));
                var avgValueText = FindVisualChildren<TextBlock>(avgPill)
                    .First(tb => tb.Visibility == Visibility.Visible);

                Color expectedBg = Color.FromArgb(204, 0x22, 0x33, 0x44);
                Color expectedFg = Color.FromRgb(0x12, 0xAB, 0x34);
                Assert.Equal(expectedBg, ((SolidColorBrush)avgPill.Background).Color);
                Assert.Equal(expectedFg, ((SolidColorBrush)avgValueText.Foreground).Color);
                Assert.Equal(0.75, avgValueText.Opacity, 3);

                // Simulate WPF-UI Light and Dark theme dictionary switches and confirm
                // OverlayWindow's rendered metric brushes remain completely isolated.
                var themeDict = new ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Light };
                window.Resources.MergedDictionaries.Add(themeDict);
                PumpDispatcher(window);

                Assert.Equal(expectedBg, ((SolidColorBrush)avgPill.Background).Color);
                Assert.Equal(expectedFg, ((SolidColorBrush)avgValueText.Foreground).Color);

                themeDict.Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark;
                PumpDispatcher(window);

                Assert.Equal(expectedBg, ((SolidColorBrush)avgPill.Background).Color);
                Assert.Equal(expectedFg, ((SolidColorBrush)avgValueText.Foreground).Color);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void OverlayWindow_SizeChanged_ReanchorsRightEdge_AndPreservesUnlockAndPixelShift()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness(prepareSettings: s =>
            {
                s.Anchor = OverlayAnchor.TopRight;
            });
            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

                double initialWidth = window.ActualWidth;
                double initialRight = window.Left + window.ActualWidth;

                // Enable additional metrics so width expands; SizeChanged must invoke UpdatePosition()
                // keeping the TopRight anchor aligned.
                h.SettingsService.UpdateProperties(s =>
                {
                    s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsMax].IsEnabled = true;
                    s.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsLow1].IsEnabled = true;
                    s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled = true;
                });
                PumpDispatcher(window);

                Assert.True(window.ActualWidth > initialWidth);
                Assert.InRange(Math.Abs((window.Left + window.ActualWidth) - initialRight), 0, 1.5);

                // Verify UnlockBorder and PixelShift TranslateTransform remain wired.
                var unlockBorder = FindVisualChild<Border>(window, b => b.Name == "UnlockBorder");
                Assert.NotNull(unlockBorder);
                Assert.Equal(Visibility.Hidden, unlockBorder!.Visibility);

                h.ViewModel.IsPositionUnlocked = true;
                PumpDispatcher(window);
                Assert.Equal(Visibility.Visible, unlockBorder.Visibility);

                var contentContainer = FindVisualChild<Border>(window, b => b.Name == "ContentContainer");
                Assert.NotNull(contentContainer);
                var transform = Assert.IsType<TranslateTransform>(contentContainer!.RenderTransform);
                h.ViewModel.PixelShiftOffsetX = 4;
                h.ViewModel.PixelShiftOffsetY = -3;
                PumpDispatcher(window);
                Assert.Equal(4, transform.X);
                Assert.Equal(-3, transform.Y);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void OverlayWindow_MetricPills_ShowDistinctLabels_BeforeValue_AndCollapseRedundantFpsUnits()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            // Enable the additional FPS metrics; their labels default to on.
            h.SettingsService.UpdateProperties(s =>
            {
                var fps = s.Sections[MetricSectionId.Fps];
                fps.Metrics[MetricIds.FpsMax].IsEnabled = true;
                fps.Metrics[MetricIds.FpsLow1].IsEnabled = true;
                fps.Metrics[MetricIds.FpsLow01].IsEnabled = true;
                fps.Metrics[MetricIds.FpsFrametime].IsEnabled = true;
            });
            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

                var metricPills = FindVisualChildren<Border>(window)
                    .Where(b => b.DataContext is OverlayMetricItemViewModel)
                    .ToList();
                // fps.avg (default) plus the three newly enabled metrics and frametime.
                Assert.Equal(5, metricPills.Count);

                var expectedLabels = new Dictionary<string, string>
                {
                    [MetricIds.FpsAvg] = "FPS",
                    [MetricIds.FpsMax] = "Max FPS",
                    [MetricIds.FpsLow1] = "1% Low",
                    [MetricIds.FpsLow01] = "0.1% Low",
                    [MetricIds.FpsFrametime] = "Frame Time",
                };

                foreach (var metricId in expectedLabels.Keys)
                {
                    var pill = metricPills.Single(b => ((OverlayMetricItemViewModel)b.DataContext).MetricId == metricId);
                    var texts = FindVisualChildren<TextBlock>(pill).ToList();
                    Assert.Equal(3, texts.Count);
                    // The label is rendered before the formatted value.
                    Assert.Equal(expectedLabels[metricId], texts[0].Text);
                    Assert.Equal(Visibility.Visible, texts[0].Visibility);
                    Assert.Equal(Visibility.Visible, texts[1].Visibility);
                    // The fps count metrics collapse the redundant "FPS" unit,
                    // while fps.frametime keeps its "ms" unit.
                    if (metricId == MetricIds.FpsFrametime)
                    {
                        Assert.Equal(Visibility.Visible, texts[2].Visibility);
                        Assert.Equal("ms", texts[2].Text);
                    }
                    else
                    {
                        Assert.Equal(Visibility.Collapsed, texts[2].Visibility);
                    }
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void OverlayWindow_MetricWithExplicitShowLabelFalse_HidesLabel_AndUnitForFpsCountMetrics()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            h.SettingsService.UpdateProperties(s =>
            {
                var fps = s.Sections[MetricSectionId.Fps];
                fps.Metrics[MetricIds.FpsMax].IsEnabled = true;
                fps.Metrics[MetricIds.FpsLow1].IsEnabled = true;
                fps.Metrics[MetricIds.FpsLow01].IsEnabled = true;
                fps.Metrics[MetricIds.FpsAvg].ShowLabel = false;
                fps.Metrics[MetricIds.FpsMax].ShowLabel = false;
                fps.Metrics[MetricIds.FpsLow1].ShowLabel = false;
                fps.Metrics[MetricIds.FpsLow01].ShowLabel = false;
            });
            var window = new OverlayWindow(h.ViewModel, h.SettingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

                foreach (string metricId in new[] { MetricIds.FpsAvg, MetricIds.FpsMax, MetricIds.FpsLow1, MetricIds.FpsLow01 })
                {
                    var pill = FindVisualChildren<Border>(window)
                        .Single(b => b.DataContext is OverlayMetricItemViewModel m && m.MetricId == metricId);
                    var texts = FindVisualChildren<TextBlock>(pill).ToList();
                    Assert.Equal(3, texts.Count);
                    // With ShowLabel = false on an fps count metric, both the
                    // label and the trailing "FPS" unit are collapsed; only
                    // the numeric value remains visible.
                    Assert.Equal(Visibility.Collapsed, texts[0].Visibility);
                    Assert.Equal(Visibility.Visible, texts[1].Visibility);
                    Assert.Equal(Visibility.Collapsed, texts[2].Visibility);
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    // ---------- P7.2 audit helpers ----------

    private static double[] CaptureAnchorInvariants(OverlayWindow window, OverlayAnchor anchor)
    {
        double width = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
        double height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        double left = window.Left;
        double top = window.Top;
        double horizontal = anchor switch
        {
            OverlayAnchor.TopCenter or OverlayAnchor.BottomCenter => left + width / 2.0,
            OverlayAnchor.TopRight or OverlayAnchor.BottomRight => left + width,
            _ => left
        };
        double vertical = anchor switch
        {
            OverlayAnchor.BottomLeft or OverlayAnchor.BottomCenter or OverlayAnchor.BottomRight => top + height,
            _ => top
        };
        return [horizontal, vertical];
    }

    private static void AssertAnchorInvariantsStable(double[] before, double[] after, OverlayAnchor anchor)
    {
        Assert.True(Math.Abs(before[0] - after[0]) <= 1.5,
            $"anchor {anchor}: horizontal invariant drifted {before[0]} -> {after[0]}");
        Assert.True(Math.Abs(before[1] - after[1]) <= 1.5,
            $"anchor {anchor}: vertical invariant drifted {before[1]} -> {after[1]}");
    }

    [Fact]
    public void MainViewModel_LayoutOrientation_PropagatesLiveToOverlayViewModelAndPanels()
    {
        RunOnSta(() =>
        {
            var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_p72_mainvm_" + Guid.NewGuid().ToString("N"));
            var settingsService = new SettingsService(settingsPath);
            var engine = new TelemetryEngine(new EmptyScopeFactory());
            var overlayVm = new OverlayViewModel(settingsService, engine, null);
            var overlayWindow = new OverlayWindow(overlayVm, settingsService);
            var startup = new StartupService("kestrel.exe");
            var mainVm = new MainViewModel(settingsService, overlayWindow, startup, new IMetricProvider[0], null, overlayVm);

            try
            {
                overlayWindow.Show();
                PumpDispatcher(overlayWindow);

                var rootPanel = FindVisualChild<StackPanel>(overlayWindow, sp => sp.Name == "RootItemsPanel");
                Assert.NotNull(rootPanel);
                Assert.Equal(Orientation.Horizontal, rootPanel!.Orientation);

                mainVm.LayoutOrientation = OverlayLayoutOrientation.Vertical;
                PumpDispatcher(overlayWindow);

                // MainViewModel setter -> settings -> OverlayViewModel/sections.
                Assert.Equal(OverlayLayoutOrientation.Vertical, settingsService.Settings.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Vertical, overlayVm.LayoutOrientation);
                foreach (var section in overlayVm.Sections)
                {
                    Assert.Equal(OverlayLayoutOrientation.Vertical, section.LayoutOrientation);
                    Assert.Equal(Orientation.Vertical, section.PanelOrientation);
                }

                // OverlayWindow panels flip with the new orientation.
                var rootPanelAfter = FindVisualChild<StackPanel>(overlayWindow, sp => sp.Name == "RootItemsPanel");
                Assert.NotNull(rootPanelAfter);
                Assert.Equal(Orientation.Vertical, rootPanelAfter!.Orientation);

                var sectionPanels = FindVisualChildren<StackPanel>(rootPanelAfter)
                    .Where(sp => sp.Name == "SectionContainerPanel")
                    .ToList();
                Assert.NotEmpty(sectionPanels);
                Assert.All(sectionPanels, sp => Assert.Equal(Orientation.Vertical, sp.Orientation));

                var metricsPanels = FindVisualChildren<StackPanel>(rootPanelAfter)
                    .Where(sp => sp.Name == "SectionMetricsPanel")
                    .ToList();
                Assert.NotEmpty(metricsPanels);
                Assert.All(metricsPanels, sp => Assert.Equal(Orientation.Vertical, sp.Orientation));
            }
            finally
            {
                overlayWindow.Close();
            }
        });
    }

    [Fact]
    public void OrientationSwitch_KeepsAllSixAnchorsAligned()
    {
        RunOnSta(() =>
        {
            foreach (OverlayAnchor anchor in Enum.GetValues<OverlayAnchor>())
            {
                var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_p72_anchor_" + Guid.NewGuid().ToString("N"));
                var settingsService = new SettingsService(settingsPath);
                var engine = new TelemetryEngine(new EmptyScopeFactory());
                var overlayVm = new OverlayViewModel(settingsService, engine, null);
                var window = new OverlayWindow(overlayVm, settingsService);
                try
                {
                    // Enable extra metrics so the layout size differs between orientations.
                    settingsService.UpdateProperties(s =>
                    {
                        s.Anchor = anchor;
                        var fps = s.Sections[MetricSectionId.Fps];
                        fps.Metrics[MetricIds.FpsMax].IsEnabled = true;
                        fps.Metrics[MetricIds.FpsLow1].IsEnabled = true;
                        s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled = true;
                    });
                    window.Show();
                    PumpDispatcher(window);

                    var before = CaptureAnchorInvariants(window, anchor);
                    double beforeWidth = window.ActualWidth;
                    double beforeHeight = window.ActualHeight;
                    overlayVm.LayoutOrientation = OverlayLayoutOrientation.Vertical;
                    PumpDispatcher(window);
                    var after = CaptureAnchorInvariants(window, anchor);
                    AssertAnchorInvariantsStable(before, after, anchor);
                    Assert.True(window.ActualWidth != beforeWidth || window.ActualHeight != beforeHeight,
                        $"anchor {anchor}: window size did not change after switching to Vertical (before {beforeWidth}x{beforeHeight}, after {window.ActualWidth}x{window.ActualHeight})");
                }
                finally
                {
                    window.Close();
                }
            }
        });
    }

    [Fact]
    public void FrametimeSparkline_AlignsCleanly_InBothOrientations()
    {
        RunOnSta(() =>
        {
            var frameSource = new FakeFrameTelemetrySource
            {
                CurrentSnapshot = new FrameTelemetrySnapshot
                {
                    AverageFps = 60,
                    MaxFps = 90,
                    OnePercentLowFps = 50,
                    PointOnePercentLowFps = 40,
                    AverageFrameTimeMs = 16.6,
                    RecentFrameTimesMs = new List<double> { 10.0, 25.0, 50.0 },
                    HasData = true
                }
            };

            foreach (OverlayLayoutOrientation orientation in new[] { OverlayLayoutOrientation.Horizontal, OverlayLayoutOrientation.Vertical })
            {
                var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_p72_sparkline_" + Guid.NewGuid().ToString("N"));
                var settingsService = new SettingsService(settingsPath);
                var engine = new TelemetryEngine(new EmptyScopeFactory());
                var overlayVm = new OverlayViewModel(settingsService, engine, frameSource);
                overlayVm.LayoutOrientation = orientation;
                overlayVm.ShowFrametimeSparkline = true;
                var window = new OverlayWindow(overlayVm, settingsService);
                try
                {
                    window.Show();
                    PumpDispatcher(window);

                    var polyline = FindVisualChild<Polyline>(window);
                    Assert.NotNull(polyline);
                    var border = VisualTreeHelper.GetParent(polyline!) as Border;
                    Assert.NotNull(border);
                    // The sparkline polyline keeps its fixed 64x18 viewport (no stretching/clipping).
                    Assert.Equal(18.0, polyline!.ActualHeight, 1);
                    Assert.InRange(polyline.ActualWidth, 63.0, 65.0);
                    // The sparkline border stays within the overlay window bounds.
                    Assert.True(border!.ActualWidth <= window.ActualWidth + 0.01,
                        $"border width {border.ActualWidth} exceeds window width {window.ActualWidth}");
                    Assert.True(border.ActualHeight <= window.ActualHeight + 0.01,
                        $"border height {border.ActualHeight} exceeds window height {window.ActualHeight}");
                }
                finally
                {
                    window.Close();
                }
            }
        });
    }

    private static bool IsVisualDescendantOf(DependencyObject ancestor, DependencyObject candidate)
    {
        DependencyObject? current = candidate;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    [Fact]
    public void MainWindow_LayoutOrientationDropdown_LivesInMasterAppearance_PopulatesOptions_AndPropagatesSelection()
    {
        RunOnSta(() =>
        {
            var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_kes7_dropdown_" + Guid.NewGuid().ToString("N"));
            var settingsService = new SettingsService(settingsPath);
            var engine = new TelemetryEngine(new EmptyScopeFactory());
            var overlayVm = new OverlayViewModel(settingsService, engine, null);
            var overlayWindow = new OverlayWindow(overlayVm, settingsService);
            var startup = new StartupService("kestrel.exe");
            var mainVm = new MainViewModel(settingsService, overlayWindow, startup, Array.Empty<IMetricProvider>(), null, overlayVm);
            var mainWindow = new MainWindow(mainVm, settingsService);
            mainWindow.Resources.MergedDictionaries.Add(new ThemesDictionary
            {
                Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark
            });
            mainWindow.Resources.MergedDictionaries.Add(new ControlsDictionary());

            try
            {
                overlayWindow.Show();
                mainWindow.Show();
                PumpDispatcher(overlayWindow);
                PumpDispatcher(mainWindow);

                var masterExpander = FindVisualChild<Expander>(
                    mainWindow,
                    e => string.Equals(e.Header as string, "Master Appearance", StringComparison.Ordinal));
                Assert.NotNull(masterExpander);
                Assert.False(masterExpander!.IsExpanded);

                // Nothing labelled "Overlay Layout" or bound to LayoutOrientations may live outside Master Appearance.
                var labelsBeforeExpand = FindVisualChildren<TextBlock>(mainWindow)
                    .Where(tb => tb.Text.Contains("Overlay Layout", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Assert.All(labelsBeforeExpand, tb => Assert.True(IsVisualDescendantOf(masterExpander, tb)));

                var combosBeforeExpand = FindVisualChildren<ComboBox>(mainWindow)
                    .Where(cb => string.Equals(
                        BindingOperations.GetBinding(cb, ItemsControl.ItemsSourceProperty)?.Path.Path,
                        nameof(MainViewModel.LayoutOrientations),
                        StringComparison.Ordinal))
                    .ToList();
                Assert.All(combosBeforeExpand, cb => Assert.True(IsVisualDescendantOf(masterExpander, cb)));

                // Expand Master Appearance and verify the dropdown is populated and wired up.
                masterExpander.IsExpanded = true;
                PumpDispatcher(mainWindow);

                var labels = FindVisualChildren<TextBlock>(mainWindow)
                    .Where(tb => tb.Text.Contains("Overlay Layout", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var label = Assert.Single(labels);
                Assert.True(IsVisualDescendantOf(masterExpander, label));

                var combos = FindVisualChildren<ComboBox>(mainWindow)
                    .Where(cb => string.Equals(
                        BindingOperations.GetBinding(cb, ItemsControl.ItemsSourceProperty)?.Path.Path,
                        nameof(MainViewModel.LayoutOrientations),
                        StringComparison.Ordinal))
                    .ToList();
                var combo = Assert.Single(combos);
                Assert.True(IsVisualDescendantOf(masterExpander, combo));

                Assert.Equal(2, combo.Items.Count);
                Assert.Contains(OverlayLayoutOrientation.Horizontal, combo.Items.Cast<object>());
                Assert.Contains(OverlayLayoutOrientation.Vertical, combo.Items.Cast<object>());
                Assert.Equal(OverlayLayoutOrientation.Horizontal, combo.SelectedItem);

                // Select Vertical via the ComboBox and confirm live propagation + persistence.
                combo.SelectedItem = OverlayLayoutOrientation.Vertical;
                PumpDispatcher(mainWindow);
                PumpDispatcher(overlayWindow);

                Assert.Equal(OverlayLayoutOrientation.Vertical, mainVm.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Vertical, settingsService.Settings.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Vertical, new SettingsService(settingsPath).Settings.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Vertical, overlayVm.LayoutOrientation);
                Assert.Equal(Orientation.Vertical, overlayVm.PanelOrientation);
                Assert.All(overlayVm.Sections, section =>
                {
                    Assert.Equal(OverlayLayoutOrientation.Vertical, section.LayoutOrientation);
                    Assert.Equal(Orientation.Vertical, section.PanelOrientation);
                });

                var rootPanelVertical = FindVisualChild<StackPanel>(overlayWindow, sp => sp.Name == "RootItemsPanel");
                Assert.NotNull(rootPanelVertical);
                Assert.Equal(Orientation.Vertical, rootPanelVertical!.Orientation);

                var sectionPanelsVertical = FindVisualChildren<StackPanel>(rootPanelVertical)
                    .Where(sp => sp.Name == "SectionContainerPanel")
                    .ToList();
                Assert.NotEmpty(sectionPanelsVertical);
                Assert.All(sectionPanelsVertical, sp => Assert.Equal(Orientation.Vertical, sp.Orientation));

                var metricsPanelsVertical = FindVisualChildren<StackPanel>(rootPanelVertical)
                    .Where(sp => sp.Name == "SectionMetricsPanel")
                    .ToList();
                Assert.NotEmpty(metricsPanelsVertical);
                Assert.All(metricsPanelsVertical, sp => Assert.Equal(Orientation.Vertical, sp.Orientation));

                // Switch back to Horizontal and confirm everything restores.
                combo.SelectedItem = OverlayLayoutOrientation.Horizontal;
                PumpDispatcher(mainWindow);
                PumpDispatcher(overlayWindow);

                Assert.Equal(OverlayLayoutOrientation.Horizontal, mainVm.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Horizontal, settingsService.Settings.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Horizontal, new SettingsService(settingsPath).Settings.LayoutOrientation);
                Assert.Equal(OverlayLayoutOrientation.Horizontal, overlayVm.LayoutOrientation);
                Assert.Equal(Orientation.Horizontal, overlayVm.PanelOrientation);
                Assert.All(overlayVm.Sections, section =>
                {
                    Assert.Equal(OverlayLayoutOrientation.Horizontal, section.LayoutOrientation);
                    Assert.Equal(Orientation.Horizontal, section.PanelOrientation);
                });

                var rootPanelHorizontal = FindVisualChild<StackPanel>(overlayWindow, sp => sp.Name == "RootItemsPanel");
                Assert.NotNull(rootPanelHorizontal);
                Assert.Equal(Orientation.Horizontal, rootPanelHorizontal!.Orientation);

                var sectionPanelsHorizontal = FindVisualChildren<StackPanel>(rootPanelHorizontal)
                    .Where(sp => sp.Name == "SectionContainerPanel")
                    .ToList();
                Assert.NotEmpty(sectionPanelsHorizontal);
                Assert.All(sectionPanelsHorizontal, sp => Assert.Equal(Orientation.Horizontal, sp.Orientation));

                var metricsPanelsHorizontal = FindVisualChildren<StackPanel>(rootPanelHorizontal)
                    .Where(sp => sp.Name == "SectionMetricsPanel")
                    .ToList();
                Assert.NotEmpty(metricsPanelsHorizontal);
                Assert.All(metricsPanelsHorizontal, sp => Assert.Equal(Orientation.Horizontal, sp.Orientation));
            }
            finally
            {
                mainWindow.AllowForceClose = true;
                if (mainWindow.IsVisible)
                {
                    mainWindow.Close();
                }

                overlayWindow.Close();
                if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
                }
            }
        });
    }

    [Fact]
    public void VerticalLayout_MultipleSections_UnlockBorderMatchesOverlay_AndPillsKeepMarginTwo()
    {
        RunOnSta(() =>
        {
            var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_p72_unlockborder_" + Guid.NewGuid().ToString("N"));
            var settingsService = new SettingsService(settingsPath);
            var engine = new TelemetryEngine(new EmptyScopeFactory());
            var overlayVm = new OverlayViewModel(settingsService, engine, null);
            // Enable several metrics so multiple pills are visible in vertical mode.
            settingsService.UpdateProperties(s =>
            {
                var fps = s.Sections[MetricSectionId.Fps];
                fps.Metrics[MetricIds.FpsMax].IsEnabled = true;
                fps.Metrics[MetricIds.FpsLow1].IsEnabled = true;
                s.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled = true;
            });
            overlayVm.LayoutOrientation = OverlayLayoutOrientation.Vertical;
            var window = new OverlayWindow(overlayVm, settingsService);
            try
            {
                window.Show();
                PumpDispatcher(window);

                var unlockBorder = FindVisualChild<Border>(window, b => b.Name == "UnlockBorder");
                Assert.NotNull(unlockBorder);

                // Lock mode: border hidden; unlock: visible and sized to the overlay.
                Assert.Equal(Visibility.Hidden, unlockBorder!.Visibility);
                overlayVm.IsPositionUnlocked = true;
                PumpDispatcher(window);
                Assert.Equal(Visibility.Visible, unlockBorder.Visibility);
                Assert.InRange(unlockBorder.ActualWidth, window.ActualWidth - 1.0, window.ActualWidth + 1.0);
                Assert.InRange(unlockBorder.ActualHeight, window.ActualHeight - 1.0, window.ActualHeight + 1.0);

                // Metric pills keep Margin="2".
                var pill = FindVisualChildren<Border>(window).FirstOrDefault(b => b.DataContext is OverlayMetricItemViewModel);
                Assert.NotNull(pill);
                Assert.Equal(new Thickness(2), pill!.Margin);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
