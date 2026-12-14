using BirkNext.Api.Services.GatewayReview;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.GatewayReview;
using BirkNext.Integrations;
using BirkNext.StoryClosure;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.StoryClosure;

// ── Extension point: Gateway Review facts (2026-12-14) ─────────────────────────────────────────────────────────────────────────────────────

/// <summary>What the check asks Gateway Review: the imported source, the story's changed files and touched packages, when it was merged, and the
/// project whose «Proxy røyktest» results count.</summary>
public sealed record ClosureGatewayQuery(IqrSourceSnapshot? Snapshot, IReadOnlyList<string> ChangedFiles, IReadOnlyList<string> ChangedPackages,
    DateTimeOffset? MergedAt, string? ProjectKey, DateTimeOffset CheckedAt);

/// <summary>
/// Gateway Review's closure hook (<see cref="GatewayStoryImpact"/>): when the story changes the gateway's project or a package it uses (for M2LB:
/// M2LB.Proxy.Api or M2LB.Common), «Automated tests» gets «Run Proxy røyktest in QA» — Verified by a passed result recorded in a QA testmiljø
/// after the merge, Failed when the latest such result failed, otherwise a Limit — and Gateway Review's latest check run as Info. Nothing is
/// called: BirkNext reads recorded results only.
/// </summary>
public interface IClosureGatewayFacts
{
    Task<List<ClosureCheck>> ForAsync(ClosureGatewayQuery query, CancellationToken ct);
}

public sealed class GatewayReviewClosureFacts(IGatewayReviewService gateway, IServiceProvider services) : IClosureGatewayFacts
{
    public const string SmokeId = "tests-gateway-smoke";
    public const string LatestId = "tests-gateway-latest-check";
    public const string LatestLabel = "Gateway Review checks";
    public const string Source = "Gateway Review (closure hook)";
    public const string Href = "gateway-review?view=testplans";

    public static string SmokeLabel(string plan) => $"Run {plan} in QA";
    public static string ResultsSource(string plan) => "Teknisk testing › " + plan;

    private TestPlanSuggestionService? Plans => services.GetService(typeof(TestPlanSuggestionService)) as TestPlanSuggestionService;

    public async Task<List<ClosureCheck>> ForAsync(ClosureGatewayQuery query, CancellationToken ct)
    {
        if (query.ChangedFiles.Count == 0 && query.ChangedPackages.Count == 0) return [];
        var facts = await gateway.ContractFactsAsync(query.Snapshot?.Id, ct);
        var impact = GatewayStoryImpact.For(facts, query.ChangedFiles, query.ChangedPackages);
        if (!impact.TouchesGateway || facts is null) return [];
        IReadOnlyList<ClosureSmokeResult> results = [];
        if (Plans is { } plans && query.ProjectKey is { Length: > 0 } key)
            try { results = await plans.GatewaySmokeResultsAsync(key, facts.SmokePlanName, ct); }
            catch (TestPlanException) { }
        return Checks(facts, impact, results, query.MergedAt, query.ProjectKey is { Length: > 0 }, query.CheckedAt);
    }

    /// <summary>The checks for one story (pure). <paramref name="projectChosen"/> false = no project, so no recorded results could be read.</summary>
    public static List<ClosureCheck> Checks(GatewayContractFacts facts, GatewayStoryImpactResult impact, IReadOnlyList<ClosureSmokeResult> results, DateTimeOffset? mergedAt,
        bool projectChosen, DateTimeOffset checkedAt)
    {
        if (!impact.TouchesGateway) return [];
        var plan = facts.SmokePlanName;
        var why = $"The story {string.Join("; ", impact.Reasons)}.";
        var after = results.Where(r => MessagingReviewClosureFacts.IsQa(r.Environment) && (mergedAt is not { } m || r.At >= m)).OrderByDescending(r => r.At).ToList();
        var latest = after.FirstOrDefault();
        var passed = after.FirstOrDefault(r => r.Status == ScenarioExecutionStatus.Passed);
        ClosureCheck smoke;
        if (latest is { Status: ScenarioExecutionStatus.Failed })
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel(plan), Status = ClosureCheckStatus.Failed, Source = ResultsSource(plan), CheckedAt = latest.At,
                Value = $"Failed in QA {latest.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC ({latest.Case})", Detail = why,
                Comment = $"{plan} feilet i QA etter merge ({latest.Case}).", FixLabel = "Open " + plan, FixHref = Href,
            };
        else if (passed is not null)
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel(plan), Status = ClosureCheckStatus.Verified, Source = ResultsSource(plan), CheckedAt = passed.At,
                Value = $"Passed in QA {passed.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC ({passed.Case})", Detail = why,
                Comment = $"{plan} bestått i QA etter merge ({passed.Case}).",
            };
        else
            smoke = new ClosureCheck
            {
                Id = SmokeId, Group = ClosureGroups.Tests, Label = SmokeLabel(plan), Status = ClosureCheckStatus.Limited, Source = projectChosen ? ResultsSource(plan) : Source, CheckedAt = checkedAt,
                Value = projectChosen ? "Not run in QA since the merge: no passed result recorded" : "Not verified: choose a project to read its recorded results",
                Detail = $"{why} Run «{plan}» in QA (Gateway Review › Checks, then «Record in testplans») and the result counts here.",
                Comment = $"{plan} må kjøres i QA etter merge: historien endrer {facts.GatewayName} eller en pakke den bruker.",
                FixLabel = "Open " + plan, FixHref = Href,
            };
        smoke = smoke with { Tags = ["gateway"] };
        var l = facts.LatestCheck;
        var info = new ClosureCheck
        {
            Id = LatestId, Group = ClosureGroups.Tests, Label = LatestLabel, Status = ClosureCheckStatus.Info, Source = "Gateway Review › Checks", CheckedAt = l?.At ?? checkedAt,
            Value = l is null ? "No check has run since BirkNext started" : $"Latest: {l.Verdict} in {l.Environment} ({l.Passed} passed, {l.Failed} failed, {l.Warnings} warnings, {l.NotRun} not run)",
            Detail = "The latest live check run in this BirkNext, in whichever test environment it ran; only a result recorded in QA after the merge closes the row above.",
            Comment = l is null ? "Gateway Review-sjekkene er ikke kjørt." : $"Siste Gateway Review-sjekk: {l.Verdict} i {l.Environment}.",
            FixLabel = "Open Gateway Review", FixHref = "gateway-review?view=checks", Tags = ["gateway"],
        };
        return [smoke, info];
    }
}
