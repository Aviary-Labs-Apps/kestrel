namespace Kestrel.ViewModels;

using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Kestrel.Core.Models;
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
    private bool _showFpsLabel = true;
    private bool _isOledBurnInProtectionEnabled;
    private int _pixelShiftDistance = 3;
    private int _pixelShiftIntervalMinutes = 2;
    private double _pixelShiftOffsetX;
    private double _pixelShiftOffsetY;

    private SolidColorBrush _backgroundColorBrush = Brushes.Black;
    private SolidColorBrush _fontColorBrush = Brushes.White;

    public OverlayViewModel(SettingsService settingsService, TelemetryEngine telemetryEngine)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _telemetryEngine = telemetryEngine ?? throw new ArgumentNullException(nameof(telemetryEngine));

        SyncFromSettings();
        RebuildBrushes();
        ConfigurePixelShiftTimer();

        _telemetryEngine.PropertyChanged += OnTelemetryPropertyChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
    }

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
            }
        }
    }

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

    public SolidColorBrush BackgroundColorBrush => _backgroundColorBrush;

    public SolidColorBrush FontColorBrush => _fontColorBrush;

    public double TextOpacityValue => _textOpacity / 100.0;

    private void OnTelemetryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == MetricIds.FpsAvg)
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
            if (SetProperty(ref _showFpsLabel, settings.ShowFpsLabel, nameof(ShowFpsLabel)))
            {
                OnPropertyChanged(nameof(LabelVisibility));
            }
            _isOledBurnInProtectionEnabled = settings.IsOledBurnInProtectionEnabled;
            _pixelShiftDistance = Math.Clamp(settings.PixelShiftDistance, 1, 15);
            _pixelShiftIntervalMinutes = Math.Clamp(settings.PixelShiftIntervalMinutes, 1, 30);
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
