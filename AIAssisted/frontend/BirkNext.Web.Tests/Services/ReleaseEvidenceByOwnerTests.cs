using BirkNext.CriticalE2E;
using BirkNext.Integrations;
using BirkNext.PerformanceTests;
using BirkNext.TechnicalHistory;
using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>Phase 2 / D1: the owner-by-owner release evidence never invents a result, never reads a failed read as «not run», never approves.</summary>
public sealed class ReleaseEvidenceByOwnerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_failed_read_is_could_not_be_read_never_not_run()
    {
        ReleaseEvidenceByOwner.ApiReview(null, "boom").State.Should().Be(OwnerEvidenceState.Unavailable);
        ReleaseEvidenceByOwner.FrontendReview(null, "boom").State.Should().Be(OwnerEvidenceState.Unavailable);
        ReleaseEvidenceByOwner.IntegrationReview(null, "QA").State.Should().Be(OwnerEvidenceState.Unavailable);
        ReleaseEvidenceByOwner.Performance(null, "QA").State.Should().Be(OwnerEvidenceState.Unavailable);
        ReleaseEvidenceByOwner.CriticalE2E(null, "QA").State.Should().Be(OwnerEvidenceState.Unavailable);
        ReleaseEvidenceByOwner.Execution(null, "boom").Should().OnlyContain(r => r.State == OwnerEvidenceState.Unavailable);
    }

    [Fact]
    public void No_run_is_not_run_never_no_problems()
    {
        ReleaseEvidenceByOwner.ApiReview([], null).State.Should().Be(OwnerEvidenceState.NotRun);
        ReleaseEvidenceByOwner.FrontendReview([], null).State.Should().Be(OwnerEvidenceState.NotRun);
        ReleaseEvidenceByOwner.IntegrationReview([], "QA").State.Should().Be(OwnerEvidenceState.NotRun);
        ReleaseEvidenceByOwner.Performance([new PerformanceTestRun { State = PerformanceRunState.Running }], "QA").State.Should().Be(OwnerEvidenceState.NotRun, "an unfinished run is no evidence");
        ReleaseEvidenceByOwner.CriticalE2E([new CriticalE2EFlowSummary { FlowId = "f", Enabled = true }], "QA").State.Should().Be(OwnerEvidenceState.NotRun);
    }

    [Fact]
    public void The_newest_API_review_run_is_read_and_high_or_medium_findings_need_attention()
    {
        var older = new StoredApiReviewRun(Guid.NewGuid(), null, "env", "QA", T0, T0, 5, 5, 0, 0, 0, 0, 0, T0);
        var newer = new StoredApiReviewRun(Guid.NewGuid(), null, "env", "QA", T0.AddHours(1), T0.AddHours(1), 5, 4, 1, 1, 2, 3, 4, T0.AddHours(1));
        var row = ReleaseEvidenceByOwner.ApiReview([older, newer], null);
        row.State.Should().Be(OwnerEvidenceState.Problems);
        row.At.Should().Be(T0.AddHours(1));
        row.Summary.Should().Contain("10 findings").And.Contain("high 1").And.Contain("4 of 5 targets");
        ReleaseEvidenceByOwner.ApiReview([older], null).State.Should().Be(OwnerEvidenceState.Evidence);
    }

    [Fact]
    public void The_frontend_review_row_opens_exactly_the_stored_run()
    {
        var id = Guid.NewGuid();
        var row = ReleaseEvidenceByOwner.FrontendReview([new StoredTechnicalReviewRun(id, "frontend-quality-review", null, "env", "QA", "https://x", null, T0, "Completed", 12, 3, "", "sha", T0)], null);
        row.Href.Should().Be($"frontend-quality-review?storedRun={id}");
        row.State.Should().Be(OwnerEvidenceState.Problems);
    }

    [Fact]
    public void An_integration_review_that_assessed_nothing_is_not_evidence()
    {
        ReleaseEvidenceByOwner.IntegrationReview([new IntegrationReviewRunSummary(Guid.NewGuid(), T0, IntegrationReviewOutcome.NothingAssessed, 0, 0)], "QA")
            .State.Should().Be(OwnerEvidenceState.NotRun);
        ReleaseEvidenceByOwner.IntegrationReview([new IntegrationReviewRunSummary(Guid.NewGuid(), T0, IntegrationReviewOutcome.Completed, 4, 0)], "QA")
            .State.Should().Be(OwnerEvidenceState.Evidence);
    }

    [Fact]
    public void A_performance_verdict_not_assessed_stays_not_assessed()
    {
        ReleaseEvidenceByOwner.Performance([new PerformanceTestRun { State = PerformanceRunState.Completed, FinishedAt = T0, Verdict = PerformanceQualityVerdict.NotAssessed }], "QA")
            .State.Should().Be(OwnerEvidenceState.NotRun);
        ReleaseEvidenceByOwner.Performance([new PerformanceTestRun { State = PerformanceRunState.Completed, FinishedAt = T0, Verdict = PerformanceQualityVerdict.Warning }], "QA")
            .State.Should().Be(OwnerEvidenceState.Problems);
    }

    [Fact]
    public void Critical_E2E_counts_flows_and_a_flow_not_run_needs_attention()
    {
        var flows = new List<CriticalE2EFlowSummary>
        {
            new() { FlowId = "a", Enabled = true, LastStatus = CriticalE2EStatus.Passed, LastRunAt = T0 },
            new() { FlowId = "b", Enabled = true },
            new() { FlowId = "c", Enabled = false, LastStatus = CriticalE2EStatus.Failed, LastRunAt = T0 },
        };
        var row = ReleaseEvidenceByOwner.CriticalE2E(flows, "QA");
        row.State.Should().Be(OwnerEvidenceState.Problems, "one enabled flow was never run");
        row.Summary.Should().Contain("1 passed").And.Contain("1 not run").And.Contain("of 2 enabled flows");
    }

    [Fact]
    public void Execution_splits_manual_and_technical_cases_and_counts_each_cases_latest_result()
    {
        var overview = new ManualTestingOverview
        {
            Cases =
            [
                new OverviewCase { TestKind = ScenarioTestKind.Manual, Execution = ScenarioExecutionStatus.Passed, ExecutedAt = T0 },
                new OverviewCase { TestKind = ScenarioTestKind.Manual, Execution = ScenarioExecutionStatus.Failed, ExecutedAt = T0.AddMinutes(5) },
                new OverviewCase { TestKind = ScenarioTestKind.Manual },
                new OverviewCase { TestKind = ScenarioTestKind.Technical, Execution = ScenarioExecutionStatus.Passed, ExecutedAt = T0 },
            ],
        };
        var rows = ReleaseEvidenceByOwner.Execution(overview, null);
        var manual = rows.Single(r => r.Key == "manual");
        manual.State.Should().Be(OwnerEvidenceState.Problems);
        manual.Summary.Should().Contain("1 passed · 1 failed · 0 blocked · 1 not run (of 3 cases");
        manual.At.Should().Be(T0.AddMinutes(5));
        rows.Single(r => r.Key == "technical").State.Should().Be(OwnerEvidenceState.Evidence);
    }

    [Fact]
    public void Evidence_is_never_styled_as_ready()
    {
        foreach (var state in Enum.GetValues<OwnerEvidenceState>())
            ReleaseEvidenceByOwner.Tone(state).Should().NotBe("ready");
        ReleaseEvidenceByOwner.Label(OwnerEvidenceState.Evidence).Should().Be("Evidence recorded");
    }
}
