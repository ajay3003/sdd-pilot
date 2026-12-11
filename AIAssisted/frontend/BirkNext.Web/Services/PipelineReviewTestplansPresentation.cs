using BirkNext.TestPlanning;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-11: Pipeline Review → Testplans (<see cref="PipelineReviewCaseChecks"/>, the shared rule) — texts, colours, filter and links. English,
/// like Pipeline Review.
/// </summary>
public static class PipelineReviewTestplansPresentation
{
    /// <summary>The page view id (<c>?view=testplans</c>).</summary>
    public const string ViewId = "testplans";
    public const int PageSize = 10;

    public static string RecordedText(PipelineReviewCheckedCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "Passed",
        ScenarioExecutionStatus.Failed => "Failed",
        ScenarioExecutionStatus.Blocked => "Blocked",
        _ => "Not recorded yet",
    };

    public static string RecordedKey(PipelineReviewCheckedCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "passed",
        ScenarioExecutionStatus.Failed => "failed",
        null => "none",
        _ => "other",
    };

    public static UiColor RecordedColor(PipelineReviewCheckedCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => UiColor.Success,
        ScenarioExecutionStatus.Failed => UiColor.Danger,
        ScenarioExecutionStatus.Blocked => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    public static string RecordedTip(PipelineReviewCheckedCaseView c) => c.Recorded is { } r
        ? $"Recorded {r.At.ToLocalTime():dd.MM.yyyy HH:mm} by {r.By}{(r.Environment is { Length: > 0 } e ? $" ({e})" : "")}"
        : "The testplan holds no result for this case in its current round.";

    public static string NowKey(PipelineReviewCheckedCaseView c) => c.Now?.Kind switch
    {
        ReviewCaseVerdictKind.Passed => "passed",
        ReviewCaseVerdictKind.Failed => "failed",
        ReviewCaseVerdictKind.PartlyChecked => "partly",
        ReviewCaseVerdictKind.NotChecked => "not-checked",
        _ => "none",
    };

    public static string NowText(ReviewCaseVerdictKind kind) => kind switch
    {
        ReviewCaseVerdictKind.Passed => "Configured",
        ReviewCaseVerdictKind.Failed => "Fails",
        ReviewCaseVerdictKind.PartlyChecked => "Partly checked",
        _ => "Nothing to judge",
    };

    /// <summary>2026-12-11 (user: «Remember to add tooltips when needed»): what each «now» tag means, in one sentence.</summary>
    public static string NowTip(ReviewCaseVerdictKind kind) => kind switch
    {
        ReviewCaseVerdictKind.Passed => "Configured: every check the case names is set up as required in the shown pipeline source.",
        ReviewCaseVerdictKind.Failed => "Fails: a check the case names is missing or set up wrongly in the shown pipeline source.",
        ReviewCaseVerdictKind.PartlyChecked => "Partly checked: some named checks could be judged from the source, others could not.",
        _ => "Nothing to judge: the shown snapshot has nothing the named checks apply to (for example no QA or production stage).",
    };

    public static UiColor NowColor(ReviewCaseVerdictKind kind) => kind switch
    {
        ReviewCaseVerdictKind.Passed => UiColor.Success,
        ReviewCaseVerdictKind.Failed => UiColor.Danger,
        ReviewCaseVerdictKind.PartlyChecked => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    /// <summary>Where the plan opens: its own workspace's «Planlegg og klargjør».</summary>
    public static string PlanHref(PipelineReviewCheckedPlanView plan, string? caseId = null) =>
        $"{(plan.Kind is "Technical" or "Both" ? TechnicalTestingPresentation.PlanRoute : ManualTestingPresentation.PlanRoute)}?draft={plan.PlanId}"
        + (caseId is null ? "" : $"&case={Uri.EscapeDataString(caseId)}");

    /// <summary>What «Record in testplans» did, in one line.</summary>
    public static string RecordSummary(IReadOnlyList<ReviewCaseWrite> writes)
    {
        var recorded = writes.Where(w => w.Recorded).ToList();
        var already = writes.Count(w => !w.Recorded && w.Note.StartsWith("Already recorded", StringComparison.Ordinal));
        var open = writes.Count(w => !w.Recorded && w.Verdict is ReviewCaseVerdictKind.PartlyChecked or ReviewCaseVerdictKind.NotChecked);
        if (writes.Count == 0) return "No active testplan has a case that names a Pipeline Review check.";
        var parts = new List<string>();
        if (recorded.Count > 0)
            parts.Add($"Recorded {recorded.Count} {(recorded.Count == 1 ? "result" : "results")}: {recorded.Count(w => w.Verdict == ReviewCaseVerdictKind.Passed)} passed, {recorded.Count(w => w.Verdict == ReviewCaseVerdictKind.Failed)} failed");
        if (already > 0) parts.Add($"{already} already recorded from this snapshot");
        if (open > 0) parts.Add($"{open} not recorded (partly checked or nothing to judge)");
        return string.Join("; ", parts) + ".";
    }

    /// <summary>The plans the search and filter show; archived plans last.</summary>
    public static List<PipelineReviewCheckedPlanView> Filter(IEnumerable<PipelineReviewCheckedPlanView> plans, string query, string filter)
    {
        var q = query.Trim();
        return [.. plans
            .Where(p => q.Length == 0 || p.PlanName.Contains(q, StringComparison.OrdinalIgnoreCase) || (p.SeedKey?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                || p.Cases.Any(c => c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || c.StableId.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .Where(p => filter switch
            {
                "failed" => !p.Archived && p.Cases.Any(c => c.Now?.Kind == ReviewCaseVerdictKind.Failed),
                "open" => !p.Archived && p.Cases.Any(c => c.Recorded is null),
                "archived" => p.Archived,
                _ => true,
            })
            .OrderBy(p => p.Archived).ThenBy(p => p.PlanName, StringComparer.OrdinalIgnoreCase)];
    }
}
