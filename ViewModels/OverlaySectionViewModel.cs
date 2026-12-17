namespace Kestrel.ViewModels;

using System.Collections.ObjectModel;
using System.Windows;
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
    private bool _showSparkline;
    private IReadOnlyList<SparklinePoint> _sparklinePoints = Array.Empty<SparklinePoint>();

    public OverlaySectionViewModel(MetricSectionId sectionId, string title)
    {
        _sectionId = sectionId;
        _title = title;
    }

    public MetricSectionId SectionId => _sectionId;

    public string Title => _title;

    /// <summary>Layout orientation for the section metric list (mirrors the overlay layout setting).</summary>
    public OverlayLayoutOrientation LayoutOrientation
    {
        get => _layoutOrientation;
        set => SetProperty(ref _layoutOrientation, value);
    }

    /// <summary>Visible when at least one child metric is visible.</summary>
    public bool IsVisible => _metrics.Any(m => m.IsVisible);

    /// <summary>Visibility for the section: Visible when any metric is visible, else Collapsed.</summary>
    public Visibility SectionVisibility => IsVisible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Visibility for the section sparkline: Visible when the sparkline is shown, else Collapsed.</summary>
    public Visibility SparklineVisibility => ShowSparkline ? Visibility.Visible : Visibility.Collapsed;

    public ObservableCollection<OverlayMetricItemViewModel> Metrics => _metrics;

    public bool ShowSparkline
    {
        get => _showSparkline;
        private set => SetProperty(ref _showSparkline, value);
    }

    public IReadOnlyList<SparklinePoint> SparklinePoints => _sparklinePoints;

    /// <summary>
    /// Sparkline points as a <see cref="System.Windows.Media.PointCollection"/> so they can
    /// be bound directly to <see cref="System.Windows.Controls.Polyline.Points"/>.
    /// </summary>
    public System.Windows.Media.PointCollection SparklinePointsCollection
    {
        get
        {
            var collection = new System.Windows.Media.PointCollection();
            if (_sparklinePoints != null)
            {
                foreach (SparklinePoint point in _sparklinePoints)
                {
                    collection.Add(new System.Windows.Point(point.X, point.Y));
                }
            }

            return collection;
        }
    }

    /// <summary>
    /// Applies the section sparkline state: only updates <see cref="ShowSparkline"/>
    /// when it actually changes, and only replaces <see cref="SparklinePoints"/>
    /// when the points differ.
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
            OnPropertyChanged(nameof(SparklinePoints));
        }
    }
}
