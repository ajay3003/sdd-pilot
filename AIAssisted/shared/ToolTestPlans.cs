namespace BirkNext.TestPlanning;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-11 (user: «create same type of Automated testplan tab as you did in AQR.. All testplans tagged automatisert og ytelse … should be visible
// there. Maybe we can create shared engine … Testplans should follow status from testplans page — like arkivert osv»): ONE rule for «the testplans
// a tool runs automatically». A case belongs to a tool when its «Verktøy» names the tool (written, or implied — CaseTools) or, for a tool that
// stands for a Testtype (Performance → Ytelse, Accessibility → Universell utforming), when its Testtype is that type. It is automated when its
// Utførelse is Automatisert or its testplan is tagged Automatisert in Testplaner. A plan is listed when it has such a case, or when it is tagged
// Automatisert with the tool. API Quality Review uses the same Active/UsesTool rules (ApiTestPlans, ApiReviewCaseChecks; user 2026-12-11: «We
// should have common rules engine») and adds only what is API-specific (the request a case carries). Every list follows the plan's lifecycle the
// same way (backend ProjectPlanRowsAsync: archived listed and disabled, deleted not listed). Pure logic: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>One case of a tool's automated testplan.</summary>
/// <param name="Detail">What the case checks, short (a performance case's load and target, else its expected result).</param>
public sealed record ToolTestCaseView(string CaseId, string StableId, string Title, TestCaseType Type, TestExecutionMethod Execution, IReadOnlyList<string> Tools, string? Detail)
{
    /// <summary>The latest result recorded on the case in the plan's current round (any tool or tester), or null.</summary>
    public ScenarioExecutionEvent? Recorded { get; init; }
    /// <summary>The case's own words about load and targets (performance details, steps and expected results), for the page to read the figures
    /// of a Performance Test Review definition from (rate, total, a response-time target); null when the case states none.</summary>
    public string? LoadText { get; init; }
}

/// <summary>A testplan with cases a tool runs automatically. <see cref="Archived"/>: archived in Testplaner (listed, never run, until restored).</summary>
/// <param name="Kind">The plan's workspace tag (Manual / Technical …), so a link opens it in its own workspace.</param>
public sealed record ToolTestPlanView(Guid PlanId, string PlanName, string? SeedKey, bool Archived, bool PlanAutomated, IReadOnlyList<string> PlanTools, int CaseCount,
    IReadOnlyList<ToolTestCaseView> Cases, string? Kind = null);

public static class ToolTestPlans
{
    /// <summary>The Testtype a tool stands for (a case of that type belongs to the tool even without «Verktøy»); null for the other tools.</summary>
    public static TestCaseType? TypeOf(string tool) => tool switch
    {
        CaseTools.Performance => TestCaseType.Performance,
        CaseTools.Accessibility => TestCaseType.Accessibility,
        CaseTools.FrontendQualityReview => TestCaseType.Accessibility,
        _ => null,
    };

    /// <summary>2026-12-11: the names that count as the tool — Frontend Quality Review also answers to the older «Accessibility».</summary>
    public static IReadOnlyList<string> Aliases(string tool) => tool switch
    {
        CaseTools.FrontendQualityReview => [CaseTools.FrontendQualityReview, CaseTools.Accessibility],
        _ => [tool],
    };

    /// <summary>The case is in use (not excluded and not replaced).</summary>
    public static bool Active(TestCaseDraft c) => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded);

    /// <summary>The case belongs to the tool: its Verktøy names it, or its Testtype is the tool's type.</summary>
    public static bool UsesTool(TestCaseDraft c, string tool) =>
        Aliases(tool).Any(name => CaseTools.Uses(c.Edits, name, c.EffectiveSteps)) || TypeOf(tool) is { } type && c.EffectiveType == type;

    /// <summary>The plan is tagged Automatisert in Testplaner with the tool among its tools.</summary>
    public static bool PlanTagged(TestPlanDraft plan, string tool) =>
        plan.Automation is { Automated: true } a && Aliases(tool).Any(name => a.Tools.Contains(name, StringComparer.OrdinalIgnoreCase));

    /// <summary>The case is run automatically by the tool: its Utførelse is Automatisert, or its plan is tagged Automatisert with the tool
    /// (a plan tagged Automatisert for another tool does not make its manual cases this tool's).</summary>
    public static bool Automated(TestPlanDraft plan, TestCaseDraft c, string tool) =>
        c.EffectiveExecutionMethod == TestExecutionMethod.Automated || PlanTagged(plan, tool);

    /// <summary>The plan's cases the tool runs automatically: active, the tool's, automated. A plan tagged Automatisert with the tool that has no
    /// case of the tool's type lists its active cases (the whole plan is the tool's).</summary>
    public static IReadOnlyList<TestCaseDraft> Cases(TestPlanDraft plan, string tool)
    {
        var own = plan.Cases.Where(c => Active(c) && UsesTool(c, tool) && Automated(plan, c, tool)).ToList();
        return own.Count == 0 && PlanTagged(plan, tool) ? [.. plan.Cases.Where(Active)] : own;
    }

    /// <summary>The plan as the tool's automated testplan, or null when it has nothing for the tool.</summary>
    /// <param name="plan">The testplan.</param>
    /// <param name="tool">A «Verktøy» name (CaseTools).</param>
    /// <param name="archived">Archived in Testplaner.</param>
    /// <param name="recorded">The latest result recorded on a case in the plan's current round (the backend reads the rounds).</param>
    public static ToolTestPlanView? View(TestPlanDraft plan, string tool, bool archived, Func<TestCaseDraft, ScenarioExecutionEvent?>? recorded = null)
    {
        var cases = Cases(plan, tool);
        if (cases.Count == 0 && !PlanTagged(plan, tool)) return null;
        return new(plan.Id, plan.PlanName, plan.SeedKey, archived, plan.Automation is { Automated: true }, plan.Automation?.Tools ?? [], plan.Cases.Count(Active),
            [.. cases.Select(c => new ToolTestCaseView(c.Source.ScenarioId, c.Edits.TemplateValues?.GetValueOrDefault("Fast test-ID") ?? "", c.EffectiveTitle,
                c.EffectiveType, c.EffectiveExecutionMethod, CaseTools.Effective(c.Edits, c.EffectiveSteps), Detail(c))
            {
                Recorded = recorded?.Invoke(c),
                LoadText = LoadText(c),
            })], plan.Kind?.ToString());
    }

    private static string? LoadText(TestCaseDraft c)
    {
        var p = c.Edits.Performance;
        var parts = new[] { p?.Workload, p?.ArrivalRate, p?.Concurrency, p?.Measurements, p?.AcceptanceCriteria }
            .Concat(c.EffectiveSteps).Concat(c.EffectiveStepExpected).Append(c.Edits.ExpectedResult)
            .Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!.Trim()).ToList();
        return parts.Count == 0 ? null : string.Join('\n', parts);
    }

    private static string? Detail(TestCaseDraft c)
    {
        var expected = c.Edits.Performance?.AcceptanceCriteria ?? c.EffectiveStepExpected.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e)) ?? c.Edits.ExpectedResult;
        return string.IsNullOrWhiteSpace(expected) ? null : expected.Trim().Length > 160 ? expected.Trim()[..159] + "…" : expected.Trim();
    }
}

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-11 (user: «We should have common rules engine»): a review's verdict on a testplan case that names its checks — the shape every
// «checked by» tool shares (Pipeline Review; API Quality Review keeps its own richer type). Only Passed and Failed are recorded in the testplan.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum ReviewCaseVerdictKind { Passed, Failed, PartlyChecked, NotChecked }

/// <summary>What one target (an API, a pipeline) showed for one check the case names.</summary>
public sealed record ReviewCaseLine(string Target, string Check, string Result, string Detail);

public sealed record ReviewCaseVerdict(ReviewCaseVerdictKind Kind, string Summary, IReadOnlyList<ReviewCaseLine> Lines)
{
    public ScenarioExecutionStatus? Recorded => Kind switch
    {
        ReviewCaseVerdictKind.Passed => ScenarioExecutionStatus.Passed,
        ReviewCaseVerdictKind.Failed => ScenarioExecutionStatus.Failed,
        _ => null,
    };
}

/// <summary>What a write-back did for one case.</summary>
public sealed record ReviewCaseWrite(Guid PlanId, string PlanName, string CaseId, string CaseTitle, ReviewCaseVerdictKind Verdict, bool Recorded, string Note);

/// <summary>2026-12-11 (user: «see nothing happens after analysing in automated ones»): Frontend Quality Review's verdict on one automated testplan
/// case, judged in the browser from the latest run for the active Target Environment (the review's report lives in the browser).</summary>
public sealed record FrontendQualityCaseVerdict(string CaseId, ReviewCaseVerdictKind Kind, string Summary, List<ReviewCaseLine> Lines);

/// <summary>«Record in testplan» from Frontend Quality Review: the verdicts of one run (<paramref name="RunId"/> makes it idempotent) on the
/// project's active plans. Only Passed and Failed are written; archived plans never.</summary>
public sealed record FrontendQualityRecordRequest(string ProjectKey, string RunId, string? Environment, List<FrontendQualityCaseVerdict> Cases);

/// <summary>D4 (2026-12-12): the tools that run a testplan case in the browser and save it through the plan's own «record result» endpoint. A result
/// they send with <see cref="RecordScenarioResultRequest.RunBy"/> = their name is recorded as run by that tool («kjørt av Performance Test Review»),
/// like the server-side write-backs of API Quality Review, Frontend Quality Review and Pipeline Review; any other name is ignored (the signed-in user).</summary>
public static class BrowserToolRunners
{
    public const string PerformanceTestReview = "Performance Test Review";

    /// <summary>The allow-list: only these names may be claimed by a client through the record-result endpoint.</summary>
    public static readonly IReadOnlyList<string> All = [PerformanceTestReview];

    /// <summary>2026-12-13: the tool a result is by when <paramref name="runBy"/> names an allowed browser tool (exact name), else null — a manual
    /// registration by the signed-in user. Decides both who the result is by and its <see cref="ScenarioExecutionEvent.Origin"/>.</summary>
    public static string? Tool(string? runBy) => All.FirstOrDefault(t => string.Equals(runBy, t, StringComparison.Ordinal));

    public static string Actor(string? runBy, string user) => Tool(runBy) ?? user;
}

public static class FrontendQualityCaseChecks
{
    /// <summary>Who a recorded result is by.</summary>
    public const string By = "Frontend Quality Review";
    /// <summary>Evidence marker of one run: a case gets one result per run.</summary>
    public const string RunMarker = "fqr-run:";
}
