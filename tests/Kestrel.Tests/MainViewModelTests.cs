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
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Kestrel.Views.Controls;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Markup;
using Xunit;

public sealed class MainViewModelTests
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

    // ---------- Harness ----------

    private sealed class MainViewModelTestHarness : IDisposable
    {
        public required SettingsService SettingsService { get; init; }
        public required OverlayViewModel OverlayViewModel { get; init; }
        public required MainViewModel ViewModel { get; init; }
        public List<StubMetricProvider> Providers { get; init; }

        public void Dispose()
        {
            try { File.Delete(SettingsPath); } catch { }
        }

        public string SettingsPath { get; init; }
    }

    private static MainViewModelTestHarness BuildHarness(
        Action<AppSettings>? prepareSettings = null,
        params StubMetricProvider[] providers)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_mainvmtests_" + Guid.NewGuid().ToString("N"));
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

        var providerList = providers.ToList();
        var viewModel = new MainViewModel(settingsService, overlayWindow, startup, providerList, frameSource);

        return new MainViewModelTestHarness
        {
            SettingsPath = settingsPath,
            SettingsService = settingsService,
            OverlayViewModel = overlayViewModel,
            ViewModel = viewModel,
            Providers = providerList.Cast<StubMetricProvider>().ToList()
        };
    }

    private static SectionSettingsItemViewModel GetSection(MainViewModel vm, MetricSectionId sectionId) =>
        vm.Sections.First(s => s.SectionId == sectionId);

    private static MetricSettingsItemViewModel GetMetric(SectionSettingsItemViewModel section, string metricId) =>
        section.Metrics.First(m => m.MetricId == metricId);

    // ---------- Tests ----------

    [Fact]
    public void MasterToggle_DisablesSectionAndMetricStyleEditability()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            var vm = h.ViewModel;
            var fps = GetSection(vm, MetricSectionId.Fps);
            var avg = GetMetric(fps, MetricIds.FpsAvg);

            // Default: master control is on, so no section or metric style editability.
            Assert.True(vm.ControlAllSectionsTogether);
            Assert.False(fps.IsSectionStyleActive);
            Assert.False(avg.IsMetricStyleEditable);

            // Turn the master control off: the section style becomes active.
            vm.ControlAllSectionsTogether = false;
            Assert.True(fps.IsSectionStyleActive);
            Assert.False(avg.IsMetricStyleEditable);

            // Turn the section override off: the metric style becomes editable.
            fps.ControlSectionTogether = false;
            Assert.False(fps.IsSectionStyleActive);
            Assert.True(avg.IsMetricStyleEditable);
        });
    }

    [Fact]
    public void SectionToggle_DisablesChildMetricStyleEditability()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            var vm = h.ViewModel;
            var fps = GetSection(vm, MetricSectionId.Fps);

            vm.ControlAllSectionsTogether = false;
            Assert.True(fps.IsSectionStyleActive);

            var avg = GetMetric(fps, MetricIds.FpsAvg);
            Assert.False(avg.IsMetricStyleEditable);

            fps.ControlSectionTogether = false;
            Assert.False(fps.IsSectionStyleActive);
            Assert.True(avg.IsMetricStyleEditable);
        });
    }

    [Fact]
    public void TogglingMetric_UpdatesAppSettingsAndProviderIsEnabled()
    {
        RunOnSta(() =>
        {
            var provider = new StubMetricProvider(MetricIds.FpsAvg) { IsEnabled = true };
            using var h = BuildHarness(providers: provider);
            var vm = h.ViewModel;
            var fps = GetSection(vm, MetricSectionId.Fps);
            var avg = GetMetric(fps, MetricIds.FpsAvg);

            Assert.True(avg.IsEnabled);
            Assert.True(provider.IsEnabled);

            avg.IsEnabled = false;
            Assert.False(avg.IsEnabled);
            Assert.False(provider.IsEnabled);
            Assert.False(h.SettingsService.Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);

            avg.IsEnabled = true;
            Assert.True(avg.IsEnabled);
            Assert.True(provider.IsEnabled);
            Assert.True(h.SettingsService.Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsAvg].IsEnabled);
        });
    }

    [Fact]
    public void TogglingMetric_UpdatesOverlayVisibilityAndPersistsWithoutReplacingSections()
    {
        RunOnSta(() =>
        {
            var cpuProvider = new StubMetricProvider(MetricIds.CpuLoad) { IsEnabled = false };
            using var h = BuildHarness(providers: cpuProvider);
            var sectionsBefore = h.ViewModel.Sections;
            var cpuSectionVm = GetSection(h.ViewModel, MetricSectionId.Cpu);
            var cpuMetricVm = GetMetric(cpuSectionVm, MetricIds.CpuLoad);

            var overlayCpuSection = h.OverlayViewModel.Sections.First(s => s.SectionId == MetricSectionId.Cpu);
            var overlayCpuMetric = overlayCpuSection.Metrics.First(m => m.MetricId == MetricIds.CpuLoad);

            Assert.False(overlayCpuMetric.IsVisible);
            Assert.False(overlayCpuSection.IsVisible);

            // Check metric on: overlay shows it immediately without waiting for a poll tick.
            cpuMetricVm.IsEnabled = true;
            Assert.True(overlayCpuMetric.IsVisible);
            Assert.True(overlayCpuSection.IsVisible);
            Assert.True(cpuProvider.IsEnabled);
            Assert.Same(sectionsBefore, h.ViewModel.Sections);
            Assert.True(new SettingsService(h.SettingsPath).Settings.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled);

            // Uncheck metric: overlay hides the metric and collapses the section immediately.
            cpuMetricVm.IsEnabled = false;
            Assert.False(overlayCpuMetric.IsVisible);
            Assert.False(overlayCpuSection.IsVisible);
            Assert.False(cpuProvider.IsEnabled);
            Assert.Same(sectionsBefore, h.ViewModel.Sections);
            Assert.False(new SettingsService(h.SettingsPath).Settings.Sections[MetricSectionId.Cpu].Metrics[MetricIds.CpuLoad].IsEnabled);
        });
    }

    [Fact]
    public void MainWindow_XAML_InstantiatesCleanly()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            var window = new MainWindow(h.ViewModel, h.SettingsService);
            try
            {
                Assert.NotNull(window);
                Assert.Same(h.ViewModel, window.DataContext);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void MainWindow_DisplaysTransparentMultiResAppIconInWindowAndTitleBar()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            var window = new MainWindow(h.ViewModel, h.SettingsService);
            window.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark });
            window.Resources.MergedDictionaries.Add(new ControlsDictionary());
            try
            {
                window.Show();
                PumpDispatcher(window);

                var windowIcon = Assert.IsAssignableFrom<BitmapFrame>(window.Icon);
                var decoder = Assert.IsType<IconBitmapDecoder>(windowIcon.Decoder);
                int[] frameSizes = decoder.Frames
                    .Select(frame => frame.PixelWidth)
                    .OrderBy(size => size)
                    .ToArray();
                Assert.Equal(new[] { 16, 24, 32, 48, 64, 256 }, frameSizes);

                var largestFrame = decoder.Frames.First(frame => frame.PixelWidth == 256);
                var pixels = new byte[4];
                largestFrame.CopyPixels(new Int32Rect(0, 0, 1, 1), pixels, 4, 0);
                Assert.Equal(0, pixels[3]);

                var titleBar = FindVisualChildren<Wpf.Ui.Controls.TitleBar>(window).Single();
                var titleBarIcon = Assert.IsType<Wpf.Ui.Controls.ImageIcon>(titleBar.Icon);
                var titleBarSource = Assert.IsAssignableFrom<BitmapSource>(titleBarIcon.Source);
                Assert.True(titleBarSource.PixelWidth >= 32 && titleBarSource.PixelHeight >= 32);
            }
            finally
            {
                window.Close();
            }
        });
    }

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

    private sealed class CapturingTraceListener : TraceListener
    {
        public List<string> Messages { get; } = new();

        public override void Write(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Messages.Add(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Messages.Add(message);
            }
        }
    }

    private static bool IsVisualDescendantOf(DependencyObject ancestor, DependencyObject node)
    {
        DependencyObject? current = node;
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
    public void MainWindow_MetricsTabs_RenderMetricRowsWithoutNestedExpanders()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            var window = new MainWindow(h.ViewModel, h.SettingsService);
            window.Resources.MergedDictionaries.Add(new ThemesDictionary
            {
                Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark
            });
            window.Resources.MergedDictionaries.Add(new ControlsDictionary());

            try
            {
                window.Show();
                PumpDispatcher(window);

                // Stacked Expanders are completely replaced by the tabbed layout.
                Assert.Empty(FindVisualChildren<Expander>(window));

                var mainTabs = window.FindName("SettingsTabControl") as TabControl;
                Assert.NotNull(mainTabs);
                var metricsTab = mainTabs!.Items.OfType<TabItem>()
                    .Single(t => string.Equals(t.Header as string, "Metrics", StringComparison.Ordinal));
                mainTabs.SelectedItem = metricsTab;
                PumpDispatcher(window);

                var expectedTitles = new[] { "FPS", "CPU", "GPU", "Memory (VRAM + RAM)" };
                Assert.Equal(expectedTitles, h.ViewModel.Sections.Select(s => s.Title));

                var sectionsTabControl = window.FindName("SectionsTabControl") as TabControl;
                Assert.NotNull(sectionsTabControl);
                Assert.Equal(expectedTitles.Length, sectionsTabControl!.Items.Count);

                for (int i = 0; i < h.ViewModel.Sections.Count; i++)
                {
                    var section = h.ViewModel.Sections[i];
                    sectionsTabControl.SelectedIndex = i;
                    PumpDispatcher(window);

                    var selectedSectionTab = Assert.IsType<TabItem>(sectionsTabControl.SelectedItem);
                    Assert.Same(section, selectedSectionTab.DataContext);
                    Assert.Equal(section.Title, selectedSectionTab.Header as string);
                    Assert.Empty(FindVisualChildren<Expander>(window));

                    // Section-level controls remain intact.
                    Assert.Contains(
                        FindVisualChildren<CheckBox>(sectionsTabControl),
                        cb => string.Equals(cb.Content as string, "Control Entire Section Together", StringComparison.Ordinal));
                    Assert.Contains(
                        FindVisualChildren<StyleAppearanceEditor>(sectionsTabControl),
                        editor => ReferenceEquals(editor.DataContext, section.SectionStyleEditor));

                    var cpuTempCheck = FindVisualChildren<CheckBox>(sectionsTabControl)
                        .FirstOrDefault(cb => string.Equals(cb.Content as string, "Enable CPU Temperature Sensor (Experimental)", StringComparison.Ordinal));
                    Assert.NotNull(cpuTempCheck);
                    var cpuTempContainer = VisualTreeHelper.GetParent(cpuTempCheck!) as UIElement;
                    Assert.NotNull(cpuTempContainer);
                    Assert.Equal(
                        section.IsCpuSection ? Visibility.Visible : Visibility.Collapsed,
                        cpuTempContainer!.Visibility);

                    var metricsItemsControl = Assert.Single(
                        FindVisualChildren<ItemsControl>(sectionsTabControl),
                        ic => ReferenceEquals(ic.ItemsSource, section.Metrics));

                    foreach (var metric in section.Metrics)
                    {
                        var container = metricsItemsControl.ItemContainerGenerator.ContainerFromItem(metric) as DependencyObject;
                        Assert.NotNull(container);
                        Assert.IsNotType<Expander>(container);
                        Assert.Empty(FindVisualChildren<Expander>(container!));

                        var rowCheckBoxes = FindVisualChildren<CheckBox>(container!).ToList();
                        Assert.Equal(2, rowCheckBoxes.Count);
                        Assert.Single(rowCheckBoxes, cb => string.Equals(cb.Content as string, metric.DisplayName, StringComparison.Ordinal));
                        Assert.Single(rowCheckBoxes, cb => string.Equals(cb.Content as string, "Show Label", StringComparison.Ordinal));
                    }
                }
            }
            finally
            {
                window.AllowForceClose = true;
                if (window.IsVisible)
                {
                    window.Close();
                }

                h.ViewModel.Dispose();
            }
        });
    }

    [Theory]
    [InlineData(Wpf.Ui.Appearance.ApplicationTheme.Light)]
    [InlineData(Wpf.Ui.Appearance.ApplicationTheme.Dark)]
    public void MainWindow_TabControl_HasExpectedTabsAndZeroBindingErrors(Wpf.Ui.Appearance.ApplicationTheme theme)
    {
        RunOnSta(() =>
        {
            var bindingListener = new CapturingTraceListener();
            var bindingSource = PresentationTraceSources.DataBindingSource;
            var previousLevel = bindingSource.Switch.Level;
            bindingSource.Switch.Level = SourceLevels.Error;
            bindingSource.Listeners.Add(bindingListener);

            using var h = BuildHarness();
            var window = new MainWindow(h.ViewModel, h.SettingsService);
            window.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = theme });
            window.Resources.MergedDictionaries.Add(new ControlsDictionary());
            string colorsUri = theme == Wpf.Ui.Appearance.ApplicationTheme.Light
                ? "pack://application:,,,/Kestrel;component/Themes/Colors.Light.xaml"
                : "pack://application:,,,/Kestrel;component/Themes/Colors.Dark.xaml";
            window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(colorsUri, UriKind.Absolute) });

            try
            {
                window.Show();
                PumpDispatcher(window);

                // Every dynamic resource brush referenced by MainWindow resolves cleanly in both themes.
                string[] resourceKeys =
                [
                    "KestrelBgCanvasBrush",
                    "KestrelBgSurfaceBrush",
                    "KestrelBgElevatedBrush",
                    "KestrelBorderSubtleBrush",
                    "KestrelTextPrimaryBrush",
                    "KestrelTextSecondaryBrush",
                    "KestrelAccentPrimaryBrush",
                    "KestrelAccentHoverBrush",
                    "KestrelOnAccentBrush",
                    "KestrelAccentCyanBrush",
                    "KestrelStatusVioletBrush",
                    "KestrelStatusAmberBrush",
                    "CardBackgroundFillColorDefaultBrush",
                    "ControlStrokeColorDefaultBrush",
                    "TextFillColorPrimaryBrush",
                    "TextFillColorSecondaryBrush",
                    "AccentTextFillColorPrimaryBrush",
                    "SystemFillColorCriticalBrush"
                ];
                foreach (string key in resourceKeys)
                {
                    Assert.IsAssignableFrom<Brush>(window.TryFindResource(key));
                }

                // Verify neutral surfaces and semantic accents match the revised DESIGN.md.
                bool isLight = theme == Wpf.Ui.Appearance.ApplicationTheme.Light;
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#F7F7F8" : "#111214")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelBgCanvasBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#FFFFFF" : "#18191C")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelBgSurfaceBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#ECEEF0" : "#222428")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelBgElevatedBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#D8DCE0" : "#2D3035")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelBorderSubtleBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#181A1D" : "#EBECEF")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelTextPrimaryBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#596068" : "#969BA3")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelTextSecondaryBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#0E7C7A" : "#3BB3B0")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelAccentCyanBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#554DA6" : "#7E78C9")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelStatusVioletBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#9C6214" : "#D99A4E")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelStatusAmberBrush")).Color);

                // Verify WPF-UI system accent and primary/hover overrides match DESIGN.md.
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelAccentPrimaryBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#175294" : "#63A3E5")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelAccentHoverBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    (Color)window.TryFindResource("SystemAccentColor"));
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("SystemAccentColorBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("SystemAccentColorPrimaryBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("SystemAccentColorSecondaryBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#0E7C7A" : "#3BB3B0")!,
                    ((SolidColorBrush)window.TryFindResource("SystemAccentColorTertiaryBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("AccentFillColorDefaultBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#175294" : "#63A3E5")!,
                    ((SolidColorBrush)window.TryFindResource("AccentButtonBackgroundPointerOver")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#FFFFFF" : "#0B1118")!,
                    ((SolidColorBrush)window.TryFindResource("TextOnAccentFillColorPrimaryBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("BadgeBackground")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    (Color)window.TryFindResource("SystemFillColorAttention"));
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("InfoBadgeAttentionSeverityBackgroundBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("InfoBarInformationalSeverityIconBackground")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#175294" : "#63A3E5")!,
                    (Color)window.TryFindResource("AccentFillColorTertiary"));
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#FFFFFF" : "#0B1118")!,
                    (Color)window.TryFindResource("TextOnAccentFillColorSelectedText"));
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#FFFFFF" : "#0B1118")!,
                    ((SolidColorBrush)window.TryFindResource("RadioButtonCheckGlyphFill")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#175294" : "#63A3E5")!,
                    ((SolidColorBrush)window.TryFindResource("RadioButtonOuterEllipseCheckedStrokePointerOver")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#FFFFFF" : "#222428")!,
                    ((SolidColorBrush)window.TryFindResource("SliderOuterThumbBackground")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#D8DCE0" : "#2D3035")!,
                    ((SolidColorBrush)window.TryFindResource("SliderTrackFill")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#D8DCE0" : "#2D3035")!,
                    ((SolidColorBrush)window.TryFindResource("ComboBoxBackgroundPointerOver")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    (Color)window.TryFindResource(SystemColors.HighlightColorKey));
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#FFFFFF" : "#0B1118")!,
                    (Color)window.TryFindResource(SystemColors.HighlightTextColorKey));
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource(SystemColors.HighlightBrushKey)).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#FFFFFF" : "#0B1118")!,
                    ((SolidColorBrush)window.TryFindResource(SystemColors.HighlightTextBrushKey)).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("ToggleSwitchFillOn")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("ProgressBarForeground")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("NavigationViewSelectionIndicatorForeground")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("HyperlinkButtonForeground")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("TextControlFocusedBorderBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#1D64B2" : "#4A90D9")!,
                    ((SolidColorBrush)window.TryFindResource("ComboBoxBorderBrushFocused")).Color);

                // Verify live Dark <-> Light dictionary swap updates both surfaces and accents.
                var themesDict = window.Resources.MergedDictionaries.OfType<ThemesDictionary>().Single();
                var alternateTheme = isLight
                    ? Wpf.Ui.Appearance.ApplicationTheme.Dark
                    : Wpf.Ui.Appearance.ApplicationTheme.Light;
                string alternateColorsUri = alternateTheme == Wpf.Ui.Appearance.ApplicationTheme.Light
                    ? "pack://application:,,,/Kestrel;component/Themes/Colors.Light.xaml"
                    : "pack://application:,,,/Kestrel;component/Themes/Colors.Dark.xaml";
                themesDict.Theme = alternateTheme;
                window.Resources.MergedDictionaries.RemoveAt(window.Resources.MergedDictionaries.Count - 1);
                window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(alternateColorsUri, UriKind.Absolute) });
                PumpDispatcher(window);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#111214" : "#F7F7F8")!,
                    ((SolidColorBrush)window.TryFindResource("KestrelBgCanvasBrush")).Color);
                Assert.Equal(
                    (Color)ColorConverter.ConvertFromString(isLight ? "#4A90D9" : "#1D64B2")!,
                    ((SolidColorBrush)window.TryFindResource("SystemAccentColorBrush")).Color);

                // Restore original theme dictionary before continuing tab assertions.
                themesDict.Theme = theme;
                window.Resources.MergedDictionaries.RemoveAt(window.Resources.MergedDictionaries.Count - 1);
                window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(colorsUri, UriKind.Absolute) });
                PumpDispatcher(window);

                var mainTabs = window.FindName("SettingsTabControl") as TabControl;
                Assert.NotNull(mainTabs);
                Assert.Equal(
                    new[] { "General", "Appearance", "Metrics", "Presets", "Hotkeys & OLED" },
                    mainTabs!.Items.OfType<TabItem>().Select(t => t.Header as string));

                // Tab divider border must have square corners so the horizontal line does not curve on the right.
                var mainTabBorder = Assert.IsType<Border>(mainTabs.Template.FindName("Border", mainTabs));
                Assert.Equal(new CornerRadius(0), mainTabBorder.CornerRadius);
                Assert.Equal(new Thickness(0, 1, 0, 0), mainTabBorder.BorderThickness);

                // Feedback trigger remains outside the TabControl (accessible on every tab).
                var feedbackTrigger = window.FindName("FeedbackTriggerText") as TextBlock;
                Assert.NotNull(feedbackTrigger);
                Assert.False(IsVisualDescendantOf(mainTabs, feedbackTrigger!));

                // Visit every tab (and every Metrics sub-tab) to exercise all bindings.
                for (int i = 0; i < mainTabs.Items.Count; i++)
                {
                    mainTabs.SelectedIndex = i;
                    PumpDispatcher(window);

                    if (string.Equals(((TabItem)mainTabs.Items[i]).Header as string, "Appearance", StringComparison.Ordinal))
                    {
                        foreach (var scrollViewer in FindVisualChildren<ScrollViewer>(mainTabs).Where(sv => sv.Name != "PART_ContentHost"))
                        {
                            var contentPanel = Assert.IsType<StackPanel>(scrollViewer.Content);
                            Assert.True(contentPanel.Margin.Right >= 16);
                        }

                        var sparklineCheck = FindVisualChildren<CheckBox>(mainTabs)
                            .Single(cb => string.Equals(cb.Content as string, "Show Frametime Sparkline", StringComparison.Ordinal));
                        Assert.False(sparklineCheck.IsChecked);
                        sparklineCheck.IsChecked = true;
                        PumpDispatcher(window);
                        Assert.True(h.ViewModel.ShowFrametimeSparkline);
                        Assert.True(h.SettingsService.Settings.ShowFrametimeSparkline);
                    }
                    else if (string.Equals(((TabItem)mainTabs.Items[i]).Header as string, "Metrics", StringComparison.Ordinal))
                    {
                        var sectionsTabControl = window.FindName("SectionsTabControl") as TabControl;
                        Assert.NotNull(sectionsTabControl);
                        var sectionsTabBorder = Assert.IsType<Border>(sectionsTabControl!.Template.FindName("Border", sectionsTabControl));
                        Assert.Equal(new CornerRadius(0), sectionsTabBorder.CornerRadius);
                        for (int s = 0; s < sectionsTabControl!.Items.Count; s++)
                        {
                            sectionsTabControl.SelectedIndex = s;
                            PumpDispatcher(window);
                            foreach (var scrollViewer in FindVisualChildren<ScrollViewer>(sectionsTabControl).Where(sv => sv.Name != "PART_ContentHost"))
                            {
                                var contentPanel = Assert.IsType<StackPanel>(scrollViewer.Content);
                                Assert.True(contentPanel.Margin.Right >= 16);
                            }
                        }
                    }
                    else
                    {
                        foreach (var scrollViewer in FindVisualChildren<ScrollViewer>(mainTabs).Where(sv => sv.Name != "PART_ContentHost"))
                        {
                            var contentPanel = Assert.IsType<StackPanel>(scrollViewer.Content);
                            Assert.True(contentPanel.Margin.Right >= 16);
                        }

                        if (string.Equals(((TabItem)mainTabs.Items[i]).Header as string, "Presets", StringComparison.Ordinal))
                        {
                            h.ViewModel.StatusMessage = "Import failed: invalid JSON.";
                            PumpDispatcher(window);
                            var statusBlock = FindVisualChildren<TextBlock>(mainTabs)
                                .Single(tb => string.Equals(
                                    BindingOperations.GetBinding(tb, TextBlock.TextProperty)?.Path.Path,
                                    nameof(MainViewModel.StatusMessage),
                                    StringComparison.Ordinal));
                            Assert.Equal("Import failed: invalid JSON.", statusBlock.Text);
                            Assert.Equal(Visibility.Visible, statusBlock.Visibility);
                        }
                    }
                }

                Assert.Empty(bindingListener.Messages);
            }
            finally
            {
                bindingSource.Listeners.Remove(bindingListener);
                bindingSource.Switch.Level = previousLevel;

                window.AllowForceClose = true;
                if (window.IsVisible)
                {
                    window.Close();
                }

                h.ViewModel.Dispose();
            }
        });
    }

    [Fact]
    public void MainWindow_TogglingMetricAndCpuTemp_PreservesSelectedTabsAndSectionsInstance()
    {
        RunOnSta(() =>
        {
            var cpuProvider = new StubMetricProvider(MetricIds.CpuLoad) { IsEnabled = false };
            using var h = BuildHarness(providers: cpuProvider);
            var window = new MainWindow(h.ViewModel, h.SettingsService);
            window.Resources.MergedDictionaries.Add(new ThemesDictionary
            {
                Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark
            });
            window.Resources.MergedDictionaries.Add(new ControlsDictionary());

            try
            {
                window.Show();
                PumpDispatcher(window);

                var mainTabs = window.FindName("SettingsTabControl") as TabControl;
                Assert.NotNull(mainTabs);
                mainTabs!.SelectedIndex = 2; // Metrics
                PumpDispatcher(window);

                var sectionsTabControl = window.FindName("SectionsTabControl") as TabControl;
                Assert.NotNull(sectionsTabControl);
                var sectionsBefore = h.ViewModel.Sections;
                var cpuSection = GetSection(h.ViewModel, MetricSectionId.Cpu);
                var cpuIndex = h.ViewModel.Sections.IndexOf(cpuSection);
                Assert.Equal(1, cpuIndex);

                sectionsTabControl!.SelectedIndex = cpuIndex;
                PumpDispatcher(window);

                var cpuLoadMetric = GetMetric(cpuSection, MetricIds.CpuLoad);
                var overlayCpuSection = h.OverlayViewModel.Sections.First(s => s.SectionId == MetricSectionId.Cpu);
                var overlayCpuLoad = overlayCpuSection.Metrics.First(m => m.MetricId == MetricIds.CpuLoad);

                var cpuLoadCheck = FindVisualChildren<CheckBox>(sectionsTabControl)
                    .Single(cb => string.Equals(cb.Content as string, cpuLoadMetric.DisplayName, StringComparison.Ordinal));
                var cpuLoadContainer = VisualTreeHelper.GetParent(cpuLoadCheck);
                var showLabelCheck = FindVisualChildren<CheckBox>(cpuLoadContainer!)
                    .Single(cb => string.Equals(cb.Content as string, "Show Label", StringComparison.Ordinal));
                var cpuTempCheck = FindVisualChildren<CheckBox>(sectionsTabControl)
                    .Single(cb => string.Equals(cb.Content as string, "Enable CPU Temperature Sensor (Experimental)", StringComparison.Ordinal));

                int settingsChangedCount = 0;
                h.SettingsService.SettingsChanged += (_, _) => settingsChangedCount++;

                // Toggle metric enabled, Show Label, and CPU temperature opt-in.
                cpuLoadCheck.IsChecked = true;
                showLabelCheck.IsChecked = false;
                cpuTempCheck.IsChecked = true;
                PumpDispatcher(window);

                Assert.Equal(3, settingsChangedCount);
                Assert.True(cpuLoadMetric.IsEnabled);
                Assert.True(cpuProvider.IsEnabled);
                Assert.True(overlayCpuLoad.IsVisible);
                Assert.False(cpuLoadMetric.ShowLabel);
                Assert.True(h.SettingsService.Settings.EnableCpuTemperatureSensor);

                // Active top-level tab, nested section tab, and Sections collection are unchanged.
                Assert.Equal(2, mainTabs.SelectedIndex);
                Assert.Equal(cpuIndex, sectionsTabControl.SelectedIndex);
                Assert.Same(cpuSection, Assert.IsType<TabItem>(sectionsTabControl.SelectedItem).DataContext);
                Assert.Same(sectionsBefore, h.ViewModel.Sections);
            }
            finally
            {
                window.AllowForceClose = true;
                if (window.IsVisible)
                {
                    window.Close();
                }

                h.ViewModel.Dispose();
            }
        });
    }

    [Fact]
    public void MetricSettingsItemViewModel_ShowLabelToggle_PersistsToSettings()
    {
        RunOnSta(() =>
        {
            using var h = BuildHarness();
            var section = GetSection(h.ViewModel, MetricSectionId.Fps);
            var max = GetMetric(section, MetricIds.FpsMax);

            // Default: every metric config shows its label.
            Assert.True(max.ShowLabel);

            // Toggling ShowLabel must persist to settings and raise
            // SettingsService.SettingsChanged (overlay updates) without
            // replacing MainViewModel.Sections / section view models.
            var sectionsBefore = h.ViewModel.Sections;
            var sectionVmBefore = GetSection(h.ViewModel, MetricSectionId.Fps);
            var settingsChangedCount = 0;
            h.SettingsService.SettingsChanged += (sender, e) => settingsChangedCount++;

            // Toggle off: the setting is persisted and SettingsChanged fires,
            // but the section Expander view models are not replaced.
            max.ShowLabel = false;
            Assert.False(max.ShowLabel);
            Assert.Equal(1, settingsChangedCount);
            Assert.Same(sectionsBefore, h.ViewModel.Sections);
            Assert.Same(sectionVmBefore, GetSection(h.ViewModel, MetricSectionId.Fps));
            Assert.False(new SettingsService(h.SettingsPath).Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsMax].ShowLabel);

            // The overlay picked up the new label visibility via SettingsChanged.
            var overlayMax = h.OverlayViewModel.Sections
                .First(s => s.SectionId == MetricSectionId.Fps)
                .Metrics
                .First(m => m.MetricId == MetricIds.FpsMax);
            Assert.False(overlayMax.ShowLabel);

            // Toggle on again.
            max.ShowLabel = true;
            Assert.True(max.ShowLabel);
            Assert.True(new SettingsService(h.SettingsPath).Settings.Sections[MetricSectionId.Fps].Metrics[MetricIds.FpsMax].ShowLabel);
        });
    }
}
