using BirkNext.BrowserAuthentication;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// System Settings → Authentication: attended and unattended cards side by side (no mode dropdown), the attended card read-only,
/// the unattended card configurable, the secret masked and never rendered, and no validation on page load.
/// </summary>
public sealed class BrowserAuthenticationSettingsTests : BunitContext
{
    private const string Secret = "S3cret!-ui-pw";
    private readonly FakeApi _api = new();

    public BrowserAuthenticationSettingsTests()
    {
        Services.AddSingleton<IBrowserAuthenticationApiService>(_api);
        var targets = new Mock<IFrontendAnalysisSettingsService>();
        targets.SetupGet(t => t.ActiveProfile).Returns(new FrontendAnalysisProfile { Id = "dev", Name = "Development", TargetUrl = "https://app.example.test/" });
        Services.AddSingleton(targets.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    /// <summary>In-memory backend with the real state rules: save → Not verified, validate → Ready, changes invalidate, clear → Not configured.</summary>
    private sealed class FakeApi : IBrowserAuthenticationApiService
    {
        public UnattendedLoginView View { get; set; } = new() { Configured = false, State = UnattendedLoginState.NotConfigured, StateLabel = "Not configured" };
        public int ValidateCalls { get; private set; }
        public List<SaveUnattendedLoginRequest> Saved { get; } = [];
        public UnattendedLoginOutcome NextOutcome { get; set; } = UnattendedLoginOutcome.Succeeded;

        /// <summary>The next reads fail with this error (then it is cleared).</summary>
        public string? GetError { get; set; }
        public int GetCalls { get; private set; }
        public Task<(UnattendedLoginView? View, string? Error)> GetAsync(CancellationToken ct = default)
        {
            GetCalls++;
            if (GetError is { } error) { GetError = null; return Task.FromResult<(UnattendedLoginView?, string?)>((null, error)); }
            return Task.FromResult<(UnattendedLoginView?, string?)>((View, null));
        }
        public Task<AutomatedBrowserExecutionReadiness?> AutomatedExecutionAsync(CancellationToken ct = default) =>
            Task.FromResult<AutomatedBrowserExecutionReadiness?>(View.State == UnattendedLoginState.Ready
                ? new(true, "Available", "Unattended browser authentication is ready.", View.State, [])
                : new(false, "Automated browser execution unavailable", View.Configured ? "Unattended browser authentication has not been validated with the current configuration" : "Unattended browser authentication not configured", View.State, []));
        public Task<(UnattendedLoginView? View, string? Error)> SaveAsync(SaveUnattendedLoginRequest request, CancellationToken ct = default)
        {
            Saved.Add(request);
            var hasCredential = View.CredentialConfigured || !string.IsNullOrEmpty(request.Password);
            if (string.IsNullOrWhiteSpace(request.IdentityAlias)) return Task.FromResult<(UnattendedLoginView?, string?)>((null, "Enter the automation identity name."));
            View = View with
            {
                Configured = true, Enabled = request.Enabled, IdentityAlias = request.IdentityAlias, CredentialConfigured = hasCredential, LoginNameHint = "a•••@e•••.test",
                LoginUrl = request.LoginUrl, SuccessUrlContains = request.SuccessUrlContains, SuccessSelector = request.SuccessSelector,
                State = request.Enabled ? UnattendedLoginState.NotVerified : UnattendedLoginState.Disabled,
                StateLabel = request.Enabled ? "Not verified" : "Configured · Disabled", LastValidation = View.LastValidation is { } v ? v with { Current = false } : null,
            };
            return Task.FromResult<(UnattendedLoginView?, string?)>((View, null));
        }
        public Task<(UnattendedLoginView? View, string? Error)> SetEnabledAsync(bool enabled, CancellationToken ct = default)
        {
            View = View with { Enabled = enabled, State = enabled ? UnattendedLoginState.NotVerified : UnattendedLoginState.Disabled, StateLabel = enabled ? "Not verified" : "Configured · Disabled" };
            return Task.FromResult<(UnattendedLoginView?, string?)>((View, null));
        }
        public Task<(UnattendedLoginValidationResult? Result, string? Error)> ValidateAsync(CancellationToken ct = default)
        {
            ValidateCalls++;
            var ok = NextOutcome == UnattendedLoginOutcome.Succeeded;
            View = View with
            {
                State = ok ? UnattendedLoginState.Ready : UnattendedLoginState.ValidationFailed, StateLabel = ok ? "Ready" : "Validation failed",
                LastValidation = new(NextOutcome, ok ? "Signed in" : "Unattended login blocked", new DateTimeOffset(2026, 10, 30, 10, 15, 0, TimeSpan.Zero), true, 900),
            };
            return Task.FromResult<(UnattendedLoginValidationResult?, string?)>((new(NextOutcome, View.LastValidation.Message, BrowserAuthenticationText.Recommendation(NextOutcome), 900, View), null));
        }
        public Task<string?> ClearAsync(CancellationToken ct = default)
        {
            View = new() { Configured = false, State = UnattendedLoginState.NotConfigured, StateLabel = "Not configured" };
            return Task.FromResult<string?>(null);
        }
    }

    private IRenderedComponent<BrowserAuthenticationSettings> Configure(IRenderedComponent<BrowserAuthenticationSettings> page, string identity = "fake-automation-identity", string? password = Secret)
    {
        page.Find("[data-testid=ba-configure], [data-testid=ba-edit]").Click();
        page.Find("[data-testid=ba-form-provider]").Change(nameof(UnattendedLoginProvider.Generic));
        page.Find("[data-testid=ba-form-identity]").Change(identity);
        if (password is not null)
        {
            page.Find("[data-testid=ba-form-login]").Change("automation@example.test");
            page.Find("[data-testid=ba-form-password]").Change(password);
        }
        page.Find("[data-testid=ba-form-url]").Change("https://login.example.test/");
        page.Find("[data-testid=ba-form-success-url]").Change("/app");
        page.Find("[data-testid=ba-editor-form]").Submit();
        return page;
    }

    [Fact]
    public void BothModesAreVisibleSideBySide_AttendedIsInformational_AndThereIsNoModeDropdown()
    {
        var page = Render<BrowserAuthenticationSettings>();

        page.Find(".ba-title").TextContent.Should().Be("Authentication Type");
        // 2026-12-10 (user: «Do we really need Attended login in this page??»): one line pointing to Target Environments, no card.
        page.Find("[data-testid=ba-attended]").TextContent.Should().Contain("Attended sign-in").And.Contain("Target Environments → Authentication");
        page.Find("[data-testid=ba-attended-view]").GetAttribute("href").Should().Be("admin/system-settings?section=target-environments&tab=auth");
        page.Find("[data-testid=ba-attended]").QuerySelectorAll("button, input, select").Should().BeEmpty("attended settings are not changed here");
        page.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Not configured");
        page.Find("[data-testid=ba-unattended-empty]").TextContent.Should().Contain("dedicated automation test identity");
        page.FindAll("select").Should().BeEmpty("modes are not a mutually exclusive choice");
        page.Markup.Should().NotContainEquivalentOf("bypass");
        page.Find("[data-testid=ba-automated-reason]").TextContent.Should().Be("Unattended browser authentication not configured");
        _api.ValidateCalls.Should().Be(0, "opening the page never attempts a login");
    }

    [Fact]
    public void Configure_PersistsMasked_NotVerified_ThenValidate_IsReadyWithTimestamp()
    {
        var page = Configure(Render<BrowserAuthenticationSettings>());

        page.WaitForAssertion(() => page.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Not verified"));
        page.Find("[data-testid=ba-credential]").TextContent.Should().StartWith("Configured securely");
        page.Markup.Should().NotContain(Secret, "the password is never rendered after saving");
        _api.Saved.Single().Password.Should().Be(Secret);

        // Reload: a fresh render reads the persisted state.
        var reloaded = Render<BrowserAuthenticationSettings>();
        reloaded.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Not verified");
        reloaded.Find("[data-testid=ba-identity]").TextContent.Should().Be("fake-automation-identity");
        reloaded.Markup.Should().NotContain(Secret);

        reloaded.Find("[data-testid=ba-validate]").Click();
        reloaded.WaitForAssertion(() => reloaded.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Ready"));
        reloaded.Find("[data-testid=ba-validation]").TextContent.Should().StartWith("Ready · validated 30 Oct 2026");
        reloaded.Find("[data-testid=ba-result]").GetAttribute("aria-live").Should().Be("polite");
        reloaded.Find("[data-testid=ba-automated-status]").TextContent.Should().Be("Available");
    }

    [Fact]
    public void EditingIdentity_ReturnsToNotVerified_WithoutReenteringTheSecret()
    {
        var page = Configure(Render<BrowserAuthenticationSettings>());
        page.Find("[data-testid=ba-validate]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Ready"));

        Configure(page, identity: "another-identity", password: null);

        page.WaitForAssertion(() => page.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Not verified"));
        _api.Saved.Last().Password.Should().BeNull("an empty password keeps the stored credential");
    }

    [Fact]
    public void MfaValidation_ShowsFailureAndRecommendsAttendedLogin()
    {
        _api.NextOutcome = UnattendedLoginOutcome.InteractiveChallengeDetected;
        var page = Configure(Render<BrowserAuthenticationSettings>());

        page.Find("[data-testid=ba-validate]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=ba-result-box]").TextContent.Should().Contain("Microsoft Entra ID asks for MFA").And.Contain("a person has to answer").And.Contain("Run attended"));
        page.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Validation failed");
    }

    [Fact]
    public void Disable_ShowsConfiguredDisabled_AndClear_NeedsConfirmation_LeavingAttendedUnchanged()
    {
        var page = Configure(Render<BrowserAuthenticationSettings>());
        var attendedBefore = page.Find("[data-testid=ba-attended]").InnerHtml;

        page.Find("[data-testid=ba-toggle]").GetAttribute("role").Should().Be("switch", "on/off is a switch in System Settings");
        page.Find("[data-testid=ba-toggle]").Change(false);
        page.WaitForAssertion(() => page.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Configured · Disabled"));
        page.Find("[data-testid=ba-identity]").TextContent.Should().Be("fake-automation-identity", "configuration is kept");

        page.Find("[data-testid=ba-remove]").Click();
        var dialog = page.Find("[data-testid=ba-remove-dialog]");
        dialog.GetAttribute("role").Should().Be("alertdialog");
        dialog.TextContent.Should().Contain("Attended login and its configuration are not affected");
        page.Find("[data-testid=ba-remove-confirm]").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=ba-unattended-status]").TextContent.Should().Be("Not configured"));
        page.Find("[data-testid=ba-attended]").InnerHtml.Should().Be(attendedBefore);
    }

    /// <summary>2026-12-06 (System Settings leftovers): a failed read is a plain error with Retry that reads only this card again.</summary>
    [Fact]
    public void A_failed_read_shows_a_plain_error_and_Retry_reads_the_card_again()
    {
        _api.GetError = "HTTP 503";
        var page = Render<BrowserAuthenticationSettings>();
        page.WaitForAssertion(() => page.Find("[data-testid=ba-load-error]").TextContent.Should().Contain("could not be read").And.Contain("HTTP 503"));
        page.Find("[data-testid=ba-load-error]").GetAttribute("role").Should().Be("alert");
        page.Find("[data-testid=ba-retry]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ba-configure]"));
        page.FindAll("[data-testid=ba-load-error]").Should().BeEmpty();
        _api.GetCalls.Should().Be(2);
        _api.ValidateCalls.Should().Be(0, "Retry reads metadata only; it never starts a login");
    }

    [Fact]
    public void Editor_IsAnAccessibleDialog_WithLabelledMaskedSecret_AndErrorSummary()
    {
        var page = Render<BrowserAuthenticationSettings>();
        page.Find("[data-testid=ba-configure]").Click();
        page.Find("[data-testid=ba-form-provider]").Change(nameof(UnattendedLoginProvider.Generic));

        var dialog = page.Find("[data-testid=ba-editor]");
        dialog.GetAttribute("role").Should().Be("dialog");
        dialog.GetAttribute("aria-modal").Should().Be("true");
        var password = page.Find("[data-testid=ba-form-password]");
        password.GetAttribute("type").Should().Be("password");
        password.GetAttribute("autocomplete").Should().Be("new-password");
        password.Closest("label")!.TextContent.Should().Contain("Password");
        page.Find("[data-testid=ba-form-use-target]").TextContent.Should().Contain("https://app.example.test/");
        page.Find("[data-testid=ba-form-use-target]").Click();
        page.Find("[data-testid=ba-form-url]").GetAttribute("value").Should().Be("https://app.example.test/");

        page.Find("[data-testid=ba-editor-form]").Submit();
        page.Find("[data-testid=ba-form-errors]").GetAttribute("role").Should().Be("alert");
    }

    /// <summary>2026-12-13 (user-approved split of Logging): the unattended login trace is «Last run», right below «Validate unattended login».
    /// It is read only when opened, «See the step-by-step trace…» opens it in place, and a validation shows the new run.</summary>
    [Fact]
    public void Last_run_sits_right_below_Validate_opens_in_place_and_reads_the_new_run_after_a_validation()
    {
        var logging = new Mock<ILoggingApiService>();
        logging.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BirkNext.Logging.UnattendedLoginTraceView(true, DateTimeOffset.UtcNow, ["01 login.microsoftonline.com — email entered"], ["step-01.png"], []));
        logging.Setup(a => a.ImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("data:image/png;base64,AA==");
        Services.AddSingleton(logging.Object);
        _api.View = new UnattendedLoginView
        {
            // 2026-12-14: a FAILED validation opens «Last run» by itself (UnattendedDiagnosticsUiTests); a passed one keeps it closed until asked.
            Configured = true, Enabled = true, IdentityAlias = "automation", State = UnattendedLoginState.Ready, StateLabel = "Ready",
            LastValidation = new(UnattendedLoginOutcome.Succeeded, "Signed in", DateTimeOffset.UtcNow, true, 900)
            {
                Steps = [new("open", "Open the application", UnattendedLoginStepStatus.Passed, "Answered")],
            },
        };
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-last-run]"));
        page.Find("[data-testid=ba-last-run-summary]").TextContent.Should().Contain("Last run — steps and screenshots");
        var markup = page.Markup;
        markup.IndexOf("data-testid=\"ba-validate\"", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("data-testid=\"ba-last-run\"", StringComparison.Ordinal),
            "«Last run» is below «Validate unattended login»");
        page.Find("[data-testid=ba-last-run]").HasAttribute("open").Should().BeFalse("closed until asked: the screenshots are large");
        page.FindAll("[data-testid=lg-trace]").Should().BeEmpty();
        logging.Verify(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>()), Times.Never);

        var open = page.Find("[data-testid=ba-open-trace]");
        open.HasAttribute("href").Should().BeFalse("the trace is here now: no link away from the setup");
        open.Click();
        page.WaitForAssertion(() => page.Find("[data-testid=ba-last-run] [data-testid=lg-trace-lines]").TextContent.Should().Contain("email entered"));
        page.Find("[data-testid=ba-last-run]").HasAttribute("open").Should().BeTrue();
        page.FindAll("[data-testid=lg-trace-image]").Should().ContainSingle();
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "birknextFocusElement" && Equals(i.Arguments[0], BrowserAuthenticationSettings.LastRunId), "scrolled to «Last run»");
        logging.Verify(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>()), Times.Once);

        page.Find("[data-testid=ba-validate]").Click();
        page.WaitForAssertion(() => logging.Verify(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>()), Times.Exactly(2)));
        _api.ValidateCalls.Should().Be(1);
    }

    [Fact]
    public void FocusLastRun_opens_Last_run_and_scrolls_to_it_once_the_card_has_loaded()
    {
        var logging = new Mock<ILoggingApiService>();
        logging.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new BirkNext.Logging.UnattendedLoginTraceView(false, null, [], [], []));
        Services.AddSingleton(logging.Object);
        _api.View = new UnattendedLoginView { Configured = true, Enabled = false, IdentityAlias = "automation", State = UnattendedLoginState.Disabled, StateLabel = "Configured · Disabled" };

        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true).Add(x => x.FocusLastRun, true));

        page.WaitForAssertion(() => page.Find("[data-testid=ba-last-run]").HasAttribute("open").Should().BeTrue());
        page.WaitForAssertion(() => page.Find("[data-testid=lg-trace-empty]").TextContent.Should().Contain("press Validate unattended login"));
        page.WaitForAssertion(() => JSInterop.Invocations.Count(i => i.Identifier == "birknextFocusElement").Should().Be(1, "scrolled to once"));
        page.Render(p => p.Add(x => x.FocusLastRun, true));
        JSInterop.Invocations.Count(i => i.Identifier == "birknextFocusElement").Should().Be(1, "a re-render does not scroll again");
    }

    [Fact]
    public void Last_run_is_not_shown_before_unattended_login_is_configured()
    {
        Services.AddSingleton(Mock.Of<ILoggingApiService>());
        var page = Render<BrowserAuthenticationSettings>(p => p.Add(x => x.Embedded, true).Add(x => x.FocusLastRun, true));
        page.WaitForAssertion(() => page.Find("[data-testid=ba-configure]"));
        page.FindAll("[data-testid=ba-last-run]").Should().BeEmpty("nothing has run without a configuration");
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == "birknextFocusElement");
    }
}

/// <summary>2026-12-10 (user: «why 2 panels when Unattended auth can use Authentication panel»): embedded under Target Environments →
/// Authentication → Unattended authentication the card has no page header of its own; the old System Settings address opens that tab.</summary>
public sealed class BrowserAuthenticationEmbeddedTests : BunitContext
{
    [Fact]
    public void Embedded_ShowsOnlyTheUnattendedCard_WithoutThePageHeader()
    {
        var api = new Mock<IBrowserAuthenticationApiService>();
        api.Setup(a => a.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new UnattendedLoginView { Configured = false, StateLabel = "Not configured" }, (string?)null));
        api.Setup(a => a.AutomatedExecutionAsync(It.IsAny<CancellationToken>())).ReturnsAsync((AutomatedBrowserExecutionReadiness?)null);
        Services.AddSingleton(api.Object);
        Services.AddSingleton(new Mock<IFrontendAnalysisSettingsService>().Object);
        JSInterop.Mode = JSRuntimeMode.Loose;

        var card = Render<BrowserAuthenticationSettings>(p => p.Add(c => c.Embedded, true));

        card.FindAll(".ba-title").Should().BeEmpty("the tab has its own heading");
        card.Find("#ba-unattended-title").Should().NotBeNull("the workflow step «Set up unattended login» scrolls to it");
        card.Find("[data-testid=ba-configure]");
        api.Verify(a => a.ValidateAsync(It.IsAny<CancellationToken>()), Times.Never, "reading the state never starts a login");
    }

    /// <summary>2026-12-10 (user: «looks messy - 2 times enable + more mess»): embedded, the tab's mode choice is the switch; the card has no
    /// switch of its own, no «Automated browser execution» card and no requirements the validation steps already cover; the workflow names the
    /// configured identity and the failed validation instead of «Not configured».</summary>
    [Fact]
    public void Embedded_has_one_switch_and_no_repeated_status()
    {
        var view = new UnattendedLoginView
        {
            Configured = true, Enabled = true, CredentialConfigured = true, TestIdentity = "testbruker01@bufdir.no", StateLabel = "Validation failed",
            LastValidation = new UnattendedLoginValidation(UnattendedLoginOutcome.ConditionalAccessChallenge, "Unattended login blocked: conditional access challenge detected. The screen said: «You can't get there from here». Details from Entra: Error Code: 53000 · Request Id: 1b2c-0001.", DateTimeOffset.UtcNow, true, 900), LoginUrl = "https://m2lbqa.bufetat.no",
            Requirements = [new("enabled", "Unattended login enabled", true, "Enabled"), new("validated", "Validated with the current configuration", false, "Challenge")],
        };
        var api = new Mock<IBrowserAuthenticationApiService>();
        api.Setup(a => a.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync((view, (string?)null));
        api.Setup(a => a.AutomatedExecutionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AutomatedBrowserExecutionReadiness(false, "Unavailable", "Unattended browser login validation failed", UnattendedLoginState.ValidationFailed, []));
        Services.AddSingleton(api.Object);
        Services.AddSingleton(new Mock<IFrontendAnalysisSettingsService>().Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        UnattendedLoginView? told = null;

        var card = Render<BrowserAuthenticationSettings>(p => p.Add(c => c.Embedded, true).Add(c => c.OnViewChanged, v => told = v));

        card.FindAll("[data-testid=ba-toggle]").Should().BeEmpty("the tab's «Unattended authentication» choice is the switch");
        card.FindAll("[data-testid=ba-automated]").Should().BeEmpty("the last validation already gives the reason");
        card.FindAll("[data-testid=ba-requirements-details]").Should().BeEmpty("only «validated» is unmet, and the validation steps say it");
        told.Should().BeSameAs(view, "the tab's workflow follows the card");

        // 2026-12-10 (user: «I dont want IT message … human readable message»): the last failed validation in plain words, no IT text.
        card.FindAll("[data-testid=ba-for-it]").Should().BeEmpty();
        var box = card.Find("[data-testid=ba-result-box]").TextContent;
        box.Should().Contain("does not let this account sign in from an automated browser").And.Contain("conditional access")
            .And.Contain("Entra error 53000: the device is not managed or compliant").And.Contain("What you can do");
        card.Find("[data-testid=ba-validation]").TextContent.Should().Contain("does not let this account sign in");
        box.Should().NotContain("intern sone", "53000 is a device rule: another network does not help");
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.ConditionalAccessChallenge, "Details from Entra: Error Code: 53003.").Next
            .Should().Contain("Bufdir's internal network (intern sone)", "a location rule may pass from the internal network (user, 2026-12-10)");
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.ConditionalAccessChallenge, "blocked").Next.Should().Contain("intern sone", "no code: it may be a location rule");

        var status = BirkNext.Web.Components.FrontendAnalysisSettings.UnattendedStatus(view)!;
        status.Configured.Should().BeTrue();
        status.IdentityType.Should().Be("testbruker01@bufdir.no");
        status.LastVerificationPassed.Should().BeFalse();
        status.LastVerification.Should().Contain("does not let this account sign in from an automated browser (Entra error 53000: the device is not managed or compliant)");
    }

    [Fact]
    public void The_old_System_Settings_address_is_gone_and_redirects()
    {
        BirkNext.Web.Services.DocumentationCatalog.SettingsGroups.SelectMany(g => g.Items).Should().NotContain(i => i.Id == "authentication");
        BirkNext.Web.Services.WorkflowPaths.AuthenticationRoute.Should().Be("admin/system-settings?section=target-environments&tab=auth");
        var settings = File.ReadAllText(Path.Combine(BirkNext.Web.Tests.Pages.SystemSettingsQualityGuardTests.FrontendRoot(), "BirkNext.Web", "Pages", "Admin", "SystemSettings.razor"));
        settings.Should().Contain("RetiredAuthenticationSection = \"authentication\"").And.Contain("NavigateTo(\"admin/system-settings?section=target-environments&tab=auth\", replace: true)");
    }
}
