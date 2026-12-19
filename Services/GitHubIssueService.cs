namespace Kestrel.Services;

using System.Text;
using Octokit;

/// <summary>
/// The kind of feedback submitted through the in-app bug reporting flow.
/// </summary>
public enum FeedbackType
{
    BugReport = 0,
    FeatureSuggestion = 1
}

/// <summary>
/// A feedback submission ready to be turned into a GitHub issue.
/// </summary>
/// <param name="Type">The feedback type (BugReport or FeatureSuggestion).</param>
/// <param name="Title">Short summary of the issue.</param>
/// <param name="Description">Detailed description.</param>
/// <param name="ReproductionSteps">Optional reproduction steps (relevant for bug reports).</param>
/// <param name="IncludeDiagnostics">Opt-in inclusion of diagnostic details in the issue body.</param>
/// <param name="DiagnosticsText">Pre-formatted diagnostic text (app version, Windows OS build, enabled metric ids).</param>
public sealed record FeedbackSubmission(
    FeedbackType Type,
    string Title,
    string Description,
    string? ReproductionSteps = null,
    bool IncludeDiagnostics = false,
    string? DiagnosticsText = null);

/// <summary>
/// The result of a feedback submission attempt.
/// </summary>
/// <param name="Success">Whether the issue was created (or, when unauthenticated, a pre-filled GitHub new-issue URL was produced).</param>
/// <param name="IssueUrl">The GitHub issue URL.</param>
/// <param name="ErrorMessage">A user-friendly error message when <paramref name="Success"/> is false.</param>
public sealed record FeedbackSubmissionResult(bool Success, string? IssueUrl, string? ErrorMessage);

/// <summary>
/// Abstraction for submitting feedback as a GitHub issue in
/// <c>danieledwardharrington/kestrel</c>.
/// Auth model: no credentials are hardcoded or embedded. Supported models are
/// (a) an external relay endpoint that supplies a scoped GitHub App token,
/// (b) OAuth Device Flow via Octokit, or (c) unauthenticated, in which case
/// the service gracefully falls back to exposing a pre-filled
/// <c>https://github.com/danieledwardharrington/kestrel/issues/new?...</c>
/// URL instead of calling the GitHub API.
/// </summary>
public interface IGitHubIssueService
{
    Task<FeedbackSubmissionResult> SubmitIssueAsync(FeedbackSubmission submission, CancellationToken cancellationToken = default);
}

/// <summary>
/// Helpers for formatting feedback submissions into GitHub issue markdown
/// and for building the unauthenticated pre-filled new-issue URL.
/// </summary>
public static class FeedbackIssueFormatter
{
    public const string Owner = "danieledwardharrington";
    public const string RepositoryName = "kestrel";

    /// <summary>Gets the GitHub label for a feedback type.</summary>
    public static string GetLabel(FeedbackType type)
    {
        return type switch
        {
            FeedbackType.BugReport => "bug",
            _ => "enhancement"
        };
    }

    /// <summary>
    /// Formats a submission into a clean Markdown issue body: description,
    /// reproduction steps (when provided), and diagnostics (when opted in).
    /// </summary>
    public static string FormatIssueBody(FeedbackSubmission submission)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"## {submission.Title}");
        sb.AppendLine();
        sb.AppendLine("### Description");
        sb.AppendLine(submission.Description);
        if (!string.IsNullOrWhiteSpace(submission.ReproductionSteps))
        {
            sb.AppendLine();
            sb.AppendLine("### Steps to Reproduce");
            sb.AppendLine(submission.ReproductionSteps);
        }
        if (submission.IncludeDiagnostics)
        {
            sb.AppendLine();
            sb.AppendLine("### Diagnostics");
            sb.AppendLine(submission.DiagnosticsText ?? "(none)");
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Builds a pre-filled GitHub new-issue URL for the submission
    /// (used when unauthenticated).
    /// </summary>
    public static string BuildPreFilledUrl(FeedbackSubmission submission)
    {
        var body = FormatIssueBody(submission);
        var query = new Dictionary<string, string>
        {
            ["title"] = submission.Title,
            ["body"] = body,
            ["labels"] = GetLabel(submission.Type)
        };
        return $"https://github.com/{Owner}/{RepositoryName}/issues/new?" +
            string.Join("&", query.Select(kvp => $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(kvp.Value)}"));
    }
}

/// <summary>
/// Default <see cref="IGitHubIssueService"/> implementation using Octokit.
/// No token is configured by this class; the unauthenticated fallback
/// (pre-filled URL) is used unless a token provider is supplied.
/// </summary>
public sealed class GitHubIssueService : IGitHubIssueService
{
    private const string Owner = "danieledwardharrington";
    private const string RepositoryName = "kestrel";
    private readonly Func<string>? _tokenProvider;

    /// <summary>
    /// Initializes a new instance of <see cref="GitHubIssueService"/>.
    /// </summary>
    /// <param name="tokenProvider">Optional token provider. When null or when it returns null/empty, the unauthenticated pre-filled URL fallback is used.</param>
    public GitHubIssueService(Func<string>? tokenProvider = null)
    {
        _tokenProvider = tokenProvider;
    }

    /// <summary>
    /// Submits the feedback as a GitHub issue. When unauthenticated, returns
    /// a <see cref="FeedbackSubmissionResult"/> whose <see cref="FeedbackSubmissionResult.IssueUrl"/>
    /// is a pre-filled new-issue URL.
    /// </summary>
    public async Task<FeedbackSubmissionResult> SubmitIssueAsync(FeedbackSubmission submission, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);

        if (_tokenProvider is null || string.IsNullOrWhiteSpace(_tokenProvider()))
        {
            // Unauthenticated fallback: expose a pre-filled new-issue URL.
            var url = FeedbackIssueFormatter.BuildPreFilledUrl(submission);
            return new FeedbackSubmissionResult(true, url, null);
        }

        var token = _tokenProvider()!;
        var client = CreateClient(token);

        var newIssue = new NewIssue(submission.Title)
        {
            Body = FeedbackIssueFormatter.FormatIssueBody(submission)
        };
        newIssue.Labels.Add(FeedbackIssueFormatter.GetLabel(submission.Type));

        try
        {
            var created = await client.Issue.Create(Owner, RepositoryName, newIssue);
            return new FeedbackSubmissionResult(true, created.HtmlUrl, null);
        }
        catch (Exception ex)
        {
            return new FeedbackSubmissionResult(false, null, ex.Message);
        }
    }

    private static GitHubClient CreateClient(string token)
    {
        var client = new GitHubClient(new ProductHeaderValue("Kestrel", "1.0"));
        client.Credentials = new Credentials(token);
        return client;
    }
}
