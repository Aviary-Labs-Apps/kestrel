namespace Kestrel.Views;

using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using Kestrel.Services;
using Kestrel.ViewModels;
using Wpf.Ui.Controls;

/// <summary>
/// Interaction logic for FeedbackDialog.xaml
/// </summary>
public partial class FeedbackDialog : FluentWindow
{
    private readonly FeedbackDialogViewModel _viewModel;

    public FeedbackDialog(FeedbackDialogViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;
        _viewModel.IssueUrlReadyToOpen += OnIssueUrlReadyToOpen;
        InitializeComponent();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _viewModel.IssueUrlReadyToOpen -= OnIssueUrlReadyToOpen;
        if (_viewModel.SubmitCommand.CanBeCanceled)
        {
            _viewModel.SubmitCommand.Cancel();
        }

        base.OnClosing(e);
    }

    private void OnIssueUrlReadyToOpen(string url)
    {
        TryOpenGitHubUrl(url);
    }

    private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        TryOpenGitHubUrl(_viewModel.SubmittedIssueUrl);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private static void TryOpenGitHubUrl(string? url)
    {
        if (!FeedbackIssueFormatter.IsAllowedGitHubUrl(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true });
        }
        catch
        {
            // Shell open failed; the URL remains visible and copyable in the dialog.
        }
    }
}
