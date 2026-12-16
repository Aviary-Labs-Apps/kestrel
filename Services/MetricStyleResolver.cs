namespace Kestrel.Services;

using Kestrel.Core.Models;

/// <summary>
/// Pure helpers for the hierarchical appearance cascade (Master -> Section -> Metric)
/// and dynamic threshold text color evaluation.
/// No WPF dependencies: the logic returns style records and hex strings only,
/// so it stays allocation-light and unit-testable without an STA thread.
/// </summary>
public static class MetricStyleResolver
{
    /// <summary>
    /// Resolves the effective <see cref="AppearanceStyle"/> for a metric by walking the cascade:
    /// Level 1: if <c>settings.ControlAllSectionsTogether</c> is true, the master appearance wins.
    /// Level 2: otherwise the section is consulted; a section that defers to the master
    /// (<c>UseMasterStyle</c>) yields the master appearance, a section that overrides its
    /// child metrics (<c>OverrideChildMetrics</c>) yields the section style, and otherwise
    /// the metric's own override (<c>section.Metrics[metricId].Style</c>) is used.
    /// Missing sections/metrics fall back to the master appearance (or a default style).
    /// </summary>
    /// <param name="settings">The application settings.</param>
    /// <param name="section">The metric section id.</param>
    /// <param name="metricId">The metric id.</param>
    public static AppearanceStyle ResolveEffectiveStyle(AppSettings settings, MetricSectionId section, string metricId)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Level 1: master control wins over section and metric styles.
        if (settings.ControlAllSectionsTogether)
        {
            return settings.MasterAppearance ?? CreateDefaultStyle();
        }

        // Level 2: look up the section settings.
        if (settings.Sections == null || !settings.Sections.TryGetValue(section, out var sectionSettings) || sectionSettings == null)
        {
            return settings.MasterAppearance ?? CreateDefaultStyle();
        }

        // The section defers to the master style.
        if (sectionSettings.UseMasterStyle)
        {
            return settings.MasterAppearance ?? CreateDefaultStyle();
        }

        // The section overrides its child metrics (section-wide style).
        if (sectionSettings.OverrideChildMetrics)
        {
            return sectionSettings.Style ?? settings.MasterAppearance ?? CreateDefaultStyle();
        }

        // Level 3: per-metric override.
        if (sectionSettings.Metrics != null && sectionSettings.Metrics.TryGetValue(metricId, out var metricConfig) && metricConfig != null && metricConfig.Style != null)
        {
            return metricConfig.Style;
        }

        // Missing metric key: fall back to the master appearance.
        return settings.MasterAppearance ?? CreateDefaultStyle();
    }

    /// <summary>
    /// Resolves the effective text color for a metric value from an <see cref="AppearanceStyle"/>.
    /// Static styles return the configured font color; dynamic styles evaluate the ordered
    /// threshold breakpoints: for <see cref="ThresholdPolarity.HigherIsBetter"/> values below
    /// the first threshold use band 0, values below the next threshold use the intermediate
    /// band, and values at/above the last threshold use the final band; for
    /// <see cref="ThresholdPolarity.LowerIsBetter"/> the comparison boundaries invert cleanly
    /// (values at/below a threshold are "good"). NaN and infinities are handled without throwing.
    /// </summary>
    /// <param name="style">The appearance style (static or dynamic).</param>
    /// <param name="value">The metric value.</param>
    /// <param name="polarity">The threshold polarity driving the band comparison.</param>
    /// <returns>The hex color for the value's band.</returns>
    public static string ResolveEffectiveTextColor(AppearanceStyle style, double value, ThresholdPolarity polarity)
    {
        ArgumentNullException.ThrowIfNull(style);

        if (style.ColorMode == FontColorMode.Static)
        {
            return string.IsNullOrWhiteSpace(style.FontColor) ? "#FFFFFF" : style.FontColor;
        }

        ColorThresholdConfig thresholdConfig = GetThresholdConfig(style, polarity);
        int bandIndex = 0;

        if (polarity == ThresholdPolarity.HigherIsBetter)
        {
            // Band i (i < thresholds.Count) applies below thresholds[i];
            // the final band applies to values at/above the last threshold.
            foreach (double threshold in thresholdConfig.Thresholds)
            {
                if (value >= threshold)
                {
                    bandIndex++;
                }
                else
                {
                    break;
                }
            }
        }
        else
        {
            // LowerIsBetter inverts cleanly: values at/below a threshold are "good";
            // the final band applies to values above the last threshold.
            foreach (double threshold in thresholdConfig.Thresholds)
            {
                if (value > threshold)
                {
                    bandIndex++;
                }
                else
                {
                    break;
                }
            }
        }

        return thresholdConfig.Colors[bandIndex];
    }

    /// <summary>
    /// Gets the default threshold polarity for a metric id:
    /// fps.avg/fps.max/fps.low1/fps.low01 are HigherIsBetter;
    /// fps.frametime, cpu.*, gpu.*, and mem.* are LowerIsBetter.
    /// </summary>
    /// <param name="metricId">The metric id.</param>
    public static ThresholdPolarity GetDefaultPolarity(string metricId)
        => MetricAppearanceModels.GetDefaultPolarity(metricId);

    private static ColorThresholdConfig GetThresholdConfig(AppearanceStyle style, ThresholdPolarity polarity)
    {
        ColorThresholdConfig? config = style.Thresholds;
        if (config == null || config.Thresholds == null || config.Thresholds.Count == 0 ||
            config.Colors == null || config.Colors.Count < config.Thresholds.Count + 1)
        {
            return ColorThresholdConfig.CreateDefault(polarity);
        }

        return config;
    }

    private static AppearanceStyle CreateDefaultStyle() => MetricAppearanceModels.DefaultMasterStyle();
}
