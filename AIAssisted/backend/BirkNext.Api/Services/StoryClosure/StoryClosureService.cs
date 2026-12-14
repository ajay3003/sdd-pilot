using Path = System.IO.Path;
using System.Text.Json;
using BirkNext.Api.Services.PipelineReview;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Integrations;
using BirkNext.PipelineReview;
using BirkNext.StoryClosure;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.StoryClosure;

/// <summary>«Scope limited to these pipelines», confirmed by a person per work item (App_Data/story-closure/decisions.json). Local only.</summary>
public sealed class StoryClosureDecisionStore(string directory)
{
    public sealed record Decision(bool Limited, DateTimeOffset At, string By);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly object _gate = new();
    private string FilePath => Path.Combine(directory, "decisions.json");

    public static string DefaultDirectory(IHostEnvironment environment) => Path.Combine(AppDataLocation.Root(environment), "story-closure");

    public Decision? Get(int workItemId) { lock (_gate) return Read().GetValueOrDefault(workItemId); }

    public Decision Set(int workItemId, bool limited, string by, DateTimeOffset at)
    {
        lock (_gate)
        {
            var all = Read();
            var decision = new Decision(limited, at, by);
            all[workItemId] = decision;
            Directory.CreateDirectory(directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(all, Json));
            return decision;
        }
    }

    private Dictionary<int, Decision> Read()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<int, Decision>>(File.ReadAllText(FilePath), Json) ?? [] : []; }
        catch (JsonException) { return []; }
    }
}

/// <summary>
/// Story closure check: gathers the evidence for one work item (Azure DevOps work item, pull requests and builds; the imported source snapshot;
/// Pipeline Review; Dependency Review / Dependency Health; imported TRX the page sends) and lets <see cref="StoryClosureRules"/> give the verdict.
/// Read-only towards Azure DevOps. «Create in Teknisk testing» writes only BirkNext test plans, through the ordinary plan service.
/// </summary>
public sealed class StoryClosureService(IStoryClosureAdoSource ado, IReviewSourceEvidenceProvider sources, IPipelineReviewService pipelineReview,
    IClosurePipelineTestFacts testFacts, IClosureDependencyFacts dependencyFacts, StoryClosureDecisionStore decisions, IServiceProvider services, TimeProvider clock,
    IClosureMessagingFacts? messagingFacts = null, IClosureGatewayFacts? gatewayFacts = null, IClosureInfrastructureFacts? infrastructureFacts = null)
{
    public async Task<StoryClosureResult> CheckAsync(StoryClosureRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var env = request.EnvironmentId ?? "";
        var connection = await ado.ConnectionAsync(request.Project, ct);
        var story = connection.Connected ? await ado.ReadStoryAsync(request.WorkItemId, ct) : new ClosureAdoStory(null, [], null);
        var merged = story.PullRequests.Where(p => p.Merged).ToList();
        var paths = merged.SelectMany(p => p.ChangedFiles.Concat(p.DeletedFiles)).Select(StoryClosureRules.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var snapshot = await SnapshotAsync(env, request.SnapshotId, ct);
        var (expected, mappingLimit, review) = await ExpectedPipelinesAsync(env, snapshot, paths, ct);
        var (runs, runLimit) = connection.Connected && merged.Count > 0 ? await ado.ReadRunsAsync(merged, expected, ct) : ([], null);
        var limit = string.Join(" ", new[] { mappingLimit, runLimit }.OfType<string>()) is { Length: > 0 } l ? l : null;

        ClosureSourceFacts? sourceFacts = null;
        if (snapshot is not null)
        {
            var pr = merged.FirstOrDefault(p => p.MergeCommit is { Length: > 0 });
            var (contains, detail) = connection.Connected && pr is not null ? await ado.ContainsMergeAsync(pr.RepositoryId, snapshot.Commit, pr.MergeCommit, ct)
                : (null, connection.Connected ? "no merged pull request" : "Azure DevOps not connected");
            sourceFacts = new ClosureSourceFacts(snapshot.Archive.FileName, snapshot.AnalyzedAt, snapshot.Commit,
                snapshot.TargetIndex is { FileInventoryComplete: true } index ? index.Files.Select(f => f.RelativePath).ToList() : null, contains, detail);
        }
        var (projects, testSource, testExtra) = await testFacts.ForAsync(new ClosurePipelineTestQuery(review, runs, env, snapshot?.Id), ct);
        var dependencies = await dependencyFacts.ForAsync(new ClosureDependencyQuery(snapshot, paths), ct);
        // Messaging Review's closure hook: the packages the story touched are the ones Dependency Review found declared in its changed files.
        var messaging = messagingFacts is null ? []
            : await messagingFacts.ForAsync(new ClosureMessagingQuery(snapshot, paths, [.. dependencies.Packages.Select(p => p.Package)],
                merged.Select(p => p.MergedAt).Where(d => d is not null).Max(), request.ProjectKey, now), ct);
        // Gateway Review's closure hook: the gateway's project among the changed files, or a package it uses among the touched packages.
        var gateway = gatewayFacts is null ? []
            : await gatewayFacts.ForAsync(new ClosureGatewayQuery(snapshot, paths, [.. dependencies.Packages.Select(p => p.Package)],
                merged.Select(p => p.MergedAt).Where(d => d is not null).Max(), request.ProjectKey, now), ct);
        // Infrastructure Review's closure hook: Terraform or other infrastructure files among the changed files (production files never count).
        var infrastructure = infrastructureFacts is null ? []
            : await infrastructureFacts.ForAsync(new ClosureInfrastructureQuery(snapshot, paths, merged.Select(p => p.MergedAt).Where(d => d is not null).Max(), request.ProjectKey, now), ct);
        var decision = decisions.Get(request.WorkItemId);
        var created = request.ProjectKey is { Length: > 0 } key ? await CreatedCasesAsync(key, ct) : new Dictionary<string, string>();

        return StoryClosureRules.Build(new StoryClosureEvidence
        {
            WorkItemId = request.WorkItemId, WorkItem = story.WorkItem, AdoSource = connection.Source, AdoConnected = connection.Connected,
            AdoError = connection.Connected ? story.Error : null, CheckedAt = now, PullRequests = story.PullRequests, Source = sourceFacts, Pipelines = runs,
            PipelineMappingLimit = limit, TestProjects = projects, TestProjectsSource = testSource, TestExtra = testExtra, MessagingExtra = messaging, GatewayExtra = gateway, InfrastructureExtra = infrastructure, TestResults = request.TestResults, Dependencies = dependencies,
            ScopeLimitedByUser = decision?.Limited == true, ScopeLimitedAt = decision?.Limited == true ? decision.At : null, CreatedCases = created,
        });
    }

    public StoryClosureDecisionStore.Decision SetScope(StoryClosureScopeRequest request, string actor) => decisions.Set(request.WorkItemId, request.Limited, actor, clock.GetUtcNow());

    private async Task<IqrSourceSnapshot?> SnapshotAsync(string env, Guid? id, CancellationToken ct)
    {
        if (!sources.SourceAnalysisEnabled) return null;
        if (id is { } snapshotId) return await sources.ResolveAsync(env, snapshotId, ct);
        return (await sources.ListAsync(env, ct)).OrderByDescending(s => s.AnalyzedAt).FirstOrDefault();
    }

    /// <summary>The pipelines a change to the story's files starts (Pipeline Review path probe; pull-request-only pipelines do not run after the merge).</summary>
    private async Task<(List<ExpectedPipeline> Expected, string? Limit, PipelineReviewResult? Review)> ExpectedPipelinesAsync(string env, IqrSourceSnapshot? snapshot,
        IReadOnlyList<string> paths, CancellationToken ct)
    {
        if (paths.Count == 0) return ([], null, null);
        if (snapshot is null) return ([], "No imported source, so Pipeline Review cannot say which pipelines the change starts; only runs on the merge commit are read.", null);
        var review = await pipelineReview.ReviewAsync(env, snapshot.Id, false, ct);
        if (review is null || review.State != "Reviewed")
            return ([], $"Pipeline Review has no pipelines for the imported source{(review?.StateReason is { Length: > 0 } why ? $" ({why})" : "")}; only runs on the merge commit are read.", review);
        var expected = new Dictionary<string, ExpectedPipeline>(StringComparer.Ordinal);
        foreach (var path in paths.Take(60))
        {
            var probe = await pipelineReview.ProbeAsync(env, snapshot.Id, path, ct);
            foreach (var p in probe?.Pipelines.Where(p => p.Triggers is TriggerCoverage.Yes or TriggerCoverage.Partial) ?? [])
            {
                if (expected.ContainsKey(p.Pipeline)) continue;
                var reviewed = review.Pipelines.FirstOrDefault(x => x.Id == p.Pipeline);
                if (reviewed is null || reviewed.IsTemplate || reviewed.Role == "Pull-request validation") continue;
                expected[p.Pipeline] = new ExpectedPipeline(reviewed.DefinitionName ?? reviewed.Name, reviewed.File, $"A change to {path} starts it ({p.Basis})",
                    [.. review.Deployments.Where(d => d.Pipeline == p.Pipeline).Select(d => d.Environment).Distinct()],
                    review.Tests.Any(t => t.Pipeline == p.Pipeline && t.Category is ValidationCategory.DependencyScan or ValidationCategory.Security));
            }
        }
        return ([.. expected.Values], null, review);
    }

    // ── «Create in Teknisk testing» ───────────────────────────────────────────────────────────────────────────────────────────────────

    private TestPlanSuggestionService? Plans => services.GetService(typeof(TestPlanSuggestionService)) as TestPlanSuggestionService;

    /// <summary>Proposal key → case id, for every case of the project prepared from a story closure check.</summary>
    private async Task<Dictionary<string, string>> CreatedCasesAsync(string projectKey, CancellationToken ct)
    {
        if (Plans is not { } plans) return [];
        try
        {
            return (await plans.FindingOriginsAsync(projectKey, ct))
                .Where(o => o.OriginKey.StartsWith(StoryClosureRules.OriginReview + "|", StringComparison.Ordinal))
                .GroupBy(o => o.OriginKey[(StoryClosureRules.OriginReview.Length + 1)..], StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().CaseId, StringComparer.Ordinal);
        }
        catch (TestPlanException) { return []; }
    }

    /// <summary>
    /// The chosen proposals as Teknisk testing cases in ONE technical testplan per story («Lukkesjekk US {id}»), through the ordinary flow: the plan
    /// (created once: its creation id is the story), each case written by hand with its origin (the same proposal again is never a second case —
    /// also not when it is already in another plan of the project), then its steps and expected result in one save.
    /// </summary>
    public async Task<StoryClosureCreateCasesResult> CreateCasesAsync(StoryClosureCreateCasesRequest request, string actor, CancellationToken ct)
    {
        if (Plans is not { } plans) throw new TestPlanException(503, "plans-unavailable", "Test plans are not available in this host.");
        if (request.ProjectKey is not { Length: > 0 }) throw new TestPlanException(400, "project-required", "Choose a project first: the cases belong to its Teknisk testing.");
        var existing = await CreatedCasesAsync(request.ProjectKey, ct);
        // Only keys the check made for this story: opaque hashes of stable ids, never a (possibly scrubbed) name.
        var wanted = request.Proposals.Where(p => StoryClosureRules.IsProposalKey(p.Key, request.WorkItemId)).DistinctBy(p => p.Key).ToList();
        var todo = wanted.Where(p => !existing.ContainsKey(p.Key)).ToList();
        var skipped = wanted.Count - todo.Count;
        var name = $"Lukkesjekk US {request.WorkItemId} – {request.WorkItemTitle}".Trim(' ', '–');
        if (name.Length > 120) name = name[..119] + "…";
        if (todo.Count == 0)
            return new(0, skipped, null, null, skipped > 0 ? $"Nothing created: all {skipped} case(s) already exist in Teknisk testing." : "Nothing to create.", []);

        var plan = await plans.CreateProjectAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = request.ProjectKey, ProjectName = request.ProjectName, PlanName = name, AllowEmpty = true,
            CreationRequestId = $"story-closure:{request.WorkItemId}", Kind = ScenarioTestKind.Technical,
        }, actor, ct);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in todo)
        {
            var origin = new TestCaseOrigin { Review = StoryClosureRules.OriginReview, RunId = request.WorkItemId.ToString(System.Globalization.CultureInfo.InvariantCulture), FindingKey = p.Key, Title = p.Title };
            if (plan.Cases.FirstOrDefault(c => c.Origin?.Key == origin.Key) is { } already) { skipped++; continue; }
            plan = await plans.AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, p.Title, p.Purpose, null, TestKind: ScenarioTestKind.Technical, Origin: origin), actor, ct);
            if (plan.Cases.FirstOrDefault(c => c.Origin?.Key == origin.Key) is { } added) ids[p.Key] = added.Source.ScenarioId;
        }
        if (ids.Count > 0)
        {
            plan = await plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
                ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
                Cases = [.. todo.Where(p => ids.ContainsKey(p.Key)).Select(p => new TestCaseHumanPart
                {
                    ScenarioId = ids[p.Key], SuiteId = plan.Cases.First(c => c.Source.ScenarioId == ids[p.Key]).SuiteId,
                    Edits = new TestCaseEdits
                    {
                        Title = p.Title, Purpose = p.Purpose, Steps = p.Steps, StepExpected = [.. p.Steps.Select((_, i) => i == p.Steps.Count - 1 ? p.Expected : null)],
                        ExpectedResult = p.Expected, TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.ToolAssisted,
                        Comments = $"Foreslått av BirkNext Lukkesjekk for brukerhistorie {request.WorkItemId}: {p.Basis}.",
                    },
                })],
            }, actor, ct);
        }
        return new(ids.Count, skipped, plan.Id.ToString(), plan.PlanName,
            $"{ids.Count} case(s) created in Teknisk testing in «{plan.PlanName}»{(skipped > 0 ? $"; {skipped} already existed" : "")}.", [.. ids.Keys]);
    }
}
