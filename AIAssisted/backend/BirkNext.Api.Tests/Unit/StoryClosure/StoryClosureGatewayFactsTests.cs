using BirkNext.Api.Services.GatewayReview;
using BirkNext.Api.Services.StoryClosure;
using BirkNext.GatewayReview;
using BirkNext.StoryClosure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Api.Tests.Unit.StoryClosure;

/// <summary>
/// 2026-12-14: Gateway Review's closure hook in the Story closure check. A story that changes the gateway's project or a package it uses gets
/// «Run Proxy røyktest in QA» in «Automated tests» — Verified by a passed result recorded in a QA testmiljø after the merge, Failed when the
/// latest such result failed, otherwise a Limit — and Gateway Review's latest check run as Info. Any other story gets no gateway rows.
/// Synthetic data only.
/// </summary>
public sealed class StoryClosureGatewayFactsTests
{
    private static readonly DateTimeOffset Merged = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Checked = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private const string ProxyFile = "Proxy/src/Shop.Proxy.Api/Program.cs";

    private static GatewayContractFacts Facts(GatewayLatestCheck? latest = null) =>
        new("Shop Proxy (YARP)", GatewayKind.Yarp, ["Proxy/src/Shop.Proxy.Api"], ["Shop.Common", "Yarp.ReverseProxy"], "Proxy røyktest", latest);

    private static GatewayStoryImpactResult Impact(IEnumerable<string>? paths = null, IEnumerable<string>? packages = null) =>
        GatewayStoryImpact.For(Facts(), paths ?? [ProxyFile], packages ?? []);

    private static ClosureSmokeResult Qa(ScenarioExecutionStatus status, DateTimeOffset at, string environment = "QA") => new("GW-01 Innlogging kreves", status, at, environment);

    private static List<ClosureCheck> Checks(IReadOnlyList<ClosureSmokeResult> results, GatewayLatestCheck? latest = null) =>
        GatewayReviewClosureFacts.Checks(Facts(latest), Impact(), results, Merged, true, Checked);

    private static ClosureCheck Smoke(IEnumerable<ClosureCheck> checks) => checks.Single(c => c.Id == GatewayReviewClosureFacts.SmokeId);

    /// <summary>Everything verified except the gateway (the closure rules' own «all verified» story, with the proxy file in the pull request).</summary>
    private static StoryClosureEvidence Story(List<ClosureCheck> gateway) => new()
    {
        WorkItemId = 16901, WorkItem = new ClosureWorkItem(16901, "Ny rute i proxyen", null, "Resolved", "User Story", null),
        AdoSource = "AzureDevOps", AdoConnected = true, CheckedAt = Checked,
        PullRequests = [new ClosurePullRequest
        {
            Id = "202", Title = "Proxy", Status = "completed", Merged = true, ApprovedBy = ["Reviewer A"], MergedAt = Merged, MergeCommit = "abc1234def5678",
            TargetBranch = "main", RepositoryId = "repo-1", ChangedFiles = [ProxyFile],
        }],
        Source = new ClosureSourceFacts("shop.zip", Merged.AddHours(1), "fedcba9876543210", [ProxyFile], true),
        Pipelines = [new ClosurePipelineRun { Pipeline = "Shop CI", File = "azure-pipelines.yml", State = PipelineRunState.Succeeded, BuildNumber = "1", FinishedAt = Merged.AddMinutes(30), Basis = "Path filter" }],
        TestProjects = [new ClosureTestProject("Shop CI", "Shop.Tests", TestProjectRunKind.Runs, true, "Pipeline Review (test steps)")],
        TestResults = [new ClosureTestResult("Shop.Tests.trx", 10, 0, 0, Merged.AddMinutes(25), "Imported TRX «Shop.Tests.trx»")],
        Dependencies = new ClosureDependencyFacts { Available = true, CheckedAt = Merged.AddHours(3), IndirectChecked = true },
        GatewayExtra = gateway,
    };

    [Fact]
    public void A_gateway_change_without_a_QA_run_after_the_merge_is_a_limit_with_the_reason_and_the_link()
    {
        var checks = Checks([]);
        var smoke = Smoke(checks);
        smoke.Label.Should().Be("Run Proxy røyktest in QA");
        smoke.Group.Should().Be(ClosureGroups.Tests);
        smoke.Status.Should().Be(ClosureCheckStatus.Limited);
        smoke.Detail.Should().Contain($"changes {ProxyFile} in Shop Proxy (YARP)").And.Contain("Record in testplans");
        smoke.FixHref.Should().Be("gateway-review?view=testplans");
        smoke.Tags.Should().Contain("gateway");

        var r = StoryClosureRules.Build(Story(checks));
        r.Checks.Should().Contain(c => c.Id == GatewayReviewClosureFacts.SmokeId && c.Status == ClosureCheckStatus.Limited);
        r.Evaluate().State.ToString().Should().NotBe("Ready", "the smoke test has not run in QA since the merge");
        r.Evaluate().Summary.Should().Contain("Run Proxy røyktest in QA");
        r.Checks.Should().OnlyContain(c => c.Source.Length > 0 && c.CheckedAt != null, "every fact names its source and when it was checked");
    }

    [Fact]
    public void A_passed_QA_result_after_the_merge_verifies_it()
    {
        var checks = Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1))]);
        Smoke(checks).Status.Should().Be(ClosureCheckStatus.Verified);
        Smoke(checks).Value.Should().StartWith("Passed in QA 2026-12-11");
        StoryClosureRules.Build(Story(checks)).Checks.Single(c => c.Id == GatewayReviewClosureFacts.SmokeId).Status.Should().Be(ClosureCheckStatus.Verified);
    }

    [Fact]
    public void A_result_before_the_merge_or_outside_QA_does_not_count_and_the_latest_failure_stops_the_closure()
    {
        Smoke(Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(-1)), Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1), "TT02")])).Status
            .Should().Be(ClosureCheckStatus.Limited, "a pass before the merge or in another testmiljø is not evidence for this story");

        var failed = Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1)), Qa(ScenarioExecutionStatus.Failed, Merged.AddDays(2))]);
        Smoke(failed).Status.Should().Be(ClosureCheckStatus.Failed);
        StoryClosureRules.Build(Story(failed)).Evaluate().State.ToString().Should().Be("NotReady");
    }

    [Fact]
    public void The_latest_check_run_is_info_and_never_counts_as_a_QA_run()
    {
        var latest = new GatewayLatestCheck("run-1", "QA", Merged.AddDays(1), 6, 1, 0, 1);
        var info = Checks([], latest).Single(c => c.Id == GatewayReviewClosureFacts.LatestId);
        info.Status.Should().Be(ClosureCheckStatus.Info);
        info.Value.Should().Contain("in QA").And.Contain("6 passed, 1 failed");
        info.CheckedAt.Should().Be(latest.At);
        Smoke(Checks([], latest)).Status.Should().Be(ClosureCheckStatus.Limited, "a live check is not a recorded testplan result");
        Checks([]).Single(c => c.Id == GatewayReviewClosureFacts.LatestId).Value.Should().Be("No check has run since BirkNext started");
    }

    [Fact]
    public void A_package_the_gateway_uses_applies_and_an_unrelated_story_gets_no_rows()
    {
        GatewayReviewClosureFacts.Checks(Facts(), Impact([], ["Shop.Common"]), [], Merged, true, Checked).Should().HaveCount(2);
        GatewayReviewClosureFacts.Checks(Facts(), Impact(["Orders/src/Orders.Api/Program.cs"], ["Serilog"]), [], Merged, true, Checked).Should().BeEmpty();
    }

    [Fact]
    public async Task The_source_reads_Gateway_Reviews_facts_and_without_a_project_says_it_cannot_read_results()
    {
        var gateway = new Mock<IGatewayReviewService>();
        gateway.Setup(g => g.ContractFactsAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Facts());
        var source = new GatewayReviewClosureFacts(gateway.Object, new ServiceCollection().BuildServiceProvider());

        var checks = await source.ForAsync(new ClosureGatewayQuery(null, [ProxyFile], [], Merged, null, Checked), CancellationToken.None);
        Smoke(checks).Value.Should().Be("Not verified: choose a project to read its recorded results");
        Smoke(checks).Source.Should().Be(GatewayReviewClosureFacts.Source);
        (await source.ForAsync(new ClosureGatewayQuery(null, ["docs/readme.md"], [], Merged, null, Checked), CancellationToken.None)).Should().BeEmpty();
        (await source.ForAsync(new ClosureGatewayQuery(null, [], [], Merged, null, Checked), CancellationToken.None)).Should().BeEmpty();

        gateway.Setup(g => g.ContractFactsAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync((GatewayContractFacts?)null);
        (await source.ForAsync(new ClosureGatewayQuery(null, [ProxyFile], [], Merged, null, Checked), CancellationToken.None)).Should().BeEmpty("no reviewed gateway, no gateway rows");
    }
}
