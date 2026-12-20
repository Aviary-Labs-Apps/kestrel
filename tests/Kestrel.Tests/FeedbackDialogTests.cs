namespace Kestrel.Tests;

using System.Net;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;
using Kestrel.Services;
using Kestrel.ViewModels;
using Kestrel.Views;
using Xunit;

public sealed class FeedbackDialogTests
{
    private const string TestRelayUrl = "https://relay.example.com/issues";

    // ---------- STA thread helper ----------

    /// <summary>
    /// Runs <paramref name="body"/> on an STA thread (required to instantiate
    /// WPF controls and windows) and rethrows any exception on the test thread.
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

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public string? LastRequestBody { get; private set; }
        public Uri? LastRequestUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return await _handler(request, cancellationToken);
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
    public async Task OverlongTitle_FailsValidationWithoutCallingService()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.Title = new string('a', FeedbackIssueFormatter.MaxTitleLength + 1);
        vm.Description = "Valid description";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Empty(fake.Submissions);
        Assert.False(vm.IsSubmitted);
        Assert.Contains(FeedbackIssueFormatter.MaxTitleLength.ToString(), vm.ErrorMessage);
    }

    [Fact]
    public async Task BugReportSubmission_IncludesTrimmedReproStepsAndMapsToBugLabel()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        vm.SelectedType = FeedbackType.BugReport;
        vm.Title = "Game freezes";
        vm.Description = "The game freezes randomly.";
        vm.ReproductionSteps = "  1. Launch the game  ";
        await vm.SubmitCommand.ExecuteAsync(null);

        var submission = Assert.Single(fake.Submissions);
        Assert.Equal(FeedbackType.BugReport, submission.Type);
        Assert.Equal("bug", FeedbackIssueFormatter.GetLabel(submission.Type));
        Assert.Equal("1. Launch the game", submission.ReproductionSteps);

        var body = FeedbackIssueFormatter.FormatIssueBody(submission);
        Assert.DoesNotContain("## Game freezes", body);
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
    public void ViewModel_RaisesPropertyChangedForDependentProperties()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SelectedType = FeedbackType.FeatureSuggestion;
        vm.ErrorMessage = "Oops";

        Assert.Contains(nameof(FeedbackDialogViewModel.IsReproductionStepsVisible), changed);
        Assert.Contains(nameof(FeedbackDialogViewModel.HasErrorMessage), changed);
        Assert.True(vm.HasErrorMessage);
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
    public async Task IncludeDiagnosticsTrue_FencesDiagnosticsSafely()
    {
        var fake = new FakeIssueService();
        var diagnostics = new FeedbackDiagnostics("1.2.3", "Windows 11 Build 26300", new[] { "fps.avg", "```injected" });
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

        var body = FeedbackIssueFormatter.FormatIssueBody(submission);
        Assert.Contains("### Diagnostics", body);
        Assert.Contains("````", body);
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
    public async Task ServiceSuccess_SetsIsSubmittedCapturesUrlAndRaisesOpenEvent()
    {
        var fake = new FakeIssueService();
        var vm = new FeedbackDialogViewModel(fake);
        var openedUrls = new List<string>();
        vm.IssueUrlReadyToOpen += url => openedUrls.Add(url);

        vm.Title = "T";
        vm.Description = "D";
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.True(vm.IsSubmitted);
        Assert.False(vm.UsedFallback);
        Assert.Equal("https://github.com/danieledwardharrington/kestrel/issues/1", vm.SubmittedIssueUrl);
        Assert.Equal(new[] { "https://github.com/danieledwardharrington/kestrel/issues/1" }, openedUrls);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.CanSubmit);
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

    // ---------- Formatter & URL validation tests ----------

    [Fact]
    public void BuildPreFilledUrl_TruncatesVeryLongBody()
    {
        var submission = new FeedbackSubmission(
            FeedbackType.BugReport,
            "Huge bug",
            new string('x', 20000),
            null,
            false,
            null);

        var url = FeedbackIssueFormatter.BuildPreFilledUrl(submission);
        Assert.True(url.Length <= FeedbackIssueFormatter.MaxPreFilledUrlLength);
        Assert.StartsWith("https://github.com/danieledwardharrington/kestrel/issues/new?", url);
        Assert.Contains("Truncated", Uri.UnescapeDataString(url));
    }

    [Theory]
    [InlineData("https://github.com/danieledwardharrington/kestrel/issues/42", true)]
    [InlineData("https://github.com/danieledwardharrington/kestrel/issues/new?title=hi", true)]
    [InlineData("http://github.com/danieledwardharrington/kestrel/issues/42", false)]
    [InlineData("https://github.com/other/repo/issues/1", false)]
    [InlineData("https://github.com.evil.example/danieledwardharrington/kestrel/issues/1", false)]
    [InlineData("", false)]
    public void IsAllowedGitHubUrl_ValidatesSchemeHostAndPath(string url, bool expected)
    {
        Assert.Equal(expected, FeedbackIssueFormatter.IsAllowedGitHubUrl(url));
    }

    // ---------- GitHubIssueService relay tests ----------

    [Fact]
    public async Task GitHubIssueServiceWithoutRelayEndpoint_ReturnsPreFilledIssueUrlFallback()
    {
        using var service = new GitHubIssueService(relayEndpoint: null);
        var submission = new FeedbackSubmission(FeedbackType.BugReport, "Game freezes", "The game freezes.", "1. Launch the game", false, null);
        var result = await service.SubmitIssueAsync(submission);

        Assert.True(result.Success);
        Assert.True(result.UsedFallback);
        Assert.NotNull(result.IssueUrl);
        Assert.StartsWith("https://github.com/danieledwardharrington/kestrel/issues/new?", result.IssueUrl);
        Assert.Contains("title=Game%20freezes", result.IssueUrl);
        Assert.Contains("labels=bug", result.IssueUrl);
    }

    [Fact]
    public void GitHubIssueService_RejectsNonHttpsNonLoopbackRelayEndpoint()
    {
        Assert.Throws<ArgumentException>(() => new GitHubIssueService("http://relay.example.com/issues"));
    }

    [Fact]
    public async Task GitHubIssueServiceWithRelay_PostsSanitizedPayloadAndReturnsCreatedIssueUrl()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
        {
            var json = "{\"url\":\"https://github.com/danieledwardharrington/kestrel/issues/99\",\"number\":99}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });
        using var httpClient = new HttpClient(handler);
        using var service = new GitHubIssueService(TestRelayUrl, httpClient);

        var submission = new FeedbackSubmission(
            FeedbackType.BugReport,
            "Game\nfreezes",
            "  The game freezes.  ",
            "  1. Launch  ",
            true,
            "App version: 1.0");

        var result = await service.SubmitIssueAsync(submission);

        Assert.True(result.Success);
        Assert.False(result.UsedFallback);
        Assert.Equal("https://github.com/danieledwardharrington/kestrel/issues/99", result.IssueUrl);
        Assert.Equal(new Uri(TestRelayUrl), handler.LastRequestUri);

        using var doc = JsonDocument.Parse(handler.LastRequestBody!);
        Assert.Equal("bug", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("Game freezes", doc.RootElement.GetProperty("title").GetString());
        Assert.Equal("The game freezes.", doc.RootElement.GetProperty("description").GetString());
        Assert.Equal("1. Launch", doc.RootElement.GetProperty("reproductionSteps").GetString());
        Assert.True(doc.RootElement.GetProperty("includeDiagnostics").GetBoolean());
        Assert.Equal("App version: 1.0", doc.RootElement.GetProperty("diagnosticsText").GetString());
    }

    [Fact]
    public async Task GitHubIssueServiceWithRelay_SurfacesValidationError()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("{\"error\":\"Field 'title' is required.\"}", Encoding.UTF8, "application/json")
            }));
        using var httpClient = new HttpClient(handler);
        using var service = new GitHubIssueService(TestRelayUrl, httpClient);

        var result = await service.SubmitIssueAsync(new FeedbackSubmission(FeedbackType.BugReport, "T", "D"));

        Assert.False(result.Success);
        Assert.False(result.UsedFallback);
        Assert.Equal("Field 'title' is required.", result.ErrorMessage);
    }

    [Fact]
    public async Task GitHubIssueServiceWithRelay_RejectsUnexpectedRedirectUrl()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{\"url\":\"https://evil.example/issue\",\"number\":1}", Encoding.UTF8, "application/json")
            }));
        using var httpClient = new HttpClient(handler);
        using var service = new GitHubIssueService(TestRelayUrl, httpClient);

        var result = await service.SubmitIssueAsync(new FeedbackSubmission(FeedbackType.BugReport, "T", "D"));

        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task GitHubIssueServiceWithRelay_FallsBackToPreFilledUrlOnTransientErrors(HttpStatusCode statusCode)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)));
        using var httpClient = new HttpClient(handler);
        using var service = new GitHubIssueService(TestRelayUrl, httpClient);

        var result = await service.SubmitIssueAsync(new FeedbackSubmission(FeedbackType.FeatureSuggestion, "Idea", "Details"));

        Assert.True(result.Success);
        Assert.True(result.UsedFallback);
        Assert.StartsWith("https://github.com/danieledwardharrington/kestrel/issues/new?", result.IssueUrl);
        Assert.Contains("labels=enhancement", result.IssueUrl);
    }

    [Fact]
    public async Task GitHubIssueServiceWithRelay_FallsBackOnNetworkError()
    {
        var handler = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("offline"));
        using var httpClient = new HttpClient(handler);
        using var service = new GitHubIssueService(TestRelayUrl, httpClient);

        var result = await service.SubmitIssueAsync(new FeedbackSubmission(FeedbackType.BugReport, "T", "D"));

        Assert.True(result.Success);
        Assert.True(result.UsedFallback);
    }

    [Fact]
    public async Task GitHubIssueServiceWithRelay_PropagatesCallerCancellation()
    {
        var handler = new StubHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var httpClient = new HttpClient(handler);
        using var service = new GitHubIssueService(TestRelayUrl, httpClient);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.SubmitIssueAsync(new FeedbackSubmission(FeedbackType.BugReport, "T", "D"), cts.Token));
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

    [Fact]
    public void FeedbackDialog_ShowDialogAndCloseOnStaThread_DoesNotThrow()
    {
        RunOnSta(() =>
        {
            var fake = new FakeIssueService();
            var vm = new FeedbackDialogViewModel(fake);
            var dialog = new FeedbackDialog(vm);
            var wasVisible = false;
            var closedByCallback = false;

            Assert.True(dialog.ExtendsContentIntoTitleBar);

            var closeOperation = dialog.Dispatcher.BeginInvoke(
                DispatcherPriority.Background,
                () =>
                {
                    wasVisible = dialog.IsVisible;
                    closedByCallback = true;
                    dialog.Close();
                });

            try
            {
                dialog.ShowDialog();
            }
            finally
            {
                closeOperation.Abort();
                if (!closedByCallback && dialog.IsVisible)
                {
                    dialog.Close();
                }
            }

            Assert.True(wasVisible);
        });
    }

    [Fact]
    public void FeedbackTypeOptions_UseSpacedDisplayLabelsAndBindSelectedType()
    {
        var vm = new FeedbackDialogViewModel(new FakeIssueService());
        Assert.Equal(
            new[]
            {
                new FeedbackTypeOption(FeedbackType.BugReport, "Bug Report"),
                new FeedbackTypeOption(FeedbackType.FeatureSuggestion, "Feature Suggestion")
            },
            vm.FeedbackTypeOptions);

        RunOnSta(() =>
        {
            var dialog = new FeedbackDialog(vm);
            var comboBox = FindLogicalChild<ComboBox>(dialog);
            Assert.NotNull(comboBox);
            Assert.Equal("DisplayName", comboBox.DisplayMemberPath);
            Assert.Equal("Value", comboBox.SelectedValuePath);
            Assert.Equal(FeedbackType.BugReport, comboBox.SelectedValue);

            comboBox.SelectedValue = FeedbackType.FeatureSuggestion;
            Assert.Equal(FeedbackType.FeatureSuggestion, vm.SelectedType);
            Assert.False(vm.IsReproductionStepsVisible);
        });
    }

    [Fact]
    public void FeedbackDialog_DiagnosticsCheckboxLabel_WrapsText()
    {
        RunOnSta(() =>
        {
            var dialog = new FeedbackDialog(new FeedbackDialogViewModel(new FakeIssueService()));
            dialog.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary
            {
                Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark
            });
            dialog.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());

            var checkBox = FindLogicalChild<CheckBox>(dialog);
            Assert.NotNull(checkBox);

            var label = Assert.IsType<TextBlock>(checkBox.Content);
            Assert.Equal(System.Windows.TextWrapping.Wrap, label.TextWrapping);
            Assert.Contains("Include diagnostics", label.Text);
            Assert.Contains("enabled metric IDs only", label.Text);

            // Confirm the WPF-UI CheckBox template constrains width so the label wraps at narrow widths.
            var singleLineProbe = new TextBlock { Text = label.Text };
            singleLineProbe.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            var singleLineHeight = singleLineProbe.DesiredSize.Height;

            var content = Assert.IsAssignableFrom<System.Windows.FrameworkElement>(dialog.Content);
            content.Measure(new System.Windows.Size(260, 600));
            content.Arrange(new System.Windows.Rect(0, 0, 260, 600));
            content.UpdateLayout();

            Assert.True(label.ActualHeight > singleLineHeight * 1.5,
                $"Expected wrapped height > {singleLineHeight * 1.5:F1}, got {label.ActualHeight:F1} (ActualWidth={label.ActualWidth:F1})");
        });
    }

    private static T? FindLogicalChild<T>(System.Windows.DependencyObject root)
        where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is T match)
            {
                return match;
            }

            if (child is System.Windows.DependencyObject dep)
            {
                var found = FindLogicalChild<T>(dep);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        return null;
    }
}
