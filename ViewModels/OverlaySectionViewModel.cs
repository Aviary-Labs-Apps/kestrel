namespace Kestrel.ViewModels;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Kestrel.Core.Models;

/// <summary>
/// A single overlay section: a titled collection of metric items, plus the
/// optional section-level sparkline (shown when at least one child metric has
/// a sparkline enabled).
/// </summary>
public partial class OverlaySectionViewModel : ObservableObject
{
    private readonly MetricSectionId _sectionId;
    private readonly string _title;
    private OverlayLayoutOrientation _layoutOrientation = OverlayLayoutOrientation.Horizontal;

    private readonly ObservableCollection<OverlayMetricItemViewModel> _metrics = new();
    private bool _isVisible;
    private bool _showSparkline;
    private IReadOnlyList<SparklinePoint> _sparklinePoints = Array.Empty<SparklinePoint>();
    private PointCollection _sparklinePointsCollection = CreateFrozenPointCollection(Array.Empty<SparklinePoint>());
    private string _sparklineFontColor = "#FFFFFF";
    private int _sparklineTextOpacity = 100;
    private string _sparklineBackgroundColor = "#000000";
    private int _sparklineBackgroundOpacity = 65;
    private SolidColorBrush _sparklineStrokeBrush = OverlayMetricItemViewModel.CreateFrozenBrush("#FFFFFF", 100);
    private SolidColorBrush _sparklineBackgroundBrush = OverlayMetricItemViewModel.CreateFrozenBrush("#000000", 65);

    public OverlaySectionViewModel(MetricSectionId sectionId, string title)
    {
        _sectionId = sectionId;
        _title = title;
        _metrics.CollectionChanged += OnMetricsCollectionChanged;
    }

    public MetricSectionId SectionId => _sectionId;

    public string Title => _title;

    /// <summary>Layout orientation for the section metric list (mirrors the overlay layout setting).</summary>
    public OverlayLayoutOrientation LayoutOrientation
    {
        get => _layoutOrientation;
        set
        {
            if (SetProperty(ref _layoutOrientation, value))
            {
                OnPropertyChanged(nameof(PanelOrientation));
            }
        }
    }

    /// <summary>WPF StackPanel orientation matching <see cref="LayoutOrientation"/>.</summary>
    public Orientation PanelOrientation =>
        _layoutOrientation == OverlayLayoutOrientation.Vertical
            ? Orientation.Vertical
            : Orientation.Horizontal;

    /// <summary>Visible when at least one child metric is visible.</summary>
    public bool IsVisible => _isVisible;

    /// <summary>Visibility for the section: Visible when any metric is visible, else Collapsed.</summary>
    public Visibility SectionVisibility => _isVisible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visibility for the section sparkline: Visible when the sparkline is shown, else Collapsed.</summary>
    public Visibility SparklineVisibility => _showSparkline ? Visibility.Visible : Visibility.Collapsed;

    public ObservableCollection<OverlayMetricItemViewModel> Metrics => _metrics;

    public bool ShowSparkline
    {
        get => _showSparkline;
        private set
        {
            if (SetProperty(ref _showSparkline, value))
            {
                OnPropertyChanged(nameof(SparklineVisibility));
            }
        }
    }

    public IReadOnlyList<SparklinePoint> SparklinePoints => _sparklinePoints;

    /// <summary>
    /// Frozen sparkline points as a <see cref="PointCollection"/> so they can
    /// be bound directly to <see cref="System.Windows.Shapes.Polyline.Points"/>.
    /// </summary>
    public PointCollection SparklinePointsCollection => _sparklinePointsCollection;

    /// <summary>Frozen stroke brush for the section sparkline.</summary>
    public SolidColorBrush SparklineStrokeBrush
    {
        get => _sparklineStrokeBrush;
        private set => SetProperty(ref _sparklineStrokeBrush, value);
    }

    /// <summary>Frozen background brush for the section sparkline pill.</summary>
    public SolidColorBrush SparklineBackgroundBrush
    {
        get => _sparklineBackgroundBrush;
        private set => SetProperty(ref _sparklineBackgroundBrush, value);
    }

    /// <summary>Sparkline stroke opacity as a 0..1 fraction.</summary>
    public double SparklineTextOpacity => _sparklineTextOpacity / 100.0;

    /// <summary>
    /// Applies the section sparkline state: only updates <see cref="ShowSparkline"/>
    /// when it actually changes, and only replaces <see cref="SparklinePoints"/> and
    /// <see cref="SparklinePointsCollection"/> when the points differ.
    /// </summary>
    public void ApplySparkline(bool showSparkline, IReadOnlyList<SparklinePoint>? sparklinePoints)
    {
        if (showSparkline != _showSparkline)
        {
            ShowSparkline = showSparkline;
        }

        if (sparklinePoints != null && !sparklinePoints.SequenceEqual(_sparklinePoints))
        {
            _sparklinePoints = sparklinePoints;
            _sparklinePointsCollection = CreateFrozenPointCollection(sparklinePoints);
            OnPropertyChanged(nameof(SparklinePoints));
            OnPropertyChanged(nameof(SparklinePointsCollection));
        }
    }

    /// <summary>
    /// Applies resolved appearance styling to the section's sparkline pill without recreating
    /// frozen brushes when the underlying values have not changed.
    /// </summary>
    public void ApplySparklineStyle(string fontColor, int textOpacity, string backgroundColor, int backgroundOpacity)
    {
        if (fontColor != _sparklineFontColor)
        {
            _sparklineFontColor = fontColor;
            SparklineStrokeBrush = OverlayMetricItemViewModel.CreateFrozenBrush(fontColor, 100);
        }

        int clampedTextOpacity = Math.Clamp(textOpacity, 0, 100);
        if (clampedTextOpacity != _sparklineTextOpacity)
        {
            _sparklineTextOpacity = clampedTextOpacity;
            OnPropertyChanged(nameof(SparklineTextOpacity));
        }

        int clampedBgOpacity = Math.Clamp(backgroundOpacity, 0, 100);
        if (backgroundColor != _sparklineBackgroundColor || clampedBgOpacity != _sparklineBackgroundOpacity)
        {
            _sparklineBackgroundColor = backgroundColor;
            _sparklineBackgroundOpacity = clampedBgOpacity;
            SparklineBackgroundBrush = OverlayMetricItemViewModel.CreateFrozenBrush(backgroundColor, clampedBgOpacity);
        }
    }

    private void OnMetricsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (OverlayMetricItemViewModel item in e.OldItems)
            {
                item.PropertyChanged -= OnMetricPropertyChanged;
            }
        }

        if (e.NewItems != null)
        {
            foreach (OverlayMetricItemViewModel item in e.NewItems)
            {
                item.PropertyChanged += OnMetricPropertyChanged;
            }
        }

        UpdateVisibility();
    }

    private void OnMetricPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OverlayMetricItemViewModel.IsVisible))
        {
            UpdateVisibility();
        }
    }

    private void UpdateVisibility()
    {
        bool anyVisible = _metrics.Any(m => m.IsVisible);
        if (anyVisible != _isVisible)
        {
            _isVisible = anyVisible;
            OnPropertyChanged(nameof(IsVisible));
            OnPropertyChanged(nameof(SectionVisibility));
        }
    }

    private static PointCollection CreateFrozenPointCollection(IReadOnlyList<SparklinePoint> points)
    {
        var collection = new PointCollection(points.Count);
        foreach (SparklinePoint point in points)
        {
            collection.Add(new Point(point.X, point.Y));
        }

        collection.Freeze();
        return collection;
    }
}
