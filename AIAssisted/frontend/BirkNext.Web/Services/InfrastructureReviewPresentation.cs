using BirkNext.InfrastructureReview;
using BirkNext.Readiness;
using BirkNext.TestPlanning;
using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14: Infrastructure Review's page logic, kept out of the razor file so it is unit-tested: the views, readiness facts (the shared engine
/// decides the state; never greener than the details: an attention finding is a limit, «Not stated in Terraform» a limit, never a pass), what the
/// page sends as Target Environments (production and unknown ones never leave the browser), outcome colours and testplan helpers.
/// </summary>
public static class InfrastructureReviewPresentation
{
    public const string Route = InfrastructureReviewNames.Route;
    public const string OverviewView = "overview", EnvironmentsView = "environments", ChecksView = "checks", TestplanView = "testplan";
    public const string FeatureVisibilityHref = "/admin/system-settings?section=feature-visibility";
    public const string SourceInfrastructureHref = "/source-analysis?area=quality-evidence&view=infrastructure";
    public const string TargetEnvironmentsHref = "/admin/system-settings?section=target-environments";
    public const string AllEnvironments = "all";

    public static IReadOnlyList<Tabs.TabItem> Views(int environments, int attention) =>
    [
        new(OverviewView, "Overview", IconName.PieChart, Href: Route, Tip: "Readiness and a count per check."),
        new(EnvironmentsView, "Environments", IconName.Globe, Count: environments > 0 ? environments : null, Href: $"{Route}?view={EnvironmentsView}",
            Tip: "QA, TT02 and the other test environments Terraform declares, with the Target Environment each matches. Production is never shown."),
        new(ChecksView, "Checks", IconName.ShieldCheckmark, Count: attention > 0 ? attention : null, Href: $"{Route}?view={ChecksView}",
            Tip: "Every check with the file and line it was read from, what it means and what to do."),
        new(TestplanView, "Testplan", IconName.ClipboardCheckmark, Href: $"{Route}?view={TestplanView}", Tip: $"«{InfrastructureReviewNames.SmokePlanName}»: the cases a tester runs in QA."),
    ];

    public static string View(string? value) => value is EnvironmentsView or ChecksView or TestplanView ? value : OverviewView;

    // ── Target Environments → request ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What the page sends: only Target Environments of a reviewed kind (QA, Test, Development). Production, RC, Local and Custom never
    /// leave the browser; the backend applies the same rule again.</summary>
    public static IReadOnlyList<InfraTargetInput> Targets(IEnumerable<FrontendAnalysisProfile> profiles) =>
    [
        .. profiles.Where(p => p.Id.Length > 0)
            .Select(p => new InfraTargetInput(p.Id, p.Name, p.EnvironmentType.ToString(), Blank(p.TargetUrl), Blank(p.RestBaseUrl), Blank(p.HealthEndpoint)))
            .Where(t => InfrastructureReviewRules.TargetKind(t) is not null),
    ];

    /// <summary>How many Target Environments were left out (production and the kinds Infrastructure Review does not review).</summary>
    public static int NotSent(IEnumerable<FrontendAnalysisProfile> profiles) => profiles.Count(p => p.Id.Length > 0) - Targets(profiles).Count;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ── Readiness ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static ReadinessReport Readiness(bool loaded, InfraReviewSources sources, InfraReviewResult? review, string? error, int targets, DateTimeOffset? checkedAt)
    {
        if (!loaded) return ReadinessReport.Checking("Reading the Terraform from the stored source snapshot (no calls).");
        var facts = new List<ReadinessFact>();
        var analyse = new ReadinessFix("Open Source Analysis", SourceInfrastructureHref);
        if (!sources.SourceAnalysisEnabled)
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "Source Analysis is turned off", fix: new("Open System Settings", FeatureVisibilityHref)));
        else if (error is { Length: > 0 }) facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, error));
        else if (review is null || sources.Snapshots.Count == 0)
            facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "No imported source", "import the project that holds the Terraform", new("Open Prosjektkilder", "/project-import")));
        else switch (review.State)
        {
            case InfraReviewStates.NoTerraform:
                facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Infrastructure, "No Terraform for QA or TT02 in this source", review.StateReason, analyse));
                break;
            case InfraReviewStates.NeedsReanalysis:
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Freshness, "The source was analysed before Infrastructure Review", review.StateReason, analyse));
                break;
            case InfraReviewStates.NoSource:
                facts.Add(ReadinessFacts.RequiredMissing(ReadinessAreas.Sources, "No imported source", review.StateReason, new("Open Prosjektkilder", "/project-import")));
                break;
            default:
                if (!review.Environments.Any(e => e.Kind == "QA"))
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Scope, "Terraform declares no QA environment", "the smoke test runs in QA; see Environments"));
                if (targets == 0)
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Target, "No QA or test Target Environment to compare with", "addresses are not compared",
                        new("Open Target Environments", TargetEnvironmentsHref)));
                var attention = review.Count(InfraOutcome.Attention);
                if (attention > 0)
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Configuration, $"{Plural(attention, "finding")} need attention", "see Checks"));
                var limits = review.Count(InfraOutcome.Limit);
                if (limits > 0)
                    facts.Add(ReadinessFact.Limit(ReadinessAreas.Evidence, $"{Plural(limits, "fact")} not stated or not comparable", "a limit, not a pass: see Checks"));
                if (review.ProductionHidden > 0 || review.HiddenEnvironments > 0)
                    facts.Add(ReadinessFact.Info(ReadinessAreas.Scope, "Production and unknown environments are not shown", "they are removed before the checks run"));
                break;
        }
        var ready = review is { State: InfraReviewStates.Reviewed } r
            ? $"Ready: {Plural(r.Environments.Count, "environment")} read from {r.ArchiveName}; every check is backed by Terraform." : "Ready.";
        return ReadinessReport.Evaluate(facts, new(Ready: ready), checkedAt);
    }

    public static string? Latest(InfraReviewResult? review) => review?.AnalyzedAt is { } at
        ? $"Source analysis {at.ToLocalTime():dd.MM.yyyy HH:mm} · {review.ArchiveName} (read on every open; nothing is called)" : null;

    // ── Outcomes ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static CheckState State(InfraOutcome outcome) => outcome switch
    {
        InfraOutcome.Ok => CheckState.Passed,
        InfraOutcome.Attention => CheckState.Warning,
        InfraOutcome.Limit => CheckState.NotRun,
        _ => CheckState.Info,
    };

    public static string Tip(InfraOutcome outcome) => outcome switch
    {
        InfraOutcome.Ok => "Terraform states it, and it is what a test environment needs.",
        InfraOutcome.Attention => "Worth a look before the smoke test; not proof of a fault.",
        InfraOutcome.Limit => "Not stated or not comparable: a limit, never a pass.",
        _ => "For information.",
    };

    /// <summary>A check's overall state: never greener than its rows (an attention row makes it a warning, a limit row keeps it from passing).</summary>
    public static CheckState CheckStateOf(IReadOnlyList<InfraFinding> findings) =>
        findings.Count == 0 ? CheckState.NotRun
        : findings.Any(f => f.Outcome == InfraOutcome.Attention) ? CheckState.Warning
        : findings.Any(f => f.Outcome == InfraOutcome.Limit) ? CheckState.NotRun
        : findings.All(f => f.Outcome == InfraOutcome.Info) ? CheckState.Info : CheckState.Passed;

    public static string CheckText(IReadOnlyList<InfraFinding> findings) => CheckStateOf(findings) switch
    {
        CheckState.Warning => "Attention",
        CheckState.Passed => "Stated",
        CheckState.Info => "Info",
        _ => findings.Count == 0 ? "Nothing to check" : "Limits",
    };

    public static IReadOnlyList<StatusCount> Counts(InfraReviewResult review) =>
    [
        new($"{review.Count(InfraOutcome.Ok)} stated", CheckState.Passed, "Terraform states it", "ir-count-ok"),
        new($"{review.Count(InfraOutcome.Attention)} attention", CheckState.Warning, "Worth a look before the smoke test", "ir-count-attention"),
        new($"{review.Count(InfraOutcome.Limit)} limits", CheckState.NotRun, "Not stated or not comparable: never a pass", "ir-count-limit"),
        new($"{review.Count(InfraOutcome.Info)} info", CheckState.Info, "For information", "ir-count-info"),
    ];

    public static CheckState OverallState(InfraReviewResult review) =>
        review.Count(InfraOutcome.Attention) > 0 ? CheckState.Warning : review.Count(InfraOutcome.Limit) > 0 ? CheckState.NotRun
        : review.Count(InfraOutcome.Ok) > 0 ? CheckState.Passed : CheckState.NotRun;

    /// <summary>The findings of one check in one environment (<see cref="AllEnvironments"/> = all), attention first.</summary>
    public static IReadOnlyList<InfraFinding> Findings(InfraReviewResult review, InfraCheck check, string environment) =>
    [
        .. review.Findings.Where(f => f.Check == check && (environment == AllEnvironments || f.Environments.Count == 0 || f.In(environment)))
            .OrderBy(f => f.Outcome switch { InfraOutcome.Attention => 0, InfraOutcome.Limit => 1, InfraOutcome.Ok => 2, _ => 3 })
            .ThenBy(f => f.Subject, StringComparer.OrdinalIgnoreCase),
    ];

    public static string EnvironmentsText(InfraFinding f) => f.Environments.Count == 0 ? InfrastructureReviewNames.NotTied : string.Join(", ", f.Environments);

    /// <summary>The plain explanation and what to do, on the row's detail line.</summary>
    public static string DetailText(InfraFinding f) => $"{f.Explanation} What to do: {f.WhatToDo}";

    public static string? ValuesText(InfraFinding f)
    {
        var parts = new List<string>();
        if (f.Configured is { Length: > 0 } c) parts.Add($"Target Environment: {c}");
        if (f.Declared.Count > 0) parts.Add($"Terraform: {string.Join(", ", f.Declared)}");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    // ── Testplan ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static string PlanHref(InfraPlanView plan, string? caseId = null) =>
        $"{(plan.Kind is "Manual" ? ManualTestingPresentation.PlanRoute : TechnicalTestingPresentation.PlanRoute)}?draft={plan.PlanId}"
        + (caseId is null ? "" : $"&case={Uri.EscapeDataString(caseId)}");

    public static string RecordedText(InfraPlanCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "Passed",
        ScenarioExecutionStatus.Failed => "Failed",
        ScenarioExecutionStatus.Blocked => "Blocked",
        null => "Not run yet",
        _ => c.Recorded.Status.ToString(),
    };

    public static CheckState RecordedState(InfraPlanCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => CheckState.Passed,
        ScenarioExecutionStatus.Failed => CheckState.Failed,
        ScenarioExecutionStatus.Blocked => CheckState.Warning,
        _ => CheckState.NotRun,
    };

    public static string RecordedTip(InfraPlanCaseView c) => c.Recorded is { } r
        ? $"Recorded {r.At.ToLocalTime():dd.MM.yyyy HH:mm} by {r.By}{(r.Environment is { Length: > 0 } e ? $" ({e})" : "")}"
        : "The testplan holds no result for this case in its current round. Run it in QA from the testplan.";

    public static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";
}
