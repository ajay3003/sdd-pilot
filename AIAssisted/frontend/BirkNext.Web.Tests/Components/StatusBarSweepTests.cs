using BirkNext.TestPlanning;
using BirkNext.Ui;
using BirkNext.Web.Components;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-13 (user rule: «one status → colour rule for every bar in BirkNext, defined in BirkNext.Ui»): the test-status bars of Testoversikt's
/// plan cards and Testgjennomføring are the kit StatusBar (colour from TestStatusStyle, counts in the accessible name and tooltip, «Uten
/// testtilfelle» apart from «Ikke kjørt»), the HTML Testrapport writes the kit's hex values, and no page keeps its own pass/fail colours for a bar.
/// </summary>
public sealed class StatusBarSweepTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("13131313-0000-0000-0000-000000000099");

    public StatusBarSweepTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    [Fact]
    public void A_plan_card_draws_its_run_with_the_kit_StatusBar_and_planned_only_scenarios_are_without_a_test_case()
    {
        var plans = new List<OverviewPlan>
        {
            new(PlanId, "Iterasjon 14", 6, 4, 2, 0, [], DateTimeOffset.UtcNow) { Execution = new PlanExecutionCounts(7, 3, 2, 1, 1), Suites = 2, PlannedOnly = 2 },
        };
        var cut = Render<OverviewPlansPanel>(p => p.Add(x => x.Plans, plans).Add(x => x.PlanRoute, "manual-testing/plan").Add(x => x.PlansRoute, "manual-testing/plans"));

        var exec = cut.Find("[data-testid=mto-plan-exec]");
        (exec.GetAttribute("data-passed"), exec.GetAttribute("data-failed"), exec.GetAttribute("data-blocked"), exec.GetAttribute("data-notrun"), exec.GetAttribute("data-notestcase"))
            .Should().Be(("2", "1", "1", "3", "2"));
        exec.QuerySelector("svg").Should().BeNull("the page-local SVG bar with its own hex colours is gone");
        var segs = exec.QuerySelectorAll(".ui-statusbar .ui-statusbar-seg");
        segs.Select(s => (s.GetAttribute("data-status"), s.GetAttribute("data-count"))).Should().Equal(("Passed", "2"), ("Failed", "1"), ("Blocked", "1"), ("NotRun", "1"), ("NoTestCase", "2"));
        segs.Select(s => s.ClassList.Single(c => c.StartsWith("ui-status-"))).Should().Equal(
            Enum.GetValues<TestStatus>().Select(TestStatusStyle.Class), "the colour is the kit's, one class per status");
        var track = exec.QuerySelector(".ui-statusbar-track")!;
        const string name = "Gjennomføring i denne testplanen: 2 bestått, 1 feilet, 1 blokkert, 1 ikke kjørt, 2 uten testtilfelle av 7 scenarioer";
        (track.GetAttribute("role"), track.GetAttribute("aria-label"), track.GetAttribute("title")).Should().Be(("img", name, name));
        exec.QuerySelectorAll(".ui-statusbar-key").Select(k => k.TextContent.Trim()).Should().Equal("Bestått 2", "Feilet 1", "Blokkert 1", "Ikke kjørt 1", "Uten testtilfelle 2");
    }

    [Fact]
    public void An_unrun_plan_shows_only_what_happened_in_its_legend()
    {
        var plans = new List<OverviewPlan> { new(PlanId, "Ny", 3, 0, 3, 0, [], DateTimeOffset.UtcNow) { Execution = new PlanExecutionCounts(3, 3, 0, 0, 0), PlannedOnly = 0 } };
        var cut = Render<OverviewPlansPanel>(p => p.Add(x => x.Plans, plans).Add(x => x.PlanRoute, "r").Add(x => x.PlansRoute, "rs"));
        cut.FindAll("[data-testid=mto-plan-exec] .ui-statusbar-key").Select(k => k.TextContent.Trim()).Should().Equal("Ikke kjørt 3");
        cut.Find("[data-testid=mto-plan-exec] .ui-statusbar-seg").ClassList.Should().Contain(TestStatusStyle.Class(TestStatus.NotRun));
    }

    [Fact]
    public void Testgjennomforing_draws_the_run_with_the_kit_StatusBar_and_counts_a_scenario_without_a_case_apart()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        ScenarioOccurrence Occ(string key, ScenarioExecutionStatus status, params string[] caseIds) => new()
        {
            Key = key, ScenarioId = key, Title = key, SuitePath = "Rapportering", CaseIds = [.. caseIds], Status = status,
        };
        var view = new PlanExecutionView
        {
            PlanId = PlanId, PlanName = "M2LB – Admin",
            Occurrences = [Occ("s1", ScenarioExecutionStatus.Passed, "c1"), Occ("s2", ScenarioExecutionStatus.Failed, "c2"), Occ("s3", ScenarioExecutionStatus.NotRun, "c3"), Occ("s4", ScenarioExecutionStatus.NotRun)],
        };
        api.Setup(x => x.ExecutionAsync(PlanId, It.IsAny<CancellationToken>())).ReturnsAsync((view, (string?)null));
        var cut = Render<PlanExecution>(p => p.Add(x => x.PlanId, PlanId).Add(x => x.Api, api.Object).Add(x => x.CanWrite, true));
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtx-bar]"));

        var bar = cut.Find("[data-testid=mtx-bar]");
        bar.ClassList.Should().Contain("ui-statusbar");
        bar.QuerySelectorAll(".ui-statusbar-seg").Select(s => (s.GetAttribute("data-status"), s.GetAttribute("data-count"), s.ClassList.Single(c => c.StartsWith("ui-status-"))))
            .Should().Equal(("Passed", "1", "ui-status-passed"), ("Failed", "1", "ui-status-failed"), ("NotRun", "1", "ui-status-not-run"), ("NoTestCase", "1", "ui-status-no-test-case"));
        bar.QuerySelector(".ui-statusbar-track")!.GetAttribute("aria-label").Should().Be("1 bestått, 1 feilet, 0 blokkert, 2 ikke kjørt av 4 (1 av de ikke kjørte er uten testtilfelle)");
        cut.Find("[data-testid=mtx-counts]").TextContent.Should().Contain("2 ikke kjørt", "the summary line still counts what the server counts");
    }

    [Fact]
    public void The_HTML_Testrapport_uses_the_kit_status_colours_in_the_light_theme()
    {
        PlanReportBuilder.Colour(ScenarioExecutionStatus.Passed).Should().Be(TestStatusStyle.Hex(TestStatus.Passed));
        PlanReportBuilder.Colour(ScenarioExecutionStatus.Failed).Should().Be(TestStatusStyle.Hex(TestStatus.Failed));
        PlanReportBuilder.Colour(ScenarioExecutionStatus.Blocked).Should().Be(TestStatusStyle.Hex(TestStatus.Blocked));
        PlanReportBuilder.Colour(ScenarioExecutionStatus.NotRun).Should().Be(TestStatusStyle.Hex(TestStatus.NotRun));

        CaseRun Case(string id, ScenarioExecutionStatus s) => new()
        {
            CaseId = id, Title = id, Status = s,
            Latest = s == ScenarioExecutionStatus.NotRun ? null : new ScenarioExecutionEvent(Guid.NewGuid(), s, "c", null, "anna", DateTimeOffset.UtcNow, id, "QA"),
        };
        var cases = new[] { Case("a", ScenarioExecutionStatus.Passed), Case("b", ScenarioExecutionStatus.Failed), Case("c", ScenarioExecutionStatus.Blocked), Case("d", ScenarioExecutionStatus.NotRun) };
        var view = new PlanExecutionView
        {
            PlanId = PlanId, PlanName = "Rapport",
            Occurrences = [new ScenarioOccurrence { Key = "s", ScenarioId = "s", Title = "S", SuitePath = "Gruppe", CaseIds = [.. cases.Select(c => c.CaseId)], Cases = [.. cases], Status = ScenarioExecutionStatus.Failed }],
        };
        var html = PlanReportBuilder.Html(PlanReportBuilder.Build(view, DateTimeOffset.UtcNow));
        foreach (var s in new[] { TestStatus.Passed, TestStatus.Failed, TestStatus.Blocked, TestStatus.NotRun })
            html.Should().Contain($"background:{TestStatusStyle.Hex(s)}", $"the group bar draws {s} in the kit colour");
        html.Should().NotContain("#16a34a").And.NotContain("#d97706", "the report's old green and amber differed from the app");
    }

    [Fact]
    public void No_page_keeps_its_own_pass_fail_colours_for_a_migrated_bar()
    {
        var css = File.ReadAllText(Path.Combine(UiTemplate.UiTemplatePaths.Web, "wwwroot", "css", "manual-testing.css"));
        css.Should().NotContain(".mtx-bar .is-passed").And.NotContain(".mto-exec-seg").And.NotContain(".msb-progress-bar").And.NotContain(".dtr-progress > span")
            .And.NotContain(".mtw-card-bar > span").And.NotContain(".mtw-impl-bar > span").And.NotContain(".mto-meter-fill");
        foreach (var (file, old) in new[]
        {
            ("Components/ManualTesting/SavedPlans.razor", "msb-progress-bar"), ("Pages/ManualTesting.razor", "mto-meter-fill"),
            ("Pages/ManualTestingDiscover.razor", "mtw-impl-bar\" role="), ("Pages/ManualTestingDeveloperReview.razor", "<div class=\"dtr-progress"),
            ("Components/TaskExplorerPanel.razor", "te-phase-bar-fill"), ("Components/DeliveryFeatureExplorer.razor", "dfx-bar-fill"),
            ("Components/SourceAnalysisOverviewPanel.razor", "sao-seg"), ("Pages/DependencyReview.razor", "<span class=\"rc-meter\""),
            ("Pages/ArtifactTraceability.razor", "at-coverage-bar-fill"),
        })
        {
            var text = File.ReadAllText(Path.Combine(UiTemplate.UiTemplatePaths.Web, file));
            text.Should().NotContain(old, $"{file} draws its bar with the kit ProgressBar").And.Contain("ProgressBar", file);
        }
        File.Exists(Path.Combine(UiTemplate.UiTemplatePaths.Web, "Shared", "Components", "Indicators", "ProgressBar.razor")).Should().BeFalse("the unused Web copy is gone");
        File.Exists(Path.Combine(UiTemplate.UiTemplatePaths.Web, "Shared", "Components", "Indicators", "HealthBar.razor")).Should().BeFalse("the unused Web copy is gone");
    }
}
