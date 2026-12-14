using BirkNext.Api.Services.MessagingReview;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Integrations;
using BirkNext.MessagingReview;
using BirkNext.StoryClosure;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.StoryClosure;

// ── Extension point: Messaging Review facts (2026-12-14) ───────────────────────────────────────────────────────────────────────────────────

/// <summary>What the check asks Messaging Review: the imported source, the story's changed files and touched packages, when it was merged, and
/// the project whose «Meldinger røyktest» results count.</summary>
public sealed record ClosureMessagingQuery(IqrSourceSnapshot? Snapshot, IReadOnlyList<string> ChangedFiles, IReadOnlyList<string> ChangedPackages,
    DateTimeOffset? MergedAt, string? ProjectKey, DateTimeOffset CheckedAt);

/// <summary>
/// Messaging Review's closure hook (<see cref="MessagingClosureHook"/>): when the story changes a message handler, the messaging configuration,
/// WolverineFx or the library the services register Wolverine through (M2LB.Common), the check adds «Run Meldinger røyktest in QA» — a Limit
/// until a passed QA result recorded after the merge is in the project's «Meldinger røyktest», Failed when the latest such result failed — and
/// the latest stand-in check run as Info. Nothing is sent anywhere: BirkNext reads recorded results only.
/// </summary>
public interface IClosureMessagingFacts
{
    Task<List<ClosureCheck>> ForAsync(ClosureMessagingQuery query, CancellationToken ct);
}

/// <summary>One recorded «Meldinger røyktest» result (Teknisk testing): the case, its status, when and in which testmiljø.</summary>
public sealed record ClosureSmokeResult(string Case, ScenarioExecutionStatus Status, DateTimeOffset At, string? Environment);

public sealed class MessagingReviewClosureFacts(IMessagingReviewService messaging, IServiceProvider services) : IClosureMessagingFacts
{
    public const string SmokeId = "tests-messaging-smoke";
    public const string StandInId = "tests-messaging-stand-in";
    public const string SmokeLabel = "Run " + MessagingReviewCaseChecks.PlanName + " in QA";
    public const string StandInLabel = "Messaging stand-in checks";
    public const string Source = "Messaging Review (closure hook)";
    public const string ResultsSource = "Teknisk testing › " + MessagingReviewCaseChecks.PlanName;

    private TestPlanSuggestionService? Plans => services.GetService(typeof(TestPlanSuggestionService)) as TestPlanSuggestionService;

    public async Task<List<ClosureCheck>> ForAsync(ClosureMessagingQuery query, CancellationToken ct)
    {
        if (query.ChangedFiles.Count == 0 && query.ChangedPackages.Count == 0) return [];
        MessagingReviewResult? review = null;
        if (query.Snapshot is { } snapshot)
        {
            var r = await messaging.ReviewAsync(snapshot.Id, null, ct);
            review = r is { State: MessagingReviewText.Reviewed } ? r : null;
        }
        var latest = review is null ? messaging.LatestRun() : messaging.LatestRun(review.SourceSnapshotId) ?? messaging.LatestRun();
        var advice = MessagingClosureHook.Evaluate(query.ChangedFiles, query.ChangedPackages, review, latest);
        if (!advice.Applies) return [];
        IReadOnlyList<ClosureSmokeResult> results = [];
        if (Plans is { } plans && query.ProjectKey is { Length: > 0 } key)
            try { results = await plans.MessagingSmokeResultsAsync(key, ct); }
            catch (TestPlanException) { }
        return Checks(advice, results, query.MergedAt, query.ProjectKey is { Length: > 0 }, query.CheckedAt, latest?.RanAt);
    }

    /// <summary>Whether a recorded testmiljø is QA («QA», «qa», «BirkNext QA»; never a stand-in, which records no testmiljø).</summary>
    public static bool IsQa(string? environment) =>
        environment is { Length: > 0 } e && e.Split([' ', '-', '_', '/', '(', ')', '.', ','], StringSplitOptions.RemoveEmptyEntries).Any(t => t.Equals("QA", StringComparison.OrdinalIgnoreCase));

    /// <summary>The checks for one story (pure). <paramref name="projectChosen"/> false = no project, so no recorded results could be read.</summary>
    /// <param name="checkedAt">When the closure check ran (the time of a row that has no result of its own).</param>
    /// <param name="standInAt">When the latest stand-in run ran, or null.</param>
    public static List<ClosureCheck> Checks(MessagingClosureAdvice advice, IReadOnlyList<ClosureSmokeResult> results, DateTimeOffset? mergedAt, bool projectChosen,
        DateTimeOffset checkedAt, DateTimeOffset? standInAt = null)
    {
        if (!advice.Applies) return [];
        var why = $"The story {string.Join("; ", advice.Reasons)}.";
        var href = advice.Href.TrimStart('/');
        var after = results.Where(r => IsQa(r.Environment) && (mergedAt is not { } m || r.At >= m)).OrderByDescending(r => r.At).ToList();
        var latest = after.FirstOrDefault();
        var passed = after.FirstOrDefault(r => r.Status == ScenarioExecutionStatus.Passed);
        ClosureCheck smoke;
        if (latest is { Status: ScenarioExecutionStatus.Failed })
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel, Status = ClosureCheckStatus.Failed, Source = ResultsSource, CheckedAt = latest.At,
                Value = $"Failed in QA {latest.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC ({latest.Case})", Detail = why,
                Comment = $"{MessagingReviewCaseChecks.PlanName} feilet i QA etter merge ({latest.Case}).", FixLabel = "Open " + MessagingReviewCaseChecks.PlanName, FixHref = href,
            };
        else if (passed is not null)
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel, Status = ClosureCheckStatus.Verified, Source = ResultsSource, CheckedAt = passed.At,
                Value = $"Passed in QA {passed.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC ({passed.Case})", Detail = why,
                Comment = $"{MessagingReviewCaseChecks.PlanName} bestått i QA etter merge ({passed.Case}).",
            };
        else
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel, Status = ClosureCheckStatus.Limited, Source = projectChosen ? ResultsSource : Source, CheckedAt = checkedAt,
                Value = projectChosen ? "Not run in QA since the merge: no passed result recorded" : "Not verified: choose a project to read its recorded results",
                Detail = $"{why} Run «{MessagingReviewCaseChecks.PlanName}» in QA and record the result; BirkNext never sends a message to QA.",
                Comment = $"{MessagingReviewCaseChecks.PlanName} må kjøres i QA etter merge: historien endrer meldingshåndtering.",
                FixLabel = "Open " + MessagingReviewCaseChecks.PlanName, FixHref = href,
            };
        smoke = smoke with { Tags = ["messaging"] };
        var standIn = new ClosureCheck
        {
            Id = StandInId, Group = ClosureGroups.Tests, Label = StandInLabel, Status = ClosureCheckStatus.Info, Source = "Messaging Review (stand-in)", CheckedAt = standInAt ?? checkedAt,
            Value = advice.LatestResult is { Length: > 0 } r ? $"Latest: {r}" : "Not run since BirkNext started",
            Detail = MessagingReviewText.StandInHonesty,
            Comment = advice.LatestResult is { Length: > 0 } r2 ? $"Stand-in-sjekk av meldingspolicyene: {r2} (ikke et testmiljø)." : "Stand-in-sjekk av meldingspolicyene er ikke kjørt.",
            Tags = ["messaging"],
        };
        return [smoke, standIn];
    }
}
