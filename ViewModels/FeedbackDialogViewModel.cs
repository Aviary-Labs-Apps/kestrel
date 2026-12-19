namespace Kestrel.ViewModels;

using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kestrel.Services;

/// <summary>
/// Diagnostic snapshot attached to a feedback submission when the user
/// opts in to diagnostics (app version, Windows OS build, enabled metric ids).
/// </summary>
/// <param name="AppVersion">The application version string.</param>
/// <param name="WindowsOsBuild">The Windows OS version string.</param>
/// <param name="EnabledMetricIds">The ids of the enabled metric providers.</param>
public sealed record FeedbackDiagnostics(string AppVersion, string? WindowsOsBuild, IReadOnlyList<string> EnabledMetricIds);

/// <summary>
/// View model for the FeedbackDialog: collects the bug report /
/// feature suggestion form and submits it through <see cref="IGitHubIssueService"/>.
/// </summary>
public partial class FeedbackDialogViewModel : ObservableObject
{
    private readonly IGitHubIssueService _issueService;
    private readonly Func<FeedbackDiagnostics>? _diagnosticsProvider;

    [ObservableProperty]
    private FeedbackType _selectedType = FeedbackType.BugReport;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _reproductionSteps = string.Empty;

    [ObservableProperty]
    private bool _includeDiagnostics;

    [ObservableProperty]
    private bool _isSubmitting;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private bool _isSubmitted;

    [ObservableProperty]
    private string? _submittedIssueUrl;

    public FeedbackDialogViewModel(IGitHubIssueService issueService, Func<FeedbackDiagnostics>? diagnosticsProvider = null)
    {
        _issueService = issueService ?? throw new ArgumentNullException(nameof(issueService));
        _diagnosticsProvider = diagnosticsProvider;
    }

    /// <summary>Gets the selectable feedback types.</summary>
    public IReadOnlyList<FeedbackType> FeedbackTypes => Enum.GetValues<FeedbackType>();

    /// <summary>Gets a value indicating whether the reproduction steps input is relevant (bug reports only).</summary>
    public bool IsReproductionStepsVisible => SelectedType == FeedbackType.BugReport;

    /// <summary>Gets a value indicating whether an error message is currently shown.</summary>
    public bool HasErrorMessage => !string.IsNullOrEmpty(ErrorMessage);

    private bool ValidateSubmission()
    {
        if (string.IsNullOrWhiteSpace(Title))
        {
            ErrorMessage = "Title is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Description))
        {
            ErrorMessage = "Description is required.";
            return false;
        }

        return true;
    }

    private string? BuildDiagnosticsText()
    {
        var diagnostics = _diagnosticsProvider?.Invoke();
        if (diagnostics is null)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"App version: {diagnostics.AppVersion}");
        if (!string.IsNullOrEmpty(diagnostics.WindowsOsBuild))
        {
            sb.AppendLine($"Windows OS build: {diagnostics.WindowsOsBuild}");
        }
        sb.AppendLine("Enabled metric IDs: " + (diagnostics.EnabledMetricIds.Count > 0 ? string.Join(", ", diagnostics.EnabledMetricIds) : "(none)"));
        return sb.ToString();
    }

    [RelayCommand]
    private async Task Submit()
    {
        if (!ValidateSubmission())
        {
            return;
        }

        ErrorMessage = null;
        IsSubmitting = true;
        OnPropertyChanged(nameof(IsSubmitting));
        try
        {
            var submission = new FeedbackSubmission(
                SelectedType,
                Title.Trim(),
                Description.Trim(),
                SelectedType == FeedbackType.BugReport ? ReproductionSteps : null,
                IncludeDiagnostics,
                IncludeDiagnostics ? BuildDiagnosticsText() : null);

            var result = await _issueService.SubmitIssueAsync(submission);

            if (result.Success)
            {
                IsSubmitted = true;
                SubmittedIssueUrl = result.IssueUrl;
            }
            else
            {
                ErrorMessage = string.IsNullOrWhiteSpace(result.ErrorMessage) ? "Submission failed." : result.ErrorMessage;
            }
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Submission was cancelled.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Submission failed: {ex.Message}";
        }
        finally
        {
            IsSubmitting = false;
            OnPropertyChanged(nameof(IsSubmitting));
        }
    }
}
