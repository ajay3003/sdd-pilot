using BirkNext.Api.Services.TestPlanning;
using BirkNext.CriticalE2E;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.CriticalE2E.Automation;

/// <summary>
/// UI Test Automation ↔ test plans (2026-12-04). Lists the test plans, shows one plan as scenarios with their test cases, and records which scenario
/// and/or test case a person chose to automate — a scenario alone, a test case alone, or a scenario and individual test cases under it, each its own
/// link. A link's status is derived by <see cref="AutomationLinkRules.Evaluate"/> from the linked flow, its runs and the plan as it is now. Manual
/// Testing reads the same status through <see cref="PlanStatusAsync"/>. Nothing here changes a test plan or runs a flow.
/// </summary>
public sealed class UiTestAutomationService(TestPlanSuggestionService plans, IAutomationLinkStore links, ICriticalE2EStore flows, TimeProvider time)
{
    public const string Actor = "Local session";

    public async Task<List<AutomationPlanOption>> PlansAsync(string environmentId, CancellationToken ct)
    {
        var mine = links.All().Where(l => l.EnvironmentId == environmentId).ToList();
        var counts = mine.GroupBy(l => l.PlanId).ToDictionary(g => g.Key, g => g.Count());
        var listed = (await plans.AutomationPlansAsync([.. counts.Keys], ct)).Select(x => new AutomationPlanOption(x.Plan.Id, x.Plan.PlanName, x.Plan.ProjectKey, x.Plan.ProjectName,
            AutomationPlanTree.Scenarios(x.Plan).Count, x.Plan.Cases.Count, counts.GetValueOrDefault(x.Plan.Id), x.Plan.UpdatedAt, x.Lifecycle)).ToList();
        // A deleted plan with links stays in the list (by the name its links recorded), so the links can be seen and cleaned up.
        foreach (var gone in mine.Where(l => listed.All(o => o.PlanId != l.PlanId)).GroupBy(l => l.PlanId))
            listed.Add(new AutomationPlanOption(gone.Key, gone.First().PlanName, gone.First().ProjectKey, null, 0, 0, gone.Count(), gone.Max(l => l.LinkedAt), TestPlanLifecycle.Deleted));
        return listed;
    }

    public async Task<AutomationPlanView?> PlanAsync(Guid planId, string environmentId, CancellationToken ct)
    {
        var mine = links.All().Where(l => l.PlanId == planId && l.EnvironmentId == environmentId).ToList();
        var found = await plans.AutomationPlanAsync(planId, ct);
        if (found is not { } x || x.Lifecycle == TestPlanLifecycle.Deleted)
            return mine.Count == 0 ? null : new AutomationPlanView
            {
                PlanId = planId, PlanName = found?.Plan.PlanName ?? mine[0].PlanName, ProjectKey = mine[0].ProjectKey, EnvironmentId = environmentId,
                Lifecycle = TestPlanLifecycle.Deleted, Orphaned = [.. mine.Select(l => Status(l, null, TestPlanLifecycle.Deleted))],
            };
        return AutomationPlanTree.Build(x.Plan, environmentId, mine, (l, fp) => Status(l, fp, x.Lifecycle)) with { Lifecycle = x.Lifecycle };
    }

    /// <summary>Chooses targets for automation: a scenario, a test case, or a scenario and test cases under it (each its own link). A target the
    /// plan does not hold is refused (ids are never trusted from the client); an already linked target is kept as it is. Only an active plan.</summary>
    public async Task<AutomationPlanView?> LinkAsync(AutomationLinkRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.EnvironmentId)) throw new ArgumentException("An environment is required.");
        if (request.Targets.Count == 0) throw new ArgumentException("Choose at least one scenario or test case.");
        var found = await plans.AutomationPlanAsync(request.PlanId, ct);
        if (found is not { } x) return null;
        if (x.Lifecycle != TestPlanLifecycle.Active) throw new InvalidOperationException("The test plan is archived or deleted: restore it in Manual Testing to choose more items.");
        var plan = x.Plan;
        var view = AutomationPlanTree.Build(plan, request.EnvironmentId, [], (l, fp) => Status(l, fp, x.Lifecycle));
        var items = view.Scenarios.SelectMany(s => s.Scenario is { } scenario ? s.Cases.Prepend(scenario) : s.Cases).ToList();
        foreach (var target in request.Targets.DistinctBy(t => (t.Kind, t.Id)))
        {
            var item = items.FirstOrDefault(i => i.Kind == target.Kind && i.Id == target.Id) ?? throw new ArgumentException("The test plan does not hold this scenario or test case.");
            links.Add(new AutomationLink
            {
                Id = Guid.NewGuid().ToString("N"), PlanId = plan.Id, PlanName = plan.PlanName, ProjectKey = plan.ProjectKey, Target = item.Kind, TargetId = item.Id,
                ScenarioId = item.Kind == AutomationTargetKind.TestCase ? item.ScenarioId : null, Title = item.Title, Fingerprint = item.Fingerprint,
                EnvironmentId = request.EnvironmentId.Trim(), LinkedAt = time.GetUtcNow(), LinkedBy = Actor,
            });
        }
        return await PlanAsync(plan.Id, request.EnvironmentId, ct);
    }

    /// <summary>Links an existing flow of the same environment (null unlinks). A confirmation belongs to the flow it was made for and is cleared.</summary>
    public AutomationLinkStatus? LinkFlow(AutomationFlowLinkRequest request)
    {
        var link = links.Get(request.LinkId);
        if (link is null) return null;
        if (request.FlowId is { } id)
        {
            var flow = flows.Flow(id) ?? throw new ArgumentException("No such flow.");
            if (flow.EnvironmentId != link.EnvironmentId) throw new ArgumentException("The flow belongs to another environment.");
        }
        var updated = links.Update(link.Id, l => l with { FlowId = request.FlowId, ConfirmedAt = null, ConfirmedBy = null })!;
        return Status(updated);
    }

    /// <summary>Creates a disabled diagnostic draft flow named after the scenario/case (steps are authored in the flow editor) and links it.</summary>
    public async Task<AutomationLinkStatus?> CreateFlowAsync(AutomationCreateFlowRequest request, ICriticalE2EService critical, CancellationToken ct)
    {
        var link = links.Get(request.LinkId);
        if (link is null) return null;
        if (string.IsNullOrWhiteSpace(request.ProfileId)) throw new ArgumentException("A Target Environment profile is required.");
        var plan = (await plans.AutomationPlanAsync(link.PlanId, ct))?.Plan;
        var description = Describe(plan, link);
        // The Test Data the test plan already linked (aliases + stable ids; values stay in Test Data and are checked before every run).
        var data = DataOf(plan, link);
        var flow = critical.SaveFlow(new CriticalE2EFlowDefinition
        {
            Id = "", Name = link.Title.Length > 200 ? link.Title[..200] : link.Title,
            Module = string.IsNullOrWhiteSpace(request.Module) ? plan?.ProjectName ?? link.ProjectKey ?? "UI" : request.Module.Trim(),
            Description = description, Kind = CriticalE2EFlowKind.Diagnostic, Mode = CriticalE2EExecutionMode.CompanionBrowser,
            ProfileId = request.ProfileId.Trim(), EnvironmentId = link.EnvironmentId, Enabled = false, Source = CriticalE2EFlowSource.RequirementDriven,
            Tags = ["test-plan"],
            TestDataAliases = data.Count == 0 ? null : [.. data.Select(d => d.Alias)],
            TestDataAssetIds = data.Count == 0 ? null : [.. data.Select(d => (string?)d.AssetId)],
        });
        var updated = links.Update(link.Id, l => l with { FlowId = flow.Id, ConfirmedAt = null, ConfirmedBy = null })!;
        return Status(updated);
    }

    /// <summary>A person confirms (or withdraws) "automated". Refused without a linked flow: an unbacked claim is never shown as automated.</summary>
    public AutomationLinkStatus? Confirm(AutomationConfirmRequest request)
    {
        var link = links.Get(request.LinkId);
        if (link is null) return null;
        if (request.Confirmed && link.FlowId is null) throw new InvalidOperationException("Link a flow before marking the item automated.");
        var updated = links.Update(link.Id, l => request.Confirmed ? l with { ConfirmedAt = time.GetUtcNow(), ConfirmedBy = Actor } : l with { ConfirmedAt = null, ConfirmedBy = null })!;
        return Status(updated);
    }

    /// <summary>Stops automating the target (the flow, if any, stays; only the link goes).</summary>
    public bool Unlink(string linkId) => links.Remove(linkId);

    /// <summary>Manual Testing: the automation status of every linked scenario and test case of one plan, in every environment.</summary>
    public async Task<List<PlanAutomationStatus>> PlanStatusAsync(Guid planId, CancellationToken ct)
    {
        var mine = links.All().Where(l => l.PlanId == planId).ToList();
        if (mine.Count == 0) return [];
        var found = await plans.AutomationPlanAsync(planId, ct);
        Dictionary<(AutomationTargetKind, string), string> current = found is { } x ? AutomationPlanTree.Fingerprints(x.Plan) : [];
        return [.. mine.Select(l =>
        {
            var s = Status(l, current.TryGetValue((l.Target, l.TargetId), out var fp) ? fp : null, found?.Lifecycle);
            return new PlanAutomationStatus(l.Target, l.TargetId, s.State, s.Reason, l.EnvironmentId, s.FlowName, s.FlowVersion);
        })];
    }

    /// <summary>Flow → test plan items it automates (shown with the flow).</summary>
    public IReadOnlyList<AutomationLink> LinksOfFlow(string flowId) => [.. links.All().Where(l => l.FlowId == flowId)];

    /// <summary>The status right after a change on the automation side (the plan itself did not change in that call).</summary>
    private AutomationLinkStatus Status(AutomationLink link) => Status(link, link.Fingerprint, TestPlanLifecycle.Active);

    private AutomationLinkStatus Status(AutomationLink link, string? currentFingerprint, TestPlanLifecycle? plan)
    {
        var flow = link.FlowId is null ? null : flows.Flow(link.FlowId);
        var runs = flow is null ? [] : flows.FlowHistory(flow.Id);
        var (state, reason) = AutomationLinkRules.Evaluate(link, flow, runs, currentFingerprint, plan);
        var latest = runs.OrderByDescending(r => r.StartedAt).FirstOrDefault();
        return new AutomationLinkStatus { Link = link, State = state, Reason = reason, FlowName = flow?.Name, FlowVersion = flow?.Version, LastRunStatus = latest?.Status, LastRunAt = latest?.StartedAt };
    }

    /// <summary>The resolved Test Data links of the target's test case(s) in the plan, one per asset.</summary>
    internal static List<TestCaseDataLink> DataOf(TestPlanDraft? plan, AutomationLink link)
    {
        if (plan is null) return [];
        var cases = link.Target == AutomationTargetKind.TestCase
            ? plan.Cases.Where(c => c.Source.ScenarioId == link.TargetId)
            : plan.Cases.Where(c => c.ParentScenario == link.TargetId);
        return [.. cases.SelectMany(c => c.TestData).Where(d => d.Resolved && d.AssetId.Length > 0 && d.Alias.Length > 0).DistinctBy(d => d.AssetId)];
    }

    private static string Describe(TestPlanDraft? plan, AutomationLink link)
    {
        var lines = new List<string> { $"Automates {(link.Target == AutomationTargetKind.Scenario ? "scenario" : "test case")} «{link.Title}» of test plan «{link.PlanName}»." };
        var c = plan?.Cases.FirstOrDefault(x => x.Source.ScenarioId == link.TargetId && link.Target == AutomationTargetKind.TestCase)
            ?? plan?.Cases.FirstOrDefault(x => x.ParentScenario == link.TargetId && link.Target == AutomationTargetKind.Scenario);
        if (c is not null)
        {
            var steps = c.EffectiveSteps;
            if (steps.Count > 0) lines.Add("Steps in the test plan: " + string.Join(" → ", steps.Take(12)));
            if (!string.IsNullOrWhiteSpace(c.EffectiveExpected)) lines.Add("Expected: " + c.EffectiveExpected);
        }
        var text = string.Join("\n", lines);
        return text.Length > 2000 ? text[..2000] : text;
    }
}

/// <summary>A test plan as scenarios with the test cases under them (pure).</summary>
public static class AutomationPlanTree
{
    /// <summary>The plan's scenarios in plan order: planned scenarios, then the scenarios its cases belong to.</summary>
    public static List<string> Scenarios(TestPlanDraft plan)
    {
        var ids = new List<string>();
        foreach (var s in (plan.PlannedScenarios ?? []).OrderBy(s => s.Order)) if (!string.IsNullOrWhiteSpace(s.ScenarioId) && !ids.Contains(s.ScenarioId)) ids.Add(s.ScenarioId);
        foreach (var c in plan.Cases) if (c.ParentScenario is { Length: > 0 } id && !ids.Contains(id)) ids.Add(id);
        return ids;
    }

    private static (string Title, string Fingerprint) Scenario(TestPlanDraft plan, string scenarioId)
    {
        var planned = plan.PlannedScenarios?.FirstOrDefault(s => s.ScenarioId == scenarioId);
        var own = plan.Cases.FirstOrDefault(c => c.Source.Kind != ScenarioSourceKind.Manual && c.Source.ScenarioId == scenarioId);
        var under = plan.Cases.FirstOrDefault(c => c.ScenarioKey == scenarioId);
        var edit = plan.ScenarioEdits?.FirstOrDefault(e => e.ScenarioKey == scenarioId);
        var title = edit?.Title ?? planned?.Title ?? own?.Generated.Title ?? under?.ScenarioTitle ?? scenarioId;
        var expected = edit?.ExpectedResult ?? planned?.ExpectedBehaviour ?? own?.Generated.ExpectedResult;
        return (title, AutomationLinkRules.Fingerprint("scenario", title, expected, edit?.Given, edit?.When, edit?.Then, own?.Source.Fingerprint));
    }

    private static string Detail(TestCaseDraft c)
    {
        var parts = new List<string>();
        if (c.Edits.TestKind is { } kind) parts.Add(kind switch { ScenarioTestKind.Manual => "Manuell", ScenarioTestKind.Technical => "Teknisk", _ => "Begge" });
        if (c.EffectiveType != TestCaseType.NotClassified) parts.Add(c.EffectiveType == TestCaseType.EndToEnd ? "End-to-end" : c.EffectiveType.ToString());
        if (c.EffectiveExecutionMethod != TestExecutionMethod.NotDecided) parts.Add(c.EffectiveExecutionMethod == TestExecutionMethod.ToolAssisted ? "Tool-assisted" : c.EffectiveExecutionMethod.ToString());
        return string.Join(" · ", parts);
    }

    /// <summary>Every target's current fingerprint (used to tell whether a linked target changed or left the plan).</summary>
    public static Dictionary<(AutomationTargetKind, string), string> Fingerprints(TestPlanDraft plan)
    {
        var map = new Dictionary<(AutomationTargetKind, string), string>();
        foreach (var id in Scenarios(plan)) map[(AutomationTargetKind.Scenario, id)] = Scenario(plan, id).Fingerprint;
        foreach (var c in plan.Cases) map[(AutomationTargetKind.TestCase, c.Source.ScenarioId)] = ManualRunRules.CaseFingerprint(c);
        return map;
    }

    public static AutomationPlanView Build(TestPlanDraft plan, string environmentId, IReadOnlyList<AutomationLink> links, Func<AutomationLink, string?, AutomationLinkStatus> status)
    {
        var byTarget = links.GroupBy(l => (l.Target, l.TargetId)).ToDictionary(g => g.Key, g => g.First());
        var used = new HashSet<string>(StringComparer.Ordinal);
        AutomationLinkStatus? StatusOf(AutomationTargetKind kind, string id, string fingerprint)
        {
            if (!byTarget.TryGetValue((kind, id), out var link)) return null;
            used.Add(link.Id);
            return status(link, fingerprint);
        }
        AutomationPlanItem CaseItem(TestCaseDraft c)
        {
            var (candidacy, reason) = AutomationLinkRules.CaseCandidacy(c);
            var fp = ManualRunRules.CaseFingerprint(c);
            return new AutomationPlanItem
            {
                Kind = AutomationTargetKind.TestCase, Id = c.Source.ScenarioId, ScenarioId = c.ParentScenario, Title = c.EffectiveTitle, Detail = Detail(c),
                Candidacy = candidacy, CandidacyReason = reason, Fingerprint = fp, Status = StatusOf(AutomationTargetKind.TestCase, c.Source.ScenarioId, fp),
            };
        }

        var result = new List<AutomationPlanScenario>();
        foreach (var id in Scenarios(plan))
        {
            var cases = plan.Cases.Where(c => c.ParentScenario == id).ToList();
            var (title, fp) = Scenario(plan, id);
            var (candidacy, reason) = AutomationLinkRules.ScenarioCandidacy(cases);
            result.Add(new AutomationPlanScenario
            {
                ScenarioId = id, Title = title,
                Scenario = new AutomationPlanItem { Kind = AutomationTargetKind.Scenario, Id = id, Title = title, Candidacy = candidacy, CandidacyReason = reason, Fingerprint = fp,
                    Detail = cases.Count == 1 ? "1 test case" : $"{cases.Count} test cases", Status = StatusOf(AutomationTargetKind.Scenario, id, fp) },
                Cases = [.. cases.Select(CaseItem)],
            });
        }
        var loose = plan.Cases.Where(c => c.ParentScenario is null or "").ToList();
        if (loose.Count > 0) result.Add(new AutomationPlanScenario { Title = "Test cases without a scenario", Cases = [.. loose.Select(CaseItem)] });

        return new AutomationPlanView
        {
            PlanId = plan.Id, PlanName = plan.PlanName, ProjectKey = plan.ProjectKey, Revision = plan.Revision, EnvironmentId = environmentId, Scenarios = result,
            Orphaned = [.. links.Where(l => !used.Contains(l.Id)).Select(l => status(l, null))],
        };
    }
}
