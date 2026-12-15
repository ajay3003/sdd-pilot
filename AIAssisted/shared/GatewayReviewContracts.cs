using System.Text.Json.Serialization;

namespace BirkNext.GatewayReview;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-14 (test lead: «the M2LB Proxy is the most critical component: the single entry between frontend and backend services … don't rely only
// on a green pipeline; smoke test in QA after a Proxy change»): Gateway Review — the project's reverse proxy or API gateway as the source configures
// it (routes, clusters, policies, transforms, timeouts, health, CORS), live checks against a chosen non-production Target Environment, and the
// seeded «Proxy røyktest». YARP is reviewed; Azure API Management and nginx are detected and said «detected, not reviewed». Production is never
// shown or called: hidden server-side, and an unknown environment counts as production (the user's standing rule).
// Design and the M2LB mapping: AIAssisted/docs/testing/gateway-review-2026-12-14.md. Pure contracts and rules: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The gateway products Gateway Review knows. Only <see cref="Yarp"/> is reviewed today.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayKind { Yarp, AzureApiManagement, Nginx }

/// <summary>One fact's place in the source: a repository-relative file and a 1-based line (0 = the whole file).</summary>
public sealed record GatewayEvidence(string File, int Line, string Fact)
{
    /// <summary>«src/Proxy/appsettings.json:12».</summary>
    public string Text => Line > 0 ? $"{File}:{Line}" : File;
}

/// <summary>A gateway found in the source. <see cref="Reviewed"/> false = detected, not reviewed (the product is not supported yet).</summary>
/// <param name="Name">The project's own name for it («M2LB Proxy»).</param>
/// <param name="Project">The project folder or .csproj that holds it, when known.</param>
public sealed record GatewayDetection(GatewayKind Kind, string Name, bool Reviewed, string? Project, IReadOnlyList<GatewayEvidence> Evidence, string? NotReviewedReason = null)
{
    public string Product => GatewayNames.Product(Kind);
    /// <summary>«M2LB Proxy (YARP)».</summary>
    public string DisplayName => $"{Name} ({Product})";
}

/// <summary>Where Gateway Review shows an environment. Production and Unknown are never shown or called.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayEnvironmentKind { Default, Local, Dev, Test, QA, Production, Unknown }

public sealed record GatewayDestination(string Name, string Address, GatewayEvidence Evidence)
{
    public bool Http => Address.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
    public string? Host => Uri.TryCreate(Address, UriKind.Absolute, out var u) ? u.Host : null;
}

/// <summary>What a transform does: path, header, forwarded (X-Forwarded-*), correlation (a trace / correlation id header) or other.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayTransformKind { Path, Header, Forwarded, Correlation, Other }

public sealed record GatewayTransform(GatewayTransformKind Kind, string Text, GatewayEvidence Evidence);

/// <summary>A cluster's health checks: active (the gateway probes the destination) and passive (it watches real traffic).</summary>
public sealed record GatewayHealthCheck(bool Active, bool Passive, string? Path, string? Interval, string? Policy);

/// <summary>A CORS policy as the source defines it (code or configuration).</summary>
public sealed record GatewayCorsPolicy(string Name, bool AnyOrigin, bool AllowCredentials, IReadOnlyList<string> Origins, GatewayEvidence Evidence);

/// <summary>
/// One route of one environment, with its cluster's settings merged in: what it matches, where it sends the call, who may call it (the
/// authorization policy) and how it is protected (timeouts, health checks, rate limiting, CORS, request size). Every fact has evidence.
/// </summary>
public sealed record GatewayRoute
{
    public string RouteId { get; init; } = "";
    /// <summary>The environment as the source names it («QA», «Development»); «Default» = the base configuration (appsettings.json).</summary>
    public string Environment { get; init; } = "";
    public string? Path { get; init; }
    public IReadOnlyList<string> Methods { get; init; } = [];
    public IReadOnlyList<string> Hosts { get; init; } = [];
    public string? ClusterId { get; init; }
    public IReadOnlyList<GatewayDestination> Destinations { get; init; } = [];
    /// <summary>The route's AuthorizationPolicy: a policy name, «default», «anonymous», or null (none set: the fallback policy decides).</summary>
    public string? AuthorizationPolicy { get; init; }
    public string? CorsPolicy { get; init; }
    public string? RateLimiterPolicy { get; init; }
    /// <summary>A route timeout (Timeout) or timeout policy (TimeoutPolicy), or the cluster's ActivityTimeout; null = none configured.</summary>
    public string? Timeout { get; init; }
    /// <summary>2026-12-14 (Resilience): the route's own Timeout as written («00:00:30»), apart from <see cref="Timeout"/>'s fallbacks.</summary>
    public string? RouteTimeout { get; init; }
    /// <summary>2026-12-14 (Resilience): a named request-timeout policy (TimeoutPolicy); its value is set in code.</summary>
    public string? TimeoutPolicy { get; init; }
    /// <summary>2026-12-14 (Resilience): the cluster's HttpRequest:ActivityTimeout («00:01:00»); null = YARP's default (100 s).</summary>
    public string? ActivityTimeout { get; init; }
    public string? Retries { get; init; }
    public int? Order { get; init; }
    public long? MaxRequestBodySize { get; init; }
    public IReadOnlyList<GatewayTransform> Transforms { get; init; } = [];
    public GatewayHealthCheck? Health { get; init; }
    public string? SessionAffinity { get; init; }
    public string? LoadBalancing { get; init; }
    /// <summary>The API area (Target Environments › API areas) the route's path belongs to, its name, the service and the sign-in kind.</summary>
    public string? ApiArea { get; init; }
    public string? ApiAreaName { get; init; }
    public string? Service { get; init; }
    public string? AreaSignIn { get; init; }
    public string? AreaRole { get; init; }
    public IReadOnlyList<GatewayEvidence> Evidence { get; init; } = [];

    /// <summary>YARP's «anonymous» policy: the route says on purpose that no sign-in is needed.</summary>
    [JsonIgnore] public bool ExplicitlyAnonymous => string.Equals(AuthorizationPolicy, "anonymous", StringComparison.OrdinalIgnoreCase);
    /// <summary>The route takes every path at the root («{**catch-all}» or «/{**rest}»).</summary>
    [JsonIgnore] public bool CatchAll => GatewayPaths.IsCatchAll(Path);
    /// <summary>The literal part of the path before the first parameter («/api/person/» of «/api/person/{**rest}»).</summary>
    [JsonIgnore] public string Prefix => GatewayPaths.Prefix(Path);
    [JsonIgnore] public string MethodsText => Methods.Count == 0 ? "Any method" : string.Join(", ", Methods);
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayFindingSeverity { Info, Attention }

/// <summary>An honest observation about a route or the gateway; <see cref="GatewayFindingSeverity.Attention"/> only when it is clearly worth a look.</summary>
/// <param name="Rule">The rule id (<see cref="GatewayFindingRules"/>).</param>
public sealed record GatewayFinding(string Id, string Rule, GatewayFindingSeverity Severity, string Environment, string? RouteId, string Title, string Detail, IReadOnlyList<GatewayEvidence> Evidence);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayChangeKind { Added, Removed, PolicyChanged, DestinationChanged, PathChanged }

/// <summary>A route that changed since the previous import. <see cref="Attention"/>: a looser policy, a removed policy or a new route without one.</summary>
public sealed record GatewayChange(GatewayChangeKind Kind, string Environment, string RouteId, string? Before, string? After, bool Attention, string Text);

/// <summary>What the gateway's code (Program.cs and friends) configures beside the routes: authorization, correlation, security headers, CORS,
/// rate limiting and timeouts. Each list holds the names the code uses; evidence says where.</summary>
public sealed record GatewayCodeFacts
{
    /// <summary>Authorization policies the code defines (AddPolicy("…")).</summary>
    public IReadOnlyList<string> Policies { get; init; } = [];
    /// <summary>A FallbackPolicy is set: routes without a policy still require sign-in.</summary>
    public bool FallbackRequiresSignIn { get; init; }
    /// <summary>The correlation / trace id header the gateway reads, adds or forwards («X-Correlation-ID»); null = none found.</summary>
    public string? CorrelationHeader { get; init; }
    /// <summary>The code returns the correlation header on the response.</summary>
    public bool CorrelationReturned { get; init; }
    /// <summary>The code forwards the correlation header to the services (a transform or middleware).</summary>
    public bool CorrelationForwarded { get; init; }
    /// <summary>Response security headers the code sets («X-Content-Type-Options», «Strict-Transport-Security» …).</summary>
    public IReadOnlyList<string> SecurityHeaders { get; init; } = [];
    public IReadOnlyList<GatewayCorsPolicy> CorsPolicies { get; init; } = [];
    public IReadOnlyList<string> RateLimiterPolicies { get; init; } = [];
    public IReadOnlyList<string> TimeoutPolicies { get; init; } = [];
    /// <summary>The gateway's code replaces the caller's correlation id with its own (anti-spoofing): the check expects an id back, not the same one.</summary>
    public bool CorrelationReplacesCaller { get; init; }
    /// <summary>A timeout every route gets from the code (request-timeouts default policy); null = none found.</summary>
    public string? DefaultTimeout { get; init; }
    /// <summary>The project's package and project references (M2LB.Common …): a story that changes one of them changes the gateway too.</summary>
    public IReadOnlyList<string> Packages { get; init; } = [];
    public IReadOnlyList<GatewayEvidence> Evidence { get; init; } = [];
}

/// <summary>
/// The gateway as Source Analysis read it at import (kept on the snapshot: the archive itself is never stored, so Gateway Review reads this).
/// Production and unknown environments are never kept — only their count. Null on a snapshot analysed before Gateway Review existed.
/// </summary>
/// <param name="Paths">The gateway project's folder(s), for the story closure check.</param>
public sealed record GatewaySourceEvidence(int Version, GatewayDetection? Gateway, IReadOnlyList<GatewayDetection> NotReviewed, IReadOnlyList<GatewayRoute> Routes,
    IReadOnlyList<string> Environments, int HiddenEnvironments, GatewayCodeFacts Code, IReadOnlyList<string> Paths)
{
    public const int CurrentVersion = 1;
}

/// <summary>The states of a review. Reviewed: routes read; NotReviewed: a gateway is there but not supported; NoGateway; NoSource.</summary>
public static class GatewayReviewStates
{
    public const string Reviewed = "Reviewed", NotReviewed = "NotReviewed", NoGateway = "NoGateway", NoSource = "NoSource";
}

/// <summary>Gateway Review → Routes: the reviewed gateway (or why there is none), its routes per shown environment, findings and changes.</summary>
public sealed record GatewayReviewResult
{
    public string State { get; init; } = GatewayReviewStates.NoSource;
    public string? StateReason { get; init; }
    public GatewayDetection? Gateway { get; init; }
    /// <summary>Gateways found that are not reviewed («detected, not reviewed»), e.g. Azure API Management in Terraform.</summary>
    public IReadOnlyList<GatewayDetection> NotReviewed { get; init; } = [];
    /// <summary>The shown environments, in order (never production or unknown).</summary>
    public IReadOnlyList<string> Environments { get; init; } = [];
    /// <summary>How many environments the source configures that are hidden (production, or a name Gateway Review cannot place).</summary>
    public int HiddenEnvironments { get; init; }
    public IReadOnlyList<GatewayRoute> Routes { get; init; } = [];
    public IReadOnlyList<GatewayFinding> Findings { get; init; } = [];
    public IReadOnlyList<GatewayChange> Changes { get; init; } = [];
    public GatewayCodeFacts Code { get; init; } = new();
    public Guid? SnapshotId { get; init; }
    public string? ArchiveName { get; init; }
    public DateTimeOffset? AnalyzedAt { get; init; }
    /// <summary>The previous import of the same source the changes are against; null = this is the first.</summary>
    public Guid? PreviousSnapshotId { get; init; }
    public DateTimeOffset? PreviousAnalyzedAt { get; init; }
    /// <summary>2026-12-15 (G-WAF): the shared «public route without its own firewall policy» check over the project's newest imported
    /// infrastructure source (BirkNext.SourceDomains.PublicRouteFirewall, the same analyser Infrastructure Review runs). Null = not run.</summary>
    public BirkNext.SourceDomains.PublicRouteFirewallResult? Firewall { get; init; }
}

/// <summary>One importable snapshot the review can read.</summary>
public sealed record GatewayReviewSource(Guid Id, string ArchiveName, DateTimeOffset AnalyzedAt, string? Repository, bool HasGateway);
public sealed record GatewayReviewSources(bool SourceAnalysisEnabled, IReadOnlyList<GatewayReviewSource> Snapshots, Guid? DefaultSnapshotId);

// ── Checks (Tab 2) ──────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The live checks generated from the routes. Only safe requests (GET / HEAD / OPTIONS); nothing is changed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayCheckKind { Anonymous, SignedIn, AccessControl, UnknownPath, Correlation, SecurityHeaders, Latency, Robustness }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayCheckOutcome { Passed, Failed, Warning, NotRun }

/// <summary>One planned check: which route, what is sent and what is expected.</summary>
/// <param name="SignIn">How the call is signed in: «none», «area» (the API area's sign-in) or «own» (the tester's own sign-in).</param>
public sealed record GatewayCheck(string Id, GatewayCheckKind Kind, string? RouteId, string Method, string Path, string SignIn, string Expect, string? ApiArea = null);

/// <summary>The request a check sent and the answer, as the Call inspector shows it (secrets are never kept: the Authorization value is masked).</summary>
public sealed record GatewayCallEvidence(string Method, string Url, IReadOnlyDictionary<string, string> RequestHeaders, int? Status,
    IReadOnlyDictionary<string, string> ResponseHeaders, string? ResponseBody, double DurationMs, string? Error);

/// <summary>The result of one check.</summary>
public sealed record GatewayCheckResult(GatewayCheck Check, GatewayCheckOutcome Outcome, string Summary, IReadOnlyList<GatewayCallEvidence> Calls)
{
    /// <summary>Latency checks: the p50 / p95 of the calls in ms.</summary>
    public double? P50 { get; init; }
    public double? P95 { get; init; }
}

/// <summary>Run the checks: the Target Environment (never production), the routes' environment column, and the optional p95 threshold the tester sets.</summary>
/// <param name="EnvironmentType">The Target Environment's type (Local, Development, QA, Test …): anything else, and production, is refused.</param>
/// <param name="BaseUrl">The gateway's address in this environment (the REST base URL, else the target URL); every check calls this host only.</param>
/// <param name="ContextFingerprint">The Target Environment's proxy identity, for the attended sign-in.</param>
public sealed record GatewayCheckRunRequest(string EnvironmentId, string? EnvironmentName, string EnvironmentType, string BaseUrl, Guid? SnapshotId,
    string? RouteEnvironment, int? P95ThresholdMs, int? LatencySamples, string? ProjectKey, string? ContextFingerprint = null, string? TargetUrl = null);

/// <summary>A finished run (kept for «Record in testplans» and the closure check: the latest result per environment).</summary>
public sealed record GatewayCheckRun(string RunId, string EnvironmentId, string EnvironmentName, string BaseUrl, string RouteEnvironment, DateTimeOffset At,
    int? P95ThresholdMs, IReadOnlyList<GatewayCheckResult> Results, string? GatewayName, Guid? SnapshotId)
{
    public int Count(GatewayCheckOutcome o) => Results.Count(r => r.Outcome == o);
}

/// <summary>Why a run cannot start, from the server (production, no environment, no base URL, no routes). Null = it may start.</summary>
public sealed record GatewayCheckRefusal(string Reason);

// ── Frontend uses only the gateway ──────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayHostRole { Gateway, Frontend, Backend, ThirdParty }

/// <summary>One host the frontend called in the latest Frontend Quality Review capture.</summary>
public sealed record GatewayFrontendHost(string Host, GatewayHostRole Role, int Calls, int ApiCalls, string Example);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GatewayFrontendVerdict { Passed, Attention, NotChecked }

public sealed record GatewayFrontendReport(GatewayFrontendVerdict Verdict, string Summary, IReadOnlyList<GatewayFrontendHost> Hosts, DateTimeOffset? CapturedAt);

// ── Story closure hook ──────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>
/// 2026-12-14 — the shared contract facts for the Story closure check (Implementation Traceability): which source paths and packages make up the
/// gateway, its smoke testplan and the latest check result. A story that changes one of <see cref="Paths"/> or <see cref="Packages"/> changes the
/// gateway: <see cref="GatewayStoryImpact.For"/> says «run Proxy røyktest in QA». Read from GET api/gateway-review/contract-facts.
/// </summary>
public sealed record GatewayContractFacts(string GatewayName, GatewayKind Kind, IReadOnlyList<string> Paths, IReadOnlyList<string> Packages,
    string SmokePlanName, GatewayLatestCheck? LatestCheck);

/// <summary>The latest check run: when, which environment and the counts.</summary>
public sealed record GatewayLatestCheck(string RunId, string Environment, DateTimeOffset At, int Passed, int Failed, int Warnings, int NotRun)
{
    public string Verdict => Failed > 0 ? "Failed" : Warnings > 0 ? "Passed with warnings" : Passed > 0 ? "Passed" : "Not run";
}

/// <summary>What the closure check says about one story: whether it touches the gateway, why, and what to run.</summary>
public sealed record GatewayStoryImpactResult(bool TouchesGateway, IReadOnlyList<string> Reasons, string? Recommendation);

// ── Testplans (Tab 3) ───────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>One case in Gateway Review → Testplans: the checks it names, its latest result in the plan's current round, and what the shown run says.</summary>
public sealed record GatewayCheckedCaseView(string CaseId, string StableId, string Title, string? Priority, IReadOnlyList<string> Checks, BirkNext.TestPlanning.TestExecutionMethod Execution)
{
    public BirkNext.TestPlanning.ScenarioExecutionEvent? Recorded { get; init; }
    public BirkNext.TestPlanning.ReviewCaseVerdict? Now { get; init; }
}

public sealed record GatewayCheckedPlanView(Guid PlanId, string PlanName, string? SeedKey, bool Archived, string? Kind, IReadOnlyList<GatewayCheckedCaseView> Cases);

/// <summary>The testplans judged against one run (<paramref name="Run"/> null = no run yet in this environment).</summary>
public sealed record GatewayCheckedView(IReadOnlyList<GatewayCheckedPlanView> Plans, GatewayCheckRun? Run, string SmokePlanName);

/// <summary>«Record in testplans»: the verdicts of one stored run on the project's active plans (once per case and run).</summary>
public sealed record GatewayRecordRequest(string? ProjectKey, string RunId);

/// <summary>Story closure hook request: the paths and packages a story changes (and optionally which snapshot holds the gateway).</summary>
public sealed record GatewayStoryImpactRequest(IReadOnlyList<string>? Paths, IReadOnlyList<string>? Packages, Guid? SnapshotId = null);
