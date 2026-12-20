namespace Kestrel.Services;

using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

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
/// <param name="Success">Whether the issue was created or a pre-filled GitHub new-issue URL fallback was produced.</param>
/// <param name="IssueUrl">The GitHub issue URL (created issue or pre-filled new-issue draft).</param>
/// <param name="ErrorMessage">A user-friendly error message when <paramref name="Success"/> is false.</param>
/// <param name="UsedFallback">True when a pre-filled browser URL was produced instead of creating the issue via the relay.</param>
public sealed record FeedbackSubmissionResult(
    bool Success,
    string? IssueUrl,
    string? ErrorMessage,
    bool UsedFallback = false);

/// <summary>
/// Abstraction for submitting feedback as a GitHub issue in
/// <c>danieledwardharrington/kestrel</c>.
/// Auth model: no credentials are embedded in the desktop binary. Submissions
/// are posted to a lightweight Cloudflare Worker relay (<c>relay/worker.js</c>)
/// holding a repo-scoped GitHub App private key as a server-side secret. When
/// no relay URL is configured or the relay is temporarily unavailable, the
/// service falls back to a pre-filled GitHub new-issue URL opened in the
/// user's browser.
/// </summary>
public interface IGitHubIssueService
{
    Task<FeedbackSubmissionResult> SubmitIssueAsync(FeedbackSubmission submission, CancellationToken cancellationToken = default);
}

/// <summary>
/// Helpers for formatting feedback submissions into GitHub issue markdown,
/// validating returned GitHub URLs, and building the unauthenticated pre-filled
/// new-issue URL fallback.
/// </summary>
public static class FeedbackIssueFormatter
{
    public const string Owner = "danieledwardharrington";
    public const string RepositoryName = "kestrel";

    public const int MaxTitleLength = 120;
    public const int MaxDescriptionLength = 4000;
    public const int MaxReproductionStepsLength = 2000;
    public const int MaxDiagnosticsLength = 1000;
    public const int MaxPreFilledUrlLength = 7500;

    private const string TruncationNotice = "\n\n_(Truncated to fit browser URL length limits.)_";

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
    /// Validates that a URL is an HTTPS link to issues in this repository before
    /// passing it to <c>Process.Start</c>.
    /// </summary>
    public static bool IsAllowedGitHubUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
               uri.IsDefaultPort &&
               uri.AbsolutePath.StartsWith($"/{Owner}/{RepositoryName}/issues", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Formats a submission into a clean Markdown issue body: description,
    /// reproduction steps (when provided for bug reports), and diagnostics
    /// (fenced, when opted in).
    /// </summary>
    public static string FormatIssueBody(FeedbackSubmission submission)
    {
        var sb = new StringBuilder();
        sb.AppendLine("### Description");
        sb.AppendLine(submission.Description);

        if (submission.Type == FeedbackType.BugReport && !string.IsNullOrWhiteSpace(submission.ReproductionSteps))
        {
            sb.AppendLine();
            sb.AppendLine("### Steps to Reproduce");
            sb.AppendLine(submission.ReproductionSteps.Trim());
        }

        if (submission.IncludeDiagnostics)
        {
            sb.AppendLine();
            sb.AppendLine("### Diagnostics");
            if (!string.IsNullOrWhiteSpace(submission.DiagnosticsText))
            {
                var trimmedDiagnostics = submission.DiagnosticsText.Trim();
                var fence = BuildCodeFence(trimmedDiagnostics);
                sb.AppendLine(fence);
                sb.AppendLine(trimmedDiagnostics);
                sb.AppendLine(fence);
            }
            else
            {
                sb.AppendLine("(none)");
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Builds a pre-filled GitHub new-issue URL for the submission, truncating
    /// the body if needed so the resulting URL stays within common browser limits.
    /// </summary>
    public static string BuildPreFilledUrl(FeedbackSubmission submission)
    {
        var label = GetLabel(submission.Type);
        var title = submission.Title.Replace("\r", " ").Replace("\n", " ").Trim();
        var body = FormatIssueBody(submission);
        var url = ComposeNewIssueUrl(title, body, label);
        if (url.Length <= MaxPreFilledUrlLength)
        {
            return url;
        }

        // Binary search the longest prefix of body that fits with the truncation notice.
        var low = 0;
        var high = body.Length;
        var bestUrl = ComposeNewIssueUrl(title, TruncationNotice.TrimStart(), label);

        while (low <= high)
        {
            var mid = (low + high) / 2;
            var candidateBody = body[..mid].TrimEnd() + TruncationNotice;
            var candidateUrl = ComposeNewIssueUrl(title, candidateBody, label);
            if (candidateUrl.Length <= MaxPreFilledUrlLength)
            {
                bestUrl = candidateUrl;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return bestUrl;
    }

    private static string ComposeNewIssueUrl(string title, string body, string label)
    {
        return $"https://github.com/{Owner}/{RepositoryName}/issues/new?" +
               $"title={Uri.EscapeDataString(title)}&" +
               $"body={Uri.EscapeDataString(body)}&" +
               $"labels={Uri.EscapeDataString(label)}";
    }

    private static string BuildCodeFence(string text)
    {
        var maxRun = 2;
        var currentRun = 0;
        foreach (var ch in text)
        {
            if (ch == '`')
            {
                currentRun++;
                if (currentRun > maxRun)
                {
                    maxRun = currentRun;
                }
            }
            else
            {
                currentRun = 0;
            }
        }

        return new string('`', maxRun + 1);
    }
}

/// <summary>
/// Default <see cref="IGitHubIssueService"/> implementation that posts sanitized
/// feedback to the Cloudflare Worker relay (<c>relay/worker.js</c>). When no
/// relay endpoint is configured or the relay is temporarily unavailable, it
/// falls back to a pre-filled GitHub new-issue URL.
/// </summary>
public sealed class GitHubIssueService : IGitHubIssueService, IDisposable
{
    /// <summary>
    /// Public Cloudflare Worker relay endpoint for creating GitHub issues.
    /// </summary>
    public const string DefaultRelayEndpoint = "https://kestrel-feedback-relay.danieledwardharrington.workers.dev/issues";

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly Uri? _relayUri;
    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;

    /// <summary>
    /// Initializes a new instance of <see cref="GitHubIssueService"/>.
    /// </summary>
    /// <param name="relayEndpoint">Optional HTTPS relay endpoint URL. When null/empty, the pre-filled URL fallback is used.</param>
    /// <param name="httpClient">Optional <see cref="HttpClient"/> (primarily for unit tests).</param>
    public GitHubIssueService(string? relayEndpoint = DefaultRelayEndpoint, HttpClient? httpClient = null)
    {
        if (!string.IsNullOrWhiteSpace(relayEndpoint))
        {
            if (!Uri.TryCreate(relayEndpoint.Trim(), UriKind.Absolute, out var parsed) ||
                (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) && !parsed.IsLoopback))
            {
                throw new ArgumentException("Relay endpoint must be an absolute HTTPS URL.", nameof(relayEndpoint));
            }

            _relayUri = parsed;
            if (httpClient is not null)
            {
                _httpClient = httpClient;
                _ownsHttpClient = false;
            }
            else
            {
                _httpClient = new HttpClient { Timeout = RequestTimeout };
                _ownsHttpClient = true;
            }
        }
    }

    /// <summary>
    /// Submits feedback to the configured relay endpoint. Falls back to a
    /// pre-filled GitHub new-issue URL when no relay is configured or the relay
    /// cannot be reached.
    /// </summary>
    public async Task<FeedbackSubmissionResult> SubmitIssueAsync(FeedbackSubmission submission, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);

        if (_relayUri is null || _httpClient is null)
        {
            return CreateFallbackResult(submission);
        }

        var normalizedTitle = submission.Title.Replace("\r", " ").Replace("\n", " ").Trim();
        var requestPayload = new RelayIssueRequest(
            FeedbackIssueFormatter.GetLabel(submission.Type),
            normalizedTitle,
            submission.Description.Trim(),
            submission.Type == FeedbackType.BugReport && !string.IsNullOrWhiteSpace(submission.ReproductionSteps)
                ? submission.ReproductionSteps.Trim()
                : null,
            submission.IncludeDiagnostics,
            submission.IncludeDiagnostics && !string.IsNullOrWhiteSpace(submission.DiagnosticsText)
                ? submission.DiagnosticsText.Trim()
                : null);

        try
        {
            using var content = JsonContent.Create(requestPayload, options: JsonOptions);
            using var response = await _httpClient.PostAsync(_relayUri, content, cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                var created = await response.Content.ReadFromJsonAsync<RelayIssueResponse>(JsonOptions, cancellationToken).ConfigureAwait(false);
                if (FeedbackIssueFormatter.IsAllowedGitHubUrl(created?.Url))
                {
                    return new FeedbackSubmissionResult(true, created!.Url, null, UsedFallback: false);
                }

                return new FeedbackSubmissionResult(false, null, "The feedback service returned an invalid issue URL.");
            }

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnsupportedMediaType)
            {
                var serverError = await TryReadErrorAsync(response, cancellationToken).ConfigureAwait(false);
                return new FeedbackSubmissionResult(
                    false,
                    null,
                    serverError ?? "Please check your feedback fields and try again.");
            }

            // Relay is unconfigured (503), rate-limited (429), or temporarily failing (5xx): fall back to browser draft.
            return CreateFallbackResult(submission);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            // HTTP timeout (caller did not cancel): fall back gracefully.
            return CreateFallbackResult(submission);
        }
        catch (HttpRequestException)
        {
            return CreateFallbackResult(submission);
        }
        catch (JsonException)
        {
            return new FeedbackSubmissionResult(false, null, "The feedback service returned an unexpected response.");
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }

    private static FeedbackSubmissionResult CreateFallbackResult(FeedbackSubmission submission)
    {
        var url = FeedbackIssueFormatter.BuildPreFilledUrl(submission);
        return new FeedbackSubmissionResult(true, url, null, UsedFallback: true);
    }

    private static async Task<string?> TryReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var payload = await response.Content.ReadFromJsonAsync<RelayErrorResponse>(JsonOptions, cancellationToken).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(payload?.Error) ? null : payload.Error;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private sealed record RelayIssueRequest(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("reproductionSteps")] string? ReproductionSteps,
        [property: JsonPropertyName("includeDiagnostics")] bool IncludeDiagnostics,
        [property: JsonPropertyName("diagnosticsText")] string? DiagnosticsText);

    private sealed record RelayIssueResponse(
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("number")] int? Number);

    private sealed record RelayErrorResponse(
        [property: JsonPropertyName("error")] string? Error);
}
