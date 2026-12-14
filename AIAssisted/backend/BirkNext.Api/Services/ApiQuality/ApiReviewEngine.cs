using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.ContractAnalysis;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.ApiReview;
using BirkNext.Api.Services.ApiQuality.Security;
using BirkNext.RuntimeSecurity;
using BirkNext.Standards;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.ApiQuality;

public interface IApiReviewEngine
{
    Task<ApiReviewReport> RunAsync(ApiReviewRunRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// API Quality Review engine. API-centric (one REST service or GraphQL endpoint at a time), read-only (GET/HEAD/OPTIONS, GraphQL
/// queries), fail-fast on missing authentication context, and structural about response evidence (JSON paths/types, never values).
/// Public targets use the anonymous HTTP client; authenticated targets go through <see cref="IAuthenticatedReviewGateway"/> so the
/// engine never sees a token. Endpoint paths come from the request (Endpoint Discovery / configuration / contract) — nothing is guessed.
/// </summary>
public sealed class ApiReviewEngine(HttpClient publicClient, IAuthenticatedReviewGateway gateway, IOpenApiExtractor openApi, IGraphQlExtractor graphQl, ILogger<ApiReviewEngine> logger,
    IGraphQlSchemaArtifactStore? schemaArtifacts = null, IApiEnvironmentSafetyPolicy? safetyPolicy = null, IContractSourceFetcher? contractFetcher = null,
    IStoredContractSource? storedContracts = null) : IApiReviewEngine
{
    // Contract URLs (OpenAPI, GraphQL schema) are fetched under the one contract-source policy (CI-DEF-3), never with the probe client directly.
    private readonly IContractSourceFetcher contracts = contractFetcher ?? new ContractSourceFetcher(publicClient);

    public const string TypenameProbe = "query { __typename }";
    public const string InvalidFieldProbe = "query { __birkNextUnknownFieldProbe }";
    private const string UnknownRouteSegment = "birknext-unknown-route-probe-7f3a";
    private const int MaxOperationsPerTarget = 40;

    /// <summary>
    /// One executed request. <paramref name="PayloadBytes"/> is the exact DECODED payload size (what the REST payload threshold evaluates),
    /// null when unknown; <paramref name="Body"/> keeps transfer size, Content-Encoding and decoding state apart from it.
    /// </summary>
    private sealed record Exec(bool Executed, ApiReviewAccessMode Mode, int StatusCode, string? ContentType, double? ElapsedMs, long? PayloadBytes,
        IReadOnlyDictionary<string, string> Headers, IReadOnlyList<JsonShapeEntry> Shape, IReadOnlyList<string> Leaks, bool ProblemDetails, bool? JsonValid,
        int? GraphQlErrors, bool? GraphQlHasData, string Message, bool Timeout = false, IReadOnlyList<string>? ServerFingerprints = null, ApiReviewResponseBody? Body = null)
    {
        /// <summary>The body's content was analysed (or there was none): JSON/ProblemDetails/leak results are real, not "nothing seen".</summary>
        public bool BodyInspected => Body is null or { Inspected: true };
        public string BodyNotInspectedReason => Body?.Reason ?? "The response body was not analysed.";
    }

    // Per run: the frontend's GraphQL client technology (app-level) and each GraphQL target's server fingerprints.
    private GraphQlTechnologyFinding clientTechnology = new();
    private readonly Dictionary<string, List<string>> serverFingerprints = new(StringComparer.Ordinal);
    // Per run: the backend's environment decision. Production-like (claim, marker or server-held context) disables active probes.
    private bool productionLike;
    // Per run: runtime security probe results (attached to each target result after its review) and exposure results per API origin.
    private readonly Dictionary<string, List<BirkNext.RuntimeSecurity.CorsProbeObservation>> corsProbes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BirkNext.RuntimeSecurity.ApiDocumentationExposureResult> exposureByOrigin = new(StringComparer.OrdinalIgnoreCase);

    public async Task<ApiReviewReport> RunAsync(ApiReviewRunRequest request, CancellationToken cancellationToken = default)
    {
        if (!publicClient.DefaultRequestHeaders.Contains(NetworkEvidencePolicy.ProvenanceHeader)) publicClient.DefaultRequestHeaders.TryAddWithoutValidation(NetworkEvidencePolicy.ProvenanceHeader, "BirkNextDiagnostic");
        var startedAt = DateTimeOffset.UtcNow;
        // 2026-12-14 (common sign-in engine): Unattended and Service credential are signed in by the engine (no proxy); the identity carries the mode.
        if (request.AuthenticationMode is BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.Unattended or BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.ServiceCredential)
            request = request with
            {
                Identity = request.Identity with
                {
                    SignIn = request.AuthenticationMode, EnvironmentType = request.Identity.EnvironmentType ?? request.Environment.EnvironmentType,
                    TargetUrl = request.Identity.TargetUrl ?? request.Environment.TargetUrl,
                },
            };
        var capabilities = gateway.Resolve(request.Identity);
        var results = new List<ApiReviewTargetResult>();
        var findings = new List<ApiReviewFinding>();
        var limitations = new List<string>
        {
            "Automated API review is read-only: REST GET/HEAD/OPTIONS and GraphQL queries only. Write operations, role-based authorization and business correctness need manual review.",
            "Response bodies are parsed transiently for structural contract validation; only JSON paths and types are recorded, never values.",
            "GraphQL operation names are client-defined; mapping to schema root fields is a normalized heuristic and unmatched operations are marked Manual Review.",
        };
        var safety = (safetyPolicy ?? ApiEnvironmentSafetyPolicy.Default).Evaluate(request);
        productionLike = safety.ProductionLike;
        if (productionLike) limitations.Add("Production policy: passive read-only review; unknown-route/invalid-query error probes are disabled.");
        else if (!safety.ActiveTestingAllowed) limitations.Add($"Active error probes are disabled: {safety.Reason}");
        limitations.Add("Authentication enforcement is checked with one anonymous read-only request per authenticated target; it says nothing about authorization (what an authenticated identity may access).");
        logger.LogInformation("API review environment safety: {State} ({EnvironmentType}); production-like {ProductionLike}.", safety.State, safety.EnvironmentType ?? "unknown", safety.ProductionLike);
        var policy = request.Policy;
        logger.LogInformation(
            "API review policy: profile {Profile}; single request {Single} ({LatencySource}); average {Average} ms; REST payload {RestPayload} bytes; GraphQL payload {GraphQlPayload} bytes; compression minimum {CompressionMinimum} bytes.",
            policy.PerformanceProfile, policy.LatencyPolicyText, policy.LatencySource ?? "not recorded", policy.AverageLatencyWarningMs?.ToString() ?? "n/a",
            policy.RestPayloadThreshold, policy.GraphQlPayloadWarningBytes?.ToString() ?? "n/a", policy.CompressionMinimumBytes?.ToString() ?? "n/a");
        var manual = new List<string>
        {
            "Write operations (POST/PUT/PATCH/DELETE, GraphQL mutations): behaviour, idempotency and side effects.",
            "Access control between roles/tenants.",
            "Business correctness of returned data.",
        };

        serverFingerprints.Clear();
        corsProbes.Clear();
        exposureByOrigin.Clear();
        limitations.Add(productionLike
            ? "Production policy: API documentation exposure probing and cross-origin CORS preflights are disabled."
            : $"Runtime security probes are anonymous and bounded: at most {BirkNext.RuntimeSecurity.ApiDocumentationExposureRules.MaxProbes} documentation GETs per API origin, and CORS preflights for the frontend origin, up to {BirkNext.RuntimeSecurity.CorsProbeRules.MaxConfiguredOriginProbes} configured allowed origins and one synthetic foreign origin ({BirkNext.RuntimeSecurity.CorsProbeRules.ForeignOrigin}).");
        // The frontend build manifest is read only when a GraphQL target will actually be reviewed: a blocked review sends nothing.
        var reviewableGraphQl = request.Targets.Where(t => t.Selected && t.ApiType == ApiReviewTargetType.GraphQl)
            .Any(t => ResolveAccess(t, request, capabilities).Mode is not (ApiReviewAccessMode.Unavailable or ApiReviewAccessMode.ManualOnly or ApiReviewAccessMode.Blocked));
        clientTechnology = reviewableGraphQl
            ? await GraphQlClientTechnologyDetector.DetectAsync(publicClient, request.Environment.TargetUrl ?? request.FrontendOrigin, cancellationToken)
            : new GraphQlTechnologyFinding { Confidence = GraphQlTechnologyConfidence.NotDetected, Note = "Not attempted: no GraphQL target was reviewable in this run." };
        foreach (var target in request.Targets.Where(t => t.Selected).Take(25))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var baseline = request.Baselines.FirstOrDefault(b => b.TargetId == target.TargetId);
            var (mode, reason, action) = ResolveAccess(target, request, capabilities);
            try
            {
                var result = target.ApiType == ApiReviewTargetType.GraphQl
                    ? await ReviewGraphQlAsync(target, request, mode, reason, action, baseline, findings, cancellationToken)
                    : await ReviewRestAsync(target, request, mode, reason, action, baseline, findings, cancellationToken);
                if (target.ApiType == ApiReviewTargetType.GraphQl)
                {
                    // Metadata only, attached after the review: nothing above read it except recommendation wording for a Confirmed client.
                    var technology = new GraphQlTechnologyDetection
                    {
                        Server = GraphQlServerFingerprints.Classify(serverFingerprints.TryGetValue(target.TargetId, out var prints) ? prints : []),
                        Client = clientTechnology,
                    };
                    result = result with { GraphQlTechnology = technology };
                    logger.LogInformation("GraphQL technology for target {TargetId}: server {Server} ({ServerConfidence}, {ServerSource}); client {Client} ({ClientConfidence}, {ClientSource}).",
                        target.TargetId, technology.Server.Technology ?? "unknown", technology.Server.Confidence, technology.Server.Source,
                        technology.Client.Technology ?? "unknown", technology.Client.Confidence, technology.Client.Source);
                }
                result = await AttachRuntimeSecurityAsync(result, request, findings, cancellationToken);
                results.Add(result);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                results.Add(new ApiReviewTargetResult { Target = target, AccessMode = mode, AccessReason = reason, Status = ApiReviewTargetStatus.NotTested, RequiredAction = "The target did not answer within the review timeout.", FindingCount = null });
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException)
            {
                logger.LogWarning("API review of {Target} failed with {ExceptionType}.", target.Url, ex.GetType().Name);
                results.Add(new ApiReviewTargetResult { Target = target, AccessMode = mode, AccessReason = reason, Status = ApiReviewTargetStatus.NotTested, RequiredAction = $"Review could not complete: {ex.GetType().Name}.", FindingCount = null });
            }
        }
        if (request.Targets.Any(t => t.Selected && t.Operations.Any(o => !o.IsSafe)))
            manual.Add($"{request.Targets.Where(t => t.Selected).SelectMany(t => t.Operations).Count(o => !o.IsSafe)} observed write operation(s) were listed but not executed.");

        return new ApiReviewReport
        {
            Environment = request.Environment, Policy = request.Policy, StartedAt = startedAt, GeneratedAt = DateTimeOffset.UtcNow, Access = capabilities,
            Targets = results, Findings = findings.OrderBy(f => f.Severity).ThenBy(f => f.Type).ThenBy(f => f.Endpoint)
                .Select(f => f with { StandardsReferences = StandardsReferenceMappings.ForApiRule(f.RuleId).ToList() }).ToList(),
            Coverage = Coverage(results, request), ManualReviewItems = manual, Limitations = limitations, Safety = safety,
        };
    }

    // ── Access resolution (fail fast) ───────────────────────────────────────────

    internal static (ApiReviewAccessMode Mode, string Reason, string? Action) ResolveAccess(ApiReviewTarget target, ApiReviewRunRequest request, AuthenticatedReviewCapabilities capabilities)
    {
        if (!string.Equals(target.Scheme, "https", StringComparison.OrdinalIgnoreCase) && target.AuthRequired)
            return (ApiReviewAccessMode.Blocked, "Authenticated review requires HTTPS; the target is not served over TLS.", "Serve the API over HTTPS.");
        if (!target.AuthRequired)
            return (ApiReviewAccessMode.PublicHttp, "Public HTTP: no authentication observed or configured for this API.", null);
        // The selected mode is honoured as chosen: None never runs authenticated checks, and nothing falls back to another mode.
        if (request.AuthenticationMode == BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.None)
            return (ApiReviewAccessMode.Unavailable, "Authentication mode None was selected: authenticated execution was not requested.", "Select Attended, Unattended or Service credential to run authenticated checks.");
        // 2026-12-14 (common sign-in engine): Unattended (the test identity's per-API token) and Service credential are signed in by the engine
        // without the proxy; when it cannot, the engine's specific reason is the target's reason.
        if (request.AuthenticationMode is BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.Unattended or BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.ServiceCredential)
        {
            var mode = request.AuthenticationMode == BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.Unattended ? "Unattended" : "Service credential";
            return capabilities.AuthenticatedApi
                ? (ApiReviewAccessMode.AuthenticatedHttp, $"Authenticated HTTP signed in by BirkNext ({mode}; read-only, executed by the backend gateway, no proxy needed).", null)
                : (ApiReviewAccessMode.Unavailable, $"{mode} sign-in not usable: {capabilities.Reason}", "Fix the sign-in in Target Environments › Authentication, or choose another mode.");
        }
        return request.Environment.AuthenticatedTestingMethod switch
        {
            AuthenticatedTestingMethod.LocalHttpsProxy when capabilities.AuthenticatedApi =>
                (ApiReviewAccessMode.AuthenticatedHttp, "Authenticated HTTP via the Local HTTPS proxy context (read-only, executed by the backend gateway).", null),
            AuthenticatedTestingMethod.LocalHttpsProxy =>
                (ApiReviewAccessMode.Unavailable, capabilities.ContextStatus == AuthenticatedApiContextStatus.Expired ? "Authenticated API context expired." : "Authenticated API context not available.",
                    "Start the Local HTTPS Proxy and sign in through your normal managed Edge, then run the review again."),
            AuthenticatedTestingMethod.ManualOnly =>
                (ApiReviewAccessMode.ManualOnly, "Manual verification only: automated authenticated API review is unavailable for this environment.", "Verify the authenticated API manually or switch the Target Environment to the Local HTTPS proxy method."),
            _ => (ApiReviewAccessMode.Unavailable, "The Managed Edge (CDP) method provides no authenticated API execution.", "Switch the Target Environment's authenticated testing method to Local HTTPS proxy."),
        };
    }

    // ── REST ────────────────────────────────────────────────────────────────────

    private async Task<ApiReviewTargetResult> ReviewRestAsync(ApiReviewTarget target, ApiReviewRunRequest request, ApiReviewAccessMode mode, string reason, string? action,
        ApiReviewBaseline? baseline, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var targetFindings = new List<ApiReviewFinding>();
        var checks = new List<ApiReviewCheck>();
        var operations = new List<ApiReviewOperationResult>();
        var shapes = new Dictionary<string, List<JsonShapeEntry>>();
        var statuses = new Dictionary<string, int>();

        // Contract (OpenAPI) is public metadata; fetched anonymously so the review knows the documented operations before probing.
        OpenApiReviewResult? contractReview = null;
        NormalizedContract? contract = null;
        ApiReviewContractSummary? contractSummary = null;
        if (!string.IsNullOrWhiteSpace(target.ContractRef) || !string.IsNullOrWhiteSpace(target.ContractSource))
        {
            (contractReview, contract, contractSummary) = await ReviewOpenApiAsync(target, ct);
            // The contract document's own findings (no security scheme, undocumented error responses …) are review findings like any other:
            // they were counted per target but never reached the review's findings when the target was executed (2026-11-19).
            if (contractReview is not null) { checks.AddRange(contractReview.Checks); foreach (var f in contractReview.Findings) Add(targetFindings, findings, f); }
        }

        if (mode is ApiReviewAccessMode.Unavailable or ApiReviewAccessMode.ManualOnly or ApiReviewAccessMode.Blocked)
        {
            // Fail fast: nothing is executed, the contract review (if any) stands on its own (its findings are already reported), and the target
            // is Blocked — not "no findings".
            return new ApiReviewTargetResult
            {
                Target = target, AccessMode = mode, AccessReason = reason, RequiredAction = action, Status = ApiReviewTargetStatus.Blocked, Contract = contractSummary, Checks = checks,
                Operations = target.Operations.Select(o => new ApiReviewOperationResult { Display = o.Display, Method = o.Method, Path = o.Path, AccessMode = mode, Executed = false, Result = ApiReviewCheckResult.Blocked, Note = reason }).ToList(),
                FindingCount = contractReview is null ? null : targetFindings.Count, Baseline = null,
                AuthenticationEnforcement = target.AuthRequired ? NotVerifiedEnforcement($"Not verified: the target was not executed ({reason})") : NotApplicableEnforcement,
            };
        }

        var safeOps = target.Operations.Where(o => o.IsSafe && o.OperationType == GraphQlOperationType.None).GroupBy(o => $"{o.Method} {o.Path}").Select(g => g.First()).Take(MaxOperationsPerTarget).ToList();
        var unsafeOps = target.Operations.Where(o => !o.IsSafe).ToList();
        if (safeOps.Count == 0) safeOps.Add(new ApiReviewOperation { Method = "GET", Path = target.BasePath, Source = target.Source, Confidence = target.Confidence });
        Exec? primary = null;
        var executedRequests = new List<(string Display, Exec Exec)>();
        foreach (var op in safeOps)
        {
            var url = $"{target.Origin}{op.Path}";
            var exec = await ExecuteRestAsync(request, mode, op.Method == "HEAD" || op.Method == "OPTIONS" ? "GET" : op.Method, url, ct);
            primary ??= exec.Executed ? exec : null;
            if (exec.Executed) executedRequests.Add(($"{op.Method} {op.Path}", exec));
            var opChecks = new List<ApiReviewCheck>();
            var key = $"{op.Method} {op.Path}";
            var display = key;
            if (!exec.Executed)
            {
                operations.Add(new ApiReviewOperationResult { Display = display, Method = op.Method, Path = op.Path, AccessMode = mode, Executed = false, Result = exec.Timeout ? ApiReviewCheckResult.NotTested : ApiReviewCheckResult.Blocked, Note = exec.Message });
                if (!exec.Timeout) findings.Add(Finding(target, "rest-not-executed", ApiReviewSeverity.Medium, ApiReviewFindingType.Rest, display, "Reachability", "Operation could not be executed", exec.Message, "Check reachability and the authenticated context.", [], ApiReviewCheckResult.Blocked));
                continue;
            }
            statuses[key] = exec.StatusCode;
            if (exec.Shape.Count > 0) shapes[key] = exec.Shape.ToList();

            // Status semantics
            var statusResult = exec.StatusCode switch
            {
                >= 200 and < 300 => ApiReviewCheckResult.Pass,
                401 or 403 when mode == ApiReviewAccessMode.AuthenticatedHttp => ApiReviewCheckResult.Fail,
                401 or 403 => ApiReviewCheckResult.Warning,
                404 => ApiReviewCheckResult.Warning,
                >= 500 => ApiReviewCheckResult.Fail,
                _ => ApiReviewCheckResult.Warning,
            };
            opChecks.Add(Check("rest-status", ApiReviewFindingType.Rest, "Status code", statusResult, $"HTTP {exec.StatusCode} via {Label(mode)}."));
            if (exec.StatusCode >= 500)
                Add(targetFindings, findings, Finding(target, "rest-5xx", ApiReviewSeverity.High, ApiReviewFindingType.Rest, display, "Status code", $"Server error HTTP {exec.StatusCode}", "A safe GET returned a server error.", "Investigate server logs for this operation.", [$"HTTP {exec.StatusCode}"]));
            else if (exec.StatusCode is 401 or 403 && mode == ApiReviewAccessMode.AuthenticatedHttp)
                Add(targetFindings, findings, Finding(target, "rest-auth-rejected", ApiReviewSeverity.Medium, ApiReviewFindingType.AccessControl, display, "Authentication", $"Authenticated request rejected (HTTP {exec.StatusCode})", $"The in-memory credential was rejected; the API audience or scopes may differ from the observed traffic. {BirkNext.Api.Services.SignIn.RuntimeSignInEngine.RefusalReason(exec.StatusCode)}", "Verify the API audience/scopes; the review cannot assess this operation's contract.", [$"HTTP {exec.StatusCode}"], ApiReviewCheckResult.Warning));

            // Content type & JSON validity
            var json = JsonBodyInspector.IsJsonMediaType(exec.ContentType);
            opChecks.Add(Check("rest-content-type", ApiReviewFindingType.Rest, "JSON content type", exec.StatusCode == 204 || op.Method == "HEAD" ? ApiReviewCheckResult.NotApplicable : json ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Warning, exec.ContentType ?? "no Content-Type"));
            if (exec.StatusCode is >= 200 and < 300 && !json && exec.StatusCode != 204 && (exec.PayloadBytes is > 0 || exec.Body?.TransferBytes is > 0))
                Add(targetFindings, findings, Finding(target, "rest-non-json", ApiReviewSeverity.Medium, ApiReviewFindingType.Rest, display, "Content type", "Success response is not JSON", $"Content-Type: {exec.ContentType ?? "absent"}. An HTML response usually means the API host serves the SPA shell for unknown API routes.", "Return application/json for API operations (or application/problem+json for errors).", [$"Content-Type: {exec.ContentType ?? "absent"}"], ApiReviewCheckResult.Warning));
            if (json && exec.JsonValid == false)
                Add(targetFindings, findings, Finding(target, "rest-invalid-json", ApiReviewSeverity.High, ApiReviewFindingType.Rest, display, "JSON validity", "Response claims JSON but does not parse", "The body could not be parsed as JSON.", "Fix serialization; clients will fail to parse the response.", [$"Content-Type: {exec.ContentType}"]));
            opChecks.Add(!exec.BodyInspected
                ? Check("rest-json-valid", ApiReviewFindingType.Rest, "JSON parses", ApiReviewCheckResult.NotTested, $"Not tested: {exec.BodyNotInspectedReason}")
                : Check("rest-json-valid", ApiReviewFindingType.Rest, "JSON parses", exec.JsonValid is null ? ApiReviewCheckResult.NotApplicable : exec.JsonValid.Value ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Fail,
                    exec.JsonValid is null ? "No JSON body." : exec.JsonValid.Value ? $"{exec.Shape.Count} structural path(s){(exec.Body?.Decoding == ApiResponseBodyDecoding.Decoded ? $", parsed after removing Content-Encoding {exec.Body.ContentEncoding}" : "")}." : "Invalid JSON."));

            // Latency & payload. An unmeasured value is Not tested — never "0 ms" or "0 bytes" and never Pass.
            var latency = exec.ElapsedMs ?? 0;
            var latencyResult = exec.ElapsedMs is null ? ApiReviewCheckResult.NotTested : request.Policy.LatencyResult(latency);
            opChecks.Add(Check("rest-latency", ApiReviewFindingType.Performance, "Response time", latencyResult,
                exec.ElapsedMs is null ? "Not tested: the response time was not measured." : $"{latency:0} ms ({request.Policy.LatencyPolicyText})."));
            if (latencyResult is ApiReviewCheckResult.Warning or ApiReviewCheckResult.Fail)
                Add(targetFindings, findings, Finding(target, "rest-slow", latencyResult == ApiReviewCheckResult.Fail ? ApiReviewSeverity.Medium : ApiReviewSeverity.Low, ApiReviewFindingType.Performance, display, "Response time", $"Slow response: {latency:0} ms", $"Single-sample latency of the review request ({request.Policy.LatencyPolicyText}). Page-level API impact is reviewed by Performance Quality.", "Profile the endpoint server-side.", [$"Observed: {latency:0} ms", $"Policy: {request.Policy.LatencyPolicyText}"], latencyResult == ApiReviewCheckResult.Fail ? ApiReviewCheckResult.Fail : ApiReviewCheckResult.Warning));
            var payloadCheck = RestPayloadCheck(exec, request.Policy);
            opChecks.Add(payloadCheck);
            if (payloadCheck.Result == ApiReviewCheckResult.Warning)
            {
                var size = exec.PayloadBytes ?? exec.Body?.DecodedBytes ?? 0;
                Add(targetFindings, findings, Finding(target, "rest-large-payload", ApiReviewSeverity.Low, ApiReviewFindingType.Performance, display, "Payload size",
                    $"Large response payload ({(exec.PayloadBytes is null ? "at least " : "")}{size / 1024} KB decoded)", "The decoded response exceeds the large-payload threshold; check pagination.", "Paginate or filter the collection.",
                    [.. payloadCheck.Evidence, $"Threshold: {ApiReviewPolicy.Bytes(request.Policy.RestPayloadThreshold)}"], ApiReviewCheckResult.Warning));
            }

            // Pagination hints on collection responses (structural: items/totalCount or top-level array)
            var paths = exec.Shape.Select(s => s.Path).ToHashSet(StringComparer.Ordinal);
            var isCollection = paths.Contains("$[*]") || paths.Contains("$.items[*]") || paths.Contains("$.data[*]") || paths.Contains("$.results[*]") || paths.Contains("$.value[*]");
            var pagedShape = paths.Any(p => p is "$.totalCount" or "$.total" or "$.pageSize" or "$.page" or "$.nextCursor" or "$.continuationToken" or "$.hasMore" or "$.pageInfo" or "$.count" or "$.@odata.nextLink" or "$.@odata.count");
            opChecks.Add(Check("rest-pagination", ApiReviewFindingType.Rest, "Pagination pattern", !isCollection ? ApiReviewCheckResult.NotApplicable : pagedShape || !paths.Contains("$[*]") ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Warning,
                !isCollection ? "Not a collection response." : pagedShape ? "Paging metadata present." : paths.Contains("$[*]") ? "Top-level array without paging metadata." : "Wrapped collection."));
            if (isCollection && paths.Contains("$[*]") && !pagedShape && contract is null && exec.PayloadBytes is > 64 * 1024)
                Add(targetFindings, findings, Finding(target, "rest-unbounded-collection", ApiReviewSeverity.Low, ApiReviewFindingType.Rest, display, "Pagination", "Large top-level array without pagination metadata", "A large bare-array response suggests an unbounded collection.", "Introduce paging (page/pageSize, limit/offset or cursor) and expose totals.", [$"Decoded bytes: {exec.PayloadBytes}"], ApiReviewCheckResult.Warning));

            // Contract validation
            bool? contractMatched = null;
            if (contract is not null)
            {
                var operation = contract.Operations.FirstOrDefault(c => string.Equals(c.Method, op.Method, StringComparison.OrdinalIgnoreCase) && (OpenApiDocumentReview.TemplateMatches(c.Path, op.Path) || OpenApiDocumentReview.TemplateMatches(c.Path, TrimBase(op.Path, target.BasePath)) || OpenApiDocumentReview.TemplateMatches(target.BasePath.TrimEnd('/') + c.Path, op.Path)));
                if (operation is null)
                {
                    contractMatched = false;
                    Add(targetFindings, findings, Finding(target, "contract-undocumented-operation", ApiReviewSeverity.Medium, ApiReviewFindingType.Contract, display, "Operation documented", "Observed operation is not in the OpenAPI contract", "The endpoint was observed in traffic but no path template in the contract matches it.", "Document the operation or remove the undocumented endpoint.", [$"Observed: {display}", $"Contract: {contractReview?.Operations.Count ?? 0} operations"], ApiReviewCheckResult.Warning, ApiReviewDriftClassification.Informational));
                    opChecks.Add(Check("contract-operation", ApiReviewFindingType.Contract, "Operation in contract", ApiReviewCheckResult.Warning, "Not documented."));
                }
                else
                {
                    contractMatched = true;
                    opChecks.Add(Check("contract-operation", ApiReviewFindingType.Contract, "Operation in contract", ApiReviewCheckResult.Pass, $"{operation.Method} {operation.Path}"));
                    if (exec.StatusCode is >= 200 and < 300 && exec.Shape.Count > 0)
                    {
                        var contractFindings = ContractValidation.ValidateAgainstSchema(operation, exec.StatusCode.ToString(), exec.Shape, target.TargetId, display);
                        foreach (var f in contractFindings) Add(targetFindings, findings, f);
                        opChecks.Add(Check("contract-shape", ApiReviewFindingType.Contract, "Response matches contract schema", contractFindings.Any(f => f.Severity <= ApiReviewSeverity.High) ? ApiReviewCheckResult.Fail : contractFindings.Count > 0 ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass, $"{contractFindings.Count} structural difference(s)."));
                    }
                    else opChecks.Add(Check("contract-shape", ApiReviewFindingType.Contract, "Response matches contract schema", ApiReviewCheckResult.NotTested, "No JSON success body to compare."));
                }
            }

            // Drift versus previous run
            if (baseline is not null && baseline.OperationShapes.TryGetValue(key, out var previousShape) && exec.Shape.Count > 0 && exec.StatusCode is >= 200 and < 300)
            {
                var drift = ContractValidation.Drift(key, previousShape, exec.Shape, target.TargetId, display);
                foreach (var f in drift) Add(targetFindings, findings, f);
                opChecks.Add(Check("drift-shape", ApiReviewFindingType.Drift, "No drift since previous review", drift.Any(f => f.Drift == ApiReviewDriftClassification.Breaking) ? ApiReviewCheckResult.Fail : drift.Count > 0 ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass, $"{drift.Count} change(s) vs {baseline.RecordedAt:yyyy-MM-dd}."));
                if (baseline.OperationStatuses.TryGetValue(key, out var previousStatus) && previousStatus != exec.StatusCode)
                    Add(targetFindings, findings, Finding(target, "drift-status-change", ApiReviewSeverity.Medium, ApiReviewFindingType.Drift, display, "Drift", $"Response status changed {previousStatus} → {exec.StatusCode}", "The operation answered a different status than in the previous review.", "Verify the change is intentional.", [$"Previous: {previousStatus}", $"Current: {exec.StatusCode}"], ApiReviewCheckResult.Warning, ApiReviewDriftClassification.PotentiallyBreaking));
            }

            // Cache headers on GET
            var cache = exec.Headers.TryGetValue("cache-control", out var cc) ? cc : null;
            opChecks.Add(Check("rest-cache-control", ApiReviewFindingType.Rest, "Cache-Control present", op.Method != "GET" ? ApiReviewCheckResult.NotApplicable : cache is null ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass, cache ?? "absent"));

            // Error leakage on any response
            if (exec.Leaks.Count > 0)
                Add(targetFindings, findings, Finding(target, "errors-leak", ApiReviewSeverity.High, ApiReviewFindingType.Errors, display, "Error leakage", "Response body contains internal error details", "Stack traces, exception types, file paths or connection details were detected in the response body (content redacted).", "Return ProblemDetails without internal details; log the exception server-side.", exec.Leaks.Select(l => $"Indicator: {l}").ToList()));

            var overall = Worst(opChecks.Select(c => c.Result).Where(r => r is not (ApiReviewCheckResult.NotApplicable or ApiReviewCheckResult.NotTested)));
            operations.Add(new ApiReviewOperationResult
            {
                Display = display, Method = op.Method, Path = op.Path, AccessMode = mode, Executed = true, StatusCode = exec.StatusCode, ContentType = exec.ContentType, ElapsedMs = exec.ElapsedMs,
                ContentLength = exec.PayloadBytes, Body = exec.Body, Result = overall, Checks = opChecks, ContractMatched = contractMatched, ShapeEntryCount = exec.Shape.Count,
            });
        }
        foreach (var op in unsafeOps.Take(20))
            operations.Add(new ApiReviewOperationResult { Display = op.Display, Method = op.Method, Path = op.Path, AccessMode = mode, Executed = false, Result = ApiReviewCheckResult.ManualReview, Note = "Write operation observed; not executed by the automated review (read-only policy)." });

        // Service-level: security headers, CORS, error handling probes
        List<SecurityHeaderEvaluation> headerEvaluations = [];
        ApiAuthenticationEnforcementResult? enforcement = target.AuthRequired ? null : NotApplicableEnforcement;
        if (primary is not null)
        {
            if (target.AuthRequired && mode == ApiReviewAccessMode.AuthenticatedHttp)
                enforcement = await RestAuthenticationEnforcementAsync(target, request, safeOps, statuses, checks, targetFindings, findings, ct);
            checks.AddRange(SecurityChecks(target, request, primary, targetFindings, findings, out headerEvaluations));
            checks.AddRange(await CorsChecksAsync(target, request, mode, primary, targetFindings, findings, ct));
            if (request.Policy.ErrorHandlingProbes && !productionLike)
                checks.AddRange(await RestErrorHandlingProbesAsync(target, request, mode, targetFindings, findings, ct));
            else checks.Add(Check("errors-unknown-route", ApiReviewFindingType.Errors, "Unknown route handling", ApiReviewCheckResult.NotTested, "Error probes disabled by policy."));
            var rateLimit = primary.Headers.Keys.Any(k => k.StartsWith("x-ratelimit", StringComparison.OrdinalIgnoreCase) || k.StartsWith("ratelimit", StringComparison.OrdinalIgnoreCase) || k == "retry-after");
            checks.Add(Check("rest-rate-limit-headers", ApiReviewFindingType.Security, "Rate-limit headers", rateLimit ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.ManualReview, rateLimit ? "Rate-limit headers exposed." : "No rate-limit headers observed; rate limiting is not load-tested here (informational)."));
            checks.Add(CompressionCheck(executedRequests.Select(e => new CompressionSample(e.Display, e.Exec.Mode, e.Exec.ContentType, e.Exec.PayloadBytes,
                e.Exec.Headers.TryGetValue("content-encoding", out var encoding) ? encoding : null, e.Exec.Body?.TransferBytes)).ToList(), request.Policy));
            if (AverageLatencyCheck(executedRequests.Select(e => e.Exec.ElapsedMs).ToList(), request.Policy, "review request") is { } average)
            {
                checks.Add(average);
                logger.LogInformation("Average API latency for target {TargetId}: {Result} ({Samples} sample(s)).", target.TargetId, average.Result, executedRequests.Count(e => e.Exec.ElapsedMs is not null));
            }
        }
        else checks.Add(Check("rest-reachability", ApiReviewFindingType.Rest, "Reachability", ApiReviewCheckResult.Fail, "No operation could be executed."));

        // GraphQL-independent drift for the contract hash
        if (baseline?.ContractHash is { } previousHash && contractReview is not null && previousHash != contractReview.Hash)
            Add(targetFindings, findings, Finding(target, "drift-contract-changed", ApiReviewSeverity.Info, ApiReviewFindingType.Drift, target.ContractSource ?? target.Url, "Contract version", "OpenAPI contract changed since the previous review", $"Operation count {baseline.ContractOperationCount} → {contractReview.Operations.Count}.", "Review the contract diff and re-validate consumers.", [$"Previous hash: {previousHash}", $"Current hash: {contractReview.Hash}"], ApiReviewCheckResult.Warning, ApiReviewDriftClassification.Informational));

        var executed = operations.Count(o => o.Executed);
        var status = executed == 0 ? ApiReviewTargetStatus.NotTested : executed < safeOps.Count ? ApiReviewTargetStatus.PartiallyCompleted : ApiReviewTargetStatus.Completed;
        return new ApiReviewTargetResult
        {
            Target = target, AccessMode = mode, AccessReason = reason, Status = status, Operations = operations, Contract = contractSummary, Checks = checks, FindingCount = executed == 0 && contractReview is null ? null : targetFindings.Count,
            SecurityHeaders = headerEvaluations, AuthenticationEnforcement = enforcement ?? NotVerifiedEnforcement("No operation of this authenticated target could be executed, so no anonymous comparison was made."),
            Baseline = new ApiReviewBaseline { TargetId = target.TargetId, RecordedAt = DateTimeOffset.UtcNow, ContractHash = contractReview?.Hash, ContractOperationCount = contractReview?.Operations.Count, OperationShapes = shapes, OperationStatuses = statuses },
        };
    }

    private async Task<(OpenApiReviewResult? Review, NormalizedContract? Contract, ApiReviewContractSummary Summary)> ReviewOpenApiAsync(ApiReviewTarget target, CancellationToken ct)
    {
        if (target.ContractRef is { Length: > 0 } reference)
        {
            // A stored contract version selected for this target: used as is (no fetch), and its identity is the contract source shown.
            // A source contract (the OpenAPI file of the Source Analysis snapshot the binding found) is compared the same way, from the text the
            // snapshot retained; a snapshot imported before documents were retained has none, which is a limitation, not a failure.
            var fromSource = ApiReviewSourceContractRef.TryParse(reference, out _, out var sourcePath);
            var label = fromSource ? $"Source contract {sourcePath}" : $"Stored contract {reference}";
            var stored = storedContracts is null ? null : await storedContracts.GetAsync(reference, ct);
            if (stored is null && fromSource)
                return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = label, Available = false, Status = ApiReviewCheckResult.NotTested,
                    Note = $"The Source Analysis snapshot has no stored text for {sourcePath} (imported before documents were kept). Import the source ZIP again to compare against it." });
            if (stored is null) return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = label, Available = false, Status = ApiReviewCheckResult.Fail, Note = $"Stored contract {reference} was not found." });
            if (stored.Protocol != "Rest") return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = label, Available = false, Status = ApiReviewCheckResult.Fail, Note = $"{reference} is a GraphQL schema, not an OpenAPI contract." });
            if (stored.Json is not { } storedJson)
                return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = label, Available = false, Status = ApiReviewCheckResult.NotTested,
                    Note = fromSource ? $"{sourcePath} could not be read as an OpenAPI document." : $"{reference} was imported from a Source Analysis snapshot without the document text; the contract review needs the document." });
            return ReviewDocument(storedJson, label, target);
        }
        var source = target.ContractSource!;
        {
            var fetched = await contracts.FetchAsync(source, ct);
            if (fetched.Status == ContractFetchStatus.Refused)
                return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = source, Available = false, Status = ApiReviewCheckResult.Blocked, Note = $"Contract URL refused by the contract-source policy: {fetched.Problem}" });
            if (fetched.Status == ContractFetchStatus.HttpError)
                return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = source, Available = false, Status = fetched.HttpStatus is 401 or 403 ? ApiReviewCheckResult.Blocked : ApiReviewCheckResult.Fail, Note = fetched.Problem });
            if (fetched.Status == ContractFetchStatus.Unreachable)
                return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = source, Available = false, Status = ApiReviewCheckResult.NotTested, Note = $"Contract not reachable: {fetched.Problem}" });
            if (fetched.Text is not { } json)
                return (null, null, new ApiReviewContractSummary { Kind = "OpenAPI", Source = source, Available = false, Status = ApiReviewCheckResult.NotTested, Note = $"Contract could not be read: {fetched.Problem}" });
            return ReviewDocument(json, source, target);
        }
    }

    private static string TrimBase(string path, string basePath) => basePath.Length > 1 && path.StartsWith(basePath, StringComparison.OrdinalIgnoreCase) ? path[basePath.Length..] : path;

    /// <summary>Historical AQR header policy, used only when the request carries no Target Environment expectations (older clients).</summary>
    internal static readonly string[] LegacyExpectedHeaders = ["Strict-Transport-Security", "X-Content-Type-Options"];

    /// <summary>
    /// Transport and disclosure posture of the primary response. Security headers follow the Target Environment's expected headers
    /// (<see cref="ApiReviewPolicy.ExpectedSecurityHeaders"/>): an expected transport header that is absent is a finding, a header the
    /// environment does not require is only observed, and document-level headers (CSP, X-Frame-Options, Referrer-Policy,
    /// Permissions-Policy) are recorded but evaluated on the frontend document by FQR HTTP Security, not on API responses.
    /// </summary>
    private List<ApiReviewCheck> SecurityChecks(ApiReviewTarget target, ApiReviewRunRequest request, Exec primary, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings,
        out List<SecurityHeaderEvaluation> headerEvaluations)
    {
        var checks = new List<ApiReviewCheck>();
        var h = primary.Headers;
        var https = string.Equals(target.Scheme, "https", StringComparison.OrdinalIgnoreCase);
        checks.Add(Check("sec-tls", ApiReviewFindingType.Security, "TLS", https ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Fail, https ? "HTTPS (URL scheme only; the certificate is not inspected)" : "Plain HTTP"));
        if (!https)
            Add(targetFindings, findings, Finding(target, "sec-no-tls", ApiReviewSeverity.High, ApiReviewFindingType.Security, target.Origin, "TLS", "API served over plain HTTP", "Unencrypted API traffic exposes tokens and data.", "Serve the API over HTTPS only.", [target.Origin]));

        var configured = request.Policy.ExpectedSecurityHeaders;
        var source = configured is null ? "BirkNext default (no Target Environment expectations in this request)" : "Target Environment API review safety settings";
        headerEvaluations = SecurityHeaderExpectations.Evaluate(h, configured ?? [.. LegacyExpectedHeaders], apiResponse: true, https);
        foreach (var e in headerEvaluations)
        {
            var (id, title) = e.Header switch
            {
                "Strict-Transport-Security" => ("sec-hsts", "Strict-Transport-Security"),
                "X-Content-Type-Options" => ("sec-xcto", "X-Content-Type-Options: nosniff"),
                _ => ($"sec-header-{e.Header.ToLowerInvariant()}", e.Header),
            };
            var result = e.Result switch
            {
                SecurityHeaderOutcome.Pass => ApiReviewCheckResult.Pass,
                SecurityHeaderOutcome.Missing => ApiReviewCheckResult.Warning,
                _ => ApiReviewCheckResult.NotApplicable,
            };
            checks.Add(Check(id, ApiReviewFindingType.Security, title, result, $"{(e.Present ? e.ObservedValue ?? "present" : "absent")} — {e.Note}", [$"Expectation source: {source}"]));
            if (e.Result != SecurityHeaderOutcome.Missing) continue;
            if (e.Header == "Strict-Transport-Security")
                Add(targetFindings, findings, Finding(target, "sec-no-hsts", ApiReviewSeverity.Low, ApiReviewFindingType.Security, target.Origin, "HSTS", "HSTS header missing on API responses", "Strict-Transport-Security is expected by the Target Environment but absent; browsers will not pin HTTPS for this host.", "Add Strict-Transport-Security with a long max-age.", [$"Expectation source: {source}"], ApiReviewCheckResult.Warning));
            else if (e.Header == "X-Content-Type-Options")
                Add(targetFindings, findings, Finding(target, "sec-no-xcto", ApiReviewSeverity.Low, ApiReviewFindingType.Security, target.Origin, "Content type sniffing", "X-Content-Type-Options missing", "X-Content-Type-Options: nosniff is expected by the Target Environment but absent; browsers may MIME-sniff API responses.", "Add X-Content-Type-Options: nosniff.", [$"Expectation source: {source}"], ApiReviewCheckResult.Warning));
        }
        var cache = h.TryGetValue("cache-control", out var cc) ? cc : null;
        checks.Add(Check("sec-cache-control", ApiReviewFindingType.Security, "Cache-Control on API responses", cache is null ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass, cache ?? "absent"));
        if (cache is null)
            Add(targetFindings, findings, Finding(target, "sec-no-cache-control", ApiReviewSeverity.Low, ApiReviewFindingType.Security, target.Origin, "Cache-Control", "No Cache-Control on API responses", "Authenticated API data without Cache-Control may be cached by intermediaries.", "Send Cache-Control: no-store (or explicit private caching) on API responses.", [], ApiReviewCheckResult.Warning));
        var server = h.TryGetValue("server", out var sv) ? sv : h.TryGetValue("x-powered-by", out var xp) ? xp : null;
        checks.Add(Check("sec-server-disclosure", ApiReviewFindingType.Security, "Server technology disclosure", server is null ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Warning, server is null ? "No Server/X-Powered-By header." : $"Server header present: {server}"));
        if (server is not null)
            Add(targetFindings, findings, Finding(target, "sec-server-disclosure", ApiReviewSeverity.Info, ApiReviewFindingType.Security, target.Origin, "Server header", "Server technology disclosed", "The Server / X-Powered-By header reveals implementation details (informational).", "Remove or neutralize the header.", [$"Header value: {server}"], ApiReviewCheckResult.Warning));
        return checks;
    }

    private async Task<List<ApiReviewCheck>> CorsChecksAsync(ApiReviewTarget target, ApiReviewRunRequest request, ApiReviewAccessMode mode, Exec primary, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var checks = new List<ApiReviewCheck>();
        var h = new Dictionary<string, string>(primary.Headers, StringComparer.OrdinalIgnoreCase);
        // Preflight probe (OPTIONS with Origin) is always anonymous: browsers never send credentials on preflight, so this is safe and representative.
        var origin = request.FrontendOrigin ?? request.Environment.TargetUrl;
        int? frontendPreflightStatus = null;
        var frontendPreflightHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Uri.TryCreate(origin, UriKind.Absolute, out var originUri))
        {
            try
            {
                using var preflight = new HttpRequestMessage(HttpMethod.Options, $"{target.Origin}{target.BasePath}");
                preflight.Headers.TryAddWithoutValidation("Origin", originUri.GetLeftPart(UriPartial.Authority));
                preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "GET");
                preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "authorization, content-type");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var response = await publicClient.SendAsync(preflight, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                frontendPreflightStatus = (int)response.StatusCode;
                foreach (var name in new[] { "access-control-allow-origin", "access-control-allow-credentials", "access-control-allow-methods", "access-control-allow-headers", "vary" })
                    if (response.Headers.TryGetValues(name, out var values)) { h[name] = string.Join(", ", values); frontendPreflightHeaders[name] = h[name]; }
                checks.Add(Check("cors-preflight", ApiReviewFindingType.Security, "CORS preflight", (int)response.StatusCode < 400 ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Warning, $"OPTIONS → HTTP {(int)response.StatusCode} for Origin {originUri.GetLeftPart(UriPartial.Authority)} (the frontend's own origin; configured and foreign origins are probed separately when the environment permits active probes)."));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                checks.Add(Check("cors-preflight", ApiReviewFindingType.Security, "CORS preflight", ApiReviewCheckResult.NotTested, $"Preflight probe failed ({ex.GetType().Name})."));
            }
        }
        var allowOrigin = h.TryGetValue("access-control-allow-origin", out var ao) ? ao.Trim() : null;
        var credentials = h.TryGetValue("access-control-allow-credentials", out var acc) && acc.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
        var methods = h.TryGetValue("access-control-allow-methods", out var am) ? am : null;
        var headers = h.TryGetValue("access-control-allow-headers", out var ah) ? ah : null;
        var evidence = new List<string> { $"Access-Control-Allow-Origin: {allowOrigin ?? "absent"}", $"Access-Control-Allow-Credentials: {(credentials ? "true" : "absent/false")}" };
        if (methods is not null) evidence.Add($"Access-Control-Allow-Methods: {methods}");
        if (headers is not null) evidence.Add($"Access-Control-Allow-Headers: {headers}");
        if (allowOrigin == "*" && credentials)
        {
            checks.Add(Check("cors-policy", ApiReviewFindingType.Security, "CORS policy", ApiReviewCheckResult.Fail, "Wildcard origin with credentials.", evidence));
            Add(targetFindings, findings, Finding(target, "cors-wildcard-credentials", ApiReviewSeverity.High, ApiReviewFindingType.Security, target.Origin, "CORS", "Wildcard CORS origin combined with credentials", "Access-Control-Allow-Origin: * together with Allow-Credentials: true is an invalid and dangerous combination.", "Restrict origins to an explicit allowlist when credentials are allowed.", evidence));
        }
        else if (allowOrigin == "*" && target.AuthRequired)
        {
            checks.Add(Check("cors-policy", ApiReviewFindingType.Security, "CORS policy", ApiReviewCheckResult.Warning, "Wildcard origin on an authenticated API.", evidence));
            Add(targetFindings, findings, Finding(target, "cors-wildcard-authenticated", ApiReviewSeverity.Medium, ApiReviewFindingType.Security, target.Origin, "CORS", "Permissive CORS (any origin) on an authenticated API", "Any web origin may call the API from a browser; exploitability is not asserted automatically.", "Restrict Access-Control-Allow-Origin to the known frontend origins.", evidence, ApiReviewCheckResult.Warning));
        }
        else if (allowOrigin is not null && originUri is not null && string.Equals(allowOrigin, originUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            checks.Add(Check("cors-policy", ApiReviewFindingType.Security, "CORS policy", ApiReviewCheckResult.Pass, "Origin allowlisted for the frontend origin.", evidence));
        else if (allowOrigin is null)
            checks.Add(Check("cors-policy", ApiReviewFindingType.Security, "CORS policy", ApiReviewCheckResult.ManualReview, "No CORS headers observed; if the frontend calls this API from a different origin, verify the policy manually.", evidence));
        else
            checks.Add(Check("cors-policy", ApiReviewFindingType.Security, "CORS policy", ApiReviewCheckResult.Pass, "Explicit origin policy.", evidence));
        if (methods is not null && methods.Contains('*'))
            Add(targetFindings, findings, Finding(target, "cors-any-method", ApiReviewSeverity.Low, ApiReviewFindingType.Security, target.Origin, "CORS", "CORS allows any method", "Access-Control-Allow-Methods: * is broader than the API needs.", "List the methods the frontend actually uses.", evidence, ApiReviewCheckResult.Warning));
        checks.AddRange(await CrossOriginProbesAsync(target, request, originUri, frontendPreflightStatus, frontendPreflightHeaders, targetFindings, findings, ct));
        return checks;
    }

    private async Task<List<ApiReviewCheck>> RestErrorHandlingProbesAsync(ApiReviewTarget target, ApiReviewRunRequest request, ApiReviewAccessMode mode, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var checks = new List<ApiReviewCheck>();
        var url = $"{target.Origin}{target.BasePath.TrimEnd('/')}/{UnknownRouteSegment}";
        var exec = await ExecuteRestAsync(request, mode, "GET", url, ct);
        if (!exec.Executed) { checks.Add(Check("errors-unknown-route", ApiReviewFindingType.Errors, "Unknown route handling", ApiReviewCheckResult.NotTested, exec.Message)); return checks; }
        var display = $"GET {target.BasePath.TrimEnd('/')}/<unknown>";
        var status = exec.StatusCode;
        var correct = status is 404 or 400 or 405 or 401 or 403;
        checks.Add(Check("errors-unknown-route", ApiReviewFindingType.Errors, "Unknown route handling", correct ? ApiReviewCheckResult.Pass : status >= 500 ? ApiReviewCheckResult.Fail : ApiReviewCheckResult.Warning, $"HTTP {status}{(exec.ProblemDetails ? " (ProblemDetails)" : "")}."));
        if (status is >= 200 and < 300)
            Add(targetFindings, findings, Finding(target, "errors-unknown-route-200", ApiReviewSeverity.Medium, ApiReviewFindingType.Errors, display, "Unknown route", "Unknown route answers 2xx", $"An unknown API route returned HTTP {status}{(JsonBodyInspector.IsJsonMediaType(exec.ContentType) ? "" : " with a non-JSON body (SPA fallback?)")}.", "Return 404 with a problem document for unknown API routes; exclude /api from SPA fallback.", [$"HTTP {status}", $"Content-Type: {exec.ContentType ?? "absent"}"], ApiReviewCheckResult.Warning));
        else if (status >= 500)
            Add(targetFindings, findings, Finding(target, "errors-unknown-route-5xx", ApiReviewSeverity.High, ApiReviewFindingType.Errors, display, "Unknown route", $"Unknown route causes HTTP {status}", "Routing errors surface as server errors.", "Handle unknown routes with 404.", [$"HTTP {status}"]));
        if (!exec.BodyInspected)
        {
            checks.Add(Check("errors-format", ApiReviewFindingType.Errors, "Consistent error format (ProblemDetails)", ApiReviewCheckResult.NotTested, $"Not tested: {exec.BodyNotInspectedReason}"));
            checks.Add(Check("errors-leak", ApiReviewFindingType.Errors, "No internal details in error responses", ApiReviewCheckResult.NotTested, $"Not tested: {exec.BodyNotInspectedReason}"));
            return checks;
        }
        var structured = exec.ProblemDetails || (exec.JsonValid == true && exec.Shape.Any(s => s.Path is "$.title" or "$.message" or "$.error" or "$.errors" or "$.code"));
        checks.Add(Check("errors-format", ApiReviewFindingType.Errors, "Consistent error format (ProblemDetails)", status >= 400 ? (exec.ProblemDetails ? ApiReviewCheckResult.Pass : structured ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Warning) : ApiReviewCheckResult.NotApplicable,
            exec.ProblemDetails ? "RFC 7807 ProblemDetails." : structured ? "Structured JSON error without ProblemDetails." : "Unstructured error body."));
        if (status >= 400 && !exec.ProblemDetails)
            Add(targetFindings, findings, Finding(target, "errors-format", ApiReviewSeverity.Low, ApiReviewFindingType.Errors, display, "Error format", "Error responses do not use ProblemDetails", structured ? "Errors are structured JSON but not RFC 7807." : "Error body is not a structured JSON document.", "Use application/problem+json with type/title/status/detail/traceId.", [$"Content-Type: {exec.ContentType ?? "absent"}"], ApiReviewCheckResult.Warning));
        checks.Add(Check("errors-leak", ApiReviewFindingType.Errors, "No internal details in error responses", exec.Leaks.Count == 0 ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Fail, exec.Leaks.Count == 0 ? "No indicators." : string.Join(", ", exec.Leaks)));
        if (exec.Leaks.Count > 0)
            Add(targetFindings, findings, Finding(target, "errors-leak", ApiReviewSeverity.High, ApiReviewFindingType.Errors, display, "Error leakage", "Error response leaks internal details", "Stack trace / exception / path indicators detected in the error body (content redacted).", "Disable developer exception pages and return ProblemDetails.", exec.Leaks.Select(l => $"Indicator: {l}").ToList()));
        return checks;
    }

    // ── Authentication enforcement (deliberate anonymous probe) ──────────────────

    private static readonly ApiAuthenticationEnforcementResult NotApplicableEnforcement = new()
    {
        Status = ApiAuthenticationEnforcementStatus.NotApplicable, Reason = "Not applicable: the target does not require authentication (no bearer observed or configured).",
    };

    private static ApiAuthenticationEnforcementResult NotVerifiedEnforcement(string reason) => new() { Status = ApiAuthenticationEnforcementStatus.NotVerified, Reason = reason };

    /// <summary>Sign-in, token and session endpoints are never probed: the check is about protected resources, not about the login flow.</summary>
    internal static bool IsAuthenticationFlowPath(string path)
    {
        var tokens = path.ToLowerInvariant().Split(['/', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(t => t is "login" or "logout" or "signin" or "signout" or "token" or "tokens" or "oauth" or "oauth2" or "authorize" or "session" or "sessions"
            or "password" or "connect" or "saml" or "openid" or "callback" || t.StartsWith("auth", StringComparison.Ordinal) || t.StartsWith("login", StringComparison.Ordinal));
    }

    /// <summary>
    /// Authentication enforcement for an authenticated REST target: resend ONE already-reviewed safe GET (one the credential reached) with no
    /// credential through the anonymous client. 401/403 = Verified; a JSON body = potentially unexpectedly public; 404 is not a verdict
    /// (anti-disclosure is legitimate); redirects are not followed. Never a login/token endpoint, never a write method.
    /// </summary>
    private async Task<ApiAuthenticationEnforcementResult> RestAuthenticationEnforcementAsync(ApiReviewTarget target, ApiReviewRunRequest request, IReadOnlyList<ApiReviewOperation> safeOps,
        IReadOnlyDictionary<string, int> authenticatedStatuses, List<ApiReviewCheck> checks, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var candidate = safeOps
            .Where(o => o.Method == "GET" && !o.Path.Contains('{') && !IsAuthenticationFlowPath(o.Path) && authenticatedStatuses.ContainsKey($"{o.Method} {o.Path}"))
            .OrderBy(o => authenticatedStatuses[$"{o.Method} {o.Path}"] is >= 200 and < 300 ? 0 : 1).ThenBy(o => o.AuthObserved ? 0 : 1).ThenBy(o => o.Path, StringComparer.Ordinal)
            .FirstOrDefault();
        if (candidate is null)
        {
            var none = NotVerifiedEnforcement("Not verified: no reviewed safe GET operation is available for an anonymous comparison (sign-in and token endpoints are never probed).");
            checks.Add(Check("auth-enforcement", ApiReviewFindingType.AccessControl, "Authentication enforced without credential", ApiReviewCheckResult.NotTested, none.Reason));
            return none;
        }
        var probe = $"GET {candidate.Path}";
        var authenticatedStatus = authenticatedStatuses[probe];
        var exec = await ExecuteRestAsync(request, ApiReviewAccessMode.PublicHttp, "GET", $"{target.Origin}{candidate.Path}", ct);
        logger.LogInformation("Authentication enforcement probe for target {TargetId}: anonymous {Probe} → {Status}.", target.TargetId, probe, exec.Executed ? exec.StatusCode.ToString() : "not executed");
        var evidence = new List<string> { $"Anonymous: {(exec.Executed ? $"HTTP {exec.StatusCode}" : exec.Message)}", $"With credential (same run): HTTP {authenticatedStatus}" };
        ApiAuthenticationEnforcementResult Result(ApiAuthenticationEnforcementStatus status, string reason) =>
            new() { Status = status, Probe = probe, StatusCode = exec.Executed ? exec.StatusCode : null, AuthenticatedStatusCode = authenticatedStatus, Reason = reason, Evidence = evidence };
        var result = !exec.Executed ? Result(ApiAuthenticationEnforcementStatus.NotVerified, $"Not verified: the anonymous request did not complete ({exec.Message}).")
            : exec.StatusCode == 401 ? Result(ApiAuthenticationEnforcementStatus.Verified, "HTTP 401 without a credential: authentication is required.")
            : exec.StatusCode == 403 ? Result(ApiAuthenticationEnforcementStatus.Verified, "HTTP 403 without a credential: access is denied. This is denial evidence only; authorization of authenticated identities is not assessed.")
            : exec.StatusCode is >= 200 and < 300 && exec.JsonValid == true && exec.Shape.Count > 0 && !exec.ProblemDetails
                ? Result(ApiAuthenticationEnforcementStatus.UnexpectedlyPublic, $"HTTP {exec.StatusCode} with a JSON body ({exec.Shape.Count} structural paths) without a credential: the resource may be unexpectedly public.")
            : exec.StatusCode is >= 200 and < 300 ? Result(ApiAuthenticationEnforcementStatus.NotVerified, $"HTTP {exec.StatusCode} without a credential but no JSON content (for example an SPA fallback page): neither enforcement nor exposure is shown.")
            : exec.StatusCode == 404 ? Result(ApiAuthenticationEnforcementStatus.NotVerified, "HTTP 404 without a credential: may be deliberate anti-disclosure; treated as neither a pass nor a failure.")
            : exec.StatusCode is >= 300 and < 400 ? Result(ApiAuthenticationEnforcementStatus.NotVerified, $"HTTP {exec.StatusCode} redirect without a credential (often to sign-in); redirects are not followed, so this is not an API-level denial.")
            : Result(ApiAuthenticationEnforcementStatus.NotVerified, $"HTTP {exec.StatusCode} without a credential: neither an authentication denial nor protected content.");
        checks.Add(Check("auth-enforcement", ApiReviewFindingType.AccessControl, "Authentication enforced without credential", EnforcementCheckResult(result.Status), result.Reason, evidence));
        if (result.Status == ApiAuthenticationEnforcementStatus.UnexpectedlyPublic)
            Add(targetFindings, findings, Finding(target, "rest-unexpectedly-public", ApiReviewSeverity.Medium, ApiReviewFindingType.AccessControl, probe, "Authentication", "Protected endpoint answers without authentication",
                "The same read-only request that was reviewed with the credential returned JSON content when it was sent without any credential. The resource may be intentionally public; otherwise authentication is not enforced.",
                "Confirm whether the endpoint is intentionally public; otherwise require authentication.", evidence, ApiReviewCheckResult.Warning));
        return result;
    }

    /// <summary>
    /// GraphQL authentication enforcement: the safe <c>query { __typename }</c> without a credential. 401/403 or an error envelope without
    /// data = Verified; data = the endpoint accepts anonymous queries (endpoint level — field-level authorization is not assessed).
    /// </summary>
    private async Task<ApiAuthenticationEnforcementResult> GraphQlAuthenticationEnforcementAsync(ApiReviewTarget target, ApiReviewRunRequest request, int authenticatedStatus,
        List<ApiReviewCheck> checks, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var exec = await ExecuteGraphQlAsync(request, ApiReviewAccessMode.PublicHttp, target.Url, TypenameProbe, ct);
        logger.LogInformation("Authentication enforcement probe for target {TargetId}: anonymous __typename → {Status}.", target.TargetId, exec.Executed ? exec.StatusCode.ToString() : "not executed");
        var evidence = new List<string>
        {
            $"Anonymous: {(exec.Executed ? $"HTTP {exec.StatusCode}; data {(exec.GraphQlHasData == true ? "present" : "absent")}; {exec.GraphQlErrors ?? 0} error(s)" : exec.Message)}",
            $"With credential (same run): HTTP {authenticatedStatus}",
        };
        ApiAuthenticationEnforcementResult Result(ApiAuthenticationEnforcementStatus status, string reason) =>
            new() { Status = status, Probe = TypenameProbe, StatusCode = exec.Executed ? exec.StatusCode : null, AuthenticatedStatusCode = authenticatedStatus, Reason = reason, Evidence = evidence };
        var result = !exec.Executed ? Result(ApiAuthenticationEnforcementStatus.NotVerified, $"Not verified: the anonymous query did not complete ({exec.Message}).")
            : exec.StatusCode is 401 or 403 ? Result(ApiAuthenticationEnforcementStatus.Verified, $"HTTP {exec.StatusCode} without a credential: the endpoint requires authentication.")
            : exec.StatusCode is >= 200 and < 300 && exec.GraphQlHasData == true ? Result(ApiAuthenticationEnforcementStatus.UnexpectedlyPublic, $"HTTP {exec.StatusCode} with GraphQL data without a credential: the endpoint accepts anonymous queries (field-level authorization was not assessed).")
            : exec.StatusCode is >= 200 and < 300 && exec.GraphQlErrors is > 0 ? Result(ApiAuthenticationEnforcementStatus.Verified, $"HTTP {exec.StatusCode} with a GraphQL error envelope and no data without a credential: the query was refused.")
            : exec.StatusCode == 404 ? Result(ApiAuthenticationEnforcementStatus.NotVerified, "HTTP 404 without a credential: may be deliberate anti-disclosure; treated as neither a pass nor a failure.")
            : Result(ApiAuthenticationEnforcementStatus.NotVerified, $"HTTP {exec.StatusCode} without a credential: neither an authentication denial nor data.");
        checks.Add(Check("auth-enforcement", ApiReviewFindingType.AccessControl, "Authentication enforced without credential", EnforcementCheckResult(result.Status), result.Reason, evidence));
        if (result.Status == ApiAuthenticationEnforcementStatus.UnexpectedlyPublic)
            Add(targetFindings, findings, Finding(target, "gql-unexpectedly-public", ApiReviewSeverity.Medium, ApiReviewFindingType.AccessControl, target.Url, "Authentication", "GraphQL endpoint answers queries without authentication",
                "An anonymous query { __typename } returned data although the endpoint was reviewed with a credential. Fields may still enforce authorization individually; that was not assessed.",
                "Confirm field-level authorization or require authentication at the endpoint.", evidence, ApiReviewCheckResult.Warning));
        return result;
    }

    private static ApiReviewCheckResult EnforcementCheckResult(ApiAuthenticationEnforcementStatus status) => status switch
    {
        ApiAuthenticationEnforcementStatus.Verified => ApiReviewCheckResult.Pass,
        ApiAuthenticationEnforcementStatus.UnexpectedlyPublic => ApiReviewCheckResult.Warning,
        ApiAuthenticationEnforcementStatus.NotApplicable => ApiReviewCheckResult.NotApplicable,
        _ => ApiReviewCheckResult.NotTested,
    };

    // ── GraphQL ─────────────────────────────────────────────────────────────────

    private async Task<ApiReviewTargetResult> ReviewGraphQlAsync(ApiReviewTarget target, ApiReviewRunRequest request, ApiReviewAccessMode mode, string reason, string? action,
        ApiReviewBaseline? baseline, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var targetFindings = new List<ApiReviewFinding>();
        var checks = new List<ApiReviewCheck>();
        var endpoint = target.Url;
        var observed = target.Operations.Where(o => o.OperationType != GraphQlOperationType.None).ToList();
        if (mode is ApiReviewAccessMode.Unavailable or ApiReviewAccessMode.ManualOnly or ApiReviewAccessMode.Blocked)
        {
            // Compatibility needs a schema and the documents, not access: a configured artifact still lets it run.
            var blockedArtifact = await ResolveSchemaArtifactAsync(target, request, ct);
            var blockedCompatibility = AssessCompatibility(target, null, blockedArtifact, $"Not attempted — {reason}", observed, endpoint);
            foreach (var f in GraphQlOperationCompatibility.Findings(blockedCompatibility, target.TargetId, clientTechnology)) Add(targetFindings, findings, f);
            return new ApiReviewTargetResult
            {
                Target = target, AccessMode = mode, AccessReason = reason, RequiredAction = action, Status = ApiReviewTargetStatus.Blocked, FindingCount = null,
                AuthenticationEnforcement = target.AuthRequired ? NotVerifiedEnforcement($"Not verified: the target was not executed ({reason})") : NotApplicableEnforcement,
                Operations = CompatibilityRows(blockedCompatibility, target, mode, ApiReviewCheckResult.Blocked, reason),
                GraphQlCompatibility = blockedCompatibility, GraphQlOperationMatches = Matches(blockedCompatibility),
            };
        }

        // 1. Safe query: __typename against the discovered/configured endpoint (never an assumed path).
        var probe = await ExecuteGraphQlAsync(request, mode, endpoint, TypenameProbe, ct);
        var prints = serverFingerprints[target.TargetId] = [.. probe.ServerFingerprints ?? []];
        var operations = new List<ApiReviewOperationResult>();
        if (!probe.Executed)
        {
            checks.Add(Check("gql-reachability", ApiReviewFindingType.GraphQl, "Endpoint answers a safe query", probe.Timeout ? ApiReviewCheckResult.NotTested : ApiReviewCheckResult.Blocked, probe.Message));
            var unreachedArtifact = await ResolveSchemaArtifactAsync(target, request, ct);
            var unreachedCompatibility = AssessCompatibility(target, null, unreachedArtifact, $"Not attempted — {probe.Message}", observed, endpoint);
            foreach (var f in GraphQlOperationCompatibility.Findings(unreachedCompatibility, target.TargetId, clientTechnology)) Add(targetFindings, findings, f);
            return new ApiReviewTargetResult
            {
                Target = target, AccessMode = mode, AccessReason = reason, Status = ApiReviewTargetStatus.NotTested, Checks = checks, FindingCount = null, RequiredAction = probe.Message,
                AuthenticationEnforcement = target.AuthRequired ? NotVerifiedEnforcement($"Not verified: the endpoint did not answer the safe query ({probe.Message})") : NotApplicableEnforcement,
                Operations = CompatibilityRows(unreachedCompatibility, target, mode, ApiReviewCheckResult.NotTested, "Observed operation; not executed."),
                GraphQlCompatibility = unreachedCompatibility, GraphQlOperationMatches = Matches(unreachedCompatibility),
            };
        }
        var json = JsonBodyInspector.IsJsonMediaType(probe.ContentType);
        var ok = probe.StatusCode is >= 200 and < 300 && probe.GraphQlHasData == true;
        checks.Add(Check("gql-reachability", ApiReviewFindingType.GraphQl, "Endpoint answers query { __typename }", ok ? ApiReviewCheckResult.Pass : probe.StatusCode is 401 or 403 ? ApiReviewCheckResult.Fail : ApiReviewCheckResult.Fail, $"HTTP {probe.StatusCode} via {Label(mode)}; data {(probe.GraphQlHasData == true ? "present" : "absent")}, {probe.GraphQlErrors ?? 0} error(s)."));
        checks.Add(Check("gql-content-type", ApiReviewFindingType.GraphQl, "JSON content type", json ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Warning, probe.ContentType ?? "absent"));
        if (!json)
            Add(targetFindings, findings, Finding(target, "gql-non-json", ApiReviewSeverity.Medium, ApiReviewFindingType.GraphQl, endpoint, "Content type", "GraphQL response is not JSON", $"Content-Type: {probe.ContentType ?? "absent"}.", "Return application/json or application/graphql-response+json.", [$"Content-Type: {probe.ContentType ?? "absent"}"], ApiReviewCheckResult.Warning));
        if (probe.StatusCode is 401 or 403 && mode == ApiReviewAccessMode.AuthenticatedHttp)
            Add(targetFindings, findings, Finding(target, "gql-auth-rejected", ApiReviewSeverity.Medium, ApiReviewFindingType.AccessControl, endpoint, "Authentication", $"Authenticated GraphQL query rejected (HTTP {probe.StatusCode})", $"The in-memory credential was rejected by the GraphQL endpoint. {BirkNext.Api.Services.SignIn.RuntimeSignInEngine.RefusalReason(probe.StatusCode)}", "Verify the API audience/scopes.", [$"HTTP {probe.StatusCode}"], ApiReviewCheckResult.Warning));
        else if (probe.StatusCode >= 500)
            Add(targetFindings, findings, Finding(target, "gql-5xx", ApiReviewSeverity.High, ApiReviewFindingType.GraphQl, endpoint, "Status code", $"GraphQL endpoint returned HTTP {probe.StatusCode}", "A trivial query caused a server error.", "Investigate the GraphQL server.", [$"HTTP {probe.StatusCode}"]));
        var latency = probe.ElapsedMs ?? 0;
        var gqlLatency = probe.ElapsedMs is null ? ApiReviewCheckResult.NotTested : request.Policy.LatencyResult(latency);
        checks.Add(Check("gql-latency", ApiReviewFindingType.Performance, "Response time (safe query)", gqlLatency,
            probe.ElapsedMs is null ? "Not tested: the response time was not measured." : $"{latency:0} ms ({request.Policy.LatencyPolicyText})."));
        if (gqlLatency is ApiReviewCheckResult.Warning or ApiReviewCheckResult.Fail)
            Add(targetFindings, findings, Finding(target, "gql-slow", gqlLatency == ApiReviewCheckResult.Fail ? ApiReviewSeverity.Medium : ApiReviewSeverity.Low, ApiReviewFindingType.Performance, endpoint, "Response time", $"Slow GraphQL endpoint: {latency:0} ms for __typename", "Even a trivial query is slow; the endpoint or its middleware is the bottleneck. Per-operation latency from real traffic is reviewed by Performance Quality.", "Profile the GraphQL pipeline.", [$"Observed: {latency:0} ms"], ApiReviewCheckResult.Warning));
        if (probe.Leaks.Count > 0)
            Add(targetFindings, findings, Finding(target, "gql-leak", ApiReviewSeverity.High, ApiReviewFindingType.Errors, endpoint, "Error leakage", "GraphQL response leaks internal details", "Indicators of stack traces/exceptions were found in the response (content redacted).", "Mask exceptions in the GraphQL error filter.", probe.Leaks.Select(l => $"Indicator: {l}").ToList()));
        operations.Add(new ApiReviewOperationResult { Display = "query { __typename }", Method = "POST", Path = target.BasePath, AccessMode = mode, Executed = true, StatusCode = probe.StatusCode, ContentType = probe.ContentType, ElapsedMs = probe.ElapsedMs, ContentLength = probe.PayloadBytes, Body = probe.Body, Result = ok ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Fail, ShapeEntryCount = probe.Shape.Count });

        // 2. Security headers / CORS on the endpoint
        checks.AddRange(SecurityChecks(target, request, probe, targetFindings, findings, out var headerEvaluations));
        var enforcement = target.AuthRequired && mode == ApiReviewAccessMode.AuthenticatedHttp
            ? await GraphQlAuthenticationEnforcementAsync(target, request, probe.StatusCode, checks, targetFindings, findings, ct)
            : target.AuthRequired ? NotVerifiedEnforcement("Not verified: the endpoint was not reviewed with a credential, so there is nothing to compare an anonymous query with.") : NotApplicableEnforcement;
        checks.AddRange(await CorsChecksAsync(target, request, mode, probe, targetFindings, findings, ct));

        // 3. Schema via introspection (query-only). Disabled introspection is a policy observation, not a failure.
        GraphQlSchemaReviewResult? schemaReview = null;
        ApiReviewContractSummary contractSummary;
        GraphQlNormalizedContract? runtimeSchema = null;
        var (schemaJson, introspectionDisabled, introspectionMessage, introspectionPrints) = await FetchSchemaAsync(request, mode, endpoint, ct);
        prints.AddRange(introspectionPrints);
        if (schemaJson is not null)
        {
            var extraction = graphQl.Extract(schemaJson);
            if (extraction.Success && extraction.Contract is not null)
            {
                runtimeSchema = extraction.Contract;
                schemaReview = GraphQlSchemaReview.Review(extraction.Contract, observed, endpoint, target.TargetId);
                checks.AddRange(schemaReview.Checks);
                foreach (var f in schemaReview.Findings) Add(targetFindings, findings, f);
                contractSummary = new ApiReviewContractSummary
                {
                    Kind = "GraphQL schema", Source = endpoint, Available = true, Status = ApiReviewCheckResult.Pass, OperationCount = schemaReview.RootQueryFields.Count, TypeCount = schemaReview.TypeCount,
                    MutationCount = schemaReview.MutationFields.Count, SubscriptionCount = schemaReview.SubscriptionFields.Count, DeprecatedCount = schemaReview.DeprecatedFields.Count, IntrospectionEnabled = true, Hash = schemaReview.Hash,
                    Note = $"{schemaReview.RootQueryFields.Count} root query fields, {schemaReview.MutationFields.Count} mutations (not executed), {schemaReview.TypeCount} types.",
                };
                if (LocalOnlyApplies(request))
                {
                    // 2026-12-09 (US 52854): «Local only» — introspection answering outside Local is a failure, not a policy note.
                    Add(targetFindings, findings, Finding(target, "gql-introspection-enabled", ApiReviewSeverity.Medium, ApiReviewFindingType.Security, endpoint, "Introspection policy", $"Introspection is enabled in {request.Environment.EnvironmentType}", "The GraphQL developer tools are expected to be on only in Local.", "Turn introspection off outside Local (for example DisableIntrospection(!IsLocal())).", [endpoint, $"Checked with {Label(mode)}"], ApiReviewCheckResult.Fail));
                    checks.Add(Check("gql-introspection", ApiReviewFindingType.Security, "Introspection policy", ApiReviewCheckResult.Fail, $"Enabled in {request.Environment.EnvironmentType}; expected only in Local."));
                }
                else
                {
                if (IntrospectionExpectedDisabled(request))
                    Add(targetFindings, findings, Finding(target, "gql-introspection-enabled", ApiReviewSeverity.Medium, ApiReviewFindingType.Security, endpoint, "Introspection policy", "Introspection is enabled", "The environment policy expects introspection to be disabled (production-like).", "Disable introspection for this environment.", [endpoint], ApiReviewCheckResult.Warning));
                checks.Add(Check("gql-introspection", ApiReviewFindingType.Security, "Introspection policy", IntrospectionExpectedDisabled(request) ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass, IntrospectionExpectedDisabled(request) ? "Enabled although the policy expects it disabled." : "Enabled (acceptable for this environment type)."));
                }
                if (baseline is not null)
                {
                    var drift = ContractValidation.GraphQlDrift(baseline, schemaReview, target.TargetId, endpoint);
                    foreach (var f in drift) Add(targetFindings, findings, f);
                    checks.Add(Check("gql-drift", ApiReviewFindingType.Drift, "No schema drift since previous review", drift.Any(f => f.Drift == ApiReviewDriftClassification.Breaking) ? ApiReviewCheckResult.Fail : drift.Count > 0 ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Pass, $"{drift.Count} change(s) vs {baseline.RecordedAt:yyyy-MM-dd}."));
                }
            }
            else
            {
                contractSummary = new ApiReviewContractSummary { Kind = "GraphQL schema", Source = endpoint, Available = false, Status = ApiReviewCheckResult.Fail, IntrospectionEnabled = true, Note = extraction.FailureMessage ?? "Introspection document could not be normalized." };
                checks.Add(Check("gql-schema", ApiReviewFindingType.GraphQl, "Schema parsed", ApiReviewCheckResult.Fail, contractSummary.Note));
            }
        }
        else
        {
            contractSummary = new ApiReviewContractSummary { Kind = "GraphQL schema", Source = endpoint, Available = false, Status = introspectionDisabled ? ApiReviewCheckResult.NotApplicable : ApiReviewCheckResult.NotTested, IntrospectionEnabled = introspectionDisabled ? false : null, Note = introspectionMessage };
            // 2026-12-09 (US 52854): under «Local only», a refusal for lack of access (HTTP 401/403 to an anonymous call) is not proof that introspection is off.
            var refusedOnly = LocalOnlyApplies(request) && mode != ApiReviewAccessMode.AuthenticatedHttp && introspectionDisabled
                && (introspectionMessage.Contains("HTTP 401", StringComparison.Ordinal) || introspectionMessage.Contains("HTTP 403", StringComparison.Ordinal));
            checks.Add(refusedOnly
                ? Check("gql-introspection", ApiReviewFindingType.Security, "Introspection policy", ApiReviewCheckResult.NotTested, $"Not tested: refused without access ({introspectionMessage}). A refusal does not show whether introspection is off — run the review with a signed-in identity (Local HTTPS proxy).")
                : Check("gql-introspection", ApiReviewFindingType.Security, "Introspection policy", introspectionDisabled ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.NotTested, introspectionDisabled ? $"Disabled{(mode == ApiReviewAccessMode.AuthenticatedHttp ? " for a signed-in call" : "")} (policy-based; schema checks need an SDL/introspection source)." : introspectionMessage));
            checks.Add(Check("gql-schema", ApiReviewFindingType.GraphQl, "Schema available", ApiReviewCheckResult.NotTested, "No schema: schema, nullability, deprecation and drift checks were not performed."));
        }

        // 2026-12-09 (US 52854): Nitro and schema download, read-only GETs; only with an expectation recorded in the run (newer clients), never production.
        if (request.Policy.RuntimeSecurity is { } runtimeSecurity && !productionLike)
            await GraphQlExposureChecksAsync(target, request, mode, endpoint, runtimeSecurity.GraphQlDeveloperTools, checks, targetFindings, findings, ct);

        // Client/server compatibility: the observed documents against the best trusted schema of THIS endpoint. Runtime introspection
        // first; a configured schema artifact when introspection is unavailable; otherwise Not assessed — never a fabricated schema.
        // The artifact is resolved even when runtime introspection wins, so the result records that a fallback existed.
        var runtimeOutcome = runtimeSchema is not null ? "Retrieved"
            : schemaJson is not null ? "Retrieved but could not be normalized"
            : introspectionDisabled ? $"Rejected — {introspectionMessage}" : $"Unavailable — {introspectionMessage}";
        var compatibility = AssessCompatibility(target, runtimeSchema, await ResolveSchemaArtifactAsync(target, request, ct), runtimeOutcome, observed, endpoint);
        foreach (var f in GraphQlOperationCompatibility.Findings(compatibility, target.TargetId, clientTechnology)) Add(targetFindings, findings, f);
        compatibility = compatibility with { SchemaChangeImpact = SchemaChangeImpact(targetFindings, compatibility) };
        checks.Add(Check("gql-compatibility", ApiReviewFindingType.Contract, "Observed operations compatible with the schema",
            compatibility.Observed == 0 ? ApiReviewCheckResult.NotApplicable
            : compatibility.Assessed == 0 ? ApiReviewCheckResult.NotTested
            : compatibility.Incompatible > 0 ? ApiReviewCheckResult.Fail : ApiReviewCheckResult.Pass,
            compatibility.Observed == 0 ? "No observed business operation."
            : compatibility.Assessed == 0 ? $"{compatibility.Observed} observed operation(s) not assessed: {compatibility.NotAssessedReason ?? compatibility.Operations[0].NotAssessedReason}"
            : $"{compatibility.Compatible} compatible, {compatibility.Incompatible} incompatible, {compatibility.NotAssessed} not assessed of {compatibility.Observed} observed ({GraphQlOperationCompatibility.SourceLabel(compatibility.SchemaSource)}).",
            compatibility.Operations.Where(o => o.Status == GraphQlCompatibilityStatus.Incompatible).Select(o => o.Display).Take(20).ToList()));
        operations.AddRange(CompatibilityRows(compatibility, target, mode, ApiReviewCheckResult.NotTested, "Observed operation; not executed by the review."));
        foreach (var o in observed.Where(o => o.OperationType == GraphQlOperationType.Mutation).GroupBy(o => o.OperationName).Select(g => g.First()))
            Add(targetFindings, findings, Finding(target, "gql-observed-mutation", ApiReviewSeverity.Info, ApiReviewFindingType.GraphQl, endpoint, "Mutations", $"Observed mutation {o.OperationName ?? "(anonymous)"} requires manual review", "Mutations are never executed by the automated review.", "Verify mutation behaviour and authorization manually.", [o.Display], ApiReviewCheckResult.ManualReview));

        // 4. Error handling: invalid field (query-only, safe). Disabled in production policy.
        if (request.Policy.ErrorHandlingProbes && !productionLike)
        {
            var invalid = await ExecuteGraphQlAsync(request, mode, endpoint, InvalidFieldProbe, ct);
            prints.AddRange(invalid.ServerFingerprints ?? []);
            if (invalid.Executed)
            {
                var errorsShape = invalid.GraphQlErrors is > 0;
                var statusOk = invalid.StatusCode is 200 or 400;
                checks.Add(Check("gql-error-shape", ApiReviewFindingType.Errors, "Invalid query yields GraphQL errors", errorsShape && statusOk ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Warning, $"HTTP {invalid.StatusCode}; {invalid.GraphQlErrors ?? 0} error(s); extensions {(invalid.Shape.Any(s => s.Path.StartsWith("$.errors[*].extensions", StringComparison.Ordinal)) ? "present" : "absent")}."));
                if (!errorsShape)
                    Add(targetFindings, findings, Finding(target, "gql-error-shape", ApiReviewSeverity.Low, ApiReviewFindingType.Errors, endpoint, "Error shape", "Invalid query did not return a GraphQL errors array", $"HTTP {invalid.StatusCode} without a spec-compliant errors array.", "Return { errors: [...] } for validation failures.", [$"HTTP {invalid.StatusCode}"], ApiReviewCheckResult.Warning));
                if (invalid.StatusCode >= 500)
                    Add(targetFindings, findings, Finding(target, "gql-error-5xx", ApiReviewSeverity.Medium, ApiReviewFindingType.Errors, endpoint, "Error handling", $"Invalid query causes HTTP {invalid.StatusCode}", "Validation errors should not surface as server errors.", "Handle validation errors in the GraphQL pipeline.", [$"HTTP {invalid.StatusCode}"]));
                checks.Add(!invalid.BodyInspected
                    ? Check("gql-error-leak", ApiReviewFindingType.Errors, "No internal details in errors", ApiReviewCheckResult.NotTested, $"Not tested: {invalid.BodyNotInspectedReason}")
                    : Check("gql-error-leak", ApiReviewFindingType.Errors, "No internal details in errors", invalid.Leaks.Count == 0 ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Fail, invalid.Leaks.Count == 0 ? "No indicators." : string.Join(", ", invalid.Leaks)));
                if (invalid.Leaks.Count > 0)
                    Add(targetFindings, findings, Finding(target, "gql-error-leak", ApiReviewSeverity.High, ApiReviewFindingType.Errors, endpoint, "Error leakage", "GraphQL error response leaks internal details", "Stack trace/exception indicators in the error response (content redacted).", "Mask exception details in the error filter.", invalid.Leaks.Select(l => $"Indicator: {l}").ToList()));
            }
            else checks.Add(Check("gql-error-shape", ApiReviewFindingType.Errors, "Invalid query yields GraphQL errors", ApiReviewCheckResult.NotTested, invalid.Message));
        }
        else checks.Add(Check("gql-error-shape", ApiReviewFindingType.Errors, "Invalid query yields GraphQL errors", ApiReviewCheckResult.NotTested, "Error probes disabled by policy."));
        checks.Add(Check("gql-depth-complexity", ApiReviewFindingType.Security, "Query depth / complexity controls", ApiReviewCheckResult.ManualReview, "Not probed automatically (no deep or expensive queries are sent); verify server-side limits manually."));
        if (GraphQlPayloadCheck(target, observed, request.Policy, targetFindings, findings) is { } payloadCheck) checks.Add(payloadCheck);
        // Average API Latency needs comparable business requests; the only GraphQL request the review sends is the safe probe.
        if (request.Policy.AverageLatencyWarningMs is not null)
            checks.Add(Check("gql-average-latency", ApiReviewFindingType.Performance, "Average API response time", ApiReviewCheckResult.NotTested,
                "Not assessed: the review sends only the safe __typename probe to GraphQL — no business requests to average. At least two request samples are required."));

        return new ApiReviewTargetResult
        {
            Target = target, AccessMode = mode, AccessReason = reason, Status = ApiReviewTargetStatus.Completed, Operations = operations, Contract = contractSummary, Checks = checks,
            GraphQlOperationMatches = Matches(compatibility), GraphQlCompatibility = compatibility, FindingCount = targetFindings.Count,
            SecurityHeaders = headerEvaluations, AuthenticationEnforcement = enforcement,
            Baseline = new ApiReviewBaseline { TargetId = target.TargetId, RecordedAt = DateTimeOffset.UtcNow, GraphQlSchemaHash = schemaReview?.Hash, GraphQlRootFields = schemaReview?.RootQueryFields ?? [], GraphQlDeprecatedFields = schemaReview?.DeprecatedFields ?? [] },
        };
    }

    // ── Aggregate latency, compression, GraphQL payload ───────────────────────────────────────────────────────────

    /// <summary>
    /// Average API Latency over this target's real review requests (the safe REST operations actually executed — never probes, preflights or
    /// the unknown-route check). Needs at least two measured samples; one sample is not an average. Independent of the per-request check:
    /// every request can Pass Single Request Latency while the mean still exceeds Average API Latency.
    /// </summary>
    internal static ApiReviewCheck? AverageLatencyCheck(IReadOnlyList<double?> timings, ApiReviewPolicy policy, string sampleNoun)
    {
        if (policy.AverageLatencyWarningMs is not { } limit) return null;   // reports recorded before this policy existed
        var samples = timings.OfType<double>().ToList();
        if (samples.Count < 2)
            return Check("rest-average-latency", ApiReviewFindingType.Performance, "Average API response time", ApiReviewCheckResult.NotTested,
                $"Not assessed: at least two request samples are required for average latency ({samples.Count} measured {sampleNoun}{(samples.Count == 1 ? "" : "s")}).");
        var mean = samples.Average();
        var result = policy.AverageLatencyResult(mean);
        return Check("rest-average-latency", ApiReviewFindingType.Performance, "Average API response time", result,
            $"Mean {mean:0} ms over {samples.Count} {sampleNoun}s (warning > {limit} ms, Average API Latency). Aggregate of the review's own requests, not end-user latency.",
            [$"Samples: {samples.Count}", $"Min {samples.Min():0} ms · max {samples.Max():0} ms", $"Threshold: {limit} ms"]);
    }

    /// <summary>
    /// Compression is expected only when it was requested and worth doing: the request advertised gzip/br (only the public request does; the
    /// authenticated gateway does not send Accept-Encoding), the response is a compressible text type and it is at least Compression Minimum
    /// Payload. A small uncompressed response is Not applicable, never a Warning. Evaluated over every executed response of the target.
    /// </summary>
    /// <summary>
    /// One executed response as the compression check sees it: who sent it (public requests advertise gzip/br), type, DECODED size (the
    /// minimum-payload rule is about content size, not the compressed transfer), encoding and — evidence only — transfer size.
    /// </summary>
    internal sealed record CompressionSample(string Display, ApiReviewAccessMode Mode, string? ContentType, long? Bytes, string? ContentEncoding, long? TransferBytes = null);

    internal static ApiReviewCheck CompressionCheck(IReadOnlyList<CompressionSample> executed, ApiReviewPolicy policy)
    {
        const string id = "rest-compression", title = "Compression";
        var advertised = executed.Where(e => e.Mode != ApiReviewAccessMode.AuthenticatedHttp).ToList();
        if (advertised.Count == 0)
            return executed.FirstOrDefault(e => e.ContentEncoding is not null) is { } unrequested
                ? Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.Pass, $"Content-Encoding: {unrequested.ContentEncoding} (sent although not requested).")
                : Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotTested, "Not assessed: the authenticated gateway request does not advertise Accept-Encoding, so an uncompressed response is expected.");
        var minimum = policy.CompressionMinimumBytes ?? 0;
        var minimumText = policy.CompressionMinimumBytes is { } m ? ApiReviewPolicy.Bytes(m) : "none (older policy)";
        static string Size(CompressionSample e) => e.Bytes is { } b ? $"{b.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes{(e.ContentEncoding is null ? "" : " decoded")}" : "size unknown";
        static string Transfer(CompressionSample e) => e.ContentEncoding is not null && e.TransferBytes is { } t ? $" · transfer {t.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} bytes" : "";
        var evidence = advertised.Take(8).Select(e => $"{e.Display}: {e.ContentType ?? "no content type"} · {Size(e)}{Transfer(e)} · encoding {e.ContentEncoding ?? "none"}")
            .Prepend("Request advertised: gzip, br").Append($"Compression minimum payload: {minimumText}").ToList();

        var encoded = advertised.Where(e => e.ContentEncoding is not null).ToList();
        var candidates = advertised.Where(e => e.ContentEncoding is null && ApiReviewPolicy.IsCompressible(e.ContentType)).ToList();
        var large = candidates.Where(e => e.Bytes is { } b && b >= minimum).OrderByDescending(e => e.Bytes).ToList();
        if (large.Count > 0)
            return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.Warning,
                $"Request advertised gzip/br; {large.Count} compressible response{(large.Count == 1 ? " was" : "s were")} not encoded at or above the compression minimum payload ({minimumText}). Largest: {large[0].Display}, {Size(large[0])}.", evidence);
        if (encoded.Count > 0)
            return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.Pass,
                $"Content-Encoding: {encoded[0].ContentEncoding} on {encoded.Count} of {advertised.Count} response{(advertised.Count == 1 ? "" : "s")}; no uncompressed response at or above {minimumText}.", evidence);
        if (candidates.Count == 0)
            return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotApplicable,
                $"Not applicable: no response was a compressible text type ({string.Join(", ", advertised.Select(e => e.ContentType ?? "none").Distinct())}).", evidence);
        if (candidates.All(e => e.Bytes is null))
            return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotTested, "Not tested: the response size is unknown, so the compression minimum payload cannot be applied.", evidence);
        var largest = candidates.Where(e => e.Bytes is not null).MaxBy(e => e.Bytes)!;
        return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotApplicable,
            $"Not applicable: the largest uncompressed response ({largest.Display}, {Size(largest)}) is below the compression minimum payload ({minimumText}); compressing it would not help.", evidence);
    }

    /// <summary>
    /// GraphQL payload from representative evidence only: the response sizes Endpoint Discovery observed for this endpoint's real business
    /// operations (declared, uncompressed, 2xx; current evidence). The review's own __typename probe is never payload evidence, and
    /// history-only sizes are not a current measurement.
    /// </summary>
    private ApiReviewCheck? GraphQlPayloadCheck(ApiReviewTarget target, IReadOnlyList<ApiReviewOperation> observed, ApiReviewPolicy policy, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings)
    {
        if (policy.GraphQlPayloadWarningBytes is not { } limit) return null;   // reports recorded before GraphQL payload was a separate policy
        const string id = "gql-payload", title = "Payload size (observed business responses)";
        static string NameOf(ApiReviewOperation o) => $"{o.OperationType} {o.OperationName ?? "(anonymous)"}";
        // Sizes are per operation (not per document variant); only current rows count, history never stands in for a current measurement.
        var current = observed.Where(o => !o.Historical && o.ObservedResponseBytes is not null).GroupBy(NameOf)
            .Select(g => (Name: g.Key, Bytes: g.Max(o => o.ObservedResponseBytes!.Value), Samples: g.Max(o => o.ObservedResponseSamples))).OrderByDescending(s => s.Bytes).ToList();
        var currentNames = current.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var historicalOnly = observed.Where(o => o.Historical && o.ObservedResponseBytes is not null).Select(NameOf).Distinct().Count(n => !currentNames.Contains(n));
        logger.LogInformation("GraphQL payload for target {TargetId}: evidence Endpoint Discovery, {Current} operation(s) with current uncompressed sizes, {Historical} historical-only.", target.TargetId, current.Count, historicalOnly);
        if (current.Count == 0)
            return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotTested,
                "Not assessed: no representative GraphQL business response was available — Endpoint Discovery has no current, uncompressed response size for an observed operation. The safe __typename probe is not used for payload-quality assessment."
                + (historicalOnly > 0 ? $" {historicalOnly} operation(s) have historical evidence only, which is not used as a current measurement." : ""));
        var largest = current[0];
        var result = policy.GraphQlPayloadResult(largest.Bytes);
        var evidence = current.Take(10).Select(s => $"{s.Name}: {ApiReviewPolicy.Bytes(s.Bytes)} (largest of {s.Samples} observed response{(s.Samples == 1 ? "" : "s")})")
            .Append("Source: Endpoint Discovery (proxy-observed frontend traffic, current evidence)").ToList();
        if (result == ApiReviewCheckResult.Warning)
            Add(targetFindings, findings, Finding(target, "gql-large-payload", ApiReviewSeverity.Low, ApiReviewFindingType.Performance, largest.Name, "Payload size", $"Large GraphQL response payload ({largest.Bytes / 1024} KB)",
                "An observed business operation's response exceeds the GraphQL payload threshold.", "Select fewer fields or paginate the connection.", [$"Bytes: {largest.Bytes}", $"Threshold: {ApiReviewPolicy.Bytes(limit)}", "Source: Endpoint Discovery"], ApiReviewCheckResult.Warning));
        return Check(id, ApiReviewFindingType.Performance, title, result,
            $"Largest observed response {ApiReviewPolicy.Bytes(largest.Bytes)} ({largest.Name}) across {current.Count} operation{(current.Count == 1 ? "" : "s")} (GraphQL payload warning > {ApiReviewPolicy.Bytes(limit)}). Measured from real frontend traffic, not by the review.", evidence);
    }

    /// <summary>A configured schema for one target: the parsed schema (or why it is unusable) and, for a stored artifact, its metadata.</summary>
    private sealed record SchemaArtifactResolution(GraphQlNormalizedContract? Schema, string? Detail, GraphQlSchemaArtifact? Stored, string? Problem);

    /// <summary>
    /// The trusted schema artifact configured for THIS target in THIS environment (the run's environment + stable target id — never a
    /// display name, never another environment's artifact). Falls back to a schema URL in <see cref="ApiReviewTarget.ContractSource"/>.
    /// Null when nothing is configured — never a schema inferred from observed operations.
    /// </summary>
    private async Task<SchemaArtifactResolution?> ResolveSchemaArtifactAsync(ApiReviewTarget target, ApiReviewRunRequest request, CancellationToken ct)
    {
        if (schemaArtifacts is not null && await schemaArtifacts.ResolveAsync(request.Environment.EnvironmentId, target.TargetId, ct) is { } stored)
            return new SchemaArtifactResolution(stored.Schema, $"Configured SDL {stored.Artifact.FileName} ({stored.Artifact.ShortHash})", stored.Artifact, stored.Problem);
        var (schema, detail) = await FetchSchemaArtifactAsync(target, ct);
        return schema is null ? null : new SchemaArtifactResolution(schema, detail, null, null);
    }

    /// <summary>
    /// Source selection and assessment in one place: runtime introspection first; the configured artifact only when the runtime schema is
    /// unavailable; otherwise Not assessed (with the artifact's problem as the reason when it exists but is invalid). The result records
    /// which source was used, what the runtime attempt returned and the artifact snapshot — so a historical run never reads the current one.
    /// </summary>
    private ApiReviewGraphQlCompatibility AssessCompatibility(ApiReviewTarget target, GraphQlNormalizedContract? runtimeSchema, SchemaArtifactResolution? artifact, string runtimeOutcome,
        IReadOnlyList<ApiReviewOperation> observed, string endpoint)
    {
        var useArtifact = runtimeSchema is null && artifact?.Schema is not null;
        var (schema, source, detail) = runtimeSchema is not null ? (runtimeSchema, GraphQlSchemaSource.RuntimeIntrospection, $"Introspection of {endpoint}")
            : useArtifact ? (artifact!.Schema, GraphQlSchemaSource.ConfiguredArtifact, artifact.Detail)
            : ((GraphQlNormalizedContract?)null, GraphQlSchemaSource.None, (string?)null);
        var invalidArtifact = runtimeSchema is null && artifact?.Problem is { } problem ? $"Configured schema artifact invalid: {problem}" : null;
        var compatibility = GraphQlOperationCompatibility.Assess(schema, source, detail, schema is null ? null : DateTimeOffset.UtcNow, observed, endpoint, logger, invalidArtifact) with
        {
            RuntimeSchemaOutcome = runtimeOutcome,
            ConfiguredArtifact = artifact?.Stored is { } stored
                ? new GraphQlSchemaArtifactSnapshot { ArtifactId = stored.Id, FileName = stored.FileName, ContentHash = stored.ContentHash, UpdatedAt = stored.UpdatedAt, UsedForCompatibility = useArtifact }
                : null,
            ConfiguredArtifactProblem = artifact?.Problem,
        };
        logger.LogInformation(
            "GraphQL schema source for target {TargetId}: {SchemaSource}; runtime introspection {RuntimeOutcome}; artifact {ArtifactId} {ArtifactHash} {ArtifactStatus}; {Observed} observed, {Compatible} compatible, {Incompatible} incompatible, {NotAssessed} not assessed in {DurationMs:0} ms.",
            target.TargetId, compatibility.SchemaSource, runtimeOutcome, artifact?.Stored?.Id ?? "none", artifact?.Stored?.ShortHash ?? "",
            artifact is null ? "not configured" : artifact.Problem is not null ? "invalid" : useArtifact ? "used" : "available as fallback",
            compatibility.Observed, compatibility.Compatible, compatibility.Incompatible, compatibility.NotAssessed, compatibility.DurationMs);
        return compatibility;
    }

    /// <summary>The OpenAPI review and runtime extraction of one document (fetched or stored); <paramref name="source"/> is the identity shown.</summary>
    private (OpenApiReviewResult? Review, NormalizedContract? Contract, ApiReviewContractSummary Summary) ReviewDocument(string json, string source, ApiReviewTarget target)
    {
            var review = OpenApiDocumentReview.Review(json, source, target.TargetId);
            var extraction = review.Valid && review.Version is { } v && v.StartsWith("3.", StringComparison.Ordinal) ? openApi.Extract(json) : null;
            var summary = new ApiReviewContractSummary
            {
                Kind = "OpenAPI", Source = source, Available = review.Valid, Status = review.Valid ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Fail, Version = review.Version, Title = review.Title,
                OperationCount = review.Operations.Count, TypeCount = extraction?.Contract?.Schemas.Count ?? 0, Hash = review.Hash,
                Note = review.Valid ? (extraction is { Success: true } ? $"{review.Operations.Count} operations, {extraction.Contract!.Schemas.Count} schemas parsed for live validation." : $"{review.Operations.Count} operations; response schemas not parsed ({extraction?.ErrorMessage ?? "Swagger 2.0 documents are reviewed for documentation quality only"}).") : review.Error ?? "Invalid document.",
            };
            return (review, extraction is { Success: true } ? extraction.Contract : null, summary);
    }

    /// <summary>
    /// A schema URL in <see cref="ApiReviewTarget.ContractSource"/>: SDL or an introspection result, fetched read-only. Null when none is
    /// configured or it cannot be read.
    /// </summary>
    private async Task<(GraphQlNormalizedContract? Schema, string? Detail)> FetchSchemaArtifactAsync(ApiReviewTarget target, CancellationToken ct)
    {
        if (target.ContractRef is { Length: > 0 } reference && storedContracts is not null)
        {
            var stored = await storedContracts.GetAsync(reference, ct);
            if (stored is not { Protocol: "GraphQl", Text.Length: > 0 }) { logger.LogInformation("Stored GraphQL schema {Reference} is not available; compatibility falls back to Not assessed.", reference); return (null, null); }
            var storedSchema = stored.Text.TrimStart().StartsWith('{')
                ? graphQl.Extract(stored.Text.Contains("\"data\"", StringComparison.Ordinal) ? stored.Text : $"{{\"data\":{stored.Text}}}") is { Success: true, Contract: { } c } ? c : null
                : GraphQlSdlSchema.FromSdl(stored.Text, out _);
            return storedSchema is null ? (null, null) : (storedSchema, $"Stored contract {reference}");
        }
        if (string.IsNullOrWhiteSpace(target.ContractSource)) return (null, null);
        {
            var fetched = await contracts.FetchAsync(target.ContractSource, ct);
            if (fetched.Text is not { } text)
            {
                logger.LogInformation("GraphQL schema artifact {Source}: {Status} ({Problem}); compatibility falls back to Not assessed.", target.ContractSource, fetched.Status, fetched.Problem);
                return (null, null);
            }
            var schema = text.TrimStart().StartsWith('{')
                ? graphQl.Extract(text) is { Success: true, Contract: { } contract } ? contract : null
                : GraphQlSdlSchema.FromSdl(text, out _);
            logger.LogInformation("GraphQL schema artifact {Source}: {Outcome}.", target.ContractSource, schema is null ? "unreadable" : "parsed");
            return schema is null ? (null, null) : (schema, $"Configured schema artifact {target.ContractSource}");
        }
    }

    /// <summary>One row per observed operation variant: execution (never, for observed operations) and compatibility, side by side.</summary>
    private static List<ApiReviewOperationResult> CompatibilityRows(ApiReviewGraphQlCompatibility compatibility, ApiReviewTarget target, ApiReviewAccessMode mode, ApiReviewCheckResult execution, string executionNote) =>
        compatibility.Operations.Select(o => new ApiReviewOperationResult
        {
            Display = o.Display, Method = "POST", Path = target.BasePath, AccessMode = mode, Executed = false, Result = execution,
            OperationType = o.OperationType, ObservationCount = o.ObservationCount, Historical = o.Historical, Compatibility = o.Status,
            ContractMatched = o.Status switch { GraphQlCompatibilityStatus.Compatible => true, GraphQlCompatibilityStatus.Incompatible => false, _ => null },
            Note = (o.OperationType == GraphQlOperationType.Mutation ? "Contract validation only — mutation was not executed. " : executionNote + " ")
                + o.Status switch
                {
                    GraphQlCompatibilityStatus.Compatible => $"Compatible with the {GraphQlOperationCompatibility.SourceLabel(compatibility.SchemaSource)}.",
                    GraphQlCompatibilityStatus.Incompatible => $"Incompatible: {o.Issues[0].Message}",
                    _ => $"Compatibility not assessed: {o.NotAssessedReason}",
                },
        }).ToList();

    /// <summary>The existing per-operation match list, now from document validation rather than an operation-name heuristic.</summary>
    private static List<ApiReviewGraphQlOperationMatch> Matches(ApiReviewGraphQlCompatibility compatibility) =>
        compatibility.Operations.Select(o => new ApiReviewGraphQlOperationMatch(o.Display, o.RootFields.FirstOrDefault(),
            o.Status switch { GraphQlCompatibilityStatus.Compatible => ApiReviewCheckResult.Pass, GraphQlCompatibilityStatus.Incompatible => ApiReviewCheckResult.Fail, _ => ApiReviewCheckResult.NotTested },
            o.Status switch
            {
                GraphQlCompatibilityStatus.Compatible => "Compatible with the schema.",
                GraphQlCompatibilityStatus.Incompatible => string.Join(" ", o.Issues.Take(3).Select(i => i.Message)),
                _ => o.NotAssessedReason ?? "Not assessed.",
            })).ToList();

    /// <summary>Removed root fields (the drift engine's stable field identity) that observed operations still select.</summary>
    private static List<string> SchemaChangeImpact(IEnumerable<ApiReviewFinding> targetFindings, ApiReviewGraphQlCompatibility compatibility)
    {
        const string prefix = "Removed root field: ";
        return targetFindings.Where(f => f.RuleId == "drift-gql-root-field-removed")
            .SelectMany(f => f.Evidence).Where(e => e.StartsWith(prefix, StringComparison.Ordinal)).Select(e => e[prefix.Length..])
            .Select(field => (field, ops: compatibility.Operations.Where(o => o.RootFields.Contains(field, StringComparer.Ordinal)).Select(o => o.Display).Distinct().ToList()))
            .Where(x => x.ops.Count > 0)
            .Select(x => $"Removed root field `{x.field}` — used by {string.Join(", ", x.ops)}").ToList();
    }

    private async Task<(string? SchemaJson, bool Disabled, string Message, List<string> Fingerprints)> FetchSchemaAsync(ApiReviewRunRequest request, ApiReviewAccessMode mode, string endpoint, CancellationToken ct)
    {
        if (mode == ApiReviewAccessMode.AuthenticatedHttp)
        {
            var outcome = await gateway.FetchGraphQlSchemaAsync(request.Identity, endpoint, ct);
            return (outcome.SchemaJson, outcome.IntrospectionDisabled, outcome.Message, outcome.GraphQlServerFingerprints ?? []);
        }
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(JsonSerializer.Serialize(new { query = AuthenticatedApiExecutionService.IntrospectionQuery }), Encoding.UTF8, "application/json") };
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await publicClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
            var body = await ResponseBodyReader.ReadAsync(response, ct, maxInspected: 4 * 1024 * 1024);
            if (body.Text is not { } text) return (null, false, $"HTTP {(int)response.StatusCode}; the introspection response could not be analysed: {body.Evidence.Reason}", []);
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("__schema", out _)) return (text, false, "Introspection schema returned.", []);
                return (null, true, $"HTTP {(int)response.StatusCode}; introspection disabled or rejected.", GraphQlServerFingerprints.From(text));
            }
            catch (JsonException) { return (null, false, $"HTTP {(int)response.StatusCode}; response was not JSON.", []); }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return (null, false, $"Introspection request failed ({ex.GetType().Name}).", []); }
    }

    // ── Execution (public client or gateway) ────────────────────────────────────

    private async Task<Exec> ExecuteRestAsync(ApiReviewRunRequest request, ApiReviewAccessMode mode, string method, string url, CancellationToken ct)
    {
        if (mode == ApiReviewAccessMode.AuthenticatedHttp)
        {
            var outcome = await gateway.ExecuteRestAsync(request.Identity, method, url, ct);
            return FromGateway(outcome, mode);
        }
        try
        {
            using var message = new HttpRequestMessage(new HttpMethod(method), url);
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            message.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, br");
            var stopwatch = Stopwatch.StartNew();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await publicClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var body = await ResponseBodyReader.ReadAsync(response, cts.Token);
            stopwatch.Stop();
            LogBody(method, url, body.Evidence);
            return Inspect(response, body, stopwatch.Elapsed.TotalMilliseconds, mode, graphQl: false);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new Exec(false, mode, 0, null, null, null, new Dictionary<string, string>(), [], [], false, null, null, null, "The request did not complete within 20 s.", Timeout: true); }
        catch (HttpRequestException ex) { return new Exec(false, mode, 0, null, null, null, new Dictionary<string, string>(), [], [], false, null, null, null, $"Connection failed ({ex.HttpRequestError})."); }
    }

    private async Task<Exec> ExecuteGraphQlAsync(ApiReviewRunRequest request, ApiReviewAccessMode mode, string endpoint, string query, CancellationToken ct)
    {
        if (mode == ApiReviewAccessMode.AuthenticatedHttp)
            return FromGateway(await gateway.ExecuteGraphQlQueryAsync(request.Identity, endpoint, query, ct), mode);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(JsonSerializer.Serialize(new { query }), Encoding.UTF8, "application/json") };
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/graphql-response+json"));
            var stopwatch = Stopwatch.StartNew();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await publicClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var body = await ResponseBodyReader.ReadAsync(response, cts.Token);
            stopwatch.Stop();
            LogBody("POST", endpoint, body.Evidence);
            return Inspect(response, body, stopwatch.Elapsed.TotalMilliseconds, mode, graphQl: true);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new Exec(false, mode, 0, null, null, null, new Dictionary<string, string>(), [], [], false, null, null, null, "The request did not complete within 20 s.", Timeout: true); }
        catch (HttpRequestException ex) { return new Exec(false, mode, 0, null, null, null, new Dictionary<string, string>(), [], [], false, null, null, null, $"Connection failed ({ex.HttpRequestError})."); }
    }

    private static Exec FromGateway(AuthenticatedReviewExecutionOutcome outcome, ApiReviewAccessMode mode)
    {
        if (!outcome.Executed || outcome.Result is null)
            return new Exec(false, mode, 0, null, null, null, new Dictionary<string, string>(), [], [], false, null, null, null, outcome.Message);
        var r = outcome.Result;
        var headers = new Dictionary<string, string>(r.SecurityHeaders, StringComparer.OrdinalIgnoreCase);
        // The gateway sends no Accept-Encoding and does not decode. A response encoded anyway was not analysed: its size is transfer
        // size only and its body results are not evidence.
        if (headers.TryGetValue("content-encoding", out var encoding) && !string.Equals(encoding.Trim(), "identity", StringComparison.OrdinalIgnoreCase))
            return new Exec(true, mode, r.StatusCode, r.ContentType, r.ElapsedMs, null, headers, [], [], false, null, null, null, r.Outcome, ServerFingerprints: [],
                Body: new ApiReviewResponseBody { ContentEncoding = encoding, TransferBytes = r.ContentLength, Decoding = ApiResponseBodyDecoding.NotDecoded, Reason = $"The authenticated gateway does not remove Content-Encoding ({encoding}); body analysis and payload size not tested." });
        return new Exec(true, mode, r.StatusCode, r.ContentType, r.ElapsedMs, r.ContentLength, headers, r.BodyShape, r.LeakIndicators, r.ProblemDetails, r.JsonValid, r.GraphQlErrorCount, r.GraphQlHasData, r.Outcome,
            ServerFingerprints: r.GraphQlServerFingerprints,
            Body: new ApiReviewResponseBody { TransferBytes = r.ContentLength, DecodedBytes = r.ContentLength, Decoding = r.ContentLength == 0 ? ApiResponseBodyDecoding.NoBody : ApiResponseBodyDecoding.NotEncoded, Inspected = true });
    }

    /// <summary>
    /// Public response → structural evidence. Only the DECODED body is analysed: it is scanned for leak indicators and parsed for its shape,
    /// then discarded. A body that could not be decoded or exceeded the inspection limit yields no body results (Not tested), never "clean".
    /// </summary>
    private static Exec Inspect(HttpResponseMessage response, ResponseBodyRead body, double elapsedMs, ApiReviewAccessMode mode, bool graphQl)
    {
        var text = body.Text ?? "";
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in AuthenticatedApiExecutionResult.SecurityHeaderAllowList)
            if (response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values))
                headers[name] = string.Join(", ", values).Length > 512 ? string.Join(", ", values)[..512] : string.Join(", ", values);
        var contentType = response.Content.Headers.ContentType?.MediaType;
        var leaks = JsonBodyInspector.LeakIndicators(text);
        IReadOnlyList<JsonShapeEntry> shape = [];
        bool? jsonValid = null;
        int? errors = null; bool? hasData = null;
        if (text.Length > 0 && (JsonBodyInspector.IsJsonMediaType(contentType) || graphQl || text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('[')))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                jsonValid = true;
                shape = JsonBodyInspector.Shape(doc.RootElement);
                if (graphQl && doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    errors = doc.RootElement.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array ? e.GetArrayLength() : 0;
                    hasData = doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
                }
            }
            catch (JsonException) { jsonValid = false; }
        }
        // The threshold basis is the exact decoded payload; Content-Length describes the (possibly compressed) transfer representation.
        var payload = body.Evidence.DecodedBytesIsLowerBound ? null : body.Evidence.DecodedBytes;
        return new Exec(true, mode, (int)response.StatusCode, contentType, Math.Round(elapsedMs, 1), payload, headers, shape, leaks, JsonBodyInspector.IsProblemDetails(contentType, shape), jsonValid, errors, hasData, $"HTTP {(int)response.StatusCode}",
            ServerFingerprints: graphQl ? GraphQlServerFingerprints.From(text) : null, Body: body.Evidence);
    }

    /// <summary>Body evidence of one public response — sizes, coding and state only; never the body, never the query string.</summary>
    private void LogBody(string method, string url, ApiReviewResponseBody body)
    {
        var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : "(invalid url)";
        var level = body.Decoding is ApiResponseBodyDecoding.NotEncoded or ApiResponseBodyDecoding.NoBody && body.Inspected ? LogLevel.Debug : LogLevel.Information;
        logger.Log(level, "API review response {Method} {Path}: encoding {Encoding}, transfer {TransferBytes} bytes, decoded {DecodedBytes} bytes{LowerBound}, decoding {Decoding}, inspected {Inspected}.",
            method, path, body.ContentEncoding ?? "none", body.TransferBytes?.ToString() ?? "unknown", body.DecodedBytes?.ToString() ?? "unknown", body.DecodedBytesIsLowerBound ? " (lower bound)" : "", body.Decoding, body.Inspected);
    }

    /// <summary>
    /// REST payload against the decoded size. Transfer size is evidence only; an unknown decoded size is Not tested with its reason; a
    /// counting-limit lower bound can still prove a Warning, never a Pass.
    /// </summary>
    private static ApiReviewCheck RestPayloadCheck(Exec exec, ApiReviewPolicy policy)
    {
        const string id = "rest-payload", title = "Payload size";
        var limitText = $"REST payload warning > {ApiReviewPolicy.Bytes(policy.RestPayloadThreshold)}";
        static string N(long v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        var body = exec.Body;
        var transfer = body is { ContentEncoding: { } coding, TransferBytes: { } t } ? $"transfer {N(t)} bytes, {coding}" : body is { ContentEncoding: { } c } ? $"transfer size unknown, {c}" : null;
        if (body?.Decoding == ApiResponseBodyDecoding.NoBody)
            return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotApplicable, "Not applicable: the response has no body.");
        if (exec.PayloadBytes is { } measured)
        {
            var evidence = new List<string> { $"Decoded payload: {N(measured)} bytes" };
            if (body?.ContentEncoding is not null) evidence.Add($"Transfer size: {(body.TransferBytes is { } tb ? $"{N(tb)} bytes" : "unknown")} ({body.ContentEncoding})");
            return Check(id, ApiReviewFindingType.Performance, title, policy.RestPayloadResult(measured),
                $"{N(measured)} bytes{(body?.ContentEncoding is null ? "" : $" decoded ({transfer})")} ({limitText}).", evidence);
        }
        if (body is { DecodedBytesIsLowerBound: true, DecodedBytes: { } atLeast })
            return policy.RestPayloadThreshold > 0 && atLeast > policy.RestPayloadThreshold
                ? Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.Warning, $"At least {N(atLeast)} bytes decoded — decoding stopped at the counting limit ({limitText}).", [$"Decoded payload: at least {N(atLeast)} bytes"])
                : Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotTested, $"Not tested: decoding stopped at the counting limit after {N(atLeast)} bytes; the exact payload size is unknown.");
        return Check(id, ApiReviewFindingType.Performance, title, ApiReviewCheckResult.NotTested,
            $"Not tested: {(body?.Reason is { } reason ? reason : "the response size is unknown (no Content-Length was returned).")}{(transfer is null ? "" : $" ({transfer})")}");
    }

    // ── helpers ─────────────────────────────────────────────────────────────────

    private static ApiReviewCoverage Coverage(List<ApiReviewTargetResult> results, ApiReviewRunRequest request)
    {
        var rest = results.Where(r => r.Target.ApiType == ApiReviewTargetType.Rest).ToList();
        var gql = results.Where(r => r.Target.ApiType == ApiReviewTargetType.GraphQl).ToList();
        var restOps = rest.SelectMany(r => r.Operations).ToList();
        var observedGql = gql.SelectMany(r => r.Target.Operations.Where(o => o.OperationType != GraphQlOperationType.None)).Count();
        var auth = results.Where(r => r.AccessMode is ApiReviewAccessMode.AuthenticatedHttp or ApiReviewAccessMode.Unavailable or ApiReviewAccessMode.ManualOnly).ToList();
        var pub = results.Where(r => r.AccessMode == ApiReviewAccessMode.PublicHttp).ToList();
        return new ApiReviewCoverage
        {
            RestOperationsTotal = restOps.Count(o => o.Result != ApiReviewCheckResult.ManualReview), RestOperationsReviewed = restOps.Count(o => o.Executed),
            GraphQlOperationsObserved = observedGql, GraphQlOperationsMatched = gql.SelectMany(r => r.GraphQlOperationMatches).Count(m => m.Result == ApiReviewCheckResult.Pass),
            ContractChecks = results.Sum(r => r.Checks.Count(c => c.Area == ApiReviewFindingType.Contract) + r.Operations.Sum(o => o.Checks.Count(c => c.Area is ApiReviewFindingType.Contract or ApiReviewFindingType.Drift))),
            SecurityChecks = results.Sum(r => r.Checks.Count(c => c.Area == ApiReviewFindingType.Security)),
            AuthenticatedPlanned = auth.Count, AuthenticatedExecuted = auth.Count(r => r.Status is ApiReviewTargetStatus.Completed or ApiReviewTargetStatus.PartiallyCompleted),
            PublicPlanned = pub.Count, PublicExecuted = pub.Count(r => r.Status is ApiReviewTargetStatus.Completed or ApiReviewTargetStatus.PartiallyCompleted),
            TargetsBlocked = results.Count(r => r.Status == ApiReviewTargetStatus.Blocked), TargetsCompleted = results.Count(r => r.Status == ApiReviewTargetStatus.Completed),
            UnsafeOperationsNotExecuted = request.Targets.Where(t => t.Selected).SelectMany(t => t.Operations).Count(o => !o.IsSafe),
        };
    }

    /// <summary>Introspection is expected disabled when the client policy says so or the backend decided the environment is production-like.</summary>
    private bool IntrospectionExpectedDisabled(ApiReviewRunRequest request) => request.Policy.IntrospectionExpectedDisabled || productionLike || LocalOnlyApplies(request);

    /// <summary>«Local only» is the expectation and this is not a Local environment.</summary>
    private static bool LocalOnlyApplies(ApiReviewRunRequest request) =>
        request.Policy.RuntimeSecurity?.GraphQlDeveloperTools == BirkNext.RuntimeSecurity.GraphQlDeveloperToolsExpectation.LocalOnly
        && !BirkNext.RuntimeSecurity.GraphQlExposureRules.IsLocal(request.Environment.EnvironmentType);

    /// <summary>2026-12-09 (US 52854): Nitro (GET the endpoint as a browser) and schema download (GET <c>?sdl</c> and <c>/schema.graphql</c>). Only markers
    /// of the bodies are read. A refusal for lack of access is Not tested, never a pass.</summary>
    private async Task GraphQlExposureChecksAsync(ApiReviewTarget target, ApiReviewRunRequest request, ApiReviewAccessMode mode, string endpoint,
        BirkNext.RuntimeSecurity.GraphQlDeveloperToolsExpectation expectation, List<ApiReviewCheck> checks, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var authenticated = mode == ApiReviewAccessMode.AuthenticatedHttp;
        foreach (var (feature, urls, accept) in new[]
        {
            (BirkNext.RuntimeSecurity.GraphQlExposureFeature.Nitro, (IReadOnlyList<string>)[endpoint], "text/html,application/xhtml+xml"),
            (BirkNext.RuntimeSecurity.GraphQlExposureFeature.SchemaDownload, BirkNext.RuntimeSecurity.GraphQlExposureRules.SchemaUrls(endpoint), "text/plain,application/graphql,*/*;q=0.1"),
        })
        {
            var seen = new List<(BirkNext.RuntimeSecurity.GraphQlExposureObservation Observed, string Evidence)>();
            foreach (var url in urls)
            {
                var (status, contentType, markers, message) = await ExposureProbeAsync(request, mode, url, accept, ct);
                var observed = BirkNext.RuntimeSecurity.GraphQlExposureRules.Classify(feature, status, contentType, markers);
                seen.Add((observed, status is null or 0 ? $"{url}: {message ?? "no answer"}" : $"GET {url} → HTTP {status}{(contentType is null ? "" : $" {contentType}")}"));
            }
            var strongest = BirkNext.RuntimeSecurity.GraphQlExposureRules.Strongest(seen.Select(x => x.Observed));
            var evidence = string.Join("; ", seen.Where(x => x.Observed == strongest).Select(x => x.Evidence));
            var (result, detail) = BirkNext.RuntimeSecurity.GraphQlExposureRules.Assess(feature, strongest, authenticated, expectation, request.Environment.EnvironmentType, evidence);
            var id = feature == BirkNext.RuntimeSecurity.GraphQlExposureFeature.Nitro ? BirkNext.RuntimeSecurity.GraphQlExposureRules.NitroCheckId : BirkNext.RuntimeSecurity.GraphQlExposureRules.SchemaCheckId;
            var label = BirkNext.RuntimeSecurity.GraphQlExposureRules.Label(feature);
            checks.Add(Check(id, ApiReviewFindingType.Security, label, result, detail, [.. seen.Select(x => x.Evidence)]));
            if (result is ApiReviewCheckResult.Fail or ApiReviewCheckResult.Warning)
                Add(targetFindings, findings, Finding(target, id + "-exposed", result == ApiReviewCheckResult.Fail ? ApiReviewSeverity.Medium : ApiReviewSeverity.Low, ApiReviewFindingType.Security, endpoint, label,
                    $"{label} is shown in {request.Environment.EnvironmentType}", detail,
                    feature == BirkNext.RuntimeSecurity.GraphQlExposureFeature.Nitro ? "Turn Nitro off outside Local (for example MapGraphQL().WithOptions(o => o.Tool.Enable = IsLocal()))." : "Turn schema download off outside Local (EnableSchemaRequests / EnableSchemaFileSupport = IsLocal()).",
                    [.. seen.Select(x => x.Evidence)], result));
        }
    }

    private async Task<(int? Status, string? ContentType, List<string> Markers, string? Message)> ExposureProbeAsync(ApiReviewRunRequest request, ApiReviewAccessMode mode, string url, string accept, CancellationToken ct)
    {
        if (mode == ApiReviewAccessMode.AuthenticatedHttp)
        {
            var outcome = await gateway.ExecuteSafeRequestAsync(request.Identity, new Fuzzing.ApiSafeRequest("GET", url, [], Accept: accept, ReadMarkers: true), ct);
            return outcome.Result is { } r ? (r.StatusCode, r.ContentType, r.BodyMarkers, null) : (null, null, [], outcome.Message);
        }
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, url);
            message.Headers.TryAddWithoutValidation("Accept", accept);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var response = await publicClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            var body = await ResponseBodyReader.ReadAsync(response, cts.Token);
            return ((int)response.StatusCode, response.Content.Headers.ContentType?.MediaType, BirkNext.RuntimeSecurity.GraphQlExposureRules.Markers(body.Text), null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return (null, null, [], "the request did not complete within 20 s"); }
        catch (HttpRequestException ex) { return (null, null, [], $"connection failed ({ex.HttpRequestError})"); }
    }

    private static string Label(ApiReviewAccessMode mode) => mode == ApiReviewAccessMode.AuthenticatedHttp ? "authenticated HTTP (gateway)" : "public HTTP";

    private static ApiReviewCheckResult Worst(IEnumerable<ApiReviewCheckResult> results)
    {
        var list = results.ToList();
        if (list.Contains(ApiReviewCheckResult.Fail)) return ApiReviewCheckResult.Fail;
        if (list.Contains(ApiReviewCheckResult.Blocked)) return ApiReviewCheckResult.Blocked;
        if (list.Contains(ApiReviewCheckResult.Warning)) return ApiReviewCheckResult.Warning;
        if (list.Contains(ApiReviewCheckResult.ManualReview)) return ApiReviewCheckResult.ManualReview;
        return list.Count == 0 ? ApiReviewCheckResult.NotTested : ApiReviewCheckResult.Pass;
    }

    // ── Runtime security: cross-origin CORS and API documentation exposure ─────────────────────────────────

    /// <summary>
    /// Records the frontend-origin preflight against the expectations and — outside production-like environments — probes up to three
    /// configured allowed origins and one synthetic foreign origin. Wildcard findings stay with the existing CORS policy check (no duplicates).
    /// </summary>
    private async Task<List<ApiReviewCheck>> CrossOriginProbesAsync(ApiReviewTarget target, ApiReviewRunRequest request, Uri? frontendOrigin, int? frontendStatus,
        Dictionary<string, string> frontendHeaders, List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var checks = new List<ApiReviewCheck>();
        var expectations = request.Policy.RuntimeSecurity?.Cors ?? new CorsExpectations();
        var observations = new List<CorsProbeObservation>();
        var url = $"{target.Origin}{target.BasePath}";
        if (frontendOrigin is not null)
            observations.Add(CorsProbeRules.Evaluate(CorsProbeKind.FrontendOrigin, frontendOrigin.GetLeftPart(UriPartial.Authority).ToLowerInvariant(),
                frontendStatus, frontendHeaders, expectations, target.AuthRequired));
        if (productionLike)
        {
            checks.Add(Check("cors-cross-origin", ApiReviewFindingType.Security, "Cross-origin CORS", ApiReviewCheckResult.NotTested, "Production policy: configured-origin and foreign-origin preflights are not sent."));
            corsProbes[target.TargetId] = observations;
            return checks;
        }
        var configured = expectations.AllowedOrigins.Select(CorsProbeRules.NormalizeOrigin).Where(o => o is not null).Select(o => o!)
            .Where(o => frontendOrigin is null || !string.Equals(o, frontendOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(CorsProbeRules.MaxConfiguredOriginProbes).ToList();
        foreach (var allowed in configured)
        {
            var (status, headers) = await ApiRuntimeSecurityProbes.PreflightAsync(publicClient, url, allowed, ct);
            observations.Add(CorsProbeRules.Evaluate(CorsProbeKind.ConfiguredAllowedOrigin, allowed, status, headers, expectations, target.AuthRequired));
        }
        var (foreignStatus, foreignHeaders) = await ApiRuntimeSecurityProbes.PreflightAsync(publicClient, url, CorsProbeRules.ForeignOrigin, ct);
        var foreign = CorsProbeRules.Evaluate(CorsProbeKind.ForeignOrigin, CorsProbeRules.ForeignOrigin, foreignStatus, foreignHeaders, expectations, target.AuthRequired);
        observations.Add(foreign);
        corsProbes[target.TargetId] = observations;

        foreach (var o in observations.Where(o => o.RuleId is not null and not ("cors-wildcard-credentials" or "cors-wildcard-authenticated")).GroupBy(o => o.RuleId).Select(g => g.First()))
        {
            var evidence = new List<string> { $"Probe: {o.Kind} {o.Origin}", $"HTTP {o.StatusCode?.ToString() ?? "no response"}", $"Access-Control-Allow-Origin: {o.AllowOrigin ?? "absent"}", $"Access-Control-Allow-Credentials: {(o.AllowCredentials ? "true" : "absent/false")}" };
            var (severity, title, recommendation) = o.RuleId switch
            {
                "cors-reflected-origin-credentials" => (ApiReviewSeverity.High, "Arbitrary origin reflected with credentials", "Replace origin reflection with an explicit allowlist; never combine reflection with credentials."),
                "cors-reflected-origin" => (ApiReviewSeverity.Medium, "Arbitrary origin reflected on an authenticated API", "Allow only the known frontend origins."),
                "cors-reflected-origin-public" => (ApiReviewSeverity.Low, "Arbitrary origin reflected on a public API", "Confirm the API is intended for any origin; prefer an explicit allowlist."),
                "cors-credentials-unexpected" => (ApiReviewSeverity.Medium, "Credentialed CORS allowed against expectation", "Remove Access-Control-Allow-Credentials or update the Target Environment expectation."),
                "cors-allowed-origin-denied" => (ApiReviewSeverity.Low, "Configured allowed origin not granted", "Add the origin to the API's CORS policy or correct the Target Environment expectation."),
                _ => (ApiReviewSeverity.Low, "Origin granted outside the allowed list", "Align the API's CORS policy with the allowed origins."),
            };
            Add(targetFindings, findings, Finding(target, o.RuleId!, severity, ApiReviewFindingType.Security, target.Origin, "CORS", title, o.Note, recommendation, evidence,
                o.Assessment == CorsAssessment.UnexpectedDeny ? ApiReviewCheckResult.Warning : ApiReviewCheckResult.Fail));
        }
        checks.Add(Check("cors-foreign-origin", ApiReviewFindingType.Security, "Foreign-origin CORS",
            foreign.Assessment switch
            {
                CorsAssessment.AsExpected => ApiReviewCheckResult.Pass,
                CorsAssessment.NotVerified => ApiReviewCheckResult.NotTested,
                CorsAssessment.Observation => ApiReviewCheckResult.ManualReview,
                _ => foreign.AllowCredentials ? ApiReviewCheckResult.Fail : ApiReviewCheckResult.Warning,
            }, $"Synthetic origin {foreign.Origin}: {foreign.Observed}. {foreign.Note}"));
        if (configured.Count > 0)
            checks.Add(Check("cors-allowed-origins", ApiReviewFindingType.Security, "Configured allowed origins",
                observations.Where(o => o.Kind == CorsProbeKind.ConfiguredAllowedOrigin).All(o => o.Assessment == CorsAssessment.AsExpected) ? ApiReviewCheckResult.Pass : ApiReviewCheckResult.Warning,
                $"{configured.Count} configured origin(s) probed."));
        var excessMethods = observations.SelectMany(o => CorsProbeRules.Excess(o.AllowMethods, expectations.AllowedMethods)).Where(m => m != "*").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var excessHeaders = observations.SelectMany(o => CorsProbeRules.Excess(o.AllowHeaders, expectations.AllowedHeaders)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (excessMethods.Count + excessHeaders.Count > 0)
            Add(targetFindings, findings, Finding(target, "cors-preflight-broader-than-expected", ApiReviewSeverity.Low, ApiReviewFindingType.Security, target.Origin, "CORS",
                "Preflight grants more than the expected methods/headers", "The preflight response allows methods or headers outside the Target Environment expectation.",
                "Restrict Access-Control-Allow-Methods/Headers to what the frontend uses.",
                [.. excessMethods.Select(m => $"Method: {m}"), .. excessHeaders.Select(h => $"Header: {h}")], ApiReviewCheckResult.Warning));
        return checks;
    }

    /// <summary>Attaches the CORS probe matrix and — once per API origin, outside production-like environments — documentation exposure.</summary>
    private async Task<ApiReviewTargetResult> AttachRuntimeSecurityAsync(ApiReviewTargetResult result, ApiReviewRunRequest request, List<ApiReviewFinding> findings, CancellationToken ct)
    {
        var target = result.Target;
        if (corsProbes.TryGetValue(target.TargetId, out var probes)) result = result with { CorsProbes = probes };
        if (result.Status is not (ApiReviewTargetStatus.Completed or ApiReviewTargetStatus.PartiallyCompleted)) return result;
        if (productionLike)
            return result with
            {
                Checks = [.. result.Checks, Check("api-docs-exposure", ApiReviewFindingType.Security, "API documentation exposure", ApiReviewCheckResult.NotTested, "Production policy: documentation endpoints are not probed.")],
            };
        var runtime = request.Policy.RuntimeSecurity;
        if ((runtime?.ApiDocumentationExposure ?? ApiDocumentationExposureExpectation.NotSpecified) == ApiDocumentationExposureExpectation.NotSpecified
            && (runtime?.ApiDocumentationPaths.Count ?? 0) == 0)
        {
            // No expectation and no configured path: nothing is sent, so a review without the setting adds no documentation traffic.
            return result with
            {
                DocumentationExposure = new ApiDocumentationExposureResult
                {
                    TargetId = target.TargetId, Origin = target.Origin, Observed = ApiDocumentationProbeState.NotVerified, Assessment = ApiDocumentationAssessment.NotVerified,
                    Reason = "Not probed: set an API documentation exposure expectation (or documentation paths) in the Target Environment API review safety settings to probe this API's documentation endpoints.",
                },
                Checks = [.. result.Checks, Check("api-docs-exposure", ApiReviewFindingType.Security, "API documentation exposure", ApiReviewCheckResult.NotTested, "Not probed: no API documentation exposure expectation is set for this Target Environment.")],
            };
        }
        var first = !exposureByOrigin.TryGetValue(target.Origin, out var exposure);
        exposure ??= exposureByOrigin[target.Origin] = await ApiRuntimeSecurityProbes.DocumentationExposureAsync(publicClient, openApi, target.TargetId, target.Origin,
            target.ContractSource, request.Policy.RuntimeSecurity, ct);
        var checkResult = exposure.Assessment switch
        {
            ApiDocumentationAssessment.AsExpected => ApiReviewCheckResult.Pass,
            ApiDocumentationAssessment.UnexpectedExposure => ApiReviewCheckResult.Fail,
            ApiDocumentationAssessment.UnexpectedAbsence => ApiReviewCheckResult.Warning,
            ApiDocumentationAssessment.NoExpectation => ApiReviewCheckResult.ManualReview,
            _ => ApiReviewCheckResult.NotTested,
        };
        var checks = result.Checks.Append(Check("api-docs-exposure", ApiReviewFindingType.Security, "API documentation exposure", checkResult, exposure.Reason,
            exposure.Probes.Select(p => $"{p.Path} → {(p.StatusCode?.ToString() ?? "no response")} ({p.State})").ToList())).ToList();
        var added = 0;
        if (first && exposure.Assessment == ApiDocumentationAssessment.UnexpectedExposure)
        {
            var publicDocs = exposure.Observed == ApiDocumentationProbeState.ReachablePublic;
            var targetFindings = new List<ApiReviewFinding>();
            Add(targetFindings, findings, Finding(target, publicDocs ? "api-docs-unexpected-exposure" : "api-docs-unexpected-endpoint", publicDocs ? ApiReviewSeverity.Medium : ApiReviewSeverity.Low,
                ApiReviewFindingType.Security, target.Origin, "API documentation", publicDocs ? "API documentation served without authentication" : "API documentation endpoint present (protected)",
                exposure.Reason, publicDocs ? "Protect or disable the documentation endpoint for this environment, or change the Target Environment expectation if exposure is intended." : "Remove the documentation endpoint for this environment or update the expectation.",
                exposure.Probes.Where(p => p.State is ApiDocumentationProbeState.ReachablePublic or ApiDocumentationProbeState.ReachableProtected)
                    .Select(p => $"{p.Path} → HTTP {p.StatusCode} ({p.DocumentKind ?? p.State.ToString()})").ToList()));
            added = targetFindings.Count;
        }
        return result with { DocumentationExposure = exposure, Checks = checks, FindingCount = result.FindingCount is { } count ? count + added : result.FindingCount };
    }

    private static void Add(List<ApiReviewFinding> targetFindings, List<ApiReviewFinding> all, ApiReviewFinding finding) { targetFindings.Add(finding); all.Add(finding); }

    private static ApiReviewFinding Finding(ApiReviewTarget target, string id, ApiReviewSeverity severity, ApiReviewFindingType type, string endpoint, string check, string title, string description,
        string recommendation, List<string> evidence, ApiReviewCheckResult result = ApiReviewCheckResult.Fail, ApiReviewDriftClassification? drift = null) =>
        OpenApiDocumentReview.Finding(target.TargetId, id, severity, type, endpoint, check, title, description, recommendation, evidence, result, drift);

    private static ApiReviewCheck Check(string id, ApiReviewFindingType area, string title, ApiReviewCheckResult result, string detail, List<string>? evidence = null) =>
        OpenApiDocumentReview.Check(id, area, title, result, detail, evidence);
}
