using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

public sealed partial class TestPlanSuggestionService
{
    /// <summary>
    /// 2026-12-09 (user: «what if somebody changes seeded data and will roll back only seeded data, not manually added data (example testplan)»):
    /// «Tilbakestill til BirkNext-standard» on a seeded or protected plan. Every case from BirkNext's definition gets the definition's content and
    /// group again; a BirkNext case that was removed is added back; the testers' own cases (no definition id) are kept exactly as they are, and so
    /// are the plan's name, tags, automation, runs and history. Each change goes through the normal save (case history, revision).
    /// </summary>
    public Task<TestPlanResetToDefaultResult> ResetToDefaultAsync(Guid id, TestPlanLifecycleRequest request, string actor, CancellationToken ct) =>
        ResetToDefaultAsync(id, request, actor, null, ct);

    /// <summary><paramref name="definition"/>: the definition to reset to (tests); null = BirkNext's definition with the plan's key.</summary>
    internal async Task<TestPlanResetToDefaultResult> ResetToDefaultAsync(Guid id, TestPlanLifecycleRequest request, string actor, PermanentTestPlanDefinition? definition, CancellationToken ct)
    {
        var row = await Row(id, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        var key = plan.SeedKey ?? plan.PermanentKey
            ?? throw new TestPlanException(409, "not-seeded", "Bare testplaner fra BirkNext kan tilbakestilles til BirkNext-standard.");
        var d = (definition?.Key == key ? definition : null) ?? PermanentTestPlans.All.FirstOrDefault(x => x.Key == key)
            ?? throw new TestPlanException(404, "seed-unknown", "BirkNext har ikke lenger denne plandefinisjonen.");
        await PermanentGate.WaitAsync(ct);
        try
        {
            var ordered = d.Ordered().ToList();
            var byId = ordered.ToDictionary(x => x.Case.Id, StringComparer.Ordinal);
            var own = plan.Cases.Count(c => StableId(c) is not { } sid || !byId.ContainsKey(sid));
            // 1. The definition's groups exist (a missing one is added at the end); the testers' groups stay.
            var suites = plan.Suites.ToList();
            foreach (var g in d.Groups.Where(g => suites.All(s => s.Id != g.Id)))
                suites.Add(new TestSuiteDraft(g.Id, g.Name, "reviewer", null) { Order = suites.Count });
            // 2. BirkNext's cases get the definition's content and group; nothing else in the case is touched (links, risk, test data, results).
            var parts = plan.Cases.Where(c => StableId(c) is { } sid && byId.ContainsKey(sid)).Select(c =>
            {
                var (group, def) = byId[StableId(c)!];
                return new TestCaseHumanPart
                {
                    ScenarioId = c.Source.ScenarioId, SuiteId = group.Id, Edits = def.Edits(d.BlockedBy, d.Kind), Risk = c.Risk,
                    TestDataAssetIds = [.. c.TestData.Select(t => t.AssetId)],
                };
            }).ToList();
            plan = await SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = suites,
                ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)], Cases = parts,
            }, actor, ct);
            // 3. BirkNext's cases that were removed are added back, as on the first seeding.
            var present = plan.Cases.Select(StableId).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var missing = ordered.Where(x => !present.Contains(x.Case.Id)).ToList();
            if (missing.Count > 0) (plan, _) = await AddDefinitionCasesAsync(d, plan, missing, actor, ct);
            // A BirkNext case a tester removed («Fjernet») is taken back in, the same step as «Ta med igjen».
            var excluded = plan.Cases.Where(c => c.Review == TestCaseReviewState.Excluded && StableId(c) is { } sid && byId.ContainsKey(sid)).Select(c => c.Source.ScenarioId).ToList();
            foreach (var scenarioId in excluded)
                plan = await ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, scenarioId, TestCaseReviewState.UnderReview, "Tilbakestilt til BirkNext-standard"), actor, ct);
            plan = await MarkAppliedAsync(plan, ordered.Select(x => x.Case.Id), ct);
            return new TestPlanResetToDefaultResult(plan, parts.Count, missing.Count + excluded.Count, own);
        }
        finally { PermanentGate.Release(); }
    }
}
