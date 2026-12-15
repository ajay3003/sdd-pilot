using BirkNext.ApiReview;
using BirkNext.ContractTesting;
using BirkNext.PerformanceTests;
using BirkNext.Technology;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// The Technical Testing home and stages over stored specialist results: the shared workspace header with three stages, one next step, the areas
/// that apply (and the ones that do not, with why), recorded runtime results with environment and identity, out-of-date results marked, static
/// evidence kept apart from runtime results, per-area filtering, and read failures shown instead of "none".
/// </summary>
public sealed class TechnicalTestingPageTests : BunitContext
{
    private static readonly Guid CurrentSnapshot = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private readonly Mock<IApiReviewHistoryService> _aqr = new();
    private readonly Mock<IPerformanceTestApiService> _perf = new();
    private readonly Mock<IContractTestingApiService> _contracts = new();

    private sealed class FakeCoverageApi(ProjectTechnologyCoverage? coverage) : ITechnologyCoverageApiService
    {
        public Task<ProjectTechnologyCoverage?> GetAsync(string environmentId, CancellationToken ct = default) => Task.FromResult(coverage);
    }

    private void Setup(bool project = true, bool target = true, List<ApiReviewRunSummary>? aqr = null, List<PerformanceTestRun>? perf = null, bool contractsFail = false)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(project
            ? BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")
            : CurrentWorkspaceSnapshot.None()).Object);
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(target
            ? new FrontendAnalysisContext { ActiveProfile = new FrontendAnalysisProfile { Id = "qa", Name = "QA", TargetUrl = "https://qa.example" } }
            : new FrontendAnalysisContext());
        Services.AddSingleton(context.Object);
        Services.AddSingleton(Mock.Of<IFrontendAnalysisSettingsService>());
        Services.AddSingleton<ITechnologyCoverageApiService>(new FakeCoverageApi(new ProjectTechnologyCoverage { EnvironmentId = "qa", SourceSnapshotId = CurrentSnapshot }));
        Services.AddScoped<ProjectApplicabilityState>();
        _aqr.Setup(a => a.For("qa")).Returns(new ApiReviewHistory { Runs = aqr ?? [] });
        Services.AddSingleton(_aqr.Object);
        _perf.Setup(p => p.RunsAsync("qa", null, It.IsAny<CancellationToken>())).ReturnsAsync(perf ?? []);
        Services.AddSingleton(_perf.Object);
        if (contractsFail) _contracts.Setup(c => c.ProjectsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("down"));
        else _contracts.Setup(c => c.ProjectsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((IReadOnlyList<ContractProject>?)[], (string?)null));
        Services.AddSingleton(_contracts.Object);
    }

    private IRenderedComponent<TComponent> Open<TComponent>(string url) where TComponent : IComponent
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        // A stage page gets its stage from the route, as the router supplies it (technical-testing/{StageSlug}).
        var stage = typeof(TComponent) == typeof(TechnicalTestingStage) ? url.Split('?')[0].Split('/').Last() : null;
        var cut = stage is null ? Render<TComponent>() : (IRenderedComponent<TComponent>)(object)Render<TechnicalTestingStage>(p => p.Add(c => c.StageSlug, stage));
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        return cut;
    }

    private static ApiReviewRunSummary AqrRun(int high) => new(DateTimeOffset.Parse("2026-11-14T10:00:00Z"), "QA", 2, 2, 0, high, 0, 0, 0);

    [Fact]
    public void Home_shows_the_shared_header_with_three_stages_and_leaves_project_and_target_to_the_context_bar()
    {
        Setup();
        var cut = Open<TechnicalTesting>("technical-testing");
        cut.FindAll("[data-testid=twh-stage]").Select(a => a.GetAttribute("href")).Should().Equal(
            "technical-testing", "technical-testing/discover", "technical-testing/plan", "technical-testing/plans");
        cut.Find("[data-testid=twh-title]").TextContent.Should().Be("Teknisk testoversikt");
        // 2026-12-15: the project and «Testmiljø: QA» are in the app header's context bar, not repeated in the workspace header.
        cut.FindAll("[data-testid=twh-project]").Should().BeEmpty();
        cut.Markup.Should().NotContain("Testmiljø: QA");
        cut.FindAll("[data-testid=tt-stage]").Should().BeEmpty("UI review 2026-11-30: the sidebar holds the workflow; no repeated stage list");
    }

    [Fact]
    public void Without_a_project_the_next_step_is_choosing_one_and_no_area_is_shown()
    {
        Setup(project: false);
        var cut = Open<TechnicalTesting>("technical-testing");
        cut.Find("[data-testid=tt-next-action]").GetAttribute("href").Should().Be("project-import");
        cut.FindAll("[data-testid=tt-area]").Should().BeEmpty();
    }

    [Fact]
    public void A_failed_recorded_result_stays_on_its_area_card_under_the_details_and_keeps_its_environment()
    {
        Setup(aqr: [AqrRun(high: 2)]);
        var cut = Open<TechnicalTesting>("technical-testing");
        // UI review 2026-11-30: with a project the one next step comes from the testing status (TechnicalTestingDashboard.Next), not from an area.
        cut.FindAll("[data-testid=tt-next]").Should().BeEmpty();
        // 2026-12-06 (workflow correction): the overview shows progress and blockers, not the area cards — the failed result is the verify step's blocker.
        cut.FindAll("[data-testid=tt-area]").Should().BeEmpty("the area cards belong to the stage pages");
        // 2026-12-06 (user decision): no «Arbeidsflyt» or «Verktøy» section on the overview; the stages are the tabs, the tools are in the sidebar.
        cut.FindAll("[data-testid=tt-flow]").Should().BeEmpty();
        cut.FindAll("[data-testid=tt-tools]").Should().BeEmpty();
        var stage = Open<TechnicalTestingStage>("technical-testing/verify?area=api");
        var api = stage.Find("[data-testid=tt-area][data-area=api]");
        api.GetAttribute("data-runtime").Should().Be("Failed");
        api.QuerySelector("[data-testid=tt-runtime]")!.TextContent.Should().Be("2 funn med høy alvorlighet");
        api.QuerySelector("[data-testid=tt-area-next]")!.TextContent.Should().Contain("Undersøk siste kontroll");

    }

    [Fact]
    public void Verify_lists_runtime_results_with_identity_and_marks_runs_on_an_earlier_source_snapshot()
    {
        var run = new PerformanceTestRun { State = PerformanceRunState.Completed, Verdict = PerformanceQualityVerdict.Pass, VersionLabel = "1.4.2",
            SourceSnapshotId = Guid.NewGuid(), FinishedAt = DateTimeOffset.Parse("2026-11-13T09:00:00Z") };
        Setup(perf: [run]);
        Services.AddSingleton(Evidence(CurrentSnapshot));
        var cut = Open<TechnicalTestingStage>("technical-testing/verify?area=performance");
        cut.Find("[data-testid=tts]").GetAttribute("data-stage").Should().Be("verify");
        cut.FindAll("[data-testid=tt-area]").Select(a => a.GetAttribute("data-area")).Should().Equal("performance");
        var r = cut.Find("[data-testid=tt-run]");
        r.TextContent.Should().Contain("Målene er nådd").And.Contain("QA").And.Contain("1.4.2").And.Contain("Performance Test Review");
        r.GetAttribute("data-stale").Should().Be("true");
        cut.Find("[data-testid=tt-run-stale]").TextContent.Should().Contain("eldre kildeversjon");
        cut.Find("[data-testid=tt-runtime]").TextContent.Should().Contain("kan være utdatert");
        cut.Find("[data-testid=tts-summary]").TextContent.Should().Contain("Resultater fra verktøyene", "2026-12-06: shown on Teknisk testoversikt");
    }

    [Fact]
    public void Only_the_latest_API_run_opens_the_stored_report_older_runs_are_summaries()
    {
        Setup(aqr: [AqrRun(high: 0) with { GeneratedAt = DateTimeOffset.Parse("2026-11-10T10:00:00Z") }, AqrRun(high: 2)]);
        var cut = Open<TechnicalTestingStage>("technical-testing/verify?area=api");

        var runs = cut.FindAll("[data-testid=tt-run]");
        runs.Should().HaveCount(2);
        runs[0].QuerySelector("a")!.GetAttribute("href").Should().Be("api-quality-review?tab=Findings", "the newest run is the stored report");
        runs[1].QuerySelector("a").Should().BeNull("an older run must not open the latest report as if it were its own");
        runs[1].QuerySelector("[data-testid=tt-run-summary]")!.TextContent.Should().Contain("bare et sammendrag");
    }

    [Fact]
    public void An_area_without_runs_says_static_evidence_is_not_a_runtime_result()
    {
        Setup();
        var cut = Open<TechnicalTestingStage>("technical-testing/verify?area=api");
        cut.Find("[data-testid=tt-runs-none]").TextContent.Should().Contain("Ingen registrert kjøring i BirkNext");
        cut.Find("[data-testid=tt-run-tool]").GetAttribute("href").Should().Be("api-quality-review", "the empty state leads to the tool that runs the checks");
        cut.Find("[data-testid=tt-source-tests]").TextContent.Should().NotContain("bestått", "a test found in the source is never shown as a result");
        cut.Find("[data-testid=tt-area]").GetAttribute("data-runtime").Should().Be("NotRun");
        cut.FindAll("[data-testid=tt-run]").Should().BeEmpty();
    }

    [Fact]
    public void Assess_lists_every_area_with_its_applicability_and_the_area_filter()
    {
        Setup();
        var cut = Open<TechnicalTestingStage>("technical-testing/assess");
        cut.FindAll("[data-testid=tt-area]").Select(a => a.GetAttribute("data-area")).Should().Equal("frontend", "api", "integration", "performance"); // Critical E2E: a module of its own (2026-11-30)
        cut.FindAll("[data-testid=tt-filter-area]").Select(a => a.GetAttribute("href")).Should().Contain("technical-testing/discover?area=integration");
        cut.Find("[data-testid=tt-filter-all]").GetAttribute("aria-current").Should().Be("page");
        cut.FindAll("[data-testid=tt-applicability]").Should().HaveCount(4);
    }

    [Fact]
    public void Configure_without_a_target_says_so_and_links_where_to_set_it()
    {
        Setup(target: false);
        var cut = Open<TechnicalTestingStage>("technical-testing/configure?area=api");
        // 2026-12-06: the target is a readiness check with its state, what is missing and where it is set.
        var target = cut.Find("[data-testid=tt-check][data-check=target]");
        target.GetAttribute("data-state").Should().Be("MissingSetup");
        target.QuerySelector("[data-testid=tt-check-detail]")!.TextContent.Should().Be("Ingen testmiljø er aktivt.");
        target.QuerySelector("[data-testid=tt-check-action]")!.GetAttribute("href").Should().Be(TechnicalTestingPresentation.TargetEnvironmentsRoute);
        cut.Find("[data-testid=tt-readiness]").TextContent.Should().Be("Mangler oppsett", "never «Satt opp» while something is missing");
        cut.FindAll("[data-testid=tt-area-link]").Select(a => a.GetAttribute("href")).Should().Contain("api-quality-review");
    }

    [Fact]
    public void The_area_card_lists_what_configuration_is_missing()
    {
        var area = new AreaFacts(TechnicalArea.CriticalE2E, new BirkNext.Applicability.ReviewApplicability { Status = BirkNext.Applicability.ApplicabilityStatus.Applicable, Reason = "flows exist" },
            [], ["No critical flow is defined yet."], []);
        var cut = Render<BirkNext.Web.Components.TechnicalAreaCard>(p => p.Add(c => c.Area, area).Add(c => c.Stage, "configure").Add(c => c.TargetName, "QA").Add(c => c.TestDataAssets, 3));
        cut.Find("[data-testid=tt-area]").GetAttribute("data-configuration").Should().Be("NeedsConfiguration");
        var setup = cut.Find("[data-testid=tt-check][data-check=setup]");
        setup.GetAttribute("data-state").Should().Be("MissingSetup");
        setup.QuerySelector("[data-testid=tt-check-detail]")!.TextContent.Should().Be("No critical flow is defined yet.");
        cut.Find("[data-testid=tt-readiness]").TextContent.Should().Be("Mangler oppsett");
        cut.Find("[data-testid=tt-area]").GetAttribute("data-readiness").Should().Be("MissingSetup");
        cut.FindAll("[data-testid=tt-runtime]").Should().BeEmpty("a stage shows the state it is about; the home shows all three");
    }
    [Fact]
    public void A_failed_read_is_shown_on_its_area_and_the_page_still_renders()
    {
        Setup(contractsFail: true);
        Services.AddSingleton(Evidence(CurrentSnapshot));
        var cut = Open<TechnicalTestingStage>("technical-testing/assess?area=api");
        cut.Find("[data-testid=tt-area-error]").TextContent.Should().Be("Kontraktene kunne ikke leses.");
        cut.FindAll("[data-testid=tt-area]").Should().ContainSingle();
    }

    // ── Stage navigation (user-reported: "clicking Configure & prepare or Verify & investigate appears to do nothing") ──────────────────
    // Root cause: one component served the three stage routes and read the stage from the address in OnParametersSet; moving between two
    // stage routes reuses the instance and, with no parameter change, Blazor called nothing, so the address changed and the content did not.

    [Fact]
    public void The_former_stage_addresses_redirect_to_the_three_stages_and_keep_their_query()
    {
        // 2026-12-06: Technical Testing's stages are Finn og forstå, Planlegg og klargjør and Testplaner (Manual Testing's pages in technical mode);
        // the per-area views are a panel inside them, never a page of their own.
        static IEnumerable<string> Routes(Type page) => page.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>().Select(r => r.Template);
        Routes(typeof(TechnicalTestingAssess)).Should().Equal("/technical-testing/assess");
        Routes(typeof(TechnicalTestingStage)).Should().BeEmpty();
        Routes(typeof(ManualTestingDiscover)).Should().Contain("/technical-testing/discover");
        Routes(typeof(ManualTestingPlan)).Should().Contain("/technical-testing/plan");
        Routes(typeof(TechnicalTestingPlans)).Should().Equal("/technical-testing/plans");

        Setup();
        var nav = Services.GetRequiredService<NavigationManager>();
        foreach (var (page, from, to) in new[] { (typeof(TechnicalTestingAssess), "technical-testing/assess?area=api", "technical-testing/discover?area=api"),
                     (typeof(TechnicalTestingConfigure), "technical-testing/configure", "technical-testing/plan"), (typeof(TechnicalTestingVerify), "technical-testing/verify?area=performance", "technical-testing?area=performance") })
        {
            nav.NavigateTo(from);
            Render(b => { b.OpenComponent(0, page); b.CloseComponent(); });
            nav.Uri.Should().EndWith(to);
        }
    }

    [Fact]
    public void Changing_the_stage_changes_the_content_not_only_the_highlight()
    {
        Setup(perf: [new PerformanceTestRun { State = PerformanceRunState.Completed, Verdict = PerformanceQualityVerdict.Pass, FinishedAt = DateTimeOffset.UtcNow }]);
        var cut = Open<TechnicalTestingStage>("technical-testing/configure");
        Shows(cut, "configure", "Klar til å teste? Per område");
        cut.FindAll("[data-testid=tt-check]").Should().NotBeEmpty("Configure & prepare lists each area's prerequisites");
        cut.FindAll("[data-testid=tt-runs-none], [data-testid=tt-run]").Should().BeEmpty();

        cut.Render(p => p.Add(c => c.StageSlug, "verify"));                       // what the router does when Verify & investigate is clicked
        Shows(cut, "verify", "Resultater fra verktøyene per område");
        cut.FindAll("[data-testid=tt-run]").Should().NotBeEmpty("Verify & investigate lists the recorded runtime results");
        cut.FindAll("[data-testid=tt-check]").Should().BeEmpty("the readiness content of the previous stage is gone");

        cut.Render(p => p.Add(c => c.StageSlug, "assess"));
        Shows(cut, "assess", "Teknisk dekning per område");
        cut.FindAll("[data-testid=tt-applicability]").Should().HaveCount(4, "Finn og analyser lists every area with its applicability (Critical E2E is a module of its own since 2026-11-30)");
        cut.FindAll("[data-testid=tt-run]").Should().BeEmpty();

        cut.Render(p => p.Add(c => c.StageSlug, "configure"));
        Shows(cut, "configure", "Klar til å teste? Per område");

        static void Shows(IRenderedComponent<TechnicalTestingStage> cut, string stage, string title)
        {
            cut.Find("[data-testid=tts]").GetAttribute("data-stage").Should().Be(stage);
            cut.Find("[data-testid=tts-summary] strong").TextContent.Should().Be(title);
        }
    }

    [Fact]
    public void A_stage_page_does_not_repeat_the_overview_figures_and_says_where_they_are()
    {
        // 2026-12-04 (Technical Testing audit): each stage used to render Teknisk testoversikt's figure card again (its own group of tiles and scope
        // picker). The figures live on the overview only; a stage links there, and Planlegg/Verifiser also link the technical Testplaner.
        Setup();
        var cut = Open<TechnicalTestingStage>("technical-testing/assess");
        foreach (var stage in new[] { "assess", "configure", "verify" })
        {
            cut.Render(p => p.Add(c => c.StageSlug, stage));
            cut.FindAll("[data-testid=ttd], [data-testid=ttd-kpi], [data-testid=ttd-kpis]").Should().BeEmpty($"{stage} does not repeat the dashboard");
            cut.Find("[data-testid=tts-overview-link]").GetAttribute("href").Should().Be(TechnicalTestingPresentation.HomeRoute);
            cut.FindAll("[data-testid=tts-plans-link]").Select(a => a.GetAttribute("href")).Should().Equal(stage == "assess" ? Array.Empty<string>() : new[] { TechnicalTestingPresentation.PlansRoute });
        }
    }

    [Fact]
    public void Every_stage_has_content_for_a_project_without_technical_evidence()
    {
        Setup(target: false);
        var cut = Open<TechnicalTestingStage>("technical-testing/assess");
        cut.FindAll("[data-testid=tt-area]").Should().HaveCount(4, "Finn og analyser always lists every area and why it does or does not apply");
        foreach (var stage in new[] { "configure", "verify" })
        {
            cut.Render(p => p.Add(c => c.StageSlug, stage));
            cut.Find("[data-testid=tts]").GetAttribute("data-stage").Should().Be(stage);
            (cut.FindAll("[data-testid=tt-area]").Count > 0 || cut.FindAll("[data-testid=tt-none]").Count == 1).Should().BeTrue($"{stage} shows areas or says why there are none, with a next step");
            cut.FindAll("a[href='technical-testing/discover']").Should().NotBeEmpty("there is always a way on");
        }
    }

    [Fact]
    public void A_change_of_the_same_projects_workspace_reads_the_areas_again_without_the_spinner()
    {
        // 2026-12-07 (TechnicalTestingWorkflowTests: verify listed no area): the project's documents finish loading after the page opened, and which
        // areas apply depends on them. The flicker guard made the page ignore that change and keep its first, incomplete answer.
        Setup();
        var projection = BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(
            BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library"));
        Services.AddSingleton(projection.Object);
        int Reads() => projection.Invocations.Count(i => i.Method.Name == nameof(ICurrentWorkspaceProjection.GetRolePresenceAsync));
        var cut = Open<TechnicalTestingStage>("technical-testing/verify");
        cut.WaitForAssertion(() => Reads().Should().BeGreaterThan(0));
        var before = Reads();

        projection.Setup(p => p.GetAsync()).ReturnsAsync(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library", WorkspaceArtifactType.Specification));
        cut.InvokeAsync(() => projection.Raise(p => p.Changed += null));

        cut.WaitForAssertion(() => Reads().Should().BeGreaterThan(before, "the same project's changed workspace is read again"));
        cut.FindAll("[data-testid=tt-loading]").Should().BeEmpty("a quiet refresh keeps the page and never blanks it to the spinner");
        cut.Find("[data-testid=tts]").GetAttribute("aria-busy").Should().Be("false");
    }

    [Fact]
    public void An_unknown_stage_explains_and_links_the_three_stages()
    {
        Setup();
        var cut = Open<TechnicalTestingStage>("technical-testing/elsewhere");
        cut.Find("[data-testid=tts-unknown]").QuerySelectorAll("a").Select(a => a.GetAttribute("href"))
            .Should().Equal("technical-testing/discover", "technical-testing/plan", "technical-testing/plans");
    }

    [Fact]
    public void On_the_home_the_stages_are_the_header_links_and_no_repeated_stage_list()
    {
        // UI review 2026-11-30: the workflow is in the sidebar and the header's stage links; the home no longer repeats it as a list.
        Setup();
        var cut = Open<TechnicalTesting>("technical-testing");
        cut.FindAll("[data-testid=tt-stages]").Should().BeEmpty();
        cut.FindAll("[data-testid=twh-stage]").Select(a => (a.GetAttribute("data-stage"), a.GetAttribute("href"), a.TextContent.Trim()))
            .Select(x => (x.Item1, x.Item2)).Should().Equal(("home", "technical-testing"), ("discover", "technical-testing/discover"), ("plan", "technical-testing/plan"), ("plans", "technical-testing/plans"));
    }

    [Fact]
    public void An_older_deep_link_to_the_Critical_E2E_area_says_where_the_module_is_and_links_it()
    {
        Setup();
        var cut = Open<TechnicalTestingStage>("technical-testing/verify?area=e2e");
        cut.Find("[data-testid=tt-critical-e2e-link]").GetAttribute("href").Should().Be("ui-test-automation");
        cut.FindAll("[data-testid=tt-area]").Should().NotBeEmpty("the stage still opens with every area");
    }

    /// <summary>Project evidence whose main package is the given snapshot (Peek only; no backend).</summary>
    private static BirkNext.Web.Services.ProjectEvidence.IProjectEvidenceService Evidence(Guid snapshot)
    {
        var package = new BirkNext.Web.Services.ProjectEvidence.ProjectEvidencePackage("import-lib", "Library", "library.zip", "sha", DateTimeOffset.UnixEpoch, snapshot, [],
            new Dictionary<WorkspaceArtifactType, int>(), 0, [], [], [], null);
        var evidence = new Mock<BirkNext.Web.Services.ProjectEvidence.IProjectEvidenceService>();
        evidence.Setup(e => e.Peek(It.IsAny<string?>())).Returns(new BirkNext.Web.Services.ProjectEvidence.ProjectEvidenceView("qa", "QA", null, package, [], [], [], []));
        return evidence.Object;
    }
}