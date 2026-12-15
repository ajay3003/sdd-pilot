using BirkNext.Readiness;
using BirkNext.Resilience;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14 (Resilience overview): the page's words and kit mappings. The terms are explained in one plain line each (tooltips); the states map
/// onto the kit (CheckState, StageState); readiness comes from the shared engine through <see cref="ResilienceOverviewBuilder.Readiness"/>.
/// </summary>
public static class ResiliencePresentation
{
    public const string Route = NavigationCatalog.ResilienceRoute;
    public const string GuideHref = "/user-guide#robusthet";
    public const string FeatureVisibilityHref = "admin/system-settings?section=feature-visibility";
    public const string TechnicalPlansHref = "technical-testing/plans";

    public const string Lead = "What happens when a service is slow or down? Retries, timeouts, circuit breakers and fallbacks per service, from the HTTP calls between services, the gateway and messaging — read from the imported source.";
    public const string HiddenTitle = "Resilience is turned off";
    public const string HiddenMessage = "Resilience is switched off in System Settings › Feature Visibility, so this page shows nothing. Switch it on there to use it.";

    // ── Plain words for the terms (tooltips) ───────────────────────────────────────────────────────────────────────────
    public const string TimeoutTip = "How long the caller waits before it gives up: per try, for the whole call (all tries), or HttpClient.Timeout (the whole call, retries included).";
    public const string RetriesTip = "How many more times the caller tries after a failed try. Backoff is the wait between tries; with exponential backoff it doubles each time.";
    public const string BackoffTip = "Backoff: the wait between two tries. Exponential backoff doubles it each time; jitter adds a little randomness so callers do not retry all at once.";
    public const string CircuitBreakerTip = "A circuit breaker stops calling a service that keeps failing, so it can recover; after a pause it lets one call through to test it.";
    public const string HedgingTip = "Hedging: when the first try is slow, send an extra try in parallel and use whichever answers first.";
    public const string FallbackTip = "Fallback: what the caller does instead when the call fails. Dead-letter: the queue a message goes to when it keeps failing, so a person can look at it.";
    public const string LayerTip = "Where the setting lives: Gateway (the Proxy in front of the services), HTTP (a service's HttpClient) or Messaging (message handling).";
    public const string EvidenceTip = "The file and line the setting was read from.";
    public const string WorstCaseTip = "The longest a user can wait when the last service of the path hangs: every layer's tries × its timeout per try, plus the waits between tries, cut by the total timeouts.";
    public const string EnvironmentTip = "Values from appsettings differ per environment. QA comes first. Production is never shown.";
    public const string SnapshotTip = "The imported source this overview reads (one Source Analysis snapshot). It changes nothing in the source.";

    public static string Term(string text) => text switch
    {
        "Timeout" => TimeoutTip,
        "Retries" => RetriesTip,
        "Circuit breaker" => CircuitBreakerTip,
        "Fallback / dead-letter" => FallbackTip,
        "Layer" => LayerTip,
        "Evidence" => EvidenceTip,
        _ => "",
    };

    public static readonly string[] Columns = ["Timeout", "Retries", "Circuit breaker", "Fallback / dead-letter", "Layer", "Evidence"];

    // ── Kit mappings ───────────────────────────────────────────────────────────────────────────────────────────────────

    public static UiColor LayerColor(ResilienceLayer layer) => layer switch
    {
        ResilienceLayer.Gateway => UiColor.Brand1,
        ResilienceLayer.Http => UiColor.Info,
        ResilienceLayer.Infrastructure => UiColor.Neutral,
        _ => UiColor.Accent,
    };

    public const string MessagingReviewHidden = "Messaging Review is turned off in System Settings › Feature Visibility.";
    public const string GatewayReviewHidden = "Gateway Review is turned off in System Settings › Feature Visibility.";
    public const string InfrastructureReviewHidden = "Infrastructure Review is turned off in System Settings › Feature Visibility.";

    /// <summary>A layer's review link as the page shows it: Messaging Review's and Gateway Review's links work only while that page is visible.</summary>
    public static ResilienceToolLink? ToolLink(ResilienceToolLink? tool, FeatureVisibilityService features) => tool switch
    {
        { Available: true, Route: "messaging-review" } when !features.MessagingReview => tool with { Available = false, UnavailableReason = MessagingReviewHidden },
        { Available: true, Route: "gateway-review" } when !features.GatewayReview => tool with { Available = false, UnavailableReason = GatewayReviewHidden },
        { Available: true, Route: "infrastructure-review" } when !features.InfrastructureReview => tool with { Available = false, UnavailableReason = InfrastructureReviewHidden },
        _ => tool,
    };

    public static CheckState LayerState(ResilienceFactSet? set) => set?.State switch
    {
        ResilienceSourceState.Reviewed => CheckState.Passed,
        ResilienceSourceState.NothingFound => CheckState.Info,
        ResilienceSourceState.NotAnalysed => CheckState.Warning,
        _ => CheckState.NotRun,
    };

    public static string LayerValue(ResilienceFactSet? set, string environment) => set?.State switch
    {
        ResilienceSourceState.Reviewed when set.Layer == ResilienceLayer.Infrastructure =>
            $"Read: {set.Facts.Count(f => f.AppliesTo(environment))} probes and platform timeouts in {environment}"
            + (set.Facts.Count(f => f.AppliesTo(environment) && f.Gaps.Count > 0) is > 0 and var notStated ? $" ({notStated} not stated in Terraform)" : ""),
        ResilienceSourceState.Reviewed => $"Read: {set.Facts.Count(f => f.AppliesTo(environment))} calls in {environment}",
        ResilienceSourceState.NothingFound => set.Note ?? "Nothing found",
        ResilienceSourceState.NotAnalysed => set.Note ?? HttpResilienceFactSource.NotAnalysed,
        _ => set?.Note ?? "Not reviewed yet.",
    };

    public const string PlatformTimeoutTip = "What Terraform states for Front Door, Application Gateway and API Management in this environment. BirkNext can't tell which route goes through which platform, so these are not part of a path's worst-case wait.";

    /// <summary>Known gaps 2026-12-14: «Front Door fd-qa: 60 s» per platform timeout fact of the environment, «not stated in Terraform» when none.</summary>
    public static IReadOnlyList<string> PlatformTimeouts(ResilienceOverview overview) =>
        [.. overview.Services.SelectMany(s => s.Dependencies).Select(d => d.Fact)
            .Where(f => f.Layer == ResilienceLayer.Infrastructure && f.Dependency != "health probe")
            .Select(f => $"{f.Mechanism.Replace(" request timeout", "", StringComparison.Ordinal)} {f.Service}: "
                + (f.TotalTimeout is { } t ? ResilienceText.Duration(t) : f.GapReason(ResilienceAspect.TotalTimeout) ?? ResilienceText.NotConfigured))
            .Distinct()];

    public static string LayerDescription(ResilienceLayer layer) => layer switch
    {
        ResilienceLayer.Gateway => "Route timeouts, retries and health checks of the Proxy (from Gateway Review).",
        ResilienceLayer.Http => "HttpClient retries, timeouts and circuit breakers between services (read here from the source).",
        ResilienceLayer.Infrastructure => "Health probes and platform request timeouts (Front Door, Application Gateway, API Management) that Terraform states (from Infrastructure Review). Not stated in Terraform is a limit, never a pass.",
        _ => "Retries, dead-letter queues and the outbox per message endpoint (from Messaging Review).",
    };

    public static StageState Stage(ResilienceHopState state) => state switch
    {
        ResilienceHopState.Known => StageState.Done,
        ResilienceHopState.NoTimeout => StageState.Missing,
        ResilienceHopState.Start => StageState.NotApplicable,
        _ => StageState.NotChecked,
    };

    public static string StageText(ResilienceHopState state) => state switch
    {
        ResilienceHopState.Known => "wait known",
        ResilienceHopState.NoTimeout => "no timeout",
        ResilienceHopState.Start => "start",
        ResilienceHopState.NotReviewed => "not reviewed",
        _ => "can't compute",
    };

    public static IReadOnlyList<StageChain.Stage> Stages(ResilienceChain chain) =>
        [.. chain.Steps.Select((s, i) => new StageChain.Stage($"{i}-{s.Key}", s.Name, Stage(s.State), StageText(s.State), $"{s.Name}: {s.Text}"))];

    public static CheckState FindingState(ResilienceFinding f) => f.Warning ? CheckState.Warning : CheckState.Info;

    public static string FindingKind(ResilienceFindingKind kind) => kind switch
    {
        ResilienceFindingKind.RetryAmplification => "Retries stack up",
        ResilienceFindingKind.TimeoutOrder => "Timeout order",
        ResilienceFindingKind.NoTimeout => "No timeout",
        ResilienceFindingKind.RetryOnPost => "Retry on POST",
        _ => "Consider a circuit breaker",
    };

    public static string FindingKindTip(ResilienceFindingKind kind) => kind switch
    {
        ResilienceFindingKind.RetryAmplification => "Retries in several layers multiply: 3 tries in each of 3 layers are 27 calls to the last service.",
        ResilienceFindingKind.TimeoutOrder => "An inner wait longer than the outer one: the outer caller gives up first, so the inner work is wasted.",
        ResilienceFindingKind.NoTimeout => "Without a timeout the caller can wait as long as the platform allows when the other service hangs.",
        ResilienceFindingKind.RetryOnPost => "A POST changes something. Repeating it can do the work twice unless the call carries an idempotency key.",
        _ => "A heuristic: many services call this one. A circuit breaker would stop the calls while it is down.",
    };

    // ── Summary line ───────────────────────────────────────────────────────────────────────────────────────────────────

    public static (string Headline, CheckState Status, IReadOnlyList<StatusCount> Counts) Summary(ResilienceOverview o)
    {
        var warnings = o.Findings.Count(f => f.Warning);
        var consider = o.Findings.Count - warnings;
        var services = o.Services.Count(s => s.Dependencies.Count > 0);
        var headline = o.DependencyCount == 0
            ? $"No calls between services found in {o.Environment}."
            : warnings > 0
                ? $"{warnings} finding{(warnings == 1 ? "" : "s")} to look at in {o.DependencyCount} call{(o.DependencyCount == 1 ? "" : "s")} of {services} service{(services == 1 ? "" : "s")} ({o.Environment})."
                : $"No warnings in {o.DependencyCount} call{(o.DependencyCount == 1 ? "" : "s")} of {services} service{(services == 1 ? "" : "s")} ({o.Environment}).";
        var status = warnings > 0 ? CheckState.Warning : o.DependencyCount == 0 ? CheckState.Info : CheckState.Passed;
        var counts = new List<StatusCount>
        {
            new($"{o.DependencyCount} call{(o.DependencyCount == 1 ? "" : "s")}", CheckState.Info, "Calls from one service to another (HTTP, gateway or messaging) in this environment.", "rs-count-calls"),
            new($"{o.Computed} of {o.Chains.Count} paths computed", o.Computed == o.Chains.Count ? CheckState.Passed : CheckState.Warning,
                "Paths whose worst-case wait is known: every layer's timeout and retries are known.", "rs-count-paths"),
        };
        if (warnings > 0) counts.Add(new($"{warnings} warning{(warnings == 1 ? "" : "s")}", CheckState.Warning, "Findings to look at.", "rs-count-warnings"));
        if (consider > 0) counts.Add(new($"{consider} to consider", CheckState.Info, "Heuristics and safe cases: worth a look, not a problem by themselves.", "rs-count-consider"));
        return (headline, status, counts);
    }

    public static ReadinessReport Readiness(ResilienceOverview? overview, bool loaded, bool snapshotSelected, string? error)
    {
        if (!loaded) return ReadinessReport.Checking("Reading the source snapshots.");
        var facts = ResilienceOverviewBuilder.Readiness(overview, snapshotSelected).ToList();
        if (error is { Length: > 0 }) facts.Insert(0, ReadinessFact.Blocker(ReadinessAreas.Sources, "The overview could not be loaded", error));
        return ReadinessReport.Evaluate(facts, new ReadinessLines(
            Ready: "Ready: every layer was read and every path's worst-case wait is known.",
            Limits: "Ready with limits",
            NotReady: null));
    }
}
