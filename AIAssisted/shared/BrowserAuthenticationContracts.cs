using System.Text.Json.Serialization;

namespace BirkNext.BrowserAuthentication;

// ── Browser authentication modes ───────────────────────────────────────────────────────────────────────────────────────
// BirkNext supports two browser authentication modes side by side; they are never one setting with two values.
//   Attended   — the existing flows (dedicated Edge session, Managed Edge, local HTTPS proxy). A person signs in and completes MFA.
//                Unchanged and still the default for every consumer.
//   Unattended — NEW: an isolated automated browser signs in with a dedicated automation test identity that does not require MFA
//                according to its test configuration. MFA is never automated: an MFA or interactive challenge stops the login.
// Browser login is one authentication hop only. It never satisfies Altinn → MU, BirkNext → Altinn API credentials or any
// service-to-service, Service Bus or Event Hub authentication. The name is deliberately "unattended browser login", distinct from
// the Altinn ID-porten "unattended client" (a token flow without a browser).

/// <summary>Browser authentication a consumer explicitly requests. <see cref="AttendedBrowser"/> is the default and is never replaced.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BrowserAuthenticationMode { AttendedBrowser, UnattendedBrowser }

/// <summary>
/// How the unattended login signs in. <see cref="Generic"/> fills a login form on the configured page. <see cref="MicrosoftEntraId"/> opens the
/// application, follows its redirect to Microsoft Entra ID (login.microsoftonline.com), handles the username, account-picker, password and
/// stay-signed-in screens, returns to the application and verifies the signed-in identity and a protected resource.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedLoginProvider { Generic, MicrosoftEntraId }

/// <summary>Result of one verification step of a validation. Steps after the first failure are <see cref="NotReached"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedLoginStepStatus { Passed, Failed, RequiresInteraction, NotReached, NotApplicable }

/// <summary>One verification step (application connectivity, Entra ID redirect, login form, credential submission, authentication completion,
/// test-user identity, protected resource). The detail never contains a credential, token or cookie.</summary>
public sealed record UnattendedLoginStep(string Key, string Label, UnattendedLoginStepStatus Status, string Detail);

/// <summary>What the card shows: Configured (saved, not validated), Connected (validated end to end with the current configuration), Failed,
/// Requires interaction (MFA/conditional access), Disabled, Not configured.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedConnectionStatus { NotConfigured, Configured, Connected, Failed, RequiresInteraction, Disabled }

/// <summary>State of the unattended browser login capability (Target Environments → Authentication → Unattended authentication card).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedLoginState { NotConfigured, Disabled, NotVerified, Ready, ValidationFailed }

/// <summary>Outcome of one unattended login attempt. Each failure keeps its own meaning; none is collapsed into "Blocked".</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedLoginOutcome
{
    Succeeded,
    NotConfigured,
    Disabled,
    IdentityMissing,
    CredentialMissing,
    LoginTargetMissing,
    SuccessDetectionMissing,
    LoginPageNotRecognized,
    AuthenticationRejected,
    InteractiveChallengeDetected,
    ConditionalAccessChallenge,
    SuccessNotConfirmed,
    Timeout,
    TargetUnavailable,
    BrowserUnavailable,
    /// <summary>The application did not redirect to Microsoft Entra ID in a fresh browser context: nothing was authenticated.</summary>
    EntraRedirectNotDetected,
    /// <summary>The login reached a screen BirkNext does not automate (passkey/security key, certificate, federation to another provider…).</summary>
    UnsupportedAuthenticationFlow,
    /// <summary>A different account than the configured test identity is signed in or offered.</summary>
    IdentityMismatch,
    /// <summary>The application was reached, but the configured test identity could not be confirmed in it.</summary>
    IdentityNotVerified,
    /// <summary>The protected application resource was not accessible after sign-in.</summary>
    ProtectedResourceDenied,
    /// <summary>2026-12-14: Microsoft Entra ID asks the test account to register security information first (proof-up, «Trenger mer informasjon»,
    /// «More information required»). Older results stored this as <see cref="InteractiveChallengeDetected"/>.</summary>
    MfaRegistrationRequired,
    /// <summary>2026-12-14: Microsoft Entra ID asks for an authenticator approval or a code (an MFA prompt).</summary>
    MfaPromptRequired,
    /// <summary>2026-12-14 (AVD intern sone: «Trenger mer informasjon» before any credential was typed): Entra stopped before BirkNext entered the
    /// test account, or showed a different account — the browser may have been signed in with the Windows account (single sign-on).</summary>
    EntraUsedOtherSignIn,
    /// <summary>2026-12-14 (Windows SSO in the AVD): back on the application, the account Entra signed in (the ID token's preferred_username/upn
    /// or the application's MSAL account) is not the test identity. The session is never used.</summary>
    EntraSignedInOtherAccount,
}

/// <summary>2026-12-14: which account the blocking Entra screen named, compared with the configured test identity (case-insensitive).
/// Any other address is never kept: only that it was another account, and its domain.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedEntraAccount
{
    TestIdentity,
    OtherAccount,
    NotShown,
}

/// <summary>2026-12-14: where the sign-in stopped: before BirkNext typed the test account's username, before it submitted the password, or after.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedStoppedBefore
{
    Username,
    Password,
    AfterPassword,
}

/// <summary>
/// 2026-12-14 (user: «one cause, one headline»): why an unattended login stopped at the identity provider, classified once from the stored outcome
/// (and, for older results stored as <see cref="UnattendedLoginOutcome.InteractiveChallengeDetected"/>, its message). The headline, the step text,
/// the Alert, the Authentication card, the header pill and the tool pages all read this one value, so they never contradict each other.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedBlockCause
{
    None,
    /// <summary>Entra wants the test account to register security information (MFA setup) before it may sign in.</summary>
    MfaRegistrationRequired,
    /// <summary>Entra asks for an authenticator approval or a code.</summary>
    MfaPromptRequired,
    /// <summary>Conditional Access: «You cannot access this right now» — device or location not allowed.</summary>
    ConditionalAccessBlocked,
    /// <summary>An older result that only says «MFA or an interactive step» (the screen was not told apart then).</summary>
    InteractiveStep,
    /// <summary>2026-12-14: Entra stopped before the test account was used (or named another account): another sign-in (Windows SSO) may have been used.</summary>
    OtherSignIn,
}

/// <summary>
/// 2026-12-14 (user: «we need to know HOW BirkNext signed in»): the facts of one unattended login run, recorded as structured fields (never parsed
/// from the trace text) — which browser engine started and why another did not, whether the window was hidden, the profile, the user agent, when it
/// ran, and the identifiers the Microsoft Entra ID error page showed. No credential, cookie or token is ever part of it.
/// </summary>
public sealed record UnattendedRunFacts
{
    /// <summary>The engine that ran: <see cref="UnattendedLoginBrowser.Edge"/>, <see cref="UnattendedLoginBrowser.Chromium"/> or
    /// <see cref="UnattendedLoginBrowser.Chrome"/>; null when no browser started.</summary>
    public UnattendedLoginBrowser? Browser { get; init; }
    public string? BrowserVersion { get; init; }
    /// <summary>Microsoft Edge was configured but skipped: the company policy RemoteDebuggingAllowed = 0 forbids automating it on this PC.</summary>
    public bool EdgeBlockedByPolicy { get; init; }
    /// <summary>True: the window was hidden (headless). False: «Validate with a visible window».</summary>
    public bool Hidden { get; init; } = true;
    /// <summary>Always true today: a new, empty browser context — no profile, cookies or storage, not signed in to Windows or a work account.</summary>
    public bool FreshProfile { get; init; } = true;
    public string? UserAgent { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    /// <summary>From the Microsoft Entra ID error page or its «More details» section, when it showed them.</summary>
    public string? EntraErrorCode { get; init; }
    public string? EntraRequestId { get; init; }
    public string? EntraCorrelationId { get; init; }
    public string? EntraTimestamp { get; init; }
    /// <summary>2026-12-14 (BirkNext run from a shared folder by several users): who ran it and on which machine, so another person's run in a
    /// shared App_Data is not mistaken for yours.</summary>
    public string? Machine { get; init; }
    public string? User { get; init; }
    /// <summary>2026-12-14: the folder the trace and screenshots were written to; null when none is configured.</summary>
    public string? TraceFolder { get; init; }
    /// <summary>2026-12-14: why the trace or its screenshots could not be saved (a read-only shared folder…); null = saved. The facts above are
    /// kept in the validation result either way.</summary>
    public string? TraceProblem { get; init; }
    /// <summary>2026-12-14: which account the blocking Entra screen named; null = not recorded (an older run, or no blocking screen).</summary>
    public UnattendedEntraAccount? EntraAccount { get; init; }
    /// <summary>2026-12-14: the domain of the other account Entra named («bufdir.no»), never the whole address; null otherwise.</summary>
    public string? EntraAccountDomain { get; init; }
    /// <summary>2026-12-14: where the sign-in stopped; null = not recorded.</summary>
    public UnattendedStoppedBefore? StoppedBefore { get; init; }
    /// <summary>2026-12-14 (screenshots could show another person's address): the screenshots not saved because other accounts could not be hidden
    /// on the page («step-03.png», «last-failure-1.png»); null or empty = none withheld.</summary>
    public IReadOnlyList<string>? WithheldScreenshots { get; init; }
    /// <summary>2026-12-14 (AVD: Edge used the Windows account's single sign-on): true = BirkNext asked Microsoft Entra ID for a fresh sign-in as the
    /// test account (the authorize request carried prompt=login and login_hint); false = no Entra authorize request was seen in this run;
    /// null = not recorded (an older run).</summary>
    public bool? FreshSignInRequested { get; init; }
}

public sealed record UnattendedLoginRequirement(string Key, string Label, bool Met, string Detail);

public sealed record UnattendedLoginValidation(UnattendedLoginOutcome Outcome, string Message, DateTimeOffset ValidatedAt, bool Current, long DurationMs)
{
    public List<UnattendedLoginStep> Steps { get; init; } = [];
    /// <summary>2026-12-14: how BirkNext signed in; null for a validation stored before these facts were recorded.</summary>
    public UnattendedRunFacts? Run { get; init; }
}

public sealed record UnattendedLoginAuditEntry(DateTimeOffset At, string Event);

/// <summary>
/// What the API returns about the unattended login. Never contains the password, the raw login name, cookies or tokens: the
/// credential is described by <see cref="CredentialConfigured"/>, a masked login-name hint and when it was last set.
/// </summary>
public sealed record UnattendedLoginView
{
    public bool Configured { get; init; }
    public bool Enabled { get; init; }
    public UnattendedLoginState State { get; init; }
    public string StateLabel { get; init; } = "";
    public string? IdentityAlias { get; init; }
    public bool CredentialConfigured { get; init; }
    /// <summary>Masked login name ("a•••@e•••.test"), only to recognise which account is set.</summary>
    public string? LoginNameHint { get; init; }
    public DateTimeOffset? CredentialUpdatedAt { get; init; }
    public string CredentialStorage { get; init; } = "";
    public string? LoginUrl { get; init; }
    public string? SuccessUrlContains { get; init; }
    public string? SuccessSelector { get; init; }
    public string? UsernameSelector { get; init; }
    public string? PasswordSelector { get; init; }
    public string? SubmitSelector { get; init; }
    public UnattendedLoginProvider Provider { get; init; }
    /// <summary>Microsoft Entra ID only: the selected test identity (a test account name, shown so Edit keeps the selection). Null for Generic,
    /// whose login name stays masked.</summary>
    public string? TestIdentity { get; init; }
    /// <summary>Microsoft Entra ID only: the application resource that must be accessible after sign-in (defaults to the application URL).</summary>
    public string? ProtectedResourceUrl { get; init; }
    /// <summary>2026-12-11: the browser unattended login runs in, and the one used when it cannot start.</summary>
    public UnattendedLoginBrowser AutomationBrowser { get; init; } = UnattendedLoginBrowsers.DefaultAutomation;
    public UnattendedLoginBrowser FallbackBrowser { get; init; } = UnattendedLoginBrowsers.DefaultFallback;
    public UnattendedConnectionStatus ConnectionStatus { get; init; }
    /// <summary>2026-12-10: when BirkNext seeded this configuration (the shared seed engine, «unattended-login»); null = set up by a person.</summary>
    public DateTimeOffset? SeededAt { get; init; }
    public string ConnectionStatusLabel { get; init; } = "";
    public UnattendedLoginValidation? LastValidation { get; init; }
    public List<UnattendedLoginRequirement> Requirements { get; init; } = [];
    public List<UnattendedLoginAuditEntry> Audit { get; init; } = [];
    /// <summary>2026-12-14: «Validate with a visible window» can run here (a desktop session); otherwise <see cref="VisibleWindowUnavailableReason"/>.</summary>
    public bool VisibleWindowAvailable { get; init; }
    public string? VisibleWindowUnavailableReason { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}

/// <summary>
/// Saves the unattended configuration. <see cref="LoginName"/> and <see cref="Password"/> are write-only: null or empty keeps the stored
/// credential, so editing other fields never needs the secret again. Both are stored only in protected storage.
/// </summary>
public sealed record SaveUnattendedLoginRequest
{
    public string? IdentityAlias { get; init; }
    public string? LoginName { get; init; }
    public string? Password { get; init; }
    public string? LoginUrl { get; init; }
    public string? SuccessUrlContains { get; init; }
    public string? SuccessSelector { get; init; }
    public string? UsernameSelector { get; init; }
    public string? PasswordSelector { get; init; }
    public string? SubmitSelector { get; init; }
    public bool Enabled { get; init; } = true;
    public UnattendedLoginProvider Provider { get; init; }
    public string? ProtectedResourceUrl { get; init; }
    public UnattendedLoginBrowser AutomationBrowser { get; init; } = UnattendedLoginBrowsers.DefaultAutomation;
    public UnattendedLoginBrowser FallbackBrowser { get; init; } = UnattendedLoginBrowsers.DefaultFallback;
}

public sealed record SetUnattendedLoginEnabledRequest(bool Enabled);

/// <summary>2026-12-11 (user: «settings instead of hardcoded: browser (combobox)..edge.. fallback browser chromium.. seed everything possible»):
/// the browser unattended login runs in. <see cref="None"/> is only a fallback choice: no second browser.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnattendedLoginBrowser { Edge, Chromium, Chrome, None }

public static class UnattendedLoginBrowsers
{
    public const UnattendedLoginBrowser DefaultAutomation = UnattendedLoginBrowser.Edge;
    public const UnattendedLoginBrowser DefaultFallback = UnattendedLoginBrowser.Chromium;

    public static string Text(UnattendedLoginBrowser browser) => browser switch
    {
        UnattendedLoginBrowser.Edge => "Microsoft Edge (installed)",
        UnattendedLoginBrowser.Chromium => "Chromium (bundled with BirkNext)",
        UnattendedLoginBrowser.Chrome => "Google Chrome (installed)",
        _ => "None",
    };
}

public sealed record UnattendedLoginValidationResult(UnattendedLoginOutcome Outcome, string Message, string? Recommendation, long DurationMs, UnattendedLoginView View)
{
    public List<UnattendedLoginStep> Steps { get; init; } = [];
    /// <summary>2026-12-14: how BirkNext signed in (browser, window, profile, user agent, Entra ids).</summary>
    public UnattendedRunFacts? Run { get; init; }
    /// <summary>2026-12-14: «Validate with a visible window»: a comparison run. It never changes the saved validation, mode or settings.</summary>
    public bool Comparison { get; init; }
}

/// <summary>
/// Whether automated (unattended) browser execution can authenticate. Browser authentication only: backend/integration authentication,
/// TLS trust and environment safety stay with each consumer and are never resolved here. Never falls back to attended login.
/// </summary>
public sealed record AutomatedBrowserExecutionReadiness(bool Available, string Status, string Reason, UnattendedLoginState Unattended,
    List<UnattendedLoginRequirement> Requirements);

public static class BrowserAuthenticationText
{
    public const string AttendedTitle = "Attended login";
    public const string UnattendedTitle = "Unattended login";
    public const string AttendedPurpose = "Used when a person must complete login or MFA.";
    public const string UnattendedPurpose = "Used for automated browser tests with a dedicated test identity that does not require MFA.";

    /// <summary>The known Microsoft Entra ID test identities offered in the username combo box (a test account, not a secret).</summary>
    public static readonly IReadOnlyList<string> EntraTestIdentities = ["testbruker01@bufdir.no"];
    public const string EntraDefaultApplicationUrl = "https://m2lbqa.bufetat.no";

    public static string Provider(UnattendedLoginProvider provider) => provider switch
    {
        UnattendedLoginProvider.MicrosoftEntraId => "Microsoft Entra ID",
        _ => "Login form",
    };

    public static string Connection(UnattendedConnectionStatus status) => status switch
    {
        UnattendedConnectionStatus.NotConfigured => "Not configured",
        UnattendedConnectionStatus.Configured => "Configured",
        UnattendedConnectionStatus.Connected => "Connected",
        UnattendedConnectionStatus.Failed => "Failed",
        UnattendedConnectionStatus.RequiresInteraction => "Requires interaction",
        UnattendedConnectionStatus.Disabled => "Disabled",
        _ => status.ToString(),
    };

    public static string Step(UnattendedLoginStepStatus status) => status switch
    {
        UnattendedLoginStepStatus.Passed => "Passed",
        UnattendedLoginStepStatus.Failed => "Failed",
        UnattendedLoginStepStatus.RequiresInteraction => "Requires interaction",
        UnattendedLoginStepStatus.NotReached => "Not reached",
        UnattendedLoginStepStatus.NotApplicable => "Not applicable",
        _ => status.ToString(),
    };

    /// <summary>MFA and conditional access need a person; every other failed outcome is a failure.</summary>
    public static bool RequiresInteraction(UnattendedLoginOutcome outcome) =>
        outcome is UnattendedLoginOutcome.InteractiveChallengeDetected or UnattendedLoginOutcome.ConditionalAccessChallenge
            or UnattendedLoginOutcome.MfaRegistrationRequired or UnattendedLoginOutcome.MfaPromptRequired or UnattendedLoginOutcome.EntraUsedOtherSignIn;

    /// <summary>Entra's security-information registration (proof-up) wording, Norwegian and English — the one rule the Entra flow and the
    /// mapping of older stored results share.</summary>
    public static readonly System.Text.RegularExpressions.Regex SecurityInfoRegistrationText = new(
        @"register security information|more information (is )?(required|needed)|needs more information|(trenger|krever) mer informasjon|mer informasjon (er )?påkrevd|mer informasjon kreves|keep your account secure|help us protect your account",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// 2026-12-14: the one classification of why an unattended login stopped at the identity provider. New results carry their own outcome; an older
    /// <see cref="UnattendedLoginOutcome.InteractiveChallengeDetected"/> is registration only when its message says so, otherwise the conservative
    /// «MFA or another interactive step» (never guessed to be a plain MFA prompt).
    /// </summary>
    public static UnattendedBlockCause Cause(UnattendedLoginOutcome outcome, string? message) => outcome switch
    {
        UnattendedLoginOutcome.MfaRegistrationRequired => UnattendedBlockCause.MfaRegistrationRequired,
        UnattendedLoginOutcome.MfaPromptRequired => UnattendedBlockCause.MfaPromptRequired,
        UnattendedLoginOutcome.ConditionalAccessChallenge => UnattendedBlockCause.ConditionalAccessBlocked,
        UnattendedLoginOutcome.EntraUsedOtherSignIn => UnattendedBlockCause.OtherSignIn,
        UnattendedLoginOutcome.InteractiveChallengeDetected when message is { Length: > 0 } && SecurityInfoRegistrationText.IsMatch(message) => UnattendedBlockCause.MfaRegistrationRequired,
        UnattendedLoginOutcome.InteractiveChallengeDetected => UnattendedBlockCause.InteractiveStep,
        _ => UnattendedBlockCause.None,
    };

    /// <summary>The cause of the last validation, when it is the current one (an outdated validation says nothing about now).</summary>
    public static UnattendedBlockCause Cause(UnattendedLoginValidation? validation) =>
        validation is { Current: true } v ? Cause(v.Outcome, v.Message) : UnattendedBlockCause.None;

    /// <summary>The cause in a few words, for a pill or a tag («blocked by Entra: MFA registration»).</summary>
    public static string CauseShort(UnattendedBlockCause cause) => cause switch
    {
        UnattendedBlockCause.MfaRegistrationRequired => "blocked by Entra: MFA registration",
        UnattendedBlockCause.MfaPromptRequired => "blocked by Entra: MFA prompt",
        UnattendedBlockCause.ConditionalAccessBlocked => "blocked by Conditional Access",
        UnattendedBlockCause.InteractiveStep => "blocked by Entra: MFA or interactive step",
        UnattendedBlockCause.OtherSignIn => "blocked: Entra used another sign-in",
        _ => "",
    };

    /// <summary>The cause as one sentence, for tooltips and readiness reasons.</summary>
    public static string CauseSentence(UnattendedBlockCause cause) => cause switch
    {
        UnattendedBlockCause.MfaRegistrationRequired => "Unattended: blocked by Entra: the test account must register MFA (security information, «Trenger mer informasjon») before it may sign in.",
        UnattendedBlockCause.MfaPromptRequired => "Unattended: blocked by Entra: MFA prompt — Entra asks the test account for an authenticator approval or a code.",
        UnattendedBlockCause.ConditionalAccessBlocked => "Unattended: blocked by Conditional Access — Entra does not let the test account sign in from this browser, device or location.",
        UnattendedBlockCause.InteractiveStep => "Unattended: blocked by Entra: MFA or another interactive step a person has to answer.",
        UnattendedBlockCause.OtherSignIn => "Unattended: blocked: Entra used another sign-in — Microsoft Entra ID stopped before BirkNext entered the test account; the browser may have been signed in with the Windows account on this machine.",
        _ => "",
    };

    /// <summary>What a run that needs a sign-in does while unattended login is blocked: attended stays available.</summary>
    public const string RunAttendedFix = "Run attended: switch unattended login off in Target Environments › Authentication and sign in yourself in the dedicated browser.";

    // ── How BirkNext signed in (2026-12-14) ──────────────────────────────────────────────────────────────────────────────────────────────────
    public const string NotRecorded = "not recorded in this run";
    public const string ProfileText = "Separate empty BirkNext profile: not signed in to Windows or a work account";
    /// <summary>2026-12-14: the «Windows sign-in (SSO)» row when BirkNext asked Entra for a fresh sign-in as the test account.</summary>
    public const string SsoIgnoredText = "ignored — BirkNext asks Entra for a fresh sign-in as the test account (prompt=login, login_hint)";
    public const string NoEntraRequestText = "no Microsoft Entra ID sign-in request in this run";

    /// <summary>The «Windows sign-in (SSO)» row: ignored (fresh sign-in requested), no Entra request seen, or not recorded (an older run).</summary>
    public static string SsoText(UnattendedRunFacts? run) => run?.FreshSignInRequested switch
    {
        true => SsoIgnoredText,
        false => NoEntraRequestText,
        _ => NotRecorded,
    };

    public static string BrowserText(UnattendedRunFacts run) => run.Browser switch
    {
        UnattendedLoginBrowser.Edge => "Microsoft Edge",
        UnattendedLoginBrowser.Chromium => run.EdgeBlockedByPolicy ? "Bundled Chromium (Edge not allowed: company policy RemoteDebuggingAllowed = 0)" : "Bundled Chromium",
        UnattendedLoginBrowser.Chrome => run.EdgeBlockedByPolicy ? "Google Chrome (Edge not allowed: company policy RemoteDebuggingAllowed = 0)" : "Google Chrome",
        _ => run.EdgeBlockedByPolicy ? "None started (Edge not allowed: company policy RemoteDebuggingAllowed = 0)" : "None started",
    };

    public static string WindowText(UnattendedRunFacts run) => run.Hidden ? "Hidden" : "Visible";

    /// <summary>The Live log's short form: «browser Chromium (Edge blocked by policy); hidden; empty profile» (+ «; Entra asked about: …; stopped
    /// before the username» when a blocking screen was recorded).</summary>
    public static string LogSummary(UnattendedRunFacts? run) => run is null ? "browser not recorded"
        : $"browser {run.Browser switch { UnattendedLoginBrowser.Edge => "Edge", UnattendedLoginBrowser.Chromium => "Chromium", UnattendedLoginBrowser.Chrome => "Chrome", _ => "none started" }}"
          + (run.EdgeBlockedByPolicy ? " (Edge blocked by policy)" : "") + $"; {(run.Hidden ? "hidden" : "visible")}; {(run.FreshProfile ? "empty profile" : "own profile")}"
          + (run.FreshSignInRequested == true ? "; Windows sign-in (SSO) ignored: fresh sign-in as the test account requested (prompt=login, login_hint)" : "")
          + (run.EntraAccount is null ? "" : $"; Entra asked about: {EntraAccountText(run)}")
          + (run.StoppedBefore is null ? "" : $"; stopped {StoppedText(run)}");

    /// <summary>2026-12-14: «the test account», «a different account than the test account (@domain)» or «no account shown»; the other address
    /// itself is never kept or shown.</summary>
    public static string EntraAccountText(UnattendedRunFacts? run) => run?.EntraAccount switch
    {
        UnattendedEntraAccount.TestIdentity => "the test account",
        UnattendedEntraAccount.OtherAccount => "a different account than the test account" + (run.EntraAccountDomain is { Length: > 0 } d ? $" (@{d})" : ""),
        UnattendedEntraAccount.NotShown => "no account shown on the screen",
        _ => NotRecorded,
    };

    public static string StoppedText(UnattendedRunFacts? run) => run?.StoppedBefore switch
    {
        UnattendedStoppedBefore.Username => "before BirkNext typed the test account's username",
        UnattendedStoppedBefore.Password => "after the username, before the password was submitted",
        UnattendedStoppedBefore.AfterPassword => "after the password was submitted",
        _ => NotRecorded,
    };

    /// <summary>2026-12-14: the e-mail addresses in a screen text, case-insensitively compared with the test identity: the test identity stays as
    /// itself, any other address becomes «a different account (@domain)». Used for every text from an Entra screen that is shown or written.</summary>
    /// <remarks>2026-12-14 (screenshots): the browser masks the page before every screenshot with the same rule — it is given
    /// <see cref="EmailPatternText"/>, <see cref="OtherAccountFormat"/> and the trimmed test identity, and compares as <see cref="SameAddress"/>
    /// does, so the C# text and the screenshot cannot say different things.</remarks>
    public static string MaskAccounts(string text, string? testIdentity) =>
        EmailPattern.Replace(text ?? "", m => IsTestIdentity(m.Value, testIdentity) ? m.Value : OtherAccountText(m.Value[(m.Value.LastIndexOf('@') + 1)..]));

    /// <summary>The e-mail-like text BirkNext hides; plain enough to mean the same in .NET and JavaScript regular expressions.</summary>
    public const string EmailPatternText = @"[A-Za-z0-9._%+'-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}";

    public static readonly System.Text.RegularExpressions.Regex EmailPattern = new(EmailPatternText, System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>2026-12-14: «Last run» says this under the screenshots: every screenshot is masked by <see cref="MaskAccounts"/>'s rule first.</summary>
    public const string ScreenshotsNote = "Other accounts are hidden in screenshots.";

    /// <summary>2026-12-14: why a screenshot was not saved — the page (or one of its frames) could not be masked, so it is withheld (fail closed).</summary>
    public const string ScreenshotWithheldReason = "could not hide other accounts";

    /// <summary>The trace line of a withheld screenshot: «screenshot withheld: could not hide other accounts».</summary>
    public const string ScreenshotWithheldNote = "screenshot withheld: " + ScreenshotWithheldReason;

    /// <summary>How another account is shown: «a different account (@domain)»; <c>{domain}</c> is replaced by the address's domain.</summary>
    public const string OtherAccountFormat = "a different account (@{domain})";

    public static string OtherAccountText(string domain) => OtherAccountFormat.Replace("{domain}", domain, StringComparison.Ordinal);

    /// <summary>The address is the test identity (trimmed): equal apart from the case of the letters a–z (the same in the browser's masking).</summary>
    public static bool IsTestIdentity(string address, string? testIdentity) => testIdentity is { Length: > 0 } && SameAddress(address, testIdentity.Trim());

    /// <summary>Equal apart from the case of the ASCII letters a–z; any other character must match exactly.</summary>
    public static bool SameAddress(string a, string b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
            if (AsciiUpper(a[i]) != AsciiUpper(b[i])) return false;
        return true;
        static char AsciiUpper(char c) => c is >= 'a' and <= 'z' ? (char)(c - 32) : c;
    }

    /// <summary>2026-12-14: which account the screen named: the test identity when any shown address is it, another account (its domain only) when
    /// only other addresses are shown, otherwise not shown. A display name without an address is not compared (not shown).</summary>
    public static (UnattendedEntraAccount Account, string? Domain) ClassifyAccount(IEnumerable<string?> shown, string? testIdentity)
    {
        var addresses = shown.Where(t => t is { Length: > 0 }).SelectMany(t => EmailPattern.Matches(t!).Select(m => m.Value)).ToList();
        if (addresses.Any(a => IsTestIdentity(a, testIdentity)))
            return (UnattendedEntraAccount.TestIdentity, null);
        return addresses.FirstOrDefault() is { } other ? (UnattendedEntraAccount.OtherAccount, other[(other.LastIndexOf('@') + 1)..].ToLowerInvariant()) : (UnattendedEntraAccount.NotShown, null);
    }

    /// <summary>2026-12-14: the cause-specific outcome (registration, MFA prompt, Conditional Access) is kept only when the test account was used —
    /// Entra named it, or BirkNext had typed its username — and Entra did not name another account; otherwise «Entra used another sign-in».</summary>
    public static bool TestAccountReached(UnattendedEntraAccount account, UnattendedStoppedBefore stopped) =>
        account != UnattendedEntraAccount.OtherAccount && (account == UnattendedEntraAccount.TestIdentity || stopped != UnattendedStoppedBefore.Username);

    /// <summary>The Live log's trace part: «trace folder C:\…\unattended-login-diagnostics», or «trace not saved: reason (folder: …)».</summary>
    public static string TraceLogText(UnattendedRunFacts? run) => run switch
    {
        { TraceProblem: { } problem } => $"trace not saved: {problem}{(run.TraceFolder is { } folder ? $" (folder: {folder})" : "")}",
        { TraceFolder: { } folder } => $"trace folder {folder}",
        _ => "trace not saved (no folder configured)",
    };

    /// <summary>«Run by ajaan on BUF-PC1»; null when not recorded.</summary>
    public static string? RunBy(UnattendedRunFacts? run) => run is { Machine: { } machine }
        ? $"{(run.User is { Length: > 0 } user ? $"{user} on " : "")}{machine}" : null;

    public static string State(UnattendedLoginState state) => state switch
    {
        UnattendedLoginState.NotConfigured => "Not configured",
        UnattendedLoginState.Disabled => "Configured · Disabled",
        UnattendedLoginState.NotVerified => "Not verified",
        UnattendedLoginState.Ready => "Ready",
        UnattendedLoginState.ValidationFailed => "Validation failed",
        _ => state.ToString(),
    };

    public static string Outcome(UnattendedLoginOutcome outcome) => outcome switch
    {
        UnattendedLoginOutcome.Succeeded => "Ready",
        UnattendedLoginOutcome.NotConfigured => "Not configured",
        UnattendedLoginOutcome.Disabled => "Disabled",
        UnattendedLoginOutcome.IdentityMissing => "Identity missing",
        UnattendedLoginOutcome.CredentialMissing => "Credential missing",
        UnattendedLoginOutcome.LoginTargetMissing => "Login target missing",
        UnattendedLoginOutcome.SuccessDetectionMissing => "Success detection missing",
        UnattendedLoginOutcome.LoginPageNotRecognized => "Login page not recognized",
        UnattendedLoginOutcome.AuthenticationRejected => "Authentication rejected",
        UnattendedLoginOutcome.InteractiveChallengeDetected => "MFA or interactive challenge detected",
        UnattendedLoginOutcome.ConditionalAccessChallenge => "Interactive/conditional access challenge detected",
        UnattendedLoginOutcome.SuccessNotConfirmed => "Success marker not found",
        UnattendedLoginOutcome.Timeout => "Login timed out",
        UnattendedLoginOutcome.TargetUnavailable => "Login target unavailable",
        UnattendedLoginOutcome.BrowserUnavailable => "Browser engine unavailable",
        UnattendedLoginOutcome.EntraRedirectNotDetected => "Entra ID redirect not detected",
        UnattendedLoginOutcome.UnsupportedAuthenticationFlow => "Unsupported authentication flow",
        UnattendedLoginOutcome.IdentityMismatch => "Different account signed in",
        UnattendedLoginOutcome.IdentityNotVerified => "Test identity not verified",
        UnattendedLoginOutcome.ProtectedResourceDenied => "Protected resource not accessible",
        UnattendedLoginOutcome.MfaRegistrationRequired => "Blocked by Entra: test account must register MFA",
        UnattendedLoginOutcome.MfaPromptRequired => "Blocked by Entra: MFA prompt",
        UnattendedLoginOutcome.EntraUsedOtherSignIn => "Entra stopped before the test account was used",
        UnattendedLoginOutcome.EntraSignedInOtherAccount => "Entra signed in a different account",
        _ => outcome.ToString(),
    };

    /// <summary>2026-12-10 (user: «I want that human readable message should be shown when Validate unattended login is pressed»): a validation
    /// result in plain words — what happened, why, and what can be done — plus Entra's error code in words when the screen showed one. The
    /// technical message stays available separately.</summary>
    /// <param name="Context">2026-12-14: why Entra may treat BirkNext's sign-in differently from the tester's own Edge (managed device), when it
    /// applies; null otherwise.</param>
    public sealed record PlainExplanation(string Headline, string What, string? Code, string? Next, string? Context = null);

    /// <summary>The real options when Entra blocks the test account: exclude it from the policy, allow automating Edge (only when Edge was the one
    /// not allowed, or not known), or run attended. Never a bypass.</summary>
    private static string BlockedOptions(UnattendedRunFacts? run, string policy) =>
        $"Ask whoever manages Microsoft Entra ID to exclude the test account from that {policy} for this application" +
        (run is null || run.EdgeBlockedByPolicy ? "; or have automating Microsoft Edge allowed on this PC (the Edge policy RemoteDebuggingAllowed), so BirkNext signs in with Edge" : "") +
        "; or run attended for now (sign in yourself in the dedicated browser).";

    /// <summary>
    /// 2026-12-14 (user: the same account signs in by hand in Edge on the same PC): Entra decides per sign-in, and BirkNext's sign-in does not carry
    /// the managed-device proof the tester's own Edge does. Said with «may», never «is»: only the sign-in log tells.
    /// </summary>
    public static string? ManagedDeviceContext(UnattendedBlockCause cause, UnattendedRunFacts? run)
    {
        if (cause is not (UnattendedBlockCause.MfaRegistrationRequired or UnattendedBlockCause.ConditionalAccessBlocked)) return null;
        // Every unattended run uses a fresh, empty context; an older result without facts did too.
        var fresh = run?.FreshProfile ?? true;
        var otherEngine = run is { Browser: not UnattendedLoginBrowser.Edge and not null };
        if (!fresh && !otherEngine && run is { Hidden: false }) return null;
        var engine = otherEngine
            ? $" in {(run!.Browser == UnattendedLoginBrowser.Chrome ? "Google Chrome" : "bundled Chromium")}{(run.EdgeBlockedByPolicy ? ", because the company policy RemoteDebuggingAllowed = 0 does not allow automating Edge on this PC" : "")}"
            : "";
        var lookup = run?.EntraRequestId is { Length: > 0 } ? "for the request id below" : "for the time of this sign-in";
        return "Entra decides per sign-in. Your own Edge proves to Entra that this is a managed company device; BirkNext's sign-in uses a separate empty profile" +
               engine + ", so Entra cannot see that and may demand MFA (or its registration) even though the same account signs in without it in your Edge. " +
               $"Whoever manages Microsoft Entra ID can confirm this in Sign-in logs › Device info and Conditional Access {lookup}.";
    }

    public static PlainExplanation Explain(UnattendedLoginOutcome outcome, string? message) => Explain(outcome, message, null);

    public static PlainExplanation Explain(UnattendedLoginOutcome outcome, string? message, UnattendedRunFacts? run)
    {
        var code = EntraCode(message) ?? (run?.EntraErrorCode is { Length: > 0 } c ? EntraCode($"AADSTS{c}") : null);
        var cause = Cause(outcome, message);
        var context = ManagedDeviceContext(cause, run);
        return cause switch
        {
            UnattendedBlockCause.ConditionalAccessBlocked => new("Blocked by Conditional Access: Microsoft Entra ID does not let this account sign in from an automated browser",
                "The username and password were accepted. Then a security rule in Microsoft Entra ID (conditional access) stopped the sign-in. " +
                "Such a rule usually only lets people sign in from company-managed PCs, and the browser BirkNext uses for unattended login is not one. " +
                "This cannot be fixed in BirkNext.", code,
                // 2026-12-10 (user: «Maybe add one more line. Try in bufdir intern zone»): a location rule is met from Bufdir's internal network;
                // a device rule (53000–53002) is not, so the line is left out then.
                (DeviceRule(message) ? "" : "Try again from Bufdir's internal network (intern sone): if the rule is about where you sign in from, it may pass there. ") +
                BlockedOptions(run, "Conditional Access policy"), context),
            UnattendedBlockCause.MfaRegistrationRequired => new("Blocked by Entra: the test account must register MFA first",
                "The username and password were accepted. Then Microsoft Entra ID showed «Trenger mer informasjon» (More information required): it asks the test " +
                "account to register security information (MFA setup) before it may sign in. BirkNext never skips or answers that screen.", code,
                BlockedOptions(run, "Conditional Access or MFA registration policy"), context),
            UnattendedBlockCause.MfaPromptRequired => new("Microsoft Entra ID asks for MFA",
                "The username and password were accepted, but Microsoft Entra ID then asked for a second step (an authenticator approval or a code) " +
                "that a person has to answer.", code,
                "Run attended for now (sign in yourself in the dedicated browser). For unattended runs, ask whoever manages Microsoft Entra ID to exclude the test account from MFA for this application."),
            UnattendedBlockCause.OtherSignIn => new("Entra stopped before the test account was used",
                OtherSignInText(run?.EntraAccount == UnattendedEntraAccount.OtherAccount || (message?.Contains("showed a different account", StringComparison.Ordinal) ?? false),
                    run?.FreshSignInRequested == true), code,
                "Check which account the Entra screen names (the screenshots in «Last run» below); " +
                $"ask whoever manages Microsoft Entra ID which user {(run?.FreshSignInRequested == true ? "and which policy " : "")}the sign-in log shows {(run?.EntraRequestId is { Length: > 0 } ? "for the request id below" : "for the time of this sign-in")}; " +
                "or run attended for now (sign in yourself in the dedicated browser)."),
            UnattendedBlockCause.InteractiveStep => new("Microsoft Entra ID asks for MFA or another interactive step",
                "The username and password were accepted, but Microsoft Entra ID then asked for a second step (an authenticator app, a code or similar) " +
                "that a person has to answer.", code,
                "Run attended for now. For unattended runs, the test account must not require MFA for this application. Validate again to see exactly which step it is."),
            _ => ExplainOther(outcome, message, code),
        };
    }

    /// <summary>2026-12-14: the plain words when Entra stopped before the test account was used. «may», never «is»: it is not proven.</summary>
    /// <param name="freshSignInRequested">2026-12-14: BirkNext asked Entra for a fresh sign-in as the test account (prompt=login, login_hint), which
    /// ignores the Windows sign-in; then this stop is rare, and Entra still choosing another account points to a policy in Microsoft Entra ID.</param>
    public static string OtherSignInText(bool otherAccountShown, bool freshSignInRequested = false) => freshSignInRequested
        ? $"Microsoft Entra ID stopped before BirkNext entered the test account{(otherAccountShown ? " and showed a different account" : "")}. " +
          "BirkNext had sent the fresh-sign-in request (prompt=login, login_hint = the test account), which normally makes Entra ignore the Windows sign-in on this machine (single sign-on), " +
          "and Entra still chose another account. This is rare and points to a policy in Microsoft Entra ID, for whoever manages it."
        : $"Microsoft Entra ID stopped before BirkNext entered the test account{(otherAccountShown ? " and showed a different account" : "")}. " +
          "The browser may have been signed in automatically with the Windows account on this machine (single sign-on), so Entra asked about that account, not the test account. " +
          "Your own InPrivate window does not do this, which is why the manual sign-in works.";

    private static PlainExplanation ExplainOther(UnattendedLoginOutcome outcome, string? message, string? code) =>
        outcome switch
        {
            UnattendedLoginOutcome.Succeeded => new("Unattended login works", "BirkNext signed in with the test account by itself, without a person.", null, null),
            UnattendedLoginOutcome.UnsupportedAuthenticationFlow => new("Microsoft Entra ID asks for a sign-in BirkNext cannot do",
                "The sign-in went to a step that needs a passkey, a certificate or another provider, not a username and password.", code,
                "Run attended, or have password sign-in allowed for the test account."),
            UnattendedLoginOutcome.AuthenticationRejected => new("The password was not accepted",
                "Microsoft Entra ID or the login page said the username or password is wrong. BirkNext tried once only, so the account is not locked.", code,
                "Check the test account and its password (Edit), then validate again."),
            UnattendedLoginOutcome.Timeout => new("The sign-in took too long", "The login page did not finish within the time limit.", code, "Try again; if it repeats, check that the application is up."),
            UnattendedLoginOutcome.TargetUnavailable => new("The application could not be reached", "BirkNext could not open the application's address.", code, "Check the address and your network or VPN, then validate again."),
            UnattendedLoginOutcome.BrowserUnavailable => new("The automation browser could not start", "BirkNext's built-in browser did not start on this PC.", code, "Restart BirkNext and try again."),
            UnattendedLoginOutcome.EntraSignedInOtherAccount => new("Entra signed in a different account",
                "Back in the application, the account Microsoft Entra ID signed in is not the test account. BirkNext did not use that session or its tokens.", code,
                Recommendation(outcome)),
            _ => new(Outcome(outcome), message ?? Outcome(outcome), code, Recommendation(outcome)),
        };

    /// <summary>Entra said the device is the problem (not managed, not domain-joined, app not approved for it): another network does not help.</summary>
    public static bool DeviceRule(string? message) =>
        message is { Length: > 0 } && System.Text.RegularExpressions.Regex.IsMatch(message, @"(?:Error Code\s*:\s*|AADSTS)5300[012]\b");

    /// <summary>Entra's AADSTS / error code from a validation message, with its meaning when it is a well-known one.</summary>
    public static string? EntraCode(string? message)
    {
        if (string.IsNullOrEmpty(message)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(message, @"(?:Error Code\s*:\s*|AADSTS)(\d{5,6})");
        if (!m.Success) return null;
        var meaning = m.Groups[1].Value switch
        {
            "53000" => "the device is not managed or compliant",
            "53001" => "the device is not joined to the company domain",
            "53002" => "the application is not approved for this device",
            "53003" => "access is blocked by a conditional access rule",
            "53004" => "the account must register for MFA first",
            "50076" or "50079" => "MFA is required",
            "50158" => "an extra security check is required",
            "530032" => "blocked by a security policy",
            "50126" => "wrong username or password",
            "50053" => "the account is locked",
            "50057" => "the account is disabled",
            _ => null,
        };
        return $"Entra error {m.Groups[1].Value}{(meaning is null ? "" : $": {meaning}")}";
    }

    /// <summary>What to do next. MFA and conditional access recommend attended login; nothing ever switches mode automatically.</summary>
    public static string? Recommendation(UnattendedLoginOutcome outcome) => outcome switch
    {
        UnattendedLoginOutcome.InteractiveChallengeDetected or UnattendedLoginOutcome.ConditionalAccessChallenge or UnattendedLoginOutcome.MfaPromptRequired =>
            "This identity needs interactive authentication. Use attended login for it, or configure an automation identity that does not require MFA.",
        UnattendedLoginOutcome.EntraUsedOtherSignIn =>
            "Microsoft Entra ID stopped before the test account was used. Check which account its screen names, and run attended for now.",
        UnattendedLoginOutcome.MfaRegistrationRequired =>
            "Microsoft Entra ID wants the test account to register MFA first. Use attended login for now, or have the test account excluded from that policy for this application.",
        UnattendedLoginOutcome.AuthenticationRejected => "Check the login name and password. BirkNext does not retry rejected credentials, so the account is not locked by repeated attempts.",
        UnattendedLoginOutcome.SuccessNotConfirmed => "Check the success detection: the URL after login or the authenticated page marker did not appear.",
        UnattendedLoginOutcome.LoginPageNotRecognized => "Check the login URL, or set the username/password field selectors under Advanced.",
        UnattendedLoginOutcome.Timeout => "The login did not finish in time. Check that the login target responds, then validate again.",
        UnattendedLoginOutcome.TargetUnavailable => "The login target could not be reached. Check the URL, network and TLS trust.",
        UnattendedLoginOutcome.BrowserUnavailable => "The automation browser could not start. Check Frontend Testing Capabilities for the browser engine.",
        UnattendedLoginOutcome.CredentialMissing => "Enter the login name and password of the automation identity.",
        UnattendedLoginOutcome.IdentityMissing => "Enter the automation identity name.",
        UnattendedLoginOutcome.LoginTargetMissing => "Enter the login URL.",
        UnattendedLoginOutcome.SuccessDetectionMissing => "Enter the URL text expected after login or an authenticated page marker.",
        UnattendedLoginOutcome.EntraRedirectNotDetected => "Check the application URL: opened in a fresh browser it must redirect to Microsoft Entra ID sign-in. An existing session is never accepted as proof.",
        UnattendedLoginOutcome.UnsupportedAuthenticationFlow => "This sign-in needs a method BirkNext does not automate (passkey, security key, certificate or another identity provider). Use attended login.",
        UnattendedLoginOutcome.IdentityMismatch => "Another account than the configured test identity was offered or signed in. Check the test identity.",
        UnattendedLoginOutcome.EntraSignedInOtherAccount => "Validate again. If it repeats, ask whoever manages Microsoft Entra ID which user the sign-in log shows for this application, or run attended for now.",
        UnattendedLoginOutcome.IdentityNotVerified => "Sign-in finished, but the application did not show the configured test identity. Set an authenticated page marker that shows the signed-in user.",
        UnattendedLoginOutcome.ProtectedResourceDenied => "Check the protected resource URL and that the test identity has access to it.",
        _ => null,
    };
}
