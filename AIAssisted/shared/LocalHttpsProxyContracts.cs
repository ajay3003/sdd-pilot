using System.Text.Json.Serialization;

namespace BirkNext.LocalHttpsProxy;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RequestProvenance { Unknown, ApplicationTraffic, BrowserObservedTraffic, DiscoveryProbe, BirkNextDiagnostic }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NetworkResourceKind
{
    Unknown, ApplicationPage, ConfigurationResource, ApiDescriptionResource, StaticAsset,
    AuthenticationCallback, BackgroundSource, DiscoveryProbe, TechnicalResource
}

/// <summary>Shared evidence policy. A URL shape cannot establish application provenance or successful execution.</summary>
public static class NetworkEvidencePolicy
{
    public const string ProvenanceHeader = "X-BirkNext-Request-Provenance";

    public static RequestProvenance FromMarker(string? marker, bool browserRequestMetadata = false) => marker switch
    {
        "DiscoveryProbe" => RequestProvenance.DiscoveryProbe,
        "BirkNextDiagnostic" => RequestProvenance.BirkNextDiagnostic,
        _ => browserRequestMetadata ? RequestProvenance.BrowserObservedTraffic : RequestProvenance.Unknown
    };

    public static RequestProvenance ProvenanceOf(ObservedNetworkEndpoint e) => e.Provenance != RequestProvenance.Unknown
        ? e.Provenance : e.Path.Contains("birknext-unknown-route-probe-", StringComparison.OrdinalIgnoreCase)
            ? RequestProvenance.DiscoveryProbe : RequestProvenance.Unknown;

    public static NetworkResourceKind Classify(string? path, RequestProvenance provenance = RequestProvenance.Unknown, bool correlatedPage = false)
    {
        var p = (path ?? "").Split('?', '#')[0].ToLowerInvariant();
        if (provenance == RequestProvenance.DiscoveryProbe || p.Contains("birknext-unknown-route-probe-")) return NetworkResourceKind.DiscoveryProbe;
        if (provenance == RequestProvenance.BirkNextDiagnostic) return NetworkResourceKind.TechnicalResource;
        var file = p.Split('/').Last();
        if (file.StartsWith("appsettings") && file.EndsWith(".json")) return NetworkResourceKind.ConfigurationResource;
        if (file is "swagger.json" or "openapi.json" or "swagger.yaml" or "openapi.yaml" || p.StartsWith("/swagger/") || p.StartsWith("/openapi/")) return NetworkResourceKind.ApiDescriptionResource;
        if (p.StartsWith("/_framework/") || p.StartsWith("/_content/") || new[] { ".js", ".mjs", ".css", ".map", ".wasm", ".png", ".jpg", ".svg", ".ico", ".woff", ".woff2", ".ttf" }.Any(p.EndsWith)) return NetworkResourceKind.StaticAsset;
        if (p is "/authentication/login-callback" or "/signin-oidc" or "/signout-callback-oidc" || p.EndsWith("/auth/callback")) return NetworkResourceKind.AuthenticationCallback;
        if (file.EndsWith(".json") || file.EndsWith(".webmanifest")) return NetworkResourceKind.TechnicalResource;
        if (p.Length == 0) return NetworkResourceKind.Unknown;
        return correlatedPage ? NetworkResourceKind.ApplicationPage : NetworkResourceKind.Unknown;
    }

    public static NetworkResourceKind ResourceOf(ObservedNetworkEndpoint e) => Classify(e.Path, ProvenanceOf(e));
    public static bool IsApplicationPage(string? path) => Classify(path, correlatedPage: true) == NetworkResourceKind.ApplicationPage;
    public static bool IsApplicationTraffic(ObservedNetworkEndpoint e) =>
        ProvenanceOf(e) is RequestProvenance.ApplicationTraffic or RequestProvenance.BrowserObservedTraffic
        && e.Source is not (EndpointDiscoverySource.PublicConfiguration or EndpointDiscoverySource.ConfigurationDiscovery or EndpointDiscoverySource.ManualConfiguration)
        && ResourceOf(e) == NetworkResourceKind.Unknown
        && e.Category is not (ObservedTrafficCategory.StaticAsset or ObservedTrafficCategory.Telemetry);
    public static bool IsApiCandidate(ObservedNetworkEndpoint e) => IsApplicationTraffic(e)
        && e.Category is ObservedTrafficCategory.Rest or ObservedTrafficCategory.GraphQl;
    public static string Reason(ObservedNetworkEndpoint e) => ResourceOf(e) switch
    {
        NetworkResourceKind.ConfigurationResource => "Configuration",
        NetworkResourceKind.ApiDescriptionResource => "API description",
        NetworkResourceKind.StaticAsset => "Static resource",
        NetworkResourceKind.AuthenticationCallback => "Authentication callback",
        NetworkResourceKind.DiscoveryProbe => "Discovery probe",
        NetworkResourceKind.TechnicalResource => "Technical",
        _ => e.Category switch { ObservedTrafficCategory.Authentication => "Authentication", ObservedTrafficCategory.Telemetry => "Telemetry", ObservedTrafficCategory.StaticAsset => "Static resource", _ => e.PagePath is null ? "Uncorrelated (background / shared)" : "Page correlated" }
    };
    public static string ProvenanceLabel(ObservedNetworkEndpoint e) => ProvenanceOf(e) switch
    {
        RequestProvenance.ApplicationTraffic => "Application traffic",
        RequestProvenance.BrowserObservedTraffic => "Browser observed traffic",
        RequestProvenance.DiscoveryProbe => "Discovery probe",
        RequestProvenance.BirkNextDiagnostic => "BirkNext diagnostic",
        _ => "Unknown / historical"
    };
    public static string TransportLabel(ObservedNetworkEndpoint e) => e.Source == EndpointDiscoverySource.AuthenticatedProxyTraffic ? "Proxy" : "Unknown";
}

/// <summary>
/// Saved Target Environment choice (Authentication section) of HOW authenticated testing is performed for that environment.
/// Persisted as <c>authentication.authenticatedTestingMethod</c>; a missing field deserializes to <see cref="ManagedEdgeCdp"/> so legacy
/// profiles keep today's behaviour. BirkNext never switches the method automatically: a CDP attachment that the browser refuses only
/// reports that the Local HTTPS proxy exists as an alternative; the user must edit and save the environment to use it.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuthenticatedTestingMethod
{
    /// <summary>Managed Edge browser context over the Chrome DevTools Protocol. Uses the signed-in browser without reading credentials.</summary>
    ManagedEdgeCdp,
    /// <summary>BirkNext-managed loopback HTTPS interception proxy for approved DEV API hosts. Credentials pass through backend memory only.</summary>
    LocalHttpsProxy,
    /// <summary>No authenticated automation; manual verification only.</summary>
    ManualOnly
}

/// <summary>Transient runtime state of the loopback proxy session. Never persisted, never mixed with <c>ManagedEdgeState</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LocalHttpsProxyState
{
    NotStarted, Starting, WaitingForCertificateTrust, Listening, WaitingForAuthenticatedTraffic,
    AuthenticatedTrafficDetected, Ready, Failed, Stopped, Stale
}

/// <summary>Trust state of the dedicated BirkNext DEV inspection root certificate on this workstation.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProxyCertificateTrustState { NotGenerated, NotTrusted, Trusted, Expired, Unknown }

/// <summary>
/// Environment gate for the Local HTTPS proxy. Interception of authenticated traffic is a DEV/non-production testing method only.
/// Production is never allowed; Custom is not allowed because its intent cannot be established (fail closed).
/// The same list is enforced by the backend and mirrored by the frontend so both agree.
/// </summary>
public static class LocalHttpsProxyEnvironmentPolicy
{
    public static readonly IReadOnlyList<string> AllowedEnvironmentTypes = ["Local", "Development", "QA", "Test", "RC"];

    /// <summary>
    /// Environment types for which a NEWLY created (or reset) profile defaults to <see cref="AuthenticatedTestingMethod.LocalHttpsProxy"/>.
    /// A deliberate subset of <see cref="AllowedEnvironmentTypes"/>: Local is proxy-eligible but not defaulted (local targets are usually
    /// plain-HTTP loopback the proxy cannot intercept), so it keeps the CDP default. This governs only the initial choice for new profiles;
    /// it never migrates existing profiles and never changes the persisted-model default used when deserializing legacy JSON.
    /// </summary>
    public static readonly IReadOnlyList<string> ProxyDefaultEnvironmentTypes = ["Development", "QA", "Test", "RC"];

    public static bool IsAllowed(string? environmentType) =>
        environmentType is not null && AllowedEnvironmentTypes.Contains(environmentType.Trim(), StringComparer.Ordinal);

    /// <summary>
    /// The authenticated testing method a NEW or reset profile of this environment type should start with: Local HTTPS proxy for
    /// non-production DEV/QA/Test/RC environments, and the production-safe <see cref="AuthenticatedTestingMethod.ManagedEdgeCdp"/> default
    /// for every other type (Local, Production, Custom). Never returns a proxy default for an environment where the proxy is disallowed.
    /// </summary>
    public static AuthenticatedTestingMethod DefaultMethodFor(string? environmentType) =>
        environmentType is not null && ProxyDefaultEnvironmentTypes.Contains(environmentType.Trim(), StringComparer.Ordinal)
            ? AuthenticatedTestingMethod.LocalHttpsProxy
            : AuthenticatedTestingMethod.ManagedEdgeCdp;

    public const string EnvironmentBlockedReason =
        "Local HTTPS proxy is available only for Local, Development, QA, Test and RC environments. Production (and Custom) environments are never intercepted.";
    public const string RemoteDeploymentReason =
        "Local HTTPS proxy unavailable in this deployment mode: BirkNext.Api is not running as a local workstation runtime, so no browser proxy is started on the backend host.";
}

/// <summary>
/// Identity of the Target Environment a proxy session serves. ApprovedHosts are the explicitly configured hosts of that environment
/// (target origin, REST base, GraphQL endpoint, allowlisted REST/GraphQL hosts); entries are <c>host</c> or <c>host:port</c>.
/// The context fingerprint is a digest of the environment's target-relevant configuration and binds every runtime request.
/// </summary>
public sealed record LocalHttpsProxyScopeRequest(string ProfileId, string ContextFingerprint, string EnvironmentType, string TargetUrl,
    IReadOnlyList<string> ApprovedHosts, string? ExpectedTenant = null);

public sealed record LocalHttpsProxySessionRequest(string SessionId, string ProfileId, string ContextFingerprint);

/// <summary>2026-12-13: «is the proxy sign-in the one runs in this Target Environment will use?» — the environment's id and its context fingerprint,
/// exactly as a run sends them.</summary>
public sealed record LocalHttpsProxyBindingRequest(string ProfileId, string ContextFingerprint);

/// <summary>2026-12-13: how the running proxy session relates to one Target Environment, as the server decides it for runs.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LocalHttpsProxyBindingState
{
    /// <summary>No proxy session is running.</summary>
    NoSession,
    /// <summary>The server holds a sign-in for exactly this environment and configuration: runs use it.</summary>
    Bound,
    /// <summary>The session serves this environment and configuration, but no sign-in was observed yet.</summary>
    NotSignedIn,
    /// <summary>The session serves this environment and configuration, but its sign-in expired.</summary>
    Expired,
    /// <summary>The session was started for another Target Environment: runs here are held («no sign-in»).</summary>
    OtherEnvironment,
    /// <summary>The session was started for this environment before its configuration changed: runs are held («no sign-in»).</summary>
    ConfigurationChanged,
}

/// <summary>2026-12-13: the server's answer to <see cref="LocalHttpsProxyBindingRequest"/>. Never a credential.</summary>
/// <param name="ExpiresAt">2026-12-13 (user: «the user only comes to know in System Settings»): when the bound sign-in expires (the token's own
/// expiry, capped by the proxy's credential lifetime), so the header can warn ahead of time. Only a time; null unless Bound.</param>
public sealed record LocalHttpsProxyBinding(LocalHttpsProxyBindingState State, string Message, string? SessionProfileId = null, string? ObservedHost = null,
    DateTimeOffset? ExpiresAt = null);

/// <summary>
/// 2026-12-13 (TEST-REPORT open observation: the top banner said «Attended» for any proxy session, while a run is bound to one sign-in by the
/// environment's context fingerprint and is held «no sign-in» when it does not match). ONE decision of what a proxy session means for one
/// Target Environment; the server applies it to its live session and the sign-in store a run reads. Pure logic.
/// </summary>
public static class LocalHttpsProxyBindingRules
{
    /// <param name="sessionProfileId">The running session's environment id (null = no running session).</param>
    /// <param name="sessionFingerprint">The running session's context fingerprint.</param>
    /// <param name="signInFor">The sign-in a run with (<paramref name="profileId"/>, <paramref name="fingerprint"/>) would use: its observed host, or null.</param>
    /// <param name="expired">The session's own sign-in expired.</param>
    /// <param name="signInExpiresAt">When the sign-in a run would use expires (Bound), or when the session's sign-in expired (Expired: 2026-12-13, the header
    /// remembers per expiry that it told the tester, so a reload does not repeat the notice and a later sign-in that expires is told again). A time, never the token.</param>
    public static LocalHttpsProxyBinding Decide(string? sessionProfileId, string? sessionFingerprint, string? signInFor, bool expired, string profileId, string fingerprint,
        DateTimeOffset? signInExpiresAt = null)
    {
        // The sign-in a run would read decides «Bound» — the same lookup as the run, so the banner can never claim more than the run gets.
        if (signInFor is { } host)
            return new(LocalHttpsProxyBindingState.Bound, $"Automated runs use your sign-in from the Local HTTPS proxy ({host}).", sessionProfileId, host, signInExpiresAt);
        if (sessionProfileId is null)
            return new(LocalHttpsProxyBindingState.NoSession, "No proxy session: start the Local HTTPS proxy for this Target Environment and sign in.");
        if (!string.Equals(sessionProfileId, profileId, StringComparison.Ordinal))
            return new(LocalHttpsProxyBindingState.OtherEnvironment,
                $"The proxy session belongs to another Target Environment ({sessionProfileId}), so runs here are held: no sign-in. Start the proxy for this Target Environment and sign in again.",
                sessionProfileId);
        if (!string.Equals(sessionFingerprint, fingerprint, StringComparison.Ordinal))
            return new(LocalHttpsProxyBindingState.ConfigurationChanged,
                "The proxy session was started before this Target Environment was changed, so runs are held: no sign-in. Restart the proxy and sign in again.",
                sessionProfileId);
        return expired
            ? new(LocalHttpsProxyBindingState.Expired, "Your proxy sign-in expired: use the application in the dedicated browser to sign in again.", sessionProfileId, null, signInExpiresAt)
            : new(LocalHttpsProxyBindingState.NotSignedIn, "The proxy is running but no sign-in was seen yet: sign in in the dedicated browser.", sessionProfileId);
    }
}

/// <summary>
/// The attended session (the credential the proxy observed from the tester's own sign-in) as BirkNext may show it: where and when it was
/// observed, when it expires, which generation it is (renewals increase it) and a non-reversible identity reference. Never the credential.
/// </summary>
public sealed record AttendedSessionView(bool Active, string? ObservedHost, DateTimeOffset? ObservedAt, DateTimeOffset? ExpiresAt, int Generation, string? Identity, string Message);

/// <summary>Certificate trust changes are explicit user actions; <see cref="Confirmed"/> must be true.</summary>
public sealed record LocalHttpsProxyCertificateRequest(bool Confirmed);

public sealed record LocalHttpsProxyEdgeLaunchRequest(string SessionId, string ProfileId, string ContextFingerprint);

public sealed record AuthenticatedRestRequest(string SessionId, string ProfileId, string ContextFingerprint, string Method, string Url);
public sealed record AuthenticatedGraphQlRequest(string SessionId, string ProfileId, string ContextFingerprint, string EndpointUrl, string Query);

/// <summary>Sanitized outcome of an approved authenticated request. No headers, no body text, no credential.</summary>
public sealed record AuthenticatedApiExecutionResult
{
    public int StatusCode { get; init; }
    public string? ContentType { get; init; }
    public long ContentLength { get; init; }
    public double ElapsedMs { get; init; }
    /// <summary>HTTP success (2xx). For GraphQL this is transport success only.</summary>
    public bool Succeeded => StatusCode is >= 200 and < 300;
    public bool AuthenticationRejected => StatusCode is 401 or 403;
    public int? GraphQlErrorCount { get; init; }
    public bool? GraphQlHasData { get; init; }
    /// <summary>GraphQL error extension codes (e.g. AUTH_NOT_AUTHORIZED), capped and sanitized; never error messages.</summary>
    public List<string> GraphQlErrorCodes { get; init; } = [];
    /// <summary>GraphQL server fingerprints of the response ("kind|evidence"); descriptions only, never message text or values.</summary>
    public List<string> GraphQlServerFingerprints { get; init; } = [];
    /// <summary>2026-12-09: markers a GraphQL exposure check asked for (<c>nitro-html</c>, <c>sdl-text</c>); never the body itself.</summary>
    public List<string> BodyMarkers { get; init; } = [];
    public string Outcome { get; init; } = "";
    /// <summary>
    /// Allow-listed, non-secret security-relevant response headers (lower-case names, values capped) so reviews can assess the
    /// API's transport/CORS posture. Never contains Set-Cookie, Authorization, WWW-Authenticate or any other header.
    /// </summary>
    public IReadOnlyDictionary<string, string> SecurityHeaders { get; init; } = new Dictionary<string, string>();

    public static readonly IReadOnlyList<string> SecurityHeaderAllowList =
    [
        "strict-transport-security", "content-security-policy", "x-content-type-options", "x-frame-options",
        "referrer-policy", "permissions-policy", "cache-control", "access-control-allow-origin", "access-control-allow-credentials",
        "access-control-allow-methods", "access-control-allow-headers", "content-encoding", "vary",
        "x-ratelimit-limit", "x-ratelimit-remaining", "ratelimit-limit", "ratelimit-remaining", "retry-after", "server", "x-powered-by",
    ];

    /// <summary>
    /// Structural shape of a JSON response body (JSON paths and observed types, arrays as [*]) computed inside the execution service so
    /// contract validation can compare structure without any value leaving the service. Empty when the body was not JSON.
    /// </summary>
    public IReadOnlyList<BirkNext.ApiReview.JsonShapeEntry> BodyShape { get; init; } = [];
    /// <summary>Names of error-leak indicators found in the response body (e.g. "stack-trace", "exception-type"), never the text itself.</summary>
    public IReadOnlyList<string> LeakIndicators { get; init; } = [];
    /// <summary>The body was an RFC 7807 ProblemDetails document (application/problem+json or type/title/status shape).</summary>
    public bool ProblemDetails { get; init; }
    /// <summary>Body was valid JSON (when a body was present and the content type claimed JSON).</summary>
    public bool? JsonValid { get; init; }
}

/// <summary>Sanitized outcome of an authenticated GraphQL introspection: schema metadata only (type names/fields), never user data.</summary>
public sealed record AuthenticatedGraphQlSchemaOutcome
{
    public AuthenticatedExecutionStatus Status { get; init; }
    public ReviewExecutionMode Mode { get; init; }
    public int StatusCode { get; init; }
    public bool IntrospectionDisabled { get; init; }
    /// <summary>Introspection result document (the standard IntrospectionQuery response) when available; bounded.</summary>
    public string? SchemaJson { get; init; }
    public string Message { get; init; } = "";
    public double ElapsedMs { get; init; }
    /// <summary>GraphQL server fingerprints of a refused introspection response ("kind|evidence"); never message text or values.</summary>
    public List<string> GraphQlServerFingerprints { get; init; } = [];
}

/// <summary>
/// Request from the Frontend Quality Review for the approved authenticated API-surface probes of the active Target Environment.
/// Carries the non-secret review identity and configured endpoint URLs only.
/// </summary>
public sealed record FrontendAuthenticatedApiSurfaceRequest(
    AuthenticatedReviewIdentity Identity,
    string? RestBaseUrl,
    string? HealthEndpoint,
    string? GraphQlEndpoint);

/// <summary>One approved authenticated probe (REST GET or GraphQL query) with its sanitized result or typed non-execution reason.</summary>
public sealed record FrontendAuthenticatedApiCheck
{
    public string Label { get; init; } = "";
    /// <summary>Endpoint URL without query string. Never a credential.</summary>
    public string Url { get; init; } = "";
    public ReviewExecutionMode Mode { get; init; } = ReviewExecutionMode.AuthenticatedUnavailable;
    public AuthenticatedExecutionStatus Status { get; init; }
    public int? StatusCode { get; init; }
    public string? ContentType { get; init; }
    public double? ElapsedMs { get; init; }
    public bool? GraphQlHasData { get; init; }
    public int? GraphQlErrorCount { get; init; }
    public string Outcome { get; init; } = "";
    public IReadOnlyDictionary<string, string> SecurityHeaders { get; init; } = new Dictionary<string, string>();
    public bool Executed => Status == AuthenticatedExecutionStatus.Executed && StatusCode.HasValue;
    public bool AuthenticationRejected => StatusCode is 401 or 403;
}

/// <summary>Result of the Frontend Quality Review's authenticated API-surface probes. Sanitized; no token, header dump, cookie or body.</summary>
public sealed record FrontendAuthenticatedApiSurfaceResult
{
    public AuthenticatedReviewCapabilities Capabilities { get; init; } = new();
    /// <summary>True when the context allowed at least one probe to be attempted.</summary>
    public bool ContextAvailable { get; init; }
    /// <summary>Why nothing was executed (no context, expired, method not proxy, no endpoints configured); empty when checks ran.</summary>
    public string NotExecutedReason { get; init; } = "";
    public IReadOnlyList<FrontendAuthenticatedApiCheck> Checks { get; init; } = [];
    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.UtcNow;
    public int ExecutedCount => Checks.Count(c => c.Executed);
}

public sealed record ProxyCertificateStatus
{
    public ProxyCertificateTrustState State { get; init; } = ProxyCertificateTrustState.Unknown;
    public string? Subject { get; init; }
    public string? Thumbprint { get; init; }
    public DateTimeOffset? NotAfter { get; init; }
    /// <summary>True when BirkNext can add/remove the root in the current user's trust store after explicit confirmation.</summary>
    public bool InstallSupported { get; init; }
    public string Guidance { get; init; } = "";
}

/// <summary>Which API surface an observed authenticated request belongs to.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObservedEndpointType { Rest, GraphQl }

/// <summary>
/// How strongly the observed traffic proves an authenticated API endpoint. <see cref="Verified"/> requires an authenticated request
/// with an API-compatible (non-HTML, non-static) response; <see cref="Candidate"/> has some but not all signals; <see cref="Rejected"/>
/// is an SPA document, static asset or otherwise not an API. Never inferred from mere credential presence.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObservedEndpointConfidence { Rejected, Candidate, Verified }

/// <summary>GraphQL operation kind derived transiently from an observed request body. <see cref="None"/> means "not a GraphQL request".</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlOperationType { None, Query, Mutation, Subscription }

/// <summary>Why an observed GraphQL operation carries no document. Each is Not assessed with its own reason — never incompatible.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlDocumentOmission { None, PersistedQueryHashOnly, ExceededRetentionLimit }

/// <summary>
/// Safe, non-secret evidence of one authenticated API endpoint that BirkNext actually observed in intercepted browser traffic on an
/// approved host. Traffic-driven, so discovery never assumes <c>/health</c> or <c>/graphql</c>. Deliberately carries no credential:
/// no bearer token, Authorization value, cookie, request body or response body is ever represented here. Runtime-only, never persisted.
/// </summary>
public sealed record ObservedAuthenticatedEndpoint
{
    public ObservedEndpointType EndpointType { get; init; }
    /// <summary>Scheme + host [+ non-default port], e.g. <c>https://api-dev.example.no</c>. Always HTTPS (only TLS-terminated approved hosts are observed).</summary>
    public string Origin { get; init; } = "";
    /// <summary>Request path only, without query string (a query string can carry secrets and is never captured).</summary>
    public string Path { get; init; } = "";
    public string Method { get; init; } = "";
    public int ResponseStatus { get; init; }
    public string? RequestContentType { get; init; }
    public string? ResponseContentType { get; init; }
    /// <summary>An <c>Authorization: Bearer</c> was present on the request. The token value itself is never captured.</summary>
    public bool BearerObserved { get; init; }
    public ObservedEndpointConfidence Confidence { get; init; }
    /// <summary>For GraphQL only, the operation kind parsed transiently from the request body; <see cref="GraphQlOperationType.None"/> for REST.</summary>
    public GraphQlOperationType OperationType { get; init; }
    /// <summary>For GraphQL only, the operation name if the body named one; null for anonymous operations and for REST.</summary>
    public string? OperationName { get; init; }
    /// <summary>How many times an identical endpoint (origin+path+method+type) was observed; repeated requests are collapsed, not flooded.</summary>
    public int Count { get; init; } = 1;
    public DateTimeOffset LastObservedAt { get; init; }
    /// <summary>User-facing endpoint URL (origin + path), never a credential.</summary>
    public string Display => $"{Origin}{Path}";
}

/// <summary>One observed GraphQL operation document variant: normalized, literal-redacted text and how often it was seen.</summary>
public sealed record ObservedGraphQlDocument
{
    public string Hash { get; init; } = "";
    /// <summary>Empty when the document was observed but not kept (<see cref="Omission"/>); the hash still identifies the variant.</summary>
    public string Document { get; init; } = "";
    public GraphQlDocumentOmission Omission { get; init; }
    public int Count { get; init; } = 1;
    public DateTimeOffset FirstObservedAt { get; init; }
    public DateTimeOffset LastObservedAt { get; init; }
}

/// <summary>Merging document variants: per hash, bounded, so a noisy client cannot grow evidence without limit.</summary>
public static class ObservedGraphQlDocuments
{
    public const int MaxVariants = 8;

    /// <summary>Incremental merge (live registry): counts add up.</summary>
    public static List<ObservedGraphQlDocument> Add(IReadOnlyList<ObservedGraphQlDocument> existing, IReadOnlyList<ObservedGraphQlDocument> incoming) =>
        Merge(existing, incoming, (a, b) => a + b);

    /// <summary>Snapshot merge (a cumulative registry re-read into persisted evidence): the larger count wins.</summary>
    public static List<ObservedGraphQlDocument> Union(IReadOnlyList<ObservedGraphQlDocument> existing, IReadOnlyList<ObservedGraphQlDocument> incoming) =>
        Merge(existing, incoming, Math.Max);

    private static List<ObservedGraphQlDocument> Merge(IReadOnlyList<ObservedGraphQlDocument> existing, IReadOnlyList<ObservedGraphQlDocument> incoming, Func<int, int, int> count)
    {
        var merged = existing.ToDictionary(d => d.Hash, StringComparer.Ordinal);
        foreach (var document in incoming)
        {
            if (merged.TryGetValue(document.Hash, out var current))
                merged[document.Hash] = current with
                {
                    Count = count(current.Count, document.Count),
                    FirstObservedAt = document.FirstObservedAt < current.FirstObservedAt ? document.FirstObservedAt : current.FirstObservedAt,
                    LastObservedAt = document.LastObservedAt > current.LastObservedAt ? document.LastObservedAt : current.LastObservedAt,
                };
            else if (merged.Count < MaxVariants)
                merged[document.Hash] = document;
        }
        return merged.Values.OrderByDescending(d => d.LastObservedAt).ToList();
    }
}

/// <summary>
/// Conservative classification of one piece of browser-observed traffic. Not every request is forced into REST or GraphQL: static
/// assets, telemetry, WebSockets, authentication hops and other HTTP are kept distinct so the page tables stay honest.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObservedTrafficCategory { Rest, GraphQl, WebSocket, Authentication, StaticAsset, Telemetry, OtherHttp, Unknown }

/// <summary>How an endpoint became known. Drives the user-facing "Source" label; never implies a source that could not actually see the traffic.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EndpointDiscoverySource { PublicConfiguration, AuthenticatedProxyTraffic, ConfigurationDiscovery, ManualConfiguration, Unknown }

/// <summary>
/// One browser-observed network endpoint with the safe page context it was correlated to (from the request Referer, never a query
/// string). Carries no credential: no bearer token, Authorization value, cookie, request body or response body. Used for the
/// page-oriented Endpoint Discovery view and its safe per-Target-Environment persistence.
/// </summary>
public sealed record ObservedNetworkEndpoint
{
    public RequestProvenance Provenance { get; init; } = RequestProvenance.Unknown;
    public ObservedTrafficCategory Category { get; init; }
    /// <summary>"https" or "wss".</summary>
    public string Scheme { get; init; } = "https";
    public string Host { get; init; } = "";
    public int Port { get; init; } = 443;
    /// <summary>Request path only, query string and fragment stripped.</summary>
    public string Path { get; init; } = "";
    public string Method { get; init; } = "";
    /// <summary>An <c>Authorization: Bearer</c> was present. The token value itself is never captured.</summary>
    public bool AuthObserved { get; init; }
    public int LastStatus { get; init; }
    public EndpointDiscoverySource Source { get; init; } = EndpointDiscoverySource.AuthenticatedProxyTraffic;
    public ObservedEndpointConfidence Confidence { get; init; } = ObservedEndpointConfidence.Candidate;
    public int Count { get; init; } = 1;
    public DateTimeOffset FirstObservedAt { get; init; }
    public DateTimeOffset LastObservedAt { get; init; }
    public GraphQlOperationType OperationType { get; init; }
    public string? OperationName { get; init; }
    /// <summary>
    /// GraphQL only: the distinct operation documents observed for this operation, each normalized with every literal value redacted
    /// (no variables, no raw body). Bounded; the same name with a different selection is a separate variant with its own hash.
    /// </summary>
    public List<ObservedGraphQlDocument> GraphQlDocuments { get; init; } = [];
    /// <summary>Scheme+host[:port] of the page (document) that made this request, from the Referer. Null when it cannot be safely correlated.</summary>
    public string? PageOrigin { get; init; }
    /// <summary>Path of the correlating page (query stripped). Null when it cannot be safely correlated → Shared / background traffic.</summary>
    public string? PagePath { get; init; }

    // ── Performance metadata (Browser Performance Quality). Timing/status/size only — never a header value, body or query. ──
    /// <summary>Proxy-observed duration of the most recent exchange: request head received → last response byte relayed.</summary>
    public double? LastDurationMs { get; init; }
    public double? MinDurationMs { get; init; }
    public double? MaxDurationMs { get; init; }
    /// <summary>Sum of all observed durations (for total latency of repeated calls).</summary>
    public double TotalDurationMs { get; init; }
    /// <summary>Bounded, most-recent-first request samples (timestamp, duration, status, response size) for latency statistics, bursts and sequential-pattern detection.</summary>
    public List<ObservedRequestSample> Samples { get; init; } = [];
    /// <summary>Responses with status ≥ 400 (401/403 are counted separately in <see cref="AuthRejectedCount"/> as well).</summary>
    public int ErrorCount { get; init; }
    public int AuthRejectedCount { get; init; }
    /// <summary>HTTP 304 responses (conditional revalidation succeeded; no body transferred).</summary>
    public int NotModifiedCount { get; init; }
    /// <summary>Normalized cache directives of the most recent response (e.g. "max-age=31536000, immutable"); only recognised directives are kept. Null when no Cache-Control header was present.</summary>
    public string? CacheDirectives { get; init; }
    public bool HasEtag { get; init; }
    public bool HasLastModified { get; init; }
    /// <summary>Content-Length of the most recent response, when declared.</summary>
    public long? LastResponseBytes { get; init; }

    public string Origin => Port is 443 or 80 ? $"{Scheme}://{Host}" : $"{Scheme}://{Host}:{Port}";
    public string Display => $"{Origin}{Path}";
}

/// <summary>
/// One observed exchange of an endpoint: when it completed, how long it took, its status, declared response size and whether the response
/// was content-encoded (a presence flag, never the header value). Null <see cref="ResponseEncoded"/> = recorded before the flag existed,
/// so the declared size may be a compressed transfer size. No header value, body or query.
/// </summary>
public sealed record ObservedRequestSample(DateTimeOffset At, double DurationMs, int Status, long? ResponseBytes, bool? ResponseEncoded = null);

/// <summary>Bounds for the performance metadata carried per observed endpoint (memory-only on the backend, persisted per page on the frontend).</summary>
public static class ObservedNetworkPerformanceLimits
{
    public const int MaxSamplesPerEndpoint = 50;
    public const int MaxCacheDirectivesLength = 120;
}

/// <summary>Runtime evidence only. Never contains a credential; never persisted with environment profiles.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LocalHttpsProxyRuntimePhase { Stopped, Starting, Running, Stopping, Failed }

/// <summary>
/// Whether the dedicated browser's proxy CONFIGURATION is verified on the running process. Configuration only — whether
/// traffic actually went through the proxy is <see cref="DedicatedBrowserProxyTraffic"/>, a separate fact.
///
/// A running msedge.exe proves nothing on its own: it may be a browser this runtime never launched, or one left over
/// from a previous runtime whose port no longer exists. Only a process BirkNext started itself, still owned by the
/// current runtime, whose OWN command line — read back from that process id — carries this runtime's proxy endpoint and
/// the dedicated profile earns <see cref="Confirmed"/>. BirkNext's launch record alone is <see cref="NotConfirmed"/>.
///
/// Nothing here reads the user's Edge settings, Edge policy or the Windows proxy, and nothing changes them.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DedicatedBrowserVerification
{
    /// <summary>No dedicated browser is running for this runtime.</summary>
    NotRunning,
    /// <summary>The owned, running process's own arguments carry this runtime's proxy endpoint and the dedicated profile.</summary>
    Confirmed,
    /// <summary>Running and launched with the proxy argument, but the running process's arguments could not be read back.</summary>
    NotConfirmed,
    /// <summary>The running process carries a different proxy endpoint (or profile) than this runtime expects.</summary>
    Mismatch,
    /// <summary>There is no runtime to compare against yet.</summary>
    Unknown,
    /// <summary>The running process carries no proxy argument at all.</summary>
    Missing,
}

/// <summary>The proxy argument as read back from the running owned process.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DedicatedBrowserProxyArgument
{
    /// <summary>Not read: no owned browser is running, or its arguments could not be read.</summary>
    Unknown,
    /// <summary>Present and equal to this runtime's endpoint.</summary>
    Verified,
    /// <summary>The process has no <c>--proxy-server</c> argument.</summary>
    Missing,
    /// <summary>Present, but a different endpoint.</summary>
    Mismatch,
}

/// <summary>
/// Whether the proxy has seen traffic FROM the owned dedicated browser since it was launched. A connection counts only
/// when its client socket is owned by that browser process or one of its child processes; traffic from anything else
/// on the workstation never counts, however much of it there is.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DedicatedBrowserProxyTraffic
{
    /// <summary>No owned browser is running, or connection ownership cannot be determined on this system.</summary>
    Unknown,
    /// <summary>The owned browser is running and no connection from it has reached the proxy yet.</summary>
    NotObserved,
    /// <summary>At least one proxy connection was owned by the dedicated browser.</summary>
    Observed,
}

public sealed record DedicatedCompanionReadiness
{
    public string State { get; init; } = "NotRequested";
    public string Message { get; init; } = "Companion has not been requested for this browser.";
    public bool LoadRequested { get; init; }
    public bool LoadedObserved { get; init; }
    public bool Connected { get; init; }
    public bool VersionCompatible { get; init; }
    public bool ApprovedPageAvailable { get; init; }
    public bool ElementPickAvailable { get; init; }
    public string? ExpectedVersion { get; init; }
    public string? ObservedVersion { get; init; }
    /// <summary>Set only in state PermissionRequired: the exact approved origins the Companion still needs access to.</summary>
    public IReadOnlyList<string> PermissionOrigins { get; init; } = [];
    public bool BrowserDiscoveryReady => Connected && VersionCompatible && ApprovedPageAvailable;
}

public sealed record LocalHttpsProxyStatus
{
    public DedicatedCompanionReadiness Companion { get; init; } = new();
    /// <summary>Whether the running session keeps real values for calls captured now (the proxy's truth, not the page's switch).</summary>
    public bool ShowValues { get; init; }
    public string? RuntimeId { get; init; }
    public string? ProfileId { get; init; }
    public string? ContextFingerprint { get; init; }
    public LocalHttpsProxyRuntimePhase RuntimeStatus { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public bool ProxyListening { get; init; }
    public int? EdgeProcessId { get; init; }
    public bool EdgeRunning { get; init; }
    public DateTimeOffset? EdgeStartedAt { get; init; }
    public string? EdgeProfileDirectory { get; init; }
    /// <summary>The port the current proxy runtime is listening on — what a dedicated browser must be pointed at.</summary>
    public int? ExpectedProxyPort { get; init; }
    /// <summary>The port the running dedicated Edge was actually launched with, recorded at launch. Null when nothing was launched.</summary>
    public int? EdgeProxyPort { get; init; }
    /// <summary>BirkNext launched this browser WITH a <c>--proxy-server</c> argument (its launch record). Intent, not runtime evidence.</summary>
    public bool ProxyArgumentConfigured { get; init; }
    public DedicatedBrowserVerification EdgeVerification { get; init; }
    /// <summary>The proxy argument as read back from the running owned process.</summary>
    public DedicatedBrowserProxyArgument EdgeProxyArgument { get; init; }
    /// <summary>The proxy endpoint the running process actually carries (host:port only). Null when not read or absent.</summary>
    public string? ObservedEdgeProxyEndpoint { get; init; }
    /// <summary>Whether the running process uses the dedicated profile directory. Null when its arguments were not read.</summary>
    public bool? EdgeProfileVerified { get; init; }
    /// <summary>When the running process's arguments were read back.</summary>
    public DateTimeOffset? EdgeLaunchVerifiedAt { get; init; }
    public DedicatedBrowserProxyTraffic EdgeProxyTraffic { get; init; }
    /// <summary>First proxy connection owned by the dedicated browser since it was launched.</summary>
    public DateTimeOffset? EdgeProxyTrafficObservedAt { get; init; }
    /// <summary>Proxy connections since launch whose owner was some OTHER process. Never evidence about the dedicated browser.</summary>
    public int UnattributedProxyConnections { get; init; }
    public string? StopReason { get; init; }
    public DateTimeOffset? LastHealthCheckAt { get; init; }
    public string? SessionId { get; init; }
    public LocalHttpsProxyState State { get; init; } = LocalHttpsProxyState.NotStarted;
    public int Port { get; init; }
    public string Endpoint => Port > 0 ? $"127.0.0.1:{Port}" : "Not started";
    public bool LocalIntegrationAvailable { get; init; }
    public bool EnvironmentAllowed { get; init; }
    public string? EnvironmentType { get; init; }
    public bool PortAvailable { get; init; }
    public ProxyCertificateStatus Certificate { get; init; } = new();
    public IReadOnlyList<string> ApprovedHosts { get; init; } = [];
    public string? TargetOrigin { get; init; }
    public bool CanStart { get; init; }

    public int InterceptedRequests { get; init; }
    public int PassThroughConnections { get; init; }
    public int TlsHandshakeFailures { get; init; }
    public int AuthenticatedRequestsObserved { get; init; }
    public string? LastInterceptedHost { get; init; }

    /// <summary>An in-memory Bearer credential bound to this environment is available for approved API requests. The credential itself is never returned.</summary>
    public bool AuthenticatedCredentialAvailable { get; init; }
    public bool CredentialExpired { get; init; }
    public string? CredentialObservedHost { get; init; }
    public DateTimeOffset? CredentialObservedAt { get; init; }
    public DateTimeOffset? CredentialExpiresAt { get; init; }
    /// <summary>"JWT" or "Opaque"; no claim values.</summary>
    public string? CredentialFormat { get; init; }

    /// <summary>A credential is available, so an approved read-only REST check <em>can be executed</em>. This is execution capability, not proof that a REST endpoint was observed.</summary>
    public bool RestAvailable => AuthenticatedCredentialAvailable;
    /// <summary>A credential is available, so an approved GraphQL query check <em>can be executed</em>. Not proof that a GraphQL endpoint was observed.</summary>
    public bool GraphQlQueryAvailable => AuthenticatedCredentialAvailable;
    /// <summary>The proxy never enables browser DOM inspection.</summary>
    public bool BrowserDomAvailable => false;

    /// <summary>
    /// Authenticated API endpoints discovered from observed traffic on approved hosts, most-trustworthy and most-recent first.
    /// Runtime-only, no credential. Empty until real authenticated traffic is seen; discovery never assumes <c>/health</c> or <c>/graphql</c>.
    /// </summary>
    public IReadOnlyList<ObservedAuthenticatedEndpoint> ObservedEndpoints { get; init; } = [];

    /// <summary>
    /// All browser-observed network endpoints (REST, GraphQL, WebSocket, static, telemetry, auth, other), each with its safe page
    /// correlation, for the page-oriented Endpoint Discovery view. Runtime-only, no credential; empty until traffic is observed.
    /// </summary>
    public IReadOnlyList<ObservedNetworkEndpoint> ObservedNetworkEndpoints { get; init; } = [];

    /// <summary>The best verified authenticated REST endpoint observed in traffic, or null when none was observed. Never the SPA HTML document.</summary>
    public ObservedAuthenticatedEndpoint? VerifiedRestEndpoint =>
        ObservedEndpoints.Where(e => e is { EndpointType: ObservedEndpointType.Rest, Confidence: ObservedEndpointConfidence.Verified }).MaxBy(e => (e.Count, e.LastObservedAt));
    /// <summary>The best verified authenticated GraphQL <em>query</em> endpoint observed in traffic, or null. A mutation/subscription endpoint never counts as a verified query.</summary>
    public ObservedAuthenticatedEndpoint? VerifiedGraphQlQueryEndpoint =>
        ObservedEndpoints.Where(e => e is { EndpointType: ObservedEndpointType.GraphQl, Confidence: ObservedEndpointConfidence.Verified, OperationType: GraphQlOperationType.Query }).MaxBy(e => (e.Count, e.LastObservedAt));
    /// <summary>An authenticated REST endpoint was actually observed and verified from traffic (independent of credential availability).</summary>
    public bool AuthenticatedRestObserved => VerifiedRestEndpoint is not null;
    /// <summary>An authenticated GraphQL query endpoint was actually observed and verified from traffic.</summary>
    public bool AuthenticatedGraphQlQueryObserved => VerifiedGraphQlQueryEndpoint is not null;

    public string Evidence { get; init; } = "Start the local HTTPS proxy, then sign in manually in Microsoft Edge.";
    public string? FailureReason { get; init; }
    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.UtcNow;
}

// ── Authenticated review consumption ──────────────────────────────────────────
// Types shared between the backend authenticated-review gateway and the frontend review pages so the two agree on how an
// authenticated API context is consumed by API / Integration / Front-end Quality Reviews. None of these ever carries a credential.

/// <summary>
/// Status of the transient authenticated API context for a review, separate from the proxy listener state (<see cref="LocalHttpsProxyState"/>).
/// The proxy can be Listening while the context is Expired or WaitingForAuthenticatedTraffic. No credential value is ever represented here.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuthenticatedApiContextStatus
{
    /// <summary>No authenticated automation configured for the environment (ManualOnly), or the method is not proxy-based.</summary>
    NotApplicable,
    /// <summary>Proxy method selected but no context has been captured yet.</summary>
    WaitingForAuthenticatedTraffic,
    /// <summary>A valid, non-expired in-memory context exists and reviews may execute authenticated API checks.</summary>
    Available,
    /// <summary>A context existed but its credential expired; it has been wiped. The proxy may still be listening for a fresh one.</summary>
    Expired,
    /// <summary>The environment/target configuration changed so any prior context no longer applies.</summary>
    Stale
}

/// <summary>How a single review check was executed. Recorded as safe provenance so reports distinguish public from authenticated results.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReviewExecutionMode
{
    Public,
    AuthenticatedViaManagedEdgeCdp,
    AuthenticatedViaLocalHttpsProxy,
    /// <summary>An authenticated check that could not run because no authenticated context was available (never silently downgraded to public).</summary>
    AuthenticatedUnavailable,
    /// <summary>No authenticated automation (ManualOnly).</summary>
    ManualNotExecuted,
    /// <summary>2026-12-14: signed in by the common sign-in engine without a browser (Unattended per-API token or a service credential).</summary>
    AuthenticatedViaSignInEngine,
}

/// <summary>
/// Capability matrix a review resolves for the active Target Environment. Each surface is decided independently (never inferred from
/// another). Carries only non-secret status, the observed approved host and expiry; never a token.
/// </summary>
public sealed record AuthenticatedReviewCapabilities
{
    public AuthenticatedTestingMethod Method { get; init; } = AuthenticatedTestingMethod.ManagedEdgeCdp;
    public AuthenticatedApiContextStatus ContextStatus { get; init; } = AuthenticatedApiContextStatus.NotApplicable;
    public bool PublicApi { get; init; } = true;
    public bool AuthenticatedApi { get; init; }
    public bool AuthenticatedRest { get; init; }
    public bool AuthenticatedGraphQlQuery { get; init; }
    public bool AuthenticatedBrowserDom { get; init; }
    public bool AuthenticatedBrowserRuntime { get; init; }
    public string? ObservedHost { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    /// <summary>Non-secret, user-facing explanation of the current authenticated availability (e.g. why DOM checks are unavailable).</summary>
    public string Reason { get; init; } = "";
}

/// <summary>Identity a review passes so the backend can resolve the active environment's authenticated context. Never carries a token.</summary>
public sealed record AuthenticatedReviewIdentity(AuthenticatedTestingMethod Method, string? ProfileId, string? ContextFingerprint)
{
    /// <summary>2026-12-14 (common sign-in engine): the sign-in mode the tester chose for this run. Auto keeps the environment's method (the attended
    /// proxy); Unattended and ServiceCredential are signed in by the backend engine without a browser. Never switched during the run.</summary>
    public BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode SignIn { get; init; }
    /// <summary>The application (frontend) URL, so an unattended token is only for the application the unattended login is set up for.</summary>
    public string? TargetUrl { get; init; }
    public string? EnvironmentType { get; init; }
    /// <summary>The environment's approved API hosts (no secrets): where a headless credential may be sent.</summary>
    public List<string> ApprovedHosts { get; init; } = [];
    /// <summary>True when the engine signs in itself (Unattended or Service credential): no proxy session is needed.</summary>
    [JsonIgnore] public bool Headless => SignIn is BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.Unattended or BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.ServiceCredential;
}

/// <summary>Typed outcome of an authenticated API execution requested by a review. Distinguishes real HTTP results from auth-unavailable states so a review never silently downgrades.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuthenticatedExecutionStatus
{
    Executed,
    NoContext,
    Expired,
    Invalidated,
    OutOfScope,
    MethodNotProxy,
    Rejected
}

/// <summary>Result of a review-issued authenticated request: either an executed <see cref="AuthenticatedApiExecutionResult"/> or a typed reason it did not run. No credential, no headers, no body.</summary>
public sealed record AuthenticatedReviewExecutionOutcome
{
    public AuthenticatedExecutionStatus Status { get; init; }
    public ReviewExecutionMode Mode { get; init; } = ReviewExecutionMode.AuthenticatedUnavailable;
    public AuthenticatedApiExecutionResult? Result { get; init; }
    public string Message { get; init; } = "";
    public bool Executed => Status == AuthenticatedExecutionStatus.Executed && Result is not null;
}

// ── Observed calls: one browser request/response exchange as Endpoint Discovery's call inspector shows it ──────────────────────────
// Facts only (what was sent and received, how long it took, how big it was). Verdicts about a call — security, performance and
// personal data — belong to API Quality Review, which reads the same captured calls as "Seen in real use" evidence.
// Memory only: calls live in the running proxy session and are gone when it stops. Credential headers are always masked; values
// (bodies, query values) are kept only when the environment's "Show real values" switch was on when the call was captured.

/// <summary>Finds the captured calls of one endpoint in the running proxy session. Identity is (host, port, method, path[, GraphQL operation]).</summary>
public sealed record ObservedCallQuery(string SessionId, string ProfileId, string ContextFingerprint, string Host, int Port, string Method, string Path, string? OperationName = null);

/// <summary>Turns real values on or off for the running proxy session. Off wipes every value already captured, immediately.</summary>
public sealed record ObservedCallValuesRequest(string SessionId, string ProfileId, string ContextFingerprint, bool ShowValues);

public sealed record ObservedCallValuesState(bool ShowValues, string Message);

/// <summary>Every call of a proxy session (most recent first), for API Quality Review's "Seen in real use" evidence.</summary>
public sealed record ObservedCallsSnapshot
{
    public bool SessionActive { get; init; }
    public bool ShowValues { get; init; }
    public List<ObservedCall> Calls { get; init; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObservedBodyKind { None, Json, Text, Binary, NotCaptured }

/// <summary>One name/value pair (header or query parameter). <see cref="Masked"/> = the value is hidden: a secret, or values are off.</summary>
public sealed record ObservedField(string Name, string Value, bool Masked = false);

/// <summary>A captured body. <see cref="Text"/> is either the real (secret-masked) content or, with values off, its structure only.</summary>
public sealed record ObservedBody
{
    public ObservedBodyKind Kind { get; init; }
    public string? MediaType { get; init; }
    /// <summary>Pretty-printed JSON / text with secrets masked (values on), or the structure with every value replaced by its type (values off).</summary>
    public string? Text { get; init; }
    public bool ValuesShown { get; init; }
    /// <summary>The view stops before the end of the body (size limit).</summary>
    public bool Truncated { get; init; }
    /// <summary>JSON declared and checked: false = the body is not valid JSON. Null when not JSON or not fully captured.</summary>
    public bool? JsonValid { get; init; }
    /// <summary>Plain-language note for the tester, e.g. why a body is not shown.</summary>
    public string? Note { get; init; }
    /// <summary>Items of a top-level array, or fields of a top-level object.</summary>
    public int? TopLevelCount { get; init; }
    /// <summary>All values in the document (leaf count), a rough measure of how much data came back.</summary>
    public int? ValueCount { get; init; }
}

/// <summary>What the GraphQL server answered: whether data came back and the errors it reported (codes always; messages only with values on).</summary>
public sealed record ObservedGraphQlResult(bool HasData, int ErrorCount, List<string> ErrorCodes, List<string> ErrorMessages);

/// <summary>Timing of one call as the proxy measured it, in milliseconds. Null = the phase could not be measured.</summary>
public sealed record ObservedCallTiming
{
    /// <summary>True when the call used a connection that was already open (no connect/TLS cost on this call).</summary>
    public bool ConnectionReused { get; init; }
    /// <summary>TCP connect + TLS handshake to the server (first call on a new connection only).</summary>
    public double? ConnectMs { get; init; }
    /// <summary>Sending the request (head + body) to the server.</summary>
    public double? SendMs { get; init; }
    /// <summary>Waiting for the server: request sent → first response byte (time to first byte).</summary>
    public double? WaitMs { get; init; }
    /// <summary>Receiving the response body.</summary>
    public double? DownloadMs { get; init; }
    /// <summary>Request received from the browser → last response byte relayed back.</summary>
    public double TotalMs { get; init; }
}

/// <summary>Sizes of one call in bytes. "Wire" = as transferred (possibly compressed); "decoded" = after decompression.</summary>
public sealed record ObservedCallSizes
{
    public long RequestHeaderBytes { get; init; }
    public long RequestBodyBytes { get; init; }
    public long ResponseHeaderBytes { get; init; }
    public long ResponseBodyWireBytes { get; init; }
    /// <summary>Decompressed body size; null when the body was compressed and too large to decompress fully.</summary>
    public long? ResponseBodyDecodedBytes { get; init; }
    /// <summary>Content-Length the server declared (null = not declared, e.g. chunked).</summary>
    public long? DeclaredContentLength { get; init; }
    /// <summary>gzip, br, deflate … (null = not compressed).</summary>
    public string? ContentEncoding { get; init; }
    public bool Chunked { get; init; }
}

/// <summary>
/// Where personal data was found in a call: the kind (national identity number, email, name …), where (URL, request body, response
/// body …) and the field path. Never the value. Feeds API Quality Review's GDPR checks.
/// </summary>
public sealed record ObservedPersonalData(string Kind, string Location, string? FieldPath, int Count, bool SpecialCategory);

/// <summary>How the APPLICATION itself treated a field's value (BirkNext's own masking is separate and never counted here).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FieldProtection
{
    /// <summary>The real value was sent as is.</summary>
    Clear,
    /// <summary>The app masked the value (e.g. "123456*****", "[REDACTED]").</summary>
    MaskedByApp,
    /// <summary>The app sent a hash instead of the value.</summary>
    HashedByApp,
    /// <summary>A personal field carries an opaque id (e.g. a GUID) instead of the value.</summary>
    PseudonymisedId,
    /// <summary>The field was present but empty or null.</summary>
    Empty,
}

/// <summary>One field (REST or GraphQL, request or response) that is personal or that the app protected, and how. Never the value.</summary>
public sealed record ObservedFieldProtection(string Location, string FieldPath, string? Kind, FieldProtection Protection, int Count);

/// <summary>Database-load evidence of a response: how much data and how deep, and whether the request asked for a page of it.</summary>
public sealed record ObservedDataShape
{
    public int MaxDepth { get; init; }
    public int LargestArrayCount { get; init; }
    public string? LargestArrayPath { get; init; }
    /// <summary>Paging parameters the request sent (query string, JSON body or GraphQL arguments): page, limit, offset, first, after …</summary>
    public List<string> PagingParameters { get; init; } = [];
    /// <summary>
    /// Totals the response declares next to a list (totalCount, total, antall …) and the list's actual length. A total larger than the list
    /// without paging can reveal that items exist which the user may not see (e.g. hidden persons).
    /// </summary>
    public List<ObservedDeclaredTotal> DeclaredTotals { get; init; } = [];
}

public sealed record ObservedDeclaredTotal(string TotalPath, long Total, string ListPath, int ListCount);

/// <summary>
/// Sends an edited copy of a captured call again with the tester's own signed-in session (through the same memory-only credential the
/// proxy observed). Read-only only: REST GET/HEAD, or one GraphQL query (variables allowed). Approved hosts of the environment only.
/// </summary>
public sealed record ObservedCallResendRequest(string SessionId, string ProfileId, string ContextFingerprint, string Method, string Url,
    string? GraphQlQuery = null, string? GraphQlVariablesJson = null, string? GraphQlOperationName = null);

public sealed record ObservedCallResendResult(bool Sent, string Message, ObservedCall? Call = null);

public sealed record ObservedCall
{
    public string Id { get; init; } = "";
    public DateTimeOffset ObservedAt { get; init; }
    /// <summary>Values (bodies, query values, GraphQL variables and error messages) are kept for this call.</summary>
    public bool ValuesShown { get; init; }
    public RequestProvenance Provenance { get; init; } = RequestProvenance.Unknown;
    /// <summary>Sent by the tester with "Resend with changes" — not real application traffic (API Quality Review ignores it).</summary>
    public bool Resent { get; init; }
    /// <summary>One-way reference to the signed-in user who made the call (from the token; never the token or a name). Null = no sign-in sent.
    /// Lets a tester compare the same search made by two users (e.g. with and without access).</summary>
    public string? SignedInAs { get; init; }
    /// <summary>Role names in the sign-in (JWT roles/role claims). Names only; for authorization testing ("only Saksbehandler, yet admin data").</summary>
    public List<string> SignedInRoles { get; init; } = [];
    /// <summary>Scope names in the sign-in (scp/scope claims).</summary>
    public List<string> SignedInScopes { get; init; } = [];
    /// <summary>How many group ids the sign-in carries (the ids are never shown).</summary>
    public int SignedInGroupCount { get; init; }

    // Request
    public string Method { get; init; } = "";
    public string Host { get; init; } = "";
    public int Port { get; init; } = 443;
    public string Path { get; init; } = "";
    /// <summary>Full URL as shown: query values masked when values are off; secret parameters always masked.</summary>
    public string Url { get; init; } = "";
    public string HttpVersion { get; init; } = "HTTP/1.1";
    public List<ObservedField> QueryParameters { get; init; } = [];
    public List<ObservedField> RequestHeaders { get; init; } = [];
    public ObservedBody? RequestBody { get; init; }
    public bool BearerSent { get; init; }
    public GraphQlOperationType GraphQlOperationType { get; init; }
    public string? GraphQlOperationName { get; init; }
    /// <summary>The GraphQL operation document: as sent (secrets masked) with values on; with every literal value redacted otherwise.</summary>
    public string? GraphQlQuery { get; init; }
    /// <summary>The GraphQL variables (a JSON view, masked like any body).</summary>
    public ObservedBody? GraphQlVariables { get; init; }
    /// <summary>Page that made the call (Referer path only).</summary>
    public string? PagePath { get; init; }

    // Response
    public int StatusCode { get; init; }
    public string? ReasonPhrase { get; init; }
    public List<ObservedField> ResponseHeaders { get; init; } = [];
    public ObservedBody? ResponseBody { get; init; }
    public ObservedGraphQlResult? GraphQl { get; init; }

    public ObservedCallTiming Timing { get; init; } = new();
    public ObservedCallSizes Sizes { get; init; } = new();

    // Evidence for API Quality Review's verdicts: names and paths only, never values.
    /// <summary>Internal-detail leak indicators found in the response body (stack trace, SQL, file path …).</summary>
    public List<string> LeakIndicators { get; init; } = [];
    /// <summary>Paths where a credential-like value (JWT, password/secret/token field) appeared in a body. Masked everywhere.</summary>
    public List<string> SecretFieldPaths { get; init; } = [];
    public List<ObservedPersonalData> PersonalData { get; init; } = [];
    /// <summary>Personal or app-protected fields of request and response bodies, and how the app treated each one.</summary>
    public List<ObservedFieldProtection> FieldProtections { get; init; } = [];
    /// <summary>Response data shape for database-load checks (null when the response was not JSON).</summary>
    public ObservedDataShape? ResponseShape { get; init; }
    public List<BirkNext.RuntimeSecurity.CookieObservation> Cookies { get; init; } = [];
    /// <summary>Set when the answer came from something in front of the API (firewall/WAF block, gateway error, a web page instead of data).</summary>
    public ObservedGatewayAnswer? AnsweredBy { get; init; }
}

/// <summary>Who answered when it was not the API. <paramref name="Kind"/>: Blocked, GatewayError or NotTheApi. <paramref name="References"/>
/// are tracking ids (x-azure-ref, cf-ray, …) the platform team can look up in the firewall/gateway log.</summary>
public sealed record ObservedGatewayAnswer(string Kind, string Who, string Summary, List<string> Evidence, List<string> References, string Hint);

/// <summary>2026-12-10 (user: «cant we add these to this flow?»): whether the dedicated browser has signed in to one API of the application.
/// Applications such as M2LB use one Entra sign-in per API, and the dedicated browser only gets it when the application calls that API.</summary>
public enum ApiSignInState { SignedIn, Expired, NotSignedIn, Refused, NoSignInNeeded }

/// <summary>One API of the application as the dedicated browser's session sees it. Never a token. <see cref="Page"/> is where the application
/// was seen calling it (or a likely page), so the tester knows what to open in the signed-in tab.</summary>
public sealed record ApiSignInArea(string Name, string Path, ApiSignInState State, DateTimeOffset? SeenAt, DateTimeOffset? RefusedAt, string? Page, string Advice)
{
    /// <summary>The operations of this API, most used first: GraphQL operation names or «METHOD /path», from the session and Endpoint Discovery.</summary>
    public List<ApiSignInOperation> Operations { get; init; } = [];
    /// <summary>What the tester does in the application so it calls this API («On /person: search (searchBarn)»); null when nothing is known.</summary>
    public string? Action { get; init; }
    /// <summary>2026-12-13 (user: «In the older version we had /person in Check sign-ins»): the application is known to call this API, but the
    /// dedicated browser has not called it in this environment context yet. Shown as «Not used yet»; the state stays NotSignedIn.</summary>
    public bool NotUsedYet { get; init; }
    /// <summary>Where BirkNext knows the API from when it was not used yet: «the application's API areas», «saved real calls», «an earlier session».</summary>
    public string? KnownFrom { get; init; }
    /// <summary>2026-12-14 (no guessed pages): the application's page that signs in to this API, read from the imported source («/person/{id}»);
    /// null when no page is known — then it cannot be signed in attended.</summary>
    public string? SignInRoute { get; init; }
    /// <summary>For a <see cref="SignInRoute"/> with a parameter: the page to search on, whose first hit opens it («/person»).</summary>
    public string? SearchRoute { get; init; }
    /// <summary>The other APIs the same page signs in to («Hendelse», «Tjeneste»): one page opened signs them all in.</summary>
    public List<string> AlsoSignsIn { get; init; } = [];
}

/// <summary>
/// 2026-12-10 (user: «confusing -- it didnt say search»): what the tester does in the application so it calls an API, in plain words —
/// «On /person: search» — read from the operation names (search…/søk… → search, list…/all… → open a list, get…/hent… → open one item).
/// The operation that a plain action calls is preferred (SearchBarn before GetBarn); its name is given as a note, not as the instruction.
/// </summary>
public static class ApiSignInActions
{
    public static string Verb(string operation)
    {
        var name = operation.Contains(' ') ? operation[(operation.LastIndexOf('/') + 1)..] : operation; // «GET /api/x/v1/list» → «list»
        var lower = name.ToLowerInvariant();
        return lower.StartsWith("search") || lower.StartsWith("sok") || lower.StartsWith("søk") || lower.StartsWith("find") ? "search"
            : lower.StartsWith("list") || lower.StartsWith("all") || lower.Contains("list") ? "open a list"
            : lower.StartsWith("get") || lower.StartsWith("hent") || lower.StartsWith("read") ? "open one item"
            : "use the page";
    }

    /// <summary>The operation to act on: a search first, then a list, then one item, then the most used.</summary>
    public static ApiSignInOperation? Pick(IReadOnlyList<ApiSignInOperation> ops) =>
        ops.Select((o, i) => (o, i)).OrderBy(x => Verb(x.o.Name) switch { "search" => 0, "open a list" => 1, "open one item" => 2, _ => 3 }).ThenBy(x => x.i)
            .Select(x => x.o).FirstOrDefault();

    /// <summary>«On /person: search — the application then calls SearchBarn»; null without operations.</summary>
    public static string? Text(IReadOnlyList<ApiSignInOperation> ops, string? page)
    {
        if (Pick(ops) is not { } op) return null;
        var on = (op.Page ?? ops.Select(o => o.Page).FirstOrDefault(p => p is not null) ?? page) is { } p && Uri.TryCreate(p, UriKind.Absolute, out var u) ? $"On {u.AbsolutePath}: " : "";
        return $"{on}{Verb(op.Name)} — the application then calls {op.Name}";
    }
}

/// <summary>One operation of an API as the dedicated browser's session saw it (<see cref="Calls"/> = 0: known only from Endpoint Discovery).</summary>
public sealed record ApiSignInOperation(string Name, string? Page, int Calls);

/// <summary>
/// 2026-12-10 (user: «use review real calls to manipulate the calls and save … select which calls to save … search and filters»; «Request +
/// response»; «We also need to delete and delete all»): a real call kept on this PC (App_Data, never pushed), with its request and response,
/// so it can be run again and compared. The sign-in is never kept: a saved call is always sent with the current sign-in.
/// </summary>
public sealed record SavedCall
{
    public string Id { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public string Name { get; init; } = "";
    public List<string> Tags { get; init; } = [];
    public string? Note { get; init; }
    public DateTimeOffset SavedAt { get; init; }
    /// <summary>Saved from «Edit and resend» (a changed copy), not as the application sent it.</summary>
    public bool Edited { get; init; }
    /// <summary>The call as captured: request and response (values as they were shown when it was saved).</summary>
    public ObservedCall Call { get; init; } = new();
    /// <summary>The newest «Run again», kept so the comparison survives a reload; null = never run again.</summary>
    public ObservedCall? LastRun { get; init; }
    /// <summary>2026-12-10: «REST» or «GraphQL», set when saved (<see cref="RealCallGrouping"/>).</summary>
    public string? Group { get; init; }
    /// <summary>The sub-group inside <see cref="Group"/>: «Autorisasjon › users» for REST, «Person» for GraphQL. The tester can rename it.</summary>
    public string? SubGroup { get; init; }
}

/// <summary>Save the chosen captured calls of the running proxy session (by call id; resent calls included).</summary>
public sealed record SaveCallsRequest(string SessionId, string ProfileId, string ContextFingerprint, List<string> CallIds, List<string>? Tags = null);

public sealed record SaveCallsResult(int Saved, string Message, List<SavedCall> Calls);

/// <summary>Rename, tag or annotate a saved call.</summary>
public sealed record SavedCallUpdate(string Name, List<string> Tags, string? Note, string? SubGroup = null);

/// <summary>«Run again» on saved calls: sent read-only with the current sign-in of the running proxy session.</summary>
public sealed record SavedCallRunRequest(string SessionId, string ProfileId, string ContextFingerprint);

/// <summary>
/// 2026-12-10 (user: «create groups graphql and rest api and under each group a sub group — like users for rest api … I see a lot of noise … when we
/// save, it should save with group structure»): how Review real calls groups calls, and which calls are noise (the app's own static files).
/// Shared, so the backend stores the same group the page shows.
/// </summary>
public static class RealCallGrouping
{
    public const string Rest = "REST";
    public const string GraphQl = "GraphQL";

    private static readonly string[] StaticExtensions =
        [".wasm", ".dll", ".pdb", ".dat", ".js", ".mjs", ".css", ".map", ".woff", ".woff2", ".ttf", ".otf", ".eot", ".png", ".jpg", ".jpeg", ".gif",
         ".svg", ".ico", ".webp", ".avif", ".br", ".gz", ".html", ".htm", ".txt", ".webmanifest", ".xml"];

    private static string PathOnly(string? pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return "/";
        var path = Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.AbsolutePath : pathOrUrl.Split('?', '#')[0];
        return path.Length == 0 ? "/" : path;
    }

    /// <summary>The application's own files, not API calls: framework and content files (.wasm, .js, fonts, images …), appsettings*.json and the page itself.</summary>
    public static bool IsNoise(ObservedCall call)
    {
        if (call.GraphQlOperationType != GraphQlOperationType.None) return false;
        // The same rule as Seen in real use: what Endpoint Discovery files under Shared / background, and page documents (HTML), are not API calls.
        if (NetworkEvidencePolicy.Classify(call.Path, call.Provenance) != NetworkResourceKind.Unknown) return true;
        if (call.ResponseHeaders.Any(h => h.Name.Equals("content-type", StringComparison.OrdinalIgnoreCase) && h.Value.Contains("text/html", StringComparison.OrdinalIgnoreCase))) return true;
        var path = PathOnly(call.Path).ToLowerInvariant();
        if (path is "/" or "/favicon.ico" || path.StartsWith("/_framework/", StringComparison.Ordinal) || path.StartsWith("/_content/", StringComparison.Ordinal)
            || path.StartsWith("/_blazor", StringComparison.Ordinal) || path.StartsWith("/css/", StringComparison.Ordinal) || path.StartsWith("/js/", StringComparison.Ordinal)
            || path.StartsWith("/lib/", StringComparison.Ordinal) || path.StartsWith("/fonts/", StringComparison.Ordinal) || path.StartsWith("/images/", StringComparison.Ordinal))
            return true;
        var file = path[(path.LastIndexOf('/') + 1)..];
        if (file.StartsWith("appsettings", StringComparison.Ordinal) && file.EndsWith(".json", StringComparison.Ordinal)) return true;
        if (file is "manifest.json" or "service-worker-assets.js" or "blazor.boot.json") return true;
        return StaticExtensions.Any(e => file.EndsWith(e, StringComparison.Ordinal));
    }

    /// <summary>«/api/autorisasjon» for «/api/autorisasjon/v1/users/…»; the first segment when the path does not start with /api.</summary>
    public static string? ApiArea(string? pathOrUrl)
    {
        var segments = PathOnly(pathOrUrl).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;
        return segments.Length >= 2 && string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase)
            ? $"/api/{segments[1].ToLowerInvariant()}" : $"/{segments[0].ToLowerInvariant()}";
    }

    /// <summary>«Autorisasjon» for «/api/autorisasjon».</summary>
    public static string ApiName(string? area)
    {
        var last = (area ?? "").TrimEnd('/').Split('/').LastOrDefault() ?? "";
        return last.Length == 0 ? "Other" : char.ToUpperInvariant(last[0]) + last[1..];
    }

    /// <summary>An id-like path segment: a GUID, a number, a long hex or token, or a BirkId (B022-0059).</summary>
    public static bool IsId(string segment) =>
        Guid.TryParse(segment, out _) || segment.All(char.IsDigit)
        || segment.Length >= 16 && segment.All(c => char.IsAsciiHexDigit(c) || c == '-')
        || System.Text.RegularExpressions.Regex.IsMatch(segment, @"^[A-Za-z]\d{3}-\d{4}$")
        || segment.StartsWith('{') && segment.EndsWith('}');

    private static bool IsVersion(string segment) => System.Text.RegularExpressions.Regex.IsMatch(segment, @"^v\d+(\.\d+)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>The path with every id replaced by {id}: «/api/autorisasjon/v1/users/{id}/barn».</summary>
    public static string Template(string? pathOrUrl) =>
        "/" + string.Join('/', PathOnly(pathOrUrl).Split('/', StringSplitOptions.RemoveEmptyEntries).Select(s => IsId(s) ? "{id}" : s));

    /// <summary>The group (REST or GraphQL) and the sub-group: the API and, for REST, its first resource («Autorisasjon › users»).</summary>
    public static (string Group, string SubGroup) For(ObservedCall call)
    {
        var area = ApiArea(call.Path);
        var api = ApiName(area);
        if (call.GraphQlOperationType != GraphQlOperationType.None) return (GraphQl, api);
        var segments = PathOnly(call.Path).Split('/', StringSplitOptions.RemoveEmptyEntries);
        var skip = segments.Length >= 2 && string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        var resource = segments.Skip(skip).FirstOrDefault(s => !IsVersion(s) && !IsId(s));
        return (Rest, resource is null ? api : $"{api} › {resource}");
    }

    /// <summary>Calls that are the same request (method, path template and GraphQL operation): shown once, newest first.</summary>
    public static string SameRequestKey(ObservedCall call) => $"{call.Method} {Template(call.Path)} {call.GraphQlOperationName}";
}

/// <summary>
/// 2026-12-10 (audit: «can Performance Test Review reuse AQR → Real calls»): one percentile rule for observed latency, used by the Call
/// inspector (Real calls) and Performance Test Review (observed p50/p95 per operation, a single-user browser baseline — never a load result).
/// Nearest-rank on the sorted values.
/// </summary>
public static class ObservedLatency
{
    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        var rank = (int)Math.Ceiling(p / 100.0 * sorted.Count) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Count - 1)];
    }

    /// <summary>Median and p95 of the durations (null when there are none).</summary>
    public static (double P50, double P95, int Count)? Of(IEnumerable<double> durations)
    {
        var sorted = durations.Where(d => d >= 0 && !double.IsNaN(d)).OrderBy(d => d).ToList();
        return sorted.Count == 0 ? null : (Percentile(sorted, 50), Percentile(sorted, 95), sorted.Count);
    }

    /// <summary>«p50 120 ms · p95 340 ms (n 15)».</summary>
    public static string Text(double p50, double p95, int count) => $"p50 {Ms(p50)} · p95 {Ms(p95)} (n {count})";

    public static string Ms(double ms) => ms >= 1000
        ? (ms / 1000).ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + " s"
        : ms.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms";
}
