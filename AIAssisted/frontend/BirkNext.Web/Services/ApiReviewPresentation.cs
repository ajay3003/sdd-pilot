using BirkNext.ApiReview;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// Pure projection of the API Quality Review's authoritative state into the page's presentation records. Inputs: the active
/// <see cref="FrontendAnalysisContext"/>, the resolved <see cref="ApiReviewTarget"/> list, <see cref="AuthenticatedReviewCapabilities"/>,
/// <see cref="ApiReviewRunEligibility"/> (the ONE Run rule), <see cref="ApiReviewHistory"/> and the <see cref="ApiReviewReport"/>.
/// No I/O and no review decision of its own: whether Run is enabled, which access mode a target got and what a target's status is
/// are read from those sources and only translated into tester-facing wording.
/// </summary>
public static class ApiReviewPresentation
{
    public const string TargetEnvironmentsHref = ApiReviewRunEligibility.TargetEnvironmentsHref;
    public const string ReadOnlyTitle = "Read-only API review";
    public const string ReadOnlySummary = "The automated review does not execute write operations. Only safe requests are sent: REST GET, HEAD and OPTIONS, and GraphQL queries. Mutations and other write operations are listed for manual review and never called.";
    public const string SecurityScopeNote = "Read-only security checks: TLS scheme, the headers the Target Environment expects, CORS preflights (frontend origin; outside production also configured allowed origins and a synthetic foreign origin), API documentation exposure against its expectation, server disclosure, GraphQL introspection policy and authentication enforcement without a credential. Authorization between roles is tested only by explicit Authorization scenarios; cookies are inspected by Frontend Quality Review; rate limiting is not tested. An empty list means no configured issue was detected on the assessed targets; it does not establish that the API is secure.";
    public const string TimingScopeNote = "Response timing is measured from the backend gateway to the API. It is not end-user or browser latency.";
    /// <summary>The same fact under a "Timing note" label in Read-only review.</summary>
    public const string TimingScopeShort = "Measured backend gateway → API, not browser or end-user latency.";
    public const string LatencySourceLabel = "Single Request Latency";

    /// <summary>Visible tab label. Keys stay stable ("Errors"); the label names the domain: error HANDLING, not errors found.</summary>
    public static string TabLabel(string tab) => tab == "Errors" ? "Error handling" : tab;

    /// <summary>The thresholds this review was evaluated with, from the report's own policy snapshot.</summary>
    public static ApiReviewPerformanceProfile ProfileOf(FrontendThresholdMode mode) => mode switch
    {
        FrontendThresholdMode.Default => ApiReviewPerformanceProfile.Default,
        FrontendThresholdMode.Strict => ApiReviewPerformanceProfile.Strict,
        _ => ApiReviewPerformanceProfile.Custom,
    };

    public static string ProfileLabel(ApiReviewPerformanceProfile profile) => profile switch
    {
        ApiReviewPerformanceProfile.Default => "Default",
        ApiReviewPerformanceProfile.Strict => "Strict",
        ApiReviewPerformanceProfile.Custom => "Custom",
        _ => "Profile not recorded",
    };

    /// <summary>
    /// The performance policy a result was evaluated with, from its own snapshot. Values an older report did not record read "Not recorded"
    /// — never today's settings, and the profile is never inferred from matching values.
    /// </summary>
    public static IReadOnlyList<(string Label, string Value)> PerformancePolicy(ApiReviewPolicy policy) =>
    [
        ("Profile", ProfileLabel(policy.PerformanceProfile)),
        ("Single request latency", $"{policy.LatencyPolicyText}{(policy.LatencySource is { } source ? $" ({source})" : "")}"),
        ("Average API latency", policy.AverageLatencyWarningMs is { } average ? $"warning > {average} ms (mean of a target's review requests, 2+ samples)" : "Not recorded"),
        ("REST payload", $"warning > {ApiReviewPolicy.Bytes(policy.RestPayloadThreshold)}"),
        ("GraphQL payload", policy.GraphQlPayloadWarningBytes is { } gql ? $"warning > {ApiReviewPolicy.Bytes(gql)} (observed business responses)" : "Not recorded"),
        ("Compression minimum payload", policy.CompressionMinimumBytes is { } min ? ApiReviewPolicy.Bytes(min) : "Not recorded (every advertised response was evaluated)"),
    ];

    public static string PerformanceThresholdsNote(ApiReviewPolicy policy) =>
        (policy.LatencySource == LatencySourceLabel ? "API response timing is evaluated against the target's Single Request Latency threshold. " : "")
        + $"Thresholds used by this review — response time: {policy.LatencyPolicyText}{(policy.LatencySource is { } source ? $" ({source})" : "")}"
        + $" · REST payload: warning > {ApiReviewPolicy.Bytes(policy.RestPayloadThreshold)}"
        + (policy.GraphQlPayloadWarningBytes is { } gql ? $" · GraphQL payload: warning > {ApiReviewPolicy.Bytes(gql)} (observed business responses only; the safe query is not a business payload)" : "")
        + ". Source: Target Environment → Performance Thresholds, captured when the review ran.";

    /// <summary>
    /// Per selected target: its own access requirement and whether it can be met now. A public target is ready; an authenticated
    /// target is ready only with an available authenticated API context — public reachability never makes it ready.
    /// </summary>
    public static IReadOnlyList<ApiReviewTargetAccessRow> TargetAccess(IReadOnlyList<ApiReviewTarget> targets, IReadOnlyCollection<string> selected, ApiReviewAccessAvailability availability) =>
        targets.Where(t => selected.Contains(t.TargetId)).Select(t =>
        {
            var ready = !t.AuthRequired || availability == ApiReviewAccessAvailability.Available;
            return new ApiReviewTargetAccessRow(DisplayName(t), t.ApiType == ApiReviewTargetType.GraphQl ? "GraphQL" : "REST",
                t.AuthRequired ? "Authenticated" : "Public", ready,
                ready ? (t.AuthRequired ? "Authenticated API context available" : "Public access available") : availability == ApiReviewAccessAvailability.Loading ? "Checking…" : "Authenticated API context unavailable");
        }).ToList();

    /// <summary>The frontend entry point's sign-in rule — a fact about the frontend, never about the APIs.</summary>
    public static string FrontendSignInLabel(FrontendAnalysisContext context) =>
        context.RequiresAuthentication
            ? $"Required ({AuthenticationPresentation.ProviderLabel(context.AuthenticationType)})"
            : "Not required for frontend entry point";

    public const string PerformanceScopeNote = "API response timing from the review's own requests (backend gateway to the API). This is not a load test. Not end-user or production performance.";

    /// <summary>The short Security tab lead; the full scope (<see cref="SecurityScopeNote"/>) is one disclosure away.</summary>
    public const string SecurityLead = "BirkNext's own passive, read-only header and response checks on the assessed targets (not the Passive Web Security / OWASP ZAP engine of Frontend Quality Review). No findings here does not establish that the API is secure.";

    /// <summary>
    /// The one source of what a person still has to review. The summary said three areas and the limitations said five,
    /// from two hand-maintained lists that overlapped without saying so — the same obligations counted two different ways.
    ///
    /// There are three areas; the five statements were the detail underneath them. Nothing was added or dropped in the
    /// regrouping: a GraphQL mutation is a write operation, and JSON value semantics are part of whether the returned
    /// data is correct. Every surface counts <see cref="ManualReviewAreas"/> and lists <see cref="LimitationSummary"/>,
    /// both derived from here, so the two numbers cannot disagree again.
    ///
    /// These are review obligations, never findings: they are not counted in findings or severity totals.
    /// </summary>
    public static readonly IReadOnlyList<ApiReviewManualObligation> ManualReviewObligations =
    [
        new("Write operations and side effects",
        [
            "Write behaviour and side effects",
            "GraphQL mutation behaviour (never executed)",
        ]),
        new("Authorization between roles and tenants",
        [
            "Role-based authorization correctness",
        ]),
        new("Business correctness of returned data",
        [
            "Business correctness of returned data",
            "JSON value semantics beyond the recorded structure",
        ]),
    ];

    /// <summary>
    /// Why the effective authentication mode will not reach the selected protected targets, with the explicit next step. Auto chooses None
    /// when the environment's frontend needs no sign-in (an anonymous-capable operation); the API can still require authentication. A verified
    /// attended session is never used silently: the person selects Attended. Null when the mode reaches every protected target (or none is selected).
    /// </summary>
    public static string? AuthenticationModeNote(BirkNext.RuntimeAuthentication.RuntimeAuthenticationResolution? resolution, IReadOnlyList<ApiReviewTarget> selected,
        AuthenticatedReviewCapabilities? capabilities)
    {
        var protectedCount = selected.Count(t => t.AuthRequired);
        if (resolution is null || protectedCount == 0) return null;
        var mode = resolution.Effective;
        if (mode is not (BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.None or BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.Unattended)) return null;
        var targets = protectedCount == 1 ? "The selected API target requires" : $"{protectedCount} selected API targets require";
        var session = capabilities?.AuthenticatedApi == true ? " A verified attended session is available for this environment: select Attended to use it." : " Select Attended and sign in through Target Environment → Authentication to review them.";
        var why = mode == BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.Unattended
            ? "Unattended authentication cannot be used for API requests in this review."
            : resolution.Requested == BirkNext.RuntimeAuthentication.RuntimeAuthenticationMode.Auto
                ? $"Auto chose None ({resolution.Reason.TrimEnd('.')}): the frontend needs no sign-in, but the API is a separate question."
                : "Authentication None is selected.";
        return $"{why} {targets} authentication, so {(protectedCount == 1 ? "it is" : "they are")} blocked before execution — reported as blocked, never passed.{session} Nothing is transferred automatically.";
    }

    /// <summary>What each manual area is for and the evidence that settles it. BirkNext records no decision for these yet.</summary>
    public static (string Purpose, string Evidence) ManualObligationGuide(string area) => area switch
    {
        "Write operations and side effects" => ("Confirm that writes behave correctly and safely: the review never sends POST/PUT/PATCH/DELETE or GraphQL mutations.",
            "A controlled test of each write operation in an approved environment, with its side effects (records, messages) checked."),
        "Authorization between roles and tenants" => ("Confirm that each role and tenant sees and changes only what it may; one rejected anonymous request proves nothing about this.",
            "Requests made as different roles/tenants against the same resources, with expected allow/deny outcomes."),
        "Business correctness of returned data" => ("Confirm that returned values are right for the business, not only structurally valid.",
            "Spot checks of returned data against an agreed source of truth or test data."),
        _ => ("Review this area manually.", "Evidence agreed with the test lead."),
    };

    /// <summary>The areas a person still has to review — this is what "N manual review areas" counts, everywhere.</summary>
    public static IReadOnlyList<string> ManualReviewAreas => ManualReviewObligations.Select(o => o.Area).ToList();

    /// <summary>The detail under those areas. More statements than areas, by construction, never a second count.</summary>
    public static IReadOnlyList<string> LimitationSummary => ManualReviewObligations.SelectMany(o => o.Details).ToList();

    // ── Access ────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static ApiReviewAccessAvailability Availability(FrontendAnalysisContext? context, AuthenticatedReviewCapabilities? capabilities)
    {
        if (context is null || capabilities is null) return ApiReviewAccessAvailability.Loading;
        if (capabilities.AuthenticatedApi) return ApiReviewAccessAvailability.Available;
        return context.ActiveProfile.Authentication.AuthenticatedTestingMethod switch
        {
            AuthenticatedTestingMethod.ManualOnly => ApiReviewAccessAvailability.ManualOnly,
            // The backend reports Waiting (or Stale) for a proxy environment it could evaluate; NotApplicable under the
            // proxy method only comes from the client-side fallback when the capability request itself failed.
            AuthenticatedTestingMethod.LocalHttpsProxy => capabilities.ContextStatus switch
            {
                AuthenticatedApiContextStatus.Expired => ApiReviewAccessAvailability.Expired,
                AuthenticatedApiContextStatus.WaitingForAuthenticatedTraffic or AuthenticatedApiContextStatus.Stale => ApiReviewAccessAvailability.WaitingForAuthenticatedTraffic,
                _ => ApiReviewAccessAvailability.StatusUnavailable,
            },
            _ => ApiReviewAccessAvailability.NotSupportedByMethod,
        };
    }

    /// <summary>Target Environment → Authentication for the active environment: where authenticated access is set up.</summary>
    public static string AuthenticationHref(FrontendAnalysisContext? context) => ApiReviewRunEligibility.AuthenticationHref(context?.ActiveProfile.Id);

    public static string ApiAccessLabel(ApiReviewAccessAvailability availability, bool anyTargetRequiresAuth) => availability switch
    {
        ApiReviewAccessAvailability.Loading => "Resolving…",
        ApiReviewAccessAvailability.Available => "Authenticated API context: Available",
        _ when !anyTargetRequiresAuth => "Public only",
        _ => "Authenticated API context: Unavailable",
    };

    public static ApiReviewTargetSummaryModel TargetSummary(FrontendAnalysisContext context, AuthenticatedReviewCapabilities? capabilities, IReadOnlyList<ApiReviewTarget> targets)
    {
        var availability = Availability(context, capabilities);
        var anyAuth = targets.Any(t => t.AuthRequired);
        var profile = context.ActiveProfile;
        var production = profile.EnvironmentType == FrontendEnvironmentType.Production;
        return new(
            string.IsNullOrWhiteSpace(profile.Name) ? "Unnamed environment" : profile.Name,
            FrontendQualityLandingPresentation.EnvironmentTypeLabel(profile.EnvironmentType),
            string.IsNullOrWhiteSpace(context.TargetUrl) ? "Not configured" : context.TargetUrl,
            FrontendSignInLabel(context),
            ApiAccessLabel(availability, anyAuth),
            availability,
            [
                new("Environment type", profile.EnvironmentType.ToString()),
                new("Environment ID", profile.Id),
                new("Authenticated testing method", AuthenticatedTestingMethodLabels.Option(profile.Authentication.AuthenticatedTestingMethod)),
                new("Review policy", production ? "Passive read-only review; unknown-route and invalid-query error probes are disabled in production" : "Read-only review with safe error probes (unknown route, invalid query)"),
                new("Request execution", "Safe requests only (REST GET/HEAD/OPTIONS, GraphQL queries). Authenticated requests are executed by the backend gateway; the review never receives a token."),
                new("Authenticated API context", capabilities is null ? "Resolving…" : ContextStatusLabel(capabilities.ContextStatus)),
            ]);
    }

    public static string ContextStatusLabel(AuthenticatedApiContextStatus status) => status switch
    {
        AuthenticatedApiContextStatus.Available => "Available (memory only)",
        AuthenticatedApiContextStatus.Expired => "Expired",
        AuthenticatedApiContextStatus.Stale => "Stale — environment changed",
        AuthenticatedApiContextStatus.WaitingForAuthenticatedTraffic => "Waiting for authenticated traffic",
        _ => "Not applicable",
    };

    public static ApiReviewAccessPanelModel AccessPanel(FrontendAnalysisContext? context, AuthenticatedReviewCapabilities? capabilities, IReadOnlyList<ApiReviewTarget> targets, IReadOnlyCollection<string> selected)
    {
        var availability = Availability(context, capabilities);
        var needed = targets.Any(t => selected.Contains(t.TargetId) && t.AuthRequired);
        var technical = new List<ApiReviewTechnicalField>();
        if (context is not null)
            technical.Add(new("Authenticated testing method", AuthenticatedTestingMethodLabels.Option(context.ActiveProfile.Authentication.AuthenticatedTestingMethod)));
        if (capabilities is not null)
        {
            technical.Add(new("Authenticated API context", availability == ApiReviewAccessAvailability.StatusUnavailable
                ? ApiReviewAccessAvailabilities.Label(availability) : ContextStatusLabel(capabilities.ContextStatus)));
            technical.Add(new("REST", capabilities.AuthenticatedRest ? "Authenticated REST traffic observed" : "No authenticated REST traffic observed"));
            technical.Add(new("GraphQL", capabilities.AuthenticatedGraphQlQuery ? "Authenticated GraphQL query traffic observed" : "No authenticated GraphQL traffic observed"));
            if (capabilities.ObservedHost is { Length: > 0 } host) technical.Add(new("Observed host", host));
            if (!capabilities.AuthenticatedApi && capabilities.Reason is { Length: > 0 } reason) technical.Add(new("Resolution", reason));
        }
        // Which methods are safe is Read-only review's fact; this row says who holds the credential.
        technical.Add(new("Execution", "Authenticated requests executed by the backend gateway. The review does not receive a token."));

        var authHref = AuthenticationHref(context);
        return availability switch
        {
            ApiReviewAccessAvailability.Loading => new(availability, needed, "Resolving whether authenticated API requests can be included…", [], null, authHref, technical),
            ApiReviewAccessAvailability.Available => new(availability, needed,
                "Authenticated REST and GraphQL requests can be included. They are executed read-only through the existing secure gateway session.",
                [], "Manage authentication", authHref, technical),
            ApiReviewAccessAvailability.ManualOnly => new(availability, needed,
                "This environment is manual-verification only. The review can inspect public API behaviour; authenticated APIs must be verified manually.",
                [], "Change authenticated testing method", authHref, technical),
            ApiReviewAccessAvailability.NotSupportedByMethod => new(availability, needed,
                "The Managed Edge browser method provides no authenticated API execution. The review can inspect public API behaviour only.",
                ["Open Target Environment → Authentication and switch the authenticated testing method to the Local HTTPS Proxy.", "Start the proxy, open the dedicated Edge browser, sign in and use the target application.", "Return to API Quality Review once authenticated traffic is observed."],
                "Change authenticated testing method", authHref, technical),
            _ => new(availability, needed,
                availability == ApiReviewAccessAvailability.Expired
                    ? "The authenticated session expired. The review can currently inspect public API behaviour only."
                    : "The review can currently inspect public API behaviour only.",
                [
                    "Open Target Environment → Authentication.",
                    "Start the Local HTTPS Proxy.",
                    "Open the dedicated Edge browser.",
                    "Sign in and perform an authenticated action against the target.",
                    "Return to API Quality Review once authenticated traffic is observed.",
                ],
                "Open Authentication setup", authHref, technical),
        };
    }

    // ── Readiness ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Readiness mirrors <see cref="ApiReviewRunEligibility"/>: Blocked iff Run is disabled, otherwise Ready or
    /// "Ready to run with limitations".
    ///
    /// What counts as a material limitation: something that removes a check the selected scope would otherwise run.
    /// <list type="bullet">
    /// <item>A selected target needs authentication and no authenticated context is available — those operations cannot
    /// be exercised.</item>
    /// <item>A selected REST target has no published contract — live responses are still reviewed structurally, but
    /// contract validation against documented operations cannot run.</item>
    /// <item>GraphQL introspection was unavailable in the latest review — schema-dependent checks cannot run.</item>
    /// </list>
    /// What does not flip the level, and is listed rather than counted: no previous baseline. A first review has nothing
    /// to compare against, so drift comparison is not reduced, it is not yet applicable — saying a review is limited
    /// because it is the first one would make every environment start out limited forever. Missing optional evidence is
    /// a limitation only when it actually removes a check from the selected scope.
    ///
    /// None of this is a result: a limitation describes what the review can execute, never what it will find.
    /// </summary>
    public static ApiReviewReadinessModel Readiness(ApiReviewRunEligibility eligibility, FrontendAnalysisContext? context, IReadOnlyList<ApiReviewTarget> targets, IReadOnlyCollection<string> selected, AuthenticatedReviewCapabilities? capabilities, ApiReviewContractPanelModel? contracts = null)
    {
        var chosen = targets.Where(t => selected.Contains(t.TargetId)).ToList();
        if (context is null) return new(ApiReviewReadinessLevel.Loading, "Loading target environment", eligibility.Reason, chosen.Count, [], null, null);
        // Targets exist and none is selected: the person still has to choose — that needs review, it is not a blocker.
        if (!eligibility.Enabled && eligibility.Reason == ApiReviewRunEligibility.NoSelectionReason && targets.Count > 0)
            return new(ApiReviewReadinessLevel.NeedsReview, "Needs review · choose the API targets to review", "Select at least one API target; nothing is blocked.", 0, [], null, null,
                RunUnavailableReason: "Run unavailable — select at least one API target.");
        var availability = Availability(context, capabilities);
        if (!eligibility.Enabled)
        {
            var href = eligibility.ActionHref ?? (eligibility.ActionText is null ? null : TargetEnvironmentsHref);
            // Blocked only by missing authenticated context: say which scope needs it and what is missing, then one action.
            if (eligibility.Reason == ApiReviewRunEligibility.NoAuthContextReason && chosen.Count > 0)
            {
                // Run is blocked by auth only when EVERY selected target requires it (ApiReviewRunEligibility), so the
                // subject below is always exact. The proxy/Edge procedure lives in Authentication details, not here.
                var subject = chosen.Count switch { 1 => "The selected API requires", 2 => "Both selected APIs require", var n => $"All {n} selected APIs require" };
                var (missing, help) = availability switch
                {
                    ApiReviewAccessAvailability.Expired => ("the authenticated API session has expired", (string?)null),
                    // Not an authentication procedure: the status itself is missing, so say where to look.
                    ApiReviewAccessAvailability.StatusUnavailable => ("the authenticated API status could not be resolved",
                        "The backend did not report authenticated capability; confirm it is running, then return here."),
                    _ => ("no authenticated API context is available", null),
                };
                return new(ApiReviewReadinessLevel.Blocked, "Blocked",
                    $"{subject} authenticated access, but {missing}.", chosen.Count, [], eligibility.ActionText, href, help,
                    $"Run unavailable — authenticated API context is required for the selected {(chosen.Count == 1 ? "API" : "APIs")}.");
            }
            return new(ApiReviewReadinessLevel.Blocked, "Blocked", eligibility.Reason, chosen.Count, [], eligibility.ActionText, href,
                RunUnavailableReason: $"Run unavailable — {eligibility.Reason}");
        }

        var authenticated = capabilities?.AuthenticatedApi == true;
        var rest = chosen.Count(t => t.ApiType == ApiReviewTargetType.Rest);
        var gql = chosen.Count(t => t.ApiType == ApiReviewTargetType.GraphQl);
        var authTargets = chosen.Count(t => t.AuthRequired);
        var items = new List<ApiReviewReadinessItem>();
        if (rest > 0) items.Add(new($"{rest} REST {(rest == 1 ? "target" : "targets")} selected", ApiReviewReadinessItemState.Ok));
        if (gql > 0) items.Add(new($"{gql} GraphQL {(gql == 1 ? "target" : "targets")} selected", ApiReviewReadinessItemState.Ok));
        items.Add(new("Read-only review available", ApiReviewReadinessItemState.Ok));
        if (authTargets == 0)
            items.Add(new("No selected API requires authentication", ApiReviewReadinessItemState.Ok));
        else if (authenticated)
            items.Add(new($"Authenticated requests available for {authTargets} {(authTargets == 1 ? "target" : "targets")}", ApiReviewReadinessItemState.Ok));
        else
            items.Add(new($"Authenticated API context unavailable — {authTargets} {(authTargets == 1 ? "target" : "targets")} will be reported as authentication required", ApiReviewReadinessItemState.Warning));

        // Contract evidence the selected scope would have used, but does not have.
        var restContract = contracts?.Rows.FirstOrDefault(r => r.Label == "REST")?.State;
        var gqlContract = contracts?.Rows.FirstOrDefault(r => r.Label == "GraphQL")?.State;
        var limitations = new List<string>();
        if (authTargets > 0 && !authenticated)
            limitations.Add($"Authenticated requests cannot be sent to {authTargets} selected {(authTargets == 1 ? "target" : "targets")}");
        // Only the limiting facts, one short clause each; the domain cards and Review details carry the explanation.
        // Contract/schema evidence that is not available is partial contract COVERAGE, never a limitation of the read-only review.
        var partialContract = false;
        if (restContract == ApiReviewContractState.NotConfigured)
        {
            partialContract = true;
            items.Add(new("REST contract: Not available — runtime API review still runs; contract compatibility is not assessed", ApiReviewReadinessItemState.Missing));
        }
        if (gqlContract == ApiReviewContractState.IntrospectionUnavailable)
        {
            // The previous attempt, not this review: nothing has been retrieved or refused yet.
            partialContract = true;
            // Narrow on purpose: with a schema only unmatched operations become manual review; without one, schema-dependent
            // checks are simply not performed (observed operations are recorded as not matched, not as manual review).
            items.Add(new("GraphQL runtime schema unavailable on the previous attempt — introspection is attempted again; if it is still unavailable, schema-dependent checks are not assessed (not a defect), and with a schema only unmatched operations need manual review", ApiReviewReadinessItemState.Missing));
        }
        // Whether client/server compatibility CAN be assessed for the selected GraphQL targets (never a result pre-run).
        items.AddRange(ApiReviewGraphQlCompatibilityPresentation.Readiness(
            chosen.Where(t => t.ApiType == ApiReviewTargetType.GraphQl).ToList(), gqlContract == ApiReviewContractState.IntrospectionUnavailable, contracts?.Artifacts));
        // Listed, never counted: see the rule above.
        if (contracts is { BaselineCount: 0 } && chosen.Count > 0)
            items.Add(new("No previous baseline — this review records the first one, so there is nothing to compare yet", ApiReviewReadinessItemState.Missing));

        var authMissing = authTargets > 0 && !authenticated;
        return limitations.Count > 0
            ? new(ApiReviewReadinessLevel.Limited, "Ready for read-only review · authenticated access unavailable for some targets",
                $"{eligibility.Reason} {string.Join(". ", limitations)}.".Trim(), chosen.Count, items,
                authMissing ? ApiReviewRunEligibility.NoAuthContextAction : null,
                authMissing ? AuthenticationHref(context) : null)
            : new(ApiReviewReadinessLevel.Ready, partialContract ? "Ready for read-only review · partial contract coverage" : "Ready for read-only review",
                eligibility.Reason, chosen.Count, items, null, null);
    }

    /// <summary>The shared review decision for an evaluated API readiness: partial contract coverage or limited authenticated access is
    /// "Ready with limitations", never a blocker; loading is "Assessing", never Blocked.</summary>
    public static ReviewDecision Decision(ApiReviewReadinessModel readiness) => readiness.Level switch
    {
        ApiReviewReadinessLevel.Loading => ReviewDecision.Assessing,
        ApiReviewReadinessLevel.NeedsReview => ReviewDecision.NeedsReview,
        ApiReviewReadinessLevel.Blocked => ReviewDecision.Blocked,
        ApiReviewReadinessLevel.Limited => ReviewDecision.ReadyWithLimitations,
        _ => readiness.Items.Any(i => i.State != ApiReviewReadinessItemState.Ok && !i.Label.StartsWith("No previous baseline", StringComparison.Ordinal))
            ? ReviewDecision.ReadyWithLimitations : ReviewDecision.Ready,
    };

    /// <summary>"Available · Recent · 8 observed API operations · Endpoint Discovery" — evidence, never configuration.</summary>
    public static string RuntimeEvidenceLabel(RuntimeEvidence evidence) => evidence.Available
        ? $"Available · {ReviewDecisions.FreshnessLabel(evidence.Freshness)} · {evidence.ApiObservations} observed API operation{(evidence.ApiObservations == 1 ? "" : "s")} · {evidence.SourceLabel}"
        : "Not available · no API traffic observed for this target";

    // ── Targets ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public static IReadOnlyList<ApiReviewTargetCardModel> TargetCards(IReadOnlyList<ApiReviewTarget> targets, ApiReviewTargetType type, ApiReviewReport? lastReport = null) =>
        targets.Where(t => t.ApiType == type).Select(t => TargetCard(t, SchemaUnavailablePreviously(t, lastReport))).ToList();

    /// <summary>Full endpoint only when the normalized target is an absolute HTTP(S) URL without credentials or query/fragment data.</summary>
    public static string? SafeEndpointUrl(ApiReviewTarget target)
    {
        var url = target.Url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme is "http" or "https")
            && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
            ? url : null;
    }

    public static string SafeEndpointPath(ApiReviewTarget target) => target.BasePath.Split(['?', '#'], 2)[0];

    /// <summary>The latest review recorded this GraphQL target's introspection as rejected (a policy observation, not a failure).</summary>
    public static bool SchemaUnavailablePreviously(ApiReviewTarget target, ApiReviewReport? lastReport) =>
        target.ApiType == ApiReviewTargetType.GraphQl
        && lastReport?.Targets.FirstOrDefault(r => r.Target.TargetId == target.TargetId)?.Contract is { IntrospectionEnabled: false };

    public static ApiReviewTargetCardModel TargetCard(ApiReviewTarget target) => TargetCard(target, schemaUnavailablePreviously: false);

    public static ApiReviewTargetCardModel TargetCard(ApiReviewTarget target, bool schemaUnavailablePreviously)
    {
        var writes = target.Operations.Count(o => !o.IsSafe);
        return new(
            target,
            DisplayName(target),
            target.BasePath,
            SourceLabel(target.Source),
            target.AuthRequired ? "Authentication required" : "Public",
            ConfidenceLabel(target.Confidence),
            target.Operations.Count,
            writes,
            RestContractName(target) is not null,
            // Pre-run this is a plan, not a retrieval. "Runtime schema available" claimed a schema nobody had fetched yet;
            // whether introspection actually succeeded is reported after the run, by the contract rows. Rendered under a
            // "Schema" label, so the value does not repeat the word.
            target.ApiType != ApiReviewTargetType.GraphQl ? null
                : schemaUnavailablePreviously ? "Unavailable previously; retrieval will be attempted again"
                : "Retrieval will be attempted during review",
            target.Operations.Select(o => new ApiReviewOperationRowModel(
                o.OperationType != GraphQlOperationType.None ? o.OperationType.ToString() : o.Method,
                o.OperationType != GraphQlOperationType.None ? o.OperationName ?? "(anonymous)" : o.Path,
                o.AuthObserved ? "Authentication required" : "Public",
                o.ObservedCount > 0 ? $"{SourceLabel(o.Source)} · {o.ObservedCount}× observed" : SourceLabel(o.Source),
                o.IsSafe)).ToList(),
            target.ApiType == ApiReviewTargetType.GraphQl
                ? schemaUnavailablePreviously ? "Schema unavailable previously" : "Schema retrieval pending"
                : RestContractName(target) is not null ? "OpenAPI contract" : "No contract");
    }

    /// <summary>
    /// The REST contract a target is compared against, by name: a configured URL, a stored version ("key@vN") or the OpenAPI file of the Source
    /// Analysis snapshot the contract binding found ("path (from source)"); null when it has none.
    /// </summary>
    public static string? RestContractName(ApiReviewTarget target) =>
        !string.IsNullOrWhiteSpace(target.ContractSource) ? target.ContractSource
        : ApiReviewSourceContractRef.TryParse(target.ContractRef, out _, out var path) ? $"{path} (from source)"
        : string.IsNullOrWhiteSpace(target.ContractRef) ? null : target.ContractRef;

    /// <summary>Service name without the repeated "GraphQL · host/path" prefix the resolver uses as a unique name.</summary>
    public static string DisplayName(ApiReviewTarget target)
    {
        if (target.ApiType != ApiReviewTargetType.GraphQl) return target.ServiceName;
        var last = target.BasePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var configured = target.ServiceName.EndsWith("(configured)", StringComparison.Ordinal) ? " (configured)" : "";
        if (last.Length >= 2 && last[^1].Equals("graphql", StringComparison.OrdinalIgnoreCase))
            return $"{Capitalize(last[^2])} GraphQL{configured}";
        return $"GraphQL · {target.Host}{configured}";
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public static string SourceLabel(ApiReviewTargetSource source) => source switch
    {
        ApiReviewTargetSource.DiscoveredTraffic => "Discovered traffic",
        ApiReviewTargetSource.Configured => "Configured",
        ApiReviewTargetSource.Contract => "Contract",
        _ => source.ToString(),
    };

    public static string ConfidenceLabel(ObservedEndpointConfidence confidence) => confidence switch
    {
        ObservedEndpointConfidence.Verified => "Verified",
        ObservedEndpointConfidence.Candidate => "Candidate",
        _ => "Rejected",
    };

    // ── Contracts ─────────────────────────────────────────────────────────────────────────────────────────────────────

    public static ApiReviewContractPanelModel Contracts(IReadOnlyList<ApiReviewTarget> targets, IReadOnlyCollection<string> selected, ApiReviewHistory? history, ApiReviewReport? lastReport,
        IReadOnlyDictionary<string, GraphQlSchemaArtifact>? artifacts = null)
    {
        artifacts ??= new Dictionary<string, GraphQlSchemaArtifact>();
        var chosen = targets.Where(t => selected.Contains(t.TargetId)).ToList();
        var rest = chosen.Where(t => t.ApiType == ApiReviewTargetType.Rest).ToList();
        var gql = chosen.Where(t => t.ApiType == ApiReviewTargetType.GraphQl).ToList();
        var openApi = rest.Select(RestContractName).OfType<string>().Distinct().ToList();
        var configuredOnly = rest.All(t => t.ContractSource is not null || string.IsNullOrWhiteSpace(t.ContractRef));
        var rows = new List<ApiReviewContractRow>();

        if (rest.Count == 0) rows.Add(new("REST", ApiReviewContractState.NotApplicable, "No REST target selected."));
        else if (openApi.Count > 0 && configuredOnly) rows.Add(new("REST", ApiReviewContractState.Available, openApi.Count == 1 ? "OpenAPI contract configured; live responses are validated against it." : $"{openApi.Count} OpenAPI contracts configured; live responses are validated against them."));
        else if (openApi.Count > 0) rows.Add(new("REST", ApiReviewContractState.Available, openApi.Count == 1 ? $"OpenAPI contract {openApi[0]}; live responses are validated against it." : $"{openApi.Count} OpenAPI contracts; live responses are validated against them."));
        else rows.Add(new("REST", ApiReviewContractState.NotConfigured, "No OpenAPI contract configured. Live responses can still be reviewed structurally."));

        if (gql.Count == 0) rows.Add(new("GraphQL", ApiReviewContractState.NotApplicable, "No GraphQL target selected."));
        else if (gql.All(t => artifacts.ContainsKey(t.TargetId)))
            rows.Add(new("GraphQL", ApiReviewContractState.ArtifactFallback, gql.Count == 1
                ? $"Runtime introspection is attempted first; configured SDL {artifacts[gql[0].TargetId].FileName} is the fallback."
                : $"Runtime introspection is attempted first; each selected target has a configured SDL fallback."));
        else
        {
            var lastGql = lastReport?.Targets.Where(t => t.Target.ApiType == ApiReviewTargetType.GraphQl && selected.Contains(t.Target.TargetId) && t.Contract is not null).ToList() ?? [];
            if (lastGql.Count > 0 && lastGql.All(t => t.Contract!.IntrospectionEnabled == false))
                rows.Add(new("GraphQL", ApiReviewContractState.IntrospectionUnavailable, "Runtime introspection was unavailable previously; the review will attempt schema retrieval again."));
            else if (lastGql.Any(t => t.Contract!.Available))
                rows.Add(new("GraphQL", ApiReviewContractState.RuntimeSchema, "Schema available. Retrieved through runtime introspection in the latest review."));
            else
                rows.Add(new("GraphQL", ApiReviewContractState.RuntimeSchema, "Schema retrieval will be attempted during review."));
        }

        var baselines = history is null ? 0 : chosen.Count(t => history.Baselines.ContainsKey(t.TargetId));
        var runs = history?.Runs.Count ?? 0;
        var historyLabel = baselines switch { 0 => "No previous baseline", 1 => "1 previous baseline", _ => $"{baselines} previous baselines" };
        var latest = lastReport is null ? "Not compared yet"
            : lastReport.Findings.Any(f => f.Type == ApiReviewFindingType.Drift) ? "Drift detected in the latest review"
            : ApiReviewEvidencePresentation.Checks(lastReport).Any(c => c.Area == ApiReviewFindingType.Drift && c.Result == ApiReviewCheckResult.Pass) ? "No drift detected in the compared evidence"
            : runs >= 2 ? "Not compared yet (no drift checks recorded)"
            : "Not compared yet (the first review records the baseline)";

        var details = new List<string>
        {
            "REST: an OpenAPI contract (a published URL, a stored version chosen in Contract Testing, or the OpenAPI file from your source) enables contract validation of live responses (documented operations, response shapes). Without one the review records the observed JSON structure (paths and types, never values) and compares it with previous runs.",
            "GraphQL: schema retrieval is attempted by runtime introspection with a query-only request when the review runs. Disabled introspection is recorded as a policy observation, not as a failure; schema-dependent checks are then not performed. With a schema, observed operations that cannot be matched to it are marked for manual review.",
            "Contract history: structural baselines from previous runs (contract hash, root fields, response shapes) are sent with the next run to detect drift. Baselines contain no values.",
        };
        details.AddRange(openApi.Select(u => $"OpenAPI source: {u}"));
        details.AddRange(gql.Where(t => artifacts.ContainsKey(t.TargetId)).Select(t => artifacts[t.TargetId]).Select(a =>
            $"GraphQL schema artifact: {a.FileName} · sha256 {a.ShortHash} · updated {a.UpdatedAt.ToUniversalTime():yyyy-MM-dd HH:mm} UTC — used only when runtime introspection is unavailable."));
        return new(rows, baselines, historyLabel, latest, details, artifacts);
    }

    // ── Results ───────────────────────────────────────────────────────────────────────────────────────────────────────

    public static ApiReviewSummaryModel Summary(ApiReviewReport report)
    {
        var c = report.Coverage;
        // What was actually used, counted against the selected targets — not an echo of the pre-run requirement.
        var selectedTargets = report.Targets.Count;
        var accessUsed = c.AuthenticatedExecuted > 0 && c.PublicExecuted > 0 ? $"Mixed — {c.AuthenticatedExecuted} authenticated · {c.PublicExecuted} public of {selectedTargets} selected targets"
            : c.AuthenticatedExecuted > 0 ? $"Authenticated for {c.AuthenticatedExecuted} of {selectedTargets} selected target{(selectedTargets == 1 ? "" : "s")}"
            : c.PublicExecuted > 0 ? $"Public for {c.PublicExecuted} of {selectedTargets} selected target{(selectedTargets == 1 ? "" : "s")}"
            : "None executed";
        var accessDetail = string.Join(" · ", new[]
        {
            c.AuthenticatedPlanned > 0 ? $"{c.AuthenticatedExecuted} of {c.AuthenticatedPlanned} authentication-required {(c.AuthenticatedPlanned == 1 ? "target" : "targets")} reviewed with authenticated requests" : null,
            c.PublicPlanned > 0 ? $"{c.PublicExecuted} of {c.PublicPlanned} public {(c.PublicPlanned == 1 ? "target" : "targets")} reviewed" : null,
            c.TargetsBlocked > 0 ? $"{c.TargetsBlocked} not executed" : null,
        }.Where(s => s is not null));

        var restContract = report.Targets.Where(t => t.Target.ApiType == ApiReviewTargetType.Rest).Select(t => t.Contract).ToList();
        var gqlContract = report.Targets.Where(t => t.Target.ApiType == ApiReviewTargetType.GraphQl).Select(t => t.Contract).ToList();
        var coverage = new List<ApiReviewCoverageRowModel>
        {
            new("REST", $"{c.RestOperationsReviewed} / {c.RestOperationsTotal} operations reviewed", null),
            new("GraphQL", $"{c.GraphQlOperationsObserved} observed operation{(c.GraphQlOperationsObserved == 1 ? "" : "s")}", GraphQlMatchingSummary(report)),
            new("Contracts", ContractCoverageLabel(restContract, gqlContract), ApiReviewEvidencePresentation.ContractCheckCoverage(report)),
            new("Security", $"{c.SecurityChecks} passive, read-only checks executed", null),
            new("Access", accessUsed, accessDetail),
        };
        if (c.UnsafeOperationsNotExecuted > 0)
            coverage.Add(new("Write operations", $"{c.UnsafeOperationsNotExecuted} listed, none executed", "Write operations are never executed by the automated review."));

        return new(
            report.Environment.Name,
            report.Environment.EnvironmentType,
            report.GeneratedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            report.RestServices,
            report.GraphQlServices,
            accessUsed,
            accessDetail,
            c.RestOperationsReviewed + report.Targets.Where(t => t.Target.ApiType == ApiReviewTargetType.GraphQl).Sum(t => t.Operations.Count(o => o.Executed)),
            coverage,
            Enum.GetValues<ApiReviewSeverity>().Select(s => new ApiReviewSeverityCount(s, report.Findings.Count(f => f.Severity == s))).ToList(),
            c.TargetsBlocked);
    }

    private static string ContractCoverageLabel(IReadOnlyList<ApiReviewContractSummary?> rest, IReadOnlyList<ApiReviewContractSummary?> gql)
    {
        var parts = new List<string>();
        if (rest.Count > 0) parts.Add(rest.Any(x => x is { Available: true }) ? "REST contract available" : "No REST contract configured");
        if (gql.Count > 0)
            parts.Add(gql.Any(x => x is { Available: true }) ? "GraphQL runtime schema available"
                : gql.Any(x => x is { IntrospectionEnabled: false }) ? "GraphQL introspection unavailable" : "GraphQL schema not retrieved");
        return parts.Count == 0 ? "No contract evidence" : string.Join(" · ", parts);
    }

    /// <summary>Top source findings: severity first, then type, capped. The Overview shows <see cref="KeyIssues"/> instead.</summary>
    public static IReadOnlyList<ApiReviewFinding> KeyFindings(ApiReviewReport report, int max = 5) =>
        report.Findings.OrderBy(f => f.Severity).ThenBy(f => f.Type).ThenBy(f => f.Title).Take(max).ToList();

    /// <summary>Top logical issues for the Overview: severity first, then type, capped.</summary>
    public static IReadOnlyList<ApiReviewLogicalIssue> KeyIssues(ApiReviewReport report, int max = 5) => LogicalIssues(report).Take(max).ToList();

    /// <summary>
    /// Source findings grouped deterministically by typed rule + endpoint + severity. Host-level rules use the target origin
    /// as their endpoint, so the same rule on one host's REST and GraphQL responses is one issue; findings on different
    /// hosts, endpoints or operations never share a key. Source findings are untouched and stay listed individually.
    /// </summary>
    public static IReadOnlyList<ApiReviewLogicalIssue> LogicalIssues(ApiReviewReport report) =>
        report.Findings
            .GroupBy(LogicalIssueKey, StringComparer.Ordinal)
            .Select(g =>
            {
                var first = g.First();
                var affects = g.Select(f => ServiceNameOf(report, f.TargetId)).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                return new ApiReviewLogicalIssue(g.Key, first.Severity, first.Type, first.Title, first.Endpoint, affects, g.ToList());
            })
            .OrderBy(i => i.Severity).ThenBy(i => i.Type).ThenBy(i => i.Title, StringComparer.Ordinal).ThenBy(i => i.Endpoint, StringComparer.Ordinal)
            .ToList();

    /// <summary>The logical issue a source finding belongs to (typed rule + endpoint + severity) — see <see cref="LogicalIssues"/>.</summary>
    public static string LogicalIssueKey(ApiReviewFinding finding) => $"{RuleIdOf(finding)}|{finding.Endpoint}|{finding.Severity}";

    /// <summary>
    /// The result tab that owns a finding type. Each type has exactly one area, so area counts always add up to the Findings
    /// total; the REST and GraphQL tabs summarise by service instead.
    /// </summary>
    public static string FindingArea(ApiReviewFindingType type) => type switch
    {
        ApiReviewFindingType.Contract or ApiReviewFindingType.Documentation or ApiReviewFindingType.Drift => "Contracts",
        ApiReviewFindingType.Security or ApiReviewFindingType.AccessControl => "Security",
        ApiReviewFindingType.Errors => "Errors",
        ApiReviewFindingType.Performance => "Performance",
        ApiReviewFindingType.Rest => "REST",
        _ => "GraphQL",
    };

    /// <summary>Security tab summary: one compact line per subsection, counted from the report's own evidence.</summary>
    public static IReadOnlyList<(string Key, string Title, string Value)> SecuritySummary(ApiReviewReport report)
    {
        var enforcement = report.Targets.Where(t => t.AuthenticationEnforcement is { } e && e.Status != ApiAuthenticationEnforcementStatus.NotApplicable).Select(t => t.AuthenticationEnforcement!.Status).ToList();
        var cors = report.Targets.SelectMany(t => t.CorsProbes).ToList();
        var headers = report.Targets.SelectMany(t => t.SecurityHeaders).ToList();
        var docs = report.Targets.Where(t => t.DocumentationExposure is not null).GroupBy(t => t.DocumentationExposure!.Origin).Select(g => g.First().DocumentationExposure!).ToList();
        static string Counts<T>(IEnumerable<T> items, Func<T, string> label) =>
            string.Join(" · ", items.GroupBy(label).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}"));
        return
        [
            // Authentication ENFORCEMENT: an anonymous request was refused. Never authorization correctness (Task 10 §32).
            ("authentication", "Authentication enforcement", enforcement.Count == 0 ? "Not applicable — no service requires authentication"
                : $"Observed on {enforcement.Count(t => t == ApiAuthenticationEnforcementStatus.Verified)} of {enforcement.Count} service{(enforcement.Count == 1 ? "" : "s")} (anonymous request refused; not authorization correctness)"
                  + (enforcement.Count(t => t != ApiAuthenticationEnforcementStatus.Verified) is var other and > 0 ? $" · {Counts(enforcement.Where(t => t != ApiAuthenticationEnforcementStatus.Verified), ApiFuzzingPresentation.EnforcementLabel)}" : "")),
            ("cors", "CORS", cors.Count == 0 ? "No preflights recorded" : $"{report.Targets.Count(t => t.CorsProbes.Count > 0)} service{(report.Targets.Count(t => t.CorsProbes.Count > 0) == 1 ? "" : "s")} observed · " + Counts(cors, o => CorsLabel(o.Assessment))),
            ("headers", "Security headers", headers.Count == 0 ? "Not assessed" : headers.Count(h => h.Result == SecurityHeaderOutcome.Missing) is var missing and > 0
                ? $"{missing} expected header{(missing == 1 ? "" : "s")} missing" : "Expected headers present"),
            ("technology", "Technology disclosure", report.Findings.Where(f => RuleIdOf(f) == "sec-server-disclosure").ToList() is { Count: > 0 } disclosure
                ? $"{disclosure.Select(LogicalIssueKey).Distinct().Count()} observation issue (Info)" : "No disclosure observed"),
            ("documentation", "Documentation exposure", docs.Count == 0 ? "Not verified" : Counts(docs, d => d.Assessment switch
            {
                BirkNext.RuntimeSecurity.ApiDocumentationAssessment.AsExpected => "As expected",
                BirkNext.RuntimeSecurity.ApiDocumentationAssessment.NoExpectation => "No expectation configured",
                BirkNext.RuntimeSecurity.ApiDocumentationAssessment.UnexpectedExposure => "Unexpected exposure",
                BirkNext.RuntimeSecurity.ApiDocumentationAssessment.UnexpectedAbsence => "Unexpected absence",
                _ => "Not verified",
            })),
        ];
    }

    /// <summary>CORS in evidence terms: header configuration observed, never browser enforcement verified (Task 10 §34).</summary>
    public static string CorsLabel(BirkNext.RuntimeSecurity.CorsAssessment assessment) => assessment switch
    {
        BirkNext.RuntimeSecurity.CorsAssessment.AsExpected => "Expected",
        BirkNext.RuntimeSecurity.CorsAssessment.Observation => "Observed",
        BirkNext.RuntimeSecurity.CorsAssessment.NotVerified => "Not assessed",
        _ => "Issue detected",
    };

    /// <summary>The typed rule id. Reports recorded before <see cref="ApiReviewFinding.RuleId"/> existed carry it as the
    /// prefix of <see cref="ApiReviewFinding.Id"/> ("sec-no-hsts-12345"), whose numeric suffix is per observation.</summary>
    public static string RuleIdOf(ApiReviewFinding finding) =>
        finding.RuleId is { Length: > 0 } rule ? rule
        : System.Text.RegularExpressions.Regex.Replace(finding.Id, @"-\d+$", "");

    /// <summary>
    /// The checks of one result area across all services, each titled with what it was run against. Operation-level checks
    /// (per-operation drift, payload, latency) carry the operation, so two operations of one service are two identifiable
    /// rows rather than two copies of "Service: No drift since previous review". A check generated twice for the same
    /// subject with the same outcome is one row.
    /// </summary>
    public static IReadOnlyList<ApiReviewCheck> DomainChecks(ApiReviewReport report, IReadOnlyCollection<ApiReviewFindingType> areas) =>
        report.Targets.SelectMany(t =>
                t.Checks.Where(c => areas.Contains(c.Area)).Select(c => c with { Title = $"{DisplayName(t.Target)}: {c.Title}" })
                    .Concat(t.Operations.SelectMany(o => ApiReviewEvidencePresentation.OperationChecks(o)
                        .Where(c => areas.Contains(c.Area))
                        .Select(c => c with { Title = $"{DisplayName(t.Target)} · {o.Display}: {c.Title}" }))))
            .DistinctBy(c => (c.CheckId, c.Title, c.Result, c.Detail, string.Join("\u001f", c.Evidence)))
            .ToList();

    /// <summary>GraphQL counts for one service, from one canonical source each (see <see cref="ApiReviewGraphQlCounts"/>).</summary>
    public static ApiReviewGraphQlCounts GraphQlCounts(ApiReviewTargetResult result)
    {
        // Same rule as the engine's coverage count: the target's observed business operations (one per document variant).
        var observed = result.Target.Operations.Count(o => o.OperationType != GraphQlOperationType.None);
        var executed = result.Operations.Count(o => o.Executed);
        var compatibility = result.GraphQlCompatibility;
        if (compatibility is null)
            return new(observed, executed, false, 0, 0, observed, observed == 0 ? "No observed operations"
                : $"{observed} observed operation{(observed == 1 ? "" : "s")} · compatibility not assessed");
        return new(Math.Max(observed, compatibility.Observed), executed, compatibility.Assessed > 0, compatibility.Compatible, compatibility.Incompatible,
            compatibility.NotAssessed, ApiReviewGraphQlCompatibilityPresentation.Summary(compatibility));
    }

    /// <summary>The Overview's compatibility line across GraphQL services. Never "0 compatible" when nothing could be assessed.</summary>
    public static string? GraphQlMatchingSummary(ApiReviewReport report) => ApiReviewGraphQlCompatibilityPresentation.OverviewSummary(report);

    public static string ServiceNameOf(ApiReviewReport report, string targetId) =>
        report.Targets.FirstOrDefault(t => t.Target.TargetId == targetId) is { } t ? DisplayName(t.Target) : "";

    // ── Review scope ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Counted from the selected targets themselves, so the summary cannot drift from the list it summarises.</summary>
    public static ApiReviewScopeSummary Scope(IReadOnlyList<ApiReviewTarget> targets, IReadOnlyCollection<string> selected)
    {
        var chosen = targets.Where(t => selected.Contains(t.TargetId)).ToList();
        return new ApiReviewScopeSummary(
            Selected: chosen.Count,
            Rest: chosen.Count(t => t.ApiType == ApiReviewTargetType.Rest),
            GraphQl: chosen.Count(t => t.ApiType == ApiReviewTargetType.GraphQl),
            AuthRequired: chosen.Count(t => t.AuthRequired),
            Operations: chosen.Sum(t => TargetCard(t).OperationCount));
    }

    // ── What will be reviewed ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The review domains, in review-scope words. Two rules this exists to keep:
    ///
    /// <list type="bullet">
    /// <item>A missing contract limits the CONTRACTS domain. REST is still reviewed structurally against live responses,
    /// so "No contract configured" never removes REST from the review.</item>
    /// <item>Refused introspection limits GraphQL's contract evidence. Observed operations are still reviewed, so it never
    /// removes GraphQL from the review either.</item>
    /// </list>
    ///
    /// Access state ("Unavailable", "Not connected") is never a domain state; it appears at most as a limitation.
    /// </summary>
    public static IReadOnlyList<ApiReviewDomainCard> Domains(
        ApiReviewScopeSummary scope,
        ApiReviewContractPanelModel contracts,
        ApiReviewAccessAvailability availability)
    {
        // Each card says its own limitation once, briefly. The scope counts live in Review scope, the contract and schema
        // explanation lives in Contracts (and in Review details), so REST and GraphQL do not repeat either.
        var nothingSelected = scope.Selected == 0;
        var authLimited = scope.AuthRequired > 0 && availability != ApiReviewAccessAvailability.Available;
        var authLimitation = authLimited
            ? "Authenticated checks cannot run until authenticated API access is available."
            : null;

        ApiReviewDomainState Scoped(bool present, bool limited) =>
            nothingSelected || !present ? ApiReviewDomainState.NotIncluded
            : limited ? ApiReviewDomainState.Limited
            : ApiReviewDomainState.Included;

        var restContract = contracts.Rows.FirstOrDefault(r => r.Label == "REST")?.State;
        var gqlContract = contracts.Rows.FirstOrDefault(r => r.Label == "GraphQL")?.State;
        var restLimited = restContract == ApiReviewContractState.NotConfigured;
        var gqlLimited = gqlContract == ApiReviewContractState.IntrospectionUnavailable;
        var contractLimits = restLimited || gqlLimited
            ? new[]
            {
                restLimited ? "REST: No OpenAPI contract." : null,
                // Why it was unavailable (introspection policy) is Contracts details' fact, not the card's.
                gqlLimited ? "GraphQL: Runtime schema retrieval will be retried during the review."
                    : gqlContract == ApiReviewContractState.RuntimeSchema ? "GraphQL: Runtime schema retrieval will be attempted during the review."
                    : gqlContract == ApiReviewContractState.ArtifactFallback ? "GraphQL: Runtime schema retrieval will be attempted; configured SDL is the fallback." : null,
            }.Where(l => l is not null).ToList()
            : [];

        return
        [
            new("security", "Security", "Passive, read-only response and header review.",
                Scoped(true, authLimited), authLimitation),

            new("contracts", "Contracts", "Published contracts and schemas compared with previous baselines.",
                nothingSelected ? ApiReviewDomainState.NotIncluded
                    : contractLimits.Count > 0 ? ApiReviewDomainState.Limited
                    : ApiReviewDomainState.Included,
                contractLimits.Count > 0 ? string.Join(" ", contractLimits) : null),

            new("errors", "Error handling", "Safe, read-only error behaviour is reviewed.",
                Scoped(true, false),
                nothingSelected ? null : "Write and destructive operations are never executed."),

            // Where the timing is measured (gateway → API) is in Read-only review details.
            new("performance", "Performance", "Measures response timing of the review's own read-only API requests.",
                Scoped(true, false), null),

            new("rest", "REST", "Routes, status handling and response structure.",
                Scoped(scope.Rest > 0, restLimited),
                scope.Rest > 0 && restLimited
                    ? "Structural review available. Published contract comparison unavailable."
                    : null),

            new("graphql", "GraphQL", "Observed operations, schema evidence and error behaviour.",
                Scoped(scope.GraphQl > 0, gqlLimited),
                scope.GraphQl > 0 && gqlLimited
                    ? "Observed operations can be reviewed. Schema-dependent checks remain limited until runtime schema retrieval succeeds."
                    : scope.GraphQl > 0 && gqlContract == ApiReviewContractState.ArtifactFallback
                        ? "Runtime schema retrieval will be attempted. Configured SDL available as fallback for compatibility."
                        : null),
        ];
    }

    // ── Result ────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// How the completed review ended, derived only from what the report records. Execution outranks quality: a review
    /// where nothing could be reached says so rather than reporting an encouraging absence of findings.
    /// </summary>
    public static ApiReviewResultView Result(ApiReviewReport report)
    {
        var summary = Summary(report);
        var statuses = report.Targets.Select(ApiReviewStatusLabels.Of).ToList();
        var assessed = statuses.Count(s => s is ApiReviewTargetPresentationStatus.Assessed or ApiReviewTargetPresentationStatus.PartiallyAssessed);
        var blocked = statuses.Count - assessed;

        // Execution state describes execution only. Whether a person still has work to do is a separate fact, carried
        // beside it — folding it in here said "Completed — manual review required", which reads as though the automated
        // review had not finished. It always finishes; some things are simply not automatable.
        // Every target blocked by the engine before execution (it sent nothing) is a blocked run, not a failed one; a run that tried and got
        // nothing back (not tested, unreachable) stays FailedToRun.
        var blockedBeforeExecution = report.Targets.Count > 0 && report.Targets.All(t => t.Status == ApiReviewTargetStatus.Blocked);
        var state =
            report.Targets.Count == 0 ? ApiReviewResultState.FailedToRun
            : assessed == 0 ? blockedBeforeExecution ? ApiReviewResultState.BlockedBeforeExecution : ApiReviewResultState.FailedToRun
            : blocked > 0 ? ApiReviewResultState.PartialCoverage
            : statuses.Any(s => s == ApiReviewTargetPresentationStatus.PartiallyAssessed) ? ApiReviewResultState.CompletedWithLimitations
            : ApiReviewResultState.Completed;

        var findings = report.Findings.Count;
        var issues = LogicalIssues(report).Count;
        var services = $"{assessed} of {report.Targets.Count} selected service{(report.Targets.Count == 1 ? "" : "s")}";
        // Two layers, two words: logical issues are what a reader acts on; source findings are the raw observations.
        var found = findings == 0 ? "No source findings"
            : $"{issues} logical issue{(issues == 1 ? "" : "s")} from {findings} source finding{(findings == 1 ? "" : "s")}";
        var text = state switch
        {
            ApiReviewResultState.FailedToRun =>
                "No selected API target could be reviewed, so nothing can be concluded about them.",
            ApiReviewResultState.BlockedBeforeExecution =>
                $"Nothing was executed: every selected target was blocked before any request ({string.Join(", ", statuses.GroupBy(ApiReviewStatusLabels.Label).Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}"))}). This is not an API failure, and nothing can be concluded about the API.",
            ApiReviewResultState.PartialCoverage =>
                $"{found} across {services}. {blocked} could not be reached and {(blocked == 1 ? "is" : "are")} reported as such, never as a pass.",
            ApiReviewResultState.CompletedWithLimitations =>
                $"{found} across {services}; some were reviewed under reduced access.",
            _ => $"{found} across {services}.",
        };

        return new ApiReviewResultView(state, text, findings, report.ManualReviewItems.Count, assessed, blocked, summary, issues);
    }
}
