namespace Kestrel.Core.Models;

/// <summary>
/// Metric section identifiers for the hierarchical appearance cascade (Master -> Section -> Metric).
/// </summary>
public enum MetricSectionId
{
    Fps,
    Cpu,
    Gpu,
    Memory
}

/// <summary>
/// Stable metric identifiers (provider keys) used across the appearance models.
/// </summary>
public static class MetricIds
{
    public const string FpsAvg = "fps.avg";
    public const string FpsMax = "fps.max";
    public const string FpsLow1 = "fps.low1";
    public const string FpsLow01 = "fps.low01";
    public const string FpsFrametime = "fps.frametime";
    public const string CpuLoad = "cpu.load";
    public const string CpuTemp = "cpu.temp";
    public const string GpuLoad = "gpu.load";
    public const string GpuTemp = "gpu.temp";
    public const string MemVram = "mem.vram";
    public const string MemRam = "mem.ram";
}

/// <summary>
/// Whether higher metric values are better (e.g., FPS) or lower values are better (e.g., frame time, temps).
/// </summary>
public enum ThresholdPolarity
{
    HigherIsBetter,
    LowerIsBetter
}

/// <summary>
/// A single breakpoint boundary: the band below this threshold uses <see cref="HexColor"/>.
/// Rules must be ordered ascending by <see cref="Threshold"/>.
/// </summary>
public sealed record ThresholdRule(double Threshold, string HexColor);

/// <summary>
/// Ordered color thresholds. The band colors are derived from the ascending <see cref="Thresholds"/>;
/// <see cref="Colors"/> has one more entry than <see cref="Thresholds"/>. Entry <c>i</c> of
/// <see cref="Colors"/> is the color for values below <see cref="Thresholds"/>[i], and the final
/// entry applies to values at/above the last threshold.
/// </summary>
public sealed class ColorThresholdConfig
{
    /// <summary>Ascending breakpoint threshold values.</summary>
    public IReadOnlyList<double> Thresholds { get; set; } = DefaultThresholds;

    /// <summary>Hex colors for the bands; one more entry than <see cref="Thresholds"/>.</summary>
    public IReadOnlyList<string> Colors { get; set; } = DefaultColors;

    /// <summary>Threshold polarity.</summary>
    public ThresholdPolarity Polarity { get; set; } = ThresholdPolarity.HigherIsBetter;

    private static readonly IReadOnlyList<double> DefaultThresholds = new List<double> { 30.0, 60.0 };
    private static readonly IReadOnlyList<string> DefaultColors = new List<string> { "#FF453A", "#FFD60A", "#32D74B" };

    /// <summary>Create the default config for the given polarity.</summary>
    public static ColorThresholdConfig CreateDefault(ThresholdPolarity polarity) => polarity == ThresholdPolarity.LowerIsBetter ? DefaultLowerIsBetter() : DefaultHigherIsBetter();

    /// <summary>Default for <see cref="ThresholdPolarity.HigherIsBetter"/>: below 30 is Low (#FF453A), 30–60 is Mid (#FFD60A), >= 60 is Good (#32D74B).</summary>
    public static ColorThresholdConfig DefaultHigherIsBetter() => new()
    {
        Thresholds = new List<double> { 30.0, 60.0 },
        Colors = new List<string> { "#FF453A", "#FFD60A", "#32D74B" },
        Polarity = ThresholdPolarity.HigherIsBetter
    };

    /// <summary>Default for <see cref="ThresholdPolarity.LowerIsBetter"/>: below 70 is Good (#32D74B), 70–90 is Mid (#FFD60A), >= 90 is High (#FF453A).</summary>
    public static ColorThresholdConfig DefaultLowerIsBetter() => new()
    {
        Thresholds = new List<double> { 70.0, 90.0 },
        Colors = new List<string> { "#32D74B", "#FFD60A", "#FF453A" },
        Polarity = ThresholdPolarity.LowerIsBetter
    };

    /// <summary>Build a config from ordered breakpoint rules plus a final (top-band) color.</summary>
    /// <param name="rules">Ordered ascending by <c>Threshold</c>; <c>HexColor</c> is the color of the band below that threshold.</param>
    /// <param name="polarity">The threshold polarity.</param>
    /// <param name="finalBandColor">Color for values at/above the last threshold.</param>
    public static ColorThresholdConfig FromRules(IEnumerable<ThresholdRule> rules, ThresholdPolarity polarity, string finalBandColor)
    {
        var thresholds = new List<double>();
        var colors = new List<string>();
        foreach (ThresholdRule rule in rules)
        {
            thresholds.Add(rule.Threshold);
            colors.Add(rule.HexColor);
        }

        colors.Add(finalBandColor);
        return new ColorThresholdConfig { Thresholds = thresholds, Colors = colors, Polarity = polarity };
    }
}

/// <summary>
/// Appearance style values shared by the master and per-section/per-metric styles.
/// </summary>
public sealed class AppearanceStyle
{
    /// <summary>Static font color in hex format (#RRGGBB).</summary>
    public string FontColor { get; set; } = "#FFFFFF";

    /// <summary>Text opacity (10-100, default 100).</summary>
    public int TextOpacity { get; set; } = 100;

    /// <summary>Background color in hex format (#RRGGBB).</summary>
    public string BackgroundColor { get; set; } = "#000000";

    /// <summary>Background opacity (0-100, default 65).</summary>
    public int BackgroundOpacity { get; set; } = 65;

    /// <summary>Font color mode: Static or Dynamic (based on thresholds).</summary>
    public FontColorMode ColorMode { get; set; } = FontColorMode.Static;

    /// <summary>Threshold color config used in Dynamic mode.</summary>
    public ColorThresholdConfig Thresholds { get; set; } = ColorThresholdConfig.DefaultHigherIsBetter();
}

/// <summary>
/// Per-metric appearance settings (enabled state, label visibility, style).
/// </summary>
public sealed class MetricAppearanceConfig
{
    /// <summary>Whether the metric is enabled.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>Whether the metric's label is shown.</summary>
    public bool ShowLabel { get; set; }

    /// <summary>Style applied to the metric when it is not covered by a section/master override.</summary>
    public AppearanceStyle Style { get; set; } = new AppearanceStyle();
}

/// <summary>
/// Per-section appearance settings: style inheritance flags plus per-metric overrides.
/// </summary>
public sealed class SectionAppearanceSettings
{
    /// <summary>Whether the section defers to the master style.</summary>
    public bool UseMasterStyle { get; set; } = true;

    /// <summary>Whether the section overrides its child metrics' style inheritance.</summary>
    public bool OverrideChildMetrics { get; set; } = true;

    /// <summary>Style applied when the section overrides the master style.</summary>
    public AppearanceStyle Style { get; set; } = new AppearanceStyle();

    /// <summary>Per-metric appearance configs keyed by metric id.</summary>
    public Dictionary<string, MetricAppearanceConfig> Metrics { get; set; } = new Dictionary<string, MetricAppearanceConfig>();
}

/// <summary>
/// Factory/helper methods for the hierarchical appearance models.
/// </summary>
public static class MetricAppearanceModels
{
    private static readonly Dictionary<MetricSectionId, string[]> SectionMetricIds = new Dictionary<MetricSectionId, string[]>
    {
        [MetricSectionId.Fps] = new[] { MetricIds.FpsAvg, MetricIds.FpsMax, MetricIds.FpsLow1, MetricIds.FpsLow01, MetricIds.FpsFrametime },
        [MetricSectionId.Cpu] = new[] { MetricIds.CpuLoad, MetricIds.CpuTemp },
        [MetricSectionId.Gpu] = new[] { MetricIds.GpuLoad, MetricIds.GpuTemp },
        [MetricSectionId.Memory] = new[] { MetricIds.MemVram, MetricIds.MemRam }
    };

    /// <summary>Gets the metric ids belonging to a section.</summary>
    public static IReadOnlyList<string> GetMetricIdsForSection(MetricSectionId section)
        => SectionMetricIds.TryGetValue(section, out var ids) ? ids : Array.Empty<string>();

    /// <summary>Gets the default polarity for a metric id.</summary>
    public static ThresholdPolarity GetDefaultPolarity(string metricId)
    {
        switch (metricId)
        {
            case MetricIds.FpsAvg:
            case MetricIds.FpsMax:
            case MetricIds.FpsLow1:
            case MetricIds.FpsLow01:
                return ThresholdPolarity.HigherIsBetter;
            default:
                return ThresholdPolarity.LowerIsBetter;
        }
    }

    /// <summary>Gets the default threshold config for a metric id.</summary>
    public static ColorThresholdConfig DefaultThresholdConfigForMetric(string metricId)
        => ColorThresholdConfig.CreateDefault(GetDefaultPolarity(metricId));

    /// <summary>Creates a default master appearance style.</summary>
    public static AppearanceStyle DefaultMasterStyle() => new();

    /// <summary>Creates default sections covering all metric sections and metric ids.</summary>
    public static Dictionary<MetricSectionId, SectionAppearanceSettings> DefaultSections()
    {
        var sections = new Dictionary<MetricSectionId, SectionAppearanceSettings>();
        foreach (MetricSectionId section in Enum.GetValues<MetricSectionId>())
        {
            sections[section] = CreateSection(section);
        }

        return sections;
    }

    /// <summary>Creates a fresh section appearance settings for the given section.</summary>
    public static SectionAppearanceSettings CreateSection(MetricSectionId section)
    {
        var settings = new SectionAppearanceSettings();
        settings.Style = new AppearanceStyle();
        settings.Metrics = new Dictionary<string, MetricAppearanceConfig>();
        foreach (string metricId in GetMetricIdsForSection(section))
        {
            settings.Metrics[metricId] = CreateMetricConfig(metricId);
        }

        return settings;
    }

    /// <summary>Creates a metric appearance config for the given metric id.</summary>
    /// <param name="metricId">The metric id.</param>
    /// <remarks><c>fps.avg</c> is enabled by default; other metrics are ready but disabled.
    /// Every metric defaults to showing its label.</remarks>
    public static MetricAppearanceConfig CreateMetricConfig(string metricId)
    {
        bool isPrimary = metricId == MetricIds.FpsAvg;
        return new MetricAppearanceConfig
        {
            IsEnabled = isPrimary,
            ShowLabel = true,
            Style = new AppearanceStyle()
        };
    }
}
