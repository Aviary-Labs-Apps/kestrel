namespace Kestrel.Views;

using System;
using System.Diagnostics;
using Wpf.Ui.Controls;
using Kestrel.ViewModels;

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
        InitializeComponent();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);

        // Open the submitted issue URL (when present) in the browser via
        // Process.Start with UseShellExecute = true, but only for
        // https://github.com/ URLs.
        if (_viewModel.IsSubmitted && !string.IsNullOrEmpty(_viewModel.SubmittedIssueUrl) && _viewModel.SubmittedIssueUrl!.StartsWith("https://github.com/"))
        {
            try
            {
                Process.Start(new ProcessStartInfo(_viewModel.SubmittedIssueUrl) { UseShellExecute = true });
            }
            catch
            {
                // Shell open failed; the URL remains visible in the dialog.
            }
        }
    }
}
