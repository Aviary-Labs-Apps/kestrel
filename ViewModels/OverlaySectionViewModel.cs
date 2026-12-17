namespace Kestrel.ViewModels;

using System.Collections.ObjectModel;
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

    /// <summary>Visible when at least one child metric is visible.</summary>
    public bool IsVisible => _metrics.Any(m => m.IsVisible);

    public ObservableCollection<OverlayMetricItemViewModel> Metrics => _metrics;

    public bool ShowSparkline
    {
        get => _showSparkline;
        private set => SetProperty(ref _showSparkline, value);
    }

    public IReadOnlyList<SparklinePoint> SparklinePoints => _sparklinePoints;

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
