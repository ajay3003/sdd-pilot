using System.Collections.Concurrent;
using System.Net;
using System.Text;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.BrowserAuthentication;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserAuthentication;

/// <summary>
/// Microsoft Entra ID unattended login against a local fake (loopback only — login.microsoftonline.com is never contacted) with the real
/// headless Chromium. The application and the fake Entra ID sign-in pages are two loopback servers; the runner is told that the second one's
/// authority (localhost:port) is an Entra ID host. The fake pages use the element names of the real sign-in page (loginfmt/passwd/idSIButton9/idBtn_Back/
/// KmsiCheckboxField/tilesHolder/usernameError/passwordError/idDiv_SAOTCAS_Title) including the off-screen password input on the username
/// screen. Gated like the other real-browser tests (RUN_EXTERNAL_FRONTEND_QUALITY_TESTS=true).
/// </summary>
[Trait("Category", "FrontendBrowserRuntimeIntegration")]
public sealed class UnattendedEntraLoginTests : IAsyncLifetime
{
    private const string TestUser = "testbruker01@bufdir.no";
    private const string Password = "fake-entra-password-1";
    /// <summary>2026-12-14: the Windows user single sign-on may have used (never shown or written in full).</summary>
    private const string OtherUser = "windows.bruker@bufdir.no";
    private LoopbackHttpTestServer _server = null!, _entra = null!;
    private readonly ConcurrentQueue<string> _passwordPosts = new();
    private readonly ConcurrentQueue<string> _firstAppCookies = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-entra-fake-" + Guid.NewGuid().ToString("N"));
    private readonly ListLogger<UnattendedLoginRunner> _runnerLog = new();

    public Task InitializeAsync()
    {
        _server = new LoopbackHttpTestServer(c => ServeAsync(c, entra: false));
        _server.Start();
        _entra = new LoopbackHttpTestServer(c => ServeAsync(c, entra: true));
        _entra.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        await _entra.DisposeAsync();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string App(string scenario, string path = "") => $"http://localhost:{_server.Port}/app/{scenario}/{path}";
    private string Entra(string path) => $"http://localhost:{_entra.Port}/fake-tenant/{path}";

    private UnattendedLoginService Service(string scenario, UnattendedLoginProvider provider = UnattendedLoginProvider.MicrosoftEntraId, string password = Password,
        string? protectedResource = null, string? marker = null, int fieldWaitMs = 3_000, string? diagnostics = null)
    {
        var store = new UnattendedLoginStore(_dir);
        var runner = new UnattendedLoginRunner(new PlaywrightUnattendedLoginBrowserLauncher(), _runnerLog,
            new UnattendedLoginTimeouts(LoginTimeoutMs: 40_000, NavigationTimeoutMs: 10_000, FieldWaitMs: fieldWaitMs, RedirectWaitMs: 10_000),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { $"localhost:{_entra.Port}" }, diagnostics);
        var service = new UnattendedLoginService(store, runner, TimeProvider.System, NullLogger<UnattendedLoginService>.Instance);
        service.Save(new SaveUnattendedLoginRequest
        {
            Provider = provider, LoginName = TestUser, Password = password, LoginUrl = App(scenario), ProtectedResourceUrl = protectedResource,
            SuccessSelector = marker, SuccessUrlContains = provider == UnattendedLoginProvider.Generic ? "/app/" : null,
            IdentityAlias = provider == UnattendedLoginProvider.Generic ? "m2lb-test-user" : null, Enabled = true,
        }).Errors.Should().BeEmpty();
        return service;
    }

    private static UnattendedLoginStepStatus Step(UnattendedLoginValidationResult r, string key) => r.Steps.Single(s => s.Key == key).Status;

    [Fact]
    public async Task UsernamePasswordAndStaySignedIn_Succeeds_EveryStepPassed_Connected()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("ok", protectedResource: "/app/ok/admin").ValidateAsync(default);

        result.Outcome.Should().Be(UnattendedLoginOutcome.Succeeded, result.Message);
        result.Steps.Select(s => s.Key).Should().Equal("application", "entra-redirect", "login-form", "credential-submission", "authentication", "identity", "protected-resource");
        result.Steps.Should().OnlyContain(s => s.Status == UnattendedLoginStepStatus.Passed, string.Join("; ", result.Steps.Select(s => $"{s.Key}={s.Status}:{s.Detail}")));
        result.View.ConnectionStatus.Should().Be(UnattendedConnectionStatus.Connected);
        result.View.LastValidation!.Steps.Should().HaveCount(7);
        _passwordPosts.Should().ContainSingle("the password is submitted exactly once");
        string.Join("\n", _runnerLog.Messages).Should().NotContain(Password).And.NotContain("app_session");
        result.Steps.Should().OnlyContain(s => !s.Detail.Contains(Password) && !s.Detail.Contains(TestUser), "details show a masked identity only");
    }

    [Fact]
    public async Task SlowSpaRedirect_IsFollowed_ByTheEntraFlow_WhileTheOldGenericFieldWaitGivesUp()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        // Root cause of "Login page not recognized": the application redirects to Entra ID only after its script starts.
        var generic = await Service("slowboot", UnattendedLoginProvider.Generic, fieldWaitMs: 2_000).ValidateAsync(default);
        generic.Outcome.Should().Be(UnattendedLoginOutcome.LoginPageNotRecognized);

        var entra = await Service("slowboot").ValidateAsync(default);
        entra.Outcome.Should().Be(UnattendedLoginOutcome.Succeeded, entra.Message);
    }

    [Fact]
    public async Task GenericProvider_RedirectedToEntra_HandsOverToTheEntraFlow()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("ok", UnattendedLoginProvider.Generic).ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.Succeeded, result.Message);
        Step(result, "entra-redirect").Should().Be(UnattendedLoginStepStatus.Passed);
    }

    [Fact]
    public async Task PasswordOnlyScreen_WithTheTestIdentitySelected_Succeeds()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("passwordonly").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.Succeeded, result.Message);
        result.Steps.Single(s => s.Key == "login-form").Detail.Should().Contain("already selected");
    }

    [Fact]
    public async Task AccountPicker_ChoosesTheTestIdentity()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        (await Service("picker").ValidateAsync(default)).Outcome.Should().Be(UnattendedLoginOutcome.Succeeded);
    }

    [Fact]
    public async Task ApplicationSignInButton_IsClickedOnce_ThenRedirects()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        (await Service("button").ValidateAsync(default)).Outcome.Should().Be(UnattendedLoginOutcome.Succeeded);
    }

    [Fact]
    public async Task WrongPassword_IsRejected_SubmittedOnce_Failed_NoSecretLogged()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("ok", password: "wrong-password-7").ValidateAsync(default);

        result.Outcome.Should().Be(UnattendedLoginOutcome.AuthenticationRejected, result.Message);
        result.View.ConnectionStatus.Should().Be(UnattendedConnectionStatus.Failed);
        Step(result, "authentication").Should().Be(UnattendedLoginStepStatus.Failed);
        Step(result, "identity").Should().Be(UnattendedLoginStepStatus.NotReached);
        _passwordPosts.Should().ContainSingle("a rejected password is never retried");
        string.Join("\n", _runnerLog.Messages).Should().NotContain("wrong-password-7");
    }

    [Theory]
    [InlineData("mfa", UnattendedLoginOutcome.MfaPromptRequired)]
    [InlineData("proofup", UnattendedLoginOutcome.MfaRegistrationRequired)]
    [InlineData("proofup-trenger", UnattendedLoginOutcome.MfaRegistrationRequired)]
    [InlineData("ca", UnattendedLoginOutcome.ConditionalAccessChallenge)]
    public async Task MfaProofUpAndConditionalAccess_StopTheLogin_RequiresInteraction(string scenario, UnattendedLoginOutcome expected)
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service(scenario).ValidateAsync(default);

        result.Outcome.Should().Be(expected, result.Message);
        result.View.ConnectionStatus.Should().Be(UnattendedConnectionStatus.RequiresInteraction);
        Step(result, "authentication").Should().Be(UnattendedLoginStepStatus.RequiresInteraction);
        result.Recommendation.Should().Contain("attended login");
        _passwordPosts.Should().ContainSingle();
        if (scenario == "ca") result.Message.Should().Contain("The screen said: «You can't get there from here»", "the tester sees which policy screen stopped it");
        // 2026-12-14 (one cause, one headline): the stored outcome, the step text and the headline say the same cause.
        var cause = BrowserAuthenticationText.Cause(result.Outcome, result.Message);
        BrowserAuthenticationText.Cause(result.Outcome, Step(result, "authentication") == UnattendedLoginStepStatus.RequiresInteraction
            ? result.Steps.Single(s => s.Key == "authentication").Detail : "").Should().Be(cause);
        result.View.LastValidation!.Outcome.Should().Be(expected);
        result.View.ConnectionStatusLabel.Should().Be(char.ToUpperInvariant(BrowserAuthenticationText.CauseShort(cause)[0]) + BrowserAuthenticationText.CauseShort(cause)[1..]);
    }

    /// <summary>2026-12-14 (AVD intern sone: «Trenger mer informasjon» before BirkNext typed anything): Entra stopped before the test account was
    /// used — with another account named, or none — gives «Entra used another sign-in», the SSO explanation, the account as «a different account»
    /// only (never its address in the result, the trace or the log), and no password typed.</summary>
    [Theory]
    [InlineData("sso-proofup", UnattendedEntraAccount.OtherAccount)]
    [InlineData("sso-proofup-noaccount", UnattendedEntraAccount.NotShown)]
    public async Task ProofUpBeforeTheUsername_IsAnotherSignIn_NotTheTestAccountsRegistration(string scenario, UnattendedEntraAccount account)
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var trace = Path.Combine(_dir, "diag-" + scenario);
        var result = await Service(scenario, diagnostics: trace).ValidateAsync(default);

        result.Outcome.Should().Be(UnattendedLoginOutcome.EntraUsedOtherSignIn, result.Message);
        result.Run!.EntraAccount.Should().Be(account);
        result.Run.StoppedBefore.Should().Be(UnattendedStoppedBefore.Username);
        _passwordPosts.Should().BeEmpty("nothing was typed");
        var plain = BrowserAuthenticationText.Explain(result.Outcome, result.Message, result.Run);
        plain.Headline.Should().Be("Entra stopped before the test account was used");
        plain.What.Should().Contain("stopped before BirkNext entered the test account").And.Contain("may have been signed in automatically with the Windows account")
            .And.NotContain("must register");
        if (account == UnattendedEntraAccount.OtherAccount)
        {
            plain.What.Should().Contain("and showed a different account");
            result.Run.EntraAccountDomain.Should().Be("bufdir.no");
        }
        result.View.ConnectionStatusLabel.Should().Be("Blocked: Entra used another sign-in");
        var lastRun = BirkNext.Api.Controllers.LoggingController.ReadTrace(trace);
        lastRun.Lines.Should().Contain(l => l.Contains("Entra asked about:") && l.Contains("stopped before BirkNext typed the test account's username"));
        var everything = string.Join("\n", lastRun.Lines) + "\n" + string.Join("\n", _runnerLog.Messages) + "\n" + result.Message
            + "\n" + System.Text.Json.JsonSerializer.Serialize(result.Run) + "\n" + string.Join("\n", result.Steps.Select(x => x.Detail));
        everything.Should().NotContain(OtherUser, "another account's address is never shown or written").And.NotContain(Password);
        _runnerLog.Messages.Should().Contain(m => m.StartsWith("Unattended browser login finished.", StringComparison.Ordinal) && m.Contains("Entra asked about:"));
    }

    /// <summary>2026-12-14 (screenshots could show the AVD Windows user's address): a proof-up page naming another account in its heading, a tile,
    /// an input value, an aria-label/title and a frame from another origin is masked before every screenshot — step and failure screens are
    /// saved as PNG with only «a different account (@bufdir.no)» on the page at that moment, the test identity still as itself — and restored after,
    /// so «Entra asked about» is still classified from the real text (another account).</summary>
    [Fact]
    public async Task ProofUpShowingAnotherAccount_IsMaskedInEveryScreenshot_AndStillClassifiedFromTheRealText()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var trace = Path.Combine(_dir, "diag-shown");
        var shown = new ConcurrentQueue<string>();
        UnattendedScreenshotMask.AtScreenshot.Value = async page => shown.Enqueue(await DomAsShownAsync(page));
        UnattendedLoginValidationResult result;
        try { result = await Service("sso-proofup-shown", diagnostics: trace).ValidateAsync(default); }
        finally { UnattendedScreenshotMask.AtScreenshot.Value = null; }

        result.Outcome.Should().Be(UnattendedLoginOutcome.EntraUsedOtherSignIn, result.Message);
        result.Run!.EntraAccount.Should().Be(UnattendedEntraAccount.OtherAccount, "the account is classified from the real text, not the masked one");
        result.Run.EntraAccountDomain.Should().Be("bufdir.no");
        result.Run.WithheldScreenshots.Should().BeNullOrEmpty();

        var steps = Directory.GetFiles(trace, "step-*.png");
        var failures = Directory.GetFiles(trace, "last-failure-*.png");
        steps.Should().NotBeEmpty();
        failures.Should().NotBeEmpty();
        foreach (var png in steps.Concat(failures))
            File.ReadAllBytes(png).Take(8).Should().Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, $"{Path.GetFileName(png)} is a PNG");
        shown.Should().HaveCount(steps.Length + failures.Length, "the masking ran before every saved screenshot");
        foreach (var dom in shown)
        {
            dom.Should().NotContainEquivalentOf(OtherUser, "no other address is on the page when it is screenshotted");
            dom.Should().Contain("Trenger mer informasjon for a different account (@bufdir.no)", "the heading");
            dom.Should().Contain("Pålogget som a different account (@bufdir.no)", "the frame from another origin");
            dom.Should().Contain($"Bytt fra a different account (@bufdir.no)", "the aria-label");
            dom.Should().Contain($"value=a different account (@bufdir.no)", "the input value");
            dom.Should().Contain($"Testkonto: {TestUser}", "the test identity stays as itself");
        }

        var lastRun = BirkNext.Api.Controllers.LoggingController.ReadTrace(trace);
        lastRun.Lines.Should().Contain(l => l.Contains("Entra asked about: a different account than the test account (@bufdir.no)"));
        lastRun.Lines.Should().NotContain(l => l.Contains(BrowserAuthenticationText.ScreenshotWithheldNote));
        var everything = string.Join("\n", lastRun.Lines) + "\n" + string.Join("\n", lastRun.FailureLines) + "\n" + string.Join("\n", _runnerLog.Messages) + "\n" + result.Message
            + "\n" + System.Text.Json.JsonSerializer.Serialize(result.Run) + "\n" + System.Text.Json.JsonSerializer.Serialize(lastRun.Run) + "\n" + string.Join("\n", result.Steps.Select(x => x.Detail));
        everything.Should().NotContainEquivalentOf(OtherUser, "another account's address is never shown or written").And.NotContain(Password);
    }

    /// <summary>2026-12-14 (fail closed): a page where the masking script fails (here the page's own script forbids changing its text) gets no
    /// screenshot at all — neither step nor failure screen — and the trace, the failure windows and the run's facts say «screenshot withheld: could
    /// not hide other accounts».</summary>
    [Fact]
    public async Task MaskingThatFails_WithholdsTheScreenshot_AndSaysSo()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var trace = Path.Combine(_dir, "diag-locked");
        var probed = 0;
        UnattendedScreenshotMask.AtScreenshot.Value = _ => { Interlocked.Increment(ref probed); return Task.CompletedTask; };
        UnattendedLoginValidationResult result;
        try { result = await Service("sso-proofup-locked", diagnostics: trace).ValidateAsync(default); }
        finally { UnattendedScreenshotMask.AtScreenshot.Value = null; }

        result.Outcome.Should().Be(UnattendedLoginOutcome.EntraUsedOtherSignIn, result.Message);
        result.Run!.EntraAccount.Should().Be(UnattendedEntraAccount.OtherAccount);
        Directory.GetFiles(trace, "*.png").Should().BeEmpty("no screenshot is saved when other accounts could not be hidden");
        probed.Should().Be(0, "a screenshot is never taken of a page that was not masked");
        result.Run.WithheldScreenshots.Should().Contain("step-01.png").And.Contain("last-failure-1.png");

        var lastRun = BirkNext.Api.Controllers.LoggingController.ReadTrace(trace);
        lastRun.Images.Should().BeEmpty();
        lastRun.Run!.WithheldScreenshots.Should().Equal(result.Run.WithheldScreenshots);
        lastRun.Lines.Should().Contain(l => l.Contains("step-01.png not saved (screenshot withheld: could not hide other accounts)"));
        lastRun.Lines.Should().Contain(l => l.Contains("last-failure-1.png not saved (screenshot withheld: could not hide other accounts)"));
        lastRun.FailureLines.Should().Contain(l => l.Contains("screenshot withheld: could not hide other accounts"));
        var everything = string.Join("\n", lastRun.Lines) + "\n" + string.Join("\n", lastRun.FailureLines) + "\n" + result.Message + "\n" + string.Join("\n", _runnerLog.Messages);
        everything.Should().NotContainEquivalentOf(OtherUser);
    }

    /// <summary>What a screenshot shows of every frame: the visible text, input values (not hidden/password), placeholders, title/aria-label/alt.</summary>
    private static async Task<string> DomAsShownAsync(IPage page)
    {
        var parts = new List<string>();
        foreach (var frame in page.Frames)
            parts.Add(await frame.EvaluateAsync<string>("""
                () => {
                  const out = [document.body ? document.body.innerText : ''];
                  for (const el of document.querySelectorAll('*')) {
                    for (const a of ['title', 'aria-label', 'alt', 'placeholder']) if (el.hasAttribute(a)) out.push(el.getAttribute(a));
                    if ((el.tagName === 'INPUT' && !/^(hidden|password)$/i.test(el.type)) || el.tagName === 'TEXTAREA') out.push('value=' + el.value);
                  }
                  return out.join('\n');
                }
                """));
        return string.Join("\n", parts);
    }

    /// <summary>2026-12-14: proof-up after the password, naming the test account (any case): the test account's registration, as before.</summary>
    [Fact]
    public async Task ProofUpAfterThePassword_ForTheTestAccount_KeepsTheRegisterMfaText()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("proofup-test").ValidateAsync(default);

        result.Outcome.Should().Be(UnattendedLoginOutcome.MfaRegistrationRequired, result.Message);
        result.Run!.EntraAccount.Should().Be(UnattendedEntraAccount.TestIdentity);
        result.Run.StoppedBefore.Should().Be(UnattendedStoppedBefore.AfterPassword);
        BrowserAuthenticationText.Explain(result.Outcome, result.Message, result.Run).Headline.Should().Be("Blocked by Entra: the test account must register MFA first");
    }

    /// <summary>2026-12-14: the run's facts come back with the result (engine, window, profile, user agent) and the ids on the Entra page are
    /// parsed into fields; the trace persists them.</summary>
    [Fact]
    public async Task BlockedWithEntraDetails_TheResultCarriesHowItSignedIn_AndTheEntraIds()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var trace = Path.Combine(_dir, "diag");
        var result = await Service("ca-details", diagnostics: trace).ValidateAsync(default);

        result.Outcome.Should().Be(UnattendedLoginOutcome.ConditionalAccessChallenge, result.Message);
        result.Run.Should().NotBeNull();
        result.Run!.Browser.Should().Be(UnattendedLoginBrowser.Chromium);
        result.Run.Hidden.Should().BeTrue();
        result.Run.FreshProfile.Should().BeTrue();
        result.Run.UserAgent.Should().Contain("HeadlessChrome");
        result.Run.EntraRequestId.Should().Be("7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c");
        result.Run.EntraCorrelationId.Should().Be("0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d");
        result.Run.EntraTimestamp.Should().Be("2026-12-14T08:12:34.567Z");
        result.View.LastValidation!.Run!.EntraRequestId.Should().Be(result.Run.EntraRequestId, "persisted with the validation");
        var lastRun = BirkNext.Api.Controllers.LoggingController.ReadTrace(trace);
        lastRun.Run!.EntraCorrelationId.Should().Be(result.Run.EntraCorrelationId);
        lastRun.Lines.Should().NotContain(l => l.Contains(Password));
    }

    /// <summary>2026-12-11 (QA blocker): Entra's registration screen in its current Norwegian and English wording is proof-up, never
    /// «Login page not recognized»; an ordinary sign-in screen is not.</summary>
    [Theory]
    [InlineData("Trenger mer informasjon", true)]
    [InlineData("Organisasjonen din trenger mer informasjon for å holde kontoen din sikker", true)]
    [InlineData("More information required", true)]
    [InlineData("Your organization needs more information to keep your account secure", true)]
    [InlineData("Mer informasjon er påkrevd", true)]
    [InlineData("Logg på", false)]
    [InlineData("Angi passord", false)]
    public void SecurityInfoRegistration_IsRecognisedByItsWording(string screen, bool expected) =>
        EntraIdLoginFlow.IsSecurityInfoRegistration(screen).Should().Be(expected);

    [Fact]
    public async Task PasskeyOnly_IsUnsupported_NotConnected()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("passkey").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.UnsupportedAuthenticationFlow);
        result.View.ConnectionStatus.Should().Be(UnattendedConnectionStatus.Failed);
        _passwordPosts.Should().BeEmpty();
    }

    /// <summary>2026-12-10 (M2LB QA): the application keeps its page and opens Entra ID in a popup (MSAL loginPopup).</summary>
    [Fact]
    public async Task SignInPopup_IsFollowed_AndTheApplicationPageIsSignedIn()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("popup").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.Succeeded, string.Join("; ", result.Steps.Select(s => $"{s.Key}={s.Status}:{s.Detail}")));
        result.Steps.Single(s => s.Key == "entra-redirect").Detail.Should().Contain("Sign-in window opened");
        _passwordPosts.Should().ContainSingle();
    }

    /// <summary>2026-12-10: Microsoft's newer «Stay signed in?» page (no idDiv_KMSI_Title / idBtn_Back) is answered «No».</summary>
    [Fact]
    public async Task NewStaySignedInScreen_IsAnsweredNo()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("newkmsi").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.Succeeded, string.Join("; ", result.Steps.Select(s => $"{s.Key}={s.Status}:{s.Detail}")));
    }

    /// <summary>2026-12-10: an unknown screen after the password is named in the message (heading only). 2026-12-14 (which account Entra asked
    /// about is the decisive clue): the configured test identity is shown as itself; any other address only as «a different account (@domain)».</summary>
    [Fact]
    public async Task UnknownScreenAfterThePassword_IsNamed_WithTheTestIdentityOnly()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("unknownscreen", fieldWaitMs: 1_500).ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.UnsupportedAuthenticationFlow);
        result.Message.Should().Contain($"Review your session, {TestUser}");
    }

    [Fact]
    public async Task ApplicationWithoutEntraRedirect_IsNeverConnected()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("noredirect").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.EntraRedirectNotDetected);
        result.View.ConnectionStatus.Should().NotBe(UnattendedConnectionStatus.Connected);
        Step(result, "application").Should().Be(UnattendedLoginStepStatus.Passed);
        Step(result, "entra-redirect").Should().Be(UnattendedLoginStepStatus.Failed);
    }

    [Fact]
    public async Task OtherAccountSignedIn_IsIdentityMismatch_NotConnected()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("otheruser").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.IdentityMismatch, result.Message);
        result.View.ConnectionStatus.Should().Be(UnattendedConnectionStatus.Failed);
        Step(result, "authentication").Should().Be(UnattendedLoginStepStatus.Passed, "the URL is back on the application — which alone is not success");
    }

    [Fact]
    public async Task IdentityFromTheApplicationsMsalAccount_IsVerified()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        (await Service("msal").ValidateAsync(default)).Outcome.Should().Be(UnattendedLoginOutcome.Succeeded);
    }

    [Fact]
    public async Task IdentityNotShown_IsNotVerified()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("anonymoushome").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.IdentityNotVerified);
        result.View.ConnectionStatus.Should().Be(UnattendedConnectionStatus.Failed);
    }

    [Fact]
    public async Task ProtectedResourceDenied_IsNotConnected()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Service("ok", protectedResource: "/app/ok/forbidden").ValidateAsync(default);
        result.Outcome.Should().Be(UnattendedLoginOutcome.ProtectedResourceDenied, result.Message);
        Step(result, "identity").Should().Be(UnattendedLoginStepStatus.Passed);
        Step(result, "protected-resource").Should().Be(UnattendedLoginStepStatus.Failed);
        result.View.ConnectionStatus.Should().Be(UnattendedConnectionStatus.Failed);
    }

    [Fact]
    public async Task ExistingInteractiveSession_IsNeverUsed()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        using var playwright = await Playwright.CreateAsync();
        await using var attendedBrowser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        var attended = await attendedBrowser.NewContextAsync();
        await attended.AddCookiesAsync([new Microsoft.Playwright.Cookie { Name = "app_ok", Value = "ok", Url = $"http://localhost:{_server.Port}/" }]);
        await (await attended.NewPageAsync()).GotoAsync(App("ok"));
        _firstAppCookies.Should().Contain(c => c.Contains("app_ok"), "the interactive context is signed in");
        _firstAppCookies.Clear();

        var result = await Service("ok").ValidateAsync(default);

        result.Outcome.Should().Be(UnattendedLoginOutcome.Succeeded);
        _firstAppCookies.First().Should().NotContain("app_ok", "the unattended context starts empty and must sign in itself");
        _passwordPosts.Should().ContainSingle();
    }

    // ── Fake application (localhost) + fake Entra ID (127.0.0.1) ───────────────────────────────────────────────────────────────

    private async Task ServeAsync(HttpListenerContext c, bool entra)
    {
        var parts = c.Request.Url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var cookies = c.Request.Headers["Cookie"] ?? "";
        if (!entra && parts is ["app", var app, ..])
        {
            var s = app;
            var rest = parts.Length > 2 ? parts[2] : "";
            var signedIn = cookies.Contains($"app_{s}=ok");
            if (rest == "" && !_firstAppCookies.Any(_ => true)) _firstAppCookies.Enqueue(cookies);
            var authorize = Entra($"oauth2/v2.0/authorize?s={s}");
            switch (rest)
            {
                case "callback" when s == "popup":
                    // MSAL loginPopup: the sign-in window lands on the application, hands over and closes; the application page reloads signed in.
                    c.Response.Headers.Add("Set-Cookie", $"app_{s}=ok; Path=/; HttpOnly");
                    await Html(c, "<html><body><script>window.opener.location.reload(); window.close();</script></body></html>"); return;
                case "callback":
                    c.Response.Headers.Add("Set-Cookie", $"app_{s}=ok; Path=/; HttpOnly");
                    c.Response.Redirect(App(s)); c.Response.Close(); return;
                case "forbidden":
                    c.Response.StatusCode = 403; await Html(c, "<html><body>Forbidden</body></html>"); return;
                case "admin":
                    if (!signedIn) { c.Response.Redirect(authorize); c.Response.Close(); return; }
                    await Html(c, $"<html><body><header id=\"user-menu\">{TestUser}</header><h1>Administration</h1></body></html>"); return;
            }
            if (s == "frame") { await Html(c, $"<html><body><p>Pålogget som {OtherUser}</p></body></html>"); return; }
            if (s == "noredirect") { await Html(c, "<html><body><h1>M2LB</h1><p>Velkommen</p></body></html>"); return; }
            if (!signedIn)
            {
                var html = s == "popup"
                    ? $"<html><body><div id=\"app\"></div><script>setTimeout(() => window.open('{authorize}', 'msal', 'width=480,height=600'), 600);</script></body></html>"
                    : s == "button"
                    ? $"<html><body><h1>M2LB</h1><button onclick=\"location.href='{authorize}'\">Logg inn</button></body></html>"
                    : $"<html><body><div id=\"app\">Loading…</div><script>setTimeout(() => location.href = '{authorize}', {(s == "slowboot" ? 6000 : 600)});</script></body></html>";
                await Html(c, html); return;
            }
            var shown = s switch { "otheruser" => "annen.bruker@bufdir.no", "msal" or "anonymoushome" => "", _ => TestUser };
            var storage = s switch
            {
                "otheruser" => "localStorage.setItem('x.login.windows.net-acc', JSON.stringify({ homeAccountId: 'h1', username: 'annen.bruker@bufdir.no' }));",
                "msal" => $"sessionStorage.setItem('h2.login.windows.net-acc', JSON.stringify({{ homeAccountId: 'h2', localAccountId: 'l2', username: '{TestUser}' }}));",
                _ => "",
            };
            await Html(c, $"<html><body><header id=\"user-menu\">{shown}</header><main>Dashboard</main><script>{storage}</script></body></html>");
            return;
        }
        if (entra && parts is ["fake-tenant", ..])
        {
            var s = c.Request.QueryString["s"] ?? "ok";
            var step = parts.Length > 1 ? parts[^1] : "";
            if (step == "authorize")
            {
                if (s == "passwordonly") { await Html(c, PasswordScreen(s, "")); return; }
                // 2026-12-14 (AVD intern sone): Entra shows «Trenger mer informasjon» at once, before any username, for the account single sign-on
                // used (the Windows user), or without naming one.
                if (s == "sso-proofup") { await Html(c, $"<html><body><div id='displayName'>{OtherUser}</div><div role='heading'>Trenger mer informasjon</div><p>Organisasjonen din trenger mer informasjon for å holde kontoen din sikker.</p></body></html>"); return; }
                // 2026-12-14 (screenshots): the other account in the heading, the account line, a tile, an input value, an aria-label/title and a
                // frame from another origin; the test identity in the text. «-locked»: the page's own script forbids changing its text.
                if (s is "sso-proofup-shown" or "sso-proofup-locked")
                {
                    var locked = s == "sso-proofup-locked"
                        ? "<script>Object.defineProperty(Text.prototype, 'nodeValue', { configurable: true, get() { return this.data; }, set(v) { throw new Error('read-only text'); } });</script>" : "";
                    await Html(c, $"""
                        <html><head><title>Logg på</title>{locked}</head><body><div id='displayName'>{OtherUser}</div>
                        <div role='heading'>Trenger mer informasjon for {OtherUser}</div>
                        <p>Organisasjonen din trenger mer informasjon for å holde kontoen din sikker.</p>
                        <div class='identity' title='Konto {OtherUser}'>{OtherUser}</div>
                        <input type='text' id='acct' readonly value='{OtherUser}' placeholder='{OtherUser}'>
                        <button type='button' aria-label='Bytt fra {OtherUser}'>Bytt konto</button>
                        <p>Testkonto: {TestUser}</p>
                        <iframe src='{App("frame")}' width='400' height='60'></iframe></body></html>
                        """); return;
                }
                if (s == "sso-proofup-noaccount") { await Html(c, "<html><body><div role='heading'>Trenger mer informasjon</div><p>Organisasjonen din trenger mer informasjon for å holde kontoen din sikker.</p></body></html>"); return; }
                if (s == "passkey") { await Html(c, "<html><body><div id=\"fidoDialogTitle\">Logg på med en tilgangsnøkkel</div><p>Bruk sikkerhetsnøkkelen.</p></body></html>"); return; }
                if (s == "picker")
                {
                    await Html(c, $"""
                        <html><body><div id="loginHeader">Velg en konto</div><div id="tilesHolder">
                        <div class="table" role="button" data-test-id="{TestUser}" onclick="location.href='{Entra($"password?s={s}")}'">{TestUser}</div>
                        <div id="otherTile" role="button" onclick="location.href='{Entra($"authorize?s=ok")}'">Bruk en annen konto</div></div></body></html>
                        """); return;
                }
                await Html(c, UsernameScreen(s, "")); return;
            }
            if (step == "password") { await Html(c, PasswordScreen(s, "")); return; }
            if (step == "kmsi") { c.Response.Redirect(App(s, "callback")); c.Response.Close(); return; }
            if (step == "login" && c.Request.HttpMethod == "POST")
            {
                var form = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                var fields = form.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => WebUtility.UrlDecode(p[0]), p => p.Length > 1 ? WebUtility.UrlDecode(p[1]) : "");
                var login = fields.GetValueOrDefault("loginfmt") ?? "";
                var password = fields.GetValueOrDefault("passwd") ?? "";
                if (password.Length == 0)
                {
                    await Html(c, login == TestUser ? PasswordScreen(s, "") : UsernameScreen(s, "Vi finner ingen konto med det brukernavnet.")); return;
                }
                _passwordPosts.Enqueue(s);
                if (password != Password) { await Html(c, PasswordScreen(s, "Passordet er feil. Prøv på nytt.")); return; }
                switch (s)
                {
                    case "mfa": await Html(c, "<html><body><div id=\"idDiv_SAOTCAS_Title\">Godkjenn påloggingsforespørsel</div><p>Åpne Authenticator-appen.</p></body></html>"); return;
                    case "proofup-trenger": await Html(c, "<html><body><div role='heading'>Trenger mer informasjon</div><p>Organisasjonen din trenger mer informasjon for å holde kontoen din sikker.</p><a>Hopp over for nå</a><input type='button' value='Neste'></body></html>"); return;
                    case "proofup-test": await Html(c, $"<html><body><div id='displayName'>{TestUser.ToUpperInvariant()}</div><div role='heading'>Trenger mer informasjon</div><p>Organisasjonen din trenger mer informasjon.</p></body></html>"); return;
                    case "proofup": await Html(c, "<html><body><div>Mer informasjon kreves</div><p>Organisasjonen trenger mer informasjon for å holde kontoen sikker.</p></body></html>"); return;
                    case "newkmsi":
                        await Html(c, $"""<html><body><div role="heading">Stay signed in?</div><p>Do this to reduce the number of times you are asked to sign in.</p><button id="acceptButton" data-testid="primaryButton">Yes</button><button id="declineButton" data-testid="secondaryButton" onclick="location.href='{Entra($"kmsi?s={s}")}'">No</button></body></html>"""); return;
                    case "unknownscreen": await Html(c, $"<html><body><div role=\"heading\">Review your session, {TestUser}</div><p>Next</p></body></html>"); return;
                    case "ca": await Html(c, "<html><body><h1>You can't get there from here</h1><p>This application contains sensitive information and can only be accessed from managed devices.</p></body></html>"); return;
                    case "ca-details":
                        // 2026-12-14: Entra's blocked page with its «More details» section (the identifiers an Entra administrator looks up).
                        await Html(c, "<html><body><div role='heading'>You cannot access this right now</div><a id='idBtn_Error_Details' onclick=\"document.getElementById('d').style.display='block'\">More details</a>"
                            + "<div id='d' style='display:none'>Troubleshooting details Error Code: 53003 Request Id: 7c1f2a3b-0d4e-4f5a-9b6c-1d2e3f4a5b6c Correlation Id: 0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d Timestamp: 2026-12-14T08:12:34.567Z App name: M2LB</div></body></html>"); return;
                }
                await Html(c, $"""
                    <html><body><div id="KmsiCheckboxField"></div><div id="idDiv_KMSI_Title">Vil du forbli pålogget?</div>
                    <input type="button" id="idBtn_Back" value="Nei" onclick="location.href='{Entra($"kmsi?s={s}")}'"><input type="submit" id="idSIButton9" value="Ja"></body></html>
                    """);
                return;
            }
        }
        c.Response.StatusCode = 404;
        await Html(c, "<html><body>Not found</body></html>");
    }

    private string UsernameScreen(string s, string error) => $"""
        <html><body><form id="f1" method="post" action="{Entra($"login?s={s}")}"><div id="loginHeader">Logg på</div>
        <input type="email" name="loginfmt" id="i0116" placeholder="E-post, telefon eller Skype">
        <input type="password" name="passwd" class="moveOffScreen" tabindex="-1" aria-hidden="true" style="position:absolute;left:-10000px;top:-10000px">
        <div id="usernameError">{error}</div><input type="submit" id="idSIButton9" value="Neste"></form></body></html>
        """;

    private string PasswordScreen(string s, string error) => $"""
        <html><body><form id="f1" method="post" action="{Entra($"login?s={s}")}"><input type="hidden" name="loginfmt" value="{TestUser}">
        <div id="displayName">{TestUser}</div><div id="loginHeader">Skriv inn passord</div><div id="passwordError">{error}</div>
        <input type="password" name="passwd" id="i0118" placeholder="Passord"><a id="idA_PWD_ForgotPassword" href="#">Glemt passordet?</a>
        <input type="submit" id="idSIButton9" value="Logg på"></form></body></html>
        """;

    private static async Task Html(HttpListenerContext context, string html)
    {
        try
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            var bytes = Encoding.UTF8.GetBytes(html);
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
    }
}
