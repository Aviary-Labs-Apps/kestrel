namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

    [Fact]
    public void MainWindow_SectionExpanders_RenderMetricRowsWithoutNestedExpanders()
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

                var expectedTitles = new[] { "FPS", "CPU", "GPU", "Memory (VRAM + RAM)" };
                Assert.Equal(expectedTitles, h.ViewModel.Sections.Select(s => s.Title));

                var sectionExpanders = FindVisualChildren<Expander>(window)
                    .Where(e => e.DataContext is SectionSettingsItemViewModel)
                    .ToList();
                Assert.Equal(expectedTitles.Length, sectionExpanders.Count);

                foreach (var section in h.ViewModel.Sections)
                {
                    var sectionExpander = Assert.Single(sectionExpanders, e => ReferenceEquals(e.DataContext, section));
                    Assert.Equal(section.Title, sectionExpander.Header);

                    sectionExpander.IsExpanded = true;
                    PumpDispatcher(window);

                    // No nested Expander may exist anywhere inside the section (including metric rows).
                    Assert.Empty(FindVisualChildren<Expander>(sectionExpander));

                    // Section-level controls remain intact.
                    Assert.Contains(
                        FindVisualChildren<CheckBox>(sectionExpander),
                        cb => string.Equals(cb.Content as string, "Control Entire Section Together", StringComparison.Ordinal));
                    Assert.Contains(
                        FindVisualChildren<StyleAppearanceEditor>(sectionExpander),
                        editor => ReferenceEquals(editor.DataContext, section.SectionStyleEditor));

                    var metricsItemsControl = Assert.Single(
                        FindVisualChildren<ItemsControl>(sectionExpander),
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
