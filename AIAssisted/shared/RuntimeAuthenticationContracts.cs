using System.Text.Json.Serialization;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.RuntimeAuthentication;

/// <summary>
/// The authentication a person selects for one runtime operation. Auto is a deterministic selection made before the run from what the
/// operation supports and whether the environment requires sign-in — never a retry with another mode after a failure.
/// </summary>
/// 2026-12-14 (common sign-in engine): ServiceCredential = the API area's OAuth2 client credentials or API key (Target Environments ›
/// Authentication › API credentials), offered only by operations that send API calls. Appended, so saved choices keep their meaning.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuntimeAuthenticationMode { Auto, Attended, Unattended, None, ServiceCredential }

/// <summary>
/// State of the selected mode for one environment. NotRequired: no sign-in is needed (None). Configured: the mode is set up but no
/// authenticated context exists yet (attended: you sign in when the run starts; unattended: not validated with the current configuration).
/// Authenticated: a current context exists (attended proxy credential observed; unattended login validated — each run still signs in
/// fresh). Expired / Failed: a context existed or was attempted and is no longer usable. Unsupported: the operation cannot use the mode.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuntimeAuthenticationState { NotRequired, NotConfigured, Configured, Authenticated, Expired, Failed, Unsupported }

/// <summary>How an operation can use one mode.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuntimeAuthenticationSupport { Supported, Unsupported, NotApplicable }

/// <summary>Where an attended context comes from, so the state is read from the right existing service.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AttendedAuthenticationSource
{
    /// <summary>No attended mode.</summary>
    None,
    /// <summary>The Local HTTPS proxy's memory-only credential observed from the tester's own browser (authenticated API execution).</summary>
    LocalHttpsProxy,
    /// <summary>The tester signs in in a browser BirkNext opens or observes when the run starts (authenticated session page, companion).</summary>
    InteractiveBrowser,
}

/// <summary>
/// 2026-12-14 (common sign-in engine): what an operation needs from the sign-in engine. The modes it supports are DERIVED from this — what the
/// engine can deliver for that kind of credential (<see cref="RuntimeSignInCapabilities"/>) — never written per tool.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RuntimeCredentialKind
{
    /// <summary>A bearer or header on API calls sent by the backend (AQR, Contract Testing, Execution runs, Gateway Review, k6).</summary>
    ApiCredential,
    /// <summary>A signed-in browser session BirkNext drives (Frontend Quality Review).</summary>
    BrowserSession,
    /// <summary>The tester's own browser with the BirkNext companion (UI Test Automation).</summary>
    CompanionBrowser,
    /// <summary>Observes a person using the application (Endpoint / Browser Discovery).</summary>
    ObservesPerson,
    /// <summary>Integrations with their own service credentials (Integration Quality Review).</summary>
    OwnServiceCredentials,
}

/// <summary>
/// 2026-12-14 (user: «Build common engine»): the sign-in engine's statement of what it can deliver, per credential kind and mode. Every tool's
/// Attended / Unattended / Service credential support and every «not supported» text comes from here (and the live state per environment from
/// the backend resolver) — no page or catalog entry writes its own rule. The backend engine is tested against this table.
/// </summary>
public static class RuntimeSignInCapabilities
{
    public const string ObservesPersonReason = "Discovery observes a person using the application: there is nothing to observe without one, so it needs a person.";
    public const string OwnServiceCredentialsReason = "Integrations authenticate with their own service credentials; a browser sign-in or test identity does not apply.";
    public const string CompanionUnattendedReason = "Not implemented yet: companion flows run in your own signed-in browser; running them as the unattended test identity is not built.";
    public const string BrowserServiceCredentialReason = "A browser session signs in as a person; an API credential has no browser session.";

    public static RuntimeAuthenticationSupport Support(RuntimeCredentialKind kind, RuntimeAuthenticationMode mode) => (kind, mode) switch
    {
        (_, RuntimeAuthenticationMode.Auto) => RuntimeAuthenticationSupport.Supported,
        (RuntimeCredentialKind.OwnServiceCredentials, _) => RuntimeAuthenticationSupport.NotApplicable,
        (RuntimeCredentialKind.ApiCredential, _) => RuntimeAuthenticationSupport.Supported,
        (RuntimeCredentialKind.BrowserSession, RuntimeAuthenticationMode.ServiceCredential) => RuntimeAuthenticationSupport.NotApplicable,
        (RuntimeCredentialKind.BrowserSession, _) => RuntimeAuthenticationSupport.Supported,
        (RuntimeCredentialKind.CompanionBrowser, RuntimeAuthenticationMode.Unattended) => RuntimeAuthenticationSupport.Unsupported,
        (RuntimeCredentialKind.CompanionBrowser, RuntimeAuthenticationMode.ServiceCredential) => RuntimeAuthenticationSupport.NotApplicable,
        (RuntimeCredentialKind.CompanionBrowser, _) => RuntimeAuthenticationSupport.Supported,
        (RuntimeCredentialKind.ObservesPerson, RuntimeAuthenticationMode.Attended or RuntimeAuthenticationMode.None) => RuntimeAuthenticationSupport.Supported,
        (RuntimeCredentialKind.ObservesPerson, _) => RuntimeAuthenticationSupport.NotApplicable,
        _ => RuntimeAuthenticationSupport.Unsupported,
    };

    /// <summary>Why a mode is not supported or not applicable (null when it is supported).</summary>
    public static string? Limitation(RuntimeCredentialKind kind, RuntimeAuthenticationMode mode) => Support(kind, mode) == RuntimeAuthenticationSupport.Supported ? null : kind switch
    {
        RuntimeCredentialKind.OwnServiceCredentials => OwnServiceCredentialsReason,
        RuntimeCredentialKind.ObservesPerson => ObservesPersonReason,
        RuntimeCredentialKind.CompanionBrowser when mode == RuntimeAuthenticationMode.Unattended => CompanionUnattendedReason,
        _ => BrowserServiceCredentialReason,
    };

    /// <summary>Whether the operation offers the Service credential choice at all (only operations that send API calls).</summary>
    public static bool OffersServiceCredential(RuntimeCredentialKind kind) => kind == RuntimeCredentialKind.ApiCredential;

    /// <summary>What the engine uses for a mode, in one line (tooltips and the user guide).</summary>
    public static string Source(RuntimeCredentialKind kind, RuntimeAuthenticationMode mode) => (kind, mode) switch
    {
        (RuntimeCredentialKind.ApiCredential, RuntimeAuthenticationMode.Attended) => "Your own sign-in, captured by the Local HTTPS proxy from the dedicated browser (memory only).",
        (RuntimeCredentialKind.ApiCredential, RuntimeAuthenticationMode.Unattended) => "The validated unattended sign-in: the token the application sends to each API, as the test identity (memory only).",
        (RuntimeCredentialKind.ApiCredential, RuntimeAuthenticationMode.ServiceCredential) => "The API area's client credentials or API key (Target Environments › Authentication › API credentials).",
        (RuntimeCredentialKind.BrowserSession or RuntimeCredentialKind.CompanionBrowser, RuntimeAuthenticationMode.Attended) => "You sign in in the browser when the run starts.",
        (RuntimeCredentialKind.BrowserSession, RuntimeAuthenticationMode.Unattended) => "The unattended login signs in fresh as the test identity in an isolated browser.",
        (RuntimeCredentialKind.ObservesPerson, RuntimeAuthenticationMode.Attended) => "You use the application; BirkNext observes.",
        (_, RuntimeAuthenticationMode.None) => "No sign-in: only public pages and APIs are assessed.",
        _ => Limitation(kind, mode) ?? "",
    };
}

/// <summary>
/// One runtime operation: what it needs from the sign-in engine (<see cref="Credential"/>), where its attended context comes from and whether it can
/// run without sign-in. 2026-12-14: the supported modes and their limitation texts are derived (<see cref="RuntimeSignInCapabilities"/>), not written here.
/// </summary>
public sealed record RuntimeAuthenticationOperation(
    string Key,
    string Module,
    string Operation,
    RuntimeCredentialKind Credential,
    AttendedAuthenticationSource AttendedSource,
    bool Anonymous)
{
    public RuntimeAuthenticationSupport Attended => RuntimeSignInCapabilities.Support(Credential, RuntimeAuthenticationMode.Attended);
    public RuntimeAuthenticationSupport Unattended => RuntimeSignInCapabilities.Support(Credential, RuntimeAuthenticationMode.Unattended);
    public RuntimeAuthenticationSupport ServiceCredential => RuntimeSignInCapabilities.OffersServiceCredential(Credential)
        ? RuntimeSignInCapabilities.Support(Credential, RuntimeAuthenticationMode.ServiceCredential) : RuntimeAuthenticationSupport.NotApplicable;
    /// <summary>The operation authenticates with its own service credentials (no browser sign-in at all).</summary>
    public bool ServiceAuthentication => Credential == RuntimeCredentialKind.OwnServiceCredentials;
    public string? UnattendedLimitation => RuntimeSignInCapabilities.Limitation(Credential, RuntimeAuthenticationMode.Unattended);
    public string? ServiceDescription => ServiceAuthentication ? "per-integration service credentials (Azure, Service Bus, Event Hub, Altinn clients)" : null;
}

/// <summary>The catalog of runtime operations and the authentication each supports. One place, read by every module and the readiness report.</summary>
public static class RuntimeAuthenticationCatalog
{
    public const string FrontendRuntime = "frontend-quality.runtime";
    public const string FrontendAccessibility = "frontend-quality.accessibility";
    public const string ApiAuthenticatedChecks = "api-quality.authenticated-checks";
    public const string CriticalE2EBrowser = "critical-e2e.browser";
    // "critical-e2e.api" was retired on 2026-12-04: UI Test Automation is browser-only.
    public const string EndpointDiscovery = "endpoint-discovery.capture";
    public const string BrowserDiscovery = "browser-discovery.capture";
    public const string PerformanceK6 = "performance.k6";
    public const string IntegrationRuntime = "integration-quality.runtime";

    // 2026-12-14 (common sign-in engine): each operation says what it needs; what it supports follows from RuntimeSignInCapabilities.
    public static readonly IReadOnlyList<RuntimeAuthenticationOperation> All =
    [
        new(FrontendRuntime, "Frontend Quality Review", "Browser Runtime and Accessibility engines", RuntimeCredentialKind.BrowserSession, AttendedAuthenticationSource.InteractiveBrowser, true),
        new(FrontendAccessibility, "Frontend Quality Review", "Accessibility scan", RuntimeCredentialKind.BrowserSession, AttendedAuthenticationSource.InteractiveBrowser, true),
        new(ApiAuthenticatedChecks, "API Quality Review", "Authenticated API checks", RuntimeCredentialKind.ApiCredential, AttendedAuthenticationSource.LocalHttpsProxy, true),
        new(CriticalE2EBrowser, "UI Test Automation", "Companion browser flow", RuntimeCredentialKind.CompanionBrowser, AttendedAuthenticationSource.InteractiveBrowser, true),
        new(EndpointDiscovery, "Endpoint Discovery", "Proxy capture", RuntimeCredentialKind.ObservesPerson, AttendedAuthenticationSource.LocalHttpsProxy, true),
        new(BrowserDiscovery, "Browser Discovery", "Companion capture", RuntimeCredentialKind.ObservesPerson, AttendedAuthenticationSource.InteractiveBrowser, true),
        new(PerformanceK6, "Performance Test Review", "k6 load test", RuntimeCredentialKind.ApiCredential, AttendedAuthenticationSource.LocalHttpsProxy, true),
        new(IntegrationRuntime, "Integration Quality Review", "Runtime evidence and tests", RuntimeCredentialKind.OwnServiceCredentials, AttendedAuthenticationSource.None, false),
    ];

    public static RuntimeAuthenticationOperation? Find(string key) => All.FirstOrDefault(o => string.Equals(o.Key, key, StringComparison.Ordinal));
}

/// <summary>What the existing services report for one environment, per mode. Never a token, cookie or password.</summary>
public sealed record RuntimeAuthenticationFacts
{
    /// <summary>Effective "sign-in required" of the environment (Target Environments → Authentication); null when not determined.</summary>
    public bool? SignInRequired { get; init; }
    public RuntimeAuthenticationState Attended { get; init; } = RuntimeAuthenticationState.NotConfigured;
    public string AttendedReason { get; init; } = "";
    public string? AttendedIdentity { get; init; }
    public DateTimeOffset? AttendedExpiresAt { get; init; }
    public RuntimeAuthenticationState Unattended { get; init; } = RuntimeAuthenticationState.NotConfigured;
    public string UnattendedReason { get; init; } = "";
    public string? UnattendedIdentity { get; init; }
    /// <summary>2026-12-14 (common sign-in engine): the environment's API credentials (Target Environments › Authentication › API credentials).</summary>
    public RuntimeAuthenticationState Service { get; init; } = RuntimeAuthenticationState.NotConfigured;
    public string ServiceReason { get; init; } = "No API credential is configured for this environment. Add one in Target Environments › Authentication › API credentials.";
    /// <summary>2026-12-14: a short status naming why unattended login cannot sign in («Blocked by Entra: MFA registration»), shown instead of a
    /// generic «Failed»; null = the state label.</summary>
    public string? UnattendedLabel { get; init; }
}

public sealed record RuntimeAuthenticationRequest
{
    public string OperationKey { get; init; } = "";
    public RuntimeAuthenticationMode Mode { get; init; }
    public string EnvironmentId { get; init; } = "";
    /// <summary>Normalized Frontend URL + profile fingerprint of the environment, so a context of another environment is never used.</summary>
    public string? ContextFingerprint { get; init; }
    public string? FrontendUrl { get; init; }
    public bool? SignInRequired { get; init; }
    /// <summary>The environment's saved authenticated testing method (Target Environments → Authentication).</summary>
    public AuthenticatedTestingMethod TestingMethod { get; init; } = AuthenticatedTestingMethod.ManagedEdgeCdp;
}

public sealed record RuntimeAuthenticationResolveRequest(List<RuntimeAuthenticationRequest> Requests);

/// <summary>The resolved authentication for one operation in one environment. Nothing here is a secret or an execution authorization.</summary>
public sealed record RuntimeAuthenticationResolution
{
    public string OperationKey { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    public RuntimeAuthenticationMode Requested { get; init; }
    /// <summary>The mode the run uses. Auto resolves to exactly one mode; the run never switches to another.</summary>
    public RuntimeAuthenticationMode Effective { get; init; }
    public RuntimeAuthenticationState State { get; init; }
    public string Reason { get; init; } = "";
    /// <summary>Why Auto chose <see cref="Effective"/>; null when a mode was selected explicitly.</summary>
    public string? AutoReason { get; init; }
    /// <summary>Who the run acts as: "your browser session", the automation identity alias, or null for None.</summary>
    public string? Identity { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public IReadOnlyList<RuntimeAuthenticationModeOption> Options { get; init; } = [];
    /// <summary>2026-12-14: the effective mode's state in words when it names a cause («Blocked by Entra: MFA registration»); null = the state label.</summary>
    public string? StateText { get; init; }
    /// <summary>The run may start with this resolution. Expired/Failed/NotConfigured/Unsupported block a mode that needs authentication.</summary>
    public bool CanStart => State is RuntimeAuthenticationState.NotRequired or RuntimeAuthenticationState.Configured or RuntimeAuthenticationState.Authenticated
        && !(Effective == RuntimeAuthenticationMode.Unattended && State != RuntimeAuthenticationState.Authenticated);
}

/// <summary>One selectable mode as the selector shows it.</summary>
public sealed record RuntimeAuthenticationModeOption(RuntimeAuthenticationMode Mode, RuntimeAuthenticationSupport Support, RuntimeAuthenticationState State, string Detail)
{
    /// <summary>2026-12-14: the state in words when a generic label would hide the cause (unattended login blocked by Entra); null = the state label.</summary>
    public string? Label { get; init; }
}

/// <summary>
/// The one resolution policy. Pure: facts in, resolution out. Rules: an unsupported mode is never used; Auto picks a verified attended session
/// when there is one and the operation supports it (2026-12-04); otherwise None when the
/// environment does not require sign-in, otherwise Attended when supported, otherwise Unattended when supported — fixed before the run,
/// never chosen by trying modes; a failure of the effective mode is reported, never replaced by another mode or identity.
/// </summary>
public static class RuntimeAuthenticationPolicy
{
    public static RuntimeAuthenticationResolution Resolve(RuntimeAuthenticationOperation operation, RuntimeAuthenticationMode requested, string environmentId, RuntimeAuthenticationFacts facts)
    {
        var options = Options(operation, facts);
        string? autoReason = null;
        var effective = requested;
        if (requested == RuntimeAuthenticationMode.Auto)
            // A verified signed-in session is used when there is one: an environment that does not require sign-in can still have pages
            // and APIs that behave differently for a signed-in user, and the tester signed in for a reason.
            (effective, autoReason) = facts.Attended == RuntimeAuthenticationState.Authenticated && operation.Attended == RuntimeAuthenticationSupport.Supported
                ? (RuntimeAuthenticationMode.Attended, "A verified signed-in session exists, so the default is Attended.")
                // 2026-12-07 (user: Auto chose None and blocked a run whose APIs all need sign-in, «use Attended as default or … System Settings»):
                // the environment's own sign-in setup (Target Environments → Authentication) decides before «the frontend needs no sign-in» does —
                // an open frontend often calls APIs that require a signed-in user.
                : facts.Attended == RuntimeAuthenticationState.Configured && operation.Attended == RuntimeAuthenticationSupport.Supported
                ? (RuntimeAuthenticationMode.Attended, "Sign-in is set up for this environment (System Settings → Target Environments → Authentication), so the default is Attended.")
                : facts.SignInRequired == false && operation.Anonymous
                ? (RuntimeAuthenticationMode.None, "No sign-in is set up for this environment, and it does not require one.")
                : operation.Attended == RuntimeAuthenticationSupport.Supported
                    ? (RuntimeAuthenticationMode.Attended, "Attended is this operation's interactive mode.")
                    : operation.Unattended == RuntimeAuthenticationSupport.Supported
                        ? (RuntimeAuthenticationMode.Unattended, "This operation supports only unattended login.")
                        : (RuntimeAuthenticationMode.None, operation.ServiceAuthentication ? "Service authentication applies; no browser login." : "No browser authentication mode is supported.");

        var option = options.First(o => o.Mode == effective);
        var state = option.State;
        var reason = option.Detail;
        if (effective == RuntimeAuthenticationMode.None && facts.SignInRequired == true && operation.Anonymous)
            reason = "Runs without authentication: pages and APIs that need sign-in are reported as not assessed, not as passed.";
        return new RuntimeAuthenticationResolution
        {
            OperationKey = operation.Key, EnvironmentId = environmentId, Requested = requested, Effective = effective, State = state, Reason = reason,
            AutoReason = autoReason, Options = options, StateText = option.Label,
            Identity = effective switch
            {
                RuntimeAuthenticationMode.Attended => facts.AttendedIdentity ?? "Your browser session",
                RuntimeAuthenticationMode.Unattended => facts.UnattendedIdentity,
                RuntimeAuthenticationMode.ServiceCredential => "the API credential of each API area",
                _ => null,
            },
            ExpiresAt = effective == RuntimeAuthenticationMode.Attended ? facts.AttendedExpiresAt : null,
        };
    }

    public static IReadOnlyList<RuntimeAuthenticationModeOption> Options(RuntimeAuthenticationOperation operation, RuntimeAuthenticationFacts facts) =>
    [
        new(RuntimeAuthenticationMode.Auto, RuntimeAuthenticationSupport.Supported, RuntimeAuthenticationState.Configured, "Chosen before the run; never switches mode after a failure."),
        Option(RuntimeAuthenticationMode.Attended, operation.Attended, facts.Attended, facts.AttendedReason, RuntimeSignInCapabilities.Limitation(operation.Credential, RuntimeAuthenticationMode.Attended)),
        Option(RuntimeAuthenticationMode.Unattended, operation.Unattended, facts.Unattended, facts.UnattendedReason, operation.UnattendedLimitation) is var unattended
            && unattended.Support == RuntimeAuthenticationSupport.Supported ? unattended with { Label = facts.UnattendedLabel } : unattended,
        .. (RuntimeSignInCapabilities.OffersServiceCredential(operation.Credential)
            ? new[] { Option(RuntimeAuthenticationMode.ServiceCredential, operation.ServiceCredential, facts.Service, facts.ServiceReason, null) }
            : []),
        operation.Anonymous
            ? new(RuntimeAuthenticationMode.None, RuntimeAuthenticationSupport.Supported, RuntimeAuthenticationState.NotRequired, "No sign-in. Only public pages and APIs are assessed.")
            : new(RuntimeAuthenticationMode.None, RuntimeAuthenticationSupport.NotApplicable, RuntimeAuthenticationState.NotRequired,
                operation.ServiceDescription is { } s ? $"No browser login. Uses {s}." : "No browser login."),
    ];

    private static RuntimeAuthenticationModeOption Option(RuntimeAuthenticationMode mode, RuntimeAuthenticationSupport support, RuntimeAuthenticationState state, string reason, string? limitation) =>
        support == RuntimeAuthenticationSupport.Supported
            ? new(mode, support, state, reason)
            : new(mode, support, RuntimeAuthenticationState.Unsupported, limitation ?? "Not supported by this operation.");

    public static string StateLabel(RuntimeAuthenticationState state) => state switch
    {
        RuntimeAuthenticationState.NotRequired => "No sign-in",
        RuntimeAuthenticationState.NotConfigured => "Not configured",
        RuntimeAuthenticationState.Configured => "Configured",
        RuntimeAuthenticationState.Authenticated => "Authenticated",
        RuntimeAuthenticationState.Expired => "Expired",
        RuntimeAuthenticationState.Failed => "Failed",
        _ => "Unsupported",
    };

    public static string ModeLabel(RuntimeAuthenticationMode mode) => mode switch
    {
        RuntimeAuthenticationMode.Attended => "Attended",
        RuntimeAuthenticationMode.Unattended => "Unattended",
        RuntimeAuthenticationMode.ServiceCredential => "Service credential",
        RuntimeAuthenticationMode.None => "None",
        _ => "Auto",
    };
}

/// <summary>2026-12-14 (Sign-in per API, Unattended): get a token for every API of the environment, as the validated unattended login. No secret.</summary>
public sealed record UnattendedApiSignInRequest(string EnvironmentId, string? EnvironmentType, string TargetUrl);

/// <summary>One API's unattended sign-in: signed in as the test identity, blocked with the engine's reason, or no sign-in needed. Never a token.</summary>
public sealed record UnattendedApiSignInResult(string Name, string Path, bool SignedIn, bool NoSignInNeeded, string? Identity, string? Reason);

/// <summary>2026-12-14: an API the application is known to call, offered as an API Quality Review target when nothing was discovered or
/// configured. <see cref="Origin"/> names where BirkNext knows it from; hosts come only from the Target Environment (never invented).</summary>
public sealed record KnownApiTarget(string Name, string Url, string Origin);
