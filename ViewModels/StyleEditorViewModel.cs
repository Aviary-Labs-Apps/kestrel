namespace Kestrel.ViewModels;

using System;
using System.Windows.Forms;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kestrel.Core.Models;

/// <summary>
/// View model for the reusable <c>StyleAppearanceEditor</c> control.
/// Wraps an <see cref="AppearanceStyle"/> and exposes an editing surface for
/// font color, background color, text/background opacity, the dynamic color
/// mode, and threshold breakpoints/colors. Every edit propagates back to the
/// wrapped style and to the optional edit callback.
/// </summary>
public partial class StyleEditorViewModel : ObservableObject
{
    private readonly AppearanceStyle _style;
    private readonly Action<AppearanceStyle>? _onEdit;
    private ThresholdPolarity _thresholdPolarity;
    private readonly bool _allowDynamicThresholds;
    private readonly Func<string, string?>? _colorPickerFactory;

    private string _fontColor = "#FFFFFF";
    private string _backgroundColor = "#000000";
    private int _textOpacity = 100;
    private int _backgroundOpacity = 65;
    private bool _isDynamicColor;

    /// <summary>
    /// Initializes a new instance wrapping <paramref name="style"/>.
    /// </summary>
    /// <param name="style">The appearance style to edit.</param>
    /// <param name="onEdit">Optional callback invoked with the style after each edit.</param>
    /// <param name="thresholdPolarity">Polarity applied to the threshold config.</param>
    /// <param name="allowDynamicThresholds">Whether threshold editing UI is allowed.</param>
    /// <param name="colorPickerFactory">Optional injectable color picker; when null the WinForms <see cref="ColorDialog"/> is used.</param>
    public StyleEditorViewModel(
        AppearanceStyle style,
        Action<AppearanceStyle>? onEdit = null,
        ThresholdPolarity thresholdPolarity = ThresholdPolarity.HigherIsBetter,
        bool allowDynamicThresholds = true,
        Func<string, string?>? colorPickerFactory = null)
    {
        _style = style ?? throw new ArgumentNullException(nameof(style));
        _onEdit = onEdit;
        _thresholdPolarity = thresholdPolarity;
        _allowDynamicThresholds = allowDynamicThresholds;
        _colorPickerFactory = colorPickerFactory;

        // Seed the editing surface from the wrapped style.
        _fontColor = _style.FontColor;
        _backgroundColor = _style.BackgroundColor;
        _textOpacity = Math.Clamp(_style.TextOpacity, 10, 100);
        _backgroundOpacity = Math.Clamp(_style.BackgroundOpacity, 0, 100);
        _isDynamicColor = _style.ColorMode == FontColorMode.Dynamic;

        // Ensure a threshold config exists and carries the requested polarity.
        if (_style.Thresholds is null)
        {
            _style.Thresholds = ColorThresholdConfig.CreateDefault(thresholdPolarity);
        }
        else
        {
            _style.Thresholds.Polarity = thresholdPolarity;
        }
    }

    /// <summary>Font color in hex format (#RRGGBB).</summary>
    public string FontColor
    {
        get => _fontColor;
        set
        {
            if (SetProperty(ref _fontColor, value, nameof(FontColor)))
            {
                _style.FontColor = value;
                OnPropertyChanged(nameof(FontColorPreviewBrush));
                EditApplied();
            }
        }
    }

    /// <summary>Preview brush for the font color.</summary>
    public Brush FontColorPreviewBrush => CreateFrozenBrush(FontColor, Colors.White);

    /// <summary>Background color in hex format (#RRGGBB).</summary>
    public string BackgroundColor
    {
        get => _backgroundColor;
        set
        {
            if (SetProperty(ref _backgroundColor, value, nameof(BackgroundColor)))
            {
                _style.BackgroundColor = value;
                OnPropertyChanged(nameof(BackgroundColorPreviewBrush));
                EditApplied();
            }
        }
    }

    /// <summary>Preview brush for the background color.</summary>
    public Brush BackgroundColorPreviewBrush => CreateFrozenBrush(BackgroundColor, Colors.Black);

    /// <summary>Text opacity, clamped to 10..100.</summary>
    public int TextOpacity
    {
        get => _textOpacity;
        set
        {
            int clamped = Math.Clamp(value, 10, 100);
            if (SetProperty(ref _textOpacity, clamped, nameof(TextOpacity)))
            {
                _style.TextOpacity = clamped;
                EditApplied();
            }
        }
    }

    /// <summary>Background opacity, clamped to 0..100.</summary>
    public int BackgroundOpacity
    {
        get => _backgroundOpacity;
        set
        {
            int clamped = Math.Clamp(value, 0, 100);
            if (SetProperty(ref _backgroundOpacity, clamped, nameof(BackgroundOpacity)))
            {
                _style.BackgroundOpacity = clamped;
                EditApplied();
            }
        }
    }

    /// <summary>Whether the font color mode is dynamic (driven by thresholds).</summary>
    public bool IsDynamicColor
    {
        get => _isDynamicColor;
        set
        {
            if (SetProperty(ref _isDynamicColor, value, nameof(IsDynamicColor)))
            {
                _style.ColorMode = value ? FontColorMode.Dynamic : FontColorMode.Static;
                OnPropertyChanged(nameof(ShowThresholds));
                EditApplied();
            }
        }
    }

    /// <summary>Whether the threshold editor row should be visible (dynamic mode and allowed thresholds).</summary>
    public bool ShowThresholds => IsDynamicColor && _allowDynamicThresholds;

    /// <summary>Whether threshold editing is allowed (constructor flag).</summary>
    public bool AllowDynamicThresholds => _allowDynamicThresholds;

    /// <summary>Ordered ascending threshold breakpoint values.</summary>
    public IReadOnlyList<double> ThresholdValues => _style.Thresholds?.Thresholds ?? Array.Empty<double>();

    /// <summary>Hex colors for the bands (one more entry than <see cref="ThresholdValues"/>).</summary>
    public IReadOnlyList<string> ThresholdColors => _style.Thresholds?.Colors ?? Array.Empty<string>();

    /// <summary>Threshold polarity.</summary>
    public ThresholdPolarity ThresholdPolarity
    {
        get => _style.Thresholds?.Polarity ?? _thresholdPolarity;
        set
        {
            if (_style.Thresholds is null || _style.Thresholds.Polarity == value)
            {
                return;
            }

            _style.Thresholds.Polarity = value;
            EditApplied();
            OnPropertyChanged();
        }
    }

    /// <summary>Threshold config; setting it replaces the wrapped style's config and notifies the edit callback.</summary>
    public ColorThresholdConfig Thresholds
    {
        get => _style.Thresholds ?? CreateDefaultThresholds();
        set
        {
            if (ReferenceEquals(_style.Thresholds, value))
            {
                return;
            }

            _style.Thresholds = value ?? throw new ArgumentNullException(nameof(value));
            EditApplied();
            OnPropertyChanged(nameof(Thresholds));
            OnPropertyChanged(nameof(ThresholdValues));
            OnPropertyChanged(nameof(ThresholdColors));
            OnPropertyChanged(nameof(ThresholdPolarity));
        }
    }

    /// <summary>Command that opens a font color picker.</summary>
    [RelayCommand]
    private void PickFontColor()
    {
        string? hex = ShowColorPicker(FontColor);
        if (hex != null)
        {
            FontColor = hex;
        }
    }

    /// <summary>Command that opens a background color picker.</summary>
    [RelayCommand]
    private void PickBackgroundColor()
    {
        string? hex = ShowColorPicker(BackgroundColor);
        if (hex != null)
        {
            BackgroundColor = hex;
        }
    }

    private string? ShowColorPicker(string currentHex)
    {
        if (_colorPickerFactory is not null)
        {
            return _colorPickerFactory(currentHex);
        }

        return DefaultShowColorPicker(currentHex);
    }

    private static ColorThresholdConfig CreateDefaultThresholds() => ColorThresholdConfig.CreateDefault(ThresholdPolarity.HigherIsBetter);

    /// <summary>Invokes the edit callback (if any) with the wrapped style.</summary>
    private void EditApplied()
    {
        _onEdit?.Invoke(_style);
    }

    /// <summary>Creates a frozen brush from a hex color, falling back to the given default.</summary>
    private static SolidColorBrush CreateFrozenBrush(string hex, Color fallback)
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

        var fallbackBrush = new SolidColorBrush(fallback);
        fallbackBrush.Freeze();
        return fallbackBrush;
    }

    private static string? DefaultShowColorPicker(string currentHex)
    {
        using var dialog = new ColorDialog { FullOpen = true };
        try
        {
            if (ColorConverter.ConvertFromString(currentHex) is Color c)
            {
                dialog.Color = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
            }
        }
        catch
        {
            // Ignore parse error.
        }

        if (dialog.ShowDialog() == DialogResult.OK)
        {
            var chosen = dialog.Color;
            return $"#{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}";
        }

        return null;
    }
}
