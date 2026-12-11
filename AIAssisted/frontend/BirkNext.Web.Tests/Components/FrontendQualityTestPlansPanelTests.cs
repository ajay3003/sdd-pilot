using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-11 (user: «Frontend Quality Review … Add automated testplan tab»): Frontend Quality Review → Automated testplans — the shared tool rule
/// (Verktøy «Frontend Quality Review», the older «Accessibility», or Testtype Universell utforming), what each case checks, the recorded result,
/// «Open in testplan», archived plans disabled, and the kit search box.
/// </summary>
public sealed class FrontendQualityTestPlansPanelTests : BunitContext
{
    private readonly Mock<ITechnicalHistoryApiService> _history = new();

    public FrontendQualityTestPlansPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_history.Object);
    }

    private static ScenarioExecutionEvent Event(ScenarioExecutionStatus status) =>
        new(Guid.NewGuid(), status, "2 axe violations", null, "anna", new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero), "c1", "QA");

    private static ToolTestPlanView Plan(string name, bool archived = false) => new(Guid.NewGuid(), name, "m2lb-universell-utforming", archived, false, [], 20,
    [
        new("c1", "UU-01", "Forsiden har ingen automatiske WCAG-brudd", TestCaseType.Accessibility, TestExecutionMethod.Automated, [CaseTools.FrontendQualityReview], "Ingen axe-brudd på nivå A og AA")
            { Recorded = Event(ScenarioExecutionStatus.Failed) },
        new("c2", "SIK-07", "Sikkerhetsheadere og CSP er satt", TestCaseType.Security, TestExecutionMethod.Automated, [CaseTools.FrontendQualityReview], null),
    ], "Both");

    private void Returns(params ToolTestPlanView[] plans) =>
        _history.Setup(h => h.ToolTestPlansAsync(CaseTools.FrontendQualityReview, "m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((plans.ToList(), null));

    private IRenderedComponent<FrontendQualityTestPlansPanel> Open()
    {
        var cut = Render<FrontendQualityTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=fqt-refresh]").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    [Fact]
    public void Each_case_shows_what_it_checks_its_recorded_result_and_opens_in_its_testplan()
    {
        Returns(Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        var cut = Open();
        var cases = cut.FindAll("[data-testid=fqt-case]");
        cases.Select(c => c.GetAttribute("data-recorded")).Should().Equal("failed", "none");
        cases[0].QuerySelector("[data-testid=fqt-case-recorded]")!.GetAttribute("title").Should().Contain("in QA").And.Contain("anna");
        cases[1].QuerySelector("[data-testid=fqt-case-recorded]")!.TextContent.Should().Be("Not run");
        cases[0].QuerySelector("[data-testid=fqt-case-detail]")!.TextContent.Should().Contain("axe");
        cases[0].QuerySelector("[data-testid=fqt-case-open]")!.GetAttribute("href").Should().Contain("draft=").And.Contain("case=c1");
        cut.Find("[data-testid=fqt-plan]").TextContent.Should().Contain("2 frontend cases of 20").And.Contain("1 failed");
        cut.Find("[data-testid=fqt-search]").ClassList.Should().Contain("ui-search-input", "the kit's search box");
    }

    [Fact]
    public void Archived_plans_are_disabled_and_search_narrows_the_list()
    {
        Returns(Plan("Gammel UU-plan", archived: true), Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        var cut = Open();
        var plans = cut.FindAll("[data-testid=fqt-plan]");
        plans.Select(p => p.GetAttribute("data-archived")).Should().Equal(null, "true");
        plans[1].GetAttribute("title").Should().Be(ApiTestPlansPresentation.ArchivedTip);
        plans[1].QuerySelector("[data-testid=fqt-plan-toggle]")!.Click();
        cut.Find("[data-archived=true] [data-testid=fqt-case-open]").HasAttribute("disabled").Should().BeTrue();

        cut.Find("[data-testid=fqt-search]").Input("gammel");
        cut.FindAll("[data-testid=fqt-plan]").Should().ContainSingle().Which.GetAttribute("data-archived").Should().Be("true");
    }

    [Fact]
    public void No_plan_says_how_a_case_becomes_an_automated_frontend_case()
    {
        Returns();
        Open().Find("[data-testid=fqt-none]").TextContent.Should().Contain("Frontend Quality Review").And.Contain("Automatisert");
    }

    [Fact]
    public void The_shared_rule_counts_the_older_Accessibility_name_and_Testtype_Universell_utforming_as_Frontend_Quality_Review()
    {
        ToolTestPlans.Aliases(CaseTools.FrontendQualityReview).Should().Equal(CaseTools.FrontendQualityReview, CaseTools.Accessibility);
        ToolTestPlans.TypeOf(CaseTools.FrontendQualityReview).Should().Be(TestCaseType.Accessibility);
        CaseTools.All.Should().Contain(CaseTools.FrontendQualityReview);
        CaseTools.Parse("frontend quality review; Manuell").Should().Equal(CaseTools.FrontendQualityReview, CaseTools.Manual);
    }
}
