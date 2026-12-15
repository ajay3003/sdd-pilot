using BirkNext.Integrations;
using BirkNext.PerformanceTests;
using BirkNext.Readiness;
using BirkNext.Ui;
using BirkNext.Web.Models;
using PerformanceReadinessState = BirkNext.PerformanceTests.PerformanceReadinessState;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13 (job «tool readiness»): every Verktøy page shows its readiness the same way — a kit <see cref="ReadinessCard"/> directly above
/// Run and a <see cref="ReadinessPill"/> in the title row. This class turns what each tool knows on open (settings, stored evidence, stored
/// runs; never a call to the target, never a save) into readiness FACTS and lets the shared readiness engine (<see cref="ReadinessEngine"/>,
/// AIAssisted/shared/ReadinessEngine.cs) decide the state. No method here picks Ready / Ready with limits / Not ready: each tool's own
/// readiness level (backend or page) is mapped once, here, into Blocker / Limit / Info facts. Anything that touches the target (a real review,
/// «Check readiness» / «Check network» in Performance Test Review) stays behind a click. See docs/testing/tool-readiness-audit-2026-12-13.md.
/// </summary>
public static class ToolReadinessPresentation
{
    public const string TargetEnvironmentsHref = "/admin/system-settings?section=target-environments";
    public const string SourceAnalysisHref = "/source-analysis";
    /// <summary>The user guide's readiness section (Norwegian): what Klar / Klar med begrensninger / Ikke klar mean.</summary>
    public const string GuideHref = "/user-guide#klarhet";

    /// <summary>
    /// The environment's EFFECTIVE sign-in requirement, as the header's SignInStatusLight reads it (EffectiveAuthentication: a configured
    /// override, else the current observation): true or false, or null when it is not determined. Only false makes «public only» a full review.
    /// </summary>
    public static bool? EffectiveSignInRequired(FrontendAnalysisProfile? profile, IFrontendAnalysisSettingsService? settings)
    {
        if (profile is null) return null;
        var effective = EffectiveAuthentication.Resolve(profile, settings?.GetDetectionSnapshot(profile.Id));
        return effective.SignInValue.Origin == AuthenticationValueOrigin.Unknown ? null : effective.SignInRequired;
    }

    private static ReadinessFix? Fix(string? href, string? label) => href is null && label is null ? null : new(label ?? "Fix", href);

    // ── API Quality Review ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// AQR: the read-only assessment that runs on open (target, runtime evidence, API targets, sign-in capabilities, contracts).
    /// <paramref name="actionInRunDecision"/>: the page's run decision directly under the card already holds the one corrective action
    /// (<see cref="ApiReviewReadinessModel.ActionHref"/>, «Open Authentication setup»), so the card lists what is missing without repeating
    /// the link — the action is said once. <paramref name="signIn"/>: the shared sign-in fact for the calls (ReadinessFacts.SignIn).
    /// </summary>
    public static ReadinessReport ApiQualityReview(ApiReviewReadinessModel? readiness, bool evaluated, bool assessing, string? assessmentError,
        IReadOnlyList<string> targetBlockers, DateTimeOffset? checkedAt, bool actionInRunDecision = false, ReadinessFact? signIn = null)
    {
        if (!evaluated && assessmentError is not null)
            return ReadinessReport.Evaluate([ReadinessFact.Blocker(ReadinessAreas.Target, assessmentError, fix: new("Open Target Environments", TargetEnvironmentsHref))],
                new(NotReady: "Readiness could not be checked. Nothing was evaluated as blocked; check again."), checkedAt);
        if (!evaluated || readiness is null || readiness.Level == ApiReviewReadinessLevel.Loading)
            return ReadinessReport.Checking(assessing ? "Checking the target, the captured calls and the sign-in (read-only)." : null);

        var saidBelow = actionInRunDecision && readiness.ActionHref is not null && readiness.ActionText is not null;
        var fix = saidBelow ? null : Fix(readiness.ActionHref, readiness.ActionText);
        var facts = new List<ReadinessFact>();
        switch (readiness.Level)
        {
            case ApiReviewReadinessLevel.Blocked:
                var blockers = targetBlockers.Count > 0 ? targetBlockers : [readiness.RunUnavailableReason ?? readiness.Message];
                facts.AddRange(blockers.Select((b, i) => ReadinessFact.Blocker(ReadinessAreas.Target, b, fix: i == 0 ? fix : null)));
                return ReadinessReport.Evaluate(facts, new(NotReady: readiness.Message), checkedAt);
            case ApiReviewReadinessLevel.NeedsReview:
                // No target chosen: Run is unavailable, so this blocks (it was shown as «Ready with limits» beside a disabled Run).
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Scope, "No API target selected", "choose at least one API target to review",
                    new("Open Target Environments", TargetEnvironmentsHref)));
                return ReadinessReport.Evaluate(facts, new(NotReady: readiness.RunUnavailableReason ?? readiness.Message), checkedAt);
        }
        // Ready or Limited: every Warning is a limit; a Missing item (partial contract coverage, schema unavailable) is a limit too — it removes a
        // check from the result. «No previous baseline» is the first review, not a limit: said as Info.
        foreach (var item in readiness.Items)
        {
            if (item.State == ApiReviewReadinessItemState.Warning)
                facts.Add(ReadinessFact.Limit(ReadinessAreas.SignIn, item.Label, fix: fix));
            else if (item.State == ApiReviewReadinessItemState.Missing)
                facts.Add(item.Label.StartsWith("No previous baseline", StringComparison.Ordinal)
                    ? ReadinessFact.Info(ReadinessAreas.Evidence, item.Label)
                    : ReadinessFact.Limit(ReadinessAreas.Evidence, item.Label));
        }
        if (readiness.Level == ApiReviewReadinessLevel.Limited && !facts.Any(f => f.Kind == ReadinessFactKind.Limit))
            facts.Add(ReadinessFact.Limit(ReadinessAreas.Scope, readiness.Title, fix: fix));
        // Public calls only on an environment that is not known to be public: a limit unless an auth limit already says it.
        if (signIn is { Kind: ReadinessFactKind.Limit } && !facts.Any(f => f.Area == ReadinessAreas.SignIn && f.Kind == ReadinessFactKind.Limit))
            facts.Add(saidBelow ? signIn with { Fix = null } : signIn);
        // The run decision directly under the card already states the title (e.g. «… · authenticated access unavailable for some targets»): the
        // card then says only «ready to run» and names its limits, so the unavailability is not repeated across the decision area.
        return ReadinessReport.Evaluate(facts, new(Ready: readiness.Message, Limits: actionInRunDecision ? "Ready to run." : readiness.Title), checkedAt);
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
    /// FQR: the readiness of step 3 (target, URL, engines; the engine status probe is a BirkNext API call, never the target) plus what the page
    /// knows beyond it (<paramref name="limits"/>: sign-in, captured pages). A blocker the Run button has beyond step 3 (live evidence, current
    /// page) is a blocker here too, so the card never says Ready while Run is disabled.
    /// </summary>
    public static ReadinessReport FrontendQualityReview(FrontendQualityReviewReadiness readiness, bool evidenceLoaded, string? runBlocker, DateTimeOffset? checkedAt,
        FrontendQualityLimitsInput? limits = null) =>
        ReadinessReport.Of(FrontendQualityEvaluation(readiness, evidenceLoaded, runBlocker, checkedAt, limits));

    /// <summary>The FQR evaluation the pill, the card, the «Before you run» Readiness step and the Run bar all read.</summary>
    public static ReadinessEvaluation FrontendQualityEvaluation(FrontendQualityReviewReadiness readiness, bool evidenceLoaded, string? runBlocker, DateTimeOffset? checkedAt,
        FrontendQualityLimitsInput? limits = null)
    {
        if (readiness.Level is FrontendQualityReviewReadinessLevel.Loading or FrontendQualityReviewReadinessLevel.Checking || !evidenceLoaded)
            return ReadinessEngine.Checking(readiness.Level == FrontendQualityReviewReadinessLevel.Checking ? $"{readiness.Title} (read-only)." : null);

        var facts = new List<ReadinessFact>();
        if (runBlocker is { Length: > 0 }) facts.Add(ReadinessFact.Blocker(ReadinessAreas.Evidence, runBlocker));
        var fix = Fix(readiness.ActionHref, readiness.ActionText);
        switch (readiness.Level)
        {
            case FrontendQualityReviewReadinessLevel.Blocked:
            {
                var details = readiness.Details.Count > 0 ? readiness.Details : [readiness.Title];
                facts.InsertRange(0, details.Select((d, i) => ReadinessFact.Blocker(ReadinessAreas.Configuration, d, fix: i == 0 ? fix : null)));
                return ReadinessEngine.Evaluate(facts, new(NotReady: Join(readiness.Title, readiness.Message)), checkedAt);
            }
            case FrontendQualityReviewReadinessLevel.Limited:
            {
                facts.AddRange(FrontendQualityPageFacts(limits).Where(f => f.Kind != ReadinessFactKind.Ok));
                var lines = readiness.Limits is { Count: > 0 } l ? l : readiness.Details.Count > 0 ? readiness.Details : [readiness.Title];
                if (readiness.Title == FrontendQualityLandingPresentation.PartialScopeTitle)
                    facts.Add(ReadinessFacts.PartialScope("only part of the review's engines can run", fix));
                facts.AddRange(lines.Select((d, i) => ReadinessFact.Limit(ReadinessAreas.Engines, d, fix: i == 0 ? fix : null)));
                return ReadinessEngine.Evaluate(facts, new(Limits: readiness.Title + FrontendScopeLine(limits), NotReady: runBlocker), checkedAt);
            }
            default:
                facts.AddRange(FrontendQualityPageFacts(limits));
                return ReadinessEngine.Evaluate(facts, new(Ready: readiness.Message, Limits: "Review scope" + FrontendScopeLine(limits), NotReady: runBlocker), checkedAt);
        }
    }

    /// <summary>
    /// 2026-12-13 (job «readiness limits»): what FQR knows beyond step 3's capability readiness that still limits the result.
    /// <paramref name="SignInRequired"/> is the environment's EFFECTIVE sign-in requirement (<see cref="EffectiveSignInRequired"/>): true, false,
    /// or null when it is not determined. «Public only» is a full review only when it is false.
    /// </summary>
    public sealed record FrontendQualityLimitsInput(
        FrontendReviewAccessScope Scope,
        bool? SignInRequired,
        bool SignInConfigured,
        string? AuthenticationHref,
        bool UsesCapturedPages,
        int CapturedPages,
        bool CurrentPageOnly,
        string? CapturedPagesHref);

    /// <summary>The sign-in and captured-pages facts (FQR), each with the place that fixes it.</summary>
    public static IEnumerable<ReadinessFact> FrontendQualityPageFacts(FrontendQualityLimitsInput? input)
    {
        if (input is null) yield break;
        // A Public + authenticated scope that cannot reach signed-in pages is already a limit of step 3 (FrontendQualityReviewScopes.ApplyTo).
        if (input.Scope == FrontendReviewAccessScope.PublicOnly)
            yield return ReadinessFacts.SignIn(input.SignInRequired, input.SignInConfigured, publicOnly: true, input.AuthenticationHref);
        if (input.UsesCapturedPages && !input.CurrentPageOnly && input.CapturedPages == 0)
            yield return ReadinessFacts.NothingCaptured("pages", "the Frontend URL", new("Open Browser Discovery", input.CapturedPagesHref));
    }

    private static string FrontendScopeLine(FrontendQualityLimitsInput? input) => input is null ? "" : $" · {FrontendQualityWorkflow.ScopeLabel(input.Scope)}";

    public static string? FrontendQualityReviewLatest(FrontendQualityReviewHistoryEntry? latest) => latest is null ? null
        : $"Review {Utc(latest.CompletedAt)} · {FrontendQualityReviewHistory.DispositionLabel(latest.Disposition)} · {Plural(latest.IssueCount, "issue")}";

    // ── Integration Quality Review ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// IQR: the readiness the backend computes from the catalog, bindings and stored evidence (GET; nothing is contacted pre-run). The backend
    /// headline is mapped once: «Cannot run» reasons are blockers, «Can run with limitations» reasons are limits, «Ready» reasons are Info.
    /// </summary>
    public static ReadinessReport IntegrationQualityReview(IntegrationReviewReadiness? readiness, bool loading, string? error, string integrationsHref, DateTimeOffset? checkedAt)
    {
        var catalog = new ReadinessFix("Open Integration Catalog", integrationsHref);
        if (error is { Length: > 0 } && readiness is null)
            return ReadinessReport.Evaluate([ReadinessFact.Blocker(ReadinessAreas.Configuration, error, fix: catalog)], new(NotReady: "Readiness could not be checked."), checkedAt);
        if (readiness is null || loading) return ReadinessReport.Checking("Checking the configured integrations and their stored evidence (read-only).");
        if (IntegrationReviewPrerunPresentation.NoEnabledIntegrations(readiness))
            return ReadinessReport.Evaluate([ReadinessFact.Blocker(ReadinessAreas.Configuration, "No integration is enabled for this Target Environment", fix: catalog)],
                new(NotReady: "Nothing to review yet: enable an integration in the Integration Catalog."), checkedAt);
        if (!readiness.CanRun)
        {
            var reasons = readiness.Reasons.Count > 0 ? readiness.Reasons : [readiness.Headline];
            return ReadinessReport.Evaluate(reasons.Select((r, i) => ReadinessFact.Blocker(ReadinessAreas.Configuration, r, fix: i == 0 ? catalog : null)),
                new(NotReady: $"The review cannot run: {reasons[0].TrimEnd('.')}."), checkedAt);
        }
        var scope = $"{Plural(Math.Max(readiness.EnabledIntegrations, readiness.Subjects.Count), "integration")} can be reviewed read-only.";
        var limited = readiness.Headline != "Ready";
        var facts = limited
            ? (readiness.Reasons.Count > 0 ? readiness.Reasons : [readiness.Headline]).Select(r => ReadinessFact.Limit(ReadinessAreas.Evidence, r))
            : readiness.Reasons.Select(r => ReadinessFact.Info(ReadinessAreas.Evidence, r));
        return ReadinessReport.Evaluate(facts, new(Ready: $"Ready: {scope}", Limits: $"{scope} None of the limits blocks the read-only review."), checkedAt);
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
    /// last network evidence and never probes). The backend's blocking items are blockers; its non-blocking items that still need attention are
    /// limits. «Check readiness» and «Check network» contact the target and stay buttons.
    /// </summary>
    public static ReadinessReport PerformanceTest(PerformanceInput input, DateTimeOffset? checkedAt)
    {
        var facts = new List<ReadinessFact>();
        var definitionHref = input.DefinitionId is { Length: > 0 } id ? $"performance-test-review?definition={Uri.EscapeDataString(id)}&tab=definition" : null;
        foreach (var issue in input.DraftIssues) facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Definition, $"Definition: {issue}", fix: new("Edit definition", definitionHref)));
        if (string.IsNullOrWhiteSpace(input.TargetOrigin)) facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Target, "No target URL", fix: new("Configure target", TargetEnvironmentsHref)));
        if (input.Production)
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.Target, "The target is a Production environment: load tests are refused there", fix: new("Choose another environment", TargetEnvironmentsHref)));
        if (input.Engine is { } engine && engine != ProviderAvailability.Available)
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Engines, $"The load engine (k6) is not available{(input.EngineText is { Length: > 0 } t ? $": {t.TrimEnd('.')}" : "")}",
                fix: new("Open execution setup", PerformanceTestReviewDashboard.ActionHref(PerformanceReadinessActions.OpenLocalExecutionSetup, input.DefinitionId))));
        if (input.SignInMissing)
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.SignIn, input.SignInText ?? "Sign-in is required but not configured", fix: new("Set up sign-in", TargetEnvironmentsHref)));
        if (input.IsNew && input.DraftIssues.Count == 0) facts.Add(ReadinessFact.Blocker(ReadinessAreas.Definition, "Not saved yet: save the definition to check readiness and run it"));
        else if (input.Dirty) facts.Add(ReadinessFact.Blocker(ReadinessAreas.Definition, $"Unsaved changes to v{input.Version}: save them first"));
        if (input.Server is { } server && !input.IsNew && !input.Dirty)
        {
            foreach (var blocker in server.Blockers)
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Configuration, blocker, fix: ServerFix(server, blocker, input.DefinitionId) is { } href ? new("Fix", href) : null));
            foreach (var limit in server.Items.Where(i => !i.Blocking && i.State is not (PerformanceReadinessState.Ready or PerformanceReadinessState.Optional)))
                facts.Add(ReadinessFact.Limit(ReadinessAreas.Evidence, limit.Headline is { Length: > 0 } h ? h : limit.Label,
                    fix: limit.Action is { Length: > 0 } a ? new("Fix", PerformanceTestReviewDashboard.ActionHref(a, input.DefinitionId)) : null));
        }
        var name = string.IsNullOrWhiteSpace(input.Name) ? "the load test" : $"«{input.Name}»";
        var ready = input.IsNew ? $"{name} is ready to save and run." : $"Ready to run {name} v{input.Version} against {input.TargetOrigin}. Run checks the network first.";
        return ReadinessReport.Evaluate(facts, new(Ready: ready), checkedAt);
    }

    /// <summary>The list of load tests (no test open): readiness of what every load test needs — the engine and a target.</summary>
    public static ReadinessReport PerformanceHome(int definitions, ProviderAvailability? engine, string? engineText, string? targetOrigin, DateTimeOffset? checkedAt)
    {
        var facts = new List<ReadinessFact>();
        if (string.IsNullOrWhiteSpace(targetOrigin)) facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Target, "No target URL in the active Target Environment", fix: new("Configure target", TargetEnvironmentsHref)));
        if (engine is { } e && e != ProviderAvailability.Available)
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Engines, $"The load engine (k6) is not available{(engineText is { Length: > 0 } t ? $": {t.TrimEnd('.')}" : "")}",
                fix: new("Open execution setup", PerformanceTestReviewDashboard.ActionHref(PerformanceReadinessActions.OpenLocalExecutionSetup))));
        if (definitions == 0) facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Definition, "No load test yet: create one"));
        return ReadinessReport.Evaluate(facts, new(Ready: $"Ready: {Plural(definitions, "load test")}; open one to see its own readiness and last run."), checkedAt);
    }

    /// <summary>One row of the load-test list: what can be judged from the stored definition alone (no call).</summary>
    public static ReadinessReport PerformanceRow(PerformanceTestDefinition definition, ProviderAvailability? engine)
    {
        var facts = PerformanceTestReviewDashboard.DraftIssues(definition).Select(i => ReadinessFacts.RequiredMissing(ReadinessAreas.Definition, $"Definition: {i}")).ToList();
        if (engine is { } e && e != ProviderAvailability.Available) facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Engines, "The load engine (k6) is not available"));
        return ReadinessReport.Evaluate(facts, new(Ready: "Definition complete and the engine is available; open it for the full readiness."));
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
    /// contacted). Ready means a current snapshot with pipeline definitions. <paramref name="newer"/>: a newer snapshot of the same repository
    /// than the one chosen — the review would read old pipelines (a limit).
    /// </summary>
    public static ReadinessReport PipelineReview(bool loaded, bool sourceAnalysisEnabled, int snapshots, PipelineReviewSourceOption? source,
        BirkNext.PipelineReview.PipelineReviewResult? result, string? error, bool metadataRequested, DateTimeOffset? checkedAt, PipelineReviewSourceOption? newer = null)
    {
        if (!loaded) return ReadinessReport.Checking("Reading the pipeline definitions from the stored source snapshot (read-only).");
        var facts = new List<ReadinessFact>();
        var analyse = new ReadinessFix("Analyse again", SourceAnalysisHref);
        if (!sourceAnalysisEnabled) facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "Source Analysis is turned off", fix: new("Open System Settings", "/admin/system-settings")));
        else if (snapshots == 0 || source is null) facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "No analysed source snapshot", fix: new("Open Source Analysis", SourceAnalysisHref)));
        else
        {
            if (source.CiCdStatus == "FailedAnalysis") facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, "The CI/CD analysis of this snapshot failed", fix: analyse));
            else if (result?.State == PipelineReviewDashboard.NeedsRefresh || !PipelineReviewDashboard.EvidenceCurrent(source))
            {
                // Blocks only when the review itself needs the refresh; otherwise older CI/CD evidence is a limit («Needs refresh» caution).
                var label = $"The snapshot was analysed with an older CI/CD analyser (v{source.CiCdAnalyzerVersion}; v{BirkNext.PipelineReview.PipelineReviewText.RequiredCiCdVersion} expected)";
                facts.Add(result?.State == PipelineReviewDashboard.NeedsRefresh ? ReadinessFact.Blocker(ReadinessAreas.Freshness, label, fix: analyse) : ReadinessFacts.Stale(label, fix: analyse));
            }
            if (newer is not null)
                facts.Add(ReadinessFacts.Stale($"A newer snapshot of {newer.Repository ?? newer.ArchiveName} exists ({Utc(newer.AnalyzedAt)})",
                    "this review reads the older pipelines of the chosen snapshot", new("Choose the newer snapshot", null)));
            if (source.Pipelines == 0 || result?.State == PipelineReviewDashboard.NoPipelines)
                facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "No pipeline definitions in this snapshot", fix: new("Choose another snapshot", SourceAnalysisHref)));
            if (error is { Length: > 0 }) facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, error));
            if (metadataRequested && result?.Metadata is null)
                facts.Add(ReadinessFact.Limit(ReadinessAreas.Evidence, "Azure DevOps metadata was asked for but is not available"));
        }
        var ready = source is null ? "Ready." : $"Ready: {Plural(source.Pipelines, "pipeline file")} in {source.ArchiveName}, read from the stored analysis.";
        return ReadinessReport.Evaluate(facts, new(Ready: ready), checkedAt);
    }

    public static string? PipelineReviewLatest(PipelineReviewSourceOption? source) => source is null ? null
        : $"Source analysis {Utc(source.AnalyzedAt)} · {source.ArchiveName} (the review is read from it on every open; nothing else is saved)";

    // ── Dependency Review ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A related imported source that is not in the review. <paramref name="Uses"/>: the project references it (PackageReference /
    /// ProjectReference evidence), or it is this project's own infrastructure (same application, infrastructure role) — only then is it a limit.
    /// <paramref name="ActionId"/> is what the card's fix does: the same as the source's «+» chip.
    /// </summary>
    public sealed record RelatedSourceOption(string Name, string Kind, bool Uses, string Consequence, string ActionId, string FixLabel);

    /// <summary>What Dependency Review knows on open: the project's sources, the stored review and what it read.</summary>
    public sealed record DependencyInput(
        bool SourceAnalysisEnabled,
        string? Repository,
        bool HasEvidence,
        int RelatedSources,
        DateTimeOffset? LastReviewed,
        bool SourcesChanged,
        string? ChangedDetail,
        DependencyReviewNextStep? ChooserStep,
        IReadOnlyList<RelatedSourceOption>? NotIncluded = null);

    /// <summary>The action id of a «+» fix: include that repository's snapshot (DependencyReview.razor handles it).</summary>
    public static string IncludeAction(string repositoryKey, Guid snapshotId) => $"include:{repositoryKey}|{snapshotId}";

    /// <summary>
    /// DR: the sources, when they were last reviewed and whether they changed since. «Ready» means every related imported source the project
    /// uses is included and the snapshot is current; a used component (or this project's infrastructure) imported but not included is a limit
    /// with a one-click fix. The page includes them by default on a project's first setup; one the user removed, or one imported after that
    /// choice, is never added by itself. Nothing runs by itself: the review is a click («Review …» / «Review again»).
    /// </summary>
    public static ReadinessReport DependencyReview(DependencyInput input, DateTimeOffset? checkedAt)
    {
        var facts = new List<ReadinessFact>();
        foreach (var source in input.NotIncluded ?? [])
            facts.Add(source.Uses
                ? ReadinessFacts.RelatedSourceNotIncluded(source.Name, source.Kind, source.Consequence, new(source.FixLabel, ActionId: source.ActionId))
                : ReadinessFact.Info(ReadinessAreas.Components, $"{source.Name} {source.Kind} can be added", source.Consequence));
        if (input.Repository is null)
        {
            if (input.ChooserStep is { } step)
            {
                if (!step.Ready) facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, step.Reason is { Length: > 0 } r ? r : step.Label));
                var readyLine = step.Reason is { Length: > 0 } ready ? $"Ready: {ready.TrimEnd('.')}." : "Ready to run the chosen dependency review.";
                return ReadinessReport.Evaluate(facts, new(Ready: readyLine, NotReady: step.Reason is { Length: > 0 } ? null : $"Not ready: {step.Label}."), checkedAt);
            }
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, input.SourceAnalysisEnabled ? "No source snapshot for the selected project" : "Source Analysis is turned off",
                fix: input.SourceAnalysisEnabled ? new("Open Source Analysis", SourceAnalysisHref) : new("Open System Settings", "/admin/system-settings")));
            return ReadinessReport.Evaluate(facts, new(Ready: "Ready."), checkedAt);
        }
        if (!input.HasEvidence)
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, $"{input.Repository} has no dependency evidence in its snapshot", fix: new("Open Source Analysis", SourceAnalysisHref)));
        if (input.SourcesChanged) facts.Add(ReadinessFacts.SourcesChanged(input.ChangedDetail));
        var sources = input.RelatedSources > 0 ? $"{input.Repository} and {Plural(input.RelatedSources, "related source")}" : input.Repository;
        var reviewed = input.LastReviewed is { } at ? $"last reviewed {Utc(at)}" : "not reviewed yet";
        return ReadinessReport.Evaluate(facts, new(Ready: $"Ready to review {sources}; {reviewed}."), checkedAt);
    }

    public static string? DependencyReviewLatest(DateTimeOffset? completedAt, string? label, int? findings) => completedAt is not { } at ? null
        : $"Review {Utc(at)}{(label is { Length: > 0 } ? $" · {label}" : "")}{(findings is { } f ? $" · {Plural(f, "finding")}" : "")}";

    // ── Shared ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static string Utc(DateTimeOffset at) => $"{at.UtcDateTime:yyyy-MM-dd HH:mm} UTC";

    private static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    private static string Join(string title, string message) =>
        string.IsNullOrWhiteSpace(message) || message.StartsWith(title, StringComparison.Ordinal) ? title : $"{title.TrimEnd('.')}: {message}";
}
