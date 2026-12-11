using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-10 (user: «Testplans checked by API review»): the third view of API Quality Review — testplan cases proved by checks of Run API Quality
/// Review (ApiReviewCaseChecks, the shared rule). Their results are recorded by the backend when a review run is stored; this view only shows them.
/// </summary>
public static class ApiReviewCheckedPresentation
{
    public const string ViewId = "api-review";
    public const int PageSize = 10;

    /// <summary>«Passed», «Failed» or «Not recorded» — what the testplan holds for the case (the latest result by API Quality Review in its round).</summary>
    public static string RecordedText(ApiReviewCheckedCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "Passed",
        ScenarioExecutionStatus.Failed => "Failed",
        _ => "Not recorded yet",
    };

    public static string RecordedKey(ApiReviewCheckedCaseView c) => c.Recorded?.Status switch
    {
        ScenarioExecutionStatus.Passed => "passed",
        ScenarioExecutionStatus.Failed => "failed",
        _ => "none",
    };

    public static string LastRunText(ApiReviewCaseVerdictKind kind) => kind switch
    {
        ApiReviewCaseVerdictKind.Passed => "Passed in the latest run",
        ApiReviewCaseVerdictKind.Failed => "Failed in the latest run",
        ApiReviewCaseVerdictKind.PartlyChecked => "Partly checked in the latest run",
        _ => "Not checked in the latest run",
    };

    /// <summary>The plans the search and filter show; archived plans last.</summary>
    public static List<ApiReviewCheckedPlanView> Filter(IEnumerable<ApiReviewCheckedPlanView> plans, string query, string filter)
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
