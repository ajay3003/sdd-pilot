using BirkNext.BrowserAuthentication;
using BirkNext.Logging;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 (user: unattended login blocked by «Trenger mer informasjon» while the same account signs in by hand in Edge; «Last run» showed only
/// the outcome sentence): «How BirkNext signed in» on the validation result and in «Last run» (with a copy field for the Entra ids), «Last run» open
/// on failure with every trace line and screenshot, «not recorded» for an older run, «Validate with a visible window» (tooltip, disabled reason,
/// never changes the mode), a trace that could not be saved and whose run it is, the cause in the header pill and on a tool page, and no secret
/// in the markup.
/// </summary>
public sealed class UnattendedDiagnosticsUiTests : BunitContext
{
    private const string Password = "S3cret!-never-rendered-42";
    private const string RequestId = "7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c";
    private readonly Fake _api = new();
    private readonly Mock<ILoggingApiService> _logging = new();

    private static readonly UnattendedRunFacts Facts = new()
    {
        Browser = UnattendedLoginBrowser.Chromium, BrowserVersion = "130.0.6723.31", EdgeBlockedByPolicy = true, Hidden = true, FreshProfile = true,
        UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) HeadlessChrome/130.0.6723.31", StartedAt = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.FromHours(1)),
        EntraRequestId = RequestId, EntraCorrelationId = "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d", EntraTimestamp = "2026-12-14T08:12:34.567Z",
        Machine = "AVD-INTERN-07", User = "tester1", TraceFolder = @"S:\BirkNext\App_Data\browser-authentication\unattended-login-diagnostics",
    };

    private const string RegistrationMessage = "Unattended login blocked: Microsoft Entra ID asks the test account to register security information (MFA setup, «Trenger mer informasjon») before it may sign in. BirkNext does not skip or answer it. The screen said: «Trenger mer informasjon».";

    public UnattendedDiagnosticsUiTests()
    {
        Services.AddSingleton<IBrowserAuthenticationApiService>(_api);
        var targets = new Mock<IFrontendAnalysisSettingsService>();
        targets.SetupGet(t => t.ActiveProfile).Returns(new FrontendAnalysisProfile { Id = "qa", Name = "QA", TargetUrl = "https://m2lbqa.example.test/" });
        Services.AddSingleton(targets.Object);
        _logging.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(true, DateTimeOffset.UtcNow,
            ["      5 ms  run started 2026-12-14 09:00:00 +01:00 for https://m2lbqa.example.test on AVD-INTERN-07 by tester1",
             "  16354 ms  browser engine: Microsoft Edge skipped — the Edge policy RemoteDebuggingAllowed = 0 forbids automation on this PC",
             "  27693 ms  action: password typed (hidden) and submitted once",
             "  28625 ms  outcome MfaRegistrationRequired: Unattended login blocked"], ["step-01.png", "step-02.png"], [])
        { Run = Facts, Outcome = nameof(UnattendedLoginOutcome.MfaRegistrationRequired), Folder = Facts.TraceFolder });
        _logging.Setup(a => a.ImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("data:image/png;base64,AA==");
        Services.AddSingleton(_logging.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static UnattendedLoginView Blocked(UnattendedLoginOutcome outcome, string message, UnattendedRunFacts? run, bool visibleAvailable = true) => new()
    {
        Configured = true, Enabled = true, IdentityAlias = "testbruker01@bufdir.no", TestIdentity = "testbruker01@bufdir.no", Provider = UnattendedLoginProvider.MicrosoftEntraId,
        LoginUrl = "https://m2lbqa.example.test", State = UnattendedLoginState.ValidationFailed, StateLabel = "Validation failed",
        ConnectionStatus = UnattendedConnectionStatus.RequiresInteraction, ConnectionStatusLabel = "Blocked by Entra: MFA registration",
        VisibleWindowAvailable = visibleAvailable, VisibleWindowUnavailableReason = visibleAvailable ? null : "BirkNext runs as a service without a desktop here, so no browser window can be shown.",
        LastValidation = new(outcome, message, DateTimeOffset.UtcNow, true, 28_000)
        {
            Run = run,
            Steps = [new("authentication", "Authentication completion", UnattendedLoginStepStatus.RequiresInteraction, message)],
        },
    };

    [Fact]
    public void A_failed_validation_shows_how_BirkNext_signed_in_with_a_copy_field_and_opens_Last_run_with_every_line_and_screenshot()
    {
        _api.View = Blocked(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, Facts);
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-how]"));
        var how = page.Find("[data-testid=ba-how]");
        how.TextContent.Should().Contain("How BirkNext signed in");
        Term(how, "Browser").Should().Contain("Bundled Chromium (Edge not allowed: company policy RemoteDebuggingAllowed = 0)");
        Term(how, "Window").Should().Be("Hidden");
        Term(how, "Profile").Should().Be("Separate empty BirkNext profile: not signed in to Windows or a work account");
        Term(how, "User agent").Should().Contain("HeadlessChrome/130");
        Term(how, "Entra request id").Should().Be(RequestId);
        Term(how, "Run by").Should().Be("tester1 on AVD-INTERN-07");
        page.Find("[data-testid=ba-how-entra-text]").TextContent.Should().Contain($"Request Id: {RequestId}").And.Contain("Correlation Id: 0a1b2c3d").And.Contain("Timestamp: 2026-12-14T08:12:34.567Z");
        page.Find("[data-testid=ba-how-entra-copy]").GetAttribute("title").Should().Contain("nothing is sent");

        // One cause: the Alert's headline, its data-cause and the step say registration; the managed-device paragraph says «may».
        var box = page.Find("[data-testid=ba-result-box]");
        box.GetAttribute("data-cause").Should().Be(nameof(UnattendedBlockCause.MfaRegistrationRequired));
        box.TextContent.Should().Contain("Blocked by Entra: the test account must register MFA first").And.NotContain("Microsoft Entra ID asks for MFA");
        page.Find("[data-testid=ba-plain-context]").TextContent.Should().Contain("Entra decides per sign-in").And.Contain("may demand MFA").And.Contain("RemoteDebuggingAllowed = 0");
        page.Find("[data-testid=ba-plain-next]").TextContent.Should().Contain("exclude the test account").And.Contain("run attended").And.NotContain("bypass");
        page.Find("[data-testid=ba-step]").TextContent.Should().Contain("register security information");

        // «Last run» is open by itself, with how it signed in, every trace line and the screenshots.
        page.Find("[data-testid=ba-last-run]").HasAttribute("open").Should().BeTrue("a failed run opens «Last run»");
        page.WaitForAssertion(() => page.Find("[data-testid=lg-trace-lines]").TextContent.Should().Contain("Microsoft Edge skipped").And.Contain("outcome MfaRegistrationRequired"));
        page.Find("[data-testid=lg-trace-how]").TextContent.Should().Contain("Bundled Chromium");
        page.FindAll("[data-testid=lg-trace-image]").Should().HaveCount(2);
        page.Find("[data-testid=lg-trace-run-by]").TextContent.Should().Contain("Run by tester1 on AVD-INTERN-07").And.Contain(@"S:\BirkNext\App_Data");
    }

    [Fact]
    public void An_older_validation_and_an_older_trace_say_not_recorded_in_this_run()
    {
        _logging.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UnattendedLoginTraceView(true, DateTimeOffset.UtcNow, ["      5 ms  run started", "  9 ms  outcome ConditionalAccessChallenge: blocked"], [], ["window 1: …"]));
        _api.View = Blocked(UnattendedLoginOutcome.InteractiveChallengeDetected, "Unattended login blocked: Microsoft Entra ID asks for MFA or another interactive verification.", run: null);
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-how]"));
        Term(page.Find("[data-testid=ba-how]"), "Browser").Should().Be("not recorded in this run");
        Term(page.Find("[data-testid=ba-how]"), "Entra request id").Should().Be("not recorded in this run");
        page.FindAll("[data-testid=ba-how-entra]").Should().BeEmpty("nothing to copy");
        page.Find("[data-testid=ba-result-box]").TextContent.Should().Contain("Microsoft Entra ID asks for MFA or another interactive step", "an older outcome maps conservatively");
        page.WaitForAssertion(() => Term(page.Find("[data-testid=lg-trace-how]"), "Window").Should().Be("not recorded in this run"));
        page.Find("[data-testid=lg-trace-run-by]").TextContent.Should().Contain("Who ran it: not recorded in this run");
        page.Find("[data-testid=lg-trace-lines]").TextContent.Should().Contain("run started").And.Contain("outcome ConditionalAccessChallenge");
    }

    [Fact]
    public void Validate_with_a_visible_window_has_a_tooltip_runs_a_comparison_and_never_changes_the_mode()
    {
        _api.View = Blocked(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, Facts);
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-validate-visible]"));
        var button = page.Find("[data-testid=ba-validate-visible]");
        button.GetAttribute("title").Should().Contain("same validation with the browser window shown").And.Contain("does not change the saved validation or the unattended mode");
        button.HasAttribute("disabled").Should().BeFalse();
        button.Click();

        page.WaitForAssertion(() => page.Find("[data-testid=ba-comparison-note]").TextContent.Should().Contain("saved validation and the unattended mode are unchanged"));
        _api.VisibleCalls.Should().Be(1);
        _api.ValidateCalls.Should().Be(0, "the ordinary validation is not run");
        _api.ModeChanges.Should().Be(0, "a comparison never saves or switches anything");
        Term(page.Find("[data-testid=ba-how]"), "Window").Should().Be("Visible");
        page.Find("[data-testid=ba-result-box]").GetAttribute("data-cause").Should().Be(nameof(UnattendedBlockCause.MfaRegistrationRequired), "the comparison is explained like a validation");
    }

    [Fact]
    public void Validate_with_a_visible_window_is_disabled_with_its_reason_where_no_window_can_be_shown()
    {
        _api.View = Blocked(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, Facts, visibleAvailable: false);
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-validate-visible]"));
        var button = page.Find("[data-testid=ba-validate-visible]");
        button.HasAttribute("disabled").Should().BeTrue();
        button.GetAttribute("title").Should().Contain("runs as a service without a desktop");
        BrowserAuthenticationSettings.VisibleWindowTitle(_api.View with { Enabled = false }).Should().Be("Switch unattended login on to validate it.");
    }

    [Fact]
    public void A_trace_that_could_not_be_saved_says_so_with_the_folder_and_no_secret_is_ever_in_the_markup()
    {
        _logging.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(false, null, [], [], [])
        {
            SaveProblem = @"The trace could not be saved: Access to the path is denied. (folder: S:\BirkNext\App_Data\browser-authentication\unattended-login-diagnostics)",
            Folder = @"S:\BirkNext\App_Data\browser-authentication\unattended-login-diagnostics",
        });
        _api.View = Blocked(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, Facts with { TraceProblem = "Access to the path is denied." });
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=lg-trace-save-problem]").TextContent.Should().Contain("The trace could not be saved: Access to the path is denied.")
            .And.Contain(@"folder: S:\BirkNext\App_Data"));
        page.FindAll("[data-testid=lg-trace-empty]").Should().BeEmpty("not «no run yet»: the run happened, its trace could not be written");
        Term(page.Find("[data-testid=ba-how]"), "Trace").Should().StartWith("The trace could not be saved: Access to the path is denied.");
        Term(page.Find("[data-testid=ba-how]"), "Browser").Should().Contain("Bundled Chromium", "the facts come with the validation result");
        page.Markup.Should().NotContain(Password).And.NotContain("passwd=");
    }

    /// <summary>2026-12-14 (AVD intern sone: «Trenger mer informasjon» before any credential): Entra named another account before the test
    /// account was used — «Entra asked about» says «a different account» (domain only), the Alert explains single sign-on, the pill says
    /// «blocked: Entra used another sign-in»; the other address is nowhere in the markup.</summary>
    [Fact]
    public void Another_sign_in_before_the_username_is_explained_as_single_sign_on_and_the_other_address_is_never_rendered()
    {
        const string other = "windows.bruker@bufdir.no";
        var run = Facts with { Browser = UnattendedLoginBrowser.Edge, EdgeBlockedByPolicy = false, EntraAccount = UnattendedEntraAccount.OtherAccount, EntraAccountDomain = "bufdir.no", StoppedBefore = UnattendedStoppedBefore.Username };
        var message = "Unattended login stopped: " + BrowserAuthenticationText.OtherSignInText(true) + " The screen said: «a different account (@bufdir.no) Trenger mer informasjon».";
        _api.View = Blocked(UnattendedLoginOutcome.EntraUsedOtherSignIn, message, run) with { ConnectionStatusLabel = "Blocked: Entra used another sign-in" };
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-how]"));
        Term(page.Find("[data-testid=ba-how]"), "Entra asked about").Should().Be("a different account than the test account (@bufdir.no)");
        Term(page.Find("[data-testid=ba-how]"), "Stopped").Should().Be("Before BirkNext typed the test account's username");
        var box = page.Find("[data-testid=ba-result-box]");
        box.GetAttribute("data-cause").Should().Be(nameof(UnattendedBlockCause.OtherSignIn));
        box.TextContent.Should().Contain("Entra stopped before the test account was used").And.Contain("single sign-on").And.NotContain("must register");
        page.Find("[data-testid=ba-plain-next]").TextContent.Should().Contain("Check which account the Entra screen names");
        page.Find("[data-testid=ba-step]").TextContent.Should().Contain("stopped before BirkNext entered the test account");
        page.Markup.Should().NotContain(other);

        var light = SignInStatusLight.Decide(_api.View, null);
        light.Label.Should().Be("Unattended · blocked: Entra used another sign-in");
        light.Tooltip.Should().Contain("may have been signed in with the Windows account").And.Contain("Run attended");
    }

    [Fact]
    public void An_older_run_says_not_recorded_for_the_account_and_where_it_stopped()
    {
        _api.View = Blocked(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, Facts);
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));
        page.WaitForAssertion(() => page.Find("[data-testid=ba-how]"));
        Term(page.Find("[data-testid=ba-how]"), "Entra asked about").Should().Be("not recorded in this run");
        Term(page.Find("[data-testid=ba-how]"), "Stopped").Should().Be("not recorded in this run");
    }

    /// <summary>2026-12-14 (AVD: Edge used the Windows account's single sign-on): «How BirkNext signed in» has the row «Windows sign-in (SSO)» —
    /// ignored, because BirkNext asks Entra for a fresh sign-in as the test account (prompt=login, login_hint) — with a tooltip; an older run says
    /// «not recorded in this run»; when Entra still stopped before the test account, the Alert says the request was sent and points to an Entra policy.</summary>
    [Fact]
    public void The_Windows_sign_in_row_says_SSO_was_ignored_and_an_older_run_says_not_recorded()
    {
        var run = Facts with { Browser = UnattendedLoginBrowser.Edge, EdgeBlockedByPolicy = false, FreshSignInRequested = true, EntraAccount = UnattendedEntraAccount.OtherAccount, EntraAccountDomain = "bufdir.no", StoppedBefore = UnattendedStoppedBefore.Username };
        var message = "Unattended login stopped: " + BrowserAuthenticationText.OtherSignInText(true, freshSignInRequested: true);
        _api.View = Blocked(UnattendedLoginOutcome.EntraUsedOtherSignIn, message, run) with { ConnectionStatusLabel = "Blocked: Entra used another sign-in" };
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-how]"));
        var how = page.Find("[data-testid=ba-how]");
        Term(how, "Windows sign-in (SSO)").Should().Be("ignored — BirkNext asks Entra for a fresh sign-in as the test account (prompt=login, login_hint)");
        how.QuerySelector("[data-term='Windows sign-in (SSO)']")!.OuterHtml.Should().Contain("instead of using the Windows sign-in on this machine", "the row has a tooltip");
        var box = page.Find("[data-testid=ba-result-box]");
        box.TextContent.Should().Contain("had sent the fresh-sign-in request (prompt=login, login_hint = the test account)").And.Contain("points to a policy in Microsoft Entra ID");
        page.Markup.Should().NotContain("windows.bruker@");

        _api.View = Blocked(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, Facts);
        var older = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));
        older.WaitForAssertion(() => older.Find("[data-testid=ba-how]"));
        Term(older.Find("[data-testid=ba-how]"), "Windows sign-in (SSO)").Should().Be("not recorded in this run");
    }

    // ── The cause everywhere: header pill and a tool page ───────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(UnattendedLoginOutcome.MfaRegistrationRequired, "Unattended · blocked by Entra: MFA registration", "the test account must register MFA")]
    [InlineData(UnattendedLoginOutcome.MfaPromptRequired, "Unattended · blocked by Entra: MFA prompt", "MFA prompt")]
    [InlineData(UnattendedLoginOutcome.ConditionalAccessChallenge, "Unattended · blocked by Conditional Access", "blocked by Conditional Access")]
    public void The_header_pill_names_the_cause_short_with_the_sentence_in_its_tooltip(UnattendedLoginOutcome outcome, string label, string tooltip)
    {
        var light = SignInStatusLight.Decide(Blocked(outcome, "x", Facts), null);

        light.Key.Should().Be(SignInStatusLight.UnattendedBlocked);
        light.Label.Should().Be(label).And.NotContainAny("failed", "not ready");
        light.Tooltip.Should().Contain(tooltip).And.Contain("Run attended");
        light.Tone.Should().Be("warn", "the same amber as the validation's Alert: never redder or greener than the details");
        SignInStatusLight.FixLabel(light).Should().Be("Run attended");
        SignInStatusLight.NoPersonSignIn(light).Should().BeTrue("runs that need a sign-in are held, as the server would refuse them");
    }

    [Fact]
    public void An_older_stored_outcome_maps_sensibly_in_the_pill()
    {
        SignInStatusLight.Decide(Blocked(UnattendedLoginOutcome.InteractiveChallengeDetected, RegistrationMessage, null), null).Label
            .Should().Be("Unattended · blocked by Entra: MFA registration");
        SignInStatusLight.Decide(Blocked(UnattendedLoginOutcome.InteractiveChallengeDetected, "asks for MFA or another interactive verification", null), null).Label
            .Should().Be("Unattended · blocked by Entra: MFA or interactive step");
        SignInStatusLight.Decide(Blocked(UnattendedLoginOutcome.TargetUnavailable, "no answer", null), null).Label
            .Should().Be("Unattended · not ready", "a failure that is not a block at Entra keeps the general status");
    }

    [Fact]
    public void A_tool_page_held_case_names_the_cause_and_offers_Run_attended()
    {
        var light = SignInStatusLight.Decide(Blocked(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, Facts), null);
        var step = Render<SignInNextStep>(p => p.Add(x => x.Step, light).Add(x => x.TestId, "atp-case-sign-in-step"));

        step.Find("[data-testid=atp-case-sign-in-step]").TextContent.Should().Contain("Sign-in blocked:").And.Contain("blocked by Entra: MFA registration").And.NotContain("Missing sign-in step");
        var fix = step.Find("[data-testid=atp-case-sign-in-step-fix]");
        fix.TextContent.Should().Contain("Run attended");
        fix.GetAttribute("title").Should().Contain("switched off to run attended");

        // API Quality Review holds the case (the server would refuse it) with that step.
        var row = new ApiTestPlansPresentation.CaseRow(new BirkNext.TestPlanning.ApiTestCaseView("c1", "s1", "Hent person", [], null, null, null, true, null, true,
            BirkNext.TestPlanning.ApiCallKind.Rest, "GET", "/api/person", null), [], Guid.NewGuid(), "Plan", null);
        var held = ApiTestPlansPresentation.HeldForSignIn(row, new ApiTestPlansPresentation.SignInContext(true, SignInStatusLight.NoPersonSignIn(light), [], null, light));
        held.Should().Be(BirkNext.TestPlanning.ApiTestPlans.NoSignInHeld);
    }

    private static string Term(AngleSharp.Dom.IElement scope, string term) =>
        scope.QuerySelector($"[data-term='{term}'] dd")!.TextContent.Trim();

    private sealed class Fake : IBrowserAuthenticationApiService
    {
        public UnattendedLoginView View { get; set; } = new();
        public int ValidateCalls { get; private set; }
        public int VisibleCalls { get; private set; }
        public int ModeChanges { get; private set; }

        public Task<(UnattendedLoginView? View, string? Error)> GetAsync(CancellationToken ct = default) => Task.FromResult<(UnattendedLoginView?, string?)>((View, null));
        public Task<AutomatedBrowserExecutionReadiness?> AutomatedExecutionAsync(CancellationToken ct = default) =>
            Task.FromResult<AutomatedBrowserExecutionReadiness?>(new(false, "Automated browser execution unavailable", "blocked", View.State, []));
        public Task<(UnattendedLoginView? View, string? Error)> SaveAsync(SaveUnattendedLoginRequest request, CancellationToken ct = default)
        { ModeChanges++; return Task.FromResult<(UnattendedLoginView?, string?)>((View, null)); }
        public Task<(UnattendedLoginView? View, string? Error)> SetEnabledAsync(bool enabled, CancellationToken ct = default)
        { ModeChanges++; return Task.FromResult<(UnattendedLoginView?, string?)>((View, null)); }
        public Task<(UnattendedLoginValidationResult? Result, string? Error)> ValidateAsync(CancellationToken ct = default)
        {
            ValidateCalls++;
            return Task.FromResult<(UnattendedLoginValidationResult?, string?)>((new(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, null, 900, View) { Run = Facts }, null));
        }
        public Task<(UnattendedLoginValidationResult? Result, string? Error)> ValidateVisibleAsync(CancellationToken ct = default)
        {
            VisibleCalls++;
            return Task.FromResult<(UnattendedLoginValidationResult?, string?)>((new(UnattendedLoginOutcome.MfaRegistrationRequired, RegistrationMessage, null, 900, View)
            {
                Run = Facts with { Hidden = false }, Comparison = true,
            }, null));
        }
        public Task<string?> ClearAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
    }
}
