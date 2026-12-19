namespace Kestrel.Services;

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Windows;
using Kestrel.Core.Models;

/// <summary>
/// Overlay preset identifiers for one-click appearance configurations.
/// </summary>
public enum OverlayPreset
{
    SteamMinimal,
    EsportsFpsLows,
    FullHardwareHud
}

/// <summary>
/// A single overlay preset definition: display label, section/metric enablement,
/// and the layout/style flags the preset applies.
/// </summary>
public sealed record OverlayPresetDefinition(
    string Label,
    OverlayPreset Preset,
    IReadOnlyList<MetricSectionId> SectionIds,
    IReadOnlyList<string> MetricIds,
    OverlayLayoutOrientation LayoutOrientation,
    bool ShowFrametimeSparkline,
    bool ControlAllSectionsTogether);

/// <summary>
/// Catalog of overlay presets.
/// </summary>
public static class OverlayPresetCatalog
{
    public static readonly IReadOnlyList<OverlayPresetDefinition> All =
    [
        new("Steam Minimal", OverlayPreset.SteamMinimal,
            new[] { MetricSectionId.Fps },
            new[] { MetricIds.FpsAvg },
            OverlayLayoutOrientation.Vertical,
            false,
            false),
        new("Esports FPS + Lows", OverlayPreset.EsportsFpsLows,
            new[] { MetricSectionId.Fps },
            new[] { MetricIds.FpsAvg, MetricIds.FpsMax, MetricIds.FpsLow1, MetricIds.FpsLow01, MetricIds.FpsFrametime },
            OverlayLayoutOrientation.Horizontal,
            true,
            false),
        new("Full Hardware HUD", OverlayPreset.FullHardwareHud,
            new[] { MetricSectionId.Fps, MetricSectionId.Cpu, MetricSectionId.Gpu, MetricSectionId.Memory },
            new[]
            {
                MetricIds.FpsAvg,
                MetricIds.FpsMax,
                MetricIds.FpsLow1,
                MetricIds.FpsLow01,
                MetricIds.FpsFrametime,
                MetricIds.CpuLoad,
                MetricIds.CpuTemp,
                MetricIds.GpuLoad,
                MetricIds.GpuTemp,
                MetricIds.MemVram,
                MetricIds.MemRam
            },
            OverlayLayoutOrientation.Horizontal,
            true,
            true)
    ];

    /// <summary>Gets the preset definition for the given preset, or null when unknown.</summary>
    public static OverlayPresetDefinition? Find(OverlayPreset preset)
    {
        foreach (OverlayPresetDefinition definition in All)
        {
            if (definition.Preset == preset)
            {
                return definition;
            }
        }

        return null;
    }
}

/// <summary>
/// Descriptive validation error thrown when imported settings cannot be applied.
/// </summary>
public sealed class SettingsImportException : Exception
{
    public SettingsImportException(string message) : base(message)
    {
    }
}

/// <summary>
/// Manages application settings with JSON persistence to %AppData%\Kestrel\settings.json.
/// </summary>
public class SettingsService
{
    private const string SettingsFileName = "settings.json";
    private const string SettingsDirectory = "Kestrel";

    private readonly string _settingsPath;
    private readonly JsonSerializerOptions _serializerOptions;

    private AppSettings _settings = AppSettings.CreateDefault();

    /// <summary>
    /// Event raised when settings are updated or reset.
    /// </summary>
    public event EventHandler? SettingsChanged;

    /// <summary>
    /// Gets the current settings instance.
    /// </summary>
    public AppSettings Settings => _settings;

    /// <summary>
    /// Gets the path to the settings file.
    /// </summary>
    public string SettingsPath => _settingsPath;

    /// <summary>
    /// Initialize the settings service and load persisted settings.
    /// Creates default settings if none exist.
    /// </summary>
    public SettingsService(string? settingsPath = null)
    {
        _serializerOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            Converters =
            {
                new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
                new FontWeightJsonConverter()
            }
        };

        if (settingsPath is null)
        {
            string appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _settingsPath = Path.Combine(appDataPath, SettingsDirectory, SettingsFileName);
        }
        else
        {
            _settingsPath = settingsPath;
        }

        LoadSettings();
    }

    /// <summary>
    /// Load settings from JSON file or create defaults if not found.
    /// </summary>
    private void LoadSettings()
    {
        if (File.Exists(_settingsPath))
        {
            try
            {
                string json = File.ReadAllText(_settingsPath);
                _settings = JsonSerializer.Deserialize<AppSettings>(json, _serializerOptions) ?? AppSettings.CreateDefault();
                MigrateLegacySettings(json, _settings);
            }
            catch (Exception ex)
            {
                // Log error and fallback to defaults
                Trace.WriteLine($"Failed to load settings: {ex.Message}");
                _settings = AppSettings.CreateDefault();
            }
        }
        else
        {
            _settings = AppSettings.CreateDefault();
            SaveSettings();
        }
    }

    /// <summary>
    /// Migrate legacy settings files that predate the hierarchical appearance model:
    /// seed MasterAppearance from the legacy flat appearance properties and populate
    /// default Sections/Metrics when absent.
    /// </summary>
    private static void MigrateLegacySettings(string json, AppSettings settings)
    {
        if (!JsonHasProperty(json, "masterAppearance"))
        {
            settings.SeedMasterAppearanceFromLegacy();
        }

        if (!JsonHasProperty(json, "sections"))
        {
            settings.Sections = MetricAppearanceModels.DefaultSections();
            if (settings.Sections.TryGetValue(MetricSectionId.Fps, out var fpsSection) &&
                fpsSection.Metrics.TryGetValue(MetricIds.FpsAvg, out var fpsAvgConfig))
            {
                fpsAvgConfig.ShowLabel = settings.ShowFpsLabel;
            }
        }

        settings.EnsureAppearanceHierarchy();
    }

    private static bool JsonHasProperty(string json, string propertyName)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(propertyName, out _);
    }

    /// <summary>
    /// Save current settings to JSON file.
    /// </summary>
    public void SaveSettings()
    {
        try
        {
            string? directory = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(_settings, _serializerOptions);
            File.WriteAllText(_settingsPath, json);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Failed to save settings: {ex.Message}");
        }
    }

    /// <summary>
    /// Reset all settings to factory defaults and save.
    /// </summary>
    public void ResetToDefaults()
    {
        _settings.ResetToDefaults();
        SaveSettings();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Applies the given overlay preset: resets the appearance configuration
    /// (enabled sections/metrics, layout orientation, frametime sparkline,
    /// control-all flag, and default appearance styles) while preserving
    /// user monitor, target mode/manual target, hotkey, and theme preferences.
    /// </summary>
    public void ApplyPreset(OverlayPreset preset)
    {
        OverlayPresetDefinition? definition = OverlayPresetCatalog.Find(preset);
        if (definition is null)
        {
            throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown overlay preset.");
        }

        // Preserve user preferences that presets must not override.
        var settings = _settings;
        MonitorInfo monitor = settings.Monitor;
        TargetMode targetMode = settings.TargetMode;
        int? manualTargetPid = settings.ManualTargetPid;
        string? manualTargetProcessName = settings.ManualTargetProcessName;
        HotkeyModifier hotkeyModifiers = settings.HotkeyModifiers;
        int hotkeyKey = settings.HotkeyKey;
        ApplicationTheme theme = settings.Theme;

        // Reset the appearance configuration to the preset defaults.
        settings.MasterAppearance = MetricAppearanceModels.DefaultMasterStyle();
        settings.Sections = MetricAppearanceModels.DefaultSections();
        settings.EnsureAppearanceHierarchy();

        foreach (var sectionEntry in settings.Sections)
        {
            foreach (string metricId in MetricAppearanceModels.GetMetricIdsForSection(sectionEntry.Key))
            {
                MetricAppearanceConfig metricConfig = sectionEntry.Value.Metrics[metricId];
                bool enabled = definition.MetricIds.Contains(metricId);
                metricConfig.IsEnabled = enabled;
                metricConfig.ShowLabel = enabled;
            }
        }

        settings.LayoutOrientation = definition.LayoutOrientation;
        settings.ShowFrametimeSparkline = definition.ShowFrametimeSparkline;
        settings.ControlAllSectionsTogether = definition.ControlAllSectionsTogether;

        // Restore preserved user preferences.
        settings.Monitor = monitor;
        settings.TargetMode = targetMode;
        settings.ManualTargetPid = manualTargetPid;
        settings.ManualTargetProcessName = manualTargetProcessName;
        settings.HotkeyModifiers = hotkeyModifiers;
        settings.HotkeyKey = hotkeyKey;
        settings.Theme = theme;

        SaveSettings();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Exports the current settings as JSON to the given file path.
    /// </summary>
    public void ExportSettings(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A file path is required.", nameof(filePath));
        }

        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(_settings, _serializerOptions);
        File.WriteAllText(filePath, json);
    }

    /// <summary>
    /// Imports settings from a JSON file, replacing the current settings.
    /// Throws <see cref="SettingsImportException"/> when the file is missing,
    /// the JSON is malformed, or the payload fails validation; the current
    /// settings are left intact in that case.
    /// </summary>
    public void ImportSettings(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("A file path is required.", nameof(filePath));
        }

        AppSettings imported = ParseAndValidateSettingsFile(filePath);

        // Apply only after the imported payload validated.
        _settings = imported;
        SaveSettings();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Non-throwing variant of <see cref="ImportSettings"/>.
    /// Returns false (with an error message) and leaves current settings intact on failure.
    /// </summary>
    public bool TryImportSettings(string filePath, out string? errorMessage)
    {
        try
        {
            ImportSettings(filePath);
            errorMessage = null;
            return true;
        }
        catch (SettingsImportException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
        catch (ArgumentException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private AppSettings ParseAndValidateSettingsFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new SettingsImportException($"Settings file not found: {filePath}");
        }

        string json;
        try
        {
            json = File.ReadAllText(filePath);
        }
        catch (Exception ex)
        {
            throw new SettingsImportException($"Failed to read settings file '{filePath}': {ex.Message}");
        }

        return ParseAndValidateSettingsJson(json);
    }

    private AppSettings ParseAndValidateSettingsJson(string json)
    {
        if (!IsJsonObject(json))
        {
            throw new SettingsImportException("Settings JSON must be a valid JSON object.");
        }

        AppSettings? imported;
        try
        {
            imported = JsonSerializer.Deserialize<AppSettings>(json, _serializerOptions);
        }
        catch (JsonException ex)
        {
            throw new SettingsImportException($"Malformed settings JSON: {ex.Message}");
        }

        if (imported is null)
        {
            throw new SettingsImportException("Settings JSON must contain a settings object.");
        }

        if (imported.Sections is null)
        {
            throw new SettingsImportException("Imported settings must contain a sections object.");
        }

        try
        {
            MigrateLegacySettings(json, imported);
            imported.EnsureAppearanceHierarchy();
        }
        catch (JsonException ex)
        {
            throw new SettingsImportException($"Malformed settings JSON: {ex.Message}");
        }

        return imported;
    }

    private static bool IsJsonObject(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            throw new SettingsImportException("Malformed settings JSON: invalid JSON.");
        }
    }

    /// <summary>
    /// Update a specific setting property and save.
    /// </summary>
    /// <typeparam name="T">Property type.</typeparam>
    /// <param name="propertyExpression">Lambda expression for the property.</param>
    /// <param name="newValue">New value to set.</param>
    public void UpdateProperty<T>(Expression<Func<AppSettings, T>> propertyExpression, T newValue)
    {
        if (propertyExpression.Body is not MemberExpression member || member.Member is not PropertyInfo propInfo)
            return;

        var currentValue = propInfo.GetValue(_settings);
        if (!Equals(currentValue, newValue))
        {
            propInfo.SetValue(_settings, newValue);
            SaveSettings();
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Update multiple properties at once (batch update).
    /// </summary>
    /// <param name="updateAction">Action to modify settings.</param>
    public void UpdateProperties(Action<AppSettings> updateAction)
    {
        updateAction(_settings);
        SaveSettings();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Get the current value of a property.
    /// </summary>
    /// <param name="propertyExpression">Lambda expression for the property.</param>
    /// <returns>The current property value.</returns>
    public T GetPropertyValue<T>(Func<AppSettings, T> propertyExpression)
    {
        return propertyExpression(_settings);
    }

    private sealed class FontWeightJsonConverter : JsonConverter<FontWeight>
    {
        public override FontWeight Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int weight))
            {
                return FontWeight.FromOpenTypeWeight(Math.Clamp(weight, 1, 999));
            }

            if (reader.TokenType == JsonTokenType.String)
            {
                string? name = reader.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    var converter = new FontWeightConverter();
                    if (converter.ConvertFromInvariantString(name) is FontWeight parsed)
                    {
                        return parsed;
                    }
                }
            }
            else if (reader.TokenType == JsonTokenType.StartObject)
            {
                reader.Skip();
            }

            return FontWeights.SemiBold;
        }

        public override void Write(Utf8JsonWriter writer, FontWeight value, JsonSerializerOptions options)
        {
            writer.WriteNumberValue(value.ToOpenTypeWeight());
        }
    }
}
