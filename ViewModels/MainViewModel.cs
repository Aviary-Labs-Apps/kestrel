namespace Kestrel.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kestrel.Core.Interfaces;
using Kestrel.Core.Models;
using Kestrel.Services;
using Kestrel.Views;

public sealed record AnchorOption(string DisplayName, OverlayAnchor Anchor);
public sealed record FontWeightOption(string Name, FontWeight Weight);
public sealed record HotkeyModifierOption(string DisplayName, HotkeyModifier Modifiers);
public sealed record HotkeyKeyOption(string DisplayName, int VirtualKey);
public sealed record CloseActionOption(string DisplayName, CloseWindowAction Action);

/// <summary>
/// Main application view model coordinating all services and settings.
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly OverlayWindow _overlayWindow;
    private readonly IEnumerable<IMetricProvider> _metricProviders;
    private bool _isSyncing;

    private static readonly ApplicationTheme[] CachedThemes = Enum.GetValues<ApplicationTheme>();
    private static readonly TargetMode[] CachedTargetModes = Enum.GetValues<TargetMode>();
    private static readonly AnchorOption[] CachedAnchors =
    [
        new("Top Left", OverlayAnchor.TopLeft),
        new("Top Center", OverlayAnchor.TopCenter),
        new("Top Right", OverlayAnchor.TopRight),
        new("Bottom Left", OverlayAnchor.BottomLeft),
        new("Bottom Center", OverlayAnchor.BottomCenter),
        new("Bottom Right", OverlayAnchor.BottomRight)
    ];
    private static readonly FontWeightOption[] CachedFontWeights =
    [
        new("Light", System.Windows.FontWeights.Light),
        new("Regular", System.Windows.FontWeights.Regular),
        new("SemiBold", System.Windows.FontWeights.SemiBold),
        new("Bold", System.Windows.FontWeights.Bold)
    ];
    private static readonly HotkeyModifierOption[] CachedHotkeyModifiers =
    [
        new("Ctrl + Shift", HotkeyModifier.Ctrl | HotkeyModifier.Shift),
        new("Ctrl + Alt", HotkeyModifier.Ctrl | HotkeyModifier.Alt),
        new("Alt + Shift", HotkeyModifier.Alt | HotkeyModifier.Shift),
        new("Ctrl", HotkeyModifier.Ctrl),
        new("Shift", HotkeyModifier.Shift),
        new("Alt", HotkeyModifier.Alt),
        new("Win", HotkeyModifier.Win)
    ];
    private static readonly HotkeyKeyOption[] CachedHotkeyKeys = Enumerable.Range(0x41, 26)
        .Select(vk => new HotkeyKeyOption(((char)vk).ToString(), vk))
        .ToArray();
    private static readonly CloseActionOption[] CachedCloseWindowActions =
    [
        new("Minimize to Tray", CloseWindowAction.MinimizeToTray),
        new("Exit", CloseWindowAction.Exit)
    ];

    public event Action<ApplicationTheme>? ThemeChanged;
    public event Action? HotkeyChanged;

    [ObservableProperty]
    private ObservableCollection<MonitorInfo> _monitors = new();

    [ObservableProperty]
    private MonitorInfo _selectedMonitor = new();

    [ObservableProperty]
    private TargetProcessInfo? _selectedProcess;

    [ObservableProperty]
    private ObservableCollection<TargetProcessInfo> _availableProcesses = new();

    public IReadOnlyList<ApplicationTheme> Themes => CachedThemes;
    public IReadOnlyList<TargetMode> TargetModes => CachedTargetModes;
    public IReadOnlyList<AnchorOption> AnchorPositions => CachedAnchors;
    public IReadOnlyList<FontWeightOption> FontWeights => CachedFontWeights;
    public IReadOnlyList<HotkeyModifierOption> HotkeyModifiers => CachedHotkeyModifiers;
    public IReadOnlyList<HotkeyKeyOption> HotkeyKeys => CachedHotkeyKeys;
    public IReadOnlyList<CloseActionOption> CloseWindowActions => CachedCloseWindowActions;

    public MainViewModel(
        SettingsService settingsService,
        OverlayWindow overlayWindow,
        StartupService startupService,
        IEnumerable<IMetricProvider> metricProviders)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _overlayWindow = overlayWindow ?? throw new ArgumentNullException(nameof(overlayWindow));
        _startupService = startupService ?? throw new ArgumentNullException(nameof(startupService));
        _metricProviders = metricProviders ?? throw new ArgumentNullException(nameof(metricProviders));

        LoadMonitors();
        LoadAvailableProcesses();
        SyncSelectedMonitor();
        SyncSelectedProcess();

        _settingsService.SettingsChanged += OnSettingsChanged;
    }

    public ApplicationTheme SelectedTheme
    {
        get => _settingsService.Settings.Theme;
        set
        {
            if (_settingsService.Settings.Theme != value)
            {
                _settingsService.UpdateProperties(s => s.Theme = value);
                OnPropertyChanged();
                ThemeChanged?.Invoke(value);
            }
        }
    }

    public bool IsStartupEnabled
    {
        get => _startupService.IsEnabled;
        set
        {
            if (_startupService.IsEnabled != value)
            {
                if (value)
                    _startupService.Enable();
                else
                    _startupService.Disable();
                OnPropertyChanged();
            }
        }
    }

    public bool IsOverlayVisible
    {
        get => _settingsService.Settings.IsOverlayVisible;
        set
        {
            if (_settingsService.Settings.IsOverlayVisible != value)
            {
                _settingsService.UpdateProperties(s => s.IsOverlayVisible = value);
                ApplyOverlayVisibility(value);
                OnPropertyChanged();
            }
        }
    }

    public TargetMode SelectedTargetMode
    {
        get => _settingsService.Settings.TargetMode;
        set
        {
            if (_settingsService.Settings.TargetMode != value)
            {
                _settingsService.UpdateProperties(s => s.TargetMode = value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsManualTargetMode));
                ApplyTargetProcess();
            }
        }
    }

    public bool IsManualTargetMode => SelectedTargetMode == TargetMode.Manual;

    partial void OnSelectedMonitorChanged(MonitorInfo value)
    {
        if (_isSyncing || value == null)
            return;

        if (!Equals(_settingsService.Settings.Monitor, value))
        {
            _settingsService.UpdateProperties(s => s.Monitor = value);
        }
    }

    partial void OnSelectedProcessChanged(TargetProcessInfo? value)
    {
        if (_isSyncing)
            return;

        int? pid = value?.Pid;
        string? processName = value?.ProcessName;
        if (_settingsService.Settings.ManualTargetPid != pid ||
            _settingsService.Settings.ManualTargetProcessName != processName)
        {
            _settingsService.UpdateProperties(s =>
            {
                s.ManualTargetPid = pid;
                s.ManualTargetProcessName = processName;
            });
            if (SelectedTargetMode == TargetMode.Manual)
            {
                ApplyTargetProcess();
            }
        }
    }

    public AnchorOption SelectedAnchor
    {
        get => CachedAnchors.FirstOrDefault(a => a.Anchor == _settingsService.Settings.Anchor)
               ?? CachedAnchors[0];
        set
        {
            if (value != null && _settingsService.Settings.Anchor != value.Anchor)
            {
                _settingsService.UpdateProperties(s => s.Anchor = value.Anchor);
                OnPropertyChanged();
            }
        }
    }

    public int CustomOffsetX
    {
        get => _settingsService.Settings.CustomOffsetX;
        set
        {
            if (_settingsService.Settings.CustomOffsetX != value)
            {
                _settingsService.UpdateProperties(s => s.CustomOffsetX = value);
                OnPropertyChanged();
            }
        }
    }

    public int CustomOffsetY
    {
        get => _settingsService.Settings.CustomOffsetY;
        set
        {
            if (_settingsService.Settings.CustomOffsetY != value)
            {
                _settingsService.UpdateProperties(s => s.CustomOffsetY = value);
                OnPropertyChanged();
            }
        }
    }

    public bool IsPositionUnlocked
    {
        get => _settingsService.Settings.IsPositionUnlocked;
        set
        {
            if (_settingsService.Settings.IsPositionUnlocked != value)
            {
                _settingsService.UpdateProperties(s => s.IsPositionUnlocked = value);
                OnPropertyChanged();
            }
        }
    }

    public int Padding
    {
        get => _settingsService.Settings.Padding;
        set
        {
            int clamped = Math.Clamp(value, 0, 32);
            if (_settingsService.Settings.Padding != clamped)
            {
                _settingsService.UpdateProperties(s => s.Padding = clamped);
                OnPropertyChanged();
            }
        }
    }

    public int FontSize
    {
        get => _settingsService.Settings.FontSize;
        set
        {
            int clamped = Math.Clamp(value, 12, 48);
            if (_settingsService.Settings.FontSize != clamped)
            {
                _settingsService.UpdateProperties(s => s.FontSize = clamped);
                OnPropertyChanged();
            }
        }
    }

    public FontWeightOption SelectedFontWeight
    {
        get
        {
            int weight = _settingsService.Settings.FontWeight.ToOpenTypeWeight();
            return CachedFontWeights.FirstOrDefault(w => w.Weight.ToOpenTypeWeight() == weight)
                   ?? CachedFontWeights[2];
        }
        set
        {
            if (value != null && _settingsService.Settings.FontWeight.ToOpenTypeWeight() != value.Weight.ToOpenTypeWeight())
            {
                _settingsService.UpdateProperties(s => s.FontWeight = value.Weight);
                OnPropertyChanged();
            }
        }
    }

    public bool ShowFpsLabel
    {
        get => _settingsService.Settings.ShowFpsLabel;
        set
        {
            if (_settingsService.Settings.ShowFpsLabel != value)
            {
                _settingsService.UpdateProperties(s => s.ShowFpsLabel = value);
                OnPropertyChanged();
            }
        }
    }

    public bool IsDynamicFontColor
    {
        get => _settingsService.Settings.FontColorMode == FontColorMode.Dynamic;
        set
        {
            var mode = value ? FontColorMode.Dynamic : FontColorMode.Static;
            if (_settingsService.Settings.FontColorMode != mode)
            {
                _settingsService.UpdateProperties(s => s.FontColorMode = mode);
                OnPropertyChanged();
            }
        }
    }

    public string FontColor
    {
        get => _settingsService.Settings.FontColor;
        set
        {
            if (!string.Equals(_settingsService.Settings.FontColor, value, StringComparison.OrdinalIgnoreCase))
            {
                _settingsService.UpdateProperties(s => s.FontColor = value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(FontColorPreviewBrush));
            }
        }
    }

    public Brush FontColorPreviewBrush => ParseColorBrush(FontColor, Colors.White);

    public int TextOpacity
    {
        get => _settingsService.Settings.TextOpacity;
        set
        {
            int clamped = Math.Clamp(value, 10, 100);
            if (_settingsService.Settings.TextOpacity != clamped)
            {
                _settingsService.UpdateProperties(s => s.TextOpacity = clamped);
                OnPropertyChanged();
            }
        }
    }

    public string BackgroundColor
    {
        get => _settingsService.Settings.BackgroundColor;
        set
        {
            if (!string.Equals(_settingsService.Settings.BackgroundColor, value, StringComparison.OrdinalIgnoreCase))
            {
                _settingsService.UpdateProperties(s => s.BackgroundColor = value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(BackgroundColorPreviewBrush));
            }
        }
    }

    public Brush BackgroundColorPreviewBrush => ParseColorBrush(BackgroundColor, Colors.Black);

    public int BackgroundOpacity
    {
        get => _settingsService.Settings.BackgroundOpacity;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (_settingsService.Settings.BackgroundOpacity != clamped)
            {
                _settingsService.UpdateProperties(s => s.BackgroundOpacity = clamped);
                OnPropertyChanged();
            }
        }
    }

    public bool IsOledBurnInProtectionEnabled
    {
        get => _settingsService.Settings.IsOledBurnInProtectionEnabled;
        set
        {
            if (_settingsService.Settings.IsOledBurnInProtectionEnabled != value)
            {
                _settingsService.UpdateProperties(s => s.IsOledBurnInProtectionEnabled = value);
                OnPropertyChanged();
            }
        }
    }

    public int PixelShiftDistance
    {
        get => _settingsService.Settings.PixelShiftDistance;
        set
        {
            int clamped = Math.Clamp(value, 1, 15);
            if (_settingsService.Settings.PixelShiftDistance != clamped)
            {
                _settingsService.UpdateProperties(s => s.PixelShiftDistance = clamped);
                OnPropertyChanged();
            }
        }
    }

    public int PixelShiftIntervalMinutes
    {
        get => _settingsService.Settings.PixelShiftIntervalMinutes;
        set
        {
            int clamped = Math.Clamp(value, 1, 30);
            if (_settingsService.Settings.PixelShiftIntervalMinutes != clamped)
            {
                _settingsService.UpdateProperties(s => s.PixelShiftIntervalMinutes = clamped);
                OnPropertyChanged();
            }
        }
    }

    public HotkeyModifierOption SelectedHotkeyModifier
    {
        get
        {
            var mods = _settingsService.Settings.HotkeyModifiers;
            return CachedHotkeyModifiers.FirstOrDefault(m => m.Modifiers == mods)
                   ?? CachedHotkeyModifiers[0];
        }
        set
        {
            if (value != null && _settingsService.Settings.HotkeyModifiers != value.Modifiers)
            {
                _settingsService.UpdateProperties(s => s.HotkeyModifiers = value.Modifiers);
                OnPropertyChanged();
                HotkeyChanged?.Invoke();
            }
        }
    }

    public HotkeyKeyOption SelectedHotkeyKey
    {
        get
        {
            int vk = _settingsService.Settings.HotkeyKey;
            return CachedHotkeyKeys.FirstOrDefault(k => k.VirtualKey == vk)
                   ?? CachedHotkeyKeys.First(k => k.VirtualKey == 0x46);
        }
        set
        {
            if (value != null && _settingsService.Settings.HotkeyKey != value.VirtualKey)
            {
                _settingsService.UpdateProperties(s => s.HotkeyKey = value.VirtualKey);
                OnPropertyChanged();
                HotkeyChanged?.Invoke();
            }
        }
    }

    public CloseActionOption SelectedCloseWindowAction
    {
        get
        {
            var action = _settingsService.Settings.CloseWindowAction;
            return CachedCloseWindowActions.FirstOrDefault(a => a.Action == action)
                   ?? CachedCloseWindowActions[0];
        }
        set
        {
            if (value != null && _settingsService.Settings.CloseWindowAction != value.Action)
            {
                _settingsService.UpdateProperties(s => s.CloseWindowAction = value.Action);
                OnPropertyChanged();
            }
        }
    }

    public void ApplyOverlayVisibility(bool visible)
    {
        if (visible)
            _overlayWindow.Show();
        else
            _overlayWindow.Hide();
    }

    public void ApplyTargetProcess()
    {
        int? pid = null;
        string? processName = null;

        if (SelectedTargetMode == TargetMode.Manual)
        {
            pid = _settingsService.Settings.ManualTargetPid;
            processName = _settingsService.Settings.ManualTargetProcessName;

            if (pid == null && !string.IsNullOrEmpty(processName))
            {
                // Process name fallback: resolve the PID by process name.
                var byName = AvailableProcesses.FirstOrDefault(p =>
                    string.Equals(p.ProcessName, processName, StringComparison.OrdinalIgnoreCase));
                if (byName != null)
                {
                    pid = byName.Pid;
                    _settingsService.UpdateProperties(s => s.ManualTargetPid = pid.Value);
                }
            }
        }

        foreach (var provider in _metricProviders)
        {
            provider.SetTargetProcess(pid, processName);
        }
    }

    public void ToggleOverlayVisibilityFromHotkey()
    {
        IsOverlayVisible = !IsOverlayVisible;
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshAllBindings);
    }

    private void RefreshAllBindings()
    {
        _isSyncing = true;
        try
        {
            SyncSelectedMonitor();
            SyncSelectedProcess();
            OnPropertyChanged(string.Empty);
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void SyncSelectedMonitor()
    {
        var saved = _settingsService.Settings.Monitor;
        MonitorInfo? match = null;

        if (!string.IsNullOrEmpty(saved?.DeviceName))
        {
            match = Monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, saved.DeviceName, StringComparison.OrdinalIgnoreCase));
        }

        match ??= Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors.FirstOrDefault();
        if (match != null)
        {
            SelectedMonitor = match;
            if (string.IsNullOrEmpty(_settingsService.Settings.Monitor?.DeviceName))
            {
                _settingsService.Settings.Monitor = match;
            }
        }
    }

    private void SyncSelectedProcess()
    {
        int? pid = _settingsService.Settings.ManualTargetPid;
        TargetProcessInfo? match = pid.HasValue
            ? AvailableProcesses.FirstOrDefault(p => p.Pid == pid.Value)
            : null;

        // Re-match by process name when the saved PID no longer resolves
        // (e.g., after a game restart).
        if (match == null && !string.IsNullOrEmpty(_settingsService.Settings.ManualTargetProcessName))
        {
            match = AvailableProcesses.FirstOrDefault(p =>
                string.Equals(p.ProcessName, _settingsService.Settings.ManualTargetProcessName, StringComparison.OrdinalIgnoreCase));
        }

        SelectedProcess = match ?? AvailableProcesses.FirstOrDefault();
    }

    private void LoadMonitors()
    {
        Monitors.Clear();
        foreach (Screen screen in Screen.AllScreens)
        {
            Monitors.Add(MonitorInfo.FromScreen(screen));
        }
    }

    private void LoadAvailableProcesses()
    {
        int currentPid = Environment.ProcessId;
        int? previousPid = SelectedProcess?.Pid ?? _settingsService.Settings.ManualTargetPid;

        AvailableProcesses.Clear();
        foreach (var process in System.Diagnostics.Process.GetProcesses().OrderBy(p => p.ProcessName))
        {
            try
            {
                if (process.Id != currentPid &&
                    !string.IsNullOrWhiteSpace(process.MainWindowTitle) &&
                    process.MainWindowHandle != IntPtr.Zero)
                {
                    AvailableProcesses.Add(TargetProcessInfo.FromProcess(process));
                }
            }
            catch
            {
                // Skip processes we can't access
            }
            finally
            {
                process.Dispose();
            }
        }

        _isSyncing = true;
        try
        {
            SelectedProcess = previousPid.HasValue
                ? AvailableProcesses.FirstOrDefault(p => p.Pid == previousPid.Value)
                : AvailableProcesses.FirstOrDefault();
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private static Brush ParseColorBrush(string hex, Color fallback)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color c)
            {
                var b = new SolidColorBrush(c);
                b.Freeze();
                return b;
            }
        }
        catch
        {
            // Fallback on invalid color
        }

        var fb = new SolidColorBrush(fallback);
        fb.Freeze();
        return fb;
    }

    private static string? ShowColorPicker(string currentHex)
    {
        using var dialog = new ColorDialog { FullOpen = true };
        try
        {
            if (ColorConverter.ConvertFromString(currentHex) is Color c)
            {
                dialog.Color = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
            }
        }
        catch
        {
            // Ignore parse error
        }

        if (dialog.ShowDialog() == DialogResult.OK)
        {
            var chosen = dialog.Color;
            return $"#{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}";
        }

        return null;
    }

    [RelayCommand]
    private void PickFontColor()
    {
        string? hex = ShowColorPicker(FontColor);
        if (hex != null)
        {
            FontColor = hex;
        }
    }

    [RelayCommand]
    private void PickBackgroundColor()
    {
        string? hex = ShowColorPicker(BackgroundColor);
        if (hex != null)
        {
            BackgroundColor = hex;
        }
    }

    [RelayCommand]
    private void RefreshProcesses()
    {
        LoadAvailableProcesses();
    }

    [RelayCommand]
    private void ResetToDefaults()
    {
        _settingsService.ResetToDefaults();
        RefreshAllBindings();
        ApplyOverlayVisibility(_settingsService.Settings.IsOverlayVisible);
        ApplyTargetProcess();
        ThemeChanged?.Invoke(_settingsService.Settings.Theme);
        HotkeyChanged?.Invoke();
    }

    public void Dispose()
    {
        _settingsService.SettingsChanged -= OnSettingsChanged;
        GC.SuppressFinalize(this);
    }
}
