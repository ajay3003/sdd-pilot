using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>A BirkNext testplan definition that applies to a project, and its plan in this installation (null = not created or deleted).</summary>
public sealed record SeedPlanState(PermanentTestPlanDefinition Definition, TestPlanDraft? Plan, int MissingCases);

/// <summary>2026-12-09 (shared seed engine): the testplan and classification-rule parts of «Restore missing» and «Reset to default».</summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>2026-12-11 (API area seeds): the application key and source paths of the project's current import — what every application seed
    /// is recognised by. (null, []) when the project has no import.</summary>
    public async Task<(string? Application, IReadOnlyCollection<string> Paths)> ImportFactsForAsync(string projectKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(projectKey)) return (null, []);
        try { return await ImportFactsAsync(TestScenarioDiscoveryService.Key(projectKey), ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return (null, []); }
    }

    /// <summary>2026-12-09 (seed engine): the Source Analysis snapshot(s) of the project's current import — what an application's seed is
    /// recognised by (components and projects, never the archive name).</summary>
    public async Task<IReadOnlyList<BirkNext.Integrations.IqrSourceSnapshot>> ProjectImportSnapshotsAsync(string projectKey, CancellationToken ct)
    {
        if (specificationCatalogs is null || string.IsNullOrWhiteSpace(projectKey)) return [];
        if (await specificationCatalogs.CurrentAsync(TestScenarioDiscoveryService.Key(projectKey), ct) is not { SnapshotId: { } snapshotId }) return [];
        return [.. (await baselines.SnapshotsAsync(ct)).Where(s => s.Id == snapshotId)];
    }

    /// <summary>Every BirkNext testplan (seeded and protected) this project's import matches, with its active plan and its missing cases.</summary>
    public async Task<IReadOnlyList<SeedPlanState>> SeedPlansAsync(string projectKey, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        await RegisterGatewaySmokePlansAsync(projectKey, ct);
        (string? Application, IReadOnlyCollection<string> Paths) facts;
        try { facts = await ImportFactsAsync(key, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return []; }
        var result = new List<SeedPlanState>();
        foreach (var d in PermanentTestPlans.All.Where(d => d.Matches(facts.Application, facts.Paths)).Concat(await ToolSeededDefinitionsAsync(key, facts.Application, ct)))
        {
            var marker = $"\"{d.Key}\"";
            var rows = await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains(marker) && r.Lifecycle == ActiveState).ToListAsync(ct);
            var plan = rows.Select(Read).Where(p => p.PermanentKey == d.Key || p.SeedKey == d.Key).OrderBy(p => p.CreatedAt).FirstOrDefault();
            result.Add(new SeedPlanState(d, plan, plan is null ? d.Cases.Count : MissingDefinitionCases(d, plan).Count));
        }
        return result;
    }

    private static List<string> MissingDefinitionCases(PermanentTestPlanDefinition d, TestPlanDraft plan)
    {
        var present = plan.Cases.Where(c => c.Review != TestCaseReviewState.Excluded).Select(StableId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. d.Ordered().Select(x => x.Case.Id).Where(id => !present.Contains(id))];
    }

    /// <summary>«Restore missing» for one BirkNext testplan: a deleted plan comes back as a fresh copy («Hent på nytt»); in an existing plan,
    /// BirkNext's cases that were deleted or removed («Fjernet») come back. Nothing that exists is changed. Returns the number of cases added back.</summary>
    public async Task<int> RestoreMissingSeedPlanAsync(string projectKey, string definitionKey, string actor, CancellationToken ct)
    {
        var state = (await SeedPlansAsync(projectKey, ct)).FirstOrDefault(s => s.Definition.Key == definitionKey)
            ?? throw new TestPlanException(404, "seed-unknown", "BirkNext har ingen testplan med denne nøkkelen for dette prosjektet.");
        if (state.Plan is null)
        {
            if (state.Definition.Protected)
            {
                var facts = await ImportFactsAsync(TestScenarioDiscoveryService.Key(projectKey), ct);
                await EnsurePermanentPlanAsync(state.Definition, TestScenarioDiscoveryService.Key(projectKey), facts.Application ?? state.Definition.ApplicationKey, ct);
            }
            else await RefetchSeededPlanAsync(projectKey, definitionKey, actor, ct);
            return state.Definition.Cases.Count;
        }
        var d = state.Definition;
        await PermanentGate.WaitAsync(ct);
        try
        {
            var plan = state.Plan;
            var byId = d.Ordered().ToDictionary(x => x.Case.Id, StringComparer.Ordinal);
            var present = plan.Cases.Select(StableId).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var missing = d.Ordered().Where(x => !present.Contains(x.Case.Id)).ToList();
            if (missing.Count > 0) (plan, _) = await AddDefinitionCasesAsync(d, plan, missing, actor, ct);
            var excluded = plan.Cases.Where(c => c.Review == TestCaseReviewState.Excluded && StableId(c) is { } sid && byId.ContainsKey(sid)).Select(c => c.Source.ScenarioId).ToList();
            foreach (var scenarioId in excluded)
                plan = await ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, scenarioId, TestCaseReviewState.UnderReview, "Lagt tilbake fra BirkNext"), actor, ct);
            return missing.Count + excluded.Count;
        }
        finally { PermanentGate.Release(); }
    }

    /// <summary>«Reset to default» for one BirkNext testplan (see <see cref="ResetToDefaultAsync(Guid, TestPlanLifecycleRequest, string, CancellationToken)"/>);
    /// a plan that does not exist is restored first.</summary>
    public async Task<TestPlanResetToDefaultResult> ResetSeedPlanToDefaultAsync(string projectKey, string definitionKey, string actor, CancellationToken ct)
    {
        var state = (await SeedPlansAsync(projectKey, ct)).FirstOrDefault(s => s.Definition.Key == definitionKey)
            ?? throw new TestPlanException(404, "seed-unknown", "BirkNext har ingen testplan med denne nøkkelen for dette prosjektet.");
        if (state.Plan is null)
        {
            await RestoreMissingSeedPlanAsync(projectKey, definitionKey, actor, ct);
            state = (await SeedPlansAsync(projectKey, ct)).First(s => s.Definition.Key == definitionKey);
        }
        var plan = state.Plan ?? throw new TestPlanException(409, "seed-missing", "Testplanen kunne ikke opprettes.");
        return await ResetToDefaultAsync(plan.Id, new TestPlanLifecycleRequest(plan.Revision), actor, ct);
    }

    /// <summary>The project's classification seed and its settings now (null when no seed applies or the setting is unavailable).</summary>
    public async Task<(ClassificationSeedDefinition Seed, ScenarioClassificationSettings Settings)?> ClassificationSeedStateAsync(string projectKey, CancellationToken ct)
    {
        if (classification is null) return null;
        var key = TestScenarioDiscoveryService.Key(projectKey);
        if (await ClassificationSeedAsync(key, ct) is not { } seed) return null;
        return (seed, classification.Effective(key, seed));
    }

    /// <summary>«Restore missing» for the classification rules: BirkNext's rules a person removed come back as shipped; every other rule and setting
    /// is kept. Returns the number of rules added back.</summary>
    public async Task<int> RestoreMissingClassificationRulesAsync(string projectKey, string actor, CancellationToken ct)
    {
        if (await ClassificationSeedStateAsync(projectKey, ct) is not { } state) return 0;
        var missing = state.Seed.Rules.Where(r => state.Settings.Rules.All(x => x.Id != r.Id)).Select(r => r with { Origin = ClassificationRuleOrigin.Seeded }).ToList();
        if (missing.Count == 0) return 0;
        var key = TestScenarioDiscoveryService.Key(projectKey);
        classification!.Save(key, state.Settings with { Rules = [.. state.Settings.Rules, .. missing] }, false, state.Seed, actor, Now);
        return missing.Count;
    }

    /// <summary>«Reset to default» for the classification rules (the same as «Restore default rules»: the person's own rules are kept).</summary>
    public async Task<int> ResetClassificationRulesAsync(string projectKey, string actor, CancellationToken ct)
    {
        if (await ClassificationSeedStateAsync(projectKey, ct) is not { } state) return 0;
        classification!.Save(TestScenarioDiscoveryService.Key(projectKey), state.Settings, true, state.Seed, actor, Now);
        return state.Seed.Rules.Count;
    }
}
