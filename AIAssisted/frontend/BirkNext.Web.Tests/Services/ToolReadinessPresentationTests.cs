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

    // ── 2026-12-13 (job «readiness limits»): every way a page showed Ready beside its own limitation ─────────────────────────────────────

    private const string Auth = "/admin/system-settings?section=target-environments&tab=auth&profile=qa";

    /// <summary>The user's screenshot (FQR on https://m2lbqa.bufetat.no): Public only, attended sign-in not set up, three optional engines
    /// unavailable, «Review scope available: Partial», no captured pages. It must be Ready with limits and list those limits.</summary>
    [Fact]
    public void FQR_screenshot_case_public_only_no_sign_in_three_optional_unavailable_partial_no_pages_is_ready_with_limits()
    {
        var partial = new FrontendQualityReviewReadiness(FrontendQualityReviewReadinessLevel.Limited, FrontendQualityLandingPresentation.PartialScopeTitle,
            "Passive Web Security, Browser Quality and Browser Performance Quality are currently unavailable.",
            ["Required: 3/3 available", "Optional: 2 available · 3 unavailable (non-blocking)", "Passive Web Security: Unavailable", "Browser Quality: Unavailable", "Browser Performance Quality: Unavailable"],
            "Edit engines", "/engines")
        { Limits = ["Passive Web Security: Unavailable", "Browser Quality: Unavailable", "Browser Performance Quality: Unavailable"] };
        var limits = new R.FrontendQualityLimitsInput(FrontendReviewAccessScope.PublicOnly, SignInRequired: null, SignInConfigured: false, Auth,
            UsesCapturedPages: true, CapturedPages: 0, CurrentPageOnly: false, "/browser-discovery");

        var report = R.FrontendQualityReview(partial, evidenceLoaded: true, runBlocker: null, At, limits);

        report.State.Should().Be(ToolReadinessState.ReadyWithLimits);
        report.Label.Should().Be("Ready with limits");
        report.PillText.Should().Be("Readiness: Ready with limits");
        report.Line.Should().StartWith("Ready with limits").And.NotContain("Readiness: Ready.");
        report.Missing.Should().BeEmpty();
        report.Limits.Select(l => l.Text).Should().Contain(t => t.StartsWith("Signed-in pages are not covered") && t.Contains("not set up"))
            .And.Contain(t => t.StartsWith("Review scope is partial"))
            .And.Contain("Passive Web Security: Unavailable").And.Contain("Browser Quality: Unavailable").And.Contain("Browser Performance Quality: Unavailable")
            .And.Contain("No captured pages: only the Frontend URL is reviewed");
        report.Limits.Single(l => l.Text.StartsWith("Signed-in")).FixHref.Should().Be(Auth, "the fix goes to Target Environments › Authentication");
        report.Limits.Single(l => l.Text.StartsWith("No captured pages")).FixHref.Should().Be("/browser-discovery");
        // The tooltip (the line) names the limits.
        report.Line.Should().Contain("Signed-in pages are not covered").And.Contain("Browser Performance Quality").And.Contain("No captured pages");
    }

    [Fact]
    public void FQR_public_only_is_ready_only_when_the_environment_is_really_public()
    {
        var ready = new FrontendQualityReviewReadiness(FrontendQualityReviewReadinessLevel.Ready, "Ready to review", "All required capabilities are available.", []);
        R.FrontendQualityLimitsInput Public(bool? required, bool configured = false, int pages = 3) =>
            new(FrontendReviewAccessScope.PublicOnly, required, configured, Auth, true, pages, false, "/bd");
        R.FrontendQualityReview(ready, true, null, At, Public(false)).State.Should().Be(ToolReadinessState.Ready, "a really public environment: public only is the full review");
        R.FrontendQualityReview(ready, true, null, At, Public(null)).State.Should().Be(ToolReadinessState.ReadyWithLimits, "sign-in not determined is a limit");
        R.FrontendQualityReview(ready, true, null, At, Public(true)).State.Should().Be(ToolReadinessState.ReadyWithLimits);
        R.FrontendQualityReview(ready, true, null, At, Public(true, configured: true)).Limits.Single().Text.Should().Contain("review scope is public only");
        R.FrontendQualityReview(ready, true, null, At, Public(false, pages: 0)).Limits.Single().Text.Should().StartWith("No captured pages");
        R.FrontendQualityReview(ready, true, "Live browser evidence is required.", At, Public(null)).State.Should().Be(ToolReadinessState.NotReady, "a blocker wins over limits");
    }

    [Fact]
    public void AQR_no_target_selected_blocks_partial_contracts_and_public_calls_are_limits()
    {
        var none = new ApiReviewReadinessModel(ApiReviewReadinessLevel.NeedsReview, "Needs review · choose the API targets to review", "Select at least one API target; nothing is blocked.", 0, [], null, null,
            RunUnavailableReason: "Run unavailable — select at least one API target.");
        R.ApiQualityReview(none, true, false, null, [], At).State.Should().Be(ToolReadinessState.NotReady, "Run is unavailable, so the card never says Ready");
        var partialContract = new ApiReviewReadinessModel(ApiReviewReadinessLevel.Ready, "Ready for read-only review · partial contract coverage", "Ready.", 1,
            [new("REST contract: Not available — contract compatibility is not assessed", ApiReviewReadinessItemState.Missing),
             new("No previous baseline — this review records the first one", ApiReviewReadinessItemState.Missing)], null, null);
        var report = R.ApiQualityReview(partialContract, true, false, null, [], At);
        report.State.Should().Be(ToolReadinessState.ReadyWithLimits);
        report.Limits.Should().ContainSingle().Which.Text.Should().StartWith("REST contract", "a first review without a baseline is not a limit");
        var ready = new ApiReviewReadinessModel(ApiReviewReadinessLevel.Ready, "Ready for read-only review", "Ready.", 1, [new("No selected API requires authentication", ApiReviewReadinessItemState.Ok)], null, null);
        R.ApiQualityReview(ready, true, false, null, [], At, signIn: BirkNext.Readiness.ReadinessFacts.SignIn(null, false, true, Auth, "calls"))
            .Limits.Single().Text.Should().StartWith("Signed-in calls are not covered");
        R.ApiQualityReview(ready, true, false, null, [], At, signIn: BirkNext.Readiness.ReadinessFacts.SignIn(false, false, true, Auth, "calls"))
            .State.Should().Be(ToolReadinessState.Ready);
    }

    [Fact]
    public void IQR_reasons_beside_a_ready_headline_are_info_not_limits()
    {
        var report = R.IntegrationQualityReview(new IntegrationReviewReadiness { CanRun = true, Headline = "Ready", Reasons = ["2 confirmed consumer mappings in Hub."], EnabledIntegrations = 1 },
            false, null, "#c", At);
        report.State.Should().Be(ToolReadinessState.Ready);
        report.Items.Should().BeEmpty();
    }

    [Fact]
    public void PipelineReview_a_newer_snapshot_of_the_same_repository_is_a_limit()
    {
        var chosen = new PipelineReviewSourceOption(Guid.NewGuid(), "shop.zip", "fp", At, 4, 3, 0, "shop");
        var newer = chosen with { Id = Guid.NewGuid(), AnalyzedAt = At.AddHours(1) };
        var report = R.PipelineReview(true, true, 2, chosen, null, null, false, At, newer);
        report.State.Should().Be(ToolReadinessState.ReadyWithLimits);
        report.Limits.Single().Text.Should().StartWith("A newer snapshot of shop exists");
    }

    /// <summary>The user's DR screenshot: project M2LB, only the project in the review, M2LB.Common and Buf.Meldingsutveksler imported and used
    /// by it, and infrastructure linked to the project. Ready with limits, each limit with the fix the «+» chip does.</summary>
    [Fact]
    public void DependencyReview_screenshot_case_used_components_not_included_are_limits_with_the_chip_action()
    {
        var common = Guid.NewGuid();
        var buf = Guid.NewGuid();
        var report = R.DependencyReview(new(true, "M2LB", true, 0, null, false, null, null,
        [
            new("M2LB.Common", "component", true, "the project uses it, and the dependencies it brings are not reviewed", R.IncludeAction("m2lb.common", common), "+ M2LB.Common component"),
            new("Buf.Meldingsutveksler", "component", true, "the project uses it, and the dependencies it brings are not reviewed", R.IncludeAction("buf.meldingsutveksler", buf), "+ Buf.Meldingsutveksler component"),
            new("Other.Consumer", "component", false, "it uses this project's packages", R.IncludeAction("other", Guid.NewGuid()), "+ Other.Consumer component"),
        ]), At);

        report.State.Should().Be(ToolReadinessState.ReadyWithLimits);
        report.PillText.Should().Be("Readiness: Ready with limits");
        report.Limits.Select(l => l.Text).Should().Equal(
            "M2LB.Common component not included: the project uses it, and the dependencies it brings are not reviewed",
            "Buf.Meldingsutveksler component not included: the project uses it, and the dependencies it brings are not reviewed");
        report.Limits[0].FixAction.Should().Be($"include:m2lb.common|{common}");
        report.Limits[0].FixLabel.Should().Be("+ M2LB.Common component");
        report.Line.Should().StartWith("Ready with limits: ready to review M2LB; not reviewed yet.").And.Contain("M2LB.Common component not included");

        R.DependencyReview(new(true, "M2LB", true, 2, null, false, null, null, []), At).State.Should().Be(ToolReadinessState.Ready,
            "every related imported source is included and the snapshot is current");
    }
}
