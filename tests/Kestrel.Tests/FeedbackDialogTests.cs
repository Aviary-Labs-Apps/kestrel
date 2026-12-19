namespace Kestrel.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Xunit;

public sealed class FeedbackDialogTests
{
    // ---------- STA thread helper ----------

    /// <summary>
    /// Runs <paramref name="body"/> on an STA thread (required to instantiate
    /// WPF brushes and windows) and rethrows any exception on the test thread.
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
            ExceptionDispatchInfo.Capture(captured).Throw();
        }
    }

    // ---------- Test doubles ----------

    private sealed class FakeIssueService : IGitHubIssueService
    {
        public List<FeedbackSubmission> Submissions { get; } = new();
        public FeedbackSubmissionResult Result { get; set; } =
            new(true, "https://github.com/danieledwardharrington/kestrel/issues/1", null);
        public Exception? Throw { get; set; }

        public Task<FeedbackSubmissionResult> SubmitIssueAsync(FeedbackSubmission submission, CancellationToken cancellationToken = default)
        {
            Submissions.Add(submission);
            if (Throw is not null)
            {
                throw Throw;
            }

            return Task.FromResult(Result);
        }
    }

    // ---------- ViewModel / formatter tests ----------

    [Fact]
    public async Task EmptyTitle_FailsValidationWithoutCallingService()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.Title = "   ";
        vm.Description = "A description.";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Empty(fake.Submissions);
        Assert.False(vm.IsSubmitted);
        Assert.Contains("Title", vm.ErrorMessage);
    }

    [Fact]
    public async Task EmptyDescription_FailsValidationWithoutCallingService()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.Title = "A title";
        vm.Description = "   ";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Empty(fake.Submissions);
        Assert.False(vm.IsSubmitted);
        Assert.Contains("Description", vm.ErrorMessage);
    }

    [Fact]
    public async Task BugReportSubmission_IncludesReproStepsAndMapsToBugLabel()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.SelectedType = FeedbackType.BugReport;
        vm.Title = "Game freezes";
        vm.Description = "The game freezes randomly.";
        vm.ReproductionSteps = "1. Launch the game";
        await vm.SubmitCommand.ExecuteAsync(null);

        var submission = Assert.Single(fake.Submissions);
        Assert.Equal(FeedbackType.BugReport, submission.Type);
        Assert.Equal("bug", FeedbackIssueFormatter.GetLabel(submission.Type));
        Assert.Equal("1. Launch the game", submission.ReproductionSteps);

        var body = FeedbackIssueFormatter.FormatIssueBody(submission);
        Assert.Contains("1. Launch the game", body);
    }

    [Fact]
    public async Task FeatureSuggestionSubmission_MapsToEnhancementLabelAndSkipsReproSteps()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.SelectedType = FeedbackType.FeatureSuggestion;
        vm.Title = "Add a dark mode";
        vm.Description = "It would be nice to have a dark mode.";
        vm.ReproductionSteps = "1. Do something";
        Assert.False(vm.IsReproductionStepsVisible);
        await vm.SubmitCommand.ExecuteAsync(null);

        var submission = Assert.Single(fake.Submissions);
        Assert.Equal(FeedbackType.FeatureSuggestion, submission.Type);
        Assert.Equal("enhancement", FeedbackIssueFormatter.GetLabel(submission.Type));
        Assert.Null(submission.ReproductionSteps);
    }

    [Fact]
    public async Task IncludeDiagnosticsFalse_OmitsDiagnosticsFromSubmissionAndBody()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.SelectedType = FeedbackType.BugReport;
        vm.Title = "T";
        vm.Description = "D";
        vm.IncludeDiagnostics = false;
        await vm.SubmitCommand.ExecuteAsync(null);

        var submission = Assert.Single(fake.Submissions);
        Assert.False(submission.IncludeDiagnostics);
        Assert.Null(submission.DiagnosticsText);

        var body = FeedbackIssueFormatter.FormatIssueBody(submission);
        Assert.DoesNotContain("Diagnostics", body);
        Assert.DoesNotContain("App version", body);
    }

    [Fact]
    public async Task IncludeDiagnosticsTrue_IncludesAppOsVersionMetadata()
    {
        var fake = new FakeIssueService();
        var diagnostics = new FeedbackDiagnostics("1.2.3", "Windows 11 Build 26300", new[] { "fps.avg", "cpu.load" });
        var vm = new FeedbackDialogViewModel(fake, () => diagnostics);
        vm.SelectedType = FeedbackType.BugReport;
        vm.Title = "T";
        vm.Description = "D";
        vm.IncludeDiagnostics = true;
        await vm.SubmitCommand.ExecuteAsync(null);

        var submission = Assert.Single(fake.Submissions);
        Assert.True(submission.IncludeDiagnostics);
        Assert.NotNull(submission.DiagnosticsText);
        Assert.Contains("App version: 1.2.3", submission.DiagnosticsText);
        Assert.Contains("Windows OS build: Windows 11 Build 26300", submission.DiagnosticsText);
        Assert.Contains("fps.avg", submission.DiagnosticsText);

        var body = FeedbackIssueFormatter.FormatIssueBody(submission);
        Assert.Contains("### Diagnostics", body);
        Assert.Contains("App version: 1.2.3", body);
    }

    [Fact]
    public async Task ServiceError_SetsErrorMessageAndLeavesIsSubmittedFalse()
    {
        var fake = new FakeIssueService();
        fake.Result = new FeedbackSubmissionResult(false, null, "GitHub is unavailable.");
        var vm = new FeedbackDialogViewModel(fake);
        vm.Title = "T";
        vm.Description = "D";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.False(vm.IsSubmitted);
        Assert.Equal("GitHub is unavailable.", vm.ErrorMessage);
        Assert.Null(vm.SubmittedIssueUrl);
    }

    [Fact]
    public async Task ServiceSuccess_SetsIsSubmittedTrueAndCapturesIssueUrl()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.Title = "T";
        vm.Description = "D";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.True(vm.IsSubmitted);
        Assert.Equal("https://github.com/danieledwardharrington/kestrel/issues/1", vm.SubmittedIssueUrl);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task ServiceThrows_SetsErrorMessageWithoutCrashing()
    {
        var fake = new FakeIssueService();
        fake.Throw = new InvalidOperationException("boom");
        var vm = new FeedbackDialogViewModel(fake);
        vm.Title = "T";
        vm.Description = "D";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.False(vm.IsSubmitted);
        Assert.Contains("boom", vm.ErrorMessage);
    }

    [Fact]
    public async Task ServiceCancellation_SetsUserFriendlyErrorMessage()
    {
        var fake = new FakeIssueService();
        fake.Throw = new OperationCanceledException();
        var vm = new FeedbackDialogViewModel(fake);
        vm.Title = "T";
        vm.Description = "D";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.False(vm.IsSubmitted);
        Assert.Contains("cancelled", vm.ErrorMessage);
    }

    [Fact]
    public async Task GitHubIssueServiceWithoutTokenProvider_ReturnsPreFilledIssueUrl()
    {
        var service = new GitHubIssueService();
        var submission = new FeedbackSubmission(FeedbackType.BugReport, "Game freezes", "The game freezes.", "1. Launch the game", false, null);
        var result = await service.SubmitIssueAsync(submission);

        Assert.True(result.Success);
        Assert.NotNull(result.IssueUrl);
        Assert.StartsWith("https://github.com/danieledwardharrington/kestrel/issues/new?", result.IssueUrl);
        Assert.Contains("title=Game%20freezes", result.IssueUrl);
        Assert.Contains("labels=bug", result.IssueUrl);
    }

    // ---------- FeedbackDialog XAML instantiation (STA) ----------

    [Fact]
    public void FeedbackDialog_XAMLInstantiatesCleanlyOnStaThread()
    {
        RunOnSta(() =>
        {
            var fake = new FakeIssueService();
            var vm = new FeedbackDialogViewModel(fake);
            var dialog = new FeedbackDialog(vm);
            Assert.NotNull(dialog);
            Assert.Same(vm, dialog.DataContext);
        });
    }
}
