namespace Kestrel.Views.Controls;

using System;
using System.Windows;
using System.Windows.Controls;
using Kestrel.ViewModels;

/// <summary>
/// Interaction logic for StyleAppearanceEditor.xaml
/// </summary>
public partial class StyleAppearanceEditor : UserControl
{
    private StyleEditorViewModel? _viewModel;

    public StyleAppearanceEditor(StyleEditorViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;
        InitializeComponent();
        UpdateThresholdRowVisibility();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public StyleAppearanceEditor() : base()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null && DataContext is StyleEditorViewModel vm)
        {
            AdoptViewModel(vm);
        }
    }

    private void AdoptViewModel(StyleEditorViewModel vm)
    {
        _viewModel = vm;
        UpdateThresholdRowVisibility();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void UpdateThresholdRowVisibility()
    {
        if (ThresholdRow is not null && _viewModel is not null)
        {
            ThresholdRow.Visibility = _viewModel.ShowThresholds ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StyleEditorViewModel.ShowThresholds) && _viewModel is not null)
        {
            UpdateThresholdRowVisibility();
        }
    }
}
