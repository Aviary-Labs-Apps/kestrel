namespace Kestrel.Views;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Kestrel.Core.Models;
using Kestrel.Services;
using Kestrel.ViewModels;
using Wpf.Ui.Controls;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _viewModel;
    private readonly SettingsService _settingsService;

    public bool AllowForceClose { get; set; }

    public MainWindow(MainViewModel viewModel, SettingsService settingsService)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        DataContext = _viewModel;
        InitializeComponent();
    }

    private void OnFeedbackTriggerMouseUp(object sender, MouseButtonEventArgs e)
    {
        // The feedback trigger is clickable text (not a button); forward the
        // click to the view model's open-feedback command.
        if (_viewModel.OpenFeedbackCommand.CanExecute(null))
        {
            _viewModel.OpenFeedbackCommand.Execute(null);
        }
    }

    private void OnAboutTriggerMouseUp(object sender, MouseButtonEventArgs e)
    {
        // The About trigger is clickable text alongside the feedback link;
        // forward the click to the view model's open-about command.
        if (_viewModel.OpenAboutCommand.CanExecute(null))
        {
            _viewModel.OpenAboutCommand.Execute(null);
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!AllowForceClose && _settingsService.Settings.CloseWindowAction == CloseWindowAction.MinimizeToTray)
        {
            Hide();
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);

        if (!e.Cancel)
        {
            Application.Current?.Shutdown();
        }
    }
}
