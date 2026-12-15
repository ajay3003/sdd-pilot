using BirkNext.GatewayReview;
using BirkNext.LocalHttpsProxy;
using BirkNext.Readiness;
using BirkNext.TestPlanning;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14: Gateway Review's page logic, kept out of the razor file so it is unit-tested: readiness facts (the shared engine decides the
/// state; never greener than the details), why Run is disabled, the gateway address of a Target Environment, outcome colours, a check's calls
/// as CallInspector calls, the «Frontend uses only the gateway» reading of the latest Frontend Quality Review capture, and testplan helpers.
/// </summary>
public static class GatewayReviewPresentation
{
    public const string Route = "/gateway-review";
    public const string RoutesView = "routes", ChecksView = "checks", TestplansView = "testplans";
    public const string FeatureVisibilityHref = "/admin/system-settings?section=feature-visibility";
    public const string FqrHref = "/frontend-quality-review";
    public const int PageSize = 10;

    public static IReadOnlyList<Tabs.TabItem> Views(int routes, int checks) =>
    [
        new(RoutesView, "Routes", IconName.Branching, Count: routes > 0 ? routes : null, Href: Route, Tip: "Each route of the chosen environment, read from the source (no calls)."),
        new(ChecksView, "Checks", IconName.ShieldCheckmark, Count: checks > 0 ? checks : null, Href: $"{Route}?view={ChecksView}", Tip: "The results of the latest safe checks in the test environment."),
        new(TestplansView, "Testplans", IconName.ClipboardCheckmark, Href: $"{Route}?view={TestplansView}", Tip: "Testplan cases that name the checks, and «Record in testplans»."),
    ];

    public static string View(string? value) => value is ChecksView or TestplansView ? value : RoutesView;

    // ── Readiness ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The readiness of the page: the source (a reviewed gateway), the findings, and whether checks can run in the chosen environment.</summary>
    public static ReadinessReport Readiness(bool loaded, GatewayReviewSources sources, GatewayReviewResult? review, string? error, FrontendAnalysisProfile? profile,
        GatewayCheckRun? latest, DateTimeOffset? checkedAt)
    {
        if (!loaded) return ReadinessReport.Checking("Reading the gateway from the stored source snapshot (no calls).");
        var facts = new List<ReadinessFact>();
        var analyse = new ReadinessFix("Open Source Analysis", ToolReadinessPresentation.SourceAnalysisHref);
        if (!sources.SourceAnalysisEnabled)
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "Source Analysis is turned off", fix: new("Open System Settings", FeatureVisibilityHref)));
        else if (error is { Length: > 0 }) facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, error));
        else if (review is null || sources.Snapshots.Count == 0)
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "No imported source", "import the project that holds the gateway", new("Open Prosjektkilder", "/project-import")));
        else switch (review.State)
        {
            case GatewayReviewStates.NoSource:
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Freshness, "The source was analysed before Gateway Review", review.StateReason, analyse));
                break;
            case GatewayReviewStates.NoGateway:
                facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "No gateway in this source", review.StateReason, analyse));
                break;
            case GatewayReviewStates.NotReviewed:
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, "Gateway detected, not reviewed", review.StateReason));
                break;
            default:
                // 2026-12-15 (the user's mapping): findings are limits of the result, never blockers of the checks; the summary under the
                // action (ReviewFindings.Summarize) says «Not ready» for a High finding such as G-WAF.
                var attention = review.Findings.Count(f => f.Severity == GatewayFindingSeverity.Attention);
                if (attention > 0)
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Configuration, $"{Plural(attention, "finding")} need attention in the routes", "see the findings"));
                if (review.Firewall is { Findings.Count: > 0 } firewall)
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Configuration, $"{Plural(firewall.Findings.Count, "public route")} without its own firewall rules", "see the findings"));
                if (review.HiddenEnvironments > 0)
                    facts.Add(ReadinessFact.Info(ReadinessAreas.Scope, $"{Plural(review.HiddenEnvironments, "environment")} hidden", "production and unknown environments are never shown"));
                if (RunBlockedReason(profile, review) is { } why)
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Target, "Live checks cannot run", why, new("Open Target Environments", ToolReadinessPresentation.TargetEnvironmentsHref)));
                if (latest is { } run && run.Count(GatewayCheckOutcome.Failed) > 0)
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Evidence, $"The latest check in {run.EnvironmentName} has {Plural(run.Count(GatewayCheckOutcome.Failed), "failed check")}", "see Checks"));
                break;
        }
        var ready = review is { Gateway: not null } ? $"Ready: {Plural(review.Routes.Select(r => r.RouteId).Distinct().Count(), "route")} read from {review.ArchiveName}." : "Ready.";
        return ReadinessReport.Evaluate(facts, new(Ready: ready), checkedAt);
    }

    public static string? Latest(GatewayReviewResult? review) => review?.AnalyzedAt is { } at
        ? $"Source analysis {at.ToLocalTime():dd.MM.yyyy HH:mm} · {review.ArchiveName} (read on every open; nothing is called)" : null;

    // ── Run ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The address the checks call: the environment's expected API gateway, else its REST base address (scheme + host + port).</summary>
    public static string? BaseUrl(FrontendAnalysisProfile? profile)
    {
        if (profile is null) return null;
        if (profile.ExpectedApiGateway is { Length: > 0 } gateway)
        {
            var text = gateway.Contains("://", StringComparison.Ordinal) ? gateway : "https://" + gateway.Trim('/');
            if (Uri.TryCreate(text, UriKind.Absolute, out var g)) return g.GetLeftPart(UriPartial.Authority);
        }
        return Uri.TryCreate(profile.RestBaseUrl, UriKind.Absolute, out var rest) ? rest.GetLeftPart(UriPartial.Authority) : null;
    }

    /// <summary>Why «Run checks» is disabled, or null when it can run. The backend refuses the same cases on its own.</summary>
    public static string? RunBlockedReason(FrontendAnalysisProfile? profile, GatewayReviewResult? review)
    {
        if (review is not { State: GatewayReviewStates.Reviewed }) return "No reviewed gateway in the source: import the project with its gateway first.";
        if (profile is null) return GatewayRunSafety.NoEnvironment;
        var baseUrl = BaseUrl(profile);
        if (baseUrl is null) return $"{profile.Name} has no API gateway address: set «Expected API gateway» (or the REST base address) in Target Environments.";
        return GatewayRunSafety.Refusal(profile.Id, profile.Name, profile.EnvironmentType.ToString(), baseUrl);
    }

    public static GatewayCheckRunRequest Request(FrontendAnalysisProfile profile, GatewayReviewResult review, string? routeEnvironment, int? p95, int? samples) =>
        new(profile.Id, profile.Name, profile.EnvironmentType.ToString(), BaseUrl(profile) ?? "", review.SnapshotId, routeEnvironment, p95, samples, null, null, profile.TargetUrl);

    // ── Outcomes ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static CheckState State(GatewayCheckOutcome outcome) => outcome switch
    {
        GatewayCheckOutcome.Passed => CheckState.Passed,
        GatewayCheckOutcome.Failed => CheckState.Failed,
        GatewayCheckOutcome.Warning => CheckState.Warning,
        _ => CheckState.NotRun,
    };

    public static string Text(GatewayCheckOutcome outcome) => outcome switch
    {
        GatewayCheckOutcome.Passed => "Passed",
        GatewayCheckOutcome.Failed => "Failed",
        GatewayCheckOutcome.Warning => "Warning",
        _ => "Not run",
    };

    public static string Tip(GatewayCheckOutcome outcome) => outcome switch
    {
        GatewayCheckOutcome.Passed => "The gateway answered as expected.",
        GatewayCheckOutcome.Failed => "The gateway answered differently from what its configuration promises.",
        GatewayCheckOutcome.Warning => "Worth a look; not a failure.",
        _ => "Not sent: the reason is in the row.",
    };

    public static CheckState State(GatewayFindingSeverity severity) => severity == GatewayFindingSeverity.Attention ? CheckState.Warning : CheckState.Info;

    public static string KindText(GatewayCheckKind kind) => kind switch
    {
        GatewayCheckKind.Anonymous => "Anonymous call is refused",
        GatewayCheckKind.SignedIn => "Signed-in call reaches the service",
        GatewayCheckKind.AccessControl => "Access control",
        GatewayCheckKind.UnknownPath => "Unknown path gives 404",
        GatewayCheckKind.Correlation => "Correlation id",
        GatewayCheckKind.SecurityHeaders => "Security headers",
        GatewayCheckKind.Latency => "Latency p50 / p95",
        _ => "Robustness (backend down)",
    };

    public static string ChangeText(GatewayChangeKind kind) => kind switch
    {
        GatewayChangeKind.Added => "Added",
        GatewayChangeKind.Removed => "Removed",
        GatewayChangeKind.PolicyChanged => "Sign-in policy changed",
        GatewayChangeKind.DestinationChanged => "Destination changed",
        _ => "Path changed",
    };

    /// <summary>One line for the route's sign-in: the policy, «anonymous», or the fallback that applies when none is set.</summary>
    public static string PolicyText(GatewayRoute route, GatewayCodeFacts code) => route.AuthorizationPolicy switch
    {
        { Length: > 0 } p when route.ExplicitlyAnonymous => $"{p} (no sign-in)",
        { Length: > 0 } p => p,
        _ when code.FallbackRequiresSignIn => "None set (the fallback requires sign-in)",
        _ => "None set",
    };

    public static string DestinationsText(GatewayRoute route) => route.Destinations.Count == 0 ? "—" : string.Join(", ", route.Destinations.Select(d => d.Address));

    public static string TransformsText(GatewayRoute route) => route.Transforms.Count == 0 ? "None" : string.Join("; ", route.Transforms.Select(t => t.Text));

    public static string HealthText(GatewayRoute route) => route.Health switch
    {
        null => "None",
        { Active: true } h => $"Active{(h.Path is { } p ? $" {p}" : "")}{(h.Interval is { } i ? $" every {i}" : "")}{(h.Passive ? " + passive" : "")}",
        { Passive: true } => "Passive only",
        _ => "None",
    };

    public static string LatencyText(GatewayCheckResult result) => result.P50 is { } p50 && result.P95 is { } p95 ? $"p50 {p50:0} ms · p95 {p95:0} ms" : "";

    public static string MatchText(GatewayRoute r) => $"{r.Path ?? "—"} · {r.MethodsText}{(r.Hosts.Count > 0 ? " · " + string.Join(", ", r.Hosts) : "")}";

    public static string ServiceText(GatewayRoute r) => $"{r.ApiAreaName}{(r.Service is { } s ? $" ({s})" : "")}";

    public static string SizeText(GatewayRoute r) => r.MaxRequestBodySize is { } size ? $"{size:N0} bytes" : "Default";

    /// <summary>The evidence of a route whose fact starts with <paramref name="fact"/> (case-insensitive), e.g. «Match.Path», «AuthorizationPolicy».</summary>
    public static GatewayEvidence? EvidenceOf(GatewayRoute r, string fact) =>
        r.Evidence.FirstOrDefault(e => e.Fact.StartsWith(fact, StringComparison.OrdinalIgnoreCase)) ?? r.Evidence.FirstOrDefault(e => e.Fact.Contains(fact, StringComparison.OrdinalIgnoreCase));

    /// <summary>The gateway code facts as (label, value, tooltip) rows.</summary>
    public static IReadOnlyList<(string Label, string Value, string? Tip)> CodeFacts(GatewayCodeFacts code) =>
    [
        ("Sign-in for every route", code.FallbackRequiresSignIn ? "Yes (fallback policy / RequireAuthorization)" : "Not found", "A route with no policy still needs sign-in when the gateway requires it for all routes."),
        ("Policies", List(code.Policies), "The authorization policies the gateway defines."),
        ("Correlation id", CorrelationText(code), "The header that ties a call to the logs of every service it passes."),
        ("Default timeout", code.DefaultTimeout ?? "None", "The timeout for routes without their own."),
        ("Security headers", code.SecurityHeaders.Count == 0 ? "None set in code" : string.Join(", ", code.SecurityHeaders), "Response headers the gateway adds."),
        ("Rate limiters", List(code.RateLimiterPolicies), null),
        ("Packages", List(code.Packages), "Packages and projects the gateway uses: a change to one of them is a reason to run the smoke test."),
    ];

    public static string CorrelationText(GatewayCodeFacts code)
    {
        if (code.CorrelationHeader is not { } header) return "Not found";
        var parts = new List<string> { header };
        if (code.CorrelationForwarded) parts.Add("forwarded");
        if (code.CorrelationReturned) parts.Add("returned");
        if (code.CorrelationReplacesCaller) parts.Add("replaced by the gateway's own id");
        return string.Join(" · ", parts);
    }

    private static string List(IReadOnlyList<string> items) => items.Count == 0 ? "—" : string.Join(", ", items);

    public static string RunHeadline(GatewayCheckRun run) => $"Checked {run.EnvironmentName} · {run.At.ToLocalTime():dd.MM.yyyy HH:mm}";
    public static string RunNote(GatewayCheckRun run) => $"Routes from {run.RouteEnvironment} · {run.BaseUrl}";

    /// <summary>The run's overall state: never greener than its rows.</summary>
    public static CheckState RunState(GatewayCheckRun run) =>
        run.Count(GatewayCheckOutcome.Failed) > 0 ? CheckState.Failed : run.Count(GatewayCheckOutcome.Warning) > 0 ? CheckState.Warning
        : run.Count(GatewayCheckOutcome.Passed) > 0 ? CheckState.Passed : CheckState.NotRun;

    public static IReadOnlyList<StatusCount> RunCounts(GatewayCheckRun run) =>
    [
        new($"{run.Count(GatewayCheckOutcome.Passed)} passed", CheckState.Passed, "Answered as expected", "gw-count-passed"),
        new($"{run.Count(GatewayCheckOutcome.Failed)} failed", CheckState.Failed, "Answered differently from the configuration", "gw-count-failed"),
        new($"{run.Count(GatewayCheckOutcome.Warning)} warnings", CheckState.Warning, "Worth a look", "gw-count-warning"),
        new($"{run.Count(GatewayCheckOutcome.NotRun)} not run", CheckState.NotRun, "Not sent; the reason is in the row", "gw-count-notrun"),
    ];

    // ── Calls › CallInspector ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One call of a check as a CallInspector call. Sign-in header values were never kept (the backend wrote what was applied).</summary>
    public static ObservedCall Call(GatewayCallEvidence call, string id, DateTimeOffset at)
    {
        var uri = Uri.TryCreate(call.Url, UriKind.Absolute, out var u) ? u : null;
        var json = call.ResponseHeaders.TryGetValue("Content-Type", out var type) && type.Contains("json", StringComparison.OrdinalIgnoreCase);
        return new ObservedCall
        {
            Id = id, ObservedAt = at, ValuesShown = true, Provenance = RequestProvenance.Unknown,
            Method = call.Method, Host = uri?.Host ?? "", Port = uri?.Port ?? 443, Path = uri?.AbsolutePath ?? call.Url, Url = call.Url,
            RequestHeaders = [.. call.RequestHeaders.Select(h => new ObservedField(h.Key, h.Value, h.Value.StartsWith("(", StringComparison.Ordinal)))],
            BearerSent = call.RequestHeaders.ContainsKey("Authorization"),
            StatusCode = call.Status ?? 0, ReasonPhrase = call.Error,
            ResponseHeaders = [.. call.ResponseHeaders.Select(h => new ObservedField(h.Key, h.Value))],
            ResponseBody = call.ResponseBody is { Length: > 0 } body ? new ObservedBody { Kind = json ? ObservedBodyKind.Json : ObservedBodyKind.Text, Text = body, ValuesShown = true, MediaType = type } : null,
            Timing = new ObservedCallTiming { TotalMs = call.DurationMs },
        };
    }

    // ── Frontend uses only the gateway ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>«Frontend uses only the gateway», from the latest Frontend Quality Review capture of the environment (this browser keeps it).</summary>
    public static GatewayFrontendReport FrontendHosts(FrontendQualityReviewHistoryEntry? latest, FrontendAnalysisProfile? profile)
    {
        var gatewayHost = Uri.TryCreate(BaseUrl(profile), UriKind.Absolute, out var g) ? g.Host : null;
        var frontendHost = Uri.TryCreate(profile?.TargetUrl, UriKind.Absolute, out var f) ? f.Host : null;
        if (latest?.Report.PerformanceQualityReport is not { } performance)
            return GatewayFrontendHosts.Analyze(null, gatewayHost, frontendHost, [], null);
        var calls = performance.Pages.SelectMany(p => p.Api.Operations).Where(o => o.Host.Length > 0)
            .SelectMany(o => Enumerable.Repeat($"https://{o.Host}{(o.Path.StartsWith('/') ? o.Path : "/" + o.Path)}", Math.Max(1, o.Count)));
        var backend = new[] { profile?.RestBaseUrl, profile?.GraphQlEndpoint }.Select(u => Uri.TryCreate(u, UriKind.Absolute, out var b) ? b.Host : null);
        return GatewayFrontendHosts.Analyze(calls, gatewayHost, frontendHost, backend, latest.CompletedAt);
    }

    public static CheckState State(GatewayFrontendVerdict verdict) => verdict switch
    {
        GatewayFrontendVerdict.Passed => CheckState.Passed,
        GatewayFrontendVerdict.Attention => CheckState.Warning,
        _ => CheckState.NotRun,
    };

    public static string Text(GatewayFrontendVerdict verdict) => verdict switch
    {
        GatewayFrontendVerdict.Passed => "Only the gateway",
        GatewayFrontendVerdict.Attention => "Other hosts too",
        _ => "Not checked",
    };

    public static string RoleText(GatewayHostRole role) => role switch
    {
        GatewayHostRole.Gateway => "Gateway",
        GatewayHostRole.Frontend => "Frontend",
        GatewayHostRole.Backend => "Backend called directly",
        _ => "Other host",
    };

    // ── Testplans ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static string PlanHref(GatewayCheckedPlanView plan, string? caseId = null) =>
        $"{(plan.Kind is "Technical" or "Both" ? TechnicalTestingPresentation.PlanRoute : ManualTestingPresentation.PlanRoute)}?draft={plan.PlanId}"
        + (caseId is null ? "" : $"&case={Uri.EscapeDataString(caseId)}");

    public static string RecordedText(GatewayCheckedCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "Passed",
        ScenarioExecutionStatus.Failed => "Failed",
        ScenarioExecutionStatus.Blocked => "Blocked",
        null => "Not recorded yet",
        _ => c.Recorded.Status.ToString(),
    };

    public static UiColor RecordedColor(GatewayCheckedCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => UiColor.Success,
        ScenarioExecutionStatus.Failed => UiColor.Danger,
        ScenarioExecutionStatus.Blocked => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    public static string RecordedTip(GatewayCheckedCaseView c) => c.Recorded is { } r
        ? $"Recorded {r.At.ToLocalTime():dd.MM.yyyy HH:mm} by {r.By}{(r.Environment is { Length: > 0 } e ? $" ({e})" : "")}"
        : "The testplan holds no result for this case in its current round.";

    public static string NowText(ReviewCaseVerdictKind kind) => kind switch
    {
        ReviewCaseVerdictKind.Passed => "Passes",
        ReviewCaseVerdictKind.Failed => "Fails",
        ReviewCaseVerdictKind.PartlyChecked => "Partly checked",
        _ => "Not checked",
    };

    public static string NowTip(ReviewCaseVerdictKind kind) => kind switch
    {
        ReviewCaseVerdictKind.Passed => "Every check the case names passed in the shown run.",
        ReviewCaseVerdictKind.Failed => "A check the case names failed in the shown run.",
        ReviewCaseVerdictKind.PartlyChecked => "Some named checks ran, others were not sent (for example no sign-in or no threshold).",
        _ => "The shown run has no result for the named checks; run the checks first.",
    };

    public static UiColor NowColor(ReviewCaseVerdictKind kind) => kind switch
    {
        ReviewCaseVerdictKind.Passed => UiColor.Success,
        ReviewCaseVerdictKind.Failed => UiColor.Danger,
        ReviewCaseVerdictKind.PartlyChecked => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    public static string RecordSummary(IReadOnlyList<ReviewCaseWrite> writes)
    {
        if (writes.Count == 0) return "No active testplan has a case that names a Gateway Review check.";
        var recorded = writes.Where(w => w.Recorded).ToList();
        var already = writes.Count(w => !w.Recorded && w.Note.StartsWith("Already recorded", StringComparison.Ordinal));
        var open = writes.Count(w => !w.Recorded && w.Verdict is ReviewCaseVerdictKind.PartlyChecked or ReviewCaseVerdictKind.NotChecked);
        var parts = new List<string>();
        if (recorded.Count > 0)
            parts.Add($"Recorded {Plural(recorded.Count, "result")}: {recorded.Count(w => w.Verdict == ReviewCaseVerdictKind.Passed)} passed, {recorded.Count(w => w.Verdict == ReviewCaseVerdictKind.Failed)} failed");
        if (already > 0) parts.Add($"{already} already recorded from this run");
        if (open > 0) parts.Add($"{open} not recorded (partly checked or not checked)");
        return parts.Count == 0 ? "Nothing to record." : string.Join("; ", parts) + ".";
    }

    public static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
}
