namespace Kestrel.Core.Models;

using System.Text.Json.Serialization;

/// <summary>
/// Application settings model with strongly-typed configuration.
/// Properties support live notifications and persist to %AppData%\Kestrel\settings.json.
/// </summary>
public class AppSettings
{
    /// <summary>Default polling interval in milliseconds (1000).</summary>
    public const int DefaultPollingIntervalMs = 1000;

    /// <summary>Supported polling intervals in milliseconds.</summary>
    public static readonly int[] SupportedPollingIntervals = { 250, 500, 1000 };

    private int _pollingIntervalMs = DefaultPollingIntervalMs;

    /// <summary>
    /// Application theme (Dark, Light, System).
    /// </summary>
    public ApplicationTheme Theme { get; set; } = ApplicationTheme.Dark;

    /// <summary>
    /// Monitor selection for overlay placement.
    /// </summary>
    public MonitorInfo Monitor { get; set; } = new MonitorInfo();

    /// <summary>
    /// Overlay anchor position on the selected monitor.
    /// </summary>
    public OverlayAnchor Anchor { get; set; } = OverlayAnchor.TopLeft;

    /// <summary>
    /// Custom X offset (relative to anchor) in pixels.
    /// </summary>
    public int CustomOffsetX { get; set; } = 0;

    /// <summary>
    /// Custom Y offset (relative to anchor) in pixels.
    /// </summary>
    public int CustomOffsetY { get; set; } = 0;

    /// <summary>
    /// Target mode: Auto (foreground window) or Manual (selected process).
    /// </summary>
    public TargetMode TargetMode { get; set; } = TargetMode.Auto;

    /// <summary>
    /// Manual target process PID when TargetMode is Manual.
    /// </summary>
    public int? ManualTargetPid { get; set; }

    /// <summary>
    /// Manual target process name (e.g., "game.exe"). Used to re-match the target
    /// after restarts or when the saved PID has exited.
    /// </summary>
    public string? ManualTargetProcessName { get; set; }

    /// <summary>
    /// Overlay visibility state.
    /// </summary>
    public bool IsOverlayVisible { get; set; } = true;

    /// <summary>
    /// Whether overlay position is unlocked for dragging.
    /// </summary>
    public bool IsPositionUnlocked { get; set; } = false;

    /// <summary>
    /// Whether the overlay auto-hides when idle: hidden on the desktop or in
    /// non-game (excluded) applications unless frames are active or the
    /// position is unlocked.
    /// </summary>
    public bool AutoHideWhenIdle { get; set; } = false;

    /// <summary>
    /// Process name entries (without or with the .exe suffix) that are
    /// excluded from auto-hide targeting; matched case-insensitively.
    /// </summary>
    public List<string> ExcludedProcesses { get; set; } = CreateDefaultExcludedProcesses();

    /// <summary>
    /// Close window action: Minimize to tray or Exit.
    /// </summary>
    public CloseWindowAction CloseWindowAction { get; set; } = CloseWindowAction.MinimizeToTray;

    /// <summary>
    /// Whether the "FPS" unit label is shown next to the frame rate value.
    /// </summary>
    public bool ShowFpsLabel { get; set; } = true;

    /// <summary>
    /// Overlay padding in pixels (0-32, default 8).
    /// </summary>
    public int Padding { get; set; } = 8;

    /// <summary>
    /// Font size in points (12-48, default 18).
    /// </summary>
    public int FontSize { get; set; } = 18;

    /// <summary>
    /// Font weight for overlay text.
    /// </summary>
    public System.Windows.FontWeight FontWeight { get; set; } = System.Windows.FontWeight.FromOpenTypeWeight(600);

    /// <summary>
    /// Font color mode: Static or Dynamic (based on FPS).
    /// </summary>
    public FontColorMode FontColorMode { get; set; } = FontColorMode.Static;

    /// <summary>
    /// Static font color in hex format (#RRGGBB).
    /// </summary>
    public string FontColor { get; set; } = "#FFFFFF";

    /// <summary>
    /// Text opacity (10-100, default 100).
    /// </summary>
    public int TextOpacity { get; set; } = 100;

    /// <summary>
    /// Background color in hex format (#RRGGBB).
    /// </summary>
    public string BackgroundColor { get; set; } = "#000000";

    /// <summary>
    /// Background opacity (0-100, default 65).
    /// </summary>
    public int BackgroundOpacity { get; set; } = 65;

    /// <summary>
    /// Whether all sections are controlled together (master style wins over section/metric styles).
    /// </summary>
    public bool ControlAllSectionsTogether { get; set; } = true;

    /// <summary>
    /// Master appearance style (root of the hierarchical style cascade).
    /// Seeded from the legacy flat appearance properties during migration.
    /// </summary>
    public AppearanceStyle MasterAppearance { get; set; } = MetricAppearanceModels.DefaultMasterStyle();

    /// <summary>
    /// Per-section appearance settings keyed by metric section id.
    /// </summary>
    public Dictionary<MetricSectionId, SectionAppearanceSettings> Sections { get; set; } = MetricAppearanceModels.DefaultSections();

    /// <summary>
    /// Whether OLED burn-in protection (pixel shift) is enabled.
    /// </summary>
    public bool IsOledBurnInProtectionEnabled { get; set; } = true;

    /// <summary>
    /// Pixel shift distance in pixels (1-15, default 3).
    /// </summary>
    public int PixelShiftDistance { get; set; } = 3;

    /// <summary>
    /// Pixel shift interval in minutes (1-30, default 2).
    /// </summary>
    public int PixelShiftIntervalMinutes { get; set; } = 2;

    /// <summary>
    /// Overlay layout orientation: horizontal (sections laid out side by side) or vertical.
    /// </summary>
    public OverlayLayoutOrientation LayoutOrientation { get; set; } = OverlayLayoutOrientation.Horizontal;

    /// <summary>
    /// Whether the FPS section renders a frametime sparkline.
    /// </summary>
    public bool ShowFrametimeSparkline { get; set; } = false;

    /// <summary>
    /// Whether the opt-in CPU temperature sensor (cpu.temp) is enabled.
    /// Disabled by default; OS thermal zones are unavailable on some motherboards.
    /// </summary>
    public bool EnableCpuTemperatureSensor { get; set; } = false;

    /// <summary>
    /// Hotkey modifier keys (Ctrl, Shift, Alt, Win).
    /// </summary>
    public HotkeyModifier HotkeyModifiers { get; set; } = HotkeyModifier.Ctrl | HotkeyModifier.Shift;

    /// <summary>
    /// Hotkey key code (default F key).
    /// </summary>
    public int HotkeyKey { get; set; } = 0x46; // VK_F

    /// <summary>
    /// Hotkey key code for the benchmark toggle hotkey (default F key).
    /// </summary>
    public int BenchmarkHotkeyKey { get; set; } = 0x46;

    /// <summary>
    /// Hotkey modifier keys for the benchmark toggle hotkey.
    /// </summary>
    public HotkeyModifier BenchmarkHotkeyModifiers { get; set; } = HotkeyModifier.Ctrl | HotkeyModifier.Shift;

    /// <summary>
    /// Polling interval in milliseconds (250, 500, or 1000; default 1000).
    /// Invalid values are normalized to the nearest supported interval.
    /// </summary>
    public int PollingIntervalMs
    {
        get => _pollingIntervalMs;
        set => _pollingIntervalMs = NormalizePollingIntervalMs(value);
    }

    /// <summary>
    /// Normalizes a polling interval to a supported value: 250, 500, or 1000.
    /// Invalid values are mapped to the nearest supported interval.
    /// </summary>
    /// <param name="intervalMs">The raw interval, in milliseconds.</param>
    /// <returns>One of 250, 500, or 1000.</returns>
    public static int NormalizePollingIntervalMs(int intervalMs)
    {
        foreach (int supported in SupportedPollingIntervals)
        {
            if (intervalMs == supported)
            {
                return intervalMs;
            }
        }

        if (intervalMs < 375)
        {
            return 250;
        }

        if (intervalMs < 750)
        {
            return 500;
        }

        return 1000;
    }

    /// <summary>
    /// Reset all settings to factory defaults.
    /// </summary>
    public void ResetToDefaults()
    {
        Theme = ApplicationTheme.Dark;
        Monitor = new MonitorInfo();
        Anchor = OverlayAnchor.TopLeft;
        CustomOffsetX = 0;
        CustomOffsetY = 0;
        TargetMode = TargetMode.Auto;
        ManualTargetPid = null;
        ManualTargetProcessName = null;
        IsOverlayVisible = true;
        IsPositionUnlocked = false;
        AutoHideWhenIdle = false;
        ExcludedProcesses = CreateDefaultExcludedProcesses();
        CloseWindowAction = CloseWindowAction.MinimizeToTray;
        ShowFpsLabel = true;
        Padding = 8;
        FontSize = 18;
        FontWeight = System.Windows.FontWeight.FromOpenTypeWeight(600);
        FontColorMode = FontColorMode.Static;
        FontColor = "#FFFFFF";
        TextOpacity = 100;
        BackgroundColor = "#000000";
        BackgroundOpacity = 65;
        ControlAllSectionsTogether = true;
        MasterAppearance = MetricAppearanceModels.DefaultMasterStyle();
        Sections = MetricAppearanceModels.DefaultSections();
        IsOledBurnInProtectionEnabled = true;
        PixelShiftDistance = 3;
        PixelShiftIntervalMinutes = 2;
        HotkeyModifiers = HotkeyModifier.Ctrl | HotkeyModifier.Shift;
        HotkeyKey = 0x46;
        BenchmarkHotkeyKey = 0x46;
        BenchmarkHotkeyModifiers = HotkeyModifier.Ctrl | HotkeyModifier.Shift;
        PollingIntervalMs = DefaultPollingIntervalMs;
        LayoutOrientation = OverlayLayoutOrientation.Horizontal;
        ShowFrametimeSparkline = false;
        EnableCpuTemperatureSensor = false;
    }

    /// <summary>
    /// Seed <see cref="MasterAppearance"/> from the legacy flat appearance properties.
    /// </summary>
    public void SeedMasterAppearanceFromLegacy()
    {
        MasterAppearance = new AppearanceStyle
        {
            FontColor = FontColor,
            TextOpacity = TextOpacity,
            BackgroundColor = BackgroundColor,
            BackgroundOpacity = BackgroundOpacity,
            ColorMode = FontColorMode,
            Thresholds = MetricAppearanceModels.DefaultMasterStyle().Thresholds
        };
    }

    /// <summary>
    /// Ensure all default sections and metric entries exist without overwriting existing entries.
    /// </summary>
    public void EnsureAppearanceHierarchy()
    {
        foreach (MetricSectionId section in Enum.GetValues<MetricSectionId>())
        {
            if (!Sections.TryGetValue(section, out var sectionSettings))
            {
                sectionSettings = MetricAppearanceModels.CreateSection(section);
                Sections[section] = sectionSettings;
            }

            foreach (string metricId in MetricAppearanceModels.GetMetricIdsForSection(section))
            {
                if (!sectionSettings.Metrics.TryGetValue(metricId, out _))
                {
                    sectionSettings.Metrics[metricId] = MetricAppearanceModels.CreateMetricConfig(metricId);
                }
            }
        }
    }

    /// <summary>
    /// Factory method to create settings with default values.
    /// </summary>
    public static AppSettings CreateDefault() => new AppSettings();

    /// <summary>
    /// Default excluded process entries (explorer, kestrel, chrome, msedge, firefox).
    /// </summary>
    public static List<string> CreateDefaultExcludedProcesses() =>
    [
        "explorer",
        "kestrel",
        "chrome",
        "msedge",
        "firefox"
    ];
}

/// <summary>
/// Application theme selection.
/// </summary>
public enum ApplicationTheme
{
    Dark,
    Light,
    System
}

/// <summary>
/// Overlay anchor positions on a monitor.
/// </summary>
public enum OverlayAnchor
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

/// <summary>
/// Target process selection mode.
/// </summary>
public enum TargetMode
{
    Auto,
    Manual
}

/// <summary>
/// Close window action on exit.
/// </summary>
public enum CloseWindowAction
{
    MinimizeToTray,
    Exit
}

/// <summary>
/// Font color mode for overlay.
/// </summary>
public enum FontColorMode
{
    Static,
    Dynamic
}

/// <summary>
/// Overlay layout orientation for the modular overlay layout.
/// </summary>
public enum OverlayLayoutOrientation
{
    Horizontal,
    Vertical
}

/// <summary>
/// Hotkey modifier keys.
/// </summary>
[Flags]
public enum HotkeyModifier
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
    Win = 8
}
