using System.Text.Json;
using BirkNext.Api.Models;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// «Hent på nytt fra BirkNext» (2026-12-04): a seeded plan that a tester deleted is not seeded again on its own (one plan per definition, in any
/// lifecycle). This brings a fresh copy back from the definition on request, for one plan only: the deleted plan stays deleted with its history
/// and revisions, but no longer counts as the definition's plan, and the next seeding creates the plan again. Protected plans are never deleted,
/// so this is for seeded plans only; an active or archived seeded plan is not replaced (archived ones use «Gjenopprett»).
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>The seeded plans this project's import matches, and the state of each one's plan in this installation.</summary>
    public async Task<IReadOnlyList<SeededPlanState>> SeededPlansAsync(string projectKey, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        (string? Application, IReadOnlyCollection<string> Paths) facts;
        try { facts = await ImportFactsAsync(key, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return []; }
        var result = new List<SeededPlanState>();
        foreach (var d in PermanentTestPlans.All.Where(d => !d.Protected && d.Matches(facts.Application, facts.Paths)).Concat(await ToolSeededDefinitionsAsync(key, facts.Application, ct)))
        {
            var rows = await SeededRowsAsync(d.Key, ct);
            var state = rows.Count == 0 ? SeededPlanLifecycle.Missing
                : rows.Any(r => r.Lifecycle == ActiveState) ? SeededPlanLifecycle.Active
                : rows.Any(r => r.Lifecycle == ArchivedState) ? SeededPlanLifecycle.Archived
                : SeededPlanLifecycle.Deleted;
            result.Add(new SeededPlanState(d.Key, d.PlanName, d.DeliveryLabel, d.Cases.Count, state));
        }
        return result;
    }

    /// <summary>
    /// Brings back a deleted seeded plan as a fresh copy of its definition. Refused for a protected definition, a definition this project does not
    /// match, and a plan that still exists as active or archived.
    /// </summary>
    public async Task<TestPlanDraft> RefetchSeededPlanAsync(string projectKey, string definitionKey, string actor, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        var d = await DefinitionByKeyAsync(key, definitionKey, ct)
            ?? throw new TestPlanException(404, "seed-unknown", "BirkNext har ingen seedet testplan med denne nøkkelen.");
        if (d.Protected) throw new TestPlanException(409, "seed-protected", "Felles testplaner fra BirkNext kan ikke slettes, så de hentes aldri på nytt.");
        var facts = await ImportFactsAsync(key, ct);
        if (!d.Matches(facts.Application, facts.Paths))
            throw new TestPlanException(409, "seed-other-application", $"«{d.PlanName}» gjelder {d.ApplicationName}, ikke dette prosjektet.");

        await PermanentGate.WaitAsync(ct);
        try
        {
            var rows = await SeededRowsAsync(definitionKey, ct, tracked: true);
            if (rows.FirstOrDefault(r => r.Lifecycle != DeletedState) is { } existing)
                throw new TestPlanException(409, "seed-exists", existing.Lifecycle == ArchivedState
                    ? $"«{existing.PlanName}» ligger under Arkiverte. Bruk «Gjenopprett» der."
                    : $"«{existing.PlanName}» finnes allerede blant testplanene.");
            // The deleted plan stays deleted with all its revisions; it only stops being the definition's plan (a revision records why).
            foreach (var row in rows)
            {
                var current = Read(row);
                await WriteAsync(row, current with
                {
                    SeedKey = null, PermanentCases = null, Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now,
                }, ct, "Hentet på nytt fra BirkNext: denne slettede utgaven er erstattet av en ny kopi");
            }
            var plan = await EnsurePermanentPlanAsync(d, key, facts.Application ?? d.ApplicationKey, ct);
            PermanentPlanErrors.TryRemove(d.Key, out _);
            // 2026-12-09: the Test Data the plan names comes back with it (missing items only; edited ones are kept).
            testDataSeeds?.RestoreNamedIn(JsonSerializer.Serialize(d, PermanentTestPlans.Json));
            return plan;
        }
        finally { PermanentGate.Release(); }
    }

    /// <summary>Rows of the definition's seeded plan in every lifecycle (deleted included).</summary>
    private async Task<List<TestPlanDraftRecord>> SeededRowsAsync(string definitionKey, CancellationToken ct, bool tracked = false)
    {
        var marker = $"\"{definitionKey}\"";
        var query = db.TestPlanDrafts.IgnoreQueryFilters().Where(r => r.ContentJson.Contains(marker));
        var rows = tracked ? await query.ToListAsync(ct) : await query.AsNoTracking().ToListAsync(ct);
        return [.. rows.Where(r => Read(r).SeedKey == definitionKey)];
    }
}
