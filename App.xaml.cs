namespace Kestrel;

using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Forms = System.Windows.Forms;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private const string DarkThemeDictionaryPath = "pack://application:,,,/Kestrel;component/Themes/Colors.Dark.xaml";
    private const string LightThemeDictionaryPath = "pack://application:,,,/Kestrel;component/Themes/Colors.Light.xaml";

    private readonly ServiceProvider _serviceProvider;
    private readonly SettingsService _settingsService;
    private readonly TelemetryEngine _telemetryEngine;
    private MainWindow? _mainWindow;
    private OverlayWindow? _overlayWindow;
    private MainViewModel? _mainViewModel;
    private HotkeyService? _hotkeyService;
    private Forms.NotifyIcon? _trayIcon;
    private Icon? _trayAppIcon;
    private bool _isSystemThemeWatched;
    private bool _isApplyingTheme;

    public App()
    {
        var services = new ServiceCollection();

        // Register core services
        services.AddSingleton<SettingsService>();
        services.AddSingleton<StartupService>(_ =>
            new StartupService(Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty));
        services.AddSingleton<TelemetryEngine>();
        services.AddSingleton<BenchmarkService>();

        // Single FpsMetricProvider instance; forward the source and metric contracts to it.
        services.AddSingleton<FpsMetricProvider>(sp => new FpsMetricProvider
        {
            // Exclusions gate HasActiveTargetFrames (auto-hide support).
            ExcludedProcesses = sp.GetRequiredService<SettingsService>().Settings.ExcludedProcesses
        });
        services.AddSingleton<IFrameTelemetrySource>(sp => sp.GetRequiredService<FpsMetricProvider>());
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<FpsMetricProvider>());

        // Derived adapters over the shared frame telemetry source.
        services.AddSingleton<MaxFpsMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<MaxFpsMetricProvider>());
        services.AddSingleton<Low1FpsMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<Low1FpsMetricProvider>());
        services.AddSingleton<Low01FpsMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<Low01FpsMetricProvider>());
        services.AddSingleton<FrameTimeMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<FrameTimeMetricProvider>());

        // CPU load metric provider (cpu.load), sampled via Win32 GetSystemTimes.
        services.AddSingleton<CpuLoadMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<CpuLoadMetricProvider>());

        // System RAM metric provider (mem.ram), sampled via GlobalMemoryStatusEx.
        services.AddSingleton<SystemRamMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<SystemRamMetricProvider>());

        // GPU dedicated VRAM metric provider (mem.vram), sampled via DXGI QueryVideoMemoryInfo.
        services.AddSingleton<GpuVramMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<GpuVramMetricProvider>());

        // GPU load metric provider (gpu.load), sampled via PDH Utilization Percentage.
        services.AddSingleton<GpuLoadMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<GpuLoadMetricProvider>());

        // GPU temperature metric provider (gpu.temp), sampled via NVML when present.
        services.AddSingleton<GpuTempMetricProvider>();
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<GpuTempMetricProvider>());

        // CPU temperature metric provider (cpu.temp), opt-in via AppSettings.EnableCpuTemperatureSensor.
        services.AddSingleton<CpuTempMetricProvider>(sp => new CpuTempMetricProvider(
            sp.GetRequiredService<SettingsService>().Settings));
        services.AddSingleton<IMetricProvider>(sp => sp.GetRequiredService<CpuTempMetricProvider>());

        // Bug reporting / feature suggestions (P7.1)
        services.AddSingleton<IGitHubIssueService>(_ =>
            new GitHubIssueService(GitHubIssueService.DefaultRelayEndpoint));
        services.AddTransient<FeedbackDialogViewModel>(sp =>
        {
            var settings = sp.GetRequiredService<SettingsService>();
            return new FeedbackDialogViewModel(
                sp.GetRequiredService<IGitHubIssueService>(),
                () => new FeedbackDiagnostics(
                    typeof(FeedbackDialogViewModel).Assembly.GetName().Version?.ToString() ?? "unknown",
                    Environment.OSVersion.VersionString,
                    CollectEnabledMetricIds(settings.Settings).ToList()));
        });
        services.AddTransient<FeedbackDialog>();
        services.AddSingleton<Func<FeedbackDialog>>(sp => () => sp.GetRequiredService<FeedbackDialog>());
        services.AddTransient<AboutDialog>();
        services.AddSingleton<Func<AboutDialog>>(sp => () => sp.GetRequiredService<AboutDialog>());

        // Register view models and views
        services.AddSingleton<OverlayViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<OverlayWindow>();
        services.AddSingleton<MainWindow>();

        _serviceProvider = services.BuildServiceProvider();

        _settingsService = _serviceProvider.GetRequiredService<SettingsService>();
        _telemetryEngine = _serviceProvider.GetRequiredService<TelemetryEngine>();

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        Exit += OnExit;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Apply the saved theme resources after App.xaml is loaded and before constructing
        // MainWindow so WPF-UI control templates bind cleanly and stay reactive to theme changes.
        ApplyTheme(_settingsService.Settings.Theme);

        // Resolve MainWindow after App.InitializeComponent() and assign MainWindow explicitly;
        // MainViewModel constructs OverlayWindow first, which otherwise steals Application.MainWindow.
        _mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = _mainWindow;
        _overlayWindow = _serviceProvider.GetRequiredService<OverlayWindow>();
        _mainViewModel = _serviceProvider.GetRequiredService<MainViewModel>();

        ApplicationThemeManager.Changed += OnApplicationThemeChanged;
        OnThemeSettingChanged(_settingsService.Settings.Theme);
        _mainViewModel.ThemeChanged += OnThemeSettingChanged;
        _mainViewModel.HotkeyChanged += OnHotkeySettingsChanged;

        // Enable each metric provider according to its metric id in the
        // saved appearance settings (instead of blindly enabling every provider).
        var enabledMetricIds = CollectEnabledMetricIds(_settingsService.Settings);
        foreach (var provider in _serviceProvider.GetServices<IMetricProvider>())
        {
            provider.IsEnabled = enabledMetricIds.Contains(provider.Id);
        }
        _mainViewModel.ApplyTargetProcess();
        _telemetryEngine.Start();

        // Show main settings window first so its HWND exists for global hotkey registration
        _mainWindow.Show();

        _hotkeyService = new HotkeyService(_mainWindow, _settingsService);
        _hotkeyService.HotkeyPressed += OnHotkeyPressed;
        _hotkeyService.BenchmarkHotkeyPressed += OnBenchmarkHotkeyPressed;
        _hotkeyService.Register();

        // Show overlay if enabled in settings (manual override)
        if (_settingsService.Settings.IsOverlayVisible)
        {
            _overlayWindow.Show();
        }

        // Reconcile with the effective (auto-hide aware) visibility: when
        // AutoHideWhenIdle is on and no target frames are active yet, hide.
        var overlayViewModel = _serviceProvider.GetRequiredService<OverlayViewModel>();
        if (!overlayViewModel.EffectiveOverlayVisible)
        {
            _overlayWindow.Hide();
        }

        InitializeTrayIcon();
    }

    /// <summary>
    /// Collects the metric ids that are enabled in the saved appearance settings.
    /// </summary>
    internal static HashSet<string> CollectEnabledMetricIds(AppSettings settings)
    {
        var enabled = new HashSet<string>();
        if (settings?.Sections == null)
        {
            return enabled;
        }

        foreach (var section in settings.Sections.Values)
        {
            if (section?.Metrics == null)
            {
                continue;
            }

            foreach (var entry in section.Metrics)
            {
                if (entry.Value?.IsEnabled == true)
                {
                    enabled.Add(entry.Key);
                }
            }
        }

        return enabled;
    }

    private void InitializeTrayIcon()
    {
        try
        {
            var iconStreamInfo = GetResourceStream(new Uri("pack://application:,,,/Assets/appicon.ico"));
            if (iconStreamInfo != null)
            {
                using Stream stream = iconStreamInfo.Stream;
                _trayAppIcon = new Icon(stream);
            }
        }
        catch
        {
            _trayAppIcon = null;
        }

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Settings", null, (_, _) => ShowMainWindow());
        menu.Items.Add("Toggle Overlay", null, (_, _) => _mainViewModel?.ToggleOverlayVisibilityFromHotkey());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "Kestrel FPS Overlay",
            Icon = _trayAppIcon ?? SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
    }

    private void ExitApplication()
    {
        if (_mainWindow != null)
        {
            _mainWindow.AllowForceClose = true;
        }
        Shutdown();
    }

    private void OnHotkeySettingsChanged()
    {
        _hotkeyService?.Reregister();
    }

    /// <summary>
    /// Handles a theme selection from settings: applies the resolved theme to the settings
    /// window only and starts/stops following live OS theme changes for the System option.
    /// </summary>
    private void OnThemeSettingChanged(Kestrel.Core.Models.ApplicationTheme theme)
    {
        ApplyTheme(theme);

        if (theme == Kestrel.Core.Models.ApplicationTheme.System)
        {
            StartSystemThemeWatcher();
        }
        else
        {
            StopSystemThemeWatcher();
        }
    }

    /// <summary>
    /// Resolves the user's theme selection (including the System option) to a concrete
    /// WPF-UI theme and applies it strictly to the settings window (never the FPS overlay).
    /// </summary>
    private void ApplyTheme(Kestrel.Core.Models.ApplicationTheme theme)
    {
        Wpf.Ui.Appearance.ApplicationTheme wpfUiTheme = ResolveEffectiveTheme(theme);

        _isApplyingTheme = true;
        try
        {
            ResourceDictionary kestrelTheme = ApplyKestrelThemeDictionary(wpfUiTheme);
            ApplicationThemeManager.Apply(wpfUiTheme, WindowBackdropType.Mica, false);
            ApplyKestrelAccentColors(kestrelTheme);

            if (_mainWindow != null)
            {
                WindowBackgroundManager.UpdateBackground(_mainWindow, wpfUiTheme, WindowBackdropType.Mica);
            }
        }
        finally
        {
            _isApplyingTheme = false;
        }
    }

    /// <summary>
    /// Keeps Kestrel theme tokens and accents synchronized when <see cref="SystemThemeWatcher"/>
    /// switches WPF-UI between Dark and Light in response to an OS theme change.
    /// </summary>
    private void OnApplicationThemeChanged(
        Wpf.Ui.Appearance.ApplicationTheme currentApplicationTheme,
        System.Windows.Media.Color systemAccent)
    {
        if (_isApplyingTheme)
        {
            return;
        }

        Wpf.Ui.Appearance.ApplicationTheme effectiveTheme =
            currentApplicationTheme == Wpf.Ui.Appearance.ApplicationTheme.Light
                ? Wpf.Ui.Appearance.ApplicationTheme.Light
                : Wpf.Ui.Appearance.ApplicationTheme.Dark;

        _isApplyingTheme = true;
        try
        {
            ResourceDictionary kestrelTheme = ApplyKestrelThemeDictionary(effectiveTheme);
            ApplyKestrelAccentColors(kestrelTheme);
        }
        finally
        {
            _isApplyingTheme = false;
        }
    }

    private ResourceDictionary ApplyKestrelThemeDictionary(Wpf.Ui.Appearance.ApplicationTheme wpfUiTheme)
    {
        var uri = new Uri(
            wpfUiTheme == Wpf.Ui.Appearance.ApplicationTheme.Light
                ? LightThemeDictionaryPath
                : DarkThemeDictionaryPath,
            UriKind.Absolute);

        var newDictionary = new ResourceDictionary { Source = uri };
        var merged = Resources.MergedDictionaries;

        for (int i = merged.Count - 1; i >= 0; i--)
        {
            string? source = merged[i].Source?.OriginalString;
            if (source != null && source.Contains("Themes/Colors.", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }

        // Keep Kestrel's dictionary after WPF-UI's ThemesDictionary and ControlsDictionary so overrides win.
        merged.Add(newDictionary);
        return newDictionary;
    }

    private void ApplyKestrelAccentColors(ResourceDictionary kestrelTheme)
    {
        if (kestrelTheme["KestrelAccentPrimaryColor"] is not System.Windows.Media.Color primaryAccent ||
            kestrelTheme["KestrelAccentHoverColor"] is not System.Windows.Media.Color hoverAccent ||
            kestrelTheme["KestrelAccentCyanColor"] is not System.Windows.Media.Color cyanAccent ||
            kestrelTheme["KestrelOnAccentColor"] is not System.Windows.Media.Color onAccent ||
            kestrelTheme["KestrelBorderSubtleColor"] is not System.Windows.Media.Color borderSubtle ||
            kestrelTheme["KestrelTextSecondaryColor"] is not System.Windows.Media.Color textSecondary)
        {
            return;
        }

        ApplicationAccentColorManager.Apply(primaryAccent, primaryAccent, primaryAccent, cyanAccent);

        // ApplicationAccentColorManager writes derived state/on-accent entries directly into
        // Application.Resources (shadowing merged dictionaries), so align all of them with DESIGN.md.
        var primaryBrush = CreateFrozenBrush(primaryAccent);
        var hoverBrush = CreateFrozenBrush(hoverAccent);
        var cyanBrush = CreateFrozenBrush(cyanAccent);
        var onAccentBrush = CreateFrozenBrush(onAccent);
        var onAccentSecondary = System.Windows.Media.Color.FromArgb(0xCC, onAccent.R, onAccent.G, onAccent.B);
        var onAccentSecondaryBrush = CreateFrozenBrush(onAccentSecondary);
        var onAccentDisabled = System.Windows.Media.Color.FromArgb(0x8C, onAccent.R, onAccent.G, onAccent.B);
        var onAccentDisabledBrush = CreateFrozenBrush(onAccentDisabled);
        var accentDisabled = System.Windows.Media.Color.FromArgb(0x80, borderSubtle.R, borderSubtle.G, borderSubtle.B);
        var accentDisabledBrush = CreateFrozenBrush(accentDisabled);
        var accentTextDisabled = System.Windows.Media.Color.FromArgb(0x8C, textSecondary.R, textSecondary.G, textSecondary.B);
        var accentTextDisabledBrush = CreateFrozenBrush(accentTextDisabled);

        Resources["SystemAccentColorBrush"] = primaryBrush;
        Resources["SystemAccentColorPrimaryBrush"] = primaryBrush;
        Resources["SystemAccentColorSecondaryBrush"] = primaryBrush;
        Resources["SystemAccentColorTertiaryBrush"] = cyanBrush;
        Resources["SystemFillColorAttention"] = primaryAccent;
        Resources["SystemFillColorAttentionBrush"] = primaryBrush;
        Resources["AccentFillColorSecondary"] = hoverAccent;
        Resources["AccentFillColorSecondaryBrush"] = hoverBrush;
        Resources["AccentFillColorTertiary"] = hoverAccent;
        Resources["AccentFillColorTertiaryBrush"] = hoverBrush;
        Resources["AccentFillColorDisabled"] = accentDisabled;
        Resources["AccentFillColorDisabledBrush"] = accentDisabledBrush;
        Resources["AccentTextFillColorTertiaryBrush"] = hoverBrush;
        Resources["AccentTextFillColorDisabled"] = accentTextDisabled;
        Resources["AccentTextFillColorDisabledBrush"] = accentTextDisabledBrush;
        Resources["TextOnAccentFillColorPrimary"] = onAccent;
        Resources["TextOnAccentFillColorPrimaryBrush"] = onAccentBrush;
        Resources["TextOnAccentFillColorSecondary"] = onAccentSecondary;
        Resources["TextOnAccentFillColorSecondaryBrush"] = onAccentSecondaryBrush;
        Resources["TextOnAccentFillColorSelectedText"] = onAccent;
        Resources["TextOnAccentFillColorSelectedTextBrush"] = onAccentBrush;
        Resources["TextOnAccentFillColorDisabled"] = onAccentDisabled;
        Resources["TextOnAccentFillColorDisabledBrush"] = onAccentDisabledBrush;
    }

    private static System.Windows.Media.SolidColorBrush CreateFrozenBrush(System.Windows.Media.Color color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Maps a user theme selection to a concrete WPF-UI theme, following all OS theme variants.
    /// </summary>
    private static Wpf.Ui.Appearance.ApplicationTheme ResolveEffectiveTheme(Kestrel.Core.Models.ApplicationTheme theme)
    {
        return theme switch
        {
            Kestrel.Core.Models.ApplicationTheme.Light => Wpf.Ui.Appearance.ApplicationTheme.Light,
            Kestrel.Core.Models.ApplicationTheme.System => ApplicationThemeManager.GetSystemTheme() switch
            {
                SystemTheme.Light or SystemTheme.Flow or SystemTheme.Sunrise
                    => Wpf.Ui.Appearance.ApplicationTheme.Light,
                _ => Wpf.Ui.Appearance.ApplicationTheme.Dark
            },
            _ => Wpf.Ui.Appearance.ApplicationTheme.Dark
        };
    }

    /// <summary>
    /// Starts following live OS theme changes while the System theme option is selected.
    /// </summary>
    private void StartSystemThemeWatcher()
    {
        if (_isSystemThemeWatched || _mainWindow == null)
        {
            return;
        }

        _isSystemThemeWatched = true;
        SystemThemeWatcher.Watch(_mainWindow, WindowBackdropType.Mica, false);
    }

    /// <summary>
    /// Stops following OS theme changes (used when the user picks an explicit Dark or Light theme).
    /// </summary>
    private void StopSystemThemeWatcher()
    {
        if (!_isSystemThemeWatched || _mainWindow == null)
        {
            return;
        }

        _isSystemThemeWatched = false;

        try
        {
            SystemThemeWatcher.UnWatch(_mainWindow);
        }
        catch (InvalidOperationException)
        {
            // Window handle is no longer available; nothing to unwatch.
        }
    }

    private void OnHotkeyPressed()
    {
        _mainViewModel?.ToggleOverlayVisibilityFromHotkey();
    }

    private void OnBenchmarkHotkeyPressed()
    {
        _mainViewModel?.ToggleBenchmark();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Trace.WriteLine($"Unhandled exception: {e.Exception}");
        e.Handled = true;
    }

    private void OnExit(object? sender, ExitEventArgs e)
    {
        ApplicationThemeManager.Changed -= OnApplicationThemeChanged;
        if (_mainViewModel != null)
        {
            _mainViewModel.ThemeChanged -= OnThemeSettingChanged;
            _mainViewModel.HotkeyChanged -= OnHotkeySettingsChanged;
        }
        StopSystemThemeWatcher();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        _trayAppIcon?.Dispose();
        _trayAppIcon = null;

        _hotkeyService?.Dispose();
        _telemetryEngine.Stop();
        _serviceProvider.Dispose();
        Trace.WriteLine("Application exiting");
    }
}
