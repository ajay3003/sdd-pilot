using BirkNext.Api.Services.MessagingReview;
using BirkNext.Api.Services.StoryClosure;
using BirkNext.Integrations;
using BirkNext.MessagingReview;
using BirkNext.StoryClosure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using F = BirkNext.Api.Tests.Services.MessagingReview.MessagingReviewFixture;

namespace BirkNext.Api.Tests.Unit.StoryClosure;

/// <summary>
/// 2026-12-14: Messaging Review's closure hook in the Story closure check. A story that changes a message handler, WolverineFx or the library the
/// services register Wolverine through (M2LB.Common) gets «Run Meldinger røyktest in QA» — a Limit until a passed QA result recorded after the
/// merge, Failed when the latest one failed — and the latest stand-in checks as Info. Any other story gets no messaging rows. Synthetic data only.
/// </summary>
public sealed class StoryClosureMessagingFactsTests
{
    private static readonly DateTimeOffset Merged = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Checked = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static MessagingReviewResult Review() => MessagingReviewBuilder.Build(new IqrSourceSnapshot
    {
        Id = Guid.Parse("c1050000-0000-0000-0000-000000000001"), Archive = new SourceArchive("shop.zip", new string('a', 64), 10, "shop.zip"), AnalyzedAt = Merged.AddHours(1),
        MessagingEvidence = MessagingSourceAnalyzer.Analyze(F.Shop()),
    });

    private static MessagingClosureAdvice HandlerChange() => MessagingClosureHook.Evaluate([F.ShopFile("order-handlers")], [], Review(), null);

    private static ClosureSmokeResult Qa(ScenarioExecutionStatus status, DateTimeOffset at, string environment = "QA") => new("Melding kommer fram i QA", status, at, environment);

    private static List<ClosureCheck> Checks(IReadOnlyList<ClosureSmokeResult> results, MessagingClosureAdvice? advice = null) =>
        MessagingReviewClosureFacts.Checks(advice ?? HandlerChange(), results, Merged, true, Checked);

    private static ClosureCheck Smoke(IEnumerable<ClosureCheck> checks) => checks.Single(c => c.Id == MessagingReviewClosureFacts.SmokeId);

    /// <summary>Everything verified except messaging (the closure rules' own «all verified» story, with the handler file in the pull request).</summary>
    private static StoryClosureEvidence Story(List<ClosureCheck> messaging) => new()
    {
        WorkItemId = 16900, WorkItem = new ClosureWorkItem(16900, "Endre betalingshåndtering", null, "Resolved", "User Story", null),
        AdoSource = "AzureDevOps", AdoConnected = true, CheckedAt = Checked,
        PullRequests = [new ClosurePullRequest
        {
            Id = "201", Title = "Betaling", Status = "completed", Merged = true, ApprovedBy = ["Reviewer A"], MergedAt = Merged, MergeCommit = "abc1234def5678",
            TargetBranch = "main", RepositoryId = "repo-1", ChangedFiles = [F.ShopFile("order-handlers")],
        }],
        Source = new ClosureSourceFacts("shop.zip", Merged.AddHours(1), "fedcba9876543210", [F.ShopFile("order-handlers")], true),
        Pipelines = [new ClosurePipelineRun { Pipeline = "Shop CI", File = "azure-pipelines.yml", State = PipelineRunState.Succeeded, BuildNumber = "1", FinishedAt = Merged.AddMinutes(30), Basis = "Path filter" }],
        TestProjects = [new ClosureTestProject("Shop CI", "Shop.Tests", TestProjectRunKind.Runs, true, "Pipeline Review (test steps)")],
        TestResults = [new ClosureTestResult("Shop.Tests.trx", 10, 0, 0, Merged.AddMinutes(25), "Imported TRX «Shop.Tests.trx»")],
        Dependencies = new ClosureDependencyFacts { Available = true, CheckedAt = Merged.AddHours(3), IndirectChecked = true },
        MessagingExtra = messaging,
    };

    [Fact]
    public void A_handler_change_without_a_QA_run_after_the_merge_is_a_limit_with_the_reason_and_the_link()
    {
        var checks = Checks([]);

        var smoke = Smoke(checks);
        smoke.Label.Should().Be("Run Meldinger røyktest in QA");
        smoke.Group.Should().Be(ClosureGroups.Tests);
        smoke.Status.Should().Be(ClosureCheckStatus.Limited);
        smoke.Detail.Should().Contain("changes the handler").And.Contain("never sends a message to QA");
        smoke.FixHref.Should().Be("messaging-review?view=testplans");
        smoke.CheckedAt.Should().Be(Checked);

        var r = StoryClosureRules.Build(Story(checks));
        r.Checks.Should().Contain(c => c.Id == MessagingReviewClosureFacts.SmokeId && c.Status == ClosureCheckStatus.Limited);
        r.Evaluate().State.ToString().Should().NotBe("Ready", "the smoke test has not run in QA since the merge");
        r.Evaluate().Summary.Should().Contain("Run Meldinger røyktest in QA");
        r.Checks.Should().OnlyContain(c => c.Source.Length > 0 && c.CheckedAt != null, "every fact names its source and when it was checked");
    }

    [Fact]
    public void A_passed_QA_result_after_the_merge_verifies_it_and_no_longer_limits_the_story()
    {
        var checks = Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1))]);

        Smoke(checks).Status.Should().Be(ClosureCheckStatus.Verified);
        Smoke(checks).Value.Should().Contain("Passed in QA");
        var r = StoryClosureRules.Build(Story(checks));
        r.Checks.Should().Contain(c => c.Id == MessagingReviewClosureFacts.SmokeId && c.Kind.ToString() == "Ok");
        // A handler code change also recommends manual functional testing (the rules' own limit); that is the only limit left.
        r.Checks.Where(c => c.Kind.ToString() is not ("Ok" or "Info")).Select(c => c.Id).Should().Equal("manual");
        r.Evaluate().Summary.Should().NotContain("Meldinger røyktest");
    }

    [Fact]
    public void A_result_before_the_merge_or_outside_QA_does_not_count()
    {
        Smoke(Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(-1))])).Status.Should().Be(ClosureCheckStatus.Limited, "it ran before the change");
        Smoke(Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddDays(1), "TT02")])).Status.Should().Be(ClosureCheckStatus.Limited, "TT02 is not QA");
        Smoke(Checks([new ClosureSmokeResult("Stand-in", ScenarioExecutionStatus.Passed, Merged.AddDays(1), null)])).Status
            .Should().Be(ClosureCheckStatus.Limited, "a stand-in result names no testmiljø: it is not a QA run");
        MessagingReviewClosureFacts.IsQa("BirkNext QA").Should().BeTrue();
        MessagingReviewClosureFacts.IsQa("qa-2").Should().BeTrue();
        MessagingReviewClosureFacts.IsQa("aqa").Should().BeFalse();
    }

    [Fact]
    public void The_latest_QA_result_failing_after_the_merge_stops_the_closure()
    {
        var checks = Checks([Qa(ScenarioExecutionStatus.Passed, Merged.AddHours(2)), Qa(ScenarioExecutionStatus.Failed, Merged.AddHours(5))]);

        Smoke(checks).Status.Should().Be(ClosureCheckStatus.Failed);
        StoryClosureRules.Build(Story(checks)).Evaluate().State.ToString().Should().Be("NotReady");
    }

    [Fact]
    public void The_latest_stand_in_checks_are_info_and_never_count_as_a_QA_run()
    {
        var review = Review();
        var run = MessagingStandInHarness.Run(review, Merged.AddHours(2));
        var advice = MessagingClosureHook.Evaluate([F.ShopFile("order-handlers")], [], review, run);

        var standIn = MessagingReviewClosureFacts.Checks(advice, [], Merged, true, Checked, run.RanAt).Single(c => c.Id == MessagingReviewClosureFacts.StandInId);
        standIn.Status.Should().Be(ClosureCheckStatus.Info);
        standIn.Value.Should().StartWith("Latest: ");
        standIn.CheckedAt.Should().Be(run.RanAt);
        standIn.Detail.Should().Be(MessagingReviewText.StandInHonesty);
        Smoke(MessagingReviewClosureFacts.Checks(advice, [], Merged, true, Checked)).Status.Should().Be(ClosureCheckStatus.Limited);

        MessagingReviewClosureFacts.Checks(HandlerChange(), [], Merged, true, Checked).Single(c => c.Id == MessagingReviewClosureFacts.StandInId)
            .Value.Should().Be("Not run since BirkNext started");
    }

    [Fact]
    public void WolverineFx_and_the_wrapper_library_apply_and_a_story_without_messaging_gets_no_rows()
    {
        Checks([], MessagingClosureHook.Evaluate([], ["WolverineFx.AzureServiceBus"], null, null)).Should().HaveCount(2);
        var wrapped = Review() with { WrapperPackages = ["M2LB.Common"] };
        var advice = MessagingClosureHook.Evaluate(["src/Common/Common.csproj"], ["M2LB.Common"], wrapped, null);
        advice.Applies.Should().BeTrue();
        Smoke(Checks([], advice)).Detail.Should().Contain("M2LB.Common");

        Checks([], MessagingClosureHook.Evaluate(["docs/readme.md"], ["Serilog"], Review(), null)).Should().BeEmpty();
        StoryClosureRules.Build(Story([])).Checks.Should().NotContain(c => c.Tags.Contains("messaging"));
    }

    [Fact]
    public async Task The_source_reads_the_snapshots_review_and_without_a_project_says_it_cannot_read_results()
    {
        var review = Review();
        var messaging = new Mock<IMessagingReviewService>();
        messaging.Setup(m => m.ReviewAsync(review.SourceSnapshotId, null, It.IsAny<CancellationToken>())).ReturnsAsync(review);
        var source = new MessagingReviewClosureFacts(messaging.Object, new ServiceCollection().BuildServiceProvider());
        var snapshot = new IqrSourceSnapshot { Id = review.SourceSnapshotId };

        var checks = await source.ForAsync(new ClosureMessagingQuery(snapshot, [F.ShopFile("order-handlers")], [], Merged, null, Checked), CancellationToken.None);
        Smoke(checks).Status.Should().Be(ClosureCheckStatus.Limited);
        Smoke(checks).Value.Should().Contain("choose a project");

        (await source.ForAsync(new ClosureMessagingQuery(snapshot, ["docs/readme.md"], [], Merged, null, Checked), CancellationToken.None)).Should().BeEmpty();
        (await source.ForAsync(new ClosureMessagingQuery(null, [], [], Merged, null, Checked), CancellationToken.None)).Should().BeEmpty();
        messaging.Verify(m => m.RunChecksAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never, "the check never runs anything; it reads");
    }
}
