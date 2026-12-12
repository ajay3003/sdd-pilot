using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// Phase 2 / D3 (docs/birknext-phase2-cross-module-decisions-2026-11-30.md): «Prepare test from finding» for API Quality Review, Frontend Quality Review
/// and Integration Review. One read per page of the selected application's plans and of the cases already prepared from findings (shared by every
/// finding row); a prepared case is added to a plan the tester chooses, with the finding as its origin, through the plan's own «add case» endpoint.
/// Nothing is prepared automatically and nothing is marked passed: the case starts «not run».
/// </summary>
public sealed class FindingTestPreparation(IServiceProvider services, Func<Task<(string? ProjectKey, string? EnvironmentId)>>? project = null)
{
    /// <summary>Technical: the plan lives in Technical Testing, so its case opens there and never in the Manual Testing editor.</summary>
    public sealed record Plan(Guid Id, string Name, bool Technical = false);
    public sealed record Context(string? ProjectKey, IReadOnlyList<Plan> Plans, IReadOnlyList<FindingOriginLink> Links, string? Problem)
    {
        public FindingOriginLink? LinkOf(string originKey) => Links.FirstOrDefault(l => l.OriginKey == originKey);

        /// <summary>The link's case in the workspace its plan belongs to.</summary>
        public string CaseHref(FindingOriginLink link) => FindingTestPreparation.CaseHref(link, Plans.FirstOrDefault(p => p.Id == link.DraftId)?.Technical ?? false);
    }

    private Task<Context>? _context;

    T? Get<T>() where T : class => services.GetService(typeof(T)) as T;

    /// <summary>The plans and prepared links of the selected application (read once; <paramref name="refresh"/> reads again).</summary>
    public Task<Context> GetAsync(bool refresh = false) => refresh || _context is null || _context.IsFaulted ? _context = LoadAsync() : _context;

    private async Task<Context> LoadAsync()
    {
        string? key;
        string? environment;
        try
        {
            if (project is not null) (key, environment) = await project();
            else
            {
                var snapshot = await new ManualTestingWorkspace(services).LoadAsync(discovery: false, requirements: false);
                (key, environment) = (snapshot.ProjectKey, snapshot.EnvironmentId);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { return new(null, [], [], "The selected application could not be read."); }
        if (key is null) return new(null, [], [], "No application is selected: choose one in Prosjektkilder, then prepare tests in its plans.");
        if (Get<ITestPlanSuggestionsApiService>() is not { } api) return new(key, [], [], "Test planning is not available in this host.");
        var (workspace, error) = await api.ProjectAsync(key, environment);
        if (workspace is null) return new(key, [], [], error ?? "The application's test plans could not be read.");
        var (links, _) = await api.FindingOriginsAsync(key);
        return new(key, [.. workspace.Drafts.Select(d => new Plan(d.Id, d.PlanName, TestPlanKinds.InTechnicalTesting(d.Kind)))], links ?? [], null);
    }

    /// <summary>Adds one case prepared from <paramref name="origin"/> to the chosen plan (its current revision read first); the same finding again
    /// returns the case already prepared. The result is the case's link, or what went wrong.</summary>
    public async Task<(FindingOriginLink? Link, string? Problem)> PrepareAsync(TestCaseOrigin origin, string title, string? purpose, ScenarioTestKind kind, Guid planId)
    {
        if (Get<ITestPlanSuggestionsApiService>() is not { } api) return (null, "Test planning is not available in this host.");
        if (string.IsNullOrWhiteSpace(title)) return (null, "Give the test case a title.");
        var (plan, readError) = await api.DraftAsync(planId);
        if (plan is null) return (null, readError ?? "The chosen test plan could not be read.");
        var (draft, error) = await api.AddManualCaseAsync(planId, new AddManualTestCaseRequest(plan.Revision, title.Trim(), purpose, null, TestKind: kind, Origin: origin));
        if (draft is null) return (null, error ?? "The test case could not be added.");
        var prepared = draft.Cases.FirstOrDefault(c => c.Origin?.Key == origin.Key);
        _context = null; // the next read shows the new link
        return prepared is null ? (null, "The plan was saved, but the prepared case was not found in it.")
            : (new FindingOriginLink(origin.Key, draft.Id, draft.PlanName, prepared.Source.ScenarioId, prepared.EffectiveTitle), null);
    }

    /// <summary>The exact case of a link in Plan &amp; prepare of the plan's own workspace (a technical plan opens in Technical Testing).</summary>
    public static string CaseHref(FindingOriginLink link, bool technical) => $"{TestingWorkspaceRoutes.Plan(technical)}?draft={link.DraftId}&case={Uri.EscapeDataString(link.CaseId)}";

    /// <summary>The exact review run a case's origin came from (the review opens that run, or says it is gone — never another).</summary>
    public static string OriginHref(TestCaseOrigin origin) => origin.Review switch
    {
        TestCaseOrigin.ApiQualityReview => $"api-quality-review?run={Uri.EscapeDataString(origin.RunId)}&tab=findings",
        TestCaseOrigin.FrontendQualityReview => $"frontend-quality-review?storedRun={Uri.EscapeDataString(origin.RunId)}",
        TestCaseOrigin.IntegrationReview => $"integration-quality-review?run={Uri.EscapeDataString(origin.RunId)}",
        // 2026-12-03: the review plan (RunId) the group (FindingKey) was reviewed in.
        TestCaseOrigin.DeveloperTestReview => Guid.TryParse(origin.RunId, out var review) ? TechnicalTestingPresentation.DeveloperReviewPlanRoute(review) : "",
        _ => "",
    };
}
