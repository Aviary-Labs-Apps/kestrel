namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Kestrel.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class AutoHideTests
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

    private sealed class MutableFrameTelemetrySource : IFrameTelemetrySource
    {
        public bool HasActiveTargetFrames { get; set; }
        public string? CurrentTargetProcessName { get; set; }
        public FrameTelemetrySnapshot? CurrentSnapshot { get; set; }
        public bool HasActiveConsumer => false;
        public void RefreshSnapshot() { }
        public void ResetSessionMax() { }
        public void SetConsumerEnabled(string metricId, bool enabled) { }
        public void SetTargetProcess(int? pid, string? processName = null) { }
    }

    // ---------- Harness ----------

    private sealed class AutoHideTestHarness
    {
        public SettingsService SettingsService { get; init; } = null!;
        public TelemetryEngine Engine { get; init; } = null!;
        public OverlayViewModel ViewModel { get; init; } = null!;
        public MutableFrameTelemetrySource Source { get; init; } = null!;
    }

    private static AutoHideTestHarness BuildHarness(
        Action<AppSettings>? prepareSettings = null,
        bool autoHideWhenIdle = false,
        bool hasActiveTargetFrames = false)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_autohide_tests_" + Guid.NewGuid().ToString("N"));
        var settingsService = new SettingsService(settingsPath);
        if (prepareSettings != null)
        {
            prepareSettings(settingsService.Settings);
        }
        else if (autoHideWhenIdle)
        {
            settingsService.UpdateProperties(s => s.AutoHideWhenIdle = true);
        }

        var engine = new TelemetryEngine(new EmptyScopeFactory());
        var source = new MutableFrameTelemetrySource { HasActiveTargetFrames = hasActiveTargetFrames };
        var viewModel = new OverlayViewModel(settingsService, engine, source);
        return new AutoHideTestHarness
        {
            SettingsService = settingsService,
            Engine = engine,
            ViewModel = viewModel,
            Source = source
        };
    }

    // ---------- Exclusion matching ----------

    [Fact]
    public void ProcessExclusions_IsExcluded_MatchesCaseInsensitivelyAndWithOrWithoutExe()
    {
        var defaults = AppSettings.CreateDefaultExcludedProcesses();

        Assert.True(ProcessExclusions.IsExcluded("explorer", defaults));
        Assert.True(ProcessExclusions.IsExcluded("Explorer", defaults));
        Assert.True(ProcessExclusions.IsExcluded("explorer.exe", defaults));
        Assert.True(ProcessExclusions.IsExcluded("kestrel", defaults));
        Assert.True(ProcessExclusions.IsExcluded("chrome.exe", defaults));
        Assert.True(ProcessExclusions.IsExcluded("msedge", defaults));
        Assert.True(ProcessExclusions.IsExcluded("firefox.exe", defaults));

        Assert.False(ProcessExclusions.IsExcluded("notepad", defaults));
        Assert.False(ProcessExclusions.IsExcluded("mygame", defaults));
        Assert.False(ProcessExclusions.IsExcluded(null, defaults));

        // Custom entries, also normalized.
        Assert.True(ProcessExclusions.IsExcluded("Visual Studio Code.exe", new List<string> { "visual studio code" }));
        Assert.False(ProcessExclusions.IsExcluded("code", new List<string> { "visual studio code" }));
        // Null/empty exclusion list matches nothing.
        Assert.False(ProcessExclusions.IsExcluded("explorer", null));
        Assert.False(ProcessExclusions.IsExcluded("explorer", new List<string>()));
    }

    // ---------- AppSettings defaults ----------

    [Fact]
    public void AppSettings_AutoHideWhenIdle_ExcludedProcesses_Defaults()
    {
        var settings = AppSettings.CreateDefault();
        Assert.False(settings.AutoHideWhenIdle);
        Assert.NotNull(settings.ExcludedProcesses);
        Assert.Contains("explorer", settings.ExcludedProcesses);
        Assert.Contains("kestrel", settings.ExcludedProcesses);
        Assert.Contains("chrome", settings.ExcludedProcesses);
        Assert.Contains("msedge", settings.ExcludedProcesses);
        Assert.Contains("firefox", settings.ExcludedProcesses);

        settings.AutoHideWhenIdle = true;
        settings.ExcludedProcesses = new List<string> { "foo" };
        settings.ResetToDefaults();
        Assert.False(settings.AutoHideWhenIdle);
        Assert.Equal(AppSettings.CreateDefaultExcludedProcesses(), settings.ExcludedProcesses);
    }

    // ---------- OverlayViewModel effective visibility ----------

    [Fact]
    public void AutoHide_WhenIdleWithoutFrames_OverlayHidden()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness(autoHideWhenIdle: true, hasActiveTargetFrames: false);
            try
            {
                Assert.True(h.ViewModel.IsOverlayVisible);
                Assert.False(h.ViewModel.HasActiveTargetFrames);
                Assert.False(h.ViewModel.EffectiveOverlayVisible);

                // Frames resume in a non-excluded app: overlay shows again.
                h.Source.HasActiveTargetFrames = true;
                Assert.True(h.ViewModel.HasActiveTargetFrames);
                Assert.True(h.ViewModel.EffectiveOverlayVisible);

                // IsPositionUnlocked overrides auto-hide even without frames.
                h.Source.HasActiveTargetFrames = false;
                h.ViewModel.IsPositionUnlocked = true;
                Assert.True(h.ViewModel.EffectiveOverlayVisible);

                // Manual IsOverlayVisible == false is a sticky master override:
                // the overlay stays hidden even with active frames.
                h.ViewModel.IsPositionUnlocked = false;
                h.ViewModel.IsOverlayVisible = false;
                h.Source.HasActiveTargetFrames = true;
                Assert.False(h.ViewModel.EffectiveOverlayVisible);
            }
            finally
            {
                h.ViewModel.Dispose();
                h.Engine.Dispose();
            }
        });
    }

    [Fact]
    public void AutoHide_WhenIdleFalse_OverlayVisibleRegardlessOfFrames()
    {
        RunOnSta(() =>
        {
            var h = BuildHarness(hasActiveTargetFrames: false);
            try
            {
                Assert.False(h.ViewModel.AutoHideWhenIdle);
                Assert.True(h.ViewModel.IsOverlayVisible);
                // Without auto-hide, the manual override alone decides.
                Assert.True(h.ViewModel.EffectiveOverlayVisible);

                // Turning the manual override off hides the overlay.
                h.ViewModel.IsOverlayVisible = false;
                Assert.False(h.ViewModel.EffectiveOverlayVisible);
            }
            finally
            {
                h.ViewModel.Dispose();
                h.Engine.Dispose();
            }
        });
    }
}
