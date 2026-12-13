using BirkNext.Integrations;
using BirkNext.PerformanceTests;
using BirkNext.Ui;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using R = BirkNext.Web.Services.ToolReadinessPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-13 (tool readiness): each Verktøy tool's own read-only readiness becomes one kit ReadinessReport. A tool's blocker is always Not
/// ready, its limitation Ready with limits, and «loading» is Checking — never a verdict.
/// </summary>
public sealed class ToolReadinessPresentationTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 13, 14, 2, 0, TimeSpan.Zero);

    [Fact]
    public void AQR_levels_map_to_the_four_states()
    {
        R.ApiQualityReview(null, evaluated: false, assessing: true, null, [], null).State.Should().Be(ToolReadinessState.Checking);
        var blocked = new ApiReviewReadinessModel(ApiReviewReadinessLevel.Blocked, "Cannot run", "No API target selected.", 0, [], "Choose targets", "#targets");
        var report = R.ApiQualityReview(blocked, true, false, null, [], At);
        report.State.Should().Be(ToolReadinessState.NotReady);
        report.Line.Should().Be("No API target selected.");
        report.Missing.Single().FixHref.Should().Be("#targets");
        // On the AQR page the run decision under the card holds that action: the card names the blocker without repeating the link.
        var onPage = R.ApiQualityReview(blocked, true, false, null, [], At, actionInRunDecision: true);
        onPage.State.Should().Be(ToolReadinessState.NotReady);
        onPage.Missing.Single().FixHref.Should().BeNull();
        var limited = new ApiReviewReadinessModel(ApiReviewReadinessLevel.Limited, "Can run with limits", "Public targets only.", 2,
            [new("Authenticated access", ApiReviewReadinessItemState.Warning), new("Target", ApiReviewReadinessItemState.Ok)], null, null);
        R.ApiQualityReview(limited, true, false, null, [], At).Should().Match<ReadinessReport>(r => r.State == ToolReadinessState.ReadyWithLimits && r.Limits.Count == 1);
        var ready = new ApiReviewReadinessModel(ApiReviewReadinessLevel.Ready, "Ready", "Ready to review 2 targets.", 2, [], null, null);
        R.ApiQualityReview(ready, true, false, null, [], At).State.Should().Be(ToolReadinessState.Ready);
    }

    [Fact]
    public void AQR_a_failed_assessment_is_never_a_silent_ready()
    {
        var report = R.ApiQualityReview(null, evaluated: false, assessing: false, "The review evidence could not be loaded.", [], At);
        report.State.Should().Be(ToolReadinessState.NotReady);
        report.Line.Should().Contain("could not be checked");
    }

    [Fact]
    public void FQR_a_run_blocker_beyond_step_3_makes_the_card_Not_ready()
    {
        var ready = new FrontendQualityReviewReadiness(FrontendQualityReviewReadinessLevel.Ready, "Ready to review", "All required capabilities are available.", []);
        R.FrontendQualityReview(ready, evidenceLoaded: true, runBlocker: null, At).State.Should().Be(ToolReadinessState.Ready);
        R.FrontendQualityReview(ready, evidenceLoaded: false, runBlocker: null, At).State.Should().Be(ToolReadinessState.Checking);
        var blocked = R.FrontendQualityReview(ready, true, "Live browser evidence is required.", At);
        blocked.State.Should().Be(ToolReadinessState.NotReady, "Run is disabled, so the card never says Ready");
        blocked.Line.Should().Be("Live browser evidence is required.");
    }

    [Fact]
    public void IQR_cannot_run_no_integrations_and_limits()
    {
        R.IntegrationQualityReview(null, loading: true, null, "#c", At).State.Should().Be(ToolReadinessState.Checking);
        R.IntegrationQualityReview(new IntegrationReviewReadiness { CanRun = false, Headline = "Cannot run", Reasons = ["No contract"], EnabledIntegrations = 3 }, false, null, "#c", At)
            .State.Should().Be(ToolReadinessState.NotReady);
        R.IntegrationQualityReview(new IntegrationReviewReadiness { CanRun = true, Headline = "Can run with limitations", Reasons = ["Runtime evidence missing"], EnabledIntegrations = 3 }, false, null, "#c", At)
            .State.Should().Be(ToolReadinessState.ReadyWithLimits);
        R.IntegrationQualityReview(new IntegrationReviewReadiness { CanRun = true, Headline = "Ready", EnabledIntegrations = 3 }, false, null, "#c", At)
            .Line.Should().Be("Ready: 3 integrations can be reviewed read-only.");
    }

    private static R.PerformanceInput Input(bool isNew = false, bool dirty = false, IReadOnlyList<string>? issues = null, string? origin = "https://qa.example.test",
        ProviderAvailability engine = ProviderAvailability.Available, bool signInMissing = false, PerformanceTestReadiness? server = null) =>
        new("Lookup", 2, isNew, dirty, issues ?? [], origin, false, engine, "k6 0.52.0", signInMissing, null, server, "def-1");

    [Fact]
    public void PTR_judges_definition_target_engine_and_sign_in_without_contacting_the_target()
    {
        R.PerformanceTest(Input(), At).State.Should().Be(ToolReadinessState.Ready);
        R.PerformanceTest(Input(issues: ["at least one step"]), At).Missing.Single().Text.Should().Be("Definition: at least one step");
        R.PerformanceTest(Input(origin: ""), At).Missing.Single().Text.Should().Be("No target URL");
        R.PerformanceTest(Input(engine: ProviderAvailability.Unavailable), At).Missing.Single().Text.Should().StartWith("The load engine (k6) is not available");
        R.PerformanceTest(Input(signInMissing: true), At).Missing.Single().Text.Should().Contain("Sign-in");
        R.PerformanceTest(Input(dirty: true), At).Missing.Single().Text.Should().Contain("Unsaved changes");
        R.PerformanceTest(Input(server: new PerformanceTestReadiness { Ready = false, Blockers = ["Container TLS trust is not configured"] }), At)
            .State.Should().Be(ToolReadinessState.NotReady);
    }

    [Fact]
    public void PTR_the_last_run_names_its_version_and_outcome()
    {
        R.PerformanceLatest(null).Should().BeNull();
        var run = new PerformanceTestRun { RunId = Guid.NewGuid(), DefinitionVersion = 3, State = PerformanceRunState.Completed, Verdict = PerformanceQualityVerdict.Pass, CreatedAt = At, FinishedAt = At };
        R.PerformanceLatest(run).Should().Be("Run 2026-12-13 14:02 UTC · v3 · Completed · Pass");
    }

    [Fact]
    public void PipelineReview_needs_a_snapshot_and_treats_older_evidence_as_a_limit()
    {
        R.PipelineReview(false, true, 0, null, null, null, false, At).State.Should().Be(ToolReadinessState.Checking);
        R.PipelineReview(true, false, 0, null, null, null, false, At).State.Should().Be(ToolReadinessState.NotReady);
        R.PipelineReview(true, true, 0, null, null, null, false, At).Missing.Single().FixHref.Should().Be(R.SourceAnalysisHref);
        var current = new PipelineReviewSourceOption(Guid.NewGuid(), "shop.zip", "fp", At, 4, 3, 0, "shop");
        R.PipelineReview(true, true, 1, current, null, null, false, At).State.Should().Be(ToolReadinessState.Ready);
        R.PipelineReview(true, true, 1, current with { CiCdAnalyzerVersion = 2 }, null, null, false, At).State.Should().Be(ToolReadinessState.ReadyWithLimits);
        R.PipelineReview(true, true, 1, current with { Pipelines = 0 }, null, null, false, At).State.Should().Be(ToolReadinessState.NotReady);
    }

    [Fact]
    public void DependencyReview_says_when_the_sources_were_reviewed_and_whether_they_changed()
    {
        var notReviewed = R.DependencyReview(new(true, "M2LB", true, 1, null, false, null, null), At);
        notReviewed.State.Should().Be(ToolReadinessState.Ready);
        notReviewed.Line.Should().Be("Ready to review M2LB and 1 related source; not reviewed yet.");
        var reviewed = R.DependencyReview(new(true, "M2LB", true, 0, At, false, null, null), At);
        reviewed.Line.Should().Be("Ready to review M2LB; last reviewed 2026-12-13 14:02 UTC.");
        var changed = R.DependencyReview(new(true, "M2LB", true, 0, At, true, "A newer snapshot was analysed", null), At);
        changed.State.Should().Be(ToolReadinessState.ReadyWithLimits);
        changed.Line.Should().Contain("changed since");
        R.DependencyReview(new(true, "M2LB", false, 0, null, false, null, null), At).State.Should().Be(ToolReadinessState.NotReady);
        R.DependencyReview(new(false, null, false, 0, null, false, null, null), At).Missing.Single().Text.Should().Be("Source Analysis is turned off");
    }
}
