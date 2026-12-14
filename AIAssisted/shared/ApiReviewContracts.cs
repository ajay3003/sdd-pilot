using System.Text.Json.Serialization;
using BirkNext.LocalHttpsProxy;
using BirkNext.Standards;

namespace BirkNext.ApiReview;

/// <summary>
/// Contracts of the API Quality Review shared by the Blazor frontend and the backend engine. The review is API-centric: it answers
/// whether an API is correct, safe, robust, contractually sound and performant. Targets come from Endpoint Discovery (observed traffic),
/// saved configuration or a published contract — never from guessed paths. Nothing here carries a credential, a header value that could
/// hold one, a request/response body or GraphQL variables: only structural evidence (JSON paths and types, status codes, sizes, timings).
/// The one document carried is an observed GraphQL operation in Endpoint Discovery's normalized form — every literal value redacted, no
/// variables — so client/server compatibility can be checked without the traffic that produced it.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewTargetType { Rest, GraphQl }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewTargetSource { DiscoveredTraffic, Configured, Contract }

/// <summary>How a target is (or cannot be) reached by the automated review. Resolved before any request; a missing context fails fast.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewAccessMode
{
    PublicHttp,
    /// <summary>Approved read-only request executed by the backend gateway with the memory-only credential; the engine never sees it.</summary>
    AuthenticatedHttp,
    /// <summary>Authentication required, automated method selected, but its runtime context is missing or expired.</summary>
    Unavailable,
    /// <summary>The environment's method is manual verification only.</summary>
    ManualOnly,
    /// <summary>Execution is not permitted (policy, scope, scheme).</summary>
    Blocked,
}

/// <summary>Result of one check. "Not tested" and "Blocked" are never a pass.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewCheckResult { Pass, Fail, Warning, ManualReview, NotApplicable, NotTested, Blocked }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewSeverity { Critical, High, Medium, Low, Info }

/// <summary>Type column of the results table.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewFindingType { Rest, GraphQl, Contract, Security, Errors, Performance, Documentation, Drift, AccessControl }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewDriftClassification { Breaking, PotentiallyBreaking, NonBreaking, Informational }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewTargetStatus { Completed, PartiallyCompleted, Blocked, NotTested }

/// <summary>One operation of a target: REST method+path or a GraphQL operation (type + client operation name + document variant).</summary>
public sealed record ApiReviewOperation
{
    /// <summary>GraphQL: the observed document, literal values redacted (see Endpoint Discovery). Null when it was not captured.</summary>
    public string? Document { get; init; }
    /// <summary>GraphQL: identity of the document variant. Same name, different selection → different hash.</summary>
    public string? DocumentHash { get; init; }
    /// <summary>GraphQL: why no document is available although the operation was observed (persisted-query hash only, over the retention limit).</summary>
    public GraphQlDocumentOmission DocumentOmission { get; init; }
    /// <summary>
    /// GraphQL: the largest response size Endpoint Discovery observed for this operation in real frontend traffic — declared Content-Length
    /// of 2xx responses that were NOT content-encoded (so the size is the payload, not a compressed transfer). Null when no such sample exists.
    /// </summary>
    public long? ObservedResponseBytes { get; init; }
    /// <summary>How many uncompressed, sized 2xx samples <see cref="ObservedResponseBytes"/> was taken from.</summary>
    public int ObservedResponseSamples { get; init; }
    public DateTimeOffset? FirstObservedAt { get; init; }
    public DateTimeOffset? LastObservedAt { get; init; }
    /// <summary>Only in retained history (an earlier analysis generation), not in the current evidence.</summary>
    public bool Historical { get; init; }
    public string Method { get; init; } = "GET";
    /// <summary>REST path (query stripped). For GraphQL the endpoint path.</summary>
    public string Path { get; init; } = "/";
    public GraphQlOperationType OperationType { get; init; } = GraphQlOperationType.None;
    public string? OperationName { get; init; }
    public int ObservedCount { get; init; }
    public bool AuthObserved { get; init; }
    public int LastStatus { get; init; }
    public ApiReviewTargetSource Source { get; init; } = ApiReviewTargetSource.DiscoveredTraffic;
    public ObservedEndpointConfidence Confidence { get; init; } = ObservedEndpointConfidence.Candidate;
    [JsonIgnore] public string Display => OperationType != GraphQlOperationType.None
        ? $"{OperationType} {OperationName ?? "(anonymous)"}" : $"{Method} {Path}";
    /// <summary>Safe (GET/HEAD/OPTIONS or GraphQL query) → may be executed by the automated review.</summary>
    [JsonIgnore] public bool IsSafe => OperationType != GraphQlOperationType.None
        ? OperationType == GraphQlOperationType.Query
        : Method is "GET" or "HEAD" or "OPTIONS";
}

/// <summary>Normalized API review target (one REST service or one GraphQL endpoint). No credentials.</summary>
public sealed record ApiReviewTarget
{
    /// <summary>Stable safe id: type + origin + base path digest; never contains a query string or credential.</summary>
    public string TargetId { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    public ApiReviewTargetType ApiType { get; init; }
    public string Scheme { get; init; } = "https";
    public string Host { get; init; } = "";
    public int Port { get; init; } = 443;
    /// <summary>REST: common base path of the grouped operations. GraphQL: the endpoint path (learned, never assumed).</summary>
    public string BasePath { get; init; } = "/";
    public string ServiceName { get; init; } = "";
    public ApiReviewTargetSource Source { get; init; }
    /// <summary>Bearer observed on traffic, or configured authentication required.</summary>
    public bool AuthRequired { get; init; }
    /// <summary>OpenAPI document URL (REST) when known from configuration.</summary>
    public string? ContractSource { get; init; }
    /// <summary>A stored contract version from the contract store ("key@vN"). When set it is the contract (REST) or schema (GraphQL) the review uses,
    /// instead of <see cref="ContractSource"/>; the review never replaces it silently.</summary>
    public string? ContractRef { get; init; }
    public DateTimeOffset? DiscoveredAt { get; init; }
    public ObservedEndpointConfidence Confidence { get; init; } = ObservedEndpointConfidence.Candidate;
    public List<ApiReviewOperation> Operations { get; init; } = [];
    /// <summary>Default selection: verified/configured targets are selected; low-confidence candidates are not.</summary>
    public bool Selected { get; init; }
    [JsonIgnore] public string Origin => Port is 443 or 80 ? $"{Scheme}://{Host}" : $"{Scheme}://{Host}:{Port}";
    [JsonIgnore] public string Url => $"{Origin}{BasePath}";
}

/// <summary>Immutable description of the active Target Environment captured at Run. No credential; the context identity is a digest.</summary>
public sealed record ApiReviewEnvironmentSnapshot
{
    public string EnvironmentId { get; init; } = "";
    public string Name { get; init; } = "";
    public string EnvironmentType { get; init; } = "";
    public string TargetUrl { get; init; } = "";
    public AuthenticatedTestingMethod AuthenticatedTestingMethod { get; init; } = AuthenticatedTestingMethod.ManagedEdgeCdp;
    public bool RequiresAuthentication { get; init; }
    /// <summary>Digest of the proxy context identity (never configuration values).</summary>
    public string? ContextIdentityDigest { get; init; }
    public bool IsProduction { get; init; }
    public DateTimeOffset CapturedAt { get; init; }
}

/// <summary>
/// Review policy captured at Run and stored in the report, so a result is always shown against the thresholds it was evaluated
/// with — never against whatever the Target Environment says today. Read-only always; production additionally disables active
/// error-handling probes.
///
/// Threshold ownership (Target Environment → Performance Thresholds): per-request response time uses <b>Single Request Latency</b>
/// (the generic per-request API threshold, also used for FQR's own gateway requests); REST payload uses <b>REST Payload</b>; GraphQL
/// payload uses <b>GraphQL Payload</b>. "API Response Warning / Poor" belongs to Browser Performance Quality (proxy-observed traffic)
/// and is not read here. Sizes: 1 KB = 1024 bytes, as the settings store them.
/// </summary>
public sealed record ApiReviewPolicy
{
    public bool ReadOnly { get; init; } = true;
    /// <summary>Unknown-route / invalid-query probes (safe GET/OPTIONS/GraphQL query). Off in production by default.</summary>
    public bool ErrorHandlingProbes { get; init; } = true;
    /// <summary>Response time above this is a Warning.</summary>
    public int SlowWarningMs { get; init; } = 500;
    /// <summary>Response time above this is Poor (reported as Fail). Null: the policy has one threshold and no poor tier —
    /// Single Request Latency is one number, so none is invented. Reports recorded before this had 1000.</summary>
    public int? SlowPoorMs { get; init; }
    /// <summary>Which setting the latency thresholds came from, for display.</summary>
    public string? LatencySource { get; init; }
    /// <summary>The Target Environment's threshold profile when the review ran. <see cref="ApiReviewPerformanceProfile.NotRecorded"/> for reports
    /// recorded before profiles were captured — never inferred from the values.</summary>
    public ApiReviewPerformanceProfile PerformanceProfile { get; init; }
    /// <summary>Average API Latency: the mean of this target's real review request timings above this is a Warning. Aggregate only — each
    /// request is still evaluated against <see cref="SlowWarningMs"/>. Null in reports recorded before it was owned (not assessed).</summary>
    public int? AverageLatencyWarningMs { get; init; }
    /// <summary>Compression Minimum Payload: an uncompressed response smaller than this is not expected to be compressed. Null in older
    /// reports (they evaluated every advertised response regardless of size).</summary>
    public long? CompressionMinimumBytes { get; init; }
    /// <summary>Legacy single payload threshold (REST and GraphQL shared the larger of the two). Read only when the per-type values are absent.</summary>
    public long LargePayloadBytes { get; init; } = 1024 * 1024;
    /// <summary>REST response size above this is a Warning (REST Payload setting).</summary>
    public long? RestPayloadWarningBytes { get; init; }
    /// <summary>GraphQL response size above this is a Warning (GraphQL Payload setting). No GraphQL payload check runs today: the review's
    /// only GraphQL request is the safe __typename probe, whose size says nothing; recorded so the policy snapshot is complete.</summary>
    public long? GraphQlPayloadWarningBytes { get; init; }

    public ApiReviewCheckResult LatencyResult(double elapsedMs) =>
        SlowPoorMs is { } poor && elapsedMs > poor ? ApiReviewCheckResult.Fail
        : elapsedMs > SlowWarningMs ? ApiReviewCheckResult.Warning
        : ApiReviewCheckResult.Pass;

    /// <summary>Mean ≤ threshold = Pass, above = Warning. One threshold, so no poor tier.</summary>
    public ApiReviewCheckResult AverageLatencyResult(double meanMs) =>
        AverageLatencyWarningMs is { } limit && meanMs > limit ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass;

    /// <summary>Response size ≤ GraphQL Payload = Pass, above = Warning.</summary>
    public ApiReviewCheckResult GraphQlPayloadResult(long bytes) =>
        GraphQlPayloadWarningBytes is { } limit && bytes > limit ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass;

    /// <summary>Text formats worth compressing. Images, archives and other already-compressed binaries are not compression candidates.</summary>
    public static bool IsCompressible(string? mediaType) => mediaType is { Length: > 0 } m
        && (m.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || m.Contains("json", StringComparison.OrdinalIgnoreCase)
            || m.Contains("xml", StringComparison.OrdinalIgnoreCase) || m.Contains("javascript", StringComparison.OrdinalIgnoreCase) || m.Contains("graphql", StringComparison.OrdinalIgnoreCase));

    /// <summary>"warning > 1500 ms" or "warning > 500 ms · poor > 1000 ms" — the exact values <see cref="LatencyResult"/> used.</summary>
    [JsonIgnore] public string LatencyPolicyText => SlowPoorMs is { } poor ? $"warning > {SlowWarningMs} ms · poor > {poor} ms" : $"warning > {SlowWarningMs} ms";

    [JsonIgnore] public long RestPayloadThreshold => RestPayloadWarningBytes ?? LargePayloadBytes;

    public ApiReviewCheckResult RestPayloadResult(long? bytes) =>
        RestPayloadThreshold <= 0 || bytes is null ? ApiReviewCheckResult.Pass : bytes > RestPayloadThreshold ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass;

    /// <summary>"512,000 bytes (500 KB)". KB = 1024 bytes, as Performance Thresholds stores them.</summary>
    public static string Bytes(long bytes) =>
        bytes >= 1024 * 1024 && bytes % (1024 * 1024) == 0 ? $"{bytes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes ({bytes / (1024 * 1024)} MB)"
        : bytes % 1024 == 0 ? $"{bytes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes ({bytes / 1024} KB)"
        : $"{bytes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes";
    /// <summary>Introspection enabled is a policy question: warn only for production-like environments.</summary>
    public bool IntrospectionExpectedDisabled { get; init; }
    /// <summary>
    /// Target Environment → Endpoint Discovery API review safety settings → expected security headers at Run (presence only; no values are stored). Null in
    /// reports recorded before expectations were consumed and in requests from older clients: the review then applies its historical
    /// defaults (HSTS and X-Content-Type-Options) and says so.
    /// </summary>
    public List<string>? ExpectedSecurityHeaders { get; init; }
    /// <summary>Runtime security expectations at Run (documentation exposure, CORS). Null on older reports: exposure probing and
    /// expectation-based CORS assessment did not exist then.</summary>
    public BirkNext.RuntimeSecurity.ApiRuntimeSecurityPolicy? RuntimeSecurity { get; init; }
}

/// <summary>How strongly a GraphQL technology is evidenced. Confirmed needs build/source evidence; runtime fingerprints reach Likely at most.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlTechnologyConfidence { NotDetected, Likely, Confirmed }

/// <summary>Where the evidence came from — never presented as something it is not (source ≠ deployed build ≠ runtime).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlTechnologyEvidenceSource { None, DeployedFrontendArtifact, RuntimeResponse, ApplicationSource }

public static class GraphQlTechnologies
{
    public const string HotChocolate = "Hot Chocolate";
    public const string StrawberryShake = "Strawberry Shake";
}

/// <summary>One detected (or not detected) GraphQL technology with its confidence and concise evidence. Metadata only.</summary>
public sealed record GraphQlTechnologyFinding
{
    /// <summary>Null when nothing was detected.</summary>
    public string? Technology { get; init; }
    public GraphQlTechnologyConfidence Confidence { get; init; }
    public GraphQlTechnologyEvidenceSource Source { get; init; }
    public List<string> Evidence { get; init; } = [];
    public string? Note { get; init; }
    public bool IsConfirmed(string technology) => Confidence == GraphQlTechnologyConfidence.Confirmed && Technology == technology;
}

/// <summary>
/// GraphQL server and client technology of one target, captured at review time. Informational: it never gates the review, changes the
/// schema source, compatibility, severity or execution, and never produces a finding.
/// </summary>
public sealed record GraphQlTechnologyDetection
{
    public GraphQlTechnologyFinding Server { get; init; } = new();
    public GraphQlTechnologyFinding Client { get; init; } = new();
}

/// <summary>Target Environment → Performance Thresholds profile captured with a review. NotRecorded = the report predates profile capture.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiReviewPerformanceProfile { NotRecorded, Default, Strict, Custom }

/// <summary>Structural JSON shape entry: path (JSONPath-like, arrays as [*]) and observed type. Never a value.</summary>
public sealed record JsonShapeEntry(string Path, string Type, bool Nullable);

/// <summary>Threshold-independent baseline of a target from a previous run, used to detect contract drift. Structural evidence only.</summary>
public sealed record ApiReviewBaseline
{
    public string TargetId { get; init; } = "";
    public DateTimeOffset RecordedAt { get; init; }
    public string? ContractHash { get; init; }
    public int? ContractOperationCount { get; init; }
    public string? GraphQlSchemaHash { get; init; }
    public List<string> GraphQlRootFields { get; init; } = [];
    public List<string> GraphQlDeprecatedFields { get; init; } = [];
    /// <summary>Per safe operation ("GET /api/children"): observed response shape.</summary>
    public Dictionary<string, List<JsonShapeEntry>> OperationShapes { get; init; } = new();
    public Dictionary<string, int> OperationStatuses { get; init; } = new();
}

public sealed record ApiReviewRunRequest
{
    public ApiReviewEnvironmentSnapshot Environment { get; init; } = new();
    public AuthenticatedReviewIdentity Identity { get; init; } = new(AuthenticatedTestingMethod.ManagedEdgeCdp, null, null);
    /// <summary>The authentication mode selected for this run (shared runtime authentication). Auto keeps the environment's method; None runs
    /// public checks only; Unattended and Service credential are signed in by the backend sign-in engine (2026-12-14). Recorded with the run;
    /// never switched during it.</summary>
    public BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode AuthenticationMode { get; init; }
    public List<ApiReviewTarget> Targets { get; init; } = [];
    public ApiReviewPolicy Policy { get; init; } = new();
    public List<ApiReviewBaseline> Baselines { get; init; } = [];
    /// <summary>Frontend origin used as the Origin header of the CORS preflight probe (configuration value, not a secret).</summary>
    public string? FrontendOrigin { get; init; }
}

public sealed record ApiReviewCheck
{
    public string CheckId { get; init; } = "";
    public ApiReviewFindingType Area { get; init; }
    public string Title { get; init; } = "";
    public ApiReviewCheckResult Result { get; init; }
    public string Detail { get; init; } = "";
    public List<string> Evidence { get; init; } = [];
}

/// <summary>How a response body's transfer representation became its content (Content-Encoding removal).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApiResponseBodyDecoding
{
    /// <summary>No Content-Encoding: transfer bytes are the payload.</summary>
    NotEncoded,
    /// <summary>Content-Encoding removed successfully (gzip / br, including a supported chain).</summary>
    Decoded,
    /// <summary>A Content-Encoding BirkNext does not implement: no decoded payload, nothing analysed.</summary>
    UnsupportedEncoding,
    /// <summary>The body did not decode as its Content-Encoding claims: no decoded payload, nothing analysed.</summary>
    DecodeFailed,
    /// <summary>The body was not received completely: no size is trusted.</summary>
    Incomplete,
    /// <summary>No body (e.g. 204 / HEAD / empty).</summary>
    NoBody,
    /// <summary>The authenticated gateway does not remove Content-Encoding; the body was not analysed.</summary>
    NotDecoded,
}

/// <summary>
/// Response body evidence with transfer size and decoded payload size kept apart. Content-Length describes the transferred (possibly
/// compressed) representation, so it is transfer evidence — never the decoded payload of a compressed response.
/// </summary>
public sealed record ApiReviewResponseBody
{
    public string? ContentEncoding { get; init; }
    /// <summary>Encoded bytes on the wire (counted from the captured body; Content-Length only when counting was not possible). Null = unknown.</summary>
    public long? TransferBytes { get; init; }
    /// <summary>Payload bytes after Content-Encoding removal. Null = unknown (never 0 for "unknown").</summary>
    public long? DecodedBytes { get; init; }
    /// <summary>Decoding stopped at the counting limit: <see cref="DecodedBytes"/> is a lower bound, not the exact size.</summary>
    public bool DecodedBytesIsLowerBound { get; init; }
    public ApiResponseBodyDecoding Decoding { get; init; }
    /// <summary>The complete decoded body was available and analysed (JSON, ProblemDetails, internal-detail scan).</summary>
    public bool Inspected { get; init; }
    /// <summary>Why the payload or the body analysis was not possible; null when both were.</summary>
    public string? Reason { get; init; }
}

public sealed record ApiReviewOperationResult
{
    public string Display { get; init; } = "";
    public string Method { get; init; } = "";
    public string Path { get; init; } = "";
    public ApiReviewAccessMode AccessMode { get; init; }
    public bool Executed { get; init; }
    public int StatusCode { get; init; }
    public string? ContentType { get; init; }
    public double? ElapsedMs { get; init; }
    /// <summary>
    /// The size the REST payload threshold evaluated. Reports with <see cref="Body"/>: the exact DECODED payload (after Content-Encoding
    /// removal), null when it is not known. Older reports (no <see cref="Body"/>): the legacy value — declared Content-Length, which for a
    /// compressed response was the encoded transfer size. Never re-interpreted.
    /// </summary>
    public long? ContentLength { get; init; }
    /// <summary>Transfer vs decoded evidence of the response body. Null on reports recorded before it existed.</summary>
    public ApiReviewResponseBody? Body { get; init; }
    public ApiReviewCheckResult Result { get; init; }
    public string? Note { get; init; }
    public bool? ContractMatched { get; init; }
    /// <summary>GraphQL observed operations: contract compatibility, kept apart from execution (<see cref="Executed"/>/<see cref="Result"/>).</summary>
    public GraphQlCompatibilityStatus? Compatibility { get; init; }
    public GraphQlOperationType OperationType { get; init; }
    public int ObservationCount { get; init; }
    public bool Historical { get; init; }
    public int ShapeEntryCount { get; init; }
    public List<ApiReviewCheck> Checks { get; init; } = [];
}

public sealed record ApiReviewFinding
{
    public string Id { get; init; } = "";
    /// <summary>
    /// The typed rule that produced this finding (e.g. "sec-no-hsts"), without the per-observation suffix <see cref="Id"/>
    /// carries. The same rule on the same endpoint from two services is one logical issue with two source observations.
    /// Empty in reports recorded before this field existed.
    /// </summary>
    public string RuleId { get; init; } = "";
    public string TargetId { get; init; } = "";
    public ApiReviewSeverity Severity { get; init; }
    public ApiReviewFindingType Type { get; init; }
    public string Endpoint { get; init; } = "";
    public string Check { get; init; } = "";
    public string Title { get; init; } = "";
    public ApiReviewCheckResult Result { get; init; } = ApiReviewCheckResult.Fail;
    public string Description { get; init; } = "";
    public List<string> Evidence { get; init; } = [];
    public string Recommendation { get; init; } = "";
    public ApiReviewDriftClassification? Drift { get; init; }
    public List<StandardReference> StandardsReferences { get; init; } = [];
}

public sealed record ApiReviewContractSummary
{
    /// <summary>"OpenAPI" | "GraphQL schema".</summary>
    public string Kind { get; init; } = "OpenAPI";
    public string? Source { get; init; }
    public bool Available { get; init; }
    public ApiReviewCheckResult Status { get; init; } = ApiReviewCheckResult.NotTested;
    public string? Version { get; init; }
    public string? Title { get; init; }
    public int OperationCount { get; init; }
    public int TypeCount { get; init; }
    public int MutationCount { get; init; }
    public int SubscriptionCount { get; init; }
    public int DeprecatedCount { get; init; }
    public bool? IntrospectionEnabled { get; init; }
    public string? Hash { get; init; }
    public string Note { get; init; } = "";
}

public sealed record ApiReviewGraphQlOperationMatch(string Operation, string? MatchedRootField, ApiReviewCheckResult Result, string Note);

/// <summary>Where the schema used for client/server compatibility came from. Observed operations are never a schema source.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlSchemaSource { None, RuntimeIntrospection, ConfiguredArtifact }

/// <summary>
/// Contract compatibility of one observed operation. Deliberately not Pass/Fail: "could not assess" is NotAssessed, never a failure,
/// and a structurally valid operation is Compatible whatever its runtime outcome (auth, business errors) was.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GraphQlCompatibilityStatus { Compatible, Incompatible, NotAssessed }

/// <summary>One structural violation. Codes are stable: FIELD_NOT_FOUND, ARGUMENT_NOT_FOUND, REQUIRED_ARGUMENT_MISSING, TYPE_MISMATCH,
/// UNKNOWN_TYPE, INVALID_FRAGMENT_TYPE, UNKNOWN_FRAGMENT, SELECTION_NOT_ALLOWED, SELECTION_SET_REQUIRED, ENUM_VALUE_INVALID,
/// VARIABLE_NOT_DEFINED, INPUT_FIELD_NOT_FOUND, REQUIRED_INPUT_FIELD_MISSING, OPERATION_TYPE_NOT_SUPPORTED.</summary>
public sealed record GraphQlValidationIssue(string Code, string Message, string? Path = null);

public sealed record GraphQlOperationCompatibilityResult
{
    /// <summary>Stable identity: endpoint + operation type + name + document hash.</summary>
    public string OperationId { get; init; } = "";
    public string? OperationName { get; init; }
    public GraphQlOperationType OperationType { get; init; }
    public string Endpoint { get; init; } = "";
    public string? DocumentHash { get; init; }
    public GraphQlCompatibilityStatus Status { get; init; } = GraphQlCompatibilityStatus.NotAssessed;
    public string? NotAssessedReason { get; init; }
    public List<GraphQlValidationIssue> Issues { get; init; } = [];
    /// <summary>Root fields the document selects (for schema-change impact).</summary>
    public List<string> RootFields { get; init; } = [];
    public int ObservationCount { get; init; }
    public DateTimeOffset? FirstObservedAt { get; init; }
    public DateTimeOffset? LastObservedAt { get; init; }
    public bool Historical { get; init; }
    public string EvidenceSource { get; init; } = "Endpoint Discovery";
    /// <summary>Deprecated schema members the document uses ("`User.oldName` is deprecated — Use displayName."). Informational only: a
    /// deprecated field is still part of the contract, so this never makes an operation incompatible (removed ≠ deprecated).</summary>
    public List<string> DeprecatedUsage { get; init; } = [];
    [JsonIgnore] public string Display => $"{OperationType} {OperationName ?? "(anonymous)"}";
}

/// <summary>
/// GraphQL client/server compatibility of one endpoint: do the operations the frontend actually sends still validate against the
/// best trusted schema? Separate from schema drift ("did the schema change?") and from runtime execution ("did it succeed?").
/// </summary>
public sealed record ApiReviewGraphQlCompatibility
{
    public GraphQlSchemaSource SchemaSource { get; init; }
    public string? SchemaSourceDetail { get; init; }
    public DateTimeOffset? SchemaRetrievedAt { get; init; }
    /// <summary>Why nothing could be assessed (no schema); null when validation ran.</summary>
    public string? NotAssessedReason { get; init; }
    public List<GraphQlOperationCompatibilityResult> Operations { get; init; } = [];
    public double DurationMs { get; init; }
    /// <summary>Schema changes since the baseline that touch root fields observed operations select ("Removed root field `user` — GetUser").</summary>
    public List<string> SchemaChangeImpact { get; init; } = [];
    /// <summary>Outcome of the runtime introspection attempt this run ("Retrieved", "Rejected — HTTP 400", "Not attempted — target not reachable").</summary>
    public string? RuntimeSchemaOutcome { get; init; }
    /// <summary>The configured schema artifact of this target at run time — used, or available as fallback. Null when none was configured.</summary>
    public GraphQlSchemaArtifactSnapshot? ConfiguredArtifact { get; init; }
    /// <summary>Why the configured artifact could not be used (invalid SDL). Null when it parsed or none is configured.</summary>
    public string? ConfiguredArtifactProblem { get; init; }
    [JsonIgnore] public int Observed => Operations.Count;
    [JsonIgnore] public int Assessed => Operations.Count(o => o.Status != GraphQlCompatibilityStatus.NotAssessed);
    [JsonIgnore] public int Compatible => Operations.Count(o => o.Status == GraphQlCompatibilityStatus.Compatible);
    [JsonIgnore] public int Incompatible => Operations.Count(o => o.Status == GraphQlCompatibilityStatus.Incompatible);
    [JsonIgnore] public int NotAssessed => Operations.Count(o => o.Status == GraphQlCompatibilityStatus.NotAssessed);
    [JsonIgnore] public int Current => Operations.Count(o => !o.Historical);
    [JsonIgnore] public int HistoricalOnly => Operations.Count(o => o.Historical);
}

public sealed record ApiReviewTargetResult
{
    public ApiReviewTarget Target { get; init; } = new();
    /// <summary>GraphQL targets: server/client technology metadata captured at review time (null for REST and older reports).</summary>
    public GraphQlTechnologyDetection? GraphQlTechnology { get; init; }
    public ApiReviewAccessMode AccessMode { get; init; }
    public string AccessReason { get; init; } = "";
    public ApiReviewTargetStatus Status { get; init; }
    public string? RequiredAction { get; init; }
    public List<ApiReviewOperationResult> Operations { get; init; } = [];
    public ApiReviewContractSummary? Contract { get; init; }
    public List<ApiReviewCheck> Checks { get; init; } = [];
    /// <summary>Quality among this target's assessed checks plus assessment coverage (shared <see cref="BirkNext.Applicability.ScoreSemantics"/>).
    /// Computed from <see cref="Checks"/>; null quality when nothing was assessed — never 0.</summary>
    public BirkNext.Applicability.QualityResult Quality => ApiReviewScoring.Quality(Checks);
    public List<ApiReviewGraphQlOperationMatch> GraphQlOperationMatches { get; init; } = [];
    /// <summary>GraphQL targets only: client/server compatibility of the observed operations. Null for REST.</summary>
    public ApiReviewGraphQlCompatibility? GraphQlCompatibility { get; init; }
    /// <summary>Null when the target was blocked/not tested; 0 when completed with no findings.</summary>
    public int? FindingCount { get; init; }
    public ApiReviewBaseline? Baseline { get; init; }
    /// <summary>Deliberate anonymous probe of a target that requires authentication. Null on reports recorded before it existed.</summary>
    public ApiAuthenticationEnforcementResult? AuthenticationEnforcement { get; init; }
    /// <summary>Security headers of the target's primary response against the Target Environment's expectations. Empty on older reports.</summary>
    public List<SecurityHeaderEvaluation> SecurityHeaders { get; init; } = [];
    /// <summary>Anonymous API documentation probing against the exposure expectation. Null on older reports or when not run.</summary>
    public BirkNext.RuntimeSecurity.ApiDocumentationExposureResult? DocumentationExposure { get; init; }
    /// <summary>CORS preflights per probing origin (frontend, configured allowed, synthetic foreign). Empty on older reports.</summary>
    public List<BirkNext.RuntimeSecurity.CorsProbeObservation> CorsProbes { get; init; } = [];
}

public sealed record ApiReviewCoverage
{
    public int RestOperationsTotal { get; init; }
    public int RestOperationsReviewed { get; init; }
    public int GraphQlOperationsObserved { get; init; }
    public int GraphQlOperationsMatched { get; init; }
    public int ContractChecks { get; init; }
    public int SecurityChecks { get; init; }
    public int AuthenticatedPlanned { get; init; }
    public int AuthenticatedExecuted { get; init; }
    public int PublicPlanned { get; init; }
    public int PublicExecuted { get; init; }
    public int TargetsBlocked { get; init; }
    public int TargetsCompleted { get; init; }
    public int UnsafeOperationsNotExecuted { get; init; }
}

public sealed record ApiReviewReport
{
    public ApiReviewEnvironmentSnapshot Environment { get; init; } = new();
    public ApiReviewPolicy Policy { get; init; } = new();
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset GeneratedAt { get; init; }
    public AuthenticatedReviewCapabilities Access { get; init; } = new();
    public List<ApiReviewTargetResult> Targets { get; init; } = [];
    public List<ApiReviewFinding> Findings { get; init; } = [];
    public ApiReviewCoverage Coverage { get; init; } = new();
    public List<string> ManualReviewItems { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
    public string? ErrorMessage { get; init; }
    /// <summary>The backend's environment safety decision for this run (error probes and fuzzing follow it). Null on older reports.</summary>
    public ApiEnvironmentSafetyDecision? Safety { get; init; }
    /// <summary>Quality among every assessed check of the run, with assessment coverage. Additive and computed (older stored reports recompute it).</summary>
    public BirkNext.Applicability.QualityResult Quality => ApiReviewScoring.Quality(Targets.SelectMany(t => t.Checks));
    /// <summary>Quality per review area (REST, GraphQL, Security …) over that area's assessed checks; an area without checks has no entry.</summary>
    public Dictionary<ApiReviewFindingType, BirkNext.Applicability.QualityResult> QualityByArea =>
        Targets.SelectMany(t => t.Checks).GroupBy(c => c.Area).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => ApiReviewScoring.Quality(g));
    [JsonIgnore] public int RestServices => Targets.Count(t => t.Target.ApiType == ApiReviewTargetType.Rest);
    [JsonIgnore] public int GraphQlServices => Targets.Count(t => t.Target.ApiType == ApiReviewTargetType.GraphQl);
    [JsonIgnore] public bool AnyCompleted => Targets.Any(t => t.Status is ApiReviewTargetStatus.Completed or ApiReviewTargetStatus.PartiallyCompleted);
}

/// <summary>
/// API Quality Review on the shared scoring semantics. Blocked (target unreachable, no authenticated context) and NotTested are coverage gaps,
/// never failures; ManualReview is NeedsReview (half credit, as in every review); NotApplicable is excluded.
/// </summary>
public static class ApiReviewScoring
{
    public static BirkNext.Applicability.CheckOutcome Outcome(ApiReviewCheckResult result) => result switch
    {
        ApiReviewCheckResult.Pass => BirkNext.Applicability.CheckOutcome.Pass,
        ApiReviewCheckResult.Fail => BirkNext.Applicability.CheckOutcome.Fail,
        ApiReviewCheckResult.Warning => BirkNext.Applicability.CheckOutcome.Warning,
        ApiReviewCheckResult.ManualReview => BirkNext.Applicability.CheckOutcome.NeedsReview,
        ApiReviewCheckResult.NotApplicable => BirkNext.Applicability.CheckOutcome.NotApplicable,
        ApiReviewCheckResult.Blocked => BirkNext.Applicability.CheckOutcome.Unavailable,
        _ => BirkNext.Applicability.CheckOutcome.NotTested,
    };

    public static BirkNext.Applicability.QualityResult Quality(IEnumerable<ApiReviewCheck> checks) =>
        BirkNext.Applicability.ScoreSemantics.Compute(checks.Select(c => Outcome(c.Result)));
}

/// <summary>
/// 2026-12-07 (user: «The OpenAPI file from your source is shown but never compared, so Contracts stays Limited»): a REST target's OpenAPI document
/// from a Source Analysis snapshot, sent as <see cref="ApiReviewTarget.ContractRef"/> ("source:{snapshot}:{path}") when the contract binding found
/// exactly one source contract for the target and nothing more explicit (a configured URL or a stored version chosen in Contract Testing) applies.
/// The backend reads the document text the snapshot retained; the review and contract fuzzing use it like a published contract.
/// </summary>
public static class ApiReviewSourceContractRef
{
    public const string Prefix = "source:";

    public static string Format(Guid snapshotId, string path) => $"{Prefix}{snapshotId:N}:{path}";

    public static bool TryParse(string? reference, out Guid snapshotId, out string path)
    {
        snapshotId = Guid.Empty; path = "";
        if (reference is null || !reference.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var rest = reference[Prefix.Length..];
        var colon = rest.IndexOf(':');
        if (colon <= 0 || !Guid.TryParse(rest[..colon], out snapshotId) || colon == rest.Length - 1) { snapshotId = Guid.Empty; return false; }
        path = rest[(colon + 1)..];
        return true;
    }
}
