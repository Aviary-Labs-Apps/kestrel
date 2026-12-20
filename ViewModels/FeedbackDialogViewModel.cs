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
/// Display option pairing a <see cref="FeedbackType"/> with a user-facing label.
/// </summary>
/// <param name="Value">The underlying feedback type enum value.</param>
/// <param name="DisplayName">The label shown in the feedback type dropdown.</param>
public sealed record FeedbackTypeOption(FeedbackType Value, string DisplayName);

/// <summary>
/// View model for the FeedbackDialog: collects the bug report /
/// feature suggestion form and submits it through <see cref="IGitHubIssueService"/>.
/// </summary>
public partial class FeedbackDialogViewModel : ObservableObject
{
    private static readonly IReadOnlyList<FeedbackTypeOption> CachedFeedbackTypeOptions =
    [
        new(FeedbackType.BugReport, "Bug Report"),
        new(FeedbackType.FeatureSuggestion, "Feature Suggestion")
    ];

    private readonly IGitHubIssueService _issueService;
    private readonly Func<FeedbackDiagnostics>? _diagnosticsProvider;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReproductionStepsVisible))]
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
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(IsFormEnabled))]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    private bool _isSubmitting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    private string? _errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(IsFormEnabled))]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    private bool _isSubmitted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmittedIssueUrl))]
    private string? _submittedIssueUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubmissionStatusMessage))]
    private bool _usedFallback;

    /// <summary>
    /// Raised when a submission succeeds with an allowed GitHub URL so the view
    /// can open it in the default browser once.
    /// </summary>
    public event Action<string>? IssueUrlReadyToOpen;

    public FeedbackDialogViewModel(IGitHubIssueService issueService, Func<FeedbackDiagnostics>? diagnosticsProvider = null)
    {
        _issueService = issueService ?? throw new ArgumentNullException(nameof(issueService));
        _diagnosticsProvider = diagnosticsProvider;
    }

    /// <summary>Gets the selectable feedback types.</summary>
    public IReadOnlyList<FeedbackType> FeedbackTypes => Enum.GetValues<FeedbackType>();

    /// <summary>Gets the selectable feedback type options with spaced display labels.</summary>
    public IReadOnlyList<FeedbackTypeOption> FeedbackTypeOptions => CachedFeedbackTypeOptions;

    /// <summary>Gets a value indicating whether the reproduction steps input is relevant (bug reports only).</summary>
    public bool IsReproductionStepsVisible => SelectedType == FeedbackType.BugReport;

    /// <summary>Gets a value indicating whether an error message is currently shown.</summary>
    public bool HasErrorMessage => !string.IsNullOrEmpty(ErrorMessage);

    /// <summary>Gets a value indicating whether a submitted issue URL is available to view/copy.</summary>
    public bool HasSubmittedIssueUrl => !string.IsNullOrEmpty(SubmittedIssueUrl);

    /// <summary>Gets a value indicating whether the form fields are editable.</summary>
    public bool IsFormEnabled => !IsSubmitting && !IsSubmitted;

    /// <summary>Gets a value indicating whether the Submit button is enabled.</summary>
    public bool CanSubmit => !IsSubmitting && !IsSubmitted;

    /// <summary>Gets the primary action button label.</summary>
    public string SubmitButtonText => IsSubmitting ? "Submitting..." : (IsSubmitted ? "Submitted" : "Submit");

    /// <summary>Gets the status message shown after submission completes.</summary>
    public string SubmissionStatusMessage => UsedFallback
        ? "Direct submission isn't available right now. A pre-filled GitHub issue draft is ready below."
        : "Thanks! Your feedback was submitted as a GitHub issue.";

    private bool ValidateSubmission()
    {
        var trimmedTitle = Title.Trim();
        if (string.IsNullOrWhiteSpace(trimmedTitle))
        {
            ErrorMessage = "Title is required.";
            return false;
        }

        if (trimmedTitle.Length > FeedbackIssueFormatter.MaxTitleLength)
        {
            ErrorMessage = $"Title must be {FeedbackIssueFormatter.MaxTitleLength} characters or fewer.";
            return false;
        }

        var trimmedDescription = Description.Trim();
        if (string.IsNullOrWhiteSpace(trimmedDescription))
        {
            ErrorMessage = "Description is required.";
            return false;
        }

        if (trimmedDescription.Length > FeedbackIssueFormatter.MaxDescriptionLength)
        {
            ErrorMessage = $"Description must be {FeedbackIssueFormatter.MaxDescriptionLength} characters or fewer.";
            return false;
        }

        if (SelectedType == FeedbackType.BugReport &&
            ReproductionSteps.Trim().Length > FeedbackIssueFormatter.MaxReproductionStepsLength)
        {
            ErrorMessage = $"Reproduction steps must be {FeedbackIssueFormatter.MaxReproductionStepsLength} characters or fewer.";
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

        sb.Append("Enabled metric IDs: ");
        sb.Append(diagnostics.EnabledMetricIds.Count > 0 ? string.Join(", ", diagnostics.EnabledMetricIds) : "(none)");

        var text = sb.ToString();
        if (text.Length > FeedbackIssueFormatter.MaxDiagnosticsLength)
        {
            text = text[..FeedbackIssueFormatter.MaxDiagnosticsLength];
        }

        return text;
    }

    [RelayCommand]
    private async Task Submit(CancellationToken cancellationToken)
    {
        if (IsSubmitting || IsSubmitted)
        {
            return;
        }

        if (!ValidateSubmission())
        {
            return;
        }

        ErrorMessage = null;
        IsSubmitting = true;

        try
        {
            var trimmedRepro = SelectedType == FeedbackType.BugReport
                ? ReproductionSteps.Trim()
                : string.Empty;

            var submission = new FeedbackSubmission(
                SelectedType,
                Title.Trim(),
                Description.Trim(),
                string.IsNullOrEmpty(trimmedRepro) ? null : trimmedRepro,
                IncludeDiagnostics,
                IncludeDiagnostics ? BuildDiagnosticsText() : null);

            var result = await _issueService.SubmitIssueAsync(submission, cancellationToken);

            if (result.Success)
            {
                UsedFallback = result.UsedFallback;
                SubmittedIssueUrl = result.IssueUrl;
                IsSubmitted = true;

                if (!string.IsNullOrEmpty(result.IssueUrl) && FeedbackIssueFormatter.IsAllowedGitHubUrl(result.IssueUrl))
                {
                    IssueUrlReadyToOpen?.Invoke(result.IssueUrl);
                }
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
        }
    }
}
