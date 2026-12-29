namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    private sealed class FakeIssueService : IGitHubIssueService
    {
        public Task<FeedbackSubmissionResult> SubmitIssueAsync(
            FeedbackSubmission submission,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FeedbackSubmissionResult(false, null, "not used"));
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
            var aboutTrigger = window.FindName("AboutTriggerText") as TextBlock;
            var separator = window.FindName("FooterSeparatorText") as TextBlock;
            var trigger = window.FindName("FeedbackTriggerText") as TextBlock;
            Assert.NotNull(aboutTrigger);
            Assert.NotNull(separator);
            Assert.NotNull(trigger);
            Assert.Equal("About", aboutTrigger.Text);
            Assert.Equal("·", separator.Text);
            Assert.False(separator.IsHitTestVisible);
            Assert.Equal("Submit feedback", trigger.Text);

            // Footer links must be centered horizontally in order: About · Submit feedback.
            var panel = Assert.IsType<StackPanel>(trigger.Parent);
            Assert.Equal(Orientation.Horizontal, panel.Orientation);
            Assert.Equal(HorizontalAlignment.Center, panel.HorizontalAlignment);
            Assert.Equal(new UIElement[] { aboutTrigger, separator, trigger }, panel.Children.Cast<UIElement>());
        });
    }

    [Fact]
    public void MainWindow_FeedbackTrigger_OpensFeedbackDialogWithoutThrowing()
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_feedbacktrigger_" + Guid.NewGuid().ToString("N"));
        try
        {
            RunOnSta(() =>
            {
                var settingsService = new SettingsService(settingsPath);
                var engine = new TelemetryEngine(new EmptyScopeFactory());
                var overlayViewModel = new OverlayViewModel(settingsService, engine, null);
                var overlayWindow = new OverlayWindow(overlayViewModel, settingsService);
                var startup = new StartupService("kestrel.exe");
                var factoryCallCount = 0;
                FeedbackDialog? createdDialog = null;
                var wasVisible = false;
                var closedByCallback = false;

                var viewModel = new MainViewModel(
                    settingsService,
                    overlayWindow,
                    startup,
                    new List<IMetricProvider>(),
                    feedbackDialogFactory: () =>
                    {
                        factoryCallCount++;
                        var vm = new FeedbackDialogViewModel(new FakeIssueService());
                        createdDialog = new FeedbackDialog(vm);
                        return createdDialog;
                    });
                var window = new MainWindow(viewModel, settingsService);
                DispatcherOperation? closeOperation = null;

                try
                {
                    window.Show();
                    var trigger = window.FindName("FeedbackTriggerText") as TextBlock;
                    Assert.NotNull(trigger);

                    closeOperation = window.Dispatcher.BeginInvoke(
                        DispatcherPriority.Background,
                        () =>
                        {
                            if (createdDialog is not null)
                            {
                                wasVisible = createdDialog.IsVisible;
                                closedByCallback = true;
                                createdDialog.Close();
                            }
                        });

                    var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    {
                        RoutedEvent = UIElement.MouseLeftButtonUpEvent,
                        Source = trigger
                    };
                    trigger.RaiseEvent(args);
                }
                finally
                {
                    closeOperation?.Abort();
                    if (!closedByCallback && createdDialog is { IsVisible: true })
                    {
                        createdDialog.Close();
                    }

                    window.AllowForceClose = true;
                    if (window.IsVisible)
                    {
                        window.Close();
                    }

                    if (overlayWindow.IsVisible)
                    {
                        overlayWindow.Close();
                    }

                    viewModel.Dispose();
                    engine.Dispose();
                }

                Assert.Equal(1, factoryCallCount);
                Assert.NotNull(createdDialog);
                Assert.True(wasVisible);
            });
        }
        finally
        {
            if (File.Exists(settingsPath))
            {
                File.Delete(settingsPath);
            }
        }
    }
}
