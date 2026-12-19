namespace Kestrel.Tests;

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Kestrel.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Xunit;

public sealed class DisplayResilienceTests
{
    // ---------- STA thread helper ----------

    /// <summary>
    /// Runs <paramref name="body"/> on an STA thread (required to instantiate
    /// WPF windows) and rethrows any exception on the test thread.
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
        public string? CurrentTargetProcessName { get; set; }
        public void RefreshSnapshot() { }
        public void ResetSessionMax() { }
        public void SetConsumerEnabled(string metricId, bool enabled) { }
        public void SetTargetProcess(int? pid, string? processName = null) { }
    }

    // ---------- Harnesses ----------

    private sealed class OverlayWindowHarness : IDisposable
    {
        public required SettingsService SettingsService { get; init; }
        public required OverlayViewModel ViewModel { get; init; }
        public required OverlayWindow Window { get; init; }
        public string SettingsPath { get; init; }

        public void Dispose()
        {
            try { File.Delete(SettingsPath); } catch { }
        }
    }

    private static OverlayWindowHarness BuildOverlayWindowHarness(Action<AppSettings>? prepareSettings = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_displayres_" + Guid.NewGuid().ToString("N"));
        var settingsService = new SettingsService(settingsPath);
        if (prepareSettings is not null)
        {
            prepareSettings(settingsService.Settings);
        }

        var engine = new TelemetryEngine(new EmptyScopeFactory());
        var viewModel = new OverlayViewModel(settingsService, engine, null);
        var window = new OverlayWindow(viewModel, settingsService);

        return new OverlayWindowHarness
        {
            SettingsPath = settingsPath,
            SettingsService = settingsService,
            ViewModel = viewModel,
            Window = window
        };
    }

    private sealed class MainViewModelHarness : IDisposable
    {
        public required SettingsService SettingsService { get; init; }
        public required MainViewModel ViewModel { get; init; }
        public string SettingsPath { get; init; }

        public void Dispose()
        {
            try { File.Delete(SettingsPath); } catch { }
        }
    }

    private static MainViewModelHarness BuildMainViewModelHarness(Action<AppSettings>? prepareSettings = null)
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_displayres_" + Guid.NewGuid().ToString("N"));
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

        var viewModel = new MainViewModel(settingsService, overlayWindow, startup, Array.Empty<IMetricProvider>(), frameSource);

        return new MainViewModelHarness
        {
            SettingsPath = settingsPath,
            SettingsService = settingsService,
            ViewModel = viewModel
        };
    }

    private static FieldInfo? GetPrivateInstanceField(Type type, string name) =>
        type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);

    private static MethodInfo? GetPrivateInstanceMethod(Type type, string name) =>
        type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);

    // ---------- Tests ----------

    [Fact]
    public void OverlayWindow_DisplaySettingsChanged_Subscription_Unsubscribes_OnClose()
    {
        RunOnSta(() =>
        {
            using var h = BuildOverlayWindowHarness();
            var field = GetPrivateInstanceField(typeof(OverlayWindow), "_displaySettingsChangedHandler");
            Assert.NotNull(field);
            try
            {
                // Subscribed in the constructor.
                Assert.NotNull(field!.GetValue(h.Window));

                // Show then close so OnClosed (and thus the unsubscription) runs.
                h.Window.Show();
                h.Window.Close();
                Assert.Null(field.GetValue(h.Window));
            }
            finally
            {
                try { h.Window.Close(); } catch { }
            }
        });
    }

    [Fact]
    public void MainViewModel_Dispose_Unsubscribes_And_IsIdempotent()
    {
        RunOnSta(() =>
        {
            using var h = BuildMainViewModelHarness();
            var field = GetPrivateInstanceField(typeof(MainViewModel), "_displaySettingsChangedHandler");
            Assert.NotNull(field);
            Assert.NotNull(field!.GetValue(h.ViewModel));

            h.ViewModel.Dispose();
            Assert.Null(field.GetValue(h.ViewModel));

            // Dispose is idempotent (multiple calls are safe).
            h.ViewModel.Dispose();
        });
    }

    [Fact]
    public void ResolveTargetScreen_FallsBack_WhenSavedMonitorDeviceIsMissing()
    {
        RunOnSta(() =>
        {
            using var h = BuildOverlayWindowHarness(prepareSettings: s =>
            {
                s.Monitor.DeviceName = "Bogus.Device"; // not a real screen
            });
            var method = GetPrivateInstanceMethod(typeof(OverlayWindow), "ResolveTargetScreen");
            Assert.NotNull(method);
            var screen = method!.Invoke(h.Window, null) as Screen;
            Assert.NotNull(screen);
            Assert.Contains(Screen.AllScreens, s => ReferenceEquals(s, screen));

            // UpdatePosition (which resolves the target screen) must not throw.
            h.Window.UpdatePosition();
        });
    }

    [Fact]
    public void ResolveTargetScreen_ReturnsMatchingScreen_WhenDeviceNameMatches()
    {
        RunOnSta(() =>
        {
            var primary = Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault();
            Assert.NotNull(primary);

            using var h = BuildOverlayWindowHarness(prepareSettings: s =>
            {
                s.Monitor.DeviceName = primary!.DeviceName;
            });
            var method = GetPrivateInstanceMethod(typeof(OverlayWindow), "ResolveTargetScreen");
            Assert.NotNull(method);
            var screen = method!.Invoke(h.Window, null) as Screen;
            Assert.Same(primary, screen);
        });
    }
}
