using BirkNext.Api.Services.StoryClosure;
using BirkNext.Dependencies;
using BirkNext.PipelineReview;
using BirkNext.StoryClosure;
using FluentAssertions;

namespace BirkNext.Api.Tests.Unit.StoryClosure;

/// <summary>
/// The closure check reads Pipeline Review's per-pipeline test runs (<see cref="PipelineTestRunSummary"/>) and Dependency Review's supply-chain
/// facts (<see cref="DependencySupplyChainFacts"/>) through the shared readiness facts: a likely failing test step is Failed, built-only / not
/// built projects and «not known» are limits, supply-chain facts are never a Blocker, and limiting the scope turns in-source version differences
/// into context. Synthetic data only.
/// </summary>
public sealed class StoryClosureReviewFactsTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly ClosurePipelineRun Ci = new() { Pipeline = "Proxy CI", File = "Proxy/azure-pipelines.yml", State = PipelineRunState.Succeeded };

    private static PipelineReviewResult Review(params PipelineTestObservation[] observations) => new()
    {
        TestRuns =
        [
            new PipelineTestRunSummary
            {
                Pipeline = "p1", PipelineName = "Proxy CI", File = "repo/Proxy/azure-pipelines.yml",
                Steps = [new PipelineTestStepRun { Step = "dotnet test", ResultsPublished = observations.Length == 0 }],
                Runs = ["Proxy.Tests"], BuiltNotRun = ["Proxy.E2E"], NotBuiltOrRun = ["Proxy.Load"],
                OptIns = [new PipelineTestOptIn("RUN_ASPIRE", "true", "Aspire.Tests", "Proxy/azure-pipelines.yml", 12, false)],
                Observations = [.. observations],
            },
        ],
    };

    [Fact]
    public void Test_runs_become_projects_with_their_kind_and_results_publishing()
    {
        var (projects, extra) = PipelineReviewClosureTestFacts.FromTestRuns(new ClosurePipelineTestQuery(Review(), [Ci], null, null), At);

        projects!.Select(p => (p.Project, p.Kind)).Should().Equal(("Aspire.Tests", TestProjectRunKind.OptIn), ("Proxy.Tests", TestProjectRunKind.Runs),
            ("Proxy.E2E", TestProjectRunKind.BuiltOnly), ("Proxy.Load", TestProjectRunKind.NotBuiltOrRun));
        projects.Single(p => p.Project == "Proxy.Tests").PublishesTrx.Should().BeTrue();
        projects.Single(p => p.Project == "Aspire.Tests").OptInVariable.Should().Be("RUN_ASPIRE=true");
        extra.Should().BeEmpty("runs, built-only, not built and opt-ins are already rows");
    }

    [Fact]
    public void A_likely_failing_test_step_fails_the_story_and_unpublished_results_are_a_limit()
    {
        var review = Review(
            new PipelineTestObservation(PipelineTestObservationIds.ReporterMissing, PipelineTestObservationLevel.Attention, "The TRX logger package is missing", "detail"),
            new PipelineTestObservation(PipelineTestObservationIds.ResultsNotPublished, PipelineTestObservationLevel.Attention, "Results not published", "no PublishTestResults step"));
        var (projects, extra) = PipelineReviewClosureTestFacts.FromTestRuns(new ClosurePipelineTestQuery(review, [Ci], null, null), At);

        extra.Should().Contain(c => c.Label == PipelineTestRunFactLabels.LikelyFailure && c.Status == ClosureCheckStatus.Failed && c.Group == ClosureGroups.Tests);
        extra.Should().Contain(c => c.Label == PipelineTestRunFactLabels.ResultsNotPublished && c.Status == ClosureCheckStatus.Limited && c.FixHref == ClosureLinks.PipelineReview);
        projects!.Single(p => p.Project == "Proxy.Tests").PublishesTrx.Should().BeFalse();

        var r = StoryClosureRules.Build(new StoryClosureEvidence
        {
            WorkItemId = 1, AdoConnected = true, CheckedAt = At, TestProjects = projects!, TestExtra = extra,
        });
        r.Evaluate().State.ToString().Should().Be("NotReady");
        r.Checks.Single(c => c.Label == "Proxy.Load").Should().Match<ClosureCheck>(c => c.Status == ClosureCheckStatus.Limited && c.Value.StartsWith("Neither built nor run"));
    }

    [Fact]
    public void Older_evidence_without_test_runs_falls_back_to_the_test_steps()
    {
        PipelineReviewClosureTestFacts.FromTestRuns(new ClosurePipelineTestQuery(new PipelineReviewResult(), [Ci], null, null), At).Projects.Should().BeNull();
        PipelineReviewClosureTestFacts.FromTestRuns(new ClosurePipelineTestQuery(Review(), [Ci with { Pipeline = "Other", File = "other.yml" }], null, null), At).Projects.Should().BeNull();
    }

    private static DependencyReviewResult SupplyChain() => new()
    {
        Label = "Review 14.12", CompletedAt = At,
        Repositories =
        [
            new RepositoryDependencyReview
            {
                Repository = "M2LB",
                InSourceVersionDifferences = [new InSourceVersionDifference("M2LB", "nuget", "M2LB.Common",
                    [new InSourceVersionUse("6.4.1", 1, [new InSourceModuleUse("Proxy", ["Proxy"])]), new InSourceVersionUse("6.3.0", 1, [new InSourceModuleUse("PersonService", ["PersonService"])])])],
                IndirectCoverage = new IndirectPackageCoverage(IndirectCheckState.NotChecked, [], 0, 3, 0),
                BuildSettings = [], BuildSettingFindings = [],
                IgnoreFiles = new VulnerabilityIgnoreReport([new VulnerabilityIgnoreFile(".vulnerable-packages-ignore", "nuget", 1)],
                    [new VulnerabilityIgnoreEntry(".vulnerable-packages-ignore", 1, "GHSA-1234", "Foo", null, "accepted", "nuget")]),
            },
        ],
    };

    [Fact]
    public void Supply_chain_facts_are_rows_never_blockers_and_replace_the_indirect_row()
    {
        var facts = DependencyReviewClosureFacts.WithSupplyChain(new ClosureDependencyFacts
        {
            Available = true, Packages = [new ClosurePackage { Package = "M2LB.Common", Version = "6.4.1" }], AdvisoriesNotChecked = [],
        }, SupplyChain());

        facts.IndirectChecked.Should().BeTrue("the review's indirect fact is the one row about it");
        facts.Extra.Should().NotContain(c => c.Status == ClosureCheckStatus.Failed);
        facts.Extra.Should().Contain(c => c.Id.StartsWith("deps-in-source-versions") && c.Status == ClosureCheckStatus.Limited);
        facts.Extra.Should().Contain(c => c.Id.StartsWith("deps-indirect-packages") && c.Status == ClosureCheckStatus.Limited && c.Label.Contains("not checked"));
        facts.Extra.Should().Contain(c => c.Id.StartsWith("deps-build-settings") && c.Status == ClosureCheckStatus.Verified);
        facts.Extra.Should().Contain(c => c.Id.StartsWith("deps-ignore-files") && c.Status == ClosureCheckStatus.Limited);
        facts.Extra.Should().OnlyContain(c => c.Source.StartsWith(DependencyReviewClosureFacts.SupplyChainSource) && c.CheckedAt == At);

        var e = new StoryClosureEvidence { WorkItemId = 1, AdoConnected = true, CheckedAt = At, Dependencies = facts };
        var open = StoryClosureRules.Build(e);
        open.Checks.Should().NotContain(c => c.Id == "deps-indirect");
        open.Checks.Single(c => c.Id.StartsWith("deps-in-source-versions")).Status.Should().Be(ClosureCheckStatus.Limited);
        StoryClosureRules.Build(e with { ScopeLimitedByUser = true }).Checks.Single(c => c.Id.StartsWith("deps-in-source-versions")).Status.Should().Be(ClosureCheckStatus.Info);
    }

    [Fact]
    public void Without_a_Dependency_Review_run_the_supply_chain_is_not_verified()
    {
        var facts = DependencyReviewClosureFacts.WithSupplyChain(new ClosureDependencyFacts { Available = true }, null);
        facts.Extra.Should().ContainSingle().Which.Should().Match<ClosureCheck>(c => c.Id == "deps-supply-chain" && c.Status == ClosureCheckStatus.NotVerified && c.FixHref == ClosureLinks.DependencyReview);
    }
}
