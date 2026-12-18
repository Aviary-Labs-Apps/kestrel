namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Kestrel.Core.Models;
using Kestrel.ViewModels;
using Kestrel.Views.Controls;
using Xunit;

public sealed class StyleAppearanceEditorTests
{
    // ---------- STA thread helper ----------

    /// <summary>
    /// Runs <paramref name="body"/> on an STA thread (required to instantiate
    /// WPF controls and brushes) and rethrows any exception on the test thread.
    /// </summary>
    private static void RunOnSta(Action body)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(30));
        if (captured is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }

    // ---------- Visual tree helpers ----------

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                yield return typed;
            }

            foreach (T descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    // ---------- ViewModel tests (no STA required) ----------

    [Fact]
    public void StyleEditorViewModel_PropagatesEditsToStyleAndCallback()
    {
        var style = new AppearanceStyle();
        AppearanceStyle? captured = null;
        var vm = new StyleEditorViewModel(style, s => captured = s);

        // Seeded from the style.
        Assert.Equal("#FFFFFF", vm.FontColor);
        Assert.Equal("#000000", vm.BackgroundColor);
        Assert.Equal(100, vm.TextOpacity);
        Assert.Equal(65, vm.BackgroundOpacity);
        Assert.False(vm.IsDynamicColor);
        Assert.False(vm.ShowThresholds);

        // Font color edit propagates to the wrapped style and the callback.
        vm.FontColor = "#123456";
        Assert.Equal("#123456", vm.FontColor);
        Assert.Equal("#123456", style.FontColor);
        Assert.Same(style, captured);

        // Background color edit propagates.
        vm.BackgroundColor = "#654321";
        Assert.Equal("#654321", vm.BackgroundColor);
        Assert.Equal("#654321", style.BackgroundColor);

        // Opacity edits are clamped and propagate.
        vm.TextOpacity = 5;
        Assert.Equal(10, vm.TextOpacity);
        Assert.Equal(10, style.TextOpacity);

        vm.TextOpacity = 500;
        Assert.Equal(100, vm.TextOpacity);

        vm.BackgroundOpacity = -5;
        Assert.Equal(0, vm.BackgroundOpacity);
        Assert.Equal(0, style.BackgroundOpacity);

        vm.BackgroundOpacity = 999;
        Assert.Equal(100, vm.BackgroundOpacity);

        // Dynamic color toggle propagates to the style and ShowThresholds.
        vm.IsDynamicColor = true;
        Assert.True(vm.IsDynamicColor);
        Assert.Equal(FontColorMode.Dynamic, style.ColorMode);
        Assert.True(vm.ShowThresholds);

        vm.IsDynamicColor = false;
        Assert.Equal(FontColorMode.Static, style.ColorMode);
        Assert.False(vm.ShowThresholds);
    }

    [Fact]
    public void PickColorCommands_UseInjectedColorPicker()
    {
        var style = new AppearanceStyle();
        AppearanceStyle? captured = null;
        string? requestedCurrent = null;
        var vm = new StyleEditorViewModel(
            style,
            s => captured = s,
            colorPickerFactory: current =>
            {
                requestedCurrent = current;
                return "#ABCDEF";
            });

        vm.PickFontColorCommand.Execute(null);
        Assert.Equal("#ABCDEF", vm.FontColor);
        Assert.Equal("#ABCDEF", style.FontColor);
        Assert.Equal("#FFFFFF", requestedCurrent);
        Assert.Same(style, captured);

        vm.PickBackgroundColorCommand.Execute(null);
        Assert.Equal("#ABCDEF", vm.BackgroundColor);
        Assert.Equal("#ABCDEF", style.BackgroundColor);

        // A picker that returns null must not change the current color.
        var vm2 = new StyleEditorViewModel(
            new AppearanceStyle(),
            null,
            colorPickerFactory: current => null);
        vm2.PickFontColorCommand.Execute(null);
        Assert.Equal("#FFFFFF", vm2.FontColor);
        Assert.Equal("#000000", vm2.BackgroundColor);
    }

    [Fact]
    public void Thresholds_PropagateToStyleAndPolarity()
    {
        var style = new AppearanceStyle();
        AppearanceStyle? captured = null;
        var vm = new StyleEditorViewModel(style, s => captured = s);

        var config = ColorThresholdConfig.FromRules(
            new[] { new ThresholdRule(10.0, "#FF0000") },
            ThresholdPolarity.LowerIsBetter,
            "#00FF00");
        vm.Thresholds = config;

        Assert.Same(config, vm.Thresholds);
        Assert.Same(config, style.Thresholds);
        Assert.Equal(new[] { 10.0 }, vm.ThresholdValues);
        Assert.Equal(new[] { "#FF0000", "#00FF00" }, vm.ThresholdColors);
        Assert.Equal(ThresholdPolarity.LowerIsBetter, vm.ThresholdPolarity);
        Assert.Same(style, captured);

        vm.ThresholdPolarity = ThresholdPolarity.HigherIsBetter;
        Assert.Equal(ThresholdPolarity.HigherIsBetter, style.Thresholds.Polarity);
        Assert.Equal(ThresholdPolarity.HigherIsBetter, vm.ThresholdPolarity);
    }

    [Fact]
    public void ShowThresholds_RespectsAllowDynamicThresholdsFlag()
    {
        var style = new AppearanceStyle();
        var vm = new StyleEditorViewModel(
            style,
            null,
            ThresholdPolarity.HigherIsBetter,
            allowDynamicThresholds: false);
        Assert.False(vm.AllowDynamicThresholds);
        Assert.False(vm.ShowThresholds);

        vm.IsDynamicColor = true;
        Assert.False(vm.ShowThresholds);
    }

    // ---------- StyleAppearanceEditor control tests (STA) ----------

    [Fact]
    public void StyleAppearanceEditor_Loads_WithViewModelDataContext_AndBindings()
    {
        RunOnSta(() =>
        {
            var style = new AppearanceStyle
            {
                FontColor = "#123456",
                BackgroundColor = "#654321",
                TextOpacity = 50,
                BackgroundOpacity = 80
            };
            var vm = new StyleEditorViewModel(style);
            var control = new StyleAppearanceEditor(vm);
            control.Measure(new Size(500, 300));
            control.Arrange(new Rect(0, 0, 500, 300));

            // The control's DataContext is the view model.
            Assert.Same(vm, control.DataContext);

            // The two pick buttons are bound to the pick commands.
            var buttons = FindVisualChildren<Button>(control).ToList();
            Assert.Equal(2, buttons.Count);
            Assert.Same(vm.PickFontColorCommand, buttons[0].Command);
            Assert.Same(vm.PickBackgroundColorCommand, buttons[1].Command);

            // Opacity sliders reflect the VM values.
            var sliders = FindVisualChildren<Slider>(control).ToList();
            Assert.Equal(2, sliders.Count);
            Assert.Equal(50, sliders[0].Value);
            Assert.Equal(80, sliders[1].Value);

            // Opacity text boxes reflect the VM values.
            var textBoxes = FindVisualChildren<TextBox>(control).ToList();
            Assert.Equal(2, textBoxes.Count);
            Assert.Equal("50", textBoxes[0].Text);
            Assert.Equal("80", textBoxes[1].Text);

            // The dynamic color checkbox starts unchecked.
            var checkBoxes = FindVisualChildren<CheckBox>(control).ToList();
            Assert.Single(checkBoxes);
            Assert.False(checkBoxes[0].IsChecked);

            // The 14x14 swatch borders show the font/background preview colors.
            var swatches = FindVisualChildren<Border>(control)
                .Where(b => b.Width == 14)
                .ToList();
            Assert.Equal(2, swatches.Count);
            Color expectedFont = ((SolidColorBrush)vm.FontColorPreviewBrush).Color;
            Color expectedBackground = ((SolidColorBrush)vm.BackgroundColorPreviewBrush).Color;
            Assert.Contains(swatches, b => b.Background is SolidColorBrush sb && sb.Color == expectedFont);
            Assert.Contains(swatches, b => b.Background is SolidColorBrush sb && sb.Color == expectedBackground);

            // The threshold row is collapsed until dynamic color is enabled.
            var thresholdRow = control.FindName("ThresholdRow") as StackPanel;
            Assert.NotNull(thresholdRow);
            Assert.Equal(Visibility.Collapsed, thresholdRow.Visibility);

            // Enabling dynamic color makes the threshold row visible.
            vm.IsDynamicColor = true;
            Assert.Equal(Visibility.Visible, thresholdRow.Visibility);
        });
    }

    // ---------- XAML theme-safety check ----------

    [Fact]
    public void StyleAppearanceEditor_Xaml_UsesDynamicResourceAndHasNoHardcodedThemeColors()
    {
        var xamlPath = FindXamlPath();
        var content = File.ReadAllText(xamlPath);

        Assert.Contains("{DynamicResource ControlStrokeColorDefaultBrush}", content);
        Assert.Contains("{DynamicResource TextFillColorPrimaryBrush}", content);
        Assert.DoesNotContain("#FFFFFF", content);
        Assert.DoesNotContain("#000000", content);
    }

    private static string FindXamlPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "Views", "Controls", "StyleAppearanceEditor.xaml");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("StyleAppearanceEditor.xaml not found");
    }
}
