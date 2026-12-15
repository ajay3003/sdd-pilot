using BirkNext.CriticalE2E;
using BirkNext.TestData;

namespace BirkNext.Web.Services;

/// <summary>How a row or headline should read. The page maps tone to colour; it never decides what something means.</summary>
public enum CriticalE2ETone { Neutral, Good, Warning, Bad }

public sealed record CriticalE2EHeadline(string Label, CriticalE2ETone Tone, string Detail);

/// <summary>
/// One row of run history. Kind comes from the flow the run belongs to (runs do not carry it); a run whose flow no longer
/// exists is <see cref="CriticalE2EHistoryKind.Removed"/>. ReleaseEvidence is typed, so the page never has to guess it.
/// </summary>
public enum CriticalE2EHistoryKind { Critical, Smoke, Removed }

/// <param name="Archivable">
/// Whether the row offers Archive: an active run of an existing flow that is neither the flow's latest run nor the run the
/// release verdict uses for the named build. The backend applies the same rule; this only decides whether to offer it.
/// </param>
public sealed record CriticalE2EHistoryRow(CriticalE2ERunResult Run, CriticalE2EHistoryKind Kind, bool ReleaseEvidence, string? Problem,
    bool Archivable = false)
{
    public bool Archived => Run.Archived;
}

/// <summary>"12 recent runs · 4 archived · 3 smoke/diagnostic hidden", for the runs in scope (all flows, or one).</summary>
public sealed record CriticalE2EHistoryCounts(int Recent, int Archived, int SmokeHidden);

/// <summary>
/// One flow row. Configuration (Enabled, Required, runnable) and outcome (Result) are separate columns, because a disabled
/// flow still has a last result and a flow that never ran is not disabled.
/// </summary>
public sealed record CriticalE2EFlowRow(
    string FlowId, string Module, string Name, CriticalE2EFlowKind Kind, int Steps, string Execution,
    bool Enabled, bool RequiredForRelease, string? ConfigurationProblem,
    DateTimeOffset? LastRunAt, string Result, CriticalE2ETone ResultTone, string? ResultDetail,
    bool Runnable, string? RunBlockedReason,
    string Outcome = "", int ActionSteps = 0, int Assertions = 0, string TestData = "Not required", string Boundary = "Not explicit",
    bool ModuleResolved = true, string? ReleaseStatus = null, string? ReleaseBlocker = null, string? BoundaryText = null,
    CriticalE2ETestType TestType = CriticalE2ETestType.Unknown, CriticalE2EGateView? Gate = null);

/// <summary>Whether a flow counts toward Business E2E under the gate policy that evaluated it: token (data-eligibility), short label, reason, tone.</summary>
public sealed record CriticalE2EGateView(string Token, string Label, string Reason, CriticalE2ETone Tone, string PolicyVersion);

/// <summary>The one global run action, or none. Never a large disabled control with nothing to run behind it.</summary>
public sealed record CriticalE2ERunAction(CriticalE2EExecutionMode Mode, string Label, int FlowCount, bool Enabled, string? Reason);

/// <summary>How the paired browser reads as attended execution. Straight from the overview's live snapshot.</summary>
/// <param name="Headline">The readiness strip's one line ("Ready for attended automation"), so the state is said once there.</param>
/// <param name="CardDetail">The summary card's short secondary line; the strip carries the rest.</param>
public sealed record CriticalE2EReadinessView(string Label, CriticalE2ETone Tone, string? Reason, string Companion, string Page, string ElementPicking,
    string Headline = "", string? CardDetail = null);

/// <summary>A selector as a person reads it: what the element is, and which strategy identifies it.</summary>
public sealed record CriticalE2ETargetView(string Identity, string Strategy, bool Fragile);

/// <summary>
/// Everything the Critical E2E page shows, derived from the backend's overview. Pure: no state, no clock, no service
/// calls, so the rules that decide what the page says can be tested as rules.
///
/// Things that stay different things: a flow is configured, enabled, required, it ran, it passed, and the browser is
/// ready. Merging any two produces a page that says a release is fine when nobody has checked.
/// </summary>
public static class CriticalE2EPresentation
{
    public const string AttendedLabel = "Attended browser";
    public const string AttendedHelp = "Executed through Browser Companion in the active approved browser session.";

    public static string ExecutionLabel(CriticalE2EExecutionMode mode) => mode switch
    {
        CriticalE2EExecutionMode.CompanionBrowser => AttendedLabel,
        _ => "API flow (not supported)",
    };

    /// <summary>Kept for callers that still name the mode; the page uses <see cref="ExecutionLabel"/>.</summary>
    public static string ModeLabel(CriticalE2EExecutionMode mode) => ExecutionLabel(mode);

    public static string BrowserCompanionSetupHref(string? profileId) =>
        "/admin/system-settings?section=target-environments&tab=browser" + (string.IsNullOrWhiteSpace(profileId) ? "" : "&profile=" + Uri.EscapeDataString(profileId));

    // ── Page state ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The release headline, in context. "Not configured" alone read as "no flows" while fifteen flows were on screen; each
    /// case now says which of flows / critical flows / enabled / required is missing.
    /// </summary>
    public static CriticalE2EHeadline Headline(CriticalE2EOverview overview)
    {
        var release = overview.Release;
        var critical = overview.Flows.Where(f => f.Kind == CriticalE2EFlowKind.Critical).ToList();
        var diagnostic = overview.Flows.Count - critical.Count;
        if (overview.Flows.Count == 0)
            return new("No critical flows configured", CriticalE2ETone.Neutral, "Create a critical user journey to start attended regression testing.");
        if (critical.Count == 0)
            return new("No release-critical flows configured", CriticalE2ETone.Neutral,
                $"{diagnostic} smoke/diagnostic {Plural(diagnostic, "flow is", "flows are")} available.");
        if (critical.All(f => !f.Enabled))
            return new("No enabled critical flows", CriticalE2ETone.Neutral, "Critical flows exist, but none are currently enabled for execution.");
        return release.Disposition switch
        {
            CriticalE2EReleaseDisposition.NotConfigured => new("Release coverage not configured", CriticalE2ETone.Neutral,
                $"{critical.Count} critical {Plural(critical.Count, "flow exists", "flows exist")}, but none {(critical.Count == 1 ? "is" : "are")} marked as required for release."),
            // No build named: the backend does not evaluate release evidence. Neither ready nor failed.
            CriticalE2EReleaseDisposition.NotEvaluated => new("Release evidence not evaluated", CriticalE2ETone.Neutral,
                $"No build is selected. {release.RequiredFlowsTotal} required {Plural(release.RequiredFlowsTotal, "flow is", "flows are")} configured; set the build to evaluate release evidence."),
            CriticalE2EReleaseDisposition.Ready => new("Release regression ready", CriticalE2ETone.Good, release.Summary),
            // Incomplete is not a failure. Nothing is known to be wrong; nobody has looked yet.
            CriticalE2EReleaseDisposition.Incomplete => new("Release regression incomplete", CriticalE2ETone.Warning, release.Summary),
            // Gate policy 2: an unclassified (legacy) required flow is never read as a pass, nor as a failure.
            CriticalE2EReleaseDisposition.ReviewRequired => new("Release regression needs review", CriticalE2ETone.Warning, release.Summary),
            _ => new("Release regression blocked", CriticalE2ETone.Bad, release.Summary),
        };
    }

    /// <summary>"Gate policy critical-e2e-gate/2 · test type aware" — the policy that produced the verdict (provenance).</summary>
    public static string GatePolicyLabel(CriticalE2EReleaseStatus release) => $"Gate policy {CriticalE2EGatePolicy.Label(release.PolicyVersion)}";

    /// <summary>One flow's Business E2E eligibility, as the row shows it. Never a run result.</summary>
    public static CriticalE2EGateView GateView(CriticalE2EGateEligibility gate) => new(
        CriticalE2EGatePolicy.Token(gate.Eligibility), CriticalE2EGatePolicy.ShortLabel(gate.Eligibility),
        gate.Reason.Length > 0 ? gate.Reason : CriticalE2EGatePolicy.ShortLabel(gate.Eligibility),
        gate.Eligibility switch
        {
            CriticalE2EGateEligibilityKind.Counts => CriticalE2ETone.Good,
            CriticalE2EGateEligibilityKind.LegacyReview or CriticalE2EGateEligibilityKind.NotReady or CriticalE2EGateEligibilityKind.NotExecuted => CriticalE2ETone.Warning,
            _ => CriticalE2ETone.Neutral,
        },
        gate.PolicyVersion);

    /// <summary>"0 / 4 modules covered" — registered delivery modules covered by release-ready required flows. A typed module label never counts.</summary>
    public static string Coverage(CriticalE2EReleaseStatus release) =>
        release.ModulesTotal == 0 ? "No registered delivery modules" : $"{release.ModulesCovered} / {release.ModulesTotal} modules covered";

    /// <summary>"1 unresolved module label · does not count", when flows carry labels that are not registered modules.</summary>
    public static string? UnresolvedNote(CriticalE2EOverview overview) => overview.UnresolvedModules.Count == 0 ? null
        : $"{overview.UnresolvedModules.Count} unresolved module {Plural(overview.UnresolvedModules.Count, "label", "labels")} · {Plural(overview.UnresolvedModules.Count, "does", "do")} not count";

    public const string ManualModuleNote = "Manual label · does not count toward release coverage";

    /// <summary>"Manual · not pipeline verified": a typed build is never presented as detected.</summary>
    public static string BuildSourceLabel(string? buildId, string? source) => string.IsNullOrWhiteSpace(buildId) ? "No build selected"
        : source is null or "Manual" ? "Manual · not pipeline verified" : source;

    public const string DetectedBuildNote = "No pipeline run evidence is available to detect a build for this environment, so build, release and commit are entered manually and labelled Manual.";

    public static string BuildLabel(string? buildId) => string.IsNullOrWhiteSpace(buildId) ? "Not set" : buildId.Trim();

    /// <summary>A build is not needed to run; without one, nothing the page shows is release evidence.</summary>
    public static string BuildHelp(string? buildId) => string.IsNullOrWhiteSpace(buildId)
        ? "Results can run, but will not count as release evidence."
        : "Results are recorded against this build.";

    public static CriticalE2EReadinessView Readiness(CriticalE2EOverview overview)
    {
        var a = overview.Attended;
        var companion = a.CompanionConnected ? "Connected" : "Not connected";
        var page = !a.CompanionConnected ? "—"
            : a.OpenApprovedPages == 0 ? "No approved page open"
            : a.OpenApprovedPages > 1 ? $"{a.OpenApprovedPages} approved pages open"
            : $"{HostOf(a.CurrentOrigin)}{a.CurrentRoute}";
        var picking = !a.CompanionConnected ? "—" : a.ElementPickSupported ? "Available" : "Not supported by this extension build";
        var card = a.CompanionConnected ? "Companion connected" : "Companion not connected";
        return a.Status.State switch
        {
            CriticalE2EEngineState.Ready => new("Ready", CriticalE2ETone.Good, null, companion, page, picking, "Ready for attended automation", card),
            CriticalE2EEngineState.Unavailable => new("Out of scope", CriticalE2ETone.Neutral, a.Status.Message, companion, page, picking, "Attended automation is out of scope here", null),
            // Two pages open is a precise blocker, not a vague "unavailable": the fix is to close one.
            _ when a.CompanionConnected && a.OpenApprovedPages > 1 => new("Blocked", CriticalE2ETone.Warning, a.Status.Message, companion, page, picking, "Attended automation blocked", $"{a.OpenApprovedPages} approved pages open"),
            _ => new("Not ready", CriticalE2ETone.Warning, a.Status.Message, companion, page, picking, "Attended automation not ready", card),
        };
    }

    /// <summary>2026-12-15 (ReadinessPage migration): the page's prerequisites as engine facts — the target environment and the flows (Blockers),
    /// and the attended browser (Ready → Ok; out of scope here → Limit; otherwise a Blocker with the reason and the Browser Companion setup as
    /// its fix). The page's pill and card read this one report.</summary>
    public static BirkNext.Ui.ReadinessReport ReadinessReport(CriticalE2EOverview overview, string? profileId)
    {
        var facts = new List<BirkNext.Readiness.ReadinessFact>
        {
            string.IsNullOrWhiteSpace(overview.EnvironmentName)
                ? BirkNext.Readiness.ReadinessFact.Blocker(BirkNext.Readiness.ReadinessAreas.Target, "Target environment", "none active", new("Open Target Environments", "/admin/system-settings?section=target-environments"))
                : BirkNext.Readiness.ReadinessFact.Ok(BirkNext.Readiness.ReadinessAreas.Target, "Target environment", overview.EnvironmentName),
            overview.Flows.Count > 0
                ? BirkNext.Readiness.ReadinessFact.Ok("Flows", "Flows to run", $"{overview.Flows.Count}")
                : BirkNext.Readiness.ReadinessFact.Blocker("Flows", "Flows to run", "none yet", new("Open Manual Testing", "/manual-testing")) with { Tip = "Add a flow below, or automate a test case from a test plan in Manual Testing." },
        };
        var view = Readiness(overview);
        var setup = new BirkNext.Readiness.ReadinessFix("Open Browser Companion setup", BrowserCompanionSetupHref(profileId));
        facts.Add(view.Tone switch
        {
            CriticalE2ETone.Good => BirkNext.Readiness.ReadinessFact.Ok(BirkNext.Readiness.ReadinessAreas.Engines, "Attended browser", view.CardDetail),
            CriticalE2ETone.Neutral => BirkNext.Readiness.ReadinessFact.Limit(BirkNext.Readiness.ReadinessAreas.Engines, "Attended browser", "out of scope here") with { Tip = view.Reason },
            _ => BirkNext.Readiness.ReadinessFact.Blocker(BirkNext.Readiness.ReadinessAreas.Engines, "Attended browser", view.Reason ?? view.CardDetail, setup),
        });
        return BirkNext.Ui.ReadinessReport.Evaluate(facts);
    }

    private static string HostOf(string? origin) => Uri.TryCreate(origin, UriKind.Absolute, out var uri) ? uri.Host : origin ?? "";

    // ── Flow table ────────────────────────────────────────────────────────────────────────────────────────────────

    public static int Count(CriticalE2EOverview overview, CriticalE2EFlowKind kind) => overview.Flows.Count(f => f.Kind == kind);

    /// <summary>The one short label a flow row shows for its test type. Unknown is every flow stored before classification existed.</summary>
    public static string TestTypeLabel(CriticalE2ETestType type) => type switch
    {
        CriticalE2ETestType.UiSmoke => "UI smoke",
        CriticalE2ETestType.UiFunctional => "UI functional",
        CriticalE2ETestType.BusinessE2E => "Business E2E",
        CriticalE2ETestType.IntegrationApi => "Integration/API",
        CriticalE2ETestType.Other => "Other",
        _ => "Not classified",
    };

    /// <summary>What the test type means for coverage. Criticality is a separate choice; neither ever starts a run.</summary>
    public static string TestTypeHelp(CriticalE2ETestType type) => type switch
    {
        CriticalE2ETestType.UiSmoke => "UI smoke never counts toward Business E2E or release coverage.",
        CriticalE2ETestType.UiFunctional => "UI functional counts as functional coverage only, never as Business E2E.",
        CriticalE2ETestType.BusinessE2E => "Counts toward Business E2E coverage when the flow is also Critical.",
        CriticalE2ETestType.IntegrationApi => "Counts toward integration/API coverage when the flow is also Critical.",
        CriticalE2ETestType.Other => "Counted as other; never as Business E2E.",
        _ => "Legacy / not classified: shown separately and never counted as Business E2E until a person classifies it.",
    };

    /// <summary>Critical flows, plus smoke/diagnostic ones only when the reader asked for them — always after the critical ones.</summary>
    public static List<CriticalE2EFlowRow> Rows(CriticalE2EOverview overview, bool includeDiagnostic = true) =>
        overview.Flows
            .Where(f => includeDiagnostic || f.Kind == CriticalE2EFlowKind.Critical)
            .OrderBy(f => f.Kind).ThenBy(f => f.Module, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(flow =>
            {
                var (result, tone, detail) = Result(flow, !string.IsNullOrWhiteSpace(overview.Release.BuildId));
                var engine = overview.Attended.Status;
                var blocked = !flow.Enabled ? "This flow is disabled."
                    : !flow.Configured ? flow.ConfigurationProblem ?? "This flow cannot run as configured."
                    : !engine.Ready ? engine.Message
                    : null;
                var readiness = flow.Readiness;
                return new CriticalE2EFlowRow(flow.FlowId, flow.Module, flow.Name, flow.Kind, flow.StepCount, ExecutionLabel(flow.Mode),
                    flow.Enabled, flow.RequiredForRelease, flow.Configured ? null : flow.ConfigurationProblem,
                    flow.LastRunAt, result, tone, detail, blocked is null, blocked,
                    Outcome: flow.Outcome.Length > 0 ? flow.Outcome : "No final outcome", ActionSteps: flow.ActionSteps, Assertions: flow.Assertions,
                    TestData: readiness.TestDataStatus, Boundary: flow.BoundaryStatus, ModuleResolved: readiness.ModuleResolved,
                    ReleaseStatus: flow.Kind == CriticalE2EFlowKind.Critical && flow.RequiredForRelease ? readiness.ReleaseReady ? "Release-ready" : "Not release-ready" : null,
                    ReleaseBlocker: flow.RequiredForRelease ? readiness.Blockers.FirstOrDefault()?.Text : null, BoundaryText: flow.BoundaryText,
                    TestType: flow.TestType, Gate: GateView(flow.Gate));
            }).ToList();

    /// <summary>
    /// The outcome of the latest run — never configuration. Disabled lives in its own badge; a flow that has not run reads
    /// "Not run" whether it is enabled or not.
    /// </summary>
    private static (string Label, CriticalE2ETone Tone, string? Detail) Result(CriticalE2EFlowSummary flow, bool buildNamed)
    {
        if (flow.LastStatus == CriticalE2EStatus.NotRun) return ("Not run", CriticalE2ETone.Neutral, null);
        // A run of an earlier definition says nothing about this one until it runs again.
        if (flow.LastRunStale)
            return ("Review required", CriticalE2ETone.Warning, $"The flow changed after its last run ({StatusLabel(flow.LastStatus)}); run it again.");
        // "Pending" is about a named build. With none, the latest result is simply the latest result.
        if (buildNamed && !flow.LastResultMatchesRelease)
            return ("Pending", CriticalE2ETone.Warning, $"Last result was {flow.LastStatus} on build {flow.LastBuildId ?? "unknown"}"
                + (flow.LastBuildId is not null && flow.Readiness.ReleaseReady ? "." : " and is not release evidence."));
        return flow.LastStatus switch
        {
            // The run's own label: a diagnostic or browser-only pass never reads as a plain release pass.
            CriticalE2EStatus.Passed => (flow.LastResultLabel is { Length: > 0 } label && label != "Passed" ? label : "Passed", CriticalE2ETone.Good, null),
            CriticalE2EStatus.Inconclusive => ("Inconclusive", CriticalE2ETone.Warning, "Every action ran, but nothing concrete proved the outcome."),
            CriticalE2EStatus.Failed => ("Failed", CriticalE2ETone.Bad, null),
            CriticalE2EStatus.Blocked => ("Blocked", CriticalE2ETone.Warning, "A prerequisite was unavailable, so the flow did not finish."),
            CriticalE2EStatus.Cancelled => ("Cancelled", CriticalE2ETone.Neutral, null),
            _ => ("Running", CriticalE2ETone.Neutral, null),
        };
    }

    /// <summary>
    /// The global run action: attended regression over enabled critical browser flows (browser-only since 2026-12-04). Diagnostic flows are
    /// never part of a batch. No flows behind the action means no action.
    /// </summary>
    public static List<CriticalE2ERunAction> Actions(CriticalE2EOverview overview)
    {
        var count = overview.Flows.Count(f => f.Kind == CriticalE2EFlowKind.Critical && f.Enabled && f.Mode == CriticalE2EExecutionMode.CompanionBrowser);
        if (count == 0) return [];
        var engine = overview.Attended.Status;
        return [new CriticalE2ERunAction(CriticalE2EExecutionMode.CompanionBrowser, "Run attended regression", count, engine.Ready, engine.Ready ? null : engine.Message)];
    }

    /// <summary>
    /// What a pipeline can say about a flow it cannot run. An attended browser flow needs a person's signed-in browser, so
    /// a pipeline reporting it as failed would be reporting on its own limitation.
    /// </summary>
    public static string PipelineNote(CriticalE2EOverview overview) =>
        overview.Flows.Any(f => f.Enabled && f.RequiredForRelease && f.Kind == CriticalE2EFlowKind.Critical && f.Mode == CriticalE2EExecutionMode.CompanionBrowser)
            ? "Attended browser flows need a signed-in browser, so a pipeline reports them as pending attended validation rather than running them."
            : "";

    // ── Runs ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// History rows, newest first. A run is release evidence only when its flow is a required critical flow and it was
    /// recorded against the build currently named — the same match the backend uses for a named build. Smoke runs,
    /// runs without a build and runs of optional flows are never shown as evidence.
    /// Archived runs are hidden unless asked for, independently of the smoke/diagnostic switch; <paramref name="flowId"/>
    /// narrows the rows to one flow.
    /// </summary>
    public static List<CriticalE2EHistoryRow> History(CriticalE2EOverview overview, string? buildId, bool includeDiagnostic,
        bool includeArchived = false, string? flowId = null) =>
        AllHistory(overview, buildId, flowId)
            .Where(r => includeDiagnostic || r.Kind != CriticalE2EHistoryKind.Smoke)
            .Where(r => includeArchived || !r.Archived)
            .ToList();

    public static CriticalE2EHistoryCounts HistoryCounts(CriticalE2EOverview overview, string? buildId, bool includeDiagnostic,
        bool includeArchived, string? flowId = null)
    {
        var all = AllHistory(overview, buildId, flowId);
        return new(
            all.Count(r => !r.Archived && (includeDiagnostic || r.Kind != CriticalE2EHistoryKind.Smoke)),
            // Across all flows the backend's total counts archived runs beyond the ones it sent.
            string.IsNullOrWhiteSpace(flowId) ? Math.Max(overview.ArchivedRunCount, all.Count(r => r.Archived)) : all.Count(r => r.Archived),
            includeDiagnostic ? 0 : all.Count(r => r.Kind == CriticalE2EHistoryKind.Smoke && (includeArchived || !r.Archived)));
    }

    public static string HistoryHint(CriticalE2EHistoryCounts counts) =>
        $"{counts.Recent} recent {Plural(counts.Recent, "run", "runs")}"
        + (counts.Archived > 0 ? $" · {counts.Archived} archived" : "")
        + (counts.SmokeHidden > 0 ? $" · {counts.SmokeHidden} smoke/diagnostic hidden" : "");

    private static List<CriticalE2EHistoryRow> AllHistory(CriticalE2EOverview overview, string? buildId, string? flowId)
    {
        var flows = overview.Flows.ToDictionary(f => f.FlowId, StringComparer.Ordinal);
        var runs = overview.History.OrderByDescending(r => r.StartedAt).ToList();
        // Per flow: its latest run, and the run the release verdict reads for the named build. Neither is offered for archive.
        var kept = runs.GroupBy(r => r.FlowId).SelectMany(g =>
        {
            var ids = new List<string> { g.First().RunId };
            if (flows.TryGetValue(g.Key, out var f) && f.Enabled && f.RequiredForRelease && f.Kind == CriticalE2EFlowKind.Critical
                && g.FirstOrDefault(r => OnBuild(r, buildId)) is { } evidence)
                ids.Add(evidence.RunId);
            return ids;
        }).ToHashSet(StringComparer.Ordinal);

        return runs
            .Where(run => string.IsNullOrWhiteSpace(flowId) || run.FlowId == flowId)
            .Select(run =>
            {
                var kind = !flows.TryGetValue(run.FlowId, out var f) ? CriticalE2EHistoryKind.Removed
                    : f.Kind == CriticalE2EFlowKind.Diagnostic ? CriticalE2EHistoryKind.Smoke : CriticalE2EHistoryKind.Critical;
                // Release evidence is what the run recorded about itself (build bound, definition release-ready), on the build now named.
                var evidence = kind == CriticalE2EHistoryKind.Critical && run.RequiredForRelease && run.ReleaseEvidence && OnBuild(run, buildId);
                return new CriticalE2EHistoryRow(run, kind, evidence, run.Status == CriticalE2EStatus.Passed ? null : ShortProblem(run),
                    Archivable: kind != CriticalE2EHistoryKind.Removed && !run.Archived && !kept.Contains(run.RunId));
            })
            .ToList();
    }

    private static bool OnBuild(CriticalE2ERunResult run, string? buildId) =>
        !string.IsNullOrWhiteSpace(run.BuildId) && !string.IsNullOrWhiteSpace(buildId)
        && string.Equals(run.BuildId.Trim(), buildId.Trim(), StringComparison.OrdinalIgnoreCase);

    // ── Archive vs clear ──────────────────────────────────────────────────────────────────────────────────────────

    public const string ArchiveExplanation =
        "Archive hides old runs from this list and keeps them. Results, the latest run, coverage and release evidence do not change, and archived runs can be restored.";
    public const string ClearExplanation =
        "Clear permanently deletes this flow's runs. The flow itself is kept. Flows with build-linked release evidence cannot be cleared.";

    /// <summary>Would a clear in this scope remove release evidence? The backend refuses it; the dialog says so first.</summary>
    public static bool ClearBlocked(CriticalE2EHistoryPreview preview, bool includeArchived) =>
        (includeArchived ? preview.ReleaseEvidenceRuns : preview.ActiveReleaseEvidenceRuns) > 0;

    public static int ClearCount(CriticalE2EHistoryPreview preview, bool includeArchived) =>
        preview.ActiveRuns + (includeArchived ? preview.ArchivedRuns : 0);

    public static bool ClearConfirmed(string? typed) => string.Equals(typed?.Trim(), CriticalE2EHistoryPolicy.ClearConfirmation, StringComparison.Ordinal);

    public static string RunCount(int n) => $"{n} {Plural(n, "run", "runs")}";

    public static string KindLabel(CriticalE2EHistoryKind kind) => kind switch
    {
        CriticalE2EHistoryKind.Smoke => "Smoke",
        CriticalE2EHistoryKind.Removed => "Removed flow",
        _ => "Critical",
    };

    /// <summary>"Step 1 · Assert visible — No element matched the selector." One line; the full run has the rest.</summary>
    public static string? ShortProblem(CriticalE2ERunResult run)
    {
        var index = run.StepResults.FindIndex(s => s.Status is CriticalE2EStatus.Failed or CriticalE2EStatus.Blocked);
        if (index < 0) return run.FailureReason;
        var step = run.StepResults[index];
        var why = step.SanitizedError ?? run.FailureReason;
        return $"Step {index + 1} · {step.Description}" + (string.IsNullOrWhiteSpace(why) ? "" : $" — {why}");
    }

    /// <summary>The shared semantic status of a run outcome: Not run is neutral (not failed), Cancelled is its own neutral outcome (neither failed
    /// nor blocked), Blocked is danger, Inconclusive a warning.</summary>
    public static SemanticStatus Semantic(CriticalE2EStatus status) => status switch
    {
        CriticalE2EStatus.NotRun => SemanticStatus.NotRun,
        CriticalE2EStatus.Running => SemanticStatus.Assessing,
        CriticalE2EStatus.Passed => SemanticStatus.Verified,
        CriticalE2EStatus.Failed => SemanticStatus.Failed,
        CriticalE2EStatus.Blocked => SemanticStatus.Blocked,
        CriticalE2EStatus.Cancelled => SemanticStatus.Cancelled,
        CriticalE2EStatus.Inconclusive => SemanticStatus.Warning,
        _ => SemanticStatus.Unknown,
    };

    /// <summary>The page tone (e2e-tone-*) from the shared intent: one meaning per status across BirkNext.</summary>
    public static string Tone(CriticalE2EStatus status) => StatusVocabulary.Intent(Semantic(status)) switch
    {
        StatusIntent.Positive => "good",
        StatusIntent.Danger => "bad",
        StatusIntent.Warning => "warning",
        _ => "neutral",
    };

    public static string StatusLabel(CriticalE2EStatus status) => status switch
    {
        CriticalE2EStatus.NotRun => "Not run",
        _ => status.ToString(),
    };

    /// <summary>"Browser journey passed · downstream not verified by this flow", "Diagnostic pass" … — never "E2E passed" for a partial boundary.</summary>
    public static string RunLabel(CriticalE2ERunResult run) =>
        // A run recorded before runs carried their definition version keeps its plain status; it is never release evidence.
        run.FlowVersion == 0 ? StatusLabel(run.Status) : CriticalE2EReleaseRules.ResultLabel(run);

    /// <summary>Browser journey and downstream verification, said separately.</summary>
    public static (string Browser, string Downstream) Layers(CriticalE2ERunResult run) =>
        ($"{(run.Mode == CriticalE2EExecutionMode.CompanionBrowser ? "Browser journey" : "Integration flow")}: {StatusLabel(run.Status)}",
         $"Downstream integration: {run.DownstreamOutcome ?? "Not verified by this flow"}");

    public static string OutcomeKindLabel(CriticalE2EOutcomeKind kind) => kind switch
    {
        CriticalE2EOutcomeKind.UrlEquals => "Page path equals",
        CriticalE2EOutcomeKind.UrlContains => "Page path contains",
        CriticalE2EOutcomeKind.ElementVisible => "Element is visible",
        CriticalE2EOutcomeKind.ElementHidden => "Element is hidden",
        CriticalE2EOutcomeKind.TextEquals => "Text equals",
        CriticalE2EOutcomeKind.TextContains => "Text contains",
        CriticalE2EOutcomeKind.ValueEquals => "Value equals",
        CriticalE2EOutcomeKind.SuccessMessageVisible => "Success message is visible",
        CriticalE2EOutcomeKind.ListContains => "Table / list contains",
        _ => "Verified by an approved evidence provider",
    };

    public static bool OutcomeNeedsElement(CriticalE2EOutcomeKind kind) => kind is CriticalE2EOutcomeKind.ElementVisible or CriticalE2EOutcomeKind.ElementHidden
        or CriticalE2EOutcomeKind.TextEquals or CriticalE2EOutcomeKind.TextContains or CriticalE2EOutcomeKind.ValueEquals or CriticalE2EOutcomeKind.ListContains;

    public static bool OutcomeNeedsExpected(CriticalE2EOutcomeKind kind) => kind is not (CriticalE2EOutcomeKind.ElementVisible or CriticalE2EOutcomeKind.ElementHidden or CriticalE2EOutcomeKind.ProviderVerified);

    public static string FlowSourceLabel(CriticalE2EFlowSource source) => source switch
    {
        CriticalE2EFlowSource.BrowserDiscovery => "Browser Discovery",
        CriticalE2EFlowSource.ObservedJourney => "Observed journey",
        CriticalE2EFlowSource.RequirementDriven => "Requirement-driven",
        CriticalE2EFlowSource.Imported => "Imported",
        _ => "Manual",
    };

    /// <summary>
    /// What the editor can tell about mapped central Test Data from the catalog summaries it holds (no values): unmapped
    /// placeholders, unknown aliases, not approved, wrong type. The backend re-checks everything (scope, value availability) at run time.
    /// </summary>
    public static List<string> TestDataIssues(CriticalE2EFlowDefinition flow, IReadOnlyList<string> placeholders, IReadOnlyList<TestDataAssetSummary> assets)
    {
        var byAlias = assets.GroupBy(a => a.Alias, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var issues = new List<string>();
        string? Problem(string alias, TestDataDataType? type) =>
            !byAlias.TryGetValue(alias, out var asset) ? $"Test Data review required: {alias} no longer exists in Test Data."
            : asset.Approval != TestDataApproval.Approved ? $"Test Data review required: {alias} is {asset.Approval.ToString().ToLowerInvariant()}."
            : type is { } t && TestDataDataTypes.Of(asset) != t ? $"Test Data review required: {alias} is {TestDataDataTypes.Label(TestDataDataTypes.Of(asset))}, but the mapping needs {TestDataDataTypes.Label(t)}."
            : null;
        foreach (var mapping in flow.DataMappings ?? [])
        {
            if (mapping.AssetAliases.Count == 0) { issues.Add($"Test Data missing for ${{data:{mapping.Variable}}} ({mapping.Target})."); continue; }
            issues.AddRange(mapping.AssetAliases.Select(a => Problem(a, mapping.DataType)).OfType<string>());
        }
        issues.AddRange((flow.TestDataAliases ?? []).Select(a => Problem(a, null)).OfType<string>().Where(p => !issues.Contains(p)));
        issues.AddRange(placeholders.Where(v => !(flow.DataMappings ?? []).Any(m => m.Variable == v)).Select(v => $"Test Data missing for ${{data:{v}}} (no Test Data asset is mapped)."));
        return issues;
    }

    /// <summary>Approved assets first (the default choice); the rest only when the reader asks for them.</summary>
    public static List<TestDataAssetSummary> CompatibleAssets(IReadOnlyList<TestDataAssetSummary> assets, string? environment, bool includeUnapproved) =>
        [.. assets.Where(a => includeUnapproved || a.Approval == TestDataApproval.Approved)
            .Where(a => a.Environment is null || environment is null || string.Equals(a.Environment, environment, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Approval != TestDataApproval.Approved).ThenBy(a => a.Alias, StringComparer.Ordinal)];

    public static string AssetLine(TestDataAssetSummary asset) =>
        $"{TestDataDataTypes.Label(TestDataDataTypes.Of(asset))} · {asset.Approval} · {asset.Environment ?? "Shared"} · {asset.Source}";

    public static string StepGlyph(CriticalE2EStatus status) => status switch
    {
        CriticalE2EStatus.Passed => "✓",
        CriticalE2EStatus.Failed => "✗",
        CriticalE2EStatus.Blocked => "!",
        CriticalE2EStatus.Running => "→",
        _ => "○",
    };

    /// <summary>"5 steps · 5 passed · 0 failed · 0 blocked".</summary>
    public static string StepCounts(CriticalE2ERunResult run) =>
        $"{run.TotalSteps} {Plural(run.TotalSteps, "step", "steps")} · {run.PassedSteps} passed · " +
        $"{run.StepResults.Count(s => s.Status == CriticalE2EStatus.Failed)} failed · " +
        $"{run.StepResults.Count(s => s.Status is CriticalE2EStatus.Blocked or CriticalE2EStatus.Cancelled)} blocked";

    /// <summary>The step that decided the outcome, said the way a tester reads it. Failed and Blocked stay different words.</summary>
    public static string? FirstProblem(CriticalE2ERunResult run)
    {
        var index = run.StepResults.FindIndex(s => s.Status is CriticalE2EStatus.Failed or CriticalE2EStatus.Blocked);
        if (index < 0) return run.FailureReason;
        var step = run.StepResults[index];
        var verb = step.Status == CriticalE2EStatus.Failed ? "failed" : "blocked";
        return $"Step {index + 1} {verb}: {step.Description}. {step.SanitizedError ?? run.FailureReason ?? ""}".Trim();
    }

    /// <summary>Invariant, so an English page never reads "4,2 s" on a Norwegian machine.</summary>
    public static string Duration(double ms) => ms < 1000
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ms:0} ms")
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{ms / 1000:0.0} s");

    /// <summary>One line per run, for places with no room for the table.</summary>
    public static string Line(CriticalE2ERunResult run) =>
        $"{run.FlowName} · {ExecutionLabel(run.Mode)} · {StatusLabel(run.Status)} · {run.PassedSteps}/{run.TotalSteps} steps · {Duration(run.DurationMs)}";

    // ── Targets and picking ───────────────────────────────────────────────────────────────────────────────────────

    public static string StrategyLabel(CompanionSelectorKind kind) => kind switch
    {
        CompanionSelectorKind.TestId => "Test id",
        CompanionSelectorKind.Role => "Role + name",
        CompanionSelectorKind.Label => "Label",
        CompanionSelectorKind.Text => "Text",
        _ => "CSS (structural)",
    };

    public static string RoleTitle(string? role) => (role ?? "").ToLowerInvariant() switch
    {
        "button" => "Button",
        "textbox" => "Input",
        "link" => "Link",
        "listitem" => "List item",
        "combobox" => "Dropdown",
        "checkbox" => "Checkbox",
        "heading" => "Heading",
        "row" => "Row",
        "cell" => "Cell",
        "tab" => "Tab",
        "menuitem" => "Menu item",
        "status" => "Status",
        "" => "Element",
        var other => char.ToUpperInvariant(other[0]) + other[1..],
    };

    private static string TagTitle(string tag) => tag switch
    {
        "input" or "textarea" => "Input",
        "select" => "Dropdown",
        "a" => "Link",
        "button" => "Button",
        _ => "Element",
    };

    /// <summary>
    /// The identity a person recognises — "Button — Opprett ny rolle" — from a stored selector. A CSS path is never shown as
    /// the identity; it is marked fragile instead.
    /// </summary>
    public static CriticalE2ETargetView Target(CompanionSelector? selector)
    {
        if (selector is null || (string.IsNullOrWhiteSpace(selector.Value) && string.IsNullOrWhiteSpace(selector.Role)))
            return new("No element selected", "", false);
        return selector.Kind switch
        {
            CompanionSelectorKind.TestId => new($"Element with test id “{selector.Value}”", StrategyLabel(selector.Kind), false),
            CompanionSelectorKind.Role => new($"{RoleTitle(selector.Role)}{(string.IsNullOrWhiteSpace(selector.Name) ? "" : $" — {selector.Name}")}", StrategyLabel(selector.Kind), false),
            CompanionSelectorKind.Label => new($"Input — {selector.Value}", StrategyLabel(selector.Kind), false),
            CompanionSelectorKind.Text => new($"“{selector.Value}”", StrategyLabel(selector.Kind), false),
            _ => new("Element at a structural CSS path", StrategyLabel(selector.Kind), true),
        };
    }

    /// <summary>The identity of a just-picked element, from its descriptor rather than from the selector.</summary>
    public static string Identity(CompanionElementDescriptor element)
    {
        var kind = element.Role is { Length: > 0 } role ? RoleTitle(role) : TagTitle(element.TagName);
        var name = element.AccessibleName ?? element.Label;
        return string.IsNullOrWhiteSpace(name) ? kind : $"{kind} — {name}";
    }

    /// <summary>
    /// Why a picked element could not be stored. Several matches is an ambiguity the tester can act on; no match at all
    /// means nothing identifies the element.
    /// </summary>
    public static string NoSelectorReason(CompanionElementDescriptor element)
    {
        var ambiguous = element.Candidates.Where(c => c.MatchCount > 1).Select(c => c.MatchCount).DefaultIfEmpty(0).Min();
        return ambiguous > 1
            ? $"{ambiguous} matching elements were found. Choose a more specific element or selector. No action was performed."
            : "No selector identifies this element uniquely. Ask for a data-testid on it, or choose another element. No action was performed.";
    }

    /// <summary>
    /// One line about a picked element: what it is, the selector stored (or why none was), and any state that would make
    /// the step fail as written. Identity only — the descriptor never carries a field value.
    /// </summary>
    public static string PickSummary(CompanionElementDescriptor element)
    {
        var what = $"{element.TagName}{(string.IsNullOrWhiteSpace(element.AccessibleName) ? "" : $" “{element.AccessibleName}”")}"
            + (string.IsNullOrWhiteSpace(element.Label) ? "" : $" (label “{element.Label}”)");
        var alternatives = element.Candidates.Count(c => c.Unique) - (element.Recommended is null ? 0 : 1);
        var selector = element.Recommended is { } r
            ? $"Stored {r.Describe()} — unique on {element.PageRoute}" + (alternatives > 0 ? $"; {alternatives} other unique selector{(alternatives == 1 ? "" : "s")} available." : ".")
            : $"No selector identifies it uniquely on {element.PageRoute}; nothing was stored. Ask for a data-testid on this element or pick another one.";
        var state = !element.Visible ? " It is currently hidden." : !element.Enabled ? " It is currently disabled." : "";
        return $"Picked {what}. {selector}{state}";
    }

    private static string Plural(int n, string one, string many) => n == 1 ? one : many;
}
