using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-09 (user: «Testplan in Manual testing must be manual..but in some cases we see technical scenarios connected to manual testplan. in that
/// case that scenario with parent should be moved»; «Same logic applies for technical testing.. it should not have manual support»): when scenarios
/// are added to a testplan, a scenario placed in the OTHER workspace (a person's move, or the classification rules — the same decisions Testoversikt
/// counts) goes to the plan's twin there instead: «X – Manuell» ↔ «X – Teknisk» (<see cref="TestPlanKinds.TwinName"/>), found by name or created,
/// as the page's «Flytt til …» does. Undecided scenarios and «Manuell og teknisk» stay where they were asked to go. Nothing is removed from any plan.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>The request for the asked plan (the scenarios that belong there), and what was sent to the twin. A null request = nothing was left
    /// for the asked plan (the notice then carries the asked plan, unchanged).</summary>
    private async Task<(CreateProjectTestPlanRequest? Request, (TestPlanDraft Plan, string? Text)? Notice)> RouteToWorkspacesAsync(
        CreateProjectTestPlanRequest request, string actor, CancellationToken ct)
    {
        if (request.CandidateIds.Count == 0 || string.IsNullOrWhiteSpace(request.DiscoveryId)) return (request, null);
        var key = TestScenarioDiscoveryService.Key(request.ProjectKey);
        TestPlanDraft? target = null;
        if (request.DraftId is { } draftId)
        {
            try { target = Read(await Row(draftId, ct)); }
            catch (TestPlanException) { return (request, null); } // the core call reports the missing plan
        }
        var technicalTarget = TestPlanKinds.InTechnicalTesting(target?.Kind ?? request.Kind);
        if ((target?.Kind ?? request.Kind) is ScenarioTestKind.Both) return (request, null);
        var discovery = discoveries?.Find(key, request.DiscoveryId) ?? (discoveryStore is null ? null : await discoveryStore.FindAsync(key, request.DiscoveryId, ct));
        if (discovery is null) return (request, null);
        var decisions = await MethodDecisionsAsync(key, ct);
        var placed = TestScenarioDiscoveryEngine.DecisionsByIdentity(decisions);
        // A choice whose identity could not be resolved still names its candidate (the newest choice per candidate wins).
        var byCandidate = decisions.Where(d => d.SourceIdentity is null).GroupBy(d => d.CandidateId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(d => d.At).Last().Kind, StringComparer.Ordinal);
        var wanted = request.CandidateIds.ToHashSet(StringComparer.Ordinal);
        var otherKind = technicalTarget ? ScenarioTestKind.Manual : ScenarioTestKind.Technical;
        var elsewhere = discovery.Candidates
            .Where(c => wanted.Contains(c.CandidateId)
                && (c.SourceIdentity is { Length: > 0 } id && placed.TryGetValue(id, out var kind) ? kind : byCandidate.TryGetValue(c.CandidateId, out var own) ? own : (ScenarioTestKind?)null) == otherKind)
            .Select(c => c.CandidateId).ToList();
        if (elsewhere.Count == 0) return (request, null);

        var planName = target?.PlanName ?? (string.IsNullOrWhiteSpace(request.PlanName) ? $"{discovery.ProjectName ?? key} – test plan" : request.PlanName.Trim());
        var twinName = TestPlanKinds.TwinName(planName, !technicalTarget);
        if (string.Equals(twinName, planName, StringComparison.Ordinal)) twinName = $"{planName} – {(technicalTarget ? "manuell" : "teknisk")}";
        var twin = await ActivePlanNamedAsync(key, twinName, !technicalTarget, ct)
            ?? await CreateProjectCoreAsync(new CreateProjectTestPlanRequest
            {
                ProjectKey = request.ProjectKey, ProjectName = request.ProjectName, PlanName = twinName, AllowEmpty = true,
                CreationRequestId = Truncate($"twin-{(technicalTarget ? "m" : "t")}-{target?.Id.ToString("N") ?? request.CreationRequestId ?? Guid.NewGuid().ToString("N")}", 64),
                Kind = otherKind,
            }, actor, ct);
        await CreateProjectCoreAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = request.ProjectKey, ProjectName = request.ProjectName, DiscoveryId = request.DiscoveryId, CandidateIds = elsewhere, DraftId = twin.Id,
            ScenarioOnly = request.ScenarioOnly,
        }, actor, ct);
        var text = $"{elsewhere.Count} scenario{(elsewhere.Count == 1 ? "" : "er")} hører hjemme i {(technicalTarget ? "Manuell testing" : "Teknisk testing")} og er lagt i «{twinName}» der.";

        var rest = request.CandidateIds.Where(id => !elsewhere.Contains(id, StringComparer.Ordinal)).ToList();
        if (rest.Count > 0 || request.ManualCaseTitle is not null) return (request with { CandidateIds = rest }, (twin, text));
        if (target is not null) return (null, (Read(await Row(target.Id, ct)), text));
        // A new plan whose every scenario belonged in the other workspace: it is still created (empty), as the tester named it.
        return (request with { CandidateIds = [], AllowEmpty = true, PlanName = planName }, (twin, text));
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];

    private async Task<TestPlanDraft?> ActivePlanNamedAsync(string key, string name, bool technical, CancellationToken ct)
    {
        var owner = ProjectOwner(key);
        foreach (var row in await db.TestPlanDrafts.AsNoTracking().Where(d => d.GuideKey == owner && d.Lifecycle == ActiveState && d.PlanName == name).OrderByDescending(d => d.UpdatedAt).ToListAsync(ct))
        {
            TestPlanDraft plan;
            try { plan = Read(row); } catch (System.Text.Json.JsonException) { continue; }
            if (plan.ProjectKey == key && (technical ? TestPlanKinds.InTechnicalTesting(plan.Kind) : TestPlanKinds.InManualTesting(plan.Kind))) return plan;
        }
        return null;
    }
}
