using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// UI Test Automation (2026-12-04) reads test plans to choose scenarios and test cases to automate. Read-only: nothing here changes a plan; the
/// automation links live on the automation side.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>Active ordinary test plans of every project (project plans, shared copies and permanent plans; not developer-test reviews, which
    /// hold no test cases), plus the archived ones named in <paramref name="alsoArchived"/> (plans automation links point to). Unreadable rows are
    /// skipped, never guessed.</summary>
    public async Task<List<(TestPlanDraft Plan, TestPlanLifecycle Lifecycle)>> AutomationPlansAsync(IReadOnlyCollection<Guid> alsoArchived, CancellationToken ct)
    {
        var ids = alsoArchived.ToList();
        var list = new List<(TestPlanDraft, TestPlanLifecycle)>();
        var rows = await db.TestPlanDrafts.AsNoTracking()
            .Where(d => d.GuideKey.StartsWith("project:") && (d.Lifecycle == ActiveState || d.Lifecycle == ArchivedState && ids.Contains(d.Id)))
            .OrderByDescending(d => d.UpdatedAt).ToListAsync(ct);
        foreach (var row in rows)
        {
            try
            {
                if (Read(row) is { Purpose: null } plan) list.Add((plan, row.Lifecycle == ActiveState ? TestPlanLifecycle.Active : TestPlanLifecycle.Archived));
            }
            catch (System.Text.Json.JsonException) { }
        }
        return list;
    }

    /// <summary>2026-12-06: the active testplans of the project (all projects when none is given) that have API Quality Review cases, with those cases —
    /// for API Quality Review's «Testplaner» view. Read-only.</summary>
    public async Task<List<ApiTestPlanView>> ApiTestPlansAsync(string? projectKey, CancellationToken ct)
    {
        var key = string.IsNullOrWhiteSpace(projectKey) ? null : TestScenarioDiscoveryService.Key(projectKey);
        // A project's plans are stored under the owner key «project:{key}» (ProjectOwner), never under the bare key: comparing with the bare key
        // found no plan whenever a project was selected (fixed 2026-12-06).
        var owner = key is null ? null : ProjectOwner(key);
        var rows = await db.TestPlanDrafts.AsNoTracking()
            .Where(d => d.Lifecycle == ActiveState && (owner == null ? d.GuideKey.StartsWith("project:") : d.GuideKey == owner))
            .OrderBy(d => d.PlanName).ToListAsync(ct);
        var list = new List<ApiTestPlanView>();
        foreach (var row in rows)
        {
            try { if (Read(row) is { Purpose: null } plan && (key is null || plan.ProjectKey == key) && ApiTestPlans.View(plan) is { } view) list.Add(view); }
            catch (System.Text.Json.JsonException) { }
        }
        return list;
    }

    /// <summary>One plan as stored, in any lifecycle (a deleted plan's row stays; it is read so links to it can say so). Null when no such row exists
    /// or it cannot be read.</summary>
    public async Task<(TestPlanDraft Plan, TestPlanLifecycle Lifecycle)?> AutomationPlanAsync(Guid planId, CancellationToken ct)
    {
        var row = await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(d => d.Id == planId, ct);
        if (row is null) return null;
        try
        {
            if (Read(row) is not { Purpose: null } plan) return null;
            var lifecycle = row.Lifecycle == ActiveState ? TestPlanLifecycle.Active : row.Lifecycle == ArchivedState ? TestPlanLifecycle.Archived : TestPlanLifecycle.Deleted;
            return (plan, lifecycle);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
