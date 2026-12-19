namespace Kestrel.ViewModels;

using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Kestrel.Core.Models;

/// <summary>
/// A single overlay metric item: one metric of a section, with display text,
/// visibility, and the resolved appearance cascade (brushes, opacity).
/// </summary>
public partial class OverlayMetricItemViewModel : ObservableObject
{
    private readonly MetricSectionId _sectionId;
    private readonly string _metricId;

    private string _label = string.Empty;
    private string _formattedValue = string.Empty;
    private string _unit = string.Empty;
    private bool _isVisible = true;
    private bool _showLabel = true;
    private int _textOpacity = 100;
    private string _fontColor = "#FFFFFF";
    private string _backgroundColor = "#000000";
    private int _backgroundOpacity = 100;
    private bool _showSparkline;
    private IReadOnlyList<SparklinePoint> _sparklinePoints = Array.Empty<SparklinePoint>();
    private int _fontSize = 18;
    private System.Windows.FontWeight _fontWeight = System.Windows.FontWeight.FromOpenTypeWeight(600);

    private SolidColorBrush _fontColorBrush = CreateFrozenBrush("#FFFFFF");
    private SolidColorBrush _backgroundColorBrush = CreateFrozenBrush("#000000");

    public OverlayMetricItemViewModel(MetricSectionId sectionId, string metricId)
    {
        _sectionId = sectionId;
        _metricId = metricId;
    }

    public MetricSectionId SectionId => _sectionId;

    public string MetricId => _metricId;

    public string Label
    {
        get => _label;
        private set
        {
            if (SetProperty(ref _label, value))
            {
                OnPropertyChanged(nameof(UnitVisibility));
            }
        }
    }

    public string FormattedValue
    {
        get => _formattedValue;
        private set => SetProperty(ref _formattedValue, value);
    }

    public string Unit
    {
        get => _unit;
        private set
        {
            if (SetProperty(ref _unit, value))
            {
                OnPropertyChanged(nameof(UnitVisibility));
            }
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        private set
        {
            if (SetProperty(ref _isVisible, value))
            {
                OnPropertyChanged(nameof(MetricVisibility));
            }
        }
    }

    /// <summary>Visibility for the metric item: Visible when the metric is enabled, else Collapsed.</summary>
    public Visibility MetricVisibility => IsVisible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visibility for the metric label: Visible when labels are shown, else Collapsed.</summary>
    public Visibility LabelVisibility => ShowLabel ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Visibility for the metric unit: Collapsed when empty, redundant with the visible
    /// label (for example "FPS" label + "FPS" unit, "Max FPS" + "FPS", or "1% Low" + "FPS"),
    /// or always redundant for the fps count metrics (fps.avg, fps.max, fps.low1,
    /// fps.low01) so that hiding the label leaves only the number (no trailing "FPS").
    /// Non-FPS metrics keep their unit visible even when <see cref="ShowLabel"/> is false.
    /// </summary>
    public Visibility UnitVisibility =>
        string.IsNullOrEmpty(_unit) || IsRedundantUnitWithLabel() || IsRedundantWithVisibleLabel()
            ? Visibility.Collapsed
            : Visibility.Visible;

    /// <summary>
    /// Whether the unit duplicates the visible label text: the unit equals the label,
    /// or the label ends with the unit (only relevant when labels are shown).
    /// </summary>
    private bool IsRedundantWithVisibleLabel() =>
        _showLabel &&
        (string.Equals(_label, _unit, StringComparison.OrdinalIgnoreCase) ||
         _label.EndsWith(" " + _unit, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether this metric's unit duplicates information already conveyed by the metric's
    /// display label even though the label text does not contain the unit: the fps count
    /// metrics (fps.avg, fps.max, fps.low1, fps.low01) identify the FPS unit through the
    /// metric identity even though their display names ("1% Low", "0.1% Low") omit it.
    /// For these metrics the unit is always collapsed: when the label is hidden,
    /// only the number renders (no trailing "FPS").
    /// </summary>
    private bool IsRedundantUnitWithLabel() => MetricId is MetricIds.FpsAvg or MetricIds.FpsMax or MetricIds.FpsLow1 or MetricIds.FpsLow01;

    public bool ShowLabel
    {
        get => _showLabel;
        private set
        {
            if (SetProperty(ref _showLabel, value))
            {
                OnPropertyChanged(nameof(LabelVisibility));
                OnPropertyChanged(nameof(UnitVisibility));
            }
        }
    }

    public SolidColorBrush FontColorBrush
    {
        get => _fontColorBrush;
        private set => SetProperty(ref _fontColorBrush, value);
    }

    public SolidColorBrush BackgroundColorBrush
    {
        get => _backgroundColorBrush;
        private set => SetProperty(ref _backgroundColorBrush, value);
    }

    /// <summary>Text opacity as a 0..1 fraction (from the configured percent).</summary>
    public double TextOpacityValue => _textOpacity / 100.0;

    /// <summary>Font size (from the overlay settings cascade).</summary>
    public int FontSize
    {
        get => _fontSize;
        private set => SetProperty(ref _fontSize, value);
    }

    /// <summary>Font weight (from the overlay settings cascade).</summary>
    public System.Windows.FontWeight FontWeight
    {
        get => _fontWeight;
        private set => SetProperty(ref _fontWeight, value);
    }

    public bool ShowSparkline
    {
        get => _showSparkline;
        private set => SetProperty(ref _showSparkline, value);
    }

    public IReadOnlyList<SparklinePoint> SparklinePoints => _sparklinePoints;

    /// <summary>
    /// Applies a metric item update. Only properties whose incoming value differs
    /// from the current value are updated, and frozen brushes are recreated only
    /// when the underlying color actually changes (minimizing UI allocations at
    /// high polling rates). A null parameter means "leave unchanged".
    /// </summary>
    public void ApplyUpdate(
        string? label = null,
        string? formattedValue = null,
        bool? isVisible = null,
        bool? showLabel = null,
        string? unit = null,
        string? fontColor = null,
        int? textOpacity = null,
        string? backgroundColor = null,
        bool? showSparkline = null,
        IReadOnlyList<SparklinePoint>? sparklinePoints = null,
        int? fontSize = null,
        System.Windows.FontWeight? fontWeight = null,
        int? backgroundOpacity = null)
    {
        if (label != null && label != _label)
        {
            Label = label;
        }

        if (formattedValue != null && formattedValue != _formattedValue)
        {
            FormattedValue = formattedValue;
        }

        if (isVisible.HasValue && isVisible.Value != _isVisible)
        {
            IsVisible = isVisible.Value;
        }

        if (showLabel.HasValue && showLabel.Value != _showLabel)
        {
            ShowLabel = showLabel.Value;
        }

        if (unit != null && unit != _unit)
        {
            Unit = unit;
        }

        if (fontColor != null && fontColor != _fontColor)
        {
            _fontColor = fontColor;
            FontColorBrush = CreateFrozenBrush(fontColor);
        }

        if (textOpacity.HasValue && textOpacity.Value != _textOpacity)
        {
            _textOpacity = Math.Clamp(textOpacity.Value, 0, 100);
            OnPropertyChanged(nameof(TextOpacityValue));
        }

        bool backgroundChanged = false;
        if (backgroundColor != null && backgroundColor != _backgroundColor)
        {
            _backgroundColor = backgroundColor;
            backgroundChanged = true;
        }

        if (backgroundOpacity.HasValue)
        {
            int clampedBgOpacity = Math.Clamp(backgroundOpacity.Value, 0, 100);
            if (clampedBgOpacity != _backgroundOpacity)
            {
                _backgroundOpacity = clampedBgOpacity;
                backgroundChanged = true;
            }
        }

        if (backgroundChanged)
        {
            BackgroundColorBrush = CreateFrozenBrush(_backgroundColor, _backgroundOpacity);
        }

        if (showSparkline.HasValue && showSparkline.Value != _showSparkline)
        {
            ShowSparkline = showSparkline.Value;
        }

        if (sparklinePoints != null && !sparklinePoints.SequenceEqual(_sparklinePoints))
        {
            _sparklinePoints = sparklinePoints;
            OnPropertyChanged(nameof(SparklinePoints));
        }

        if (fontSize.HasValue && fontSize.Value != _fontSize)
        {
            _fontSize = fontSize.Value;
            OnPropertyChanged(nameof(FontSize));
        }

        if (fontWeight.HasValue && fontWeight.Value != _fontWeight)
        {
            _fontWeight = fontWeight.Value;
            OnPropertyChanged(nameof(FontWeight));
        }
    }

    internal static SolidColorBrush CreateFrozenBrush(string hex, int opacity = 100)
    {
        byte alpha = (byte)((Math.Clamp(opacity, 0, 100) * 255) / 100);
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color color)
            {
                var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // Fallback on unparseable hex.
        }

        var fallback = new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0));
        fallback.Freeze();
        return fallback;
    }
}
