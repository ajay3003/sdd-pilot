using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.BrowserAuthentication;
using Microsoft.Playwright;

namespace BirkNext.Api.Services.BrowserAuthentication;

/// <summary>
/// Microsoft Entra ID unattended sign-in, in the fresh browser context the runner created:
/// application → redirect to Entra ID → (account picker) → username → password → (stay signed in: No) → back to the application → test
/// identity confirmed in the application → protected resource accessible. Each step is reported on its own.
/// <para>Recognition uses the stable element names of the Entra ID sign-in page (<c>loginfmt</c>, <c>passwd</c>, <c>idSIButton9</c>,
/// <c>idBtn_Back</c>, <c>KmsiCheckboxField</c>, <c>tilesHolder</c>/<c>otherTile</c>, <c>usernameError</c>/<c>passwordError</c>,
/// <c>idDiv_SAOTCAS_Title</c>/<c>idDiv_SAOTCC_Title</c>) — not a generic "first text box". The hidden password field Entra renders off-screen
/// on the username screen is ignored. One password submission only; MFA, proof-up and conditional access stop the login (never answered);
/// passkey/certificate/federated screens are reported as unsupported. A URL alone never counts as signed in: the identity must be confirmed.</para>
/// </summary>
internal sealed class EntraIdLoginFlow(IReadOnlySet<string> entraHosts, UnattendedLoginTimeouts timeouts)
{
    public static readonly IReadOnlySet<string> DefaultEntraHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "login.microsoftonline.com", "login.microsoft.com" };

    /// <summary>
    /// Development-only seam for a local fake Entra ID sign-in page: BrowserAuthentication:Unattended:DevelopmentEntraHosts (comma-separated),
    /// entries "host" or "host:port", honoured only in Development and only for loopback hosts, added to the real Entra ID hosts. Production always uses the real hosts only.
    /// </summary>
    public static IReadOnlySet<string>? DevelopmentHosts(IHostEnvironment environment, IConfiguration configuration)
    {
        if (!environment.IsDevelopment() || configuration["BrowserAuthentication:Unattended:DevelopmentEntraHosts"] is not { Length: > 0 } value) return null;
        var loopback = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(h => h.Split(':')[0] is var host && (host is "localhost" || (System.Net.IPAddress.TryParse(host, out var ip) && System.Net.IPAddress.IsLoopback(ip)))).ToList();
        return loopback.Count == 0 ? null : new HashSet<string>(DefaultEntraHosts.Concat(loopback), StringComparer.OrdinalIgnoreCase);
    }

    private const string UsernameField = "input[name='loginfmt'], #i0116";
    private const string PasswordField = "input[name='passwd'], #i0118";
    private const string PrimaryButton = "#idSIButton9, input[type='submit'][data-report-event='Signin_Submit']";
    private const string KmsiScreen = "#KmsiCheckboxField, #idDiv_KMSI_Title, [data-viewid='4']";
    private const string KmsiNo = "#idBtn_Back";
    /// <summary>2026-12-10 (real M2LB sign-in stopped after the password on «a screen BirkNext does not recognise»): Microsoft's newer sign-in
    /// pages have no idDiv_KMSI_Title / idBtn_Back. «Stay signed in?» is recognised by its heading text and answered with its secondary button.</summary>
    private const string KmsiNoNew = "#declineButton, button[data-testid='secondaryButton'], input[type='button'][value='No'], input[type='button'][value='Nei']";
    private static readonly System.Text.RegularExpressions.Regex KmsiText = new(@"Stay signed in\?|Vil du forbli pålogget\?|Forbli pålogget\?",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private const string Heading = "#loginHeader, [role='heading'], h1, h2, .title, [id^='idDiv_'][id$='_Title']";
    private const string AccountTiles = "#tilesHolder, .table[role='button'][data-test-id], div[data-test-id]";
    private const string OtherAccountTile = "#otherTile, #otherTileText";
    private const string ErrorElements = "#usernameError:not(:empty), #passwordError:not(:empty), #idTD_Error:not(:empty), #errorText:not(:empty)";
    private const string EntraChallenge = "#idDiv_SAOTCAS_Title, #idDiv_SAOTCC_Title, #idTxtBx_SAOTCC_OTC, #idDiv_SAOTCS_Title, #idDiv_ProofUp_Title, #idRichContext_DisplaySign";
    private const string Unsupported = "#fidoDialogTitle, #idDiv_RemoteNGC_PollingDescription, #certificateAuthBtn, [data-unsupported-auth]";
    /// <summary>2026-12-14: the same wording rule that maps older stored results (BrowserAuthenticationText.Cause), so a screen and a stored message
    /// are classified alike.</summary>
    private static readonly Regex ProofUpText = BrowserAuthenticationText.SecurityInfoRegistrationText;
    private const string ProofUpScreen = "#idDiv_ProofUp_Title";
    /// <summary>2026-12-11 (QA blocker): «Trenger mer informasjon» is Entra's security-info registration (proof-up) screen. It is a policy step a
    /// person answers; BirkNext never skips it («Hopp over»).</summary>
    internal static bool IsSecurityInfoRegistration(string text) => ProofUpText.IsMatch(text);
    private static readonly Regex MfaText = new(@"approve (the |this |your )?sign[- ]?in( request)?|enter (the )?code|verify your identity|godkjenn påloggings(forespørsel|forespørselen)|bekreft identiteten|skriv inn kode",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SignInPrompt = new(@"^\s*(logg (inn|på)|sign in|log in)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed class Steps
    {
        public static readonly (string Key, string Label)[] All =
        [
            ("application", "Application connectivity"), ("entra-redirect", "Entra ID redirect"), ("login-form", "Login form detection"),
            ("credential-submission", "Credential submission"), ("authentication", "Authentication completion"),
            ("identity", "Test-user identity verification"), ("protected-resource", "Protected-resource access"),
        ];
        private readonly Dictionary<string, (UnattendedLoginStepStatus Status, string Detail)> _done = [];
        public void Pass(string key, string detail) => _done[key] = (UnattendedLoginStepStatus.Passed, detail);
        public void Fail(string key, string detail) => _done[key] = (UnattendedLoginStepStatus.Failed, detail);
        public void Interaction(string key, string detail) => _done[key] = (UnattendedLoginStepStatus.RequiresInteraction, detail);
        public bool Has(string key) => _done.ContainsKey(key);
        public List<UnattendedLoginStep> Build() =>
            [.. All.Select(s => _done.TryGetValue(s.Key, out var d) ? new UnattendedLoginStep(s.Key, s.Label, d.Status, d.Detail) : new UnattendedLoginStep(s.Key, s.Label, UnattendedLoginStepStatus.NotReached, "Not reached"))];
    }

    private sealed record Result(UnattendedLoginOutcome Outcome, string Message);

    /// <summary>An Entra ID sign-in page: its host (or host:port, for a local fake) is one of the Entra ID hosts.</summary>
    public bool IsEntraHost(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (entraHosts.Contains(uri.Host) || entraHosts.Contains(uri.Authority));

    /// <summary>2026-12-10 (M2LB QA): an application whose MSAL signs in with a popup keeps its own page and opens Entra ID in a new window
    /// of the same fresh context. That window is the sign-in page.</summary>
    private IPage? EntraPopup(IPage page) => page.Context.Pages.LastOrDefault(p => p != page && !p.IsClosed && IsEntraHost(p.Url));

    /// <param name="alreadyNavigated">True when the generic flow already opened the application and was redirected to Entra ID.</param>
    public async Task<(UnattendedLoginOutcome Outcome, string Message, List<UnattendedLoginStep> Steps)> LoginAsync(IPage page, UnattendedLoginSettings settings,
        UnattendedLoginCredential credential, Func<IPage, string, CancellationToken, Task<UnattendedLoginAttempt?>> navigate, bool alreadyNavigated, CancellationToken ct)
    {
        var steps = new Steps();
        var result = await RunAsync(page, settings, credential, navigate, alreadyNavigated, steps, ct);
        return (result.Outcome, result.Message, steps.Build());
    }

    private async Task<Result> RunAsync(IPage page, UnattendedLoginSettings settings, UnattendedLoginCredential credential,
        Func<IPage, string, CancellationToken, Task<UnattendedLoginAttempt?>> navigate, bool alreadyNavigated, Steps steps, CancellationToken ct)
    {
        var appUrl = settings.LoginUrl!;
        var appAuthority = new Uri(appUrl).Authority;

        // 1. Application connectivity (a fresh context: no cookie, storage or session from any attended flow).
        if (!alreadyNavigated && await navigate(page, appUrl, ct) is { } failure)
        {
            steps.Fail("application", failure.Message);
            return new(failure.Outcome, failure.Message);
        }
        steps.Pass("application", $"{UnattendedLoginRunner.SafeOrigin(appUrl)} answered.");

        // 2. Redirect to Entra ID. SPAs redirect after their script starts; some show a sign-in button first (clicked once — no credential).
        var redirectDeadline = Stopwatch.StartNew();
        var clickedSignIn = false;
        IPage login = page;
        while (!IsEntraHost(page.Url) && EntraPopup(page) is not { } popup)
        {
            ct.ThrowIfCancellationRequested();
            if (redirectDeadline.ElapsedMilliseconds > timeouts.RedirectWaitMs)
            {
                const string message = "The application did not redirect to Microsoft Entra ID in a fresh browser context, so no sign-in happened. An existing or anonymous session is never accepted as proof.";
                steps.Fail("entra-redirect", message);
                return new(UnattendedLoginOutcome.EntraRedirectNotDetected, message);
            }
            if (!clickedSignIn && redirectDeadline.ElapsedMilliseconds > 2_500 && await SignInButtonAsync(page) is { } button)
            {
                clickedSignIn = true;
                try { await button.ClickAsync(new LocatorClickOptions { Timeout = 3_000, NoWaitAfter = true }); } catch (PlaywrightException) { }
            }
            await Task.Delay(150, ct);
        }
        if (!IsEntraHost(page.Url) && EntraPopup(page) is { } signInWindow) login = signInWindow;
        steps.Pass("entra-redirect", $"{(login == page ? "Redirected" : "Sign-in window opened")} to {new Uri(login.Url).Host}{(clickedSignIn ? " after the application's sign-in button" : "")}.");

        // 3–5. Entra ID screens until the browser is back on the application.
        var submitted = false;
        // 2026-12-14 (AVD: «Trenger mer informasjon» before any credential was typed): whether the test account was entered (its username typed,
        // its tile chosen, or its password screen already selected), so a stop before that is never blamed on the test account.
        var usernameTyped = false;
        UnattendedStoppedBefore Stopped() => submitted ? UnattendedStoppedBefore.AfterPassword : usernameTyped ? UnattendedStoppedBefore.Password : UnattendedStoppedBefore.Username;
        var screenDeadline = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (UnattendedLoginTrace.Current is { } trace && !login.IsClosed)
                await trace.ScreenAsync(login, await ScreenNameAsync(login, credential.LoginName), submitted ? "after password" : "before password");
            // A sign-in window (popup) is done when it closes or is back on the application: the application page takes over.
            var url = login != page && login.IsClosed ? page.Url : login.Url;
            if (Uri.TryCreate(url, UriKind.Absolute, out var current) && string.Equals(current.Authority, appAuthority, StringComparison.OrdinalIgnoreCase) && !IsEntraHost(url))
            {
                if (!submitted)
                {
                    const string message = "The browser returned to the application without a credential being submitted. Without a sign-in this is not accepted as proof of authentication.";
                    steps.Fail("credential-submission", message);
                    return new(UnattendedLoginOutcome.SuccessNotConfirmed, message);
                }
                break;
            }
            if (!IsEntraHost(url) && Uri.TryCreate(url, UriKind.Absolute, out var other) && other.Scheme is "http" or "https")
            {
                var message = $"Sign-in was handed to another identity provider ({other.Host}); BirkNext automates Microsoft Entra ID only.";
                steps.Fail(steps.Has("login-form") ? "authentication" : "login-form", message);
                return new(UnattendedLoginOutcome.UnsupportedAuthenticationFlow, message);
            }

            if (await ChallengeAsync(login) is { } challenge)
            {
                // 2026-12-10 (QA validation stopped here): name the screen and the words that decided it, so the tester can tell a device/
                // conditional access policy from MFA without opening a browser. Identities are masked by ScreenNameAsync.
                // 2026-12-14 (one cause, one headline): the outcome IS the cause (registration, MFA prompt, conditional access); the message, the
                // step and the stored outcome are all made from it here, so they cannot say different things.
                var screen = await ScreenNameAsync(login, credential.LoginName);
                var matched = challenge == UnattendedLoginOutcome.ConditionalAccessChallenge
                    ? UnattendedLoginRunner.ConditionalAccessText.Match(await UnattendedLoginRunner.BodyTextAsync(login)) is { Success: true } m ? m.Value : null
                    : null;
                // Entra keeps the identifiers IT needs behind «More details»; opening it only shows information (no sign-in step is taken).
                try
                {
                    var more = login.Locator("#idBtn_Error_Details, #idA_MoreDetails, a:has-text('More details'), a:has-text('Flere detaljer'), button:has-text('More details'), button:has-text('Flere detaljer')").First;
                    if (await more.CountAsync() > 0 && await more.IsVisibleAsync()) { await more.ClickAsync(new LocatorClickOptions { Timeout = 2_000, NoWaitAfter = true }); await Task.Delay(500, ct); }
                }
                catch (PlaywrightException) { }
                var fullText = await FullTextAsync(login);
                RecordDetails(fullText);
                // 2026-12-14: which account Entra asked about and where it stopped decide whether the cause is the test account's at all.
                var (account, stopped) = await RecordAccountAsync(login, credential.LoginName, Stopped(), fullText);
                challenge = BrowserAuthenticationText.TestAccountReached(account, stopped) ? challenge : UnattendedLoginOutcome.EntraUsedOtherSignIn;
                var message = ChallengeMessage(challenge, account == UnattendedEntraAccount.OtherAccount)
                    + (screen is null ? "" : $" The screen said: «{screen}».")
                    + (matched is null || (screen?.Contains(matched, StringComparison.OrdinalIgnoreCase) ?? false) ? "" : $" Recognised by: «{matched}».")
                    + (EntraDetails(fullText) is { Length: > 0 } details ? $" Details from Entra: {details}." : "");
                if (UnattendedLoginTrace.Current is { } blocked)
                {
                    blocked.Note($"stopped: {challenge}; Entra details (for IT, incl. IP): {TraceDetails(fullText)}");
                    await blocked.ScreenAsync(login, "blocked — details opened", "after password");
                }
                steps.Interaction(submitted ? "authentication" : steps.Has("login-form") ? "credential-submission" : "login-form", message);
                return new(challenge, message);
            }
            if (await AnyVisibleAsync(login, Unsupported))
            {
                const string message = "Microsoft Entra ID offers a sign-in method BirkNext does not automate (passkey, security key, phone sign-in or certificate).";
                steps.Fail(submitted ? "authentication" : "login-form", message);
                return new(UnattendedLoginOutcome.UnsupportedAuthenticationFlow, message);
            }
            if (await AnyVisibleAsync(login, ErrorElements))
            {
                var message = submitted ? "Microsoft Entra ID rejected the password. It was not retried, so the account is not locked by repeated attempts."
                    : "Microsoft Entra ID did not accept the test identity name.";
                steps.Fail(submitted ? "authentication" : "credential-submission", message);
                return new(UnattendedLoginOutcome.AuthenticationRejected, message);
            }

            if (await OnScreenAsync(login, PasswordField))
            {
                if (submitted)
                {
                    // Entra shows the password screen again only with an error; give the error a moment to render.
                    await Task.Delay(200, ct);
                    if (screenDeadline.ElapsedMilliseconds > timeouts.FieldWaitMs * 2L)
                    {
                        const string message = "Microsoft Entra ID kept the password screen after the single submission (credential not accepted). It was not retried.";
                        steps.Fail("authentication", message);
                        return new(UnattendedLoginOutcome.AuthenticationRejected, message);
                    }
                    continue;
                }
                if (await DisplayedAccountAsync(login) is { Length: > 0 } displayed && !Same(displayed, credential.LoginName))
                {
                    const string message = "The Microsoft Entra ID password screen is for another account than the configured test identity. No password was entered.";
                    steps.Fail("login-form", message);
                    return new(UnattendedLoginOutcome.IdentityMismatch, message);
                }
                if (!steps.Has("login-form")) steps.Pass("login-form", "Password screen with the test identity already selected.");
                usernameTyped = true;
                UnattendedLoginTrace.Current?.Note("action: password typed (hidden) and submitted once");
                await login.Locator(PasswordField).First.FillAsync(credential.Password, new LocatorFillOptions { Timeout = timeouts.FieldWaitMs });
                await ClickPrimaryAsync(login, PasswordField);
                submitted = true;
                screenDeadline.Restart();
                steps.Pass("credential-submission", "Test identity and password submitted once.");
                continue;
            }
            if (await OnScreenAsync(login, UsernameField))
            {
                if (steps.Has("login-form") && screenDeadline.ElapsedMilliseconds < 1_000) { await Task.Delay(150, ct); continue; }
                steps.Pass("login-form", "Microsoft Entra ID username and password screens.");
                UnattendedLoginTrace.Current?.Note("action: username typed and Next pressed");
                await login.Locator(UsernameField).First.FillAsync(credential.LoginName, new LocatorFillOptions { Timeout = timeouts.FieldWaitMs });
                usernameTyped = true;
                await ClickPrimaryAsync(login, UsernameField);
                screenDeadline.Restart();
                await Task.Delay(300, ct);
                continue;
            }
            if (await AnyVisibleAsync(login, KmsiNoNew) && KmsiText.IsMatch(await UnattendedLoginRunner.BodyTextAsync(login)))
            {
                await login.Locator(KmsiNoNew).First.ClickAsync(new LocatorClickOptions { Timeout = 3_000, NoWaitAfter = true });
                await Task.Delay(300, ct);
                continue;
            }
            if (await AnyVisibleAsync(login, KmsiScreen) && await UnattendedLoginRunner.VisibleAsync(login, KmsiNo))
            {
                // "Stay signed in?" → No: nothing persists beyond this isolated context anyway.
                UnattendedLoginTrace.Current?.Note("action: «Stay signed in?» → No");
                await login.Locator(KmsiNo).First.ClickAsync(new LocatorClickOptions { Timeout = 3_000, NoWaitAfter = true });
                await Task.Delay(300, ct);
                continue;
            }
            if (!submitted && await AnyVisibleAsync(login, AccountTiles))
            {
                var tile = login.Locator($"[data-test-id='{credential.LoginName.Replace("'", "")}'], #tilesHolder [role='button']:has-text('{credential.LoginName.Replace("'", "")}')").First;
                if (await tile.CountAsync() > 0 && await tile.IsVisibleAsync()) { await tile.ClickAsync(new LocatorClickOptions { Timeout = 3_000, NoWaitAfter = true }); usernameTyped = true; }
                else if (await AnyVisibleAsync(login, OtherAccountTile)) await login.Locator(OtherAccountTile).First.ClickAsync(new LocatorClickOptions { Timeout = 3_000, NoWaitAfter = true });
                UnattendedLoginTrace.Current?.Note("action: account picker → test identity (or «Use another account»)");
                if (!steps.Has("login-form")) steps.Pass("login-form", "Account picker: the test identity was chosen.");
                await Task.Delay(300, ct);
                continue;
            }
            if (screenDeadline.ElapsedMilliseconds > timeouts.FieldWaitMs * 2L)
            {
                var screen = await ScreenNameAsync(login, credential.LoginName);
                RecordDetails(await FullTextAsync(login));
                if (UnattendedLoginTrace.Current is { } stuck)
                {
                    var full = await FullTextAsync(login);
                    stuck.Note($"stuck on an unrecognised screen; username field on screen: {await OnScreenAsync(login, UsernameField)}, password field on screen: {await OnScreenAsync(login, PasswordField)}");
                    stuck.Note($"Entra details (for IT, incl. IP): {TraceDetails(full)}");
                    var masked = BrowserAuthenticationText.MaskAccounts(full, credential.LoginName);
                    stuck.Note($"visible text (other accounts masked): {masked[..Math.Min(masked.Length, 1500)]}");
                }
                if (screen is not null && IsSecurityInfoRegistration(screen))
                {
                    // 2026-12-14: the same cause, outcome and wording as the challenge path (it was «InteractiveChallengeDetected» with a Failed step).
                    var (account, stopped) = await RecordAccountAsync(login, credential.LoginName, Stopped(), await FullTextAsync(login));
                    var cause = BrowserAuthenticationText.TestAccountReached(account, stopped) ? UnattendedLoginOutcome.MfaRegistrationRequired : UnattendedLoginOutcome.EntraUsedOtherSignIn;
                    var proofUp = ChallengeMessage(cause, account == UnattendedEntraAccount.OtherAccount) + $" The screen said: «{screen}».";
                    steps.Interaction(submitted ? "authentication" : steps.Has("login-form") ? "credential-submission" : "login-form", proofUp);
                    return new(cause, proofUp);
                }
                var message = (submitted
                    ? "After the password, Microsoft Entra ID showed a screen BirkNext does not recognise and did not return to the application."
                    : "No Microsoft Entra ID username, account or password screen was recognised.")
                    + (screen is null ? "" : $" The screen said: «{screen}».");
                steps.Fail(submitted ? "authentication" : "login-form", message);
                return new(submitted ? UnattendedLoginOutcome.UnsupportedAuthenticationFlow : UnattendedLoginOutcome.LoginPageNotRecognized, message);
            }
            await Task.Delay(150, ct);
        }
        steps.Pass("authentication", $"Microsoft Entra ID returned to {UnattendedLoginRunner.SafeOrigin(page.Url)}{(login != page ? " (sign-in window)" : "")}.");

        // 6. Test identity: the application must show it (page text, or the signed-in account the application's MSAL keeps in web storage —
        //    account metadata and the ID token's preferred_username/upn only, never a token). A different account is a mismatch; none found is
        //    "not verified". Never URL alone.
        //    2026-12-14 (Windows SSO in the AVD): any account Entra signed in that is not the test identity fails at once — even when the page also
        //    shows the test identity — with «Entra signed in a different account», and the session is never used.
        var identityDeadline = Stopwatch.StartNew();
        string? seen = null;
        while (identityDeadline.ElapsedMilliseconds < timeouts.FieldWaitMs * 2L)
        {
            ct.ThrowIfCancellationRequested();
            if (IsEntraHost(page.Url)) break;
            var (inPage, accounts) = await IdentityEvidenceAsync(page, credential.LoginName, settings.SuccessSelector);
            if (accounts.FirstOrDefault(a => !Same(a, credential.LoginName)) is { } other)
            {
                var domain = other.Contains('@') ? other[(other.LastIndexOf('@') + 1)..].ToLowerInvariant() : null;
                UnattendedRunRecorder.Current?.Update(f => f with { EntraAccount = UnattendedEntraAccount.OtherAccount, EntraAccountDomain = domain, StoppedBefore = UnattendedStoppedBefore.AfterPassword });
                UnattendedLoginTrace.Current?.Note($"identity check: Entra signed in a different account than the test account{(domain is null ? "" : $" (@{domain})")}; the session is not used");
                var message = "Entra signed in a different account: the account the application holds after sign-in (ID token / MSAL account) is not the configured test identity"
                    + (domain is null ? "" : $" ({BrowserAuthenticationText.OtherAccountText(domain)})") + ". BirkNext did not use the session.";
                steps.Fail("identity", message);
                return new(UnattendedLoginOutcome.EntraSignedInOtherAccount, message);
            }
            if (inPage || accounts.Any(a => Same(a, credential.LoginName))) { seen = credential.LoginName; break; }
            await Task.Delay(250, ct);
        }
        if (seen is null)
        {
            var message = IsEntraHost(page.Url)
                ? "The application sent the browser back to Microsoft Entra ID: the session was not established."
                : "The application did not show the configured test identity after sign-in.";
            steps.Fail("identity", message);
            return new(UnattendedLoginOutcome.IdentityNotVerified, message);
        }
        if (!string.IsNullOrWhiteSpace(settings.SuccessSelector) && !await UnattendedLoginRunner.VisibleAsync(page, settings.SuccessSelector))
        {
            const string message = "The test identity was seen, but the configured authenticated page marker did not appear.";
            steps.Fail("identity", message);
            return new(UnattendedLoginOutcome.SuccessNotConfirmed, message);
        }
        steps.Pass("identity", $"Signed in as the configured test identity ({UnattendedLoginStore.MaskLoginName(seen)}).");

        // 7. Protected resource in the same authenticated context.
        var resource = ResolveResource(appUrl, settings.ProtectedResourceUrl);
        if (await navigate(page, resource, ct) is { } denied)
        {
            var message = $"The protected resource could not be opened: {denied.Message}";
            steps.Fail("protected-resource", message);
            return new(UnattendedLoginOutcome.ProtectedResourceDenied, message);
        }
        var settle = Stopwatch.StartNew();
        while (settle.ElapsedMilliseconds < 2_000 && !IsEntraHost(page.Url)) await Task.Delay(200, ct);
        if (IsEntraHost(page.Url) || await OnScreenAsync(page, PasswordField) || await OnScreenAsync(page, UsernameField))
        {
            const string message = "The protected resource asked for sign-in again: the authenticated session does not reach it.";
            steps.Fail("protected-resource", message);
            return new(UnattendedLoginOutcome.ProtectedResourceDenied, message);
        }
        if (!string.IsNullOrWhiteSpace(settings.SuccessSelector) && !await WaitVisibleAsync(page, settings.SuccessSelector, timeouts.FieldWaitMs, ct))
        {
            const string message = "The protected resource opened without the authenticated page marker.";
            steps.Fail("protected-resource", message);
            return new(UnattendedLoginOutcome.ProtectedResourceDenied, message);
        }
        steps.Pass("protected-resource", $"{new Uri(resource).AbsolutePath} opened in the authenticated session.");
        return new(UnattendedLoginOutcome.Succeeded, "Signed in with Microsoft Entra ID: identity and protected resource confirmed.");
    }

    internal static string ResolveResource(string appUrl, string? protectedResource) =>
        string.IsNullOrWhiteSpace(protectedResource) ? appUrl : Uri.TryCreate(new Uri(appUrl), protectedResource, out var resolved) ? resolved.ToString() : appUrl;

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Entra challenge screens by their element ids first; text only when no username/password field is on screen (the password
    /// screen itself may mention other sign-in options, which is not a challenge).</summary>
    /// <para>2026-12-14 (one cause, one headline): the screen is classified once — security-info registration (proof-up) →
    /// <see cref="UnattendedLoginOutcome.MfaRegistrationRequired"/>; an authenticator approval or a code → <see cref="UnattendedLoginOutcome.MfaPromptRequired"/>;
    /// «You cannot access this right now» and the like → <see cref="UnattendedLoginOutcome.ConditionalAccessChallenge"/>.</para>
    private static async Task<UnattendedLoginOutcome?> ChallengeAsync(IPage page)
    {
        var text = await UnattendedLoginRunner.BodyTextAsync(page);
        if (await AnyVisibleAsync(page, ProofUpScreen)) return UnattendedLoginOutcome.MfaRegistrationRequired;
        if (await AnyVisibleAsync(page, EntraChallenge) || await UnattendedLoginRunner.VisibleAsync(page, UnattendedLoginRunner.ChallengeSelector))
            return ProofUpText.IsMatch(text) ? UnattendedLoginOutcome.MfaRegistrationRequired : UnattendedLoginOutcome.MfaPromptRequired;
        if (UnattendedLoginRunner.ConditionalAccessText.IsMatch(text)) return UnattendedLoginOutcome.ConditionalAccessChallenge;
        if (await OnScreenAsync(page, PasswordField) || await OnScreenAsync(page, UsernameField)) return null;
        if (ProofUpText.IsMatch(text)) return UnattendedLoginOutcome.MfaRegistrationRequired;
        return MfaText.IsMatch(text) ? UnattendedLoginOutcome.MfaPromptRequired : null;
    }

    /// <summary>The first sentence of a blocked sign-in's message, made from its cause only.</summary>
    internal static string ChallengeMessage(UnattendedLoginOutcome cause, bool otherAccountShown = false) => cause switch
    {
        UnattendedLoginOutcome.EntraUsedOtherSignIn => "Unattended login stopped: " + BrowserAuthenticationText.OtherSignInText(otherAccountShown) + " BirkNext does not skip or answer that screen.",
        UnattendedLoginOutcome.ConditionalAccessChallenge => "Unattended login blocked: Microsoft Entra ID requires an interactive/conditional access step. It was not bypassed.",
        UnattendedLoginOutcome.MfaRegistrationRequired => "Unattended login blocked: Microsoft Entra ID asks the test account to register security information (MFA setup, «Trenger mer informasjon») before it may sign in. BirkNext does not skip or answer it.",
        _ => "Unattended login blocked: Microsoft Entra ID asks for MFA (an authenticator approval or a code). It was not answered.",
    };

    /// <summary>
    /// 2026-12-14: the account the blocking Entra screen names (the account line, the tile, or an address in the heading or text), classified against
    /// the test identity, and where the sign-in stopped — both recorded in the run's facts and noted in the trace. Another address is never kept:
    /// only «a different account» and its domain.
    /// </summary>
    private static async Task<(UnattendedEntraAccount Account, UnattendedStoppedBefore Stopped)> RecordAccountAsync(IPage page, string testIdentity,
        UnattendedStoppedBefore stopped, string fullText)
    {
        var shown = new List<string?>();
        try
        {
            var all = page.Locator(AccountShown);
            var count = Math.Min(await all.CountAsync(), 10);
            for (var i = 0; i < count; i++)
                if (await all.Nth(i).IsVisibleAsync()) shown.Add(await all.Nth(i).InnerTextAsync(new LocatorInnerTextOptions { Timeout = 1_000 }));
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException) { }
        var (account, domain) = BrowserAuthenticationText.ClassifyAccount(shown, testIdentity);
        if (account == UnattendedEntraAccount.NotShown) (account, domain) = BrowserAuthenticationText.ClassifyAccount([fullText], testIdentity);
        UnattendedRunRecorder.Current?.Update(f => f with { EntraAccount = account, EntraAccountDomain = domain, StoppedBefore = stopped });
        var facts = new UnattendedRunFacts { EntraAccount = account, EntraAccountDomain = domain, StoppedBefore = stopped };
        UnattendedLoginTrace.Current?.Note($"Entra asked about: {BrowserAuthenticationText.EntraAccountText(facts)}; stopped {BrowserAuthenticationText.StoppedText(facts)}");
        return (account, stopped);
    }

    /// <summary>Where Entra names the account a screen is about: the account line above the heading, the identity banner, a tile.</summary>
    private const string AccountShown = "#displayName, #userDisplayName, .identity, [data-bind*='displayName'], [data-bind*='unsafe_displayName'], #tilesHolder [role='button'], .tile [data-test-id]";

    /// <summary>2026-12-14: the identifiers on the Entra page go into the run's facts as fields (request id, correlation id, timestamp, error code).</summary>
    private static void RecordDetails(string fullText)
    {
        var details = ParseDetails(fullText);
        if (details == default) return;
        UnattendedRunRecorder.Current?.Update(f => f with
        {
            EntraErrorCode = details.ErrorCode ?? f.EntraErrorCode, EntraRequestId = details.RequestId ?? f.EntraRequestId,
            EntraCorrelationId = details.CorrelationId ?? f.EntraCorrelationId, EntraTimestamp = details.Timestamp ?? f.EntraTimestamp,
        });
    }

    /// <summary>
    /// 2026-12-14: «Request Id», «Correlation Id», «Timestamp» and the error code from the Entra error page or its «More details» section, as fields.
    /// Values are kept only when they look like what Entra shows (a GUID for the ids; a date for the timestamp), so page prose never ends up here.
    /// </summary>
    internal static (string? ErrorCode, string? RequestId, string? CorrelationId, string? Timestamp) ParseDetails(string text)
    {
        string? code = null, request = null, correlation = null, timestamp = null;
        foreach (var (label, value) in DetailPairs(text))
        {
            switch (label.ToLowerInvariant())
            {
                case "error code" when code is null && Regex.Match(value, @"\A(?:AADSTS)?(\d{5,6})\b") is { Success: true } c: code = c.Groups[1].Value; break;
                case "request id" when request is null && Guid.TryParse(FirstToken(value), out _): request = FirstToken(value); break;
                case "correlation id" when correlation is null && Guid.TryParse(FirstToken(value), out _): correlation = FirstToken(value); break;
                case "timestamp" when timestamp is null && Regex.Match(value, @"\A\d{4}-\d{2}-\d{2}[T ][\d:.]+Z?") is { Success: true } t: timestamp = t.Value; break;
            }
        }
        if (code is null && Regex.Match(text, @"\bAADSTS(\d{5,6})\b") is { Success: true } aadsts) code = aadsts.Groups[1].Value;
        return (code, request, correlation, timestamp);
    }

    private static string FirstToken(string value) => value.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

    /// <summary>Visible and on screen: Entra keeps an off-screen password input (class moveOffScreen) on the username screen.</summary>
    private static async Task<bool> OnScreenAsync(IPage page, string selector)
    {
        try
        {
            var locator = page.Locator(selector).First;
            if (!await locator.IsVisibleAsync()) return false;
            return await locator.EvaluateAsync<bool>("""
                e => { const r = e.getBoundingClientRect(); const s = getComputedStyle(e);
                       return r.width > 1 && r.height > 1 && r.right > 0 && r.bottom > 0 && r.left < innerWidth && r.top < innerHeight
                              && !e.classList.contains('moveOffScreen') && e.getAttribute('aria-hidden') !== 'true' && s.visibility !== 'hidden' && !e.disabled; }
                """);
        }
        catch (PlaywrightException) { return false; }
    }

    private static async Task ClickPrimaryAsync(IPage page, string field)
    {
        if (await UnattendedLoginRunner.VisibleAsync(page, PrimaryButton)) await page.Locator(PrimaryButton).First.ClickAsync(new LocatorClickOptions { Timeout = 5_000, NoWaitAfter = true });
        else await page.Locator(field).First.PressAsync("Enter", new LocatorPressOptions { Timeout = 5_000, NoWaitAfter = true });
    }

    private static async Task<string?> DisplayedAccountAsync(IPage page)
    {
        try
        {
            var name = page.Locator("#displayName, #userDisplayName, [data-bind*='unsafe_displayName']").First;
            return await name.CountAsync() > 0 && await name.IsVisibleAsync() ? (await name.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 1_000 })).Trim() : null;
        }
        catch (Exception ex) when (ex is PlaywrightException or TimeoutException) { return null; }
    }

    private static async Task<ILocator?> SignInButtonAsync(IPage page)
    {
        try
        {
            var candidates = page.Locator("button, a, [role='button'], input[type='submit'], input[type='button']");
            var count = Math.Min(await candidates.CountAsync(), 40);
            for (var i = 0; i < count; i++)
            {
                var c = candidates.Nth(i);
                if (!await c.IsVisibleAsync()) continue;
                var text = (await c.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 500 })).Trim();
                if (text.Length == 0) text = await c.GetAttributeAsync("value") ?? "";
                if (SignInPrompt.IsMatch(text)) return c;
            }
        }
        catch (Exception ex) when (ex is PlaywrightException or TimeoutException) { }
        return null;
    }

    /// <summary>
    /// Whether the page shows the login name, plus the usernames of MSAL account entries in web storage (objects with <c>username</c> and
    /// <c>homeAccountId</c>/<c>localAccountId</c> — account metadata, never token entries). Values are compared here and never logged.
    /// </summary>
    private static async Task<(bool InPage, List<string> Accounts)> IdentityEvidenceAsync(IPage page, string loginName, string? marker)
    {
        try
        {
            var json = await page.EvaluateAsync<string>("""
                ([login, marker]) => {
                  const l = login.toLowerCase();
                  const scope = marker ? Array.from(document.querySelectorAll(marker)).map(e => e.innerText || '').join(' ') : '';
                  const text = ((document.body?.innerText ?? '') + ' ' + scope).toLowerCase();
                  const accounts = [];
                  for (const store of [window.localStorage, window.sessionStorage]) {
                    try {
                      for (let i = 0; i < store.length; i++) {
                        const v = store.getItem(store.key(i));
                        if (!v || v.length > 20000 || v[0] !== '{') continue;
                        try {
                          const o = JSON.parse(v);
                          if (o && typeof o.username === 'string' && (o.homeAccountId || o.localAccountId) && !o.secret) accounts.push(o.username);
                          // MSAL's ID token entry: only its preferred_username/upn claim leaves the page, never the token.
                          else if (o && String(o.credentialType || '').toLowerCase() === 'idtoken' && typeof o.secret === 'string') {
                            const part = o.secret.split('.')[1];
                            if (part) {
                              const c = JSON.parse(decodeURIComponent(Array.from(atob(part.replace(/-/g, '+').replace(/_/g, '/')), ch => '%' + ch.charCodeAt(0).toString(16).padStart(2, '0')).join('')));
                              const name = c.preferred_username || c.upn;
                              if (typeof name === 'string' && name) accounts.push(name);
                            }
                          }
                        } catch {}
                      }
                    } catch {}
                  }
                  return JSON.stringify({ inPage: text.includes(l), accounts });
                }
                """, new object?[] { loginName, string.IsNullOrWhiteSpace(marker) ? null : marker });
            using var doc = JsonDocument.Parse(json);
            return (doc.RootElement.GetProperty("inPage").GetBoolean(), [.. doc.RootElement.GetProperty("accounts").EnumerateArray().Select(a => a.GetString() ?? "").Where(a => a.Length > 0)]);
        }
        catch (Exception ex) when (ex is PlaywrightException or JsonException) { return (false, []); }
    }

    /// <summary>Any element of a selector list visible (a locator's First is the first in document order, which may be a hidden one).</summary>
    /// <summary>The visible heading of the current screen, for the failure message: at most 120 characters, e-mail addresses masked. Never a field value.</summary>
    /// <summary>The page's whole text, hidden parts included (Entra keeps «More details» collapsed); never the input fields' values.</summary>
    private static async Task<string> FullTextAsync(IPage page)
    {
        try { return await page.EvaluateAsync<string>(@"() => (document.body?.textContent ?? '').replace(/\s+/g, ' ').slice(0, 20000)") ?? ""; }
        catch (PlaywrightException) { return ""; }
    }

    private static readonly string[] DetailLabels = ["Error Code", "Request Id", "Correlation Id", "Timestamp", "App name", "App id", "Device platform", "Device state"];

    /// <summary>
    /// 2026-12-10 (user: «what is blocking it … easy to understand .. so that i can send to IT»): the identifiers Entra shows under «More details»
    /// on a blocked sign-in — what an Entra administrator looks up in the sign-in logs. The IP address and device identifier are left out.
    /// «Error Code: 53003 · Request Id: … · Correlation Id: … · Timestamp: …»; empty when the screen has none.
    /// </summary>
    internal static string EntraDetails(string text)
    {
        var parts = new List<string>();
        foreach (var (label, value) in DetailPairs(text))
        {
            if (parts.Any(p => p.StartsWith(label + ":", StringComparison.OrdinalIgnoreCase))) continue;
            parts.Add($"{label}: {value}");
        }
        if (!parts.Any(p => p.StartsWith("Error Code", StringComparison.OrdinalIgnoreCase))
            && System.Text.RegularExpressions.Regex.Match(text, @"\bAADSTS(\d{5,6})\b") is { Success: true } code)
            parts.Insert(0, $"Error Code: {code.Groups[1].Value}");
        return string.Join(" · ", parts);
    }

    /// <summary>«Label: value» pairs of the Entra details section, in page order (values of 1–120 characters).</summary>
    private static IEnumerable<(string Label, string Value)> DetailPairs(string text)
    {
        var labels = string.Join("|", DetailLabels.Select(System.Text.RegularExpressions.Regex.Escape));
        var stop = "IP address|Device identifier|Device platform|Device state|Error Code|Request Id|Correlation Id|Timestamp|App name|App id|Sign out|Flag sign-in errors|Copy|Troubleshooting details|Advanced diagnostics|$";
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text ?? "", $@"\b({labels})\s*:\s*(.+?)\s*(?=(?:{stop}))",
                     System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
        {
            var value = m.Groups[2].Value.Trim();
            if (value.Length is 0 or > 120) continue;
            yield return (m.Groups[1].Value, value);
        }
    }

    /// <summary>2026-12-11: for the local trace only (never shown in the UI): <see cref="EntraDetails"/> plus the IP address, device and
    /// browser Entra shows, which tell IT whether the sign-in came from intern sone.</summary>
    internal static string TraceDetails(string text)
    {
        var details = EntraDetails(text);
        foreach (var label in new[] { "IP address", "Device platform", "Device state", "Browser" })
            if (System.Text.RegularExpressions.Regex.Match(text, $@"\b{label}\s*:\s*([^\r\n]{{1,80}}?)\s*(?=IP address|Device|Error Code|Request Id|Correlation Id|Timestamp|App |Browser|\r|\n|$)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m && !details.Contains(label + ":", StringComparison.OrdinalIgnoreCase))
                details += $" · {label}: {m.Groups[1].Value.Trim()}";
        return details.Length == 0 ? "(none on screen)" : details.TrimStart(' ', '·');
    }

    private static async Task<string?> ScreenNameAsync(IPage page, string? testIdentity)
    {
        try
        {
            var all = page.Locator(Heading);
            var count = Math.Min(await all.CountAsync(), 10);
            for (var i = 0; i < count; i++)
            {
                var item = all.Nth(i);
                if (!await item.IsVisibleAsync()) continue;
                var text = (await item.InnerTextAsync(new LocatorInnerTextOptions { Timeout = 1_000 })).Trim();
                if (text.Length == 0) continue;
                // 2026-12-14: the test identity is shown as itself; any other address only as «a different account (@domain)».
                text = BrowserAuthenticationText.MaskAccounts(text, testIdentity);
                text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
                return text.Length > 120 ? text[..120] + "…" : text;
            }
        }
        catch (Exception e) when (e is PlaywrightException or TimeoutException) { }
        return null;
    }

    private static async Task<bool> AnyVisibleAsync(IPage page, string selector)
    {
        try
        {
            var all = page.Locator(selector);
            var count = Math.Min(await all.CountAsync(), 10);
            for (var i = 0; i < count; i++) if (await all.Nth(i).IsVisibleAsync()) return true;
        }
        catch (PlaywrightException) { }
        return false;
    }

    private static async Task<bool> WaitVisibleAsync(IPage page, string selector, int timeoutMs, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            if (await UnattendedLoginRunner.VisibleAsync(page, selector)) return true;
            await Task.Delay(200, ct);
        }
        return false;
    }
}
