using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BirkNext.PipelineReview;
using BirkNext.TestPlanning;
using E = BirkNext.Api.Services.TestPlanning.TestPlanSuggestionEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-11 (user: «We should have common rules engine»; «similar functionality as we did in AQR and PTR in Pipeline review … seeded testplan»):
/// ONE write-back for every tool whose checks prove testplan cases (API Quality Review after a stored run, Pipeline Review for a source
/// snapshot). Per active plan of the project and case the tool judges: Bestått or Feilet by the tool, in the plan's current round, once per
/// marker (run or snapshot); partly checked and not checked are never written; archived and deleted plans are never written to.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>What a tool's write-back needs: who writes, the marker that makes it idempotent, where the evidence opens, the environment text,
    /// which cases it judges, and its verdict for a case. 2026-12-12 (final hardening): <c>Basis</c> = what the tool judged when that is not a
    /// testmiljø (e.g. a source archive); Environment is only ever a real testmiljø.</summary>
    public sealed record ReviewWriteBack(string By, string Marker, string EvidenceHref, string? Environment, Func<TestCaseDraft, bool> Judges,
        Func<TestCaseDraft, ReviewCaseVerdict> Judge, Func<TestCaseDraft, string?> Expected, string? Basis = null);

    public async Task<List<ReviewCaseWrite>> RecordReviewVerdictsAsync(string? projectKey, ReviewWriteBack w, CancellationToken ct)
    {
        var writes = new List<ReviewCaseWrite>();
        if (string.IsNullOrWhiteSpace(projectKey)) return writes;
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: false, ct))
        {
            var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && w.Judges(c)).ToList();
            if (cases.Count == 0) continue;
            var occurrences = Occurrences(plan);
            var round = CurrentRound(await RoundsAsync(plan.Id, ct));
            var events = InRound(await EventsAsync(plan.Id, ct), round);
            var added = false;
            foreach (var c in cases)
            {
                var caseId = c.Source.ScenarioId;
                var verdict = w.Judge(c);
                ReviewCaseWrite Write(bool recorded, string note) => new(plan.Id, plan.PlanName, caseId, c.EffectiveTitle, verdict.Kind, recorded, note);
                if (verdict.Recorded is not { } status) { writes.Add(Write(false, verdict.Summary)); continue; }
                if (occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal)) is not { } occurrence)
                { writes.Add(Write(false, "The case is not planned in a scenario of the plan.")); continue; }
                var latest = ScenarioExecutionRollup.LatestForCase(events.GetValueOrDefault(occurrence.Key) ?? [], caseId);
                if (latest?.Evidence?.Contains(w.Marker, StringComparer.Ordinal) == true) { writes.Add(Write(false, "Already recorded from this run.")); continue; }
                var evidence = new List<string> { w.Marker, w.EvidenceHref };
                evidence.AddRange(verdict.Lines.Take(18).Select(l => CutText($"{l.Check} · {l.Target}: {l.Result} — {l.Detail}", 500)!));
                var e = new ScenarioExecutionEvent(Guid.NewGuid(), status, CutText(verdict.Summary, 2000), null, w.By, Now, caseId,
                    CutText(w.Environment, 200), row.Revision, CutText(w.Expected(c) ?? c.Edits.ExpectedResult, 4000), CutText(verdict.Summary, 4000), evidence, round,
                    // 2026-12-12 (final hardening): recorded by a tool (never a manual registration); the basis is kept apart from the testmiljø.
                    Origin: ScenarioResultOrigin.Tool, Basis: CutText(w.Basis, 300));
                db.ManualTestRuns.Add(new BirkNext.Api.Models.ManualTestRunRecord
                {
                    Id = e.Id, ProjectKey = plan.ProjectKey ?? plan.GuideKey, DraftId = plan.Id, CaseId = OccurrencePrefix + occurrence.Key,
                    State = nameof(ManualRunState.Completed), Outcome = e.Status.ToString(), Revision = 1, ContentJson = JsonSerializer.Serialize(e, E.Json),
                    Tester = w.By, StartedAt = e.At, CompletedAt = e.At, UpdatedAt = e.At,
                });
                added = true;
                writes.Add(Write(true, verdict.Summary));
            }
            if (added) await db.SaveChangesAsync(ct);
        }
        return writes;
    }

    /// <summary>
    /// 2026-12-13 (TEST-REPORT open observation: «the record button state is not restored after reload»): the runs whose result <paramref name="by"/>
    /// already recorded on the project's active plans in their current round — the marker suffix after <paramref name="markerPrefix"/> of every
    /// result by the tool. The page reads it on load, so «Allerede registrert» comes from the server instead of memory lost on reload.
    /// </summary>
    public async Task<List<string>> RecordedReviewRunsAsync(string? projectKey, string by, string markerPrefix, CancellationToken ct)
    {
        var runs = new SortedSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(projectKey)) return [];
        foreach (var (_, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: false, ct))
            foreach (var e in InRound(await EventsAsync(plan.Id, ct), CurrentRound(await RoundsAsync(plan.Id, ct))).Values.SelectMany(x => x))
                if (e.By == by)
                    foreach (var marker in e.Evidence ?? [])
                        if (marker.StartsWith(markerPrefix, StringComparison.Ordinal) && marker.Length > markerPrefix.Length) runs.Add(marker[markerPrefix.Length..]);
        return [.. runs];
    }

    /// <summary>
    /// 2026-12-11 (Kode 6/7 → API Quality Review: «pass/fail written back per case»): one API case run from Automated testplans, Passed or Failed,
    /// onto that case in its plan's current round, once per run. Not judged, refused and not assessed runs are never written; archived and
    /// deleted plans never.
    /// </summary>
    public async Task<bool> RecordApiCaseRunAsync(Guid planId, ApiCaseRunResult run, CancellationToken ct)
    {
        // 2026-12-12 (final hardening): a run that was not executed (target unreachable, no sign-in available or held, sign-in refused with 401)
        // is recorded as Blocked with «Ikke kjørt: …» — never a pass, and no longer silently dropped. Other unjudged runs are still never written.
        var notExecuted = ApiTestPlans.NotExecuted(run);
        var status = run.Outcome switch { ApiCaseOutcome.Passed => ScenarioExecutionStatus.Passed, ApiCaseOutcome.Failed => ScenarioExecutionStatus.Failed,
            _ when notExecuted => ScenarioExecutionStatus.Blocked, _ => (ScenarioExecutionStatus?)null };
        if (status is null) return false;
        var comment = status == ScenarioExecutionStatus.Blocked ? ApiTestPlans.NotExecutedComment(run) : run.Message;
        var row = await db.TestPlanDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.Id == planId, ct);
        if (row is null || row.Lifecycle != ActiveState) return false;
        TestPlanDraft plan;
        try { plan = Read(row); } catch (JsonException) { return false; }
        if (plan.Cases.FirstOrDefault(c => c.Source.ScenarioId == run.CaseId) is not { } c || !ToolTestPlans.Active(c)) return false;
        if (Occurrences(plan).FirstOrDefault(o => o.CaseIds.Contains(run.CaseId, StringComparer.Ordinal)) is not { } occurrence) return false;
        var marker = ApiTestPlans.CaseRunMarker + run.Id;
        var round = CurrentRound(await RoundsAsync(plan.Id, ct));
        var latest = ScenarioExecutionRollup.LatestForCase(InRound(await EventsAsync(plan.Id, ct), round).GetValueOrDefault(occurrence.Key) ?? [], run.CaseId);
        if (latest?.Evidence?.Contains(marker, StringComparer.Ordinal) == true) return false;
        var evidence = new List<string> { marker, $"/api-quality-review?view=testplans&plan={plan.Id}&case={Uri.EscapeDataString(run.CaseId)}" };
        if (run.RunAs is { Length: > 0 } who) evidence.Add(CutText($"Kjør som: {who}", 500)!);
        evidence.AddRange(run.Checks.Take(17).Select(k => CutText($"{k.Label}: {(k.Passed is true ? "holdt" : k.Passed is false ? "holdt ikke" : "ikke vurdert")} — {k.Detail}", 500)!));
        var e = new ScenarioExecutionEvent(Guid.NewGuid(), status.Value, CutText(comment, 2000), null, ApiTestPlans.By, Now, run.CaseId,
            CutText(run.SignIn is null ? null : $"API Quality Review ({run.SignIn})", 200), row.Revision, CutText(c.EffectiveStepExpected.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? c.Edits.ExpectedResult, 4000),
            CutText(comment, 4000), evidence, round)
        {
            // 2026-12-12 (final hardening): the API Quality Review result is the tool's (sent by BirkNext to the Target Environment), not a manual entry.
            Origin = ScenarioResultOrigin.Tool,
        };
        db.ManualTestRuns.Add(new BirkNext.Api.Models.ManualTestRunRecord
        {
            Id = e.Id, ProjectKey = plan.ProjectKey ?? plan.GuideKey, DraftId = plan.Id, CaseId = OccurrencePrefix + occurrence.Key,
            State = nameof(ManualRunState.Completed), Outcome = e.Status.ToString(), Revision = 1, ContentJson = JsonSerializer.Serialize(e, E.Json),
            Tester = ApiTestPlans.By, StartedAt = e.At, CompletedAt = e.At, UpdatedAt = e.At,
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Pipeline Review → «Record in testplans»: the security checks of one reviewed snapshot onto the cases that name them. Once per case,
    /// snapshot and rules version.</summary>
    public Task<List<ReviewCaseWrite>> RecordPipelineReviewAsync(string? projectKey, PipelineReviewResult review, CancellationToken ct) =>
        RecordReviewVerdictsAsync(projectKey, new ReviewWriteBack(PipelineReviewCaseChecks.By,
            $"{PipelineReviewCaseChecks.SnapshotMarker}{review.SourceSnapshotId}:r{review.RulesVersion}", $"/pipeline-review?snapshot={review.SourceSnapshotId}&view=security",
            // 2026-12-12 (final hardening): a source archive is not a testmiljø — Environment null, the archive goes to Basis.
            null, c => PipelineReviewCaseChecks.IsReviewChecked(c.Edits),
            c => PipelineReviewCaseChecks.Judge([.. PipelineReviewCaseChecks.ChecksOf(c.Edits).Select(k => k.Id)], review.SecurityChecks, PipelineSource(review), PipelineReviewCaseChecks.ScopeOf(c.Edits)),
            c => c.EffectiveStepExpected.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)),
            Basis: $"{review.ArchiveName} (kildegjennomgang, ikke et testmiljø)"), ct);

    /// <summary>2026-12-13: the snapshot a Pipeline Review verdict comes from — archive, analysis time, fingerprint (an older import of the same
    /// archive name must be recognisable in the Why).</summary>
    private static string PipelineSource(PipelineReviewResult review) =>
        PipelineReviewCaseChecks.SourceLabel(review.ArchiveName, review.SourceAnalyzedAt, review.SourceFingerprint);

    /// <summary>Pipeline Review → Testplans: the project's plans with cases naming Pipeline Review checks or using the tool (archived flagged, deleted
    /// left out); each case with its latest result by Pipeline Review and what <paramref name="review"/> says now.</summary>
    public async Task<List<PipelineReviewCheckedPlanView>> PipelineReviewCheckedPlansAsync(string? projectKey, PipelineReviewResult? review, CancellationToken ct)
    {
        var list = new List<PipelineReviewCheckedPlanView>();
        foreach (var (row, plan) in await ProjectPlanRowsAsync(projectKey, includeArchived: true, ct))
        {
            var cases = plan.Cases.Where(c => ToolTestPlans.Active(c) && (PipelineReviewCaseChecks.IsReviewChecked(c.Edits) || ToolTestPlans.UsesTool(c, CaseTools.PipelineReview))).ToList();
            if (cases.Count == 0) continue;
            var occurrences = Occurrences(plan);
            var events = InRound(await EventsAsync(plan.Id, ct), CurrentRound(await RoundsAsync(plan.Id, ct)));
            var views = cases.Select(c =>
            {
                var caseId = c.Source.ScenarioId;
                var (checks, unknown) = PipelineReviewCaseChecks.Parse(TechnicalCaseTemplates.Value(c.Edits, PipelineReviewCaseChecks.Key));
                var occurrence = occurrences.FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal));
                var recorded = occurrence is null ? null : (events.GetValueOrDefault(occurrence.Key) ?? []).Where(e => e.CaseId == caseId).MaxBy(e => e.At);
                return new PipelineReviewCheckedCaseView(caseId, c.Edits.TemplateValues?.GetValueOrDefault("Fast test-ID") ?? "", c.EffectiveTitle, [.. checks.Select(k => k.Label)], unknown)
                {
                    Recorded = recorded,
                    Now = review is null || checks.Count == 0 ? null : PipelineReviewCaseChecks.Judge([.. checks.Select(k => k.Id)], review.SecurityChecks, PipelineSource(review), PipelineReviewCaseChecks.ScopeOf(c.Edits)),
                };
            }).ToList();
            list.Add(new(plan.Id, plan.PlanName, plan.SeedKey, row.Lifecycle == ArchivedState, plan.Kind?.ToString(), views));
        }
        return list;
    }
}
