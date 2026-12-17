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
        private set => SetProperty(ref _label, value);
    }

    public string FormattedValue
    {
        get => _formattedValue;
        private set => SetProperty(ref _formattedValue, value);
    }

    public string Unit
    {
        get => _unit;
        private set => SetProperty(ref _unit, value);
    }

    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>Visibility for the metric item: Visible when the metric is enabled, else Collapsed.</summary>
    public Visibility MetricVisibility => IsVisible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visibility for the metric label: Visible when labels are shown, else Collapsed.</summary>
    public Visibility LabelVisibility => ShowLabel ? Visibility.Visible : Visibility.Collapsed;

    public bool ShowLabel
    {
        get => _showLabel;
        private set => SetProperty(ref _showLabel, value);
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
        System.Windows.FontWeight? fontWeight = null)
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

        if (backgroundColor != null && backgroundColor != _backgroundColor)
        {
            _backgroundColor = backgroundColor;
            BackgroundColorBrush = CreateFrozenBrush(backgroundColor);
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

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // Fallback on unparseable hex.
        }

        var fallback = new SolidColorBrush(Colors.Black);
        fallback.Freeze();
        return fallback;
    }
}
