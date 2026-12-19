namespace Kestrel.Views;

using System.Windows;
using System.Windows.Controls;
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

        // The feedback dialog is shown modally with this window as owner.
        if (_viewModel.FeedbackDialog is { } feedbackDialog)
        {
            feedbackDialog.Owner = this;
        }

        InitializeComponent();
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
