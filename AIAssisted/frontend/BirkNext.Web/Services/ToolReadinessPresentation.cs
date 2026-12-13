using BirkNext.Integrations;
using BirkNext.PerformanceTests;
using BirkNext.Ui;
using BirkNext.Web.Models;
using PerformanceReadinessState = BirkNext.PerformanceTests.PerformanceReadinessState;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13 (job «tool readiness»): every Verktøy page shows its readiness the same way — a kit <see cref="ReadinessCard"/> directly above
/// Run and a <see cref="ReadinessPill"/> in the title row. This class turns each tool's own read-only readiness (computed on open from what
/// BirkNext already has: settings, stored evidence, stored runs; never a call to the target, never a save) into one
/// <see cref="ReadinessReport"/>. Anything that touches the target (a real review, «Check readiness» / «Check network» in Performance Test
/// Review) stays behind a click. See docs/testing/tool-readiness-audit-2026-12-13.md.
/// </summary>
public static class ToolReadinessPresentation
{
    public const string TargetEnvironmentsHref = "/admin/system-settings?section=target-environments";
    public const string SourceAnalysisHref = "/source-analysis";

    // ── API Quality Review ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// AQR: the read-only assessment that runs on open (target, runtime evidence, API targets, sign-in capabilities, contracts).
    /// <paramref name="actionInRunDecision"/>: the page's run decision directly under the card already holds the one corrective action
    /// (<see cref="ApiReviewReadinessModel.ActionHref"/>, «Open Authentication setup»), so the card lists what is missing without repeating
    /// the link — the action is said once.
    /// </summary>
    public static ReadinessReport ApiQualityReview(ApiReviewReadinessModel? readiness, bool evaluated, bool assessing, string? assessmentError,
        IReadOnlyList<string> targetBlockers, DateTimeOffset? checkedAt, bool actionInRunDecision = false)
    {
        if (!evaluated && assessmentError is not null)
            return ReadinessReport.From([new(assessmentError, FixHref: TargetEnvironmentsHref, FixLabel: "Open Target Environments")],
                "Ready to run.", checkedAt, notReadyLine: "Readiness could not be checked. Nothing was evaluated as blocked; check again.");
        if (!evaluated || readiness is null || readiness.Level == ApiReviewReadinessLevel.Loading)
            return ReadinessReport.Checking(assessing ? "Checking the target, the captured calls and the sign-in (read-only)." : null);

        var saidBelow = actionInRunDecision && readiness.ActionHref is not null && readiness.ActionText is not null;
        var fixHref = saidBelow ? null : readiness.ActionHref;
        var fixLabel = saidBelow ? null : readiness.ActionText;
        switch (readiness.Level)
        {
            case ApiReviewReadinessLevel.Blocked:
            {
                var blockers = targetBlockers.Count > 0 ? targetBlockers : [readiness.RunUnavailableReason ?? readiness.Message];
                return ReadinessReport.From(blockers.Select((b, i) => new ReadinessNeed(b, true, i == 0 ? fixHref : null, i == 0 ? fixLabel : null)),
                    "Ready to run.", checkedAt, notReadyLine: readiness.Message);
            }
            case ApiReviewReadinessLevel.Limited:
            case ApiReviewReadinessLevel.NeedsReview:
            {
                var limits = readiness.Items.Where(i => i.State == ApiReviewReadinessItemState.Warning)
                    .Select(i => new ReadinessNeed(i.Label, false, fixHref, fixLabel)).ToList();
                if (limits.Count == 0) limits.Add(new(readiness.Title, false, fixHref, fixLabel));
                return ReadinessReport.From(limits, readiness.Message, checkedAt, limitsLine: readiness.Message);
            }
            default:
                return ReadinessReport.From([], readiness.Message, checkedAt);
        }
    }

    /// <summary>AQR's latest saved run (this browser's review history): «2026-12-13 14:02 UTC · 4 targets · 2 high, 3 medium».</summary>
    public static string? ApiQualityReviewLatest(IReadOnlyList<ApiReviewRunSummary>? runs)
    {
        if (runs is not { Count: > 0 }) return null;
        var last = runs.MaxBy(r => r.GeneratedAt)!;
        return $"Review {Utc(last.GeneratedAt)} · {Plural(last.Targets, "target")} · {last.High} high, {last.Medium} medium, {last.Low} low";
    }

    // ── Frontend Quality Review ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// FQR: the readiness of step 3 (target, URL, engines; the engine status probe is a BirkNext API call, never the target). A blocker the
    /// Run button has beyond it (live evidence, current page) is listed too, so the card never says Ready while Run is disabled.
    /// </summary>
    public static ReadinessReport FrontendQualityReview(FrontendQualityReviewReadiness readiness, bool evidenceLoaded, string? runBlocker, DateTimeOffset? checkedAt)
    {
        if (readiness.Level is FrontendQualityReviewReadinessLevel.Loading or FrontendQualityReviewReadinessLevel.Checking || !evidenceLoaded)
            return ReadinessReport.Checking(readiness.Level == FrontendQualityReviewReadinessLevel.Checking ? $"{readiness.Title} (read-only)." : null);

        var extra = runBlocker is { Length: > 0 } ? new[] { new ReadinessNeed(runBlocker) } : [];
        switch (readiness.Level)
        {
            case FrontendQualityReviewReadinessLevel.Blocked:
            {
                var details = readiness.Details.Count > 0 ? readiness.Details : [readiness.Title];
                var needs = details.Select((d, i) => new ReadinessNeed(d, true, i == 0 ? readiness.ActionHref : null, i == 0 ? readiness.ActionText : null)).Concat(extra);
                return ReadinessReport.From(needs, readiness.Message, checkedAt, notReadyLine: Join(readiness.Title, readiness.Message));
            }
            case FrontendQualityReviewReadinessLevel.Limited:
            {
                var details = readiness.Details.Count > 0 ? readiness.Details : [readiness.Title];
                var needs = details.Select((d, i) => new ReadinessNeed(d, false, i == 0 ? readiness.ActionHref : null, i == 0 ? readiness.ActionText : null)).Concat(extra);
                return ReadinessReport.From(needs, readiness.Message, checkedAt, limitsLine: readiness.Message, notReadyLine: runBlocker);
            }
            default:
                return ReadinessReport.From(extra, readiness.Message, checkedAt, notReadyLine: runBlocker);
        }
    }

    public static string? FrontendQualityReviewLatest(FrontendQualityReviewHistoryEntry? latest) => latest is null ? null
        : $"Review {Utc(latest.CompletedAt)} · {FrontendQualityReviewHistory.DispositionLabel(latest.Disposition)} · {Plural(latest.IssueCount, "issue")}";

    // ── Integration Quality Review ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>IQR: the readiness the backend computes from the catalog, bindings and stored evidence (GET; nothing is contacted pre-run).</summary>
    public static ReadinessReport IntegrationQualityReview(IntegrationReviewReadiness? readiness, bool loading, string? error, string integrationsHref, DateTimeOffset? checkedAt)
    {
        if (error is { Length: > 0 } && readiness is null)
            return ReadinessReport.From([new(error, FixHref: integrationsHref, FixLabel: "Open Integration Catalog")], "Ready to run.", checkedAt,
                notReadyLine: "Readiness could not be checked.");
        if (readiness is null || loading) return ReadinessReport.Checking("Checking the configured integrations and their stored evidence (read-only).");
        if (IntegrationReviewPrerunPresentation.NoEnabledIntegrations(readiness))
            return ReadinessReport.From([new("No integration is enabled for this Target Environment", FixHref: integrationsHref, FixLabel: "Open Integration Catalog")],
                "Ready to run.", checkedAt, notReadyLine: "Nothing to review yet: enable an integration in the Integration Catalog.");
        if (!readiness.CanRun)
        {
            var reasons = readiness.Reasons.Count > 0 ? readiness.Reasons : [readiness.Headline];
            return ReadinessReport.From(reasons.Select((r, i) => new ReadinessNeed(r, true, i == 0 ? integrationsHref : null, i == 0 ? "Open Integration Catalog" : null)),
                "Ready to run.", checkedAt, notReadyLine: $"The review cannot run: {reasons[0].TrimEnd('.')}.");
        }
        var scope = $"{Plural(Math.Max(readiness.EnabledIntegrations, readiness.Subjects.Count), "integration")} can be reviewed read-only.";
        if (readiness.Headline == "Ready") return ReadinessReport.From([], $"Ready: {scope}", checkedAt);
        var limits = readiness.Reasons.Count > 0 ? readiness.Reasons : [readiness.Headline];
        return ReadinessReport.From(limits.Select(r => new ReadinessNeed(r, false)), $"Ready: {scope}", checkedAt,
            limitsLine: $"Ready with limits: {scope} {Plural(limits.Count, "limitation")} (none blocks the read-only review).");
    }

    public static string? IntegrationQualityReviewLatest(IReadOnlyList<IntegrationReviewRunSummary> history)
    {
        if (history.Count == 0) return null;
        var last = history.MaxBy(r => r.CompletedAt)!;
        return $"Review {Utc(last.CompletedAt)} · {IntegrationReviewLabels.Outcome(last.Outcome)} · {Plural(last.Topics, "topic")} · {Plural(last.Findings, "finding")}";
    }

    // ── Performance Test Review ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What PTR knows about one load test without contacting the target.</summary>
    public sealed record PerformanceInput(
        string Name,
        int Version,
        bool IsNew,
        bool Dirty,
        IReadOnlyList<string> DraftIssues,
        string? TargetOrigin,
        bool Production,
        ProviderAvailability? Engine,
        string? EngineText,
        bool SignInMissing,
        string? SignInText,
        PerformanceTestReadiness? Server,
        string? DefinitionId);

    /// <summary>
    /// PTR readiness of the open load test: definition complete, target URL, engine, sign-in, plus the stored readiness (GET; it reuses the
    /// last network evidence and never probes). «Check readiness» and «Check network» contact the target and stay buttons.
    /// </summary>
    public static ReadinessReport PerformanceTest(PerformanceInput input, DateTimeOffset? checkedAt)
    {
        var needs = new List<ReadinessNeed>();
        var definitionHref = input.DefinitionId is { Length: > 0 } id ? $"performance-test-review?definition={Uri.EscapeDataString(id)}&tab=definition" : null;
        foreach (var issue in input.DraftIssues) needs.Add(new($"Definition: {issue}", true, definitionHref, "Edit definition"));
        if (string.IsNullOrWhiteSpace(input.TargetOrigin)) needs.Add(new("No target URL", true, TargetEnvironmentsHref, "Configure target"));
        if (input.Production) needs.Add(new("The target is a Production environment: load tests are refused there", true, TargetEnvironmentsHref, "Choose another environment"));
        if (input.Engine is { } engine && engine != ProviderAvailability.Available)
            needs.Add(new($"The load engine (k6) is not available{(input.EngineText is { Length: > 0 } t ? $": {t.TrimEnd('.')}" : "")}", true,
                PerformanceTestReviewDashboard.ActionHref(PerformanceReadinessActions.OpenLocalExecutionSetup, input.DefinitionId), "Open execution setup"));
        if (input.SignInMissing) needs.Add(new(input.SignInText ?? "Sign-in is required but not configured", true, TargetEnvironmentsHref, "Set up sign-in"));
        if (input.IsNew && input.DraftIssues.Count == 0) needs.Add(new("Not saved yet: save the definition to check readiness and run it", true));
        else if (input.Dirty) needs.Add(new($"Unsaved changes to v{input.Version}: save them first", true));
        if (input.Server is { } server && !input.IsNew && !input.Dirty)
        {
            foreach (var blocker in server.Blockers) needs.Add(new(blocker, true, ServerFix(server, blocker, input.DefinitionId), "Fix"));
            // Non-blocking items that still need attention (optional thresholds, endpoint evidence …) are the run's limits.
            foreach (var limit in server.Items.Where(i => !i.Blocking && i.State is not (PerformanceReadinessState.Ready or PerformanceReadinessState.Optional)))
                needs.Add(new(limit.Headline is { Length: > 0 } h ? h : limit.Label, false, limit.Action is { Length: > 0 } a ? PerformanceTestReviewDashboard.ActionHref(a, input.DefinitionId) : null, "Fix"));
        }
        var name = string.IsNullOrWhiteSpace(input.Name) ? "the load test" : $"«{input.Name}»";
        var ready = input.IsNew ? $"{name} is ready to save and run." : $"Ready to run {name} v{input.Version} against {input.TargetOrigin}. Run checks the network first.";
        return ReadinessReport.From(needs, ready, checkedAt);
    }

    /// <summary>The list of load tests (no test open): readiness of what every load test needs — the engine and a target.</summary>
    public static ReadinessReport PerformanceHome(int definitions, ProviderAvailability? engine, string? engineText, string? targetOrigin, DateTimeOffset? checkedAt)
    {
        var needs = new List<ReadinessNeed>();
        if (string.IsNullOrWhiteSpace(targetOrigin)) needs.Add(new("No target URL in the active Target Environment", true, TargetEnvironmentsHref, "Configure target"));
        if (engine is { } e && e != ProviderAvailability.Available)
            needs.Add(new($"The load engine (k6) is not available{(engineText is { Length: > 0 } t ? $": {t.TrimEnd('.')}" : "")}", true,
                PerformanceTestReviewDashboard.ActionHref(PerformanceReadinessActions.OpenLocalExecutionSetup), "Open execution setup"));
        if (definitions == 0) needs.Add(new("No load test yet: create one", true));
        return ReadinessReport.From(needs, $"Ready: {Plural(definitions, "load test")}; open one to see its own readiness and last run.", checkedAt);
    }

    /// <summary>One row of the load-test list: what can be judged from the stored definition alone (no call).</summary>
    public static ReadinessReport PerformanceRow(PerformanceTestDefinition definition, ProviderAvailability? engine)
    {
        var needs = PerformanceTestReviewDashboard.DraftIssues(definition).Select(i => new ReadinessNeed($"Definition: {i}")).ToList();
        if (engine is { } e && e != ProviderAvailability.Available) needs.Add(new("The load engine (k6) is not available"));
        return ReadinessReport.From(needs, "Definition complete and the engine is available; open it for the full readiness.", null);
    }

    public static string? PerformanceLatest(PerformanceTestRun? run)
    {
        if (run is null) return null;
        var at = run.FinishedAt ?? run.StartedAt ?? run.CreatedAt;
        return $"Run {Utc(at)} · v{run.DefinitionVersion} · {PerformanceTestReviewDashboard.LatestRun(run).Label}";
    }

    private static string? ServerFix(PerformanceTestReadiness server, string blocker, string? definitionId)
    {
        var item = server.Items.FirstOrDefault(i => i.Blocking && (blocker.Contains(i.Label, StringComparison.OrdinalIgnoreCase) || i.Label.Contains(blocker, StringComparison.OrdinalIgnoreCase)));
        return item?.Action is { Length: > 0 } action ? PerformanceTestReviewDashboard.ActionHref(action, definitionId) : null;
    }

    // ── Pipeline Review ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Pipeline Review: the review reads the stored Source Analysis snapshot (GET, recomputed on open; nothing is saved and nothing is
    /// contacted). Ready means a current snapshot with pipeline definitions.
    /// </summary>
    public static ReadinessReport PipelineReview(bool loaded, bool sourceAnalysisEnabled, int snapshots, PipelineReviewSourceOption? source,
        BirkNext.PipelineReview.PipelineReviewResult? result, string? error, bool metadataRequested, DateTimeOffset? checkedAt)
    {
        if (!loaded) return ReadinessReport.Checking("Reading the pipeline definitions from the stored source snapshot (read-only).");
        var needs = new List<ReadinessNeed>();
        if (!sourceAnalysisEnabled) needs.Add(new("Source Analysis is turned off", true, "/admin/system-settings", "Open System Settings"));
        else if (snapshots == 0 || source is null) needs.Add(new("No analysed source snapshot", true, SourceAnalysisHref, "Open Source Analysis"));
        else
        {
            if (source.CiCdStatus == "FailedAnalysis") needs.Add(new("The CI/CD analysis of this snapshot failed", true, SourceAnalysisHref, "Analyse again"));
            else if (result?.State == PipelineReviewDashboard.NeedsRefresh || !PipelineReviewDashboard.EvidenceCurrent(source))
                // Blocks only when the review itself needs the refresh; otherwise older CI/CD evidence is a limit («Needs refresh» caution).
                needs.Add(new($"The snapshot was analysed with an older CI/CD analyser (v{source.CiCdAnalyzerVersion}; v{BirkNext.PipelineReview.PipelineReviewText.RequiredCiCdVersion} expected)",
                    result?.State == PipelineReviewDashboard.NeedsRefresh, SourceAnalysisHref, "Analyse again"));
            if (source.Pipelines == 0 || result?.State == PipelineReviewDashboard.NoPipelines) needs.Add(new("No pipeline definitions in this snapshot", true, SourceAnalysisHref, "Choose another snapshot"));
            if (error is { Length: > 0 }) needs.Add(new(error, true));
            if (metadataRequested && result?.Metadata is null) needs.Add(new("Azure DevOps metadata was asked for but is not available", false));
        }
        var ready = source is null ? "Ready." : $"Ready: {Plural(source.Pipelines, "pipeline file")} in {source.ArchiveName}, read from the stored analysis.";
        return ReadinessReport.From(needs, ready, checkedAt);
    }

    public static string? PipelineReviewLatest(PipelineReviewSourceOption? source) => source is null ? null
        : $"Source analysis {Utc(source.AnalyzedAt)} · {source.ArchiveName} (the review is read from it on every open; nothing else is saved)";

    // ── Dependency Review ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What Dependency Review knows on open: the project's sources, the stored review and what it read.</summary>
    public sealed record DependencyInput(
        bool SourceAnalysisEnabled,
        string? Repository,
        bool HasEvidence,
        int RelatedSources,
        DateTimeOffset? LastReviewed,
        bool SourcesChanged,
        string? ChangedDetail,
        DependencyReviewNextStep? ChooserStep);

    /// <summary>
    /// DR: the sources, when they were last reviewed and whether they changed since. Nothing runs by itself: the review is a click
    /// («Review …» / «Review again»).
    /// </summary>
    public static ReadinessReport DependencyReview(DependencyInput input, DateTimeOffset? checkedAt)
    {
        var needs = new List<ReadinessNeed>();
        if (input.Repository is null)
        {
            if (input.ChooserStep is { } step)
            {
                if (!step.Ready) needs.Add(new(step.Reason is { Length: > 0 } r ? r : step.Label, true));
                return ReadinessReport.From(needs, step.Reason is { Length: > 0 } ready ? $"Ready: {ready.TrimEnd('.')}." : "Ready to run the chosen dependency review.", checkedAt,
                    notReadyLine: step.Reason is { Length: > 0 } ? null : $"Not ready: {step.Label}.");
            }
            needs.Add(new(input.SourceAnalysisEnabled ? "No source snapshot for the selected project" : "Source Analysis is turned off", true,
                input.SourceAnalysisEnabled ? SourceAnalysisHref : "/admin/system-settings", input.SourceAnalysisEnabled ? "Open Source Analysis" : "Open System Settings"));
            return ReadinessReport.From(needs, "Ready.", checkedAt);
        }
        if (!input.HasEvidence) needs.Add(new($"{input.Repository} has no dependency evidence in its snapshot", true, SourceAnalysisHref, "Open Source Analysis"));
        if (input.SourcesChanged)
            needs.Add(new(input.ChangedDetail ?? "The sources changed since the last review: the stored result is older than the sources", false));
        var sources = input.RelatedSources > 0 ? $"{input.Repository} and {Plural(input.RelatedSources, "related source")}" : input.Repository;
        var reviewed = input.LastReviewed is { } at ? $"last reviewed {Utc(at)}" : "not reviewed yet";
        return ReadinessReport.From(needs, $"Ready to review {sources}; {reviewed}.", checkedAt,
            limitsLine: $"Ready to review {sources}; {reviewed}, and the sources changed since. Review again for a current result.");
    }

    public static string? DependencyReviewLatest(DateTimeOffset? completedAt, string? label, int? findings) => completedAt is not { } at ? null
        : $"Review {Utc(at)}{(label is { Length: > 0 } ? $" · {label}" : "")}{(findings is { } f ? $" · {Plural(f, "finding")}" : "")}";

    // ── Shared ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static string Utc(DateTimeOffset at) => $"{at.UtcDateTime:yyyy-MM-dd HH:mm} UTC";

    private static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    private static string Join(string title, string message) =>
        string.IsNullOrWhiteSpace(message) || message.StartsWith(title, StringComparison.Ordinal) ? title : $"{title.TrimEnd('.')}: {message}";
}
