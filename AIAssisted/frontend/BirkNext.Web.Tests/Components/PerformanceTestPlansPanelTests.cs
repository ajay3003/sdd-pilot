using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-11 (user: «create same type of Automated testplan tab as you did in AQR.. All testplans tagged automatisert og ytelse … Testplans should
/// follow status from testplans page — like arkivert»): Performance Test Review → Automated testplans — recorded result per case, the case's load
/// figures into a new k6 definition, archived plans disabled with the reason, search and filters.
/// </summary>
public sealed class PerformanceTestPlansPanelTests : BunitContext
{
    private readonly Mock<ITechnicalHistoryApiService> _history = new();

    public PerformanceTestPlansPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_history.Object);
    }

    private static ScenarioExecutionEvent Event(ScenarioExecutionStatus status) =>
        new(Guid.NewGuid(), status, "p95 2600 ms", null, "anna", new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero), "c1", "QA");

    private static ToolTestPlanView Plan(string name, bool archived = false, string kind = "Technical") => new(Guid.NewGuid(), name, null, archived, true, [CaseTools.Performance], 3,
    [
        new("c1", "PERF-01", "Søk svarer raskt under last", TestCaseType.Performance, TestExecutionMethod.Automated, [CaseTools.Performance], "p95 under 2000 ms")
            { Recorded = Event(ScenarioExecutionStatus.Failed), LoadText = "300 søk per time\np95 under 2000 ms" },
        new("c2", "PERF-02", "Innlogging tåler topp", TestCaseType.Performance, TestExecutionMethod.Automated, [CaseTools.Performance], null),
    ], kind);

    private void Returns(params ToolTestPlanView[] plans) =>
        _history.Setup(h => h.ToolTestPlansAsync(CaseTools.Performance, "m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((plans.ToList(), null));

    private IRenderedComponent<PerformanceTestPlansPanel> Open()
    {
        var cut = Render<PerformanceTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ptp-refresh]").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    [Fact]
    public void Each_case_shows_the_result_its_testplan_holds_and_opens_a_new_k6_definition_with_its_figures()
    {
        Returns(Plan("Ytelse søk"));
        var cut = Open();
        var cases = cut.FindAll("[data-testid=ptp-case]");
        cases.Select(c => c.GetAttribute("data-recorded")).Should().Equal("failed", "none");
        cases[0].QuerySelector("[data-testid=ptp-case-recorded]")!.GetAttribute("title").Should().Contain("in QA").And.Contain("anna");
        cases[1].QuerySelector("[data-testid=ptp-case-recorded]")!.TextContent.Should().Be("Not run");
        cases[0].QuerySelector("[data-testid=ptp-case-load]")!.TextContent.Should().Contain("2000");
        var href = cases[0].QuerySelector("[data-testid=ptp-case-definition]")!.GetAttribute("href")!;
        href.Should().StartWith("performance-test-review?").And.Contain("fromCase=").And.Contain("targetMs=2000");
        cut.Find("[data-testid=ptp-plan-open]").GetAttribute("href").Should().StartWith(TechnicalTestingPresentation.PlanRoute + "?draft=");
        cut.Find("[data-testid=ptp-plan]").TextContent.Should().Contain("2 performance cases of 3").And.Contain("1 failed");
    }

    [Fact]
    public void Archived_plans_are_disabled_with_their_reason_and_search_and_filters_narrow_the_list()
    {
        Returns(Plan("Gammel ytelsesplan", archived: true), Plan("Ytelse søk", kind: "Manual"));
        var cut = Open();
        var plans = cut.FindAll("[data-testid=ptp-plan]");
        plans.Select(p => p.GetAttribute("data-archived")).Should().Equal(null, "true");
        plans[1].GetAttribute("title").Should().Be(ApiTestPlansPresentation.ArchivedTip);
        plans[0].QuerySelector("[data-testid=ptp-plan-open]")!.GetAttribute("href").Should().StartWith(ManualTestingPresentation.PlanRoute);

        // The archived plan is collapsed; opened, its definition button is disabled.
        plans[1].QuerySelector("[data-testid=ptp-plan-toggle]")!.Click();
        cut.Find("[data-archived=true] [data-testid=ptp-case-definition]").HasAttribute("disabled").Should().BeTrue();

        cut.Find("[data-testid=ptp-search]").Input("gammel");
        cut.FindAll("[data-testid=ptp-plan]").Should().ContainSingle().Which.GetAttribute("data-archived").Should().Be("true");
        cut.Find("[data-testid=ptp-search]").Input("");
        ToolTestPlansPresentation.Filter([Plan("a"), Plan("b", archived: true)], "", "failed").Should().ContainSingle(p => !p.Archived);
        ToolTestPlansPresentation.Filter([Plan("a"), Plan("b", archived: true)], "", "archived").Should().ContainSingle(p => p.Archived);
    }

    [Fact]
    public void No_plan_says_how_a_case_becomes_an_automated_performance_case()
    {
        Returns();
        Open().Find("[data-testid=ptp-none]").TextContent.Should().Contain("Ytelse").And.Contain("Automatisert");
    }

    // ── 2026-12-11 (user: «Cant see Run button on automated») ─────────────────────────────────────────────────────────────────────────────
    private static readonly BirkNext.PerformanceTests.PerformanceTestDefinition Linked = new()
    {
        Id = "def-1", Name = "Søk under last",
        Scenario = new BirkNext.PerformanceTests.PerformanceScenario { Steps = [new BirkNext.PerformanceTests.HttpPerformanceStep { Name = "search", RelativePath = "/api/search" }] },
    };

    private IRenderedComponent<PerformanceTestPlansPanel> OpenWithRuns(ToolTestPlanView plan, List<IReadOnlyList<PerformanceCaseRunItem>> runs, List<string> prepared,
        BirkNext.PerformanceTests.PerformanceTestDefinition? definition = null)
    {
        Returns(plan);
        var cut = Render<PerformanceTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb")
            .Add(x => x.Links, new Dictionary<string, string> { [PerformanceCaseLinks.Key(plan.PlanId, "c1")] = "def-1" })
            .Add(x => x.Definitions, [definition ?? Linked])
            .Add(x => x.OnRun, items => runs.Add(items))
            .Add(x => x.OnPrepare, t => prepared.Add(t.Case.CaseId)));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ptp-refresh]").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    [Fact]
    public void A_linked_case_shows_Run_and_Open_definition_and_an_unlinked_case_Prepare_run()
    {
        var plan = Plan("Ytelse søk");
        var runs = new List<IReadOnlyList<PerformanceCaseRunItem>>(); var prepared = new List<string>();
        var cut = OpenWithRuns(plan, runs, prepared);
        var cases = cut.FindAll("[data-testid=ptp-case]");
        cases[0].QuerySelector("[data-testid=ptp-case-run]")!.TextContent.Trim().Should().Be("Run");
        cases[0].QuerySelector("[data-testid=ptp-case-run]")!.GetAttribute("title").Should().Be(PerformanceCaseRuns.RunTip);
        cases[0].QuerySelector("[data-testid=ptp-case-open-definition]").Should().NotBeNull();
        cases[0].QuerySelector("[data-testid=ptp-case-linked]")!.TextContent.Should().Contain("Søk under last").And.Contain("1 request");
        cases[1].QuerySelector("[data-testid=ptp-case-run]").Should().BeNull();
        cases[1].QuerySelector("[data-testid=ptp-case-prepare]")!.GetAttribute("title").Should().Be(PerformanceCaseRuns.PrepareTip);

        cases[0].QuerySelector("[data-testid=ptp-case-run]")!.Click();
        runs.Should().ContainSingle().Which.Should().ContainSingle().Which.DefinitionId.Should().Be("def-1");
        cut.Find("[data-testid=ptp-case][data-case=c2] [data-testid=ptp-case-prepare]").Click();
        prepared.Should().Equal("c2");
        cut.Find("[data-testid=ptp-run-all]").TextContent.Should().Contain("Run all ready (1)");
        cut.Find("[data-testid=ptp-run-all]").Click();
        runs.Should().HaveCount(2);
    }

    [Fact]
    public void A_linked_load_test_without_requests_cannot_run_and_says_why()
    {
        var runs = new List<IReadOnlyList<PerformanceCaseRunItem>>(); var prepared = new List<string>();
        var cut = OpenWithRuns(Plan("Ytelse søk"), runs, prepared, Linked with { Scenario = new BirkNext.PerformanceTests.PerformanceScenario() });
        var run = cut.Find("[data-testid=ptp-case][data-case=c1] [data-testid=ptp-case-run]");
        run.HasAttribute("disabled").Should().BeTrue();
        run.GetAttribute("title").Should().Be(PerformanceCaseRuns.NoStepsTip);
        cut.Find("[data-testid=ptp-run-all]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=ptp-run-all]").GetAttribute("title").Should().Contain("Prepare run");
    }

    [Fact]
    public void Prepare_run_finds_the_saved_real_calls_that_match_the_case()
    {
        BirkNext.LocalHttpsProxy.SavedCall Saved(string id, string name, string path, string? op = null) => new()
        {
            Id = id, Name = name, SubGroup = op is null ? null : "Person",
            Call = new BirkNext.LocalHttpsProxy.ObservedCall
            {
                Id = id, Method = op is null ? "GET" : "POST", Path = path, Url = "https://m2lbqa.example.test" + path, StatusCode = 200,
                GraphQlOperationType = op is null ? BirkNext.LocalHttpsProxy.GraphQlOperationType.None : BirkNext.LocalHttpsProxy.GraphQlOperationType.Query, GraphQlOperationName = op, GraphQlQuery = op is null ? null : $"query {op} {{ x }}",
            },
        };
        var saved = new[]
        {
            Saved("a", "searchBarn", "/api/person/graphql", "searchBarn"),
            Saved("b", "code-lists", "/api/skole/v1/utdanning/code-lists"),
            Saved("c", "delete user", "/api/autorisasjon/v1/users/1") with { Call = Saved("c", "x", "/api/autorisasjon/v1/users/1").Call with { Method = "DELETE" } },
        };
        PerformanceCaseRuns.MatchSavedCalls("YT-13 PersonService search", "p95 under 2000 ms", saved).Select(c => c.Id).Should().Equal("a");
        PerformanceCaseRuns.MatchSavedCalls("Søk etter barn svarer raskt", null, saved).Select(c => c.Id).Should().Equal("a");
        PerformanceCaseRuns.MatchSavedCalls("Innlogging tåler topp", null, saved).Should().BeEmpty("no shared word: nothing is guessed");
        PerformanceCaseRuns.MatchSavedCalls("Slett bruker users", null, saved).Should().BeEmpty("a call that changes data is never a load-test step");
    }
}
