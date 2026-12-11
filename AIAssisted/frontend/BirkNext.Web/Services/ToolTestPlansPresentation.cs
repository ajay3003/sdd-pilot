using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-11 (user: «create same type of Automated testplan tab as you did in AQR … All testplans tagged automatisert og ytelse … shared
/// engine … Testplans should follow status from testplans page — like arkivert»): the list of a tool's automated testplans (shared rule:
/// <see cref="ToolTestPlans"/>), as Performance Test Review shows it. English, like the tool's page; the testplan content stays as written.
/// </summary>
public static class ToolTestPlansPresentation
{
    /// <summary>The page view id (<c>?view=testplans</c>).</summary>
    public const string ViewId = "testplans";
    public const int PageSize = 10;

    public static string RecordedText(ToolTestCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "Passed",
        ScenarioExecutionStatus.Failed => "Failed",
        ScenarioExecutionStatus.Blocked => "Blocked",
        _ => "Not run",
    };

    public static string RecordedKey(ToolTestCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "passed",
        ScenarioExecutionStatus.Failed => "failed",
        null => "none",
        _ => "other",
    };

    public static string RecordedTip(ToolTestCaseView c) => c.Recorded is { } r
        ? $"Recorded {r.At.ToLocalTime():dd.MM.yyyy HH:mm}{(r.Environment is { Length: > 0 } e ? $" in {e}" : "")} by {r.By}{(string.IsNullOrWhiteSpace(r.Comment) ? "" : $": {r.Comment}")}"
        : "No result is recorded on this case in the testplan's current round.";

    /// <summary>Where the plan opens: its own workspace's «Planlegg og klargjør» (a technical plan in Technical Testing).</summary>
    public static string PlanHref(ToolTestPlanView plan, string? caseId = null) =>
        $"{(plan.Kind is "Technical" or "Both" ? TechnicalTestingPresentation.PlanRoute : ManualTestingPresentation.PlanRoute)}?draft={plan.PlanId}"
        + (caseId is null ? "" : $"&case={Uri.EscapeDataString(caseId)}");

    /// <summary>A new, unsaved k6 definition with the case's figures (rate, total, response-time target), as from the case editor. Nothing runs.</summary>
    public static string DefinitionHref(ToolTestCaseView c) => CaseFillSuggestions.PerformanceReviewHref(c.Title, CaseFillSuggestions.Load(c.LoadText ?? ""));

    /// <summary>What the case states for the load test («300 per hour · p95 below 2000 ms»), or null.</summary>
    public static string? LoadSummary(ToolTestCaseView c)
    {
        if (string.IsNullOrWhiteSpace(c.LoadText)) return null;
        var load = CaseFillSuggestions.Load(c.LoadText);
        var parts = new[] { load.RateText, load.Total is { } t ? $"{t:N0} {load.TotalUnit} in total".Replace("  ", " ") : null, load.TargetText }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    /// <summary>The plans the search and filter show; archived plans last.</summary>
    public static List<ToolTestPlanView> Filter(IEnumerable<ToolTestPlanView> plans, string query, string filter)
    {
        var q = query.Trim();
        return [.. plans
            .Where(p => q.Length == 0 || p.PlanName.Contains(q, StringComparison.OrdinalIgnoreCase) || (p.SeedKey?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                || p.Cases.Any(c => c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || c.StableId.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .Where(p => filter switch
            {
                "failed" => !p.Archived && p.Cases.Any(c => c.Recorded?.Status == ScenarioExecutionStatus.Failed),
                "open" => !p.Archived && p.Cases.Any(c => c.Recorded is null),
                "archived" => p.Archived,
                _ => true,
            })
            .OrderBy(p => p.Archived).ThenBy(p => p.PlanName, StringComparer.OrdinalIgnoreCase)];
    }
}
