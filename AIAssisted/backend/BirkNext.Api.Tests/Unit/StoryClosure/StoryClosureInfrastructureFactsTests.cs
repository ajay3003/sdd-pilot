using BirkNext.Api.Services.StoryClosure;
using BirkNext.Api.Tests.Services.InfrastructureReview;
using BirkNext.InfrastructureReview;
using BirkNext.Integrations;
using BirkNext.StoryClosure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Api.Tests.Unit.StoryClosure;

/// <summary>
/// 2026-12-14: Infrastructure Review's closure hook in the Story closure check. A story that changes Terraform (or other infrastructure files) gets
/// «Run Infrastruktur røyktest i QA in QA» in «Automated tests» — Verified only by a passed result recorded in a QA testmiljø after the merge,
/// Failed when the latest such result failed, otherwise a Limit. A production file never counts. Synthetic data only.
/// </summary>
public sealed class StoryClosureInfrastructureFactsTests
{
    private static readonly DateTimeOffset Merged = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Checked = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private const string TerraformFile = "infra/main.tf";

    private static InfraStoryImpactResult Impact(params string[] paths) =>
        InfrastructureReviewRules.StoryImpact(InfrastructureReviewRulesTests.Shop().Infrastructure, paths.Length == 0 ? [TerraformFile] : paths);

    private static ClosureSmokeResult Qa(ScenarioExecutionStatus status, DateTimeOffset at, string environment = "Shop QA") => new("INFRA-01 QA-adressene svarer", status, at, environment);

    private static List<ClosureCheck> Checks(IReadOnlyList<ClosureSmokeResult> results) => InfrastructureReviewClosureFacts.Checks(Impact(), results, Merged, true, Checked);

    private static ClosureCheck Smoke(IEnumerable<ClosureCheck> checks) => checks.Single(c => c.Id == InfrastructureReviewClosureFacts.SmokeId);

    private static StoryClosureEvidence Story(List<ClosureCheck> infrastructure) => new()
    {
        WorkItemId = 16950, WorkItem = new ClosureWorkItem(16950, "Ny helsesjekk i Terraform", null, "Resolved", "User Story", null),
        AdoSource = "AzureDevOps", AdoConnected = true, CheckedAt = Checked,
        PullRequests = [new ClosurePullRequest
        {
            Id = "303", Title = "Terraform", Status = "completed", Merged = true, ApprovedBy = ["Reviewer A"], MergedAt = Merged, MergeCommit = "abc1234def5678",
            TargetBranch = "main", RepositoryId = "repo-1", ChangedFiles = [TerraformFile],
        }],
        Source = new ClosureSourceFacts("shop.zip", Merged.AddHours(1), "fedcba9876543210", [TerraformFile], true),
        Pipelines = [new ClosurePipelineRun { Pipeline = "Shop CI", File = "azure-pipelines.yml", State = PipelineRunState.Succeeded, BuildNumber = "1", FinishedAt = Merged.AddMinutes(30), Basis = "Path filter" }],
        TestProjects = [new ClosureTestProject("Shop CI", "Shop.Tests", TestProjectRunKind.Runs, true, "Pipeline Review (test steps)")],
        TestResults = [new ClosureTestResult("Shop.Tests.trx", 10, 0, 0, Merged.AddMinutes(25), "Imported TRX «Shop.Tests.trx»")],
        Dependencies = new ClosureDependencyFacts { Available = true, CheckedAt = Merged.AddHours(3), IndirectChecked = true },
        InfrastructureExtra = infrastructure,
    };

    [Fact]
    public void A_Terraform_change_without_a_QA_run_after_the_merge_is_a_limit_with_the_reason_and_the_link()
    {
        var checks = Checks([]);
        var smoke = Smoke(checks);
        smoke.Label.Should().Be("Run Infrastruktur røyktest i QA in QA");
        smoke.Group.Should().Be(ClosureGroups.Tests);
        smoke.Status.Should().Be(ClosureCheckStatus.Limited);
        smoke.Detail.Should().Contain("changes infrastructure (infra/main.tf)").And.Contain("Infrastructure Review › Testplan");
        smoke.FixHref.Should().Be("infrastructure-review?view=testplan");
        smoke.Tags.Should().Contain("infrastructure");

        var r = StoryClosureRules.Build(Story(checks));
        r.Checks.Should().Contain(c => c.Id == InfrastructureReviewClosureFacts.SmokeId && c.Status == ClosureCheckStatus.Limited);
        r.Evaluate().State.ToString().Should().NotBe("Ready", "the smoke test has not run in QA since the merge");
    }

    [Fact]
    public void Only_a_passed_QA_result_after_the_merge_verifies_it()
    {
        var checks = Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1))]);
        Smoke(checks).Status.Should().Be(ClosureCheckStatus.Verified);
        Smoke(checks).Value.Should().StartWith("Passed in QA 2026-12-11");
        StoryClosureRules.Build(Story(checks)).Checks.Single(c => c.Id == InfrastructureReviewClosureFacts.SmokeId).Status.Should().Be(ClosureCheckStatus.Verified);

        Smoke(Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(-1)), Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1), "Shop TT02")])).Status
            .Should().Be(ClosureCheckStatus.Limited, "a pass before the merge or in another testmiljø is not evidence for this story");
        var failed = Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1)), Qa(ScenarioExecutionStatus.Failed, Merged.AddDays(2))]);
        Smoke(failed).Status.Should().Be(ClosureCheckStatus.Failed);
        StoryClosureRules.Build(Story(failed)).Evaluate().State.ToString().Should().Be("NotReady");
    }

    [Fact]
    public void A_story_without_infrastructure_files_or_with_only_production_files_gets_no_rows()
    {
        InfrastructureReviewClosureFacts.Checks(Impact("src/Shop.Api/Program.cs"), [], Merged, true, Checked).Should().BeEmpty();
        InfrastructureReviewClosureFacts.Checks(Impact("infra/prod.tfvars"), [], Merged, true, Checked).Should().BeEmpty("a production file never counts");
    }

    [Fact]
    public async Task The_source_reads_the_snapshots_Terraform_and_without_a_project_says_it_cannot_read_results()
    {
        var source = new InfrastructureReviewClosureFacts(new ServiceCollection().BuildServiceProvider());
        var snapshot = new IqrSourceSnapshot { Archive = new("shop.zip", "sha", 1), EvidenceDomains = InfrastructureReviewRulesTests.Shop() };

        var checks = await source.ForAsync(new ClosureInfrastructureQuery(snapshot, [TerraformFile], Merged, null, Checked), CancellationToken.None);
        Smoke(checks).Value.Should().Be("Not verified: choose a project to read its recorded results");
        Smoke(checks).Source.Should().Be(InfrastructureReviewClosureFacts.Source);
        (await source.ForAsync(new ClosureInfrastructureQuery(snapshot, ["docs/readme.md"], Merged, null, Checked), CancellationToken.None)).Should().BeEmpty();
        (await source.ForAsync(new ClosureInfrastructureQuery(snapshot, [], Merged, null, Checked), CancellationToken.None)).Should().BeEmpty();
    }
}
