using BirkNext.Api.Services.TestPlanning;
using BirkNext.InfrastructureReview;
using BirkNext.Integrations;
using BirkNext.StoryClosure;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.StoryClosure;

// ── Extension point: Infrastructure Review facts (2026-12-14) ──────────────────────────────────────────────────────────────────────────────

/// <summary>What the check asks Infrastructure Review: the imported source, the story's changed files, when it was merged, and the project whose
/// «Infrastruktur røyktest i QA» results count.</summary>
public sealed record ClosureInfrastructureQuery(IqrSourceSnapshot? Snapshot, IReadOnlyList<string> ChangedFiles, DateTimeOffset? MergedAt, string? ProjectKey, DateTimeOffset CheckedAt);

/// <summary>
/// Infrastructure Review's closure hook (<see cref="InfrastructureReviewRules.StoryImpact"/>): when the story changes Terraform or other
/// infrastructure files (a file the snapshot's Terraform evidence holds, or an infrastructure-as-code file by type or folder; production files never
/// count), «Automated tests» gets «Run Infrastruktur røyktest i QA in QA» — Verified only by a passed result recorded in a QA testmiljø after the
/// merge, Failed when the latest such result failed, otherwise a Limit. Nothing is called: BirkNext reads recorded results only.
/// </summary>
public interface IClosureInfrastructureFacts
{
    Task<List<ClosureCheck>> ForAsync(ClosureInfrastructureQuery query, CancellationToken ct);
}

public sealed class InfrastructureReviewClosureFacts(IServiceProvider services) : IClosureInfrastructureFacts
{
    public const string SmokeId = "tests-infrastructure-smoke";
    public const string Source = "Infrastructure Review (closure hook)";
    public const string Href = "infrastructure-review?view=testplan";
    public static readonly string SmokeLabel = $"Run {InfrastructureReviewNames.SmokePlanName} in QA";
    public static readonly string ResultsSource = "Teknisk testing › " + InfrastructureReviewNames.SmokePlanName;

    private TestPlanSuggestionService? Plans => services.GetService(typeof(TestPlanSuggestionService)) as TestPlanSuggestionService;

    public async Task<List<ClosureCheck>> ForAsync(ClosureInfrastructureQuery query, CancellationToken ct)
    {
        if (query.ChangedFiles.Count == 0) return [];
        var impact = InfrastructureReviewRules.StoryImpact(query.Snapshot?.EvidenceDomains?.Infrastructure, query.ChangedFiles);
        if (!impact.TouchesInfrastructure) return [];
        IReadOnlyList<ClosureSmokeResult> results = [];
        if (Plans is { } plans && query.ProjectKey is { Length: > 0 } key)
            try { results = await plans.InfrastructureSmokeResultsAsync(key, ct); }
            catch (TestPlanException) { }
        return Checks(impact, results, query.MergedAt, query.ProjectKey is { Length: > 0 }, query.CheckedAt);
    }

    /// <summary>The check for one story (pure). <paramref name="projectChosen"/> false = no project, so no recorded results could be read.</summary>
    public static List<ClosureCheck> Checks(InfraStoryImpactResult impact, IReadOnlyList<ClosureSmokeResult> results, DateTimeOffset? mergedAt, bool projectChosen, DateTimeOffset checkedAt)
    {
        if (!impact.TouchesInfrastructure) return [];
        var plan = InfrastructureReviewNames.SmokePlanName;
        var why = $"The story {string.Join("; ", impact.Reasons)}.";
        // Only a result recorded in QA after the merge counts: a result before the merge, or in another environment, never closes the row.
        var after = results.Where(r => MessagingReviewClosureFacts.IsQa(r.Environment) && (mergedAt is not { } m || r.At >= m)).OrderByDescending(r => r.At).ToList();
        var latest = after.FirstOrDefault();
        var passed = after.FirstOrDefault(r => r.Status == ScenarioExecutionStatus.Passed);
        ClosureCheck smoke;
        if (latest is { Status: ScenarioExecutionStatus.Failed })
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel, Status = ClosureCheckStatus.Failed, Source = ResultsSource, CheckedAt = latest.At,
                Value = $"Failed in QA {latest.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC ({latest.Case})", Detail = why,
                Comment = $"{plan} feilet i QA etter merge ({latest.Case}).", FixLabel = "Open " + plan, FixHref = Href,
            };
        else if (passed is not null)
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel, Status = ClosureCheckStatus.Verified, Source = ResultsSource, CheckedAt = passed.At,
                Value = $"Passed in QA {passed.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC ({passed.Case})", Detail = why,
                Comment = $"{plan} bestått i QA etter merge ({passed.Case}).",
            };
        else
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel, Status = ClosureCheckStatus.Limited, Source = projectChosen ? ResultsSource : Source, CheckedAt = checkedAt,
                Value = projectChosen ? "Not run in QA since the merge: no passed result recorded" : "Not verified: choose a project to read its recorded results",
                Detail = $"{why} Run «{plan}» in QA (Infrastructure Review › Testplan) and record the result in the testplan; it counts here.",
                Comment = $"{plan} må kjøres i QA etter merge: historien endrer infrastrukturen (Terraform).",
                FixLabel = "Open " + plan, FixHref = Href,
            };
        return [smoke with { Tags = ["infrastructure"] }];
    }
}
