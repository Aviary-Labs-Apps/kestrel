namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Kestrel.Core.Interfaces;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class FeedbackTriggerTests
{
    // ---------- STA thread helper ----------

    private static void RunOnSta(Action body)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { captured = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(30));
        if (captured is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }

    // ---------- Minimal doubles (copied pattern from MainViewModelTests) ----------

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

    // ---------- Test ----------

    [Fact]
    public void MainWindow_FeedbackTrigger_IsClickableText()
    {
        RunOnSta(() =>
        {
            var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_feedbacktrigger_" + Guid.NewGuid().ToString("N"));
            var settingsService = new SettingsService(settingsPath);
            var engine = new TelemetryEngine(new EmptyScopeFactory());
            var overlayViewModel = new OverlayViewModel(settingsService, engine, null);
            var overlayWindow = new OverlayWindow(overlayViewModel, settingsService);
            var startup = new StartupService("kestrel.exe");
            var viewModel = new MainViewModel(
                settingsService, overlayWindow, startup, new List<IMetricProvider>(), null);
            var window = new MainWindow(viewModel, settingsService);

            // The feedback trigger must be clickable text (a TextBlock), not a Button.
            var trigger = window.FindName("FeedbackTriggerText") as TextBlock;
            Assert.NotNull(trigger);
            Assert.Contains("Report a Bug", trigger.Text);
        });
    }
}
