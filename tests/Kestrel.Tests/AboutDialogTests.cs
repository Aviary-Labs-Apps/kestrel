namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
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

public sealed class AboutDialogTests
{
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

    private sealed class EmptyScope : IServiceScope
    {
        private static readonly IServiceProvider SharedProvider = new EmptyProvider();
        public IServiceProvider ServiceProvider => SharedProvider;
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

    [Fact]
    public void AboutDialog_DisplaysLogoTwoLineFrauncesTitleAndGitHubLinks()
    {
        RunOnSta(() =>
        {
            var dialog = new AboutDialog();

            var logo = dialog.FindName("LogoImage") as Image;
            Assert.NotNull(logo);
            Assert.NotNull(logo!.Source);
            Assert.Equal(System.Windows.Media.Stretch.Uniform, logo.Stretch);

            var wordmark = dialog.FindName("AppWordmarkText") as TextBlock;
            Assert.NotNull(wordmark);
            Assert.Equal("kestrel", wordmark!.Text);
            Assert.Equal(FontWeights.SemiBold, wordmark.FontWeight);
            Assert.Equal(FontStyles.Italic, wordmark.FontStyle);
            Assert.Contains("Fraunces NonWonky", wordmark.FontFamily.Source, StringComparison.OrdinalIgnoreCase);

            var wordmarkTypeface = new System.Windows.Media.Typeface(
                wordmark.FontFamily, wordmark.FontStyle, wordmark.FontWeight, FontStretches.Normal);
            Assert.True(wordmarkTypeface.TryGetGlyphTypeface(out var wordmarkGlyph));
            Assert.Equal("Fraunces", wordmarkGlyph.FamilyNames[System.Globalization.CultureInfo.GetCultureInfo("en-US")]);
            Assert.Equal(FontWeights.SemiBold, wordmarkGlyph.Weight);
            Assert.Equal(FontStyles.Italic, wordmarkGlyph.Style);

            var subtitle = dialog.FindName("AppSubtitleText") as TextBlock;
            Assert.NotNull(subtitle);
            Assert.Equal("Metrics Overlay", subtitle!.Text);
            Assert.Equal(FontWeights.SemiBold, subtitle.FontWeight);
            Assert.Equal(FontStyles.Normal, subtitle.FontStyle);
            Assert.Contains("Fraunces NonWonky", subtitle.FontFamily.Source, StringComparison.OrdinalIgnoreCase);

            var subtitleTypeface = new System.Windows.Media.Typeface(
                subtitle.FontFamily, subtitle.FontStyle, subtitle.FontWeight, FontStretches.Normal);
            Assert.True(subtitleTypeface.TryGetGlyphTypeface(out var subtitleGlyph));
            Assert.Equal("Fraunces", subtitleGlyph.FamilyNames[System.Globalization.CultureInfo.GetCultureInfo("en-US")]);
            Assert.Equal(FontWeights.SemiBold, subtitleGlyph.Weight);
            Assert.Equal(FontStyles.Normal, subtitleGlyph.Style);

            var kestrelLink = dialog.FindName("KestrelRepoLink") as TextBlock;
            var aviaryLink = dialog.FindName("AviaryLabsRepoLink") as TextBlock;
            Assert.NotNull(kestrelLink);
            Assert.NotNull(aviaryLink);
            Assert.Equal(AboutDialog.KestrelRepositoryUrl, kestrelLink!.Tag);
            Assert.Equal(AboutDialog.AviaryLabsRepositoryUrl, aviaryLink!.Tag);
        });
    }

    [Theory]
    [InlineData("https://github.com/Aviary-Labs-Apps/kestrel", true)]
    [InlineData("https://github.com/Aviary-Labs-Apps/kestrel/", true)]
    [InlineData("https://github.com/Aviary-Labs-Apps", true)]
    [InlineData("https://github.com/Aviary-Labs-Apps/", true)]
    [InlineData("http://github.com/Aviary-Labs-Apps/kestrel", false)]
    [InlineData("https://evil.example/Aviary-Labs-Apps/kestrel", false)]
    [InlineData("https://github.com/other/repo", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsAllowedAboutUrl_AllowsOnlyExpectedHttpsGitHubUrls(string? url, bool expected)
    {
        Assert.Equal(expected, AboutDialog.IsAllowedAboutUrl(url));
    }

    [Fact]
    public void AboutDialog_Xaml_UsesKestrelDynamicResourcesWithoutHardcodedHexColors()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? xamlPath = null;
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "Views", "AboutDialog.xaml");
            if (File.Exists(candidate))
            {
                xamlPath = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(xamlPath);
        string content = File.ReadAllText(xamlPath!);

        Assert.Contains("{DynamicResource KestrelBgCanvasBrush}", content);
        Assert.Contains("{DynamicResource KestrelBgSurfaceBrush}", content);
        Assert.Contains("{DynamicResource KestrelBorderSubtleBrush}", content);
        Assert.Contains("{DynamicResource KestrelTextPrimaryBrush}", content);
        Assert.Contains("{DynamicResource KestrelTextSecondaryBrush}", content);
        Assert.Contains("{DynamicResource KestrelAccentPrimaryBrush}", content);
        Assert.Contains("{DynamicResource KestrelAccentHoverBrush}", content);
        Assert.DoesNotMatch(new Regex("#[0-9A-Fa-f]{3,8}\\b"), content);
    }

    [Fact]
    public void MainWindow_AboutTrigger_OpensAboutDialogWithoutThrowing()
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "kestrel_abouttrigger_" + Guid.NewGuid().ToString("N"));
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
                AboutDialog? createdDialog = null;
                var wasVisible = false;
                var closedByCallback = false;

                var viewModel = new MainViewModel(
                    settingsService,
                    overlayWindow,
                    startup,
                    new List<IMetricProvider>(),
                    aboutDialogFactory: () =>
                    {
                        factoryCallCount++;
                        createdDialog = new AboutDialog();
                        return createdDialog;
                    });
                var window = new MainWindow(viewModel, settingsService);
                DispatcherOperation? closeOperation = null;

                try
                {
                    window.Show();
                    var trigger = window.FindName("AboutTriggerText") as TextBlock;
                    Assert.NotNull(trigger);
                    Assert.Equal("About", trigger!.Text);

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
