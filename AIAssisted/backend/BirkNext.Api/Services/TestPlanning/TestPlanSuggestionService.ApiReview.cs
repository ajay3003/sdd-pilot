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
    /// <summary>2026-12-12 (D5): the archived plans of the project with their seed/permanent definition key, so a tool can say a plan it
    /// automates is archived instead of its cases silently disappearing.</summary>
    public async Task<List<(Guid PlanId, string PlanName, string? DefinitionKey)>> ArchivedPlansAsync(string? projectKey, CancellationToken ct = default) =>
        [.. (await ProjectPlanRowsAsync(projectKey, includeArchived: true, ct)).Where(x => x.Row.Lifecycle == ArchivedState)
            .Select(x => (x.Plan.Id, x.Row.PlanName, x.Plan.PermanentKey ?? x.Plan.SeedKey))];

    private async Task<List<(TestPlanDraftRecord Row, TestPlanDraft Plan)>> ProjectPlanRowsAsync(string? projectKey, bool includeArchived, CancellationToken ct)
    {
        var key = string.IsNullOrWhiteSpace(projectKey) ? null : TestScenarioDiscoveryService.Key(projectKey);
        var owner = key is null ? null : ProjectOwner(key);
        var rows = await db.TestPlanDrafts.AsNoTracking()
            .Where(d => (d.Lifecycle == ActiveState || includeArchived && d.Lifecycle == ArchivedState)
                && (owner == null ? d.GuideKey.StartsWith("project:") : d.GuideKey == owner))
            .OrderBy(d => d.PlanName).ToListAsync(ct);
        var list = new List<(TestPlanDraftRecord Row, TestPlanDraft Plan)>();
        foreach (var row in rows)
        {
            try { if (Read(row) is { Purpose: null } plan && (key is null || plan.ProjectKey == key)) list.Add((row, plan)); }
            catch (JsonException) { }
        }
        if (key is null) return list;
        // 2026-12-12 (final hardening): the tools see the plans Testplaner shows for this import (ProjectWorkspaceAsync): the application's plans
        // from earlier imports of it (a newer import continues them) and the seeded/protected plans the import matches (one plan per definition in
        // the installation, owned by the import that created it). Before, only plans owned by this exact import were read, so after a newer import
        // of M2LB the seeded «US 52881» plan was on Testplaner but API Quality Review's Automated testplans and «Testplans checked by API review»
        // said there was none, and tool results were never written back to it (AutomatedTestplanTool/ApiReviewChecked/AqrUs52881 journeys).
        bool Listed(TestPlanDraftRecord r) => r.Lifecycle == ActiveState || includeArchived && r.Lifecycle == ArchivedState;
        var seen = list.Select(x => x.Plan.Id).ToHashSet();
        if ((await ImportedApplicationAsync(key, ct) ?? list.Select(x => x.Plan.ApplicationKey).FirstOrDefault(a => a is not null)) is { } application)
            foreach (var (plan, row) in await ApplicationDraftsAsync(application, key, ct))
                if (Listed(row) && plan.Purpose is null && seen.Add(plan.Id)) list.Add((row, plan));
        foreach (var permanent in await EnsurePermanentPlansAsync(key, ct))
            if (!seen.Contains(permanent.Id) && await db.TestPlanDrafts.AsNoTracking().FirstOrDefaultAsync(r => r.Id == permanent.Id, ct) is { } row && Listed(row) && seen.Add(permanent.Id))
                list.Add((row, Read(row)));
        return [.. list.OrderBy(x => x.Row.PlanName, StringComparer.Ordinal)];
    }

    /// <summary>Records the review run's verdicts on the project's active plans. Idempotent per run: a case that already has a result from this run
    /// is skipped. Returns what happened per case.</summary>
    public async Task<List<ApiReviewCaseWrite>> RecordApiReviewRunAsync(Guid runId, string? projectKey, ApiReviewReport report, CancellationToken ct)
    {
        // 2026-12-11 (user: «We should have common rules engine»): the shared write-back (RecordReviewVerdictsAsync) with API Quality Review's verdict.
        var verdicts = new Dictionary<TestCaseDraft, ApiReviewCaseVerdict>(ReferenceEqualityComparer.Instance);
        ApiReviewCaseVerdict VerdictOf(TestCaseDraft c) => verdicts.TryGetValue(c, out var v) ? v
            : verdicts[c] = ApiReviewCaseChecks.Judge([.. ApiReviewCaseChecks.ChecksOf(c.Edits).Select(k => k.Id)], report);
        var writes = await RecordReviewVerdictsAsync(projectKey, new ReviewWriteBack(ApiReviewCaseChecks.By, ApiReviewCaseChecks.RunMarker + runId, $"/api-quality-review?run={runId}",
            report.Environment.Name, c => ApiReviewCaseChecks.IsReviewChecked(c.Edits), c => Generic(VerdictOf(c)),
            c => TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.ExpectKey)), ct);
        return [.. writes.Select(w => new ApiReviewCaseWrite(w.PlanId, w.PlanName, w.CaseId, w.CaseTitle, (ApiReviewCaseVerdictKind)(int)w.Verdict, w.Recorded, w.Note))];
    }

    private static ReviewCaseVerdict Generic(ApiReviewCaseVerdict v) => new((ReviewCaseVerdictKind)(int)v.Kind, v.Summary,
        [.. v.Lines.Select(l => new ReviewCaseLine(l.Target, l.Check, l.Result.ToString(), l.Detail))]);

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
