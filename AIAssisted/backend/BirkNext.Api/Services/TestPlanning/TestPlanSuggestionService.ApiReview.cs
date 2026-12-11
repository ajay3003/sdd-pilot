using System.Text.Json;
using BirkNext.ApiReview;
using BirkNext.TestPlanning;
using BirkNext.Api.Models;
using Microsoft.EntityFrameworkCore;
using E = BirkNext.Api.Services.TestPlanning.TestPlanSuggestionEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-10 (user: «Can you check if API quality review already runs these tests from US and updates status automatically»): testplan cases
/// proved by checks of Run API Quality Review (<see cref="ApiReviewCaseChecks"/>). After a review run is stored, every active plan of the project
/// with such cases gets one result per case and run — Bestått or Feilet, by «API Quality Review», in the plan's current round — so Testplaner,
/// Testgjennomføring and the Testrapport show it. A partly checked case is not recorded (a module that was not checked never inherits a pass).
/// Archived and deleted plans are never written to.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    private async Task<List<(TestPlanDraftRecord Row, TestPlanDraft Plan)>> ProjectPlanRowsAsync(string? projectKey, bool includeArchived, CancellationToken ct)
    {
        var key = string.IsNullOrWhiteSpace(projectKey) ? null : TestScenarioDiscoveryService.Key(projectKey);
        var owner = key is null ? null : ProjectOwner(key);
        var rows = await db.TestPlanDrafts.AsNoTracking()
            .Where(d => (d.Lifecycle == ActiveState || includeArchived && d.Lifecycle == ArchivedState)
                && (owner == null ? d.GuideKey.StartsWith("project:") : d.GuideKey == owner))
            .OrderBy(d => d.PlanName).ToListAsync(ct);
        var list = new List<(TestPlanDraftRecord, TestPlanDraft)>();
        foreach (var row in rows)
        {
            try { if (Read(row) is { Purpose: null } plan && (key is null || plan.ProjectKey == key)) list.Add((row, plan)); }
            catch (JsonException) { }
        }
        return list;
    }

    /// <summary>Records the review run's verdicts on the project's active plans. Idempotent per run: a case that already has a result from this run
    /// is skipped. Returns what happened per case.</summary>
    public async Task<List<ApiReviewCaseWrite>> RecordApiReviewRunAsync(Guid runId, string? projectKey, ApiReviewReport report, CancellationToken ct)
    {
        var writes = new List<ApiReviewCaseWrite>();
        if (string.IsNullOrWhiteSpace(projectKey)) return writes;
        var marker = ApiReviewCaseChecks.RunMarker + runId;
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: false, ct))
        {
            var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && ApiReviewCaseChecks.IsReviewChecked(c.Edits)).ToList();
            if (cases.Count == 0) continue;
            var occurrences = Occurrences(plan);
            var round = CurrentRound(await RoundsAsync(plan.Id, ct));
            var events = InRound(await EventsAsync(plan.Id, ct), round);
            var added = false;
            foreach (var c in cases)
            {
                var caseId = c.Source.ScenarioId;
                var verdict = ApiReviewCaseChecks.Judge([.. ApiReviewCaseChecks.ChecksOf(c.Edits).Select(k => k.Id)], report);
                ApiReviewCaseWrite Write(bool recorded, string note) => new(plan.Id, plan.PlanName, caseId, c.EffectiveTitle, verdict.Kind, recorded, note);
                if (verdict.Recorded is not { } status) { writes.Add(Write(false, verdict.Summary)); continue; }
                if (occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal)) is not { } occurrence)
                { writes.Add(Write(false, "The case is not planned in a scenario of the plan.")); continue; }
                var latest = ScenarioExecutionRollup.LatestForCase(events.GetValueOrDefault(occurrence.Key) ?? [], caseId);
                if (latest?.Evidence?.Contains(marker, StringComparer.Ordinal) == true) { writes.Add(Write(false, "Already recorded from this run.")); continue; }
                var evidence = new List<string> { marker, $"/api-quality-review?run={runId}" };
                evidence.AddRange(verdict.Lines.Take(18).Select(l => CutText($"{l.Check} · {l.Target}: {l.Result} — {l.Detail}", 500)!));
                var e = new ScenarioExecutionEvent(Guid.NewGuid(), status, CutText(verdict.Summary, 2000), null, ApiReviewCaseChecks.By, Now, caseId,
                    CutText(report.Environment.Name, 200), row.Revision, CutText(TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.ExpectKey) ?? c.Edits.ExpectedResult, 4000),
                    CutText(verdict.Summary, 4000), evidence, round);
                db.ManualTestRuns.Add(new BirkNext.Api.Models.ManualTestRunRecord
                {
                    Id = e.Id, ProjectKey = plan.ProjectKey ?? plan.GuideKey, DraftId = plan.Id, CaseId = OccurrencePrefix + occurrence.Key,
                    State = nameof(ManualRunState.Completed), Outcome = e.Status.ToString(), Revision = 1, ContentJson = JsonSerializer.Serialize(e, E.Json),
                    Tester = ApiReviewCaseChecks.By, StartedAt = e.At, CompletedAt = e.At, UpdatedAt = e.At,
                });
                added = true;
                writes.Add(Write(true, verdict.Summary));
            }
            if (added) await db.SaveChangesAsync(ct);
        }
        return writes;
    }

    /// <summary>«Testplans checked by API review»: the project's plans with such cases (archived ones flagged, deleted ones left out), each case with
    /// its latest recorded review result and what <paramref name="lastRun"/> showed for it.</summary>
    public async Task<List<ApiReviewCheckedPlanView>> ApiReviewCheckedPlansAsync(string? projectKey, ApiReviewReport? lastRun, CancellationToken ct)
    {
        var list = new List<ApiReviewCheckedPlanView>();
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: true, ct))
        {
            var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && ApiReviewCaseChecks.IsReviewChecked(c.Edits)).ToList();
            if (cases.Count == 0) continue;
            var occurrences = Occurrences(plan);
            var events = InRound(await EventsAsync(plan.Id, ct), CurrentRound(await RoundsAsync(plan.Id, ct)));
            var views = cases.Select(c =>
            {
                var caseId = c.Source.ScenarioId;
                var (checks, unknown) = ApiReviewCaseChecks.Parse(TechnicalCaseTemplates.Value(c.Edits, ApiReviewCaseChecks.Key));
                var occurrence = occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal));
                var recorded = occurrence is null ? null : (events.GetValueOrDefault(occurrence.Key) ?? [])
                    .FirstOrDefault(e => e.CaseId == caseId && e.By == ApiReviewCaseChecks.By);
                return new ApiReviewCheckedCaseView(caseId, c.Edits.TemplateValues?.GetValueOrDefault("Fast test-ID") ?? "", c.EffectiveTitle,
                    [.. checks.Select(k => k.Label)], unknown)
                {
                    Recorded = recorded,
                    LastRun = lastRun is null ? null : ApiReviewCaseChecks.Judge([.. checks.Select(k => k.Id)], lastRun),
                    AlsoAutomated = ApiCaseSpec.From(c.Edits) is not null,
                };
            }).ToList();
            list.Add(new(plan.Id, plan.PlanName, plan.SeedKey, row.Lifecycle == ArchivedState, views));
        }
        return list;
    }

    /// <summary>2026-12-11 (user: «same type of Automated testplan tab as in AQR … testplans tagged automatisert og ytelse»): the project's plans
    /// with cases <paramref name="tool"/> runs automatically (<see cref="ToolTestPlans"/>, the shared rule), archived ones flagged, deleted ones
    /// left out; each case with the latest result recorded on it in the plan's current round (by any tool or tester).</summary>
    public async Task<List<ToolTestPlanView>> ToolTestPlansAsync(string? projectKey, string tool, CancellationToken ct)
    {
        var list = new List<ToolTestPlanView>();
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: true, ct))
        {
            if (ToolTestPlans.Cases(plan, tool).Count == 0 && !ToolTestPlans.PlanTagged(plan, tool)) continue;
            var occurrences = Occurrences(plan);
            var events = InRound(await EventsAsync(plan.Id, ct), CurrentRound(await RoundsAsync(plan.Id, ct)));
            ScenarioExecutionEvent? Recorded(TestCaseDraft c)
            {
                var caseId = c.Source.ScenarioId;
                var occurrence = occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal));
                return occurrence is null ? null : (events.GetValueOrDefault(occurrence.Key) ?? []).Where(e => e.CaseId == caseId).MaxBy(e => e.At);
            }
            if (ToolTestPlans.View(plan, tool, row.Lifecycle == ArchivedState, Recorded) is { } view) list.Add(view);
        }
        return list;
    }

    /// <summary>A plan's state for a run (2026-12-10: Run is refused for a plan archived or deleted meanwhile). Null = no such plan.</summary>
    public async Task<TestPlanLifecycle?> PlanLifecycleAsync(Guid planId, CancellationToken ct) =>
        await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(d => d.Id == planId).Select(d => d.Lifecycle).FirstOrDefaultAsync(ct) is { } state
            ? state == ActiveState ? TestPlanLifecycle.Active : state == ArchivedState ? TestPlanLifecycle.Archived : TestPlanLifecycle.Deleted
            : null;

    private static string? CutText(string? v, int max) => string.IsNullOrWhiteSpace(v) ? null : v.Trim()[..Math.Min(v.Trim().Length, max)];
}
