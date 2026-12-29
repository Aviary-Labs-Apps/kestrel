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
using Kestrel.Metrics;
using Kestrel.Services;
using Kestrel.Views;

public sealed record AnchorOption(string DisplayName, OverlayAnchor Anchor);
public sealed record FontWeightOption(string Name, FontWeight Weight);
public sealed record HotkeyModifierOption(string DisplayName, HotkeyModifier Modifiers);
public sealed record HotkeyKeyOption(string DisplayName, int VirtualKey);
public sealed record CloseActionOption(string DisplayName, CloseWindowAction Action);

/// <summary>
/// File dialog seam for export/import, so tests can inject fakes.
/// </summary>
public interface IFileDialogService
{
    string? ShowSaveFileDialog(string filter);
    string? ShowOpenFileDialog(string filter);
}

/// <summary>
/// Default Win32/WinForms file dialog implementation.
/// </summary>
public sealed class Win32FileDialogService : IFileDialogService
{
    public string? ShowSaveFileDialog(string filter)
    {
        using var dialog = new SaveFileDialog { Filter = filter };
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            return dialog.FileName;
        }
        return null;
    }

    public string? ShowOpenFileDialog(string filter)
    {
        using var dialog = new OpenFileDialog { Filter = filter };
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            return dialog.FileName;
        }
        return null;
    }
}

/// <summary>
/// A single metric section (FPS, CPU, GPU, Memory) in the customization
/// hierarchy: exposes the section-wide override toggle, the section style
/// editor, and the child metric items.
/// </summary>
public partial class SectionSettingsItemViewModel : ObservableObject
{
    private readonly MetricSectionId _sectionId;
    private readonly SectionAppearanceSettings _sectionSettings;
    private readonly AppSettings _settings;
    private readonly SettingsService? _settingsService;
    private readonly ObservableCollection<MetricSettingsItemViewModel> _metrics = new();
    private readonly Action<string, bool>? _onMetricEnabledChanged;
    private readonly Action<string, bool>? _onMetricShowLabelChanged;
    private readonly Action<bool>? _onEnableCpuTemperatureSensorChanged;

    public SectionSettingsItemViewModel(
        MetricSectionId sectionId,
        SectionAppearanceSettings sectionSettings,
        AppSettings settings,
        Action<string, bool>? onMetricEnabledChanged = null,
        Action<string, bool>? onMetricShowLabelChanged = null,
        SettingsService? settingsService = null,
        Action<bool>? onEnableCpuTemperatureSensorChanged = null)
    {
        _sectionId = sectionId;
        _sectionSettings = sectionSettings ?? throw new ArgumentNullException(nameof(sectionSettings));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _onMetricEnabledChanged = onMetricEnabledChanged;
        _onMetricShowLabelChanged = onMetricShowLabelChanged;
        _settingsService = settingsService;
        _onEnableCpuTemperatureSensorChanged = onEnableCpuTemperatureSensorChanged;

        var sectionStyle = _sectionSettings.Style ?? throw new ArgumentNullException(nameof(_sectionSettings.Style));
        SectionStyleEditor = new StyleEditorViewModel(sectionStyle, style => _sectionSettings.Style = style);

        foreach (string metricId in MetricAppearanceModels.GetMetricIdsForSection(_sectionId))
        {
            if (_sectionSettings.Metrics != null && _sectionSettings.Metrics.TryGetValue(metricId, out var config))
            {
                _metrics.Add(new MetricSettingsItemViewModel(metricId, config, _sectionSettings, _settings, onMetricEnabledChanged, onMetricShowLabelChanged));
            }
        }
    }

    public MetricSectionId SectionId => _sectionId;

    public string Title => _sectionId switch
    {
        MetricSectionId.Fps => "FPS",
        MetricSectionId.Cpu => "CPU",
        MetricSectionId.Gpu => "GPU",
        MetricSectionId.Memory => "Memory (VRAM + RAM)",
        _ => _sectionId.ToString()
    };

    /// <summary>Gets a value indicating whether this section is the CPU section (CPU-specific controls are shown only for the CPU section).</summary>
    public bool IsCpuSection => _sectionId == MetricSectionId.Cpu;

    /// <summary>Gets or sets whether the opt-in CPU temperature sensor is enabled.</summary>
    public bool EnableCpuTemperatureSensor
    {
        get => _settings.EnableCpuTemperatureSensor;
        set
        {
            if (_settings.EnableCpuTemperatureSensor == value)
            {
                return;
            }

            _settings.EnableCpuTemperatureSensor = value;
            OnPropertyChanged(nameof(EnableCpuTemperatureSensor));
            if (_onEnableCpuTemperatureSensorChanged is not null)
            {
                _onEnableCpuTemperatureSensorChanged(value);
            }
            else
            {
                _settingsService?.UpdateProperties(s => s.EnableCpuTemperatureSensor = value);
            }
        }
    }

    /// <summary>Visibility for the CPU temperature opt-in controls; visible only in the CPU section.</summary>
    public Visibility CpuTempControlsVisibility => IsCpuSection ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Whether the section overrides its child metrics (mirrors OverrideChildMetrics).</summary>
    public bool ControlSectionTogether
    {
        get => _sectionSettings.OverrideChildMetrics;
        set
        {
            if (_sectionSettings.OverrideChildMetrics == value)
            {
                return;
            }

            _sectionSettings.OverrideChildMetrics = value;
            OnPropertyChanged(nameof(ControlSectionTogether));
            NotifyDerivedEditability();
        }
    }

    /// <summary>Whether the section style override is active: master control is off and the section overrides child metrics.</summary>
    public bool IsSectionStyleActive => !_settings.ControlAllSectionsTogether && ControlSectionTogether;

    /// <summary>The section's style editor (wraps the section appearance style).</summary>
    public StyleEditorViewModel SectionStyleEditor { get; }

    public ObservableCollection<MetricSettingsItemViewModel> Metrics => _metrics;

    public void NotifyDerivedEditability()
    {
        OnPropertyChanged(nameof(IsSectionStyleActive));
        foreach (var metric in _metrics)
        {
            metric.NotifyStyleEditability();
        }
    }
}

/// <summary>
/// A single metric (e.g., fps.avg) in a section: exposes its enabled/label
/// state, its style editor, and style editability derived from the cascade.
/// </summary>
public partial class MetricSettingsItemViewModel : ObservableObject
{
    private readonly string _metricId;
    private readonly SectionAppearanceSettings _sectionSettings;
    private readonly AppSettings _settings;
    private readonly MetricAppearanceConfig _config;
    private readonly Action<string, bool>? _onMetricEnabledChanged;
    private readonly Action<string, bool>? _onMetricShowLabelChanged;

    public MetricSettingsItemViewModel(
        string metricId,
        MetricAppearanceConfig config,
        SectionAppearanceSettings sectionSettings,
        AppSettings settings,
        Action<string, bool>? onMetricEnabledChanged = null,
        Action<string, bool>? onMetricShowLabelChanged = null)
    {
        _metricId = metricId ?? throw new ArgumentNullException(nameof(metricId));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _sectionSettings = sectionSettings ?? throw new ArgumentNullException(nameof(sectionSettings));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _onMetricEnabledChanged = onMetricEnabledChanged;
        _onMetricShowLabelChanged = onMetricShowLabelChanged;

        var metricStyle = _config.Style ?? throw new ArgumentNullException(nameof(_config.Style));
        StyleEditor = new StyleEditorViewModel(metricStyle, style => _config.Style = style);
    }

    public string MetricId => _metricId;

    public string DisplayName => _metricId switch
    {
        MetricIds.FpsAvg => "FPS",
        MetricIds.FpsMax => "Max FPS",
        MetricIds.FpsLow1 => "1% Low",
        MetricIds.FpsLow01 => "0.1% Low",
        MetricIds.FpsFrametime => "Frame Time",
        MetricIds.CpuLoad => "CPU Load",
        MetricIds.CpuTemp => "CPU Temp",
        MetricIds.GpuLoad => "GPU Load",
        MetricIds.GpuTemp => "GPU Temp",
        MetricIds.MemVram => "VRAM",
        MetricIds.MemRam => "RAM",
        _ => _metricId
    };

    /// <summary>Whether the metric is enabled; toggling also syncs the metric provider.</summary>
    public bool IsEnabled
    {
        get => _config.IsEnabled;
        set
        {
            if (_config.IsEnabled == value)
            {
                return;
            }

            _config.IsEnabled = value;
            OnPropertyChanged(nameof(IsEnabled));
            _onMetricEnabledChanged?.Invoke(_metricId, value);
        }
    }

    /// <summary>Whether the metric label is shown.</summary>
    public bool ShowLabel
    {
        get => _config.ShowLabel;
        set
        {
            if (_config.ShowLabel == value)
            {
                return;
            }

            _config.ShowLabel = value;
            OnPropertyChanged(nameof(ShowLabel));

            // Persist the change (and raise SettingsChanged for the overlay)
            // through the MainViewModel sync callback, which suppresses the
            // MainViewModel's own settings-changed rebuild so the section
            // Expanders are not recreated (and collapsed).
            _onMetricShowLabelChanged?.Invoke(_metricId, value);
        }
    }

    /// <summary>The metric's style editor (wraps the metric's own appearance style).</summary>
    public StyleEditorViewModel StyleEditor { get; }

    /// <summary>Whether the metric style editor is editable: master control is off and the section does not override child metrics.</summary>
    public bool IsMetricStyleEditable => !_settings.ControlAllSectionsTogether && !_sectionSettings.OverrideChildMetrics;

    public void NotifyStyleEditability()
    {
        OnPropertyChanged(nameof(IsMetricStyleEditable));
    }
}

/// <summary>
/// Main application view model coordinating all services and settings.
/// </summary>
public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly OverlayWindow _overlayWindow;
    private readonly IEnumerable<IMetricProvider> _metricProviders;
    private readonly IFrameTelemetrySource? _frameTelemetrySource;
    private readonly BenchmarkService _benchmarkService;
    private readonly IFileDialogService _fileDialogService;
    private readonly Func<FeedbackDialog>? _feedbackDialogFactory;
    private readonly Func<AboutDialog>? _aboutDialogFactory;
    private readonly Dictionary<string, IMetricProvider> _providerByMetricId = new();
    private ObservableCollection<SectionSettingsItemViewModel> _sections = new();
    private bool _isSyncing;
    private bool _isUpdatingSettings;
    private OverlayViewModel? _overlayViewModel;
    private EventHandler? _displaySettingsChangedHandler;
    private AppearanceStyle? _masterStyleEditorStyle;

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
    private static readonly OverlayPreset[] CachedPresetValues =
    [
        OverlayPreset.SteamMinimal,
        OverlayPreset.EsportsFpsLows,
        OverlayPreset.FullHardwareHud
    ];
    private static readonly OverlayLayoutOrientation[] CachedLayoutOrientations =
        [OverlayLayoutOrientation.Horizontal, OverlayLayoutOrientation.Vertical];

    public event Action<ApplicationTheme>? ThemeChanged;
    public event Action? HotkeyChanged;

    [ObservableProperty]
    private ObservableCollection<MonitorInfo> _monitors = new();

    [ObservableProperty]
    private OverlayPreset? _selectedPreset;

    [ObservableProperty]
    private string? _statusMessage;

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

    /// <summary>Available overlay preset values for the preset selector.</summary>
    public OverlayPreset[] PresetValues => CachedPresetValues;

    public MainViewModel(
        SettingsService settingsService,
        OverlayWindow overlayWindow,
        StartupService startupService,
        IEnumerable<IMetricProvider> metricProviders,
        IFrameTelemetrySource? frameTelemetrySource = null,
        OverlayViewModel? overlayViewModel = null,
        BenchmarkService? benchmarkService = null,
        IFileDialogService? fileDialogService = null,
        Func<FeedbackDialog>? feedbackDialogFactory = null,
        Func<AboutDialog>? aboutDialogFactory = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _overlayWindow = overlayWindow ?? throw new ArgumentNullException(nameof(overlayWindow));
        _overlayViewModel = overlayViewModel;
        _startupService = startupService ?? throw new ArgumentNullException(nameof(startupService));
        _metricProviders = metricProviders ?? throw new ArgumentNullException(nameof(metricProviders));
        _frameTelemetrySource = frameTelemetrySource;
        _benchmarkService = benchmarkService ?? new BenchmarkService();
        _fileDialogService = fileDialogService ?? new Win32FileDialogService();
        _feedbackDialogFactory = feedbackDialogFactory;
        _aboutDialogFactory = aboutDialogFactory;
        if (_frameTelemetrySource is FpsMetricProvider fpsProvider)
        {
            // Forward exact frame deltas from the shared ETW session into the
            // benchmark capture (no second ETW session).
            fpsProvider.FrameDeltaOccurred += (_, frameTimeMs) => _benchmarkService.RecordFrameDelta(frameTimeMs);
        }
        foreach (var provider in metricProviders)
        {
            if (provider is not null)
            {
                _providerByMetricId[provider.Id] = provider;
            }
        }

        LoadMonitors();
        LoadAvailableProcesses();
        SyncSelectedMonitor();
        SyncSelectedProcess();

        MasterStyleEditor = CreateMasterStyleEditor();
        _masterStyleEditorStyle = _settingsService.Settings.MasterAppearance;
        RebuildSectionsFromSettings();

        _settingsService.SettingsChanged += OnSettingsChanged;

        _displaySettingsChangedHandler = OnDisplaySettingsChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += _displaySettingsChangedHandler;
    }

    /// <summary>Whether all sections are controlled together (master style wins over section and metric styles).</summary>
    public bool ControlAllSectionsTogether
    {
        get => _settingsService.Settings.ControlAllSectionsTogether;
        set
        {
            if (_settingsService.Settings.ControlAllSectionsTogether == value)
            {
                return;
            }

            _settingsService.UpdateProperties(s => s.ControlAllSectionsTogether = value);
            OnPropertyChanged(nameof(ControlAllSectionsTogether));
            foreach (var section in _sections)
            {
                section.NotifyDerivedEditability();
            }
        }
    }

    /// <summary>The global master appearance style editor.</summary>
    public StyleEditorViewModel MasterStyleEditor { get; private set; }

    /// <summary>Overlay layout orientation (Horizontal or Vertical).</summary>
    public OverlayLayoutOrientation LayoutOrientation
    {
        get => _settingsService.Settings.LayoutOrientation;
        set
        {
            if (_settingsService.Settings.LayoutOrientation == value)
            {
                return;
            }

            _settingsService.UpdateProperties(s => s.LayoutOrientation = value);
            OnPropertyChanged();
        }
    }

    /// <summary>Available overlay layout orientation options.</summary>
    public IReadOnlyList<OverlayLayoutOrientation> LayoutOrientations => CachedLayoutOrientations;

    /// <summary>Polling interval in milliseconds (250, 500, or 1000).</summary>
    public int PollingIntervalMs
    {
        get => _settingsService.Settings.PollingIntervalMs;
        set
        {
            if (_settingsService.Settings.PollingIntervalMs == value)
            {
                return;
            }

            _settingsService.UpdateProperties(s => s.PollingIntervalMs = value);
            PropagatePollingInterval(value);
            OnPropertyChanged();
        }
    }

    public IEnumerable<int> PollingIntervals => AppSettings.SupportedPollingIntervals;

    /// <summary>Whether the FPS section renders a frametime sparkline.</summary>
    public bool ShowFrametimeSparkline
    {
        get => _settingsService.Settings.ShowFrametimeSparkline;
        set
        {
            if (_settingsService.Settings.ShowFrametimeSparkline == value)
            {
                return;
            }

            _settingsService.UpdateProperties(s => s.ShowFrametimeSparkline = value);
            OnPropertyChanged();
        }
    }

    /// <summary>The sectioned customization view models (FPS, CPU, GPU, Memory sections).</summary>
    public ObservableCollection<SectionSettingsItemViewModel> Sections => _sections;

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

    /// <summary>Whether auto-hide when idle is enabled (mirrors AppSettings.AutoHideWhenIdle).</summary>
    public bool AutoHideWhenIdle
    {
        get => _settingsService.Settings.AutoHideWhenIdle;
        set
        {
            if (_settingsService.Settings.AutoHideWhenIdle != value)
            {
                _settingsService.UpdateProperties(s => s.AutoHideWhenIdle = value);
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Excluded process entries (mirrors AppSettings.ExcludedProcesses).</summary>
    public List<string> ExcludedProcesses
    {
        get => _settingsService.Settings.ExcludedProcesses ?? new List<string>();
        set
        {
            if (_settingsService.Settings.ExcludedProcesses == value)
            {
                return;
            }

            _settingsService.UpdateProperties(s => s.ExcludedProcesses = value);
            OnPropertyChanged();
        }
    }

    /// <summary>Comma-separated text representation of <see cref="ExcludedProcesses"/>.</summary>
    public string ExcludedProcessesText
    {
        get => string.Join(", ", ExcludedProcesses);
        set
        {
            List<string> parsed = [];
            foreach (string entry in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string name = entry.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^4];
                }

                if (!string.IsNullOrEmpty(name) && !parsed.Contains(name))
                {
                    parsed.Add(name);
                }
            }

            if (!ExcludedProcesses.SequenceEqual(parsed))
            {
                ExcludedProcesses = parsed;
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

    /// <summary>Whether the opt-in CPU temperature sensor is enabled.</summary>
    public bool EnableCpuTemperatureSensor
    {
        get => _settingsService.Settings.EnableCpuTemperatureSensor;
        set
        {
            if (_settingsService.Settings.EnableCpuTemperatureSensor != value)
            {
                _settingsService.UpdateProperties(s => s.EnableCpuTemperatureSensor = value);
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

    /// <summary>Selected modifiers for the benchmark toggle hotkey.</summary>
    public HotkeyModifierOption SelectedBenchmarkHotkeyModifier
    {
        get
        {
            var mods = _settingsService.Settings.BenchmarkHotkeyModifiers;
            return CachedHotkeyModifiers.FirstOrDefault(m => m.Modifiers == mods)
                   ?? CachedHotkeyModifiers[0];
        }
        set
        {
            if (value != null && _settingsService.Settings.BenchmarkHotkeyModifiers != value.Modifiers)
            {
                _settingsService.UpdateProperties(s => s.BenchmarkHotkeyModifiers = value.Modifiers);
                OnPropertyChanged(nameof(SelectedBenchmarkHotkeyModifier));
                HotkeyChanged?.Invoke();
            }
        }
    }

    /// <summary>Selected key for the benchmark toggle hotkey.</summary>
    public HotkeyKeyOption SelectedBenchmarkHotkeyKey
    {
        get
        {
            int vk = _settingsService.Settings.BenchmarkHotkeyKey;
            return CachedHotkeyKeys.FirstOrDefault(k => k.VirtualKey == vk)
                   ?? CachedHotkeyKeys.First(k => k.VirtualKey == 0x46);
        }
        set
        {
            if (value != null && _settingsService.Settings.BenchmarkHotkeyKey != value.VirtualKey)
            {
                _settingsService.UpdateProperties(s => s.BenchmarkHotkeyKey = value.VirtualKey);
                OnPropertyChanged(nameof(SelectedBenchmarkHotkeyKey));
                HotkeyChanged?.Invoke();
            }
        }
    }

    /// <summary>Whether a benchmark capture is in progress.</summary>
    public bool IsBenchmarkCapturing => _benchmarkService.IsCapturing;

    /// <summary>Status text for the last completed benchmark export.</summary>
    public string? LastBenchmarkSummaryText { get; private set; }

    /// <summary>Toggles the benchmark capture (starts when stopped, stops and
    /// exports when capturing). Wired to the benchmark hotkey and the toggle command.</summary>
    [RelayCommand]
    public void ToggleBenchmark()
    {
        if (_benchmarkService.IsCapturing)
        {
            _ = StopBenchmarkAndExportAsync();
        }
        else
        {
            _benchmarkService.StartCapture(null);
            OnPropertyChanged(nameof(IsBenchmarkCapturing));
        }
    }

    private async Task StopBenchmarkAndExportAsync()
    {
        BenchmarkSummary? summary;
        try
        {
            summary = await _benchmarkService.StopCaptureAndExportAsync();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        LastBenchmarkSummaryText = FormatLastSummary(summary);
        OnPropertyChanged(nameof(IsBenchmarkCapturing));
        OnPropertyChanged(nameof(LastBenchmarkSummaryText));
    }

    private static string FormatLastSummary(BenchmarkSummary? summary)
    {
        if (summary is null || summary.FrameCount == 0)
        {
            return "No frames captured.";
        }

        return $"Frames: {summary.FrameCount}, Avg: {summary.AverageFps:0.00} FPS, Max: {summary.MaxFps:0.00} FPS, 1% Low: {summary.OnePercentLowFps:0.00} FPS, 0.1% Low: {summary.PointOnePercentLowFps:0.00} FPS";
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

    /// <summary>Creates a new modal feedback dialog instance (opened via the OpenFeedback command), if wired.</summary>
    public FeedbackDialog? CreateFeedbackDialog() => _feedbackDialogFactory?.Invoke();

    /// <summary>Creates a new modal About dialog instance (opened via the OpenAbout command), if wired.</summary>
    public AboutDialog? CreateAboutDialog() => _aboutDialogFactory?.Invoke();

    public void ApplyOverlayVisibility(bool visible)
    {
        // Route through the OverlayViewModel so the effective (auto-hide aware)
        // visibility drives the OverlayWindow, keeping manual overrides sticky.
        if (_overlayViewModel != null)
        {
            _overlayViewModel.IsOverlayVisible = visible;
            return;
        }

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

    /// <summary>
    /// Applies an overlay preset and immediately refreshes the view model
    /// state (section ViewModels included).
    /// </summary>
    public void ApplyPreset(OverlayPreset preset)
    {
        _settingsService.ApplyPreset(preset);
        RefreshAllBindings();
    }

    public void ToggleOverlayVisibilityFromHotkey()
    {
        IsOverlayVisible = !IsOverlayVisible;
    }

    private StyleEditorViewModel CreateMasterStyleEditor()
    {
        var masterStyle = _settingsService.Settings.MasterAppearance
            ?? throw new ArgumentNullException(nameof(_settingsService.Settings.MasterAppearance));
        return new StyleEditorViewModel(masterStyle, style => _settingsService.UpdateProperties(s => s.MasterAppearance = style));
    }

    private void RebuildSectionsFromSettings()
    {
        var settings = _settingsService.Settings;
        if (settings.Sections == null)
        {
            settings.Sections = MetricAppearanceModels.DefaultSections();
        }

        var sections = new ObservableCollection<SectionSettingsItemViewModel>();
        foreach (MetricSectionId sectionId in Enum.GetValues<MetricSectionId>())
        {
            if (!settings.Sections.TryGetValue(sectionId, out var sectionSettings))
            {
                sectionSettings = MetricAppearanceModels.CreateSection(sectionId);
                settings.Sections[sectionId] = sectionSettings;
            }

            sections.Add(new SectionSettingsItemViewModel(
                sectionId,
                sectionSettings,
                settings,
                SyncMetricProvider,
                SyncMetricShowLabel,
                _settingsService,
                SyncEnableCpuTemperatureSensor));
        }

        // Sync provider enabled state with the (possibly preset-changed) metric configs.
        foreach (var section in sections)
        {
            foreach (var metric in section.Metrics)
            {
                if (_providerByMetricId.TryGetValue(metric.MetricId, out var provider))
                {
                    provider.IsEnabled = metric.IsEnabled;
                }
            }
        }

        _sections = sections;
    }

    private void SyncMetricProvider(string metricId, bool enabled)
    {
        if (_providerByMetricId.TryGetValue(metricId, out var provider))
        {
            provider.IsEnabled = enabled;
        }

        // Persist the change and raise SettingsChanged so OverlayViewModel hides
        // disabled metrics immediately instead of waiting for a telemetry tick
        // (disabled providers are skipped and never emit PropertyChanged).
        // Suppress our own OnSettingsChanged handler so the section Expanders
        // in MainWindow are not rebuilt and collapsed while toggling checkboxes.
        _isUpdatingSettings = true;
        try
        {
            _settingsService.UpdateProperties(s =>
            {
                if (s.Sections == null)
                {
                    return;
                }

                foreach (var section in s.Sections.Values)
                {
                    if (section?.Metrics != null && section.Metrics.TryGetValue(metricId, out var config))
                    {
                        config.IsEnabled = enabled;
                        break;
                    }
                }
            });
        }
        finally
        {
            _isUpdatingSettings = false;
        }
    }

    private void SyncMetricShowLabel(string metricId, bool showLabel)
    {
        // Persist the change and raise SettingsChanged so OverlayViewModel
        // updates the overlay immediately. Suppress our own OnSettingsChanged
        // handler (via _isUpdatingSettings) so the section Expanders in
        // MainWindow are not rebuilt and collapsed while toggling checkboxes.
        _isUpdatingSettings = true;
        try
        {
            _settingsService.UpdateProperties(s =>
            {
                if (s.Sections == null)
                {
                    return;
                }

                foreach (var section in s.Sections.Values)
                {
                    if (section?.Metrics != null && section.Metrics.TryGetValue(metricId, out var config))
                    {
                        config.ShowLabel = showLabel;
                        break;
                    }
                }
            });
        }
        finally
        {
            _isUpdatingSettings = false;
        }
    }

    private void SyncEnableCpuTemperatureSensor(bool enabled)
    {
        // Suppress OnSettingsChanged rebuild so toggling the CPU temperature
        // opt-in checkbox inside the Metrics CPU sub-tab does not replace
        // Sections and jump the nested TabControl back to index 0.
        _isUpdatingSettings = true;
        try
        {
            _settingsService.UpdateProperties(s => s.EnableCpuTemperatureSensor = enabled);
        }
        finally
        {
            _isUpdatingSettings = false;
        }
    }

    private void PropagatePollingInterval(int pollIntervalMs)
    {
        foreach (var provider in _metricProviders.OfType<IPollingIntervalAware>())
        {
            provider.SetPollingInterval(pollIntervalMs);
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_isUpdatingSettings)
        {
            return;
        }

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshAllBindings);
    }

    private void RefreshAllBindings()
    {
        _isSyncing = true;
        try
        {
            SyncSelectedMonitor();
            SyncSelectedProcess();
            RebuildSectionsFromSettings();
            var masterStyle = _settingsService.Settings.MasterAppearance;
            if (!ReferenceEquals(_masterStyleEditorStyle, masterStyle))
            {
                _masterStyleEditorStyle = masterStyle;
                MasterStyleEditor = CreateMasterStyleEditor();
            }
            OnPropertyChanged(string.Empty);
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Display settings changed (monitor plug/unplug or DPI change):
        // reload the monitor list and re-sync the selection on the UI
        // thread.
        Action reload = () =>
        {
            LoadMonitors();
            SyncSelectedMonitor();
        };

        if (System.Windows.Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(reload);
        }
        else
        {
            reload();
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
    private void ResetSessionMax()
    {
        _frameTelemetrySource?.ResetSessionMax();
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

    [RelayCommand]
    private void ApplySelectedPreset()
    {
        if (SelectedPreset is { } preset)
        {
            ApplyPreset(preset);
        }
    }

    [RelayCommand]
    private void ApplySteamMinimalPreset()
    {
        ApplyPreset(OverlayPreset.SteamMinimal);
    }

    [RelayCommand]
    private void ApplyEsportsFpsLowsPreset()
    {
        ApplyPreset(OverlayPreset.EsportsFpsLows);
    }

    [RelayCommand]
    private void ApplyFullHardwareHudPreset()
    {
        ApplyPreset(OverlayPreset.FullHardwareHud);
    }

    [RelayCommand]
    private void ExportSettings()
    {
        string? path = _fileDialogService.ShowSaveFileDialog("Kestrel settings (*.json)|*.json");
        if (path is null)
        {
            return;
        }

        try
        {
            _settingsService.ExportSettings(path);
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void ImportSettings()
    {
        string? path = _fileDialogService.ShowOpenFileDialog("Kestrel settings (*.json)|*.json");
        if (path is null)
        {
            return;
        }

        try
        {
            _settingsService.ImportSettings(path);
            RefreshAllBindings();
        }
        catch (SettingsImportException ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void OpenFeedback()
    {
        if (_feedbackDialogFactory is null)
        {
            return;
        }

        var dialog = _feedbackDialogFactory();
        if (System.Windows.Application.Current?.MainWindow is { } owner && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
    }

    [RelayCommand]
    private void OpenAbout()
    {
        if (_aboutDialogFactory is null)
        {
            return;
        }

        var dialog = _aboutDialogFactory();
        if (System.Windows.Application.Current?.MainWindow is { } owner && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
    }

    public void Dispose()
    {
        if (_displaySettingsChangedHandler is not null)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= _displaySettingsChangedHandler;
            _displaySettingsChangedHandler = null;
        }
        _settingsService.SettingsChanged -= OnSettingsChanged;
        GC.SuppressFinalize(this);
    }
}
