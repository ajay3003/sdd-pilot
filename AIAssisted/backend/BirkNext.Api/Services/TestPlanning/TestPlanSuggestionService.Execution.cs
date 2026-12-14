using System.Text.Json;
using BirkNext.Api.Models;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;
using E = BirkNext.Api.Services.TestPlanning.TestPlanSuggestionEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Sprint-based scenario execution and plan duplication (2026-11-26). Results are stored in the existing <c>manual_test_runs</c> table (dormant
/// since 2026-11-19; no migration): one completed row per recorded result, keyed by the plan id and «occ:{occurrence key}» so they never mix with
/// the old case-level runs. The plan itself is not changed by recording a result (no plan revision).
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    private const string OccurrencePrefix = "occ:";

    private const string RoundPrefix = "round:";

    /// <summary>The plan's scenario occurrences with their status and history in one round (default: the current round; read-only; writes nothing).</summary>
    public async Task<PlanExecutionView> ExecutionAsync(Guid planId, CancellationToken ct) => await ExecutionAsync(planId, null, ct);

    public async Task<PlanExecutionView> ExecutionAsync(Guid planId, int? round, CancellationToken ct)
    {
        var row = await Row(planId, ct);
        var plan = Read(row);
        var rounds = await RoundsAsync(planId, ct);
        var current = CurrentRound(rounds);
        var shown = round is { } r && r >= 1 && r <= current ? r : current;
        var all = await EventsAsync(planId, ct);
        // 2026-12-07: a round's status and history are its own results only.
        var events = InRound(all, shown);
        // Preparation per occurrence (same engine as «Klargjør AC»): the scenario from the project's latest discovery and the testers' decisions
        // in its document. Read-only; a scenario that is not in the discovery has none.
        var readiness = await OccurrenceReadinessAsync(plan, ct);
        var occurrences = Occurrences(plan);
        return new PlanExecutionView
        {
            PlanId = plan.Id, PlanName = plan.PlanName, SprintLabel = plan.DeliveryLabel, Archived = row.Lifecycle != ActiveState,
            Revision = row.Revision, Round = shown, CurrentRound = current,
            Rounds = [.. Enumerable.Range(1, current).Select(n =>
            {
                var marker = rounds.FirstOrDefault(x => x.Number == n);
                var inRound = InRound(all, n);
                var statuses = occurrences.Select(o => ScenarioExecutionRollup.Status(inRound.GetValueOrDefault(o.Key) ?? [], o.CaseIds)).ToList();
                var first = inRound.Values.SelectMany(x => x).OrderBy(e => e.At).FirstOrDefault();
                return new TestRoundSummary(n, marker?.Name ?? $"Testrunde {n}", marker?.StartedBy ?? first?.By, marker?.StartedAt ?? first?.At, statuses.Count,
                    statuses.Count(s => s == ScenarioExecutionStatus.NotRun), statuses.Count(s => s == ScenarioExecutionStatus.Passed),
                    statuses.Count(s => s == ScenarioExecutionStatus.Failed), statuses.Count(s => s == ScenarioExecutionStatus.Blocked));
            })],
            Suites = [.. PlanStructure.Flatten(plan.Suites).Select(x => new PlanSuiteChoice(x.Item1.Id, PlanStructure.PathOf(plan.Suites, x.Item1.Id)))],
            Occurrences = [.. Occurrences(plan).Select(o =>
            {
                var history = events.GetValueOrDefault(o.Key) ?? [];
                var latest = history.FirstOrDefault();
                // 2026-12-07: each case has its own result; the scenario's is rolled up from them (ScenarioExecutionRollup).
                return o with { History = history, Latest = latest, Status = ScenarioExecutionRollup.Status(history, o.CaseIds),
                    Preparation = o.ScenarioId is { } sid ? readiness.GetValueOrDefault(sid) : null,
                    Cases = [.. o.Cases.Select(c => ScenarioExecutionRollup.LatestForCase(history, c.CaseId) is { } cl ? c with { Latest = cl, Status = cl.Status } : c)] };
            })],
            RemovedAfterRun = RemovedAfterRun(plan, occurrences, events),
        };
    }

    /// <summary>2026-12-08: removed cases (status «Fjernet») with a result in the round: their own result, or the scenario's when no active case of
    /// the scenario is left to carry it.</summary>
    private static List<RemovedCaseRun> RemovedAfterRun(TestPlanDraft plan, List<ScenarioOccurrence> occurrences, Dictionary<string, List<ScenarioExecutionEvent>> events)
    {
        var active = occurrences.Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        var result = new List<RemovedCaseRun>();
        foreach (var c in plan.Cases.Where(c => c.Review == TestCaseReviewState.Excluded))
        {
            var key = TestCaseRemoval.OccurrenceKey(c);
            if (!events.TryGetValue(key, out var history)) continue;
            var latest = history.FirstOrDefault(e => string.Equals(e.CaseId, c.Source.ScenarioId, StringComparison.Ordinal))
                ?? (active.Contains(key) ? null : history.FirstOrDefault(e => e.CaseId is null));
            if (latest is null) continue;
            result.Add(new RemovedCaseRun(c.Source.ScenarioId, c.EffectiveTitle, c.ScenarioTitle ?? (c.Source.Kind == ScenarioSourceKind.Manual ? null : c.Generated.Title),
                c.ReviewHistory.LastOrDefault(e => e.State == TestCaseReviewState.Excluded)?.Rationale, latest));
        }
        return result;
    }

    private async Task<Dictionary<string, PreparationStatus?>> OccurrenceReadinessAsync(TestPlanDraft plan, CancellationToken ct)
    {
        var result = new Dictionary<string, PreparationStatus?>(StringComparer.Ordinal);
        if (plan.ProjectKey is not { } key || discoveries is null) return result;
        if (discoveryStore is not null)
            try { await discoveryStore.RestoreAsync(key, null, ct); } catch (Exception e) when (e is not OperationCanceledException) { }
        if (discoveries.Latest(key) is not { } latest) return result;
        var ids = Occurrences(plan).Select(o => o.ScenarioId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0) return result;
        var (_, preparation) = await GroupingDecisionsAsync(key, ct);
        foreach (var c in latest.Candidates.Where(c => ids.Contains(c.CandidateId)))
        {
            var doc = ScenarioPreparationEngine.DocumentKey(c);
            var decisions = doc is null ? null : preparation.GetValueOrDefault(StoryGroupingService.NormalizePath(doc));
            result[c.CandidateId] = ScenarioPreparationEngine.Evaluate(ScenarioPreparationEngine.FactsOf(c, []), decisions, c.SourceIdentity, c.Fingerprint).Status;
        }
        return result;
    }

    /// <summary>Records one scenario result in this plan (a new event; history kept). Refused for an archived plan, an unknown occurrence, or when
    /// a newer result was recorded since the tester looked (409).</summary>
    /// <remarks>2026-12-12 (final hardening): <paramref name="binding"/> is the testmiljø binding the server checked for this write (null when nothing
    /// was checked); it is stored on the result with Origin = Manual so the Testrapport can name the bound testmiljø («Miljø»), never «Ikke oppgitt».
    /// 2026-12-13: <paramref name="actor"/> is the signed-in user. A result sent by an allowed browser tool (<see cref="BrowserToolRunners"/>,
    /// <see cref="RecordScenarioResultRequest.RunBy"/>) is by that tool with Origin = Tool — it was stored as Origin = Manual, so a Performance
    /// Test Review result read «registrert manuelt» in Testgjennomføring and the Testrapport. Any other RunBy is ignored (a manual registration).</remarks>
    public async Task<PlanExecutionView> RecordResultAsync(Guid planId, RecordScenarioResultRequest request, string actor, CancellationToken ct,
        TestEnvironmentBinding? binding = null)
    {
        var tool = BrowserToolRunners.Tool(request.RunBy);
        actor = tool ?? actor;
        var row = await Row(planId, ct);
        if (row.Lifecycle != ActiveState) throw new TestPlanException(409, "plan-archived", "Testplanen er arkivert. Gjenopprett den for å registrere resultater.");
        var plan = Read(row);
        var occurrence = Occurrences(plan).FirstOrDefault(o => o.Key == request.OccurrenceKey) ?? throw new TestPlanException(404, "occurrence-unknown", "Scenarioet finnes ikke i denne testplanen.");
        // Technical Testing V2 (2026-11-28): a result for ONE case of the occurrence; the case must belong to it (never another plan's or scenario's case).
        var caseId = string.IsNullOrWhiteSpace(request.CaseId) ? null : request.CaseId.Trim();
        if (caseId is not null && !occurrence.CaseIds.Contains(caseId, StringComparer.Ordinal))
            throw new TestPlanException(404, "case-unknown", "Testtilfellet hører ikke til dette scenarioet i testplanen.");
        var evidence = request.Evidence?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()[..Math.Min(x.Trim().Length, 500)]).Take(20).ToList();
        if (new[] { request.Comment, request.Environment, request.Actual, request.Expected }.Concat(evidence ?? []).Any(TechnicalCaseTemplates.LooksLikeSecret))
            throw new TestPlanException(400, "secret-value", "Et felt ser ut som et passord, token eller en nøkkel. Oppgi en referanse (logg-ID, korrelasjons-ID) i stedet.");
        // 2026-12-07: a result belongs to the plan's current round; a case's result is checked against the latest result for THAT case in it
        // (another case's result is no conflict).
        var round = CurrentRound(await RoundsAsync(planId, ct));
        var history = InRound(await EventsAsync(planId, ct), round).GetValueOrDefault(request.OccurrenceKey) ?? [];
        var latest = caseId is null ? history.FirstOrDefault() : ScenarioExecutionRollup.LatestForCase(history, caseId);
        if (latest?.Id != request.ExpectedLatestEventId)
            throw new TestPlanException(409, "stale-result", caseId is null
                ? "Et nyere resultat er registrert for scenarioet. Last inn på nytt; kommentaren din er beholdt."
                : "Et nyere resultat er registrert for testtilfellet. Last inn på nytt; kommentaren din er beholdt.");
        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim()[..Math.Min(request.Comment.Trim().Length, 2000)];
        var defect = string.IsNullOrWhiteSpace(request.DefectReference) ? null : request.DefectReference.Trim()[..Math.Min(request.DefectReference.Trim().Length, 300)];
        static string? Cut(string? v, int max) => string.IsNullOrWhiteSpace(v) ? null : v.Trim()[..Math.Min(v.Trim().Length, max)];
        var e = new ScenarioExecutionEvent(Guid.NewGuid(), request.Status, comment, defect, actor, Now, caseId, Cut(request.Environment, 200), row.Revision,
            Cut(request.Expected, 4000), Cut(request.Actual, 4000), evidence is { Count: > 0 } ? evidence : null, round,
            // 2026-12-12 (final hardening): a manual registration; Environment stays the tester's free text, the bound testmiljø is stored apart.
            // 2026-12-13: a browser tool's result (allow-listed RunBy) is the tool's, never «registrert manuelt».
            Origin: tool is null ? ScenarioResultOrigin.Manual : ScenarioResultOrigin.Tool, EnvironmentId: binding?.EnvironmentId ?? Cut(request.EnvironmentId, 100),
            EnvironmentName: Cut(binding?.EnvironmentName, 200), BoundToProject: binding is null ? null : true);
        db.ManualTestRuns.Add(new ManualTestRunRecord
        {
            Id = e.Id, ProjectKey = plan.ProjectKey ?? plan.GuideKey, DraftId = planId, CaseId = OccurrencePrefix + request.OccurrenceKey,
            State = nameof(ManualRunState.Completed), Outcome = e.Status.ToString(), Revision = 1, ContentJson = JsonSerializer.Serialize(e, E.Json),
            Tester = actor, StartedAt = e.At, CompletedAt = e.At, UpdatedAt = e.At,
        });
        await db.SaveChangesAsync(ct);
        return await ExecutionAsync(planId, ct);
    }

    /// <summary>
    /// 2026-12-07: starts the plan's next test round. Refused for an archived plan, when another round was started since the tester looked (409), and
    /// while the current round has no result (an empty round is never left behind). Earlier rounds keep their results; nothing is deleted.
    /// </summary>
    public async Task<PlanExecutionView> StartRoundAsync(Guid planId, StartTestRoundRequest request, string actor, CancellationToken ct)
    {
        var row = await Row(planId, ct);
        if (row.Lifecycle != ActiveState) throw new TestPlanException(409, "plan-archived", "Testplanen er arkivert. Gjenopprett den for å starte en ny testrunde.");
        var plan = Read(row);
        var current = CurrentRound(await RoundsAsync(planId, ct));
        if (request.ExpectedRound != current)
            throw new TestPlanException(409, "stale-round", $"Testrunde {current} er allerede startet av noen andre. Last inn på nytt.");
        if (InRound(await EventsAsync(planId, ct), current).Count == 0)
            throw new TestPlanException(409, "round-empty", $"Testrunde {current} har ingen resultater ennå. Kjør testtilfellene i den før du starter en ny.");
        var next = current + 1;
        var name = string.IsNullOrWhiteSpace(request.Name) ? $"Testrunde {next}" : request.Name.Trim()[..Math.Min(request.Name.Trim().Length, 120)];
        var marker = new TestRound(next, name, actor, Now);
        db.ManualTestRuns.Add(new ManualTestRunRecord
        {
            Id = Guid.NewGuid(), ProjectKey = plan.ProjectKey ?? plan.GuideKey, DraftId = planId, CaseId = RoundPrefix + next,
            State = nameof(ManualRunState.Completed), Outcome = "Round", Revision = 1, ContentJson = JsonSerializer.Serialize(marker, E.Json),
            Tester = actor, StartedAt = marker.StartedAt, CompletedAt = marker.StartedAt, UpdatedAt = marker.StartedAt,
        });
        await db.SaveChangesAsync(ct);
        return await ExecutionAsync(planId, null, ct);
    }

    /// <summary>The plan's started rounds (round 1 has no marker).</summary>
    private async Task<List<TestRound>> RoundsAsync(Guid planId, CancellationToken ct) =>
        [.. (await db.ManualTestRuns.AsNoTracking().Where(r => r.DraftId == planId && r.CaseId.StartsWith(RoundPrefix)).Select(r => r.ContentJson).ToListAsync(ct))
            .Select(json => { try { return JsonSerializer.Deserialize<TestRound>(json, E.Json); } catch (JsonException) { return null; } }).OfType<TestRound>()];

    internal static int CurrentRound(IEnumerable<TestRound> rounds) => Math.Max(1, rounds.Select(r => r.Number).DefaultIfEmpty(1).Max());

    /// <summary>The events of one round per occurrence (newest first); occurrences without a result in it are left out.</summary>
    internal static Dictionary<string, List<ScenarioExecutionEvent>> InRound(Dictionary<string, List<ScenarioExecutionEvent>> events, int round) =>
        events.Select(kv => (kv.Key, List: kv.Value.Where(e => e.RoundNumber == round).ToList())).Where(x => x.List.Count > 0)
            .ToDictionary(x => x.Key, x => x.List, StringComparer.Ordinal);

    /// <summary>2026-12-08: the plan's cases that have a recorded result in any round (its own, or one for its whole scenario). Such a case is never
    /// deleted, only removed from the plan (status «Fjernet»); the plan editor reads this to say why «Slett» is not offered.</summary>
    public async Task<List<string>> CasesWithResultsAsync(Guid planId, CancellationToken ct)
    {
        var plan = Read(await Row(planId, ct));
        var events = await EventsAsync(planId, ct);
        return [.. plan.Cases.Where(c => TestCaseRemoval.HasResults(c, events)).Select(c => c.Source.ScenarioId)];
    }

    /// <summary>
    /// 2026-12-14 (Testflyt): records the result a testflyt step gave this case (imported from a TRX file) as a new event with Origin = Testflow,
    /// in the plan's current round. Never replaces a result: a manual result stays in the history and both are shown, newest first, with their
    /// source. The same run is recorded once per case (<paramref name="runMarker"/> in the evidence). False when the plan is archived or missing,
    /// the case is not in it, or the run was already recorded.
    /// </summary>
    public async Task<bool> RecordTestflowResultAsync(Guid planId, string caseId, ScenarioExecutionStatus status, string basis, string runMarker, string actor,
        CancellationToken ct)
    {
        var row = await db.TestPlanDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.Id == planId, ct);
        if (row is null || row.Lifecycle != ActiveState) return false;
        var plan = Read(row);
        if (plan is null) return false;
        var occurrence = Occurrences(plan).FirstOrDefault(o => o.CaseIds.Contains(caseId, StringComparer.Ordinal));
        if (occurrence is null) return false;
        var events = await EventsAsync(planId, ct);
        if (events.GetValueOrDefault(occurrence.Key)?.Any(e => e.CaseId == caseId && e.Origin == ScenarioResultOrigin.Testflow && (e.Evidence?.Contains(runMarker) ?? false)) == true)
            return false;
        var round = CurrentRound(await RoundsAsync(planId, ct));
        var e = new ScenarioExecutionEvent(Guid.NewGuid(), status, basis[..Math.Min(basis.Length, 2000)], null, actor, Now, caseId, null, row.Revision,
            Evidence: [runMarker], Round: round, Origin: ScenarioResultOrigin.Testflow, Basis: basis[..Math.Min(basis.Length, 500)]);
        db.ManualTestRuns.Add(new ManualTestRunRecord
        {
            Id = e.Id, ProjectKey = plan.ProjectKey ?? plan.GuideKey, DraftId = planId, CaseId = OccurrencePrefix + occurrence.Key,
            State = nameof(ManualRunState.Completed), Outcome = e.Status.ToString(), Revision = 1, ContentJson = JsonSerializer.Serialize(e, E.Json),
            Tester = actor, StartedAt = e.At, CompletedAt = e.At, UpdatedAt = e.At,
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Events per occurrence key, newest first.</summary>
    private async Task<Dictionary<string, List<ScenarioExecutionEvent>>> EventsAsync(Guid planId, CancellationToken ct) =>
        (await db.ManualTestRuns.AsNoTracking().Where(r => r.DraftId == planId && r.CaseId.StartsWith(OccurrencePrefix)).ToListAsync(ct))
            .Select(r => (Key: r.CaseId[OccurrencePrefix.Length..], Event: JsonSerializer.Deserialize<ScenarioExecutionEvent>(r.ContentJson, E.Json)!))
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Event).OrderByDescending(x => x.At).ThenByDescending(x => x.Id).ToList(), StringComparer.Ordinal);

    /// <summary>A plan's scenario occurrences (<see cref="PlanOccurrences"/>, shared with every surface that counts them).</summary>
    internal static List<ScenarioOccurrence> Occurrences(TestPlanDraft plan) => PlanOccurrences.Of(plan);

    // ── «Kopier testplan» ──

    public async Task<DuplicatePlanPreview> DuplicatePreviewAsync(Guid planId, CancellationToken ct)
    {
        var plan = Read(await Row(planId, ct));
        var occurrences = Occurrences(plan);
        return new DuplicatePlanPreview(plan.Id, plan.PlanName, plan.Suites.Count, occurrences.Count, plan.Cases.Count(c => c.Review is not (TestCaseReviewState.Superseded or TestCaseReviewState.Excluded)),
            occurrences.Count(o => o.ScenarioOnly), plan.Cases.Count(c => c.Review == TestCaseReviewState.Accepted));
    }

    /// <summary>
    /// A NEW plan from an existing one (one transaction; the source plan is never changed). Copied: the suite tree (new suite ids, same names,
    /// nesting, order and level; empty suites too), the scenarios (scenario-only items and the cases as independent copies with their content,
    /// translations, test data links and source links). NOT copied: execution results (the new plan starts with every scenario «Ikke kjørt»),
    /// approvals (an approved case becomes «under arbeid» in the copy; review history is not carried over as if it were this plan's), revisions
    /// (the new plan starts at revision 1) and Azure DevOps mappings (they belong to the source plan id).
    /// </summary>
    public async Task<TestPlanDraft> DuplicateAsync(Guid planId, DuplicatePlanRequest request, string actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.PlanName)) throw new TestPlanException(400, "name-required", "Gi den nye testplanen et navn.");
        var source = Read(await Row(planId, ct));
        if (source.ProjectKey is { } key && !string.IsNullOrWhiteSpace(request.CreationRequestId) && await CreatedFromAsync(key, request.CreationRequestId.Trim(), ct) is { } already) return already;
        var ids = source.Suites.ToDictionary(s => s.Id, _ => "suite:c:" + Guid.NewGuid().ToString("N")[..12], StringComparer.Ordinal);
        string Map(string id) => ids.TryGetValue(id, out var n) ? n : id;
        var plan = source with
        {
            Id = Guid.NewGuid(), CreationRequestId = string.IsNullOrWhiteSpace(request.CreationRequestId) ? null : request.CreationRequestId.Trim()[..Math.Min(request.CreationRequestId.Trim().Length, 64)],
            PlanName = Name(request.PlanName), DeliveryLabel = string.IsNullOrWhiteSpace(request.SprintLabel) ? source.DeliveryLabel : Label(request.SprintLabel), Revision = 1,
            Suites = [.. source.Suites.Select(s => s with { Id = Map(s.Id), ParentId = s.ParentId is { } p ? Map(p) : null })],
            Cases = [.. source.Cases.Select(c => c with
            {
                SuiteId = Map(c.SuiteId),
                Review = c.Review == TestCaseReviewState.Accepted ? TestCaseReviewState.UnderReview : c.Review,
                ReviewHistory = [],
            })],
            PlannedScenarios = source.PlannedScenarios is { } items ? [.. items.Select(p => p with { SuiteId = Map(p.SuiteId) })] : null,
            CreatedBy = actor, CreatedAt = Now, UpdatedBy = actor, UpdatedAt = Now,
            // 2026-12-03: a copy is an ordinary plan — only the original is permanent (its description is copied like the rest of the content).
            PermanentKey = null, SeedKey = null,
            // 2026-12-04: a copy is the copier's own plan: not shared by them, and no longer a read-only shared copy.
            Published = null, SharedFrom = null,
        };
        if (PlanStructure.Validate(plan.Suites) is { } invalid) throw new TestPlanException(400, "invalid-suites", invalid);
        db.TestPlanDrafts.Add(new TestPlanDraftRecord
        {
            Id = plan.Id, GuideKey = plan.GuideKey, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Revision = 1, ContentJson = JsonSerializer.Serialize(plan, E.Json),
            CreatedBy = actor, CreatedAt = plan.CreatedAt, UpdatedBy = actor, UpdatedAt = plan.UpdatedAt,
        });
        AddRevision(plan, $"Kopiert fra «{source.PlanName}» (versjon {source.Revision})");
        await db.SaveChangesAsync(ct);
        return plan;
    }
}
