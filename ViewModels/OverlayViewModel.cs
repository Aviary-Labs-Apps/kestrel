namespace Kestrel.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Kestrel.Core.Models;
using Kestrel.Metrics;
using Kestrel.Services;

/// <summary>
/// View model for the overlay window.
/// Manages overlay state, positioning, telemetry binding, and appearance settings.
/// </summary>
public partial class OverlayViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly TelemetryEngine _telemetryEngine;

    private System.Timers.Timer? _pixelShiftTimer;
    private int _pixelShiftPhase;
    private bool _isSyncingFromSettings;

    private OverlayAnchor _anchor;
    private int _customOffsetX;
    private int _customOffsetY;
    private int _padding;
    private int _fontSize;
    private FontWeight _fontWeight;
    private FontColorMode _fontColorMode;
    private string _fontColor = "#FFFFFF";
    private int _textOpacity = 100;
    private string _backgroundColor = "#000000";
    private int _backgroundOpacity = 65;
    private bool _isPositionUnlocked;
    private bool _isOverlayVisible;
    private bool _autoHideWhenIdle;
    private bool _showFpsLabel = true;
    private bool _isOledBurnInProtectionEnabled;
    private int _pixelShiftDistance = 3;
    private int _pixelShiftIntervalMinutes = 2;
    private double _pixelShiftOffsetX;
    private double _pixelShiftOffsetY;
    private OverlayLayoutOrientation _layoutOrientation = OverlayLayoutOrientation.Horizontal;
    private bool _showFrametimeSparkline;

    private readonly IFrameTelemetrySource? _frameTelemetrySource;
    private readonly Dictionary<MetricSectionId, OverlaySectionViewModel> _sectionViewModels = new();
    private readonly Dictionary<string, OverlayMetricItemViewModel> _metricItems = new();
    private FrameGraphSeries? _frameGraphSeries;
    private FrameTelemetrySnapshot? _lastSparklineSnapshot;
    private bool _sparklineDirty = true;

    // Sparkline coordinate bounds matching the 64x18 Polyline viewport in OverlayWindow.xaml.
    public const double SparklineWidth = 64.0;
    public const double SparklineHeight = 18.0;

    private SolidColorBrush _backgroundColorBrush = Brushes.Black;
    private SolidColorBrush _fontColorBrush = Brushes.White;

    public OverlayViewModel(SettingsService settingsService, TelemetryEngine telemetryEngine, IFrameTelemetrySource? frameTelemetrySource = null)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _telemetryEngine = telemetryEngine ?? throw new ArgumentNullException(nameof(telemetryEngine));
        _frameTelemetrySource = frameTelemetrySource;

        SyncFromSettings();
        RebuildBrushes();
        ConfigurePixelShiftTimer();

        _telemetryEngine.PropertyChanged += OnTelemetryPropertyChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;

        RebuildSections();
        UpdateFrameSparklines();
    }

    /// <summary>Overlay sections populated from <see cref="AppSettings.Sections"/>.</summary>
    public ObservableCollection<OverlaySectionViewModel> Sections { get; private set; } = new();

    public OverlayAnchor Anchor
    {
        get => _anchor;
        set
        {
            if (SetProperty(ref _anchor, value))
            {
                UpdateSettings(s => s.Anchor = value);
            }
        }
    }

    public int CustomOffsetX
    {
        get => _customOffsetX;
        set
        {
            if (SetProperty(ref _customOffsetX, value))
            {
                UpdateSettings(s => s.CustomOffsetX = value);
            }
        }
    }

    public int CustomOffsetY
    {
        get => _customOffsetY;
        set
        {
            if (SetProperty(ref _customOffsetY, value))
            {
                UpdateSettings(s => s.CustomOffsetY = value);
            }
        }
    }

    public int Padding
    {
        get => _padding;
        set
        {
            int clamped = Math.Clamp(value, 0, 32);
            if (SetProperty(ref _padding, clamped))
            {
                OnPropertyChanged(nameof(OverlayPadding));
                UpdateSettings(s => s.Padding = clamped);
            }
        }
    }

    public Thickness OverlayPadding => new(_padding);

    public int FontSize
    {
        get => _fontSize;
        set
        {
            int clamped = Math.Clamp(value, 12, 48);
            if (SetProperty(ref _fontSize, clamped))
            {
                UpdateSettings(s => s.FontSize = clamped);
            }
        }
    }

    public FontWeight FontWeight
    {
        get => _fontWeight;
        set
        {
            if (SetProperty(ref _fontWeight, value))
            {
                UpdateSettings(s => s.FontWeight = value);
            }
        }
    }

    public FontColorMode FontColorMode
    {
        get => _fontColorMode;
        set
        {
            if (SetProperty(ref _fontColorMode, value))
            {
                RebuildFontBrush();
                UpdateSettings(s => s.FontColorMode = value);
            }
        }
    }

    public string FontColor
    {
        get => _fontColor;
        set
        {
            if (SetProperty(ref _fontColor, value))
            {
                RebuildFontBrush();
                UpdateSettings(s => s.FontColor = value);
            }
        }
    }

    public int TextOpacity
    {
        get => _textOpacity;
        set
        {
            int clamped = Math.Clamp(value, 10, 100);
            if (SetProperty(ref _textOpacity, clamped))
            {
                OnPropertyChanged(nameof(TextOpacityValue));
                UpdateSettings(s => s.TextOpacity = clamped);
            }
        }
    }

    public string BackgroundColor
    {
        get => _backgroundColor;
        set
        {
            if (SetProperty(ref _backgroundColor, value))
            {
                RebuildBackgroundBrush();
                UpdateSettings(s => s.BackgroundColor = value);
            }
        }
    }

    public int BackgroundOpacity
    {
        get => _backgroundOpacity;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (SetProperty(ref _backgroundOpacity, clamped))
            {
                RebuildBackgroundBrush();
                UpdateSettings(s => s.BackgroundOpacity = clamped);
            }
        }
    }

    public bool IsPositionUnlocked
    {
        get => _isPositionUnlocked;
        set
        {
            if (SetProperty(ref _isPositionUnlocked, value))
            {
                UpdateSettings(s => s.IsPositionUnlocked = value);
                OnPropertyChanged(nameof(EffectiveOverlayVisible));
            }
        }
    }

    /// <summary>
    /// Whether auto-hide when idle is enabled (mirrors AppSettings.AutoHideWhenIdle).
    /// </summary>
    public bool AutoHideWhenIdle
    {
        get => _autoHideWhenIdle;
        set
        {
            if (SetProperty(ref _autoHideWhenIdle, value))
            {
                UpdateSettings(s => s.AutoHideWhenIdle = value);
                OnPropertyChanged(nameof(EffectiveOverlayVisible));
            }
        }
    }

    /// <summary>
    /// Manual overlay visibility override (mirrors AppSettings.IsOverlayVisible).
    /// When false, the overlay stays hidden even if frames are active.
    /// </summary>
    public bool IsOverlayVisible
    {
        get => _isOverlayVisible;
        set
        {
            if (SetProperty(ref _isOverlayVisible, value))
            {
                UpdateSettings(s => s.IsOverlayVisible = value);
                OnPropertyChanged(nameof(EffectiveOverlayVisible));
            }
        }
    }

    /// <summary>
    /// Whether the current resolved target has recent non-stale frames and
    /// is not excluded. Read live from the frame telemetry source.
    /// </summary>
    public bool HasActiveTargetFrames => _frameTelemetrySource?.HasActiveTargetFrames ?? false;

    /// <summary>
    /// Effective overlay visibility: the manual override AND
    /// (!AutoHideWhenIdle OR HasActiveTargetFrames OR IsPositionUnlocked).
    /// </summary>
    public bool EffectiveOverlayVisible => IsOverlayVisible && (!AutoHideWhenIdle || HasActiveTargetFrames || IsPositionUnlocked);

    public double PixelShiftOffsetX
    {
        get => _pixelShiftOffsetX;
        set => SetProperty(ref _pixelShiftOffsetX, value);
    }

    public double PixelShiftOffsetY
    {
        get => _pixelShiftOffsetY;
        set => SetProperty(ref _pixelShiftOffsetY, value);
    }

    // Steam-style display: whole numbers, rounded (not truncated) like the Steam counter.
    public string FpsText => Math.Round(_telemetryEngine.GetCurrentValue(MetricIds.FpsAvg)).ToString("0");

    public string UnitText => "FPS";

    public bool ShowFpsLabel
    {
        get => _showFpsLabel;
        set
        {
            if (SetProperty(ref _showFpsLabel, value))
            {
                OnPropertyChanged(nameof(LabelVisibility));
                UpdateSettings(s => s.ShowFpsLabel = value);
            }
        }
    }

    public Visibility LabelVisibility => _showFpsLabel ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Overlay layout orientation (Horizontal or Vertical); mirrors AppSettings.LayoutOrientation.
    /// </summary>
    public OverlayLayoutOrientation LayoutOrientation
    {
        get => _layoutOrientation;
        set
        {
            if (SetProperty(ref _layoutOrientation, value))
            {
                OnPropertyChanged(nameof(PanelOrientation));
                UpdateSettings(s => s.LayoutOrientation = value);
                foreach (var section in Sections)
                {
                    section.LayoutOrientation = value;
                }
            }
        }
    }

    /// <summary>WPF StackPanel orientation matching <see cref="LayoutOrientation"/>.</summary>
    public Orientation PanelOrientation =>
        _layoutOrientation == OverlayLayoutOrientation.Vertical
            ? Orientation.Vertical
            : Orientation.Horizontal;

    /// <summary>
    /// Whether the FPS section renders a frametime sparkline; mirrors AppSettings.ShowFrametimeSparkline.
    /// </summary>
    public bool ShowFrametimeSparkline
    {
        get => _showFrametimeSparkline;
        set
        {
            if (SetProperty(ref _showFrametimeSparkline, value))
            {
                _sparklineDirty = true;
                UpdateSettings(s => s.ShowFrametimeSparkline = value);
                SyncSectionSparklines();
                UpdateFrameSparklines();
            }
        }
    }

    public SolidColorBrush BackgroundColorBrush => _backgroundColorBrush;

    public SolidColorBrush FontColorBrush => _fontColorBrush;

    public double TextOpacityValue => _textOpacity / 100.0;

    private void OnTelemetryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName))
        {
            OnPropertyChanged(nameof(FpsText));
            if (_fontColorMode == FontColorMode.Dynamic)
            {
                RebuildFontBrush();
            }

            foreach (var item in _metricItems.Values)
            {
                ApplyMetricStyle(item, item.SectionId, item.MetricId);
            }

            if (_sectionViewModels.TryGetValue(MetricSectionId.Fps, out var allFpsSection))
            {
                SyncSectionSparkline(allFpsSection);
            }
            UpdateFrameSparklines();
            return;
        }

        // Metric value updates (e.g., fps.avg) refresh the matching metric item.
        if (IsKnownMetricId(e.PropertyName) && _metricItems.TryGetValue(e.PropertyName, out var metricItem))
        {
            MetricSectionId sectionId = ResolveMetricSectionId(e.PropertyName);
            ApplyMetricStyle(metricItem, sectionId, e.PropertyName);

            if (sectionId == MetricSectionId.Fps)
            {
                if (_sectionViewModels.TryGetValue(MetricSectionId.Fps, out var fpsSection))
                {
                    SyncSectionSparkline(fpsSection);
                }
                UpdateFrameSparklines();
            }
        }

        if (e.PropertyName == MetricIds.FpsAvg)
        {
            OnPropertyChanged(nameof(FpsText));
            if (_fontColorMode == FontColorMode.Dynamic)
            {
                RebuildFontBrush();
            }
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_isSyncingFromSettings)
            return;

        SyncFromSettings();
        RebuildBrushes();
        ConfigurePixelShiftTimer();
        RebuildSections();
        UpdateFrameSparklines();
    }

    private void SyncFromSettings()
    {
        var settings = _settingsService.Settings;
        _isSyncingFromSettings = true;
        try
        {
            SetProperty(ref _anchor, settings.Anchor, nameof(Anchor));
            SetProperty(ref _customOffsetX, settings.CustomOffsetX, nameof(CustomOffsetX));
            SetProperty(ref _customOffsetY, settings.CustomOffsetY, nameof(CustomOffsetY));
            if (SetProperty(ref _padding, Math.Clamp(settings.Padding, 0, 32), nameof(Padding)))
            {
                OnPropertyChanged(nameof(OverlayPadding));
            }
            SetProperty(ref _fontSize, Math.Clamp(settings.FontSize, 12, 48), nameof(FontSize));
            SetProperty(ref _fontWeight, settings.FontWeight, nameof(FontWeight));
            SetProperty(ref _fontColorMode, settings.FontColorMode, nameof(FontColorMode));
            SetProperty(ref _fontColor, settings.FontColor, nameof(FontColor));
            if (SetProperty(ref _textOpacity, Math.Clamp(settings.TextOpacity, 10, 100), nameof(TextOpacity)))
            {
                OnPropertyChanged(nameof(TextOpacityValue));
            }
            SetProperty(ref _backgroundColor, settings.BackgroundColor, nameof(BackgroundColor));
            SetProperty(ref _backgroundOpacity, Math.Clamp(settings.BackgroundOpacity, 0, 100), nameof(BackgroundOpacity));
            SetProperty(ref _isPositionUnlocked, settings.IsPositionUnlocked, nameof(IsPositionUnlocked));
            _isOverlayVisible = settings.IsOverlayVisible;
            _autoHideWhenIdle = settings.AutoHideWhenIdle;
            if (SetProperty(ref _showFpsLabel, settings.ShowFpsLabel, nameof(ShowFpsLabel)))
            {
                OnPropertyChanged(nameof(LabelVisibility));
            }
            if (SetProperty(ref _layoutOrientation, settings.LayoutOrientation, nameof(LayoutOrientation)))
            {
                OnPropertyChanged(nameof(PanelOrientation));
            }
            SetProperty(ref _showFrametimeSparkline, settings.ShowFrametimeSparkline, nameof(ShowFrametimeSparkline));
            _isOledBurnInProtectionEnabled = settings.IsOledBurnInProtectionEnabled;
            _pixelShiftDistance = Math.Clamp(settings.PixelShiftDistance, 1, 15);
            _pixelShiftIntervalMinutes = Math.Clamp(settings.PixelShiftIntervalMinutes, 1, 30);
            OnPropertyChanged(nameof(EffectiveOverlayVisible));
        }
        finally
        {
            _isSyncingFromSettings = false;
        }
    }

    private void RebuildBrushes()
    {
        RebuildBackgroundBrush();
        RebuildFontBrush();
    }

    private void RebuildBackgroundBrush()
    {
        Color color = Colors.Black;
        try
        {
            if (ColorConverter.ConvertFromString(_backgroundColor) is Color parsed)
            {
                color = parsed;
            }
        }
        catch
        {
            color = Colors.Black;
        }

        byte alpha = (byte)((_backgroundOpacity * 255) / 100);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        brush.Freeze();
        if (SetProperty(ref _backgroundColorBrush, brush, nameof(BackgroundColorBrush)))
        {
            OnPropertyChanged(nameof(BackgroundColorBrush));
        }
    }

    private void RebuildFontBrush()
    {
        var brush = new SolidColorBrush(GetEffectiveFontColor());
        brush.Freeze();
        if (SetProperty(ref _fontColorBrush, brush, nameof(FontColorBrush)))
        {
            OnPropertyChanged(nameof(FontColorBrush));
        }
    }

    private Color GetEffectiveFontColor()
    {
        if (_fontColorMode != FontColorMode.Dynamic)
        {
            try
            {
                if (ColorConverter.ConvertFromString(_fontColor) is Color parsed)
                {
                    return Color.FromRgb(parsed.R, parsed.G, parsed.B);
                }
            }
            catch
            {
                // Fallback to white on invalid hex string
            }
            return Colors.White;
        }

        double fps = _telemetryEngine.GetCurrentValue(MetricIds.FpsAvg);
        if (fps < 30)
            return Color.FromRgb(255, 69, 58);   // Red (#FF453A)
        if (fps < 60)
            return Color.FromRgb(255, 214, 10);  // Yellow (#FFD60A)
        return Color.FromRgb(50, 215, 75);       // Green (#32D74B)
    }

    private void UpdateSettings(Action<AppSettings> action)
    {
        if (_isSyncingFromSettings)
            return;

        _isSyncingFromSettings = true;
        try
        {
            _settingsService.UpdateProperties(action);
        }
        finally
        {
            _isSyncingFromSettings = false;
        }
    }

    private void ConfigurePixelShiftTimer()
    {
        _pixelShiftTimer?.Stop();
        _pixelShiftTimer?.Dispose();
        _pixelShiftTimer = null;

        if (!_isOledBurnInProtectionEnabled)
        {
            _pixelShiftPhase = 0;
            PixelShiftOffsetX = 0;
            PixelShiftOffsetY = 0;
            return;
        }

        double intervalMs = Math.Max(1, _pixelShiftIntervalMinutes) * 60.0 * 1000.0;
        _pixelShiftTimer = new System.Timers.Timer(intervalMs)
        {
            AutoReset = true
        };
        _pixelShiftTimer.Elapsed += OnPixelShiftTimerElapsed;
        _pixelShiftTimer.Start();
    }

    private void OnPixelShiftTimerElapsed(object? sender, System.Timers.ElapsedEventArgs e)
    {
        double distance = Math.Clamp(_settingsService.Settings.PixelShiftDistance, 1, 15);

        (double X, double Y)[] phases =
        [
            (0d, 0d), (distance, 0d), (distance, distance), (0d, distance),
            (-distance, distance), (-distance, 0d), (-distance, -distance), (0d, -distance)
        ];

        _pixelShiftPhase = (_pixelShiftPhase + 1) % phases.Length;
        var phase = phases[_pixelShiftPhase];

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            PixelShiftOffsetX = phase.X;
            PixelShiftOffsetY = phase.Y;
        });
    }

    /// <summary>
    /// Rebuilds the section view models from <see cref="AppSettings.Sections"/>,
    /// reusing existing metric item instances and re-applying each metric's
    /// effective style (Master / Section / Metric cascade).
    /// </summary>
    private void RebuildSections()
    {
        var settings = _settingsService.Settings;
        var sectionIds = Enum.GetValues<MetricSectionId>()
            .Where(id => settings.Sections == null || settings.Sections.ContainsKey(id))
            .ToList();
        if (sectionIds.Count == 0)
        {
            sectionIds = Enum.GetValues<MetricSectionId>().ToList();
        }

        var rebuilt = new List<OverlaySectionViewModel>();
        foreach (var sectionId in sectionIds)
        {
            var section = _sectionViewModels.TryGetValue(sectionId, out var existing) ? existing : new OverlaySectionViewModel(sectionId, GetSectionTitle(sectionId));
            section.LayoutOrientation = _layoutOrientation;
            _sectionViewModels[sectionId] = section;

            foreach (var metricId in MetricAppearanceModels.GetMetricIdsForSection(sectionId))
            {
                var item = _metricItems.TryGetValue(metricId, out var existingItem) ? existingItem : new OverlayMetricItemViewModel(sectionId, metricId);
                _metricItems[metricId] = item;
                ApplyMetricStyle(item, sectionId, metricId);
                if (!section.Metrics.Contains(item))
                {
                    section.Metrics.Add(item);
                }
            }

            SyncSectionSparkline(section);
            rebuilt.Add(section);
        }

        if (!Sections.SequenceEqual(rebuilt))
        {
            Sections.Clear();
            foreach (var section in rebuilt)
            {
                Sections.Add(section);
            }
        }

        _sparklineDirty = true;
    }

    /// <summary>
    /// Applies the effective appearance for one metric: resolves the style via
    /// <see cref="MetricStyleResolver.ResolveEffectiveStyle"/> and the text color
    /// via <see cref="MetricStyleResolver.ResolveEffectiveTextColor"/>, then pushes
    /// the result through the metric item's <see cref="OverlayMetricItemViewModel.ApplyUpdate"/>
    /// (which only updates properties that actually changed).
    /// </summary>
    private void ApplyMetricStyle(OverlayMetricItemViewModel item, MetricSectionId sectionId, string metricId)
    {
        AppSettings settings = _settingsService.Settings;
        AppearanceStyle style = MetricStyleResolver.ResolveEffectiveStyle(settings, sectionId, metricId);
        ThresholdPolarity polarity = MetricStyleResolver.GetDefaultPolarity(metricId);
        double value = _telemetryEngine.GetCurrentValue(metricId);

        MetricAppearanceConfig? metricConfig = null;
        if (settings.Sections != null &&
            settings.Sections.TryGetValue(sectionId, out var sectionSettings) &&
            sectionSettings != null &&
            sectionSettings.Metrics != null &&
            sectionSettings.Metrics.TryGetValue(metricId, out var config))
        {
            metricConfig = config;
        }

        bool isEnabled = metricConfig?.IsEnabled ?? false;
        bool showLabel = metricConfig?.ShowLabel ?? false;

        item.ApplyUpdate(
            unit: GetMetricUnit(metricId),
            label: showLabel ? GetMetricDisplayName(metricId) : string.Empty,
            formattedValue: FormatMetricValue(metricId, value),
            isVisible: isEnabled,
            showLabel: showLabel,
            fontColor: MetricStyleResolver.ResolveEffectiveTextColor(style, value, polarity),
            textOpacity: style.TextOpacity,
            backgroundColor: style.BackgroundColor,
            showSparkline: metricId == MetricIds.FpsFrametime && isEnabled,
            fontSize: Math.Clamp(settings.FontSize, 12, 48),
            fontWeight: settings.FontWeight,
            backgroundOpacity: style.BackgroundOpacity);
    }

    /// <summary>Syncs the section sparkline flag and pill styling from its child metrics and settings.</summary>
    private void SyncSectionSparkline(OverlaySectionViewModel section)
    {
        bool show = section.Metrics.Any(m => m.ShowSparkline)
            || (section.SectionId == MetricSectionId.Fps && _showFrametimeSparkline);
        section.ApplySparkline(show, null);

        if (section.SectionId == MetricSectionId.Fps)
        {
            AppSettings settings = _settingsService.Settings;
            AppearanceStyle style = MetricStyleResolver.ResolveEffectiveStyle(settings, MetricSectionId.Fps, MetricIds.FpsFrametime);
            double frameTimeMs = _frameTelemetrySource?.CurrentSnapshot?.AverageFrameTimeMs
                ?? _telemetryEngine.GetCurrentValue(MetricIds.FpsFrametime);
            string strokeHex = MetricStyleResolver.ResolveEffectiveTextColor(style, frameTimeMs, ThresholdPolarity.LowerIsBetter);
            section.ApplySparklineStyle(strokeHex, style.TextOpacity, style.BackgroundColor, style.BackgroundOpacity);
        }
    }

    /// <summary>Re-applies <see cref="SyncSectionSparkline"/> to every section.</summary>
    private void SyncSectionSparklines()
    {
        foreach (var section in Sections)
        {
            SyncSectionSparkline(section);
        }
    }

    /// <summary>
    /// Feeds recent frame times from the frame telemetry snapshot into the
    /// <see cref="FrameGraphSeries"/> ring buffer and, when any metric item or
    /// section has a sparkline enabled, updates the sparkline points.
    /// </summary>
    private void UpdateFrameSparklines()
    {
        var snapshot = _frameTelemetrySource?.CurrentSnapshot;
        if (snapshot == null)
        {
            return;
        }

        var frameTimes = snapshot.RecentFrameTimesMs;
        if (frameTimes == null || frameTimes.Count == 0)
        {
            return;
        }

        bool anySparklineTarget = _metricItems.Values.Any(item => item.ShowSparkline) || Sections.Any(section => section.ShowSparkline) || _showFrametimeSparkline;
        if (!anySparklineTarget)
        {
            return;
        }

        if (!_sparklineDirty && ReferenceEquals(snapshot, _lastSparklineSnapshot))
        {
            return;
        }

        _frameGraphSeries ??= new FrameGraphSeries();
        _frameGraphSeries.Clear();
        _frameGraphSeries.AddRange(frameTimes);

        IReadOnlyList<SparklinePoint> points = CopySeriesPoints();

        foreach (var item in _metricItems.Values)
        {
            if (item.ShowSparkline)
            {
                item.ApplyUpdate(sparklinePoints: points);
            }
        }

        foreach (var section in Sections)
        {
            if (section.ShowSparkline)
            {
                section.ApplySparkline(showSparkline: true, sparklinePoints: points);
            }
        }

        _lastSparklineSnapshot = snapshot;
        _sparklineDirty = false;
    }

    /// <summary>Converts the frame graph series into normalized sparkline points.</summary>
    private IReadOnlyList<SparklinePoint> CopySeriesPoints()
    {
        int count = _frameGraphSeries!.Count;
        if (count == 0)
        {
            return Array.Empty<SparklinePoint>();
        }

        var buffer = new SparklinePoint[count];
        _frameGraphSeries.CopyNormalizedPoints(buffer, SparklineWidth, SparklineHeight);
        return buffer;
    }

    private static MetricSectionId ResolveMetricSectionId(string metricId)
    {
        return metricId switch
        {
            MetricIds.FpsAvg or MetricIds.FpsMax or MetricIds.FpsLow1 or MetricIds.FpsLow01 or MetricIds.FpsFrametime => MetricSectionId.Fps,
            MetricIds.CpuLoad or MetricIds.CpuTemp => MetricSectionId.Cpu,
            MetricIds.GpuLoad or MetricIds.GpuTemp => MetricSectionId.Gpu,
            MetricIds.MemVram or MetricIds.MemRam => MetricSectionId.Memory,
            _ => MetricSectionId.Fps
        };
    }

    private static bool IsKnownMetricId(string? metricId)
    {
        return metricId switch
        {
            MetricIds.FpsAvg or MetricIds.FpsMax or MetricIds.FpsLow1 or MetricIds.FpsLow01 or MetricIds.FpsFrametime
                or MetricIds.CpuLoad or MetricIds.CpuTemp or MetricIds.GpuLoad or MetricIds.GpuTemp or MetricIds.MemVram or MetricIds.MemRam => true,
            _ => false
        };
    }

    private static string GetSectionTitle(MetricSectionId sectionId) => sectionId switch
    {
        MetricSectionId.Fps => "FPS",
        MetricSectionId.Cpu => "CPU",
        MetricSectionId.Gpu => "GPU",
        MetricSectionId.Memory => "Memory",
        _ => sectionId.ToString()
    };

    private static string GetMetricDisplayName(string metricId) => metricId switch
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
        _ => metricId
    };

    private static string GetMetricUnit(string metricId) => metricId switch
    {
        MetricIds.FpsAvg or MetricIds.FpsMax or MetricIds.FpsLow1 or MetricIds.FpsLow01 => "FPS",
        MetricIds.FpsFrametime => "ms",
        MetricIds.CpuLoad or MetricIds.GpuLoad => "%",
        MetricIds.CpuTemp or MetricIds.GpuTemp => "°C",
        MetricIds.MemVram or MetricIds.MemRam => "MB",
        _ => string.Empty
    };

    private static string FormatMetricValue(string metricId, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "0";
        }

        switch (metricId)
        {
            case MetricIds.FpsAvg:
            case MetricIds.FpsMax:
            case MetricIds.FpsLow1:
            case MetricIds.FpsLow01:
                return Math.Round(value).ToString("0");
            default:
                return value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public void Dispose()
    {
        _telemetryEngine.PropertyChanged -= OnTelemetryPropertyChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _pixelShiftTimer?.Stop();
        _pixelShiftTimer?.Dispose();
        _pixelShiftTimer = null;
        GC.SuppressFinalize(this);
    }
}
