using BirkNext.Api.Controllers;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.BrowserAuthentication;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BirkNext.Api.Tests.BrowserAuthentication;

/// <summary>
/// 2026-12-14 (user: unattended login blocked by «Trenger mer informasjon» while the same account signs in by hand in Edge — «we need to know HOW
/// BirkNext signed in»): the run's facts are structured fields carried in the result and persisted with the trace; the Entra page's ids are parsed
/// into fields; one cause gives one headline, step text and status; the registration explanation adds the managed-device paragraph; «Validate with a
/// visible window» records Visible and changes nothing saved; the Live log line says browser, window, profile and the trace folder; a read-only
/// trace folder is reported, never hidden. No browser is started and no real Entra ID is contacted here.
/// </summary>
public sealed class UnattendedRunDiagnosticsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-unatt-diag-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    // ── Entra error page details ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void EntraDetails_AreParsedIntoFields_FromTheErrorPageAndItsMoreDetailsSection()
    {
        const string page = "You cannot access this right now Your sign-in was successful but does not meet the criteria to access this resource. " +
            "More details Troubleshooting details Error Code: 53003 Request Id: 7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c " +
            "Correlation Id: 0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d Timestamp: 2026-12-14T08:12:34.567Z App name: M2LB IP address: 10.1.2.3 Device platform: Windows 10";

        var (code, request, correlation, timestamp) = EntraIdLoginFlow.ParseDetails(page);

        code.Should().Be("53003");
        request.Should().Be("7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c");
        correlation.Should().Be("0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d");
        timestamp.Should().Be("2026-12-14T08:12:34.567Z");
    }

    [Fact]
    public void EntraDetails_OnlyIdLookingValues_AreKept_AndAADSTSIsTheCodeFallback()
    {
        var (code, request, correlation, timestamp) = EntraIdLoginFlow.ParseDetails("AADSTS50079: Request Id: see below Correlation Id: Copy Timestamp: soon");
        code.Should().Be("50079");
        request.Should().BeNull("page prose is never taken for an id");
        correlation.Should().BeNull();
        timestamp.Should().BeNull();
        EntraIdLoginFlow.ParseDetails("Velkommen").Should().Be(default((string?, string?, string?, string?)));
    }

    // ── One cause, one headline ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(UnattendedLoginOutcome.MfaRegistrationRequired, UnattendedBlockCause.MfaRegistrationRequired, "register MFA first", "blocked by Entra: MFA registration")]
    [InlineData(UnattendedLoginOutcome.MfaPromptRequired, UnattendedBlockCause.MfaPromptRequired, "asks for MFA", "blocked by Entra: MFA prompt")]
    [InlineData(UnattendedLoginOutcome.ConditionalAccessChallenge, UnattendedBlockCause.ConditionalAccessBlocked, "Blocked by Conditional Access", "blocked by Conditional Access")]
    public void EachCause_HeadlineStepMessageAndStatus_AreMadeFromTheSameClassification(UnattendedLoginOutcome outcome, UnattendedBlockCause cause, string headline, string status)
    {
        // The Entra flow writes the step detail and the stored message from the outcome; reading them back gives the same cause.
        var stepText = EntraIdLoginFlow.ChallengeMessage(outcome) + " The screen said: «…».";
        BrowserAuthenticationText.Cause(outcome, stepText).Should().Be(cause);
        BrowserAuthenticationText.Explain(outcome, stepText).Headline.Should().Contain(headline);
        BrowserAuthenticationText.CauseShort(cause).Should().Be(status);
        BrowserAuthenticationText.RequiresInteraction(outcome).Should().BeTrue("the Alert is a warning, like the pill");
        if (cause != UnattendedBlockCause.MfaRegistrationRequired)
            BrowserAuthenticationText.Explain(outcome, stepText).Headline.Should().NotContain("register", "a prompt or a policy block is not a registration");
    }

    [Theory]
    [InlineData("Unattended login blocked: Microsoft Entra ID asks the test account to register security information (MFA setup, «Trenger mer informasjon») before it may sign in.", UnattendedBlockCause.MfaRegistrationRequired)]
    [InlineData("Unattended login blocked: Microsoft Entra ID asks for MFA or another interactive verification. It was not answered.", UnattendedBlockCause.InteractiveStep)]
    [InlineData("fake", UnattendedBlockCause.InteractiveStep)]
    public void AnOlderStoredInteractiveOutcome_MapsConservatively(string message, UnattendedBlockCause expected)
    {
        BrowserAuthenticationText.Cause(UnattendedLoginOutcome.InteractiveChallengeDetected, message).Should().Be(expected);
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.InteractiveChallengeDetected, message).Headline.Should()
            .Be(expected == UnattendedBlockCause.MfaRegistrationRequired ? "Blocked by Entra: the test account must register MFA first" : "Microsoft Entra ID asks for MFA or another interactive step");
        BrowserAuthenticationText.Cause(UnattendedLoginOutcome.AuthenticationRejected, message).Should().Be(UnattendedBlockCause.None);
    }

    [Fact]
    public void Registration_WithAFreshChromiumProfile_ExplainsTheManagedDevice_WithMay_AndTheRealOptions()
    {
        var run = new UnattendedRunFacts
        {
            Browser = UnattendedLoginBrowser.Chromium, EdgeBlockedByPolicy = true, Hidden = true, FreshProfile = true,
            EntraRequestId = "7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c",
        };
        var plain = BrowserAuthenticationText.Explain(UnattendedLoginOutcome.MfaRegistrationRequired, EntraIdLoginFlow.ChallengeMessage(UnattendedLoginOutcome.MfaRegistrationRequired), run);

        plain.Context.Should().StartWith("Entra decides per sign-in.")
            .And.Contain("separate empty profile in bundled Chromium, because the company policy RemoteDebuggingAllowed = 0")
            .And.Contain("may demand MFA (or its registration)").And.NotContain(" is demanding")
            .And.Contain("Sign-in logs › Device info and Conditional Access for the request id below");
        plain.Next.Should().Contain("exclude the test account").And.Contain("RemoteDebuggingAllowed").And.Contain("run attended");
        plain.Next.Should().NotContainAny("skip", "bypass", "Hopp over");

        // With Edge itself (allowed), the Edge option is not offered; an MFA prompt gets no managed-device paragraph.
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.MfaRegistrationRequired, "x", run with { Browser = UnattendedLoginBrowser.Edge, EdgeBlockedByPolicy = false })
            .Next.Should().NotContain("RemoteDebuggingAllowed");
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.MfaPromptRequired, "x", run).Context.Should().BeNull();
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.ConditionalAccessChallenge, "x", run).Context.Should().Contain("Entra decides per sign-in");
    }

    // ── Which account Entra asked about, and where it stopped (2026-12-14, AVD intern sone) ───────────────────────────────────────

    private const string Test = "testbruker01@bufdir.no";
    private const string Other = "windows.bruker@bufdir.no";

    [Fact]
    public void TheAccountEntraNamed_IsClassified_AsTheTestAccount_AnotherAccount_OrNotShown()
    {
        BrowserAuthenticationText.ClassifyAccount(["TestBruker01@Bufdir.no"], Test).Should().Be((UnattendedEntraAccount.TestIdentity, (string?)null), "compared case-insensitively");
        BrowserAuthenticationText.ClassifyAccount([$"Trenger mer informasjon {Other}"], Test).Should().Be((UnattendedEntraAccount.OtherAccount, "bufdir.no"));
        BrowserAuthenticationText.ClassifyAccount(["Ajay Anand", null, ""], Test).Should().Be((UnattendedEntraAccount.NotShown, (string?)null), "a display name is not compared");
        BrowserAuthenticationText.ClassifyAccount([Other, Test], Test).Account.Should().Be(UnattendedEntraAccount.TestIdentity, "the test account named on the screen");
    }

    [Fact]
    public void AnotherAddress_IsNeverShown_OnlyItsDomain_AndTheTestAccountStaysItself()
    {
        var masked = BrowserAuthenticationText.MaskAccounts($"{Other} · Trenger mer informasjon · {Test}", Test);
        masked.Should().NotContain(Other).And.Contain("a different account (@bufdir.no)").And.Contain(Test);
        var facts = new UnattendedRunFacts { EntraAccount = UnattendedEntraAccount.OtherAccount, EntraAccountDomain = "bufdir.no", StoppedBefore = UnattendedStoppedBefore.Username };
        BrowserAuthenticationText.EntraAccountText(facts).Should().Be("a different account than the test account (@bufdir.no)");
        BrowserAuthenticationText.LogSummary(facts with { Browser = UnattendedLoginBrowser.Edge })
            .Should().Be("browser Edge; hidden; empty profile; Entra asked about: a different account than the test account (@bufdir.no); stopped before BirkNext typed the test account's username");
    }

    [Theory]
    [InlineData(UnattendedEntraAccount.OtherAccount, UnattendedStoppedBefore.AfterPassword, false)]
    [InlineData(UnattendedEntraAccount.NotShown, UnattendedStoppedBefore.Username, false)]
    [InlineData(UnattendedEntraAccount.TestIdentity, UnattendedStoppedBefore.Username, true)]
    [InlineData(UnattendedEntraAccount.NotShown, UnattendedStoppedBefore.Password, true)]
    [InlineData(UnattendedEntraAccount.NotShown, UnattendedStoppedBefore.AfterPassword, true)]
    public void TheCauseSpecificText_IsKept_OnlyWhenTheTestAccountWasUsed(UnattendedEntraAccount account, UnattendedStoppedBefore stopped, bool kept) =>
        BrowserAuthenticationText.TestAccountReached(account, stopped).Should().Be(kept);

    [Fact]
    public void ProofUpBeforeTheUsername_WithAnotherAccount_ExplainsSingleSignOn_NeverTheTestAccountsRegistration()
    {
        var run = new UnattendedRunFacts
        {
            Browser = UnattendedLoginBrowser.Edge, EntraAccount = UnattendedEntraAccount.OtherAccount, EntraAccountDomain = "bufdir.no",
            StoppedBefore = UnattendedStoppedBefore.Username, EntraRequestId = "7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c",
        };
        var message = EntraIdLoginFlow.ChallengeMessage(UnattendedLoginOutcome.EntraUsedOtherSignIn, otherAccountShown: true) + " The screen said: «Trenger mer informasjon».";
        var plain = BrowserAuthenticationText.Explain(UnattendedLoginOutcome.EntraUsedOtherSignIn, message, run);

        BrowserAuthenticationText.Cause(UnattendedLoginOutcome.EntraUsedOtherSignIn, message).Should().Be(UnattendedBlockCause.OtherSignIn);
        plain.Headline.Should().Be("Entra stopped before the test account was used");
        plain.What.Should().Be("Microsoft Entra ID stopped before BirkNext entered the test account and showed a different account. The browser may have been signed in automatically with the Windows account on this machine (single sign-on), so Entra asked about that account, not the test account. Your own InPrivate window does not do this, which is why the manual sign-in works.");
        plain.Next.Should().Contain("Check which account the Entra screen names").And.Contain("which user the sign-in log shows for the request id below").And.Contain("run attended");
        (plain.Headline + plain.What + plain.Next + message).Should().NotContain("must register").And.NotContain("test account to register");
        plain.Context.Should().BeNull();
        BrowserAuthenticationText.CauseShort(UnattendedBlockCause.OtherSignIn).Should().Be("blocked: Entra used another sign-in");
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.EntraUsedOtherSignIn, EntraIdLoginFlow.ChallengeMessage(UnattendedLoginOutcome.EntraUsedOtherSignIn), null)
            .What.Should().NotContain("showed a different account", "only said when Entra named one");
    }

    [Fact]
    public void ProofUpAfterThePassword_ForTheTestAccount_KeepsTheRegisterMfaText()
    {
        var run = new UnattendedRunFacts { EntraAccount = UnattendedEntraAccount.TestIdentity, StoppedBefore = UnattendedStoppedBefore.AfterPassword };
        BrowserAuthenticationText.TestAccountReached(run.EntraAccount!.Value, run.StoppedBefore!.Value).Should().BeTrue();
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.MfaRegistrationRequired, EntraIdLoginFlow.ChallengeMessage(UnattendedLoginOutcome.MfaRegistrationRequired), run)
            .Headline.Should().Be("Blocked by Entra: the test account must register MFA first");
    }

    [Fact]
    public void AnOlderRun_WithoutTheseFields_SaysNotRecorded()
    {
        BrowserAuthenticationText.EntraAccountText(new UnattendedRunFacts()).Should().Be("not recorded in this run");
        BrowserAuthenticationText.StoppedText(null).Should().Be("not recorded in this run");
        BrowserAuthenticationText.LogSummary(new UnattendedRunFacts { Browser = UnattendedLoginBrowser.Edge }).Should().NotContain("Entra asked about");
        System.Text.Json.JsonSerializer.Deserialize<UnattendedRunFacts>("{\"UserAgent\":\"x\"}")!.EntraAccount.Should().BeNull("an older facts file has no such field");
    }

    // ── The run's facts: result, Live log, trace ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheRunResult_CarriesItsFacts_AndTheLiveLogLineSaysBrowserWindowProfileAndTraceFolder()
    {
        var log = new ListLogger<UnattendedLoginRunner>();
        var trace = Path.Combine(_dir, "diagnostics");
        var runner = new UnattendedLoginRunner(new EdgeBlockedLauncher(), log, diagnosticsDirectory: trace);

        var (attempt, _) = await runner.RunAsync<bool>(Settings(), new UnattendedLoginCredential("testbruker01@bufdir.no", "pw-never-logged-1"), null, default);

        attempt.Outcome.Should().Be(UnattendedLoginOutcome.BrowserUnavailable);
        attempt.Run.Should().NotBeNull();
        attempt.Run!.EdgeBlockedByPolicy.Should().BeTrue();
        attempt.Run.Hidden.Should().BeTrue();
        attempt.Run.FreshProfile.Should().BeTrue();
        attempt.Run.Machine.Should().Be(Environment.MachineName);
        attempt.Run.User.Should().Be(Environment.UserName);
        attempt.Run.TraceFolder.Should().Be(trace);
        attempt.Run.TraceProblem.Should().BeNull();
        attempt.Run.StartedAt.Should().BeCloseTo(DateTimeOffset.Now, TimeSpan.FromMinutes(1));

        var line = log.Messages.Single(m => m.StartsWith("Unattended browser login finished.", StringComparison.Ordinal));
        line.Should().Contain("browser none started (Edge blocked by policy); hidden; empty profile").And.Contain($"trace folder {trace}");
        string.Join("\n", log.Messages).Should().NotContain("pw-never-logged-1");
    }

    [Fact]
    public void TheLogSummary_NamesChromiumAndThePolicy()
    {
        BrowserAuthenticationText.LogSummary(new UnattendedRunFacts { Browser = UnattendedLoginBrowser.Chromium, EdgeBlockedByPolicy = true, Hidden = true })
            .Should().Be("browser Chromium (Edge blocked by policy); hidden; empty profile");
        BrowserAuthenticationText.LogSummary(new UnattendedRunFacts { Browser = UnattendedLoginBrowser.Edge, Hidden = false }).Should().Be("browser Edge; visible; empty profile");
        BrowserAuthenticationText.TraceLogText(new UnattendedRunFacts { TraceFolder = @"S:\share\App_Data", TraceProblem = "Access denied" })
            .Should().Be(@"trace not saved: Access denied (folder: S:\share\App_Data)");
    }

    [Fact]
    public async Task ThePersistedTrace_RoundTripsItsFacts_AndAnOlderTraceHasNone()
    {
        var facts = new UnattendedRunFacts
        {
            Browser = UnattendedLoginBrowser.Chromium, BrowserVersion = "130.0.6723.31", EdgeBlockedByPolicy = true, Hidden = true, FreshProfile = true,
            UserAgent = "Mozilla/5.0 … HeadlessChrome/130.0.6723.31", StartedAt = DateTimeOffset.Parse("2026-12-14T09:00:00+01:00"),
            EntraErrorCode = "53003", EntraRequestId = "7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c", EntraCorrelationId = "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d",
            EntraTimestamp = "2026-12-14T08:12:34.567Z", Machine = "AVD-01", User = "tester",
        };
        var trace = UnattendedLoginTrace.Start(_dir, "https://m2lbqa.example.test")!;
        trace.Note("action: password typed (hidden) and submitted once");
        await trace.SaveAsync(nameof(UnattendedLoginOutcome.MfaRegistrationRequired), "blocked", facts);

        var view = LoggingController.ReadTrace(_dir);
        view.Run.Should().BeEquivalentTo(facts);
        view.Outcome.Should().Be(nameof(UnattendedLoginOutcome.MfaRegistrationRequired));
        view.Failed.Should().BeTrue("«Last run» opens by itself");
        view.Lines.Should().Contain(l => l.Contains("how BirkNext signed in: Bundled Chromium (Edge not allowed"));
        view.Lines.Should().Contain(l => l.Contains("by " + Environment.UserName), "the trace says who ran it");
        view.SaveProblem.Should().BeNull();

        // An older trace (lines only) shows «not recorded in this run».
        File.Delete(Path.Combine(_dir, BirkNext.Logging.UnattendedTraceFiles.FactsFile));
        LoggingController.ReadTrace(_dir).Run.Should().BeNull();
        LoggingController.ReadTrace(_dir).Lines.Should().NotBeEmpty();
    }

    [Fact]
    public async Task AReadOnlyTraceFolder_IsReported_InTheResult_LastRun_AndTheLiveLog_AndTheFactsAreKept()
    {
        Directory.CreateDirectory(_dir);
        var blocked = Path.Combine(_dir, "not-a-folder");
        await File.WriteAllTextAsync(blocked, "a file where the trace folder should be: creating the folder fails like a read-only share");
        var log = new ListLogger<UnattendedLoginRunner>();
        var runner = new UnattendedLoginRunner(new EdgeBlockedLauncher(), log, diagnosticsDirectory: blocked);

        var (attempt, _) = await runner.RunAsync<bool>(Settings(), new UnattendedLoginCredential("testbruker01@bufdir.no", "pw"), null, default);

        attempt.Run!.TraceProblem.Should().NotBeNullOrWhiteSpace();
        attempt.Run.TraceFolder.Should().Be(blocked);
        attempt.Run.EdgeBlockedByPolicy.Should().BeTrue("the facts are kept in the result without a saved trace");
        log.Messages.Should().Contain(m => m.StartsWith("Unattended browser login finished.", StringComparison.Ordinal) && m.Contains("trace not saved") && m.Contains(blocked));
        log.Messages.Should().Contain(m => m.Contains("the trace could not be saved") && m.Contains(blocked));

        var lastRun = LoggingController.ReadTrace(blocked);
        lastRun.SaveProblem.Should().StartWith("The trace could not be saved: ").And.EndWith($"(folder: {blocked})");
    }

    // ── «Validate with a visible window» ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ValidateWithAVisibleWindow_RecordsVisible_AsAComparison_AndChangesNothingSaved()
    {
        var store = new UnattendedLoginStore(_dir);
        var launcher = new EdgeBlockedLauncher();
        var service = new UnattendedLoginService(store, new UnattendedLoginRunner(launcher, NullLogger<UnattendedLoginRunner>.Instance), TimeProvider.System,
            NullLogger<UnattendedLoginService>.Instance, visibleWindowUnavailable: () => null);
        service.Save(UnattendedLoginConfigurationTests.Request()).Errors.Should().BeEmpty();
        var settingsFile = Directory.GetFiles(_dir, "*.json").Single();
        var before = await File.ReadAllBytesAsync(settingsFile);

        var result = await service.ValidateAsync(visibleWindow: true, default);

        launcher.VisibleWindow.Should().BeTrue("the browser is started with its window shown");
        result.Comparison.Should().BeTrue();
        result.Run!.Hidden.Should().BeFalse();
        BrowserAuthenticationText.WindowText(result.Run).Should().Be("Visible");
        (await File.ReadAllBytesAsync(settingsFile)).Should().Equal(before, "a comparison changes no saved validation, mode or setting");
        result.View.LastValidation.Should().BeNull();
        result.View.Enabled.Should().BeTrue();

        // The ordinary validation is hidden and is saved.
        var hidden = await service.ValidateAsync(default);
        launcher.VisibleWindow.Should().BeFalse();
        hidden.Run!.Hidden.Should().BeTrue();
        hidden.View.LastValidation!.Run!.Hidden.Should().BeTrue("the facts are stored with the validation");
    }

    [Fact]
    public async Task ValidateWithAVisibleWindow_WithoutADisplay_IsRefused_WithItsReason_AndStartsNoBrowser()
    {
        var store = new UnattendedLoginStore(_dir);
        var launcher = new EdgeBlockedLauncher();
        var service = new UnattendedLoginService(store, new UnattendedLoginRunner(launcher, NullLogger<UnattendedLoginRunner>.Instance), TimeProvider.System,
            NullLogger<UnattendedLoginService>.Instance, visibleWindowUnavailable: () => "BirkNext runs as a service without a desktop here.");
        service.Save(UnattendedLoginConfigurationTests.Request()).Errors.Should().BeEmpty();

        service.View().VisibleWindowAvailable.Should().BeFalse();
        service.View().VisibleWindowUnavailableReason.Should().Contain("service");
        var result = await service.ValidateAsync(visibleWindow: true, default);
        result.Message.Should().Contain("without a desktop");
        launcher.Launches.Should().Be(0);
    }

    // ── Status everywhere ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(nameof(UnattendedLoginOutcome.MfaRegistrationRequired), "x", "Blocked by Entra: MFA registration", "must register MFA")]
    [InlineData(nameof(UnattendedLoginOutcome.MfaPromptRequired), "x", "Blocked by Entra: MFA prompt", "MFA prompt")]
    [InlineData(nameof(UnattendedLoginOutcome.ConditionalAccessChallenge), "x", "Blocked by Conditional Access", "Conditional Access")]
    [InlineData(nameof(UnattendedLoginOutcome.InteractiveChallengeDetected), "asks the test account to register security information", "Blocked by Entra: MFA registration", "must register MFA")]
    public void TheCardAndTheReadiness_NameTheCause_AndRunAttended(string stored, string message, string card, string reason)
    {
        var store = new UnattendedLoginStore(_dir);
        var service = new UnattendedLoginService(store, new UnattendedLoginRunner(new EdgeBlockedLauncher(), NullLogger<UnattendedLoginRunner>.Instance), TimeProvider.System,
            NullLogger<UnattendedLoginService>.Instance, visibleWindowUnavailable: () => null);
        service.Save(UnattendedLoginConfigurationTests.Request()).Errors.Should().BeEmpty();
        var settings = store.Load()!;
        store.Save(settings with { LastValidation = new StoredValidation(stored, message, DateTimeOffset.UtcNow, UnattendedLoginService.Fingerprint(settings), 10) });

        var view = service.View();
        view.ConnectionStatus.Should().Be(UnattendedConnectionStatus.RequiresInteraction);
        view.ConnectionStatusLabel.Should().Be(card);
        view.LastValidation!.Run.Should().BeNull("an older validation has no facts: «not recorded in this run»");
        var readiness = service.AutomatedReadiness();
        readiness.Available.Should().BeFalse();
        readiness.Reason.Should().Contain(reason).And.Contain("Run attended").And.NotContain("validation failed");
    }

    private static UnattendedLoginSettings Settings() => new()
    {
        Enabled = true, IdentityAlias = "testbruker01@bufdir.no", LoginUrl = "https://m2lbqa.example.test", Provider = UnattendedLoginProvider.MicrosoftEntraId,
    };

    /// <summary>Behaves like a PC where the Edge policy forbids automation and no other browser starts (no browser is ever launched).</summary>
    private sealed class EdgeBlockedLauncher : IUnattendedLoginBrowserLauncher
    {
        public bool? VisibleWindow { get; private set; }
        public int Launches { get; private set; }

        public Task<(Microsoft.Playwright.IPlaywright Playwright, Microsoft.Playwright.IBrowser Browser)> LaunchAsync(CancellationToken ct) =>
            LaunchAsync(UnattendedLoginBrowser.Edge, UnattendedLoginBrowser.Chromium, false, ct);

        public Task<(Microsoft.Playwright.IPlaywright Playwright, Microsoft.Playwright.IBrowser Browser)> LaunchAsync(UnattendedLoginBrowser automation, UnattendedLoginBrowser fallback,
            bool visibleWindow, CancellationToken ct)
        {
            Launches++;
            VisibleWindow = visibleWindow;
            UnattendedRunRecorder.Current?.Update(f => f with { EdgeBlockedByPolicy = true });
            throw new InvalidOperationException("Microsoft Edge: blocked by the Edge policy RemoteDebuggingAllowed = 0 | bundled Chromium: not installed in this test");
        }
    }
}
