using System.Net.Http.Headers;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.PerformanceTests;
using BirkNext.ApiReview;
using BirkNext.BrowserAuthentication;
using BirkNext.ExecutionEvidence;
using BirkNext.LocalHttpsProxy;
using BirkNext.RuntimeAuthentication;

namespace BirkNext.Api.Services.SignIn;

/// <summary>
/// 2026-12-14 (user: «Build common engine»): the source of unattended per-API bearer tokens the engine uses. Implemented by
/// <see cref="BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider"/> (the validated unattended login, a fresh isolated browser,
/// tokens in memory only); tests use a stand-in so no test ever reaches Microsoft Entra ID or QA.
/// </summary>
public interface IUnattendedApiTokens
{
    BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Applicability For(string targetUrl);
    Task<(string? Token, string? Problem)> GetAsync(string targetUrl, Uri api, CancellationToken ct);
    bool? SignedInAs(Guid objectId);
    void Forget();
    /// <summary>The account the unattended sign-in is for (null = not set up or the generic login form).</summary>
    string? TestIdentity();
}

/// <summary>Why the engine cannot give a credential. One reason each, so every tool says the same specific thing — never a generic «not available».</summary>
public enum ApiSignInBlock
{
    None,
    /// <summary>This BirkNext instance has no source for the mode (a host without the proxy or the unattended login).</summary>
    NotAvailable,
    ProductionBlocked,
    InsecureTransport,
    UnattendedNotConfigured,
    UnattendedNotValidated,
    BlockedByEntra,
    /// <summary>The unattended sign-in is set up for another application than the run's.</summary>
    OtherApplication,
    /// <summary>The unattended sign-in worked, but the application gave no token for this API.</summary>
    NoTokenForApi,
    /// <summary>A token was issued for another account than the test identity: discarded, never used.</summary>
    WrongAccount,
    AttendedNoSession,
    AttendedOutOfScope,
    AttendedExpired,
    NoServiceCredential,
    ServiceCredentialUnusable,
    /// <summary>Auto (or nothing) reached the engine: the caller resolves the mode first; the engine never chooses one.</summary>
    ModeNotChosen,
}

/// <summary>One credential question: which environment and application, which mode. The API is given per call.</summary>
public sealed record ApiSignInRequest
{
    public string EnvironmentId { get; init; } = "";
    public string? EnvironmentType { get; init; }
    public bool IsProduction { get; init; }
    /// <summary>The application (frontend) the sign-in is for. Unattended tokens are only for the application the unattended login is set up for.</summary>
    public string? TargetUrl { get; init; }
    public RuntimeAuthenticationMode Mode { get; init; }
    /// <summary>The Target Environment's proxy identity (attended only).</summary>
    public string? ProfileId { get; init; }
    public string? ContextFingerprint { get; init; }
    /// <summary>A person's own sign-in on purpose: the API area's service credential is not used (AQR «Pålogging for kallet: Egen»).</summary>
    public bool OwnSignIn { get; init; }
}

/// <summary>Readiness of one mode for one API: usable now, or the specific reason. <see cref="Provenance"/> names the credential configuration, never its value.</summary>
public sealed record ApiSignInCheck(bool Ready, ApiSignInBlock Block, string Reason, string Label, string Provenance, string? Identity = null);

/// <summary>A credential applied to one request: the header names set (for redaction) and the instance used, or the specific reason nothing was set.</summary>
public sealed record ApiSignInApplied(IReadOnlyList<string> Headers, string? Problem, ApiSignInBlock Block, string Label, string? Provenance = null, string? Identity = null)
{
    public bool Applied => Problem is null;
}

/// <summary>
/// 2026-12-14 (user: «Build common engine»): THE sign-in engine of BirkNext. Every tool that sends an authenticated call to an application's API
/// asks it, with the mode the tester chose — Attended (the tester's own session, captured by the Local HTTPS proxy), Unattended (the validated
/// unattended login's per-API bearer, as the test identity), Service credential (OAuth2 client credentials or an API key per API area) or None —
/// and gets the credential with its provenance, or one specific reason it cannot. Rules for every tool:
/// <list type="bullet">
/// <item>The selected mode is honoured: nothing falls back to another mode or identity.</item>
/// <item>Production is never signed in to (the existing <see cref="IApiEnvironmentSafetyPolicy"/> decides what is production-like).</item>
/// <item>Credentials go over HTTPS only (plain HTTP only to a loopback target of a Local environment for service credentials).</item>
/// <item>An unattended token for another account than the test identity is discarded, never sent.</item>
/// <item>Values stay in backend memory: callers get header names and references, never a token.</item>
/// </list>
/// Browser sessions (Frontend Quality Review) come from the same two sources: the unattended browser login and the attended interactive browser;
/// their state is read by <see cref="RuntimeAuthenticationResolver"/>, which lives here too. Services outside Services/SignIn never build an
/// Authorization header, read a credential store or call the unattended token source themselves (RuntimeSignInEngineGuardTests).
/// </summary>
public sealed class RuntimeSignInEngine(ExecutionCredentialResolver credentials, ApiServiceCredentialStore? service = null, TransientAuthenticatedApiContextStore? attended = null,
    IUnattendedApiTokens? unattended = null, IApiEnvironmentSafetyPolicy? safety = null)
{
    // ── Readiness ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Whether <paramref name="request"/>'s mode can sign in to <paramref name="api"/> now. Never fetches a token and never starts a browser.</summary>
    public ApiSignInCheck Check(ApiSignInRequest request, Uri api)
    {
        if (request.Mode == RuntimeAuthenticationMode.None) return new(true, ApiSignInBlock.None, "No sign-in: only what the API answers without one is assessed.", ModeLabel(request.Mode), "none");
        if (request.Mode == RuntimeAuthenticationMode.Auto)
            return new(false, ApiSignInBlock.ModeNotChosen, "Choose a sign-in mode: Attended, Unattended, Service credential or None.", ModeLabel(request.Mode), "none");
        if (ProductionProblem(request, api) is { } production) return new(false, ApiSignInBlock.ProductionBlocked, production, ModeLabel(request.Mode), "none");
        var kind = Kind(request, api);
        var run = Run(request, kind);
        var label = ExecutionCredentialResolver.Label(kind);
        switch (request.Mode)
        {
            case RuntimeAuthenticationMode.Unattended:
            {
                if (unattended is null) return new(false, ApiSignInBlock.NotAvailable, "Unattended sign-in is not available in this BirkNext instance.", label, "none");
                if (api.Scheme != Uri.UriSchemeHttps) return new(false, ApiSignInBlock.InsecureTransport, "The unattended sign-in is sent only over HTTPS.", label, $"unattended-login:{request.EnvironmentId}");
                var applies = unattended.For(request.TargetUrl ?? "");
                var reference = applies.Identity is { } who ? $"unattended-login:{request.EnvironmentId}:{who}" : $"unattended-login:{request.EnvironmentId}";
                return applies.Applies ? new(true, ApiSignInBlock.None, $"Unattended: signs in as {applies.Identity} and uses the token the application sends to {AreaOf(api)}.", label, reference, applies.Identity)
                    : new(false, applies.Block == ApiSignInBlock.None ? ApiSignInBlock.UnattendedNotValidated : applies.Block, applies.Reason, label, reference);
            }
            case RuntimeAuthenticationMode.Attended:
            {
                var prepared = credentials.Prepare(run, api);
                if (prepared.Problem is null)
                {
                    var who = attended is not null && request.ContextFingerprint is { Length: > 0 } fp ? attended.Describe(request.EnvironmentId, fp)?.Identity : null;
                    return new(true, ApiSignInBlock.None, "Attended: your own sign-in, captured by the Local HTTPS proxy (memory only).", label, prepared.Reference, who);
                }
                if (attended is null) return new(false, ApiSignInBlock.NotAvailable, prepared.Problem, label, prepared.Reference);
                var block = prepared.Problem.Contains("approved", StringComparison.Ordinal) ? ApiSignInBlock.AttendedOutOfScope : ApiSignInBlock.AttendedNoSession;
                return new(false, block, block == ApiSignInBlock.AttendedNoSession ? AttendedNoSessionReason(request, api) : prepared.Problem, label, prepared.Reference);
            }
            default:
            {
                if (service is null) return new(false, ApiSignInBlock.NotAvailable, "API credentials are not available in this BirkNext instance.", label, "none");
                if (service.For(request.EnvironmentId, api.AbsoluteUri) is null)
                    return new(false, ApiSignInBlock.NoServiceCredential,
                        $"No API credential for {AreaOf(api)}: add one in Target Environments › Authentication › API credentials (client credentials or an API key).", label, $"api-credential:{request.EnvironmentId}:none");
                var prepared = credentials.Prepare(run, api);
                return prepared.Problem is null ? new(true, ApiSignInBlock.None, $"Service credential: {label}.", label, prepared.Reference)
                    : new(false, prepared.Problem.Contains("HTTPS", StringComparison.Ordinal) ? ApiSignInBlock.InsecureTransport : ApiSignInBlock.ServiceCredentialUnusable, prepared.Problem, label, prepared.Reference);
            }
        }
    }

    /// <summary>
    /// Whether the mode can sign in for this environment at all (before any API is known): the status pill, Target Environments › Authentication
    /// and every tool's choice read the same answer. Never fetches a token.
    /// </summary>
    /// <summary>The environment is production (or looks like it): nothing is signed in to and no target is offered.</summary>
    public bool IsProductionLike(ApiSignInRequest request) =>
        !Uri.TryCreate(request.TargetUrl, UriKind.Absolute, out var app) || ProductionProblem(request, app) is not null;

    public ApiSignInCheck CheckMode(ApiSignInRequest request)
    {
        var label = ModeLabel(request.Mode);
        if (request.Mode == RuntimeAuthenticationMode.None) return new(true, ApiSignInBlock.None, "No sign-in.", label, "none");
        if (request.Mode == RuntimeAuthenticationMode.Auto) return new(false, ApiSignInBlock.ModeNotChosen, "Choose a sign-in mode.", label, "none");
        if (!Uri.TryCreate(request.TargetUrl, UriKind.Absolute, out var app))
            return new(false, ApiSignInBlock.NotAvailable, "The Target Environment has no application URL, so BirkNext cannot tell which application to sign in to.", label, "none");
        if (ProductionProblem(request, app) is { } production) return new(false, ApiSignInBlock.ProductionBlocked, production, label, "none");
        switch (request.Mode)
        {
            case RuntimeAuthenticationMode.Unattended:
                if (unattended is null) return new(false, ApiSignInBlock.NotAvailable, "Unattended sign-in is not available in this BirkNext instance.", label, "none");
                var applies = unattended.For(request.TargetUrl!);
                return applies.Applies ? new(true, ApiSignInBlock.None, $"Unattended: signs in as {applies.Identity}; each API's token is fetched when a call needs it.", label, $"unattended-login:{request.EnvironmentId}", applies.Identity)
                    : new(false, applies.Block == ApiSignInBlock.None ? ApiSignInBlock.UnattendedNotValidated : applies.Block, applies.Reason, label, $"unattended-login:{request.EnvironmentId}");
            case RuntimeAuthenticationMode.ServiceCredential:
                var saved = service?.List(request.EnvironmentId) ?? [];
                return saved.Count > 0 ? new(true, ApiSignInBlock.None, $"{saved.Count} API credential(s) saved; each call uses its API area's.", label, $"api-credential:{request.EnvironmentId}")
                    : new(false, ApiSignInBlock.NoServiceCredential, "No API credential is configured for this environment. Add one in Target Environments › Authentication › API credentials.", label, "none");
            default:
                var session = attended is not null && request.ContextFingerprint is { Length: > 0 } fp ? attended.Describe(request.EnvironmentId, fp) : null;
                return session is not null ? new(true, ApiSignInBlock.None, "Attended: your sign-in is captured by the Local HTTPS proxy.", label, $"attended-session:{request.EnvironmentId}", session.Identity)
                    : new(false, ApiSignInBlock.AttendedNoSession,
                        $"Attended: start the Local HTTPS proxy and open {request.TargetUrl} in the dedicated browser, signed in.", label, $"attended-session:{request.EnvironmentId}");
        }
    }

    /// <summary>The engine request for a review identity (the mode the tester chose; no secret).</summary>
    public static ApiSignInRequest RequestFor(AuthenticatedReviewIdentity identity) => new()
    {
        EnvironmentId = identity.ProfileId ?? "", EnvironmentType = identity.EnvironmentType, TargetUrl = identity.TargetUrl, Mode = identity.SignIn,
        ProfileId = identity.ProfileId, ContextFingerprint = identity.ContextFingerprint,
    };

    /// <summary>
    /// A review sign-in for an Unattended or Service credential run: the environment's approved HTTPS hosts and the engine's credential per request.
    /// A request the engine cannot sign in is refused with the specific reason — never sent without the credential.
    /// </summary>
    public ReviewSignIn HeadlessReviewSignIn(AuthenticatedReviewIdentity identity)
    {
        var scope = ApprovedHostSet.Create(identity.TargetUrl ?? "", identity.ApprovedHosts);
        var request = RequestFor(identity);
        return new(scope, async (message, ct) =>
        {
            var applied = await ApplyAsync(request, message, ct);
            if (!applied.Applied) throw new AuthenticatedContextUnavailableException(AuthenticatedExecutionStatus.NoContext, applied.Problem!);
        }, ReviewExecutionMode.AuthenticatedViaSignInEngine);
    }

    // ── Apply to one request ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Puts the mode's credential on <paramref name="message"/> (re-checked first), or returns the specific reason and sets nothing.</summary>
    public async Task<ApiSignInApplied> ApplyAsync(ApiSignInRequest request, HttpRequestMessage message, CancellationToken ct)
    {
        var api = message.RequestUri ?? throw new ArgumentException("The request has no address.", nameof(message));
        var check = Check(request, api);
        if (!check.Ready) return new([], check.Reason, check.Block, check.Label, check.Provenance);
        if (request.Mode == RuntimeAuthenticationMode.None) return new([], null, ApiSignInBlock.None, check.Label, "none");
        var applied = await credentials.ApplyAsync(Run(request, Kind(request, api)), message, ct);
        if (applied.Problem is { } problem)
        {
            message.Headers.Authorization = null;
            return request.Mode switch
            {
                RuntimeAuthenticationMode.Unattended => new([], problem.Contains("different account", StringComparison.OrdinalIgnoreCase)
                    ? $"Wrong account for {AreaOf(api)}: {problem}" : $"No token for {AreaOf(api)}: {problem}",
                    problem.Contains("different account", StringComparison.OrdinalIgnoreCase) ? ApiSignInBlock.WrongAccount : ApiSignInBlock.NoTokenForApi, check.Label, check.Provenance),
                RuntimeAuthenticationMode.Attended => new([], applied.SessionUnavailable ? AttendedNoSessionReason(request, api) : problem,
                    applied.SessionUnavailable ? ApiSignInBlock.AttendedExpired : ApiSignInBlock.AttendedOutOfScope, check.Label, check.Provenance),
                _ => new([], problem, ApiSignInBlock.ServiceCredentialUnusable, check.Label, check.Provenance),
            };
        }
        // Defence in depth (2026-12-14, Windows SSO on the AVD): an unattended token must be the test identity's own. Another account's is removed
        // from the request before anything is sent, and the cached tokens are forgotten.
        if (request.Mode == RuntimeAuthenticationMode.Unattended && message.Headers.Authorization?.Parameter is { } bearer
            && unattended?.TestIdentity() is { Length: > 0 } identity
            && BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.TokenAccount(bearer) is { } account
            && !BrowserAuthenticationText.IsTestIdentity(account, identity))
        {
            message.Headers.Authorization = null;
            unattended.Forget();
            return new([], $"Wrong account for {AreaOf(api)}: the token was issued for another account than the test identity, so it was discarded and nothing was sent.",
                ApiSignInBlock.WrongAccount, check.Label, check.Provenance);
        }
        return new(applied.Headers, null, ApiSignInBlock.None, check.Label, applied.Session ?? check.Provenance, applied.Identity ?? check.Identity);
    }

    /// <summary>
    /// A bearer for <paramref name="api"/> leased to one run (k6): Attended = the proxy-captured credential, Unattended = the unattended per-API
    /// token, Service credential = an OAuth2 client-credentials token. Memory only; it must stay valid for <paramref name="runFor"/>.
    /// </summary>
    public async Task<(LeasedApiCredential? Credential, string? Problem, ApiSignInBlock Block)> LeaseBearerAsync(ApiSignInRequest request, Uri api, TimeSpan runFor,
        DateTimeOffset now, CancellationToken ct)
    {
        using var probe = new HttpRequestMessage(HttpMethod.Get, api);
        if (request.Mode == RuntimeAuthenticationMode.ServiceCredential && service?.For(request.EnvironmentId, api.AbsoluteUri) is { Kind: ExecutionAuthenticationKind.ApiKey })
            return (null, $"The API credential for {AreaOf(api)} is an API key; a k6 run sends a bearer token. Use client credentials, Unattended or Attended.", ApiSignInBlock.ServiceCredentialUnusable);
        var applied = await ApplyAsync(request, probe, ct);
        if (!applied.Applied) return (null, applied.Problem, applied.Block);
        if (probe.Headers.Authorization is not { Scheme: "Bearer", Parameter: { Length: > 0 } token })
            return (null, $"{applied.Label} gave no bearer token for {AreaOf(api)}.", ApiSignInBlock.NoTokenForApi);
        var expires = BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Expiry(token)
            ?? (request.Mode == RuntimeAuthenticationMode.Attended && attended is not null && request.ContextFingerprint is { Length: > 0 } fp ? attended.Describe(request.EnvironmentId, fp)?.ExpiresAt : null)
            ?? now.AddMinutes(5);
        if (expires < now + runFor)
            return (null, $"The {ModeLabel(request.Mode)} token for {AreaOf(api)} expires at {expires:HH:mm} UTC, before the run would end. Sign in again shortly before the run, or shorten it.",
                request.Mode == RuntimeAuthenticationMode.Attended ? ApiSignInBlock.AttendedExpired : ApiSignInBlock.NoTokenForApi);
        return (new LeasedApiCredential(token, expires), null, ApiSignInBlock.None);
    }

    /// <summary>Forgets held unattended tokens (after a 401: the next run signs in again).</summary>
    public void ForgetUnattendedTokens() => unattended?.Forget();

    // ── Facts tools show (no credential) ────────────────────────────────────────────────────────────────────────────────

    /// <summary>The validated unattended sign-in for <paramref name="targetUrl"/>, with the specific reason when it does not apply.</summary>
    public BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Applicability? Unattended(string? targetUrl) => unattended?.For(targetUrl ?? "");

    /// <summary>Whether held unattended tokens are this person's (null = none held yet).</summary>
    public bool? UnattendedSignedInAs(Guid objectId) => unattended?.SignedInAs(objectId);

    /// <summary>The service credential a call to <paramref name="url"/> would use (its API area's, else the environment's own); null = none.</summary>
    public (ExecutionAuthenticationKind Kind, string? Area)? ServiceCredential(string environmentId, string url) =>
        service?.For(environmentId, url) is { } view ? (view.Kind, view.ApiArea) : null;

    /// <summary>The environment's own API credential (configuration only, never the secret); null = none.</summary>
    public ApiServiceCredentialView? EnvironmentServiceCredential(string environmentId) => service?.Get(environmentId);

    /// <summary>API areas with their credential state (Target Environments › Authentication › API credentials).</summary>
    public IReadOnlyList<ApiAreaStatus> AreaStatus(ApiAreaStore areas, string environmentId) => areas.Status(environmentId, service);

    /// <summary>The application's page that calls an API area («https://app/api/person/graphql» → «https://app/person»); null when unknown.</summary>
    public static string? AreaPage(string? targetUrl, Uri api) => BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.AreaPage(targetUrl ?? "", api);

    /// <summary>«host/api/person» for an API address (the unit a token is issued for); null when it has no area.</summary>
    public static string? Area(string host, string? path) => TransientAuthenticatedApiContextStore.Area(host, path);

    public static string ModeLabel(RuntimeAuthenticationMode mode) => mode switch
    {
        RuntimeAuthenticationMode.Attended => "Attended",
        RuntimeAuthenticationMode.Unattended => "Unattended",
        RuntimeAuthenticationMode.ServiceCredential => "Service credential",
        RuntimeAuthenticationMode.None => "None",
        _ => "Auto",
    };

    /// <summary>
    /// What a refusal means, in one sentence every tool uses: 401 = the sign-in was not accepted; 403 = role, not sign-in (signing in again does
    /// not help). Null for other statuses.
    /// </summary>
    public static string? RefusalReason(int status) => status switch
    {
        401 => "401 = sign-in refused: the API did not accept the sign-in (missing, expired or for another API).",
        403 => "403 = role, not sign-in: the API accepted the sign-in but the signed-in identity lacks the permission for this operation. Signing in again does not help.",
        _ => null,
    };

    /// <summary>
    /// 2026-12-10 (user: «We have unattended and attended switch in system settings»), moved here 2026-12-14: AQR cases' sign-in when the case does
    /// not name one. The call's API-area credential first; then, with the unattended login switched on, only the unattended login (a run stops with
    /// the reason while it is not ready, never falls back to the tester's session); with it off, the proxy session; otherwise no sign-in.
    /// </summary>
    public static (ExecutionAuthenticationKind Kind, string Label, string? NotPossible) ChooseAreaSignIn((ExecutionAuthenticationKind Kind, string? Area)? credential,
        BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Applicability? unattended, bool attendedActive)
    {
        if (credential is { Kind: var configured, Area: var area } && configured != ExecutionAuthenticationKind.None)
            return (configured, $"API credential{(area is null ? "" : $" for {area}")} ({(configured == ExecutionAuthenticationKind.ApiKey ? "API key" : "client credentials")})", null);
        if (unattended is { SwitchedOn: true } u)
            return u.Applies ? (ExecutionAuthenticationKind.UnattendedLogin, $"unattended login ({u.Identity})", null)
                : (ExecutionAuthenticationKind.UnattendedLogin, "unattended login",
                    $"{u.Reason} Unattended login is switched on in System Settings: validate it there, or switch it off to use your proxy session.");
        if (attendedActive) return (ExecutionAuthenticationKind.AttendedSession, "your signed-in proxy session", null);
        return (ExecutionAuthenticationKind.None, "no sign-in", null);
    }

    /// <summary><see cref="ChooseAreaSignIn"/> for an environment-wide credential.</summary>
    public static (ExecutionAuthenticationKind Kind, string Label, string? NotPossible) ChooseSignIn(ExecutionAuthenticationKind? credential,
        BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Applicability? unattended, bool attendedActive) =>
        ChooseAreaSignIn(credential is { } k ? (k, null) : null, unattended, attendedActive);

    public static ExecutionAuthenticationKind KindOf(RuntimeAuthenticationMode mode, ExecutionAuthenticationKind? configuredService = null) => mode switch
    {
        RuntimeAuthenticationMode.Attended => ExecutionAuthenticationKind.AttendedSession,
        RuntimeAuthenticationMode.Unattended => ExecutionAuthenticationKind.UnattendedLogin,
        RuntimeAuthenticationMode.ServiceCredential => configuredService ?? ExecutionAuthenticationKind.ClientCredentials,
        _ => ExecutionAuthenticationKind.None,
    };

    public static RuntimeAuthenticationMode ModeOf(ExecutionAuthenticationKind kind) => kind switch
    {
        ExecutionAuthenticationKind.AttendedSession => RuntimeAuthenticationMode.Attended,
        ExecutionAuthenticationKind.UnattendedLogin => RuntimeAuthenticationMode.Unattended,
        ExecutionAuthenticationKind.ClientCredentials or ExecutionAuthenticationKind.ApiKey => RuntimeAuthenticationMode.ServiceCredential,
        _ => RuntimeAuthenticationMode.None,
    };

    // ── Execution runs, Contract Testing and Gateway Review (they describe a run with ExecutionRunRequest) ─────────────────

    /// <summary>The run's credential for one target: usable now (null problem) or the reason. Same rules as <see cref="Check"/>.</summary>
    public ApiCredentialPrepared Prepare(ExecutionRunRequest run, Uri origin)
    {
        var kind = ExecutionCredentialResolver.Effective(run);
        if (kind != ExecutionAuthenticationKind.None && ProductionProblem(FromRun(run), origin) is { } production)
            return new(ExecutionCredentialResolver.Label(kind), "none", production);
        return credentials.Prepare(run, origin);
    }

    /// <summary>Applies an execution run's credential to one attempt (production blocked, then the resolver's own checks).</summary>
    public Task<ApiCredentialApplied> ApplyAsync(ExecutionRunRequest run, HttpRequestMessage message, CancellationToken ct)
    {
        var kind = ExecutionCredentialResolver.Effective(run);
        if (kind != ExecutionAuthenticationKind.None && message.RequestUri is { } uri && ProductionProblem(FromRun(run), uri) is { } production)
            return Task.FromResult(new ApiCredentialApplied([], production));
        return credentials.ApplyAsync(run, message, ct);
    }

    public static ExecutionAuthenticationKind Effective(ExecutionRunRequest run) => ExecutionCredentialResolver.Effective(run);
    public static string Label(ExecutionAuthenticationKind kind) => ExecutionCredentialResolver.Label(kind);

    /// <summary>Forgets cached service tokens of an environment (after its API credential changed or was removed).</summary>
    public static void ForgetServiceTokens(string environmentId) => ExecutionCredentialResolver.Forget(environmentId);

    /// <summary>
    /// 2026-12-11 («Kjør som», moved here 2026-12-14): M2LB's local development login — the person's brukerId is the bearer. Only for a loopback
    /// target of a Local/Development environment (the caller checks <c>ApiCaseRunAs.LocalDevelopmentLogin</c>); never a stored token.
    /// </summary>
    public static IReadOnlyCollection<string> ApplyLocalDevelopmentLogin(HttpRequestMessage message, Guid userId)
    {
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userId.ToString());
        return ["Authorization"];
    }

    /// <summary>Removes a credential the engine set (a «Kjør som» run found it was another person's).</summary>
    public static void Withdraw(HttpRequestMessage message) => message.Headers.Authorization = null;

    // ── Internals ───────────────────────────────────────────────────────────────────────────────────────────────────────

    private ExecutionAuthenticationKind Kind(ApiSignInRequest request, Uri api) =>
        KindOf(request.Mode, request.OwnSignIn ? null : service?.For(request.EnvironmentId, api.AbsoluteUri)?.Kind);

    private static ExecutionRunRequest Run(ApiSignInRequest r, ExecutionAuthenticationKind kind) => new()
    {
        EnvironmentId = r.EnvironmentId, Authentication = kind, ProfileId = r.ProfileId ?? r.EnvironmentId, ContextFingerprint = r.ContextFingerprint,
        EnvironmentType = r.EnvironmentType ?? "", TargetUrl = r.TargetUrl ?? "", IsProduction = r.IsProduction,
    };

    private static ApiSignInRequest FromRun(ExecutionRunRequest run) => new()
    {
        EnvironmentId = run.EnvironmentId, EnvironmentType = run.EnvironmentType, IsProduction = run.IsProduction, TargetUrl = run.TargetUrl,
    };

    /// <summary>Production-like (the claim, the classification or a production host marker) per the one environment safety policy: never signed in to.</summary>
    private string? ProductionProblem(ApiSignInRequest request, Uri api)
    {
        var decision = (safety ?? ApiEnvironmentSafetyPolicy.Default).Evaluate(new ApiReviewRunRequest
        {
            Environment = new ApiReviewEnvironmentSnapshot { EnvironmentId = request.EnvironmentId, EnvironmentType = request.EnvironmentType ?? "", TargetUrl = request.TargetUrl ?? "", IsProduction = request.IsProduction },
            Targets = [new ApiReviewTarget { Host = api.Host, Selected = true }],
        });
        return decision.ProductionLike ? $"Production is never signed in to: {decision.Reason}" : null;
    }

    private static string AttendedNoSessionReason(ApiSignInRequest request, Uri api) =>
        $"Attended: start the Local HTTPS proxy and open {AreaPage(request.TargetUrl, api) ?? request.TargetUrl ?? "the application"} in the dedicated browser, signed in; BirkNext then has your sign-in for {AreaOf(api)}.";

    private static string AreaOf(Uri api) => Area(api.IdnHost, api.AbsolutePath) is { } area ? area[api.IdnHost.Length..] : api.AbsolutePath;
}
