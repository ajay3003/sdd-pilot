using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-11 (user: «see nothing happens after analysing in automated ones»): Frontend Quality Review → Automated testplans → «Record in
/// testplan». The review's report lives in the browser, so the page judges each case from the latest run for the active Target Environment and
/// sends the verdicts; the write is the shared one (<see cref="RecordReviewVerdictsAsync"/>): Bestått or Feilet by «Frontend Quality Review», in
/// the plan's current round, once per case and run; partly checked and not checked are not written; archived plans are never written to.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    public Task<List<ReviewCaseWrite>> RecordFrontendQualityAsync(FrontendQualityRecordRequest request, CancellationToken ct)
    {
        var verdicts = new Dictionary<string, FrontendQualityCaseVerdict>(StringComparer.Ordinal);
        foreach (var v in request.Cases ?? []) if (!string.IsNullOrWhiteSpace(v.CaseId)) verdicts[v.CaseId] = v;
        var runId = string.IsNullOrWhiteSpace(request.RunId) ? "unknown" : request.RunId.Trim();
        return RecordReviewVerdictsAsync(request.ProjectKey, new ReviewWriteBack(FrontendQualityCaseChecks.By, FrontendQualityCaseChecks.RunMarker + runId,
            "/frontend-quality-review", request.Environment,
            c => verdicts.ContainsKey(c.Source.ScenarioId),
            c => verdicts[c.Source.ScenarioId] is var v ? new ReviewCaseVerdict(v.Kind, v.Summary, v.Lines ?? []) : new(ReviewCaseVerdictKind.NotChecked, "", []),
            c => c.EffectiveStepExpected.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))), ct);
    }
}
