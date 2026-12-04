using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-04: a test plan's tag — «Manuell», «Teknisk» or «Manuell og teknisk» — decides which workspace's Testplaner lists it, and a tester changes
/// it on the plan's card. Technical Testing has its own Testplaner and its tools are visible.
/// </summary>
public sealed class TestPlanKindTests : BunitContext
{
    private static readonly Guid Manual = Guid.Parse("11111111-1111-1111-1111-111111111111"), Technical = Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Both = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public TestPlanKindTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static TestPlanDraftSummary Plan(Guid id, string name, ScenarioTestKind kind, int revision = 3) =>
        new(id, "project:m2lb", name, null, revision, 5, 2, 1, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Scenarios = 3, ProjectName = "M2LB", Kind = kind };

    private static TestPlanWorkspace Workspace() => new()
    {
        ProjectKey = "m2lb", CanWrite = true,
        Drafts = [Plan(Manual, "Regresjon M2LB", ScenarioTestKind.Manual), Plan(Technical, "M2LB – Iterasjon 14", ScenarioTestKind.Technical), Plan(Both, "Tilgangstest", ScenarioTestKind.Both)],
    };

    private IRenderedComponent<SavedPlans> List(string audience, ITestPlanSuggestionsApiService api) =>
        Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, api).Add(x => x.Audience, audience));

    private static IEnumerable<string> Names(IRenderedComponent<SavedPlans> cut) =>
        cut.FindAll("[data-testid=mt-plan] .msb-plan-name").Select(n => n.TextContent.Trim());

    [Fact]
    public void Manual_Testing_lists_manual_and_both_and_says_where_the_technical_plan_is()
    {
        var cut = List("manual", new Mock<ITestPlanSuggestionsApiService>().Object);
        Names(cut).Should().BeEquivalentTo("Regresjon M2LB", "Tilgangstest");
        cut.Find("[data-testid=mt-plans-active]").TextContent.Should().Be("Aktive (2)");
        var elsewhere = cut.Find("[data-testid=mt-plans-elsewhere]");
        elsewhere.TextContent.Should().Contain("1 testplan er merket Teknisk").And.Contain("Teknisk testing → Testplaner");
        elsewhere.QuerySelector("a")!.GetAttribute("href").Should().Be(TechnicalTestingPresentation.PlansRoute);
    }

    [Fact]
    public void Technical_Testing_lists_technical_and_both()
    {
        var cut = List("technical", new Mock<ITestPlanSuggestionsApiService>().Object);
        Names(cut).Should().BeEquivalentTo("M2LB – Iterasjon 14", "Tilgangstest");
        cut.Find("[data-testid=mt-plans-elsewhere]").TextContent.Should().Contain("merket Manuell").And.Contain("Manuell testing → Testplaner");
    }

    [Fact]
    public void Every_plan_shows_its_tag()
    {
        var cut = List("manual", new Mock<ITestPlanSuggestionsApiService>().Object);
        cut.FindAll("[data-testid=mt-plan-kind]").Select(k => (k.GetAttribute("data-kind"), k.TextContent)).Should().BeEquivalentTo(
            [("Manual", "Manuell"), ("Both", "Manuell og teknisk")]);
    }

    [Fact]
    public void Marking_a_plan_technical_sends_the_revision_shown_and_reloads()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.SetKindAsync(Manual, It.IsAny<TestPlanKindRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Plan(Manual, "Regresjon M2LB", ScenarioTestKind.Technical, 4), (string?)null));
        var reloaded = 0;
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, api.Object).Add(x => x.Changed, () => reloaded++));

        var row = cut.Find($"[data-testid=mt-plan][data-plan='{Manual}']");
        row.QuerySelectorAll("[data-testid=mt-plan-kind-set]").Select(b => b.GetAttribute("data-kind")).Should().Equal("Technical", "Both");
        cut.Find($"[data-testid=mt-plan][data-plan='{Manual}'] [data-testid=mt-plan-kind-set][data-kind=Technical]").Click();

        cut.WaitForAssertion(() => api.Verify(x => x.SetKindAsync(Manual, new TestPlanKindRequest(3, ScenarioTestKind.Technical), It.IsAny<CancellationToken>()), Times.Once));
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans-message]").TextContent.Should().Contain("merket Teknisk").And.Contain("ikke lenger her"));
        reloaded.Should().BeGreaterThan(0);
    }

    [Fact]
    public void An_empty_technical_list_says_how_to_tag_a_plan()
    {
        var ws = new TestPlanWorkspace { ProjectKey = "m2lb", CanWrite = true, Drafts = [Plan(Manual, "Regresjon M2LB", ScenarioTestKind.Manual)] };
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, ws).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object).Add(x => x.Audience, "technical"));
        cut.Find("[data-testid=mt-plans-none]").TextContent.Should().Contain("Ingen testplan er merket Teknisk").And.Contain("Merk som Teknisk");
    }

    [Fact]
    public void The_tag_rules_are_one_place()
    {
        TestPlanKinds.InManualTesting(null).Should().BeTrue("a plan never tagged is manual");
        TestPlanKinds.InTechnicalTesting(null).Should().BeFalse();
        TestPlanKinds.InManualTesting(ScenarioTestKind.Both).Should().BeTrue();
        TestPlanKinds.InTechnicalTesting(ScenarioTestKind.Both).Should().BeTrue();
        TestPlanKinds.InManualTesting(ScenarioTestKind.Technical).Should().BeFalse();
        TestPlanKinds.Label(ScenarioTestKind.Technical).Should().Be("Teknisk");
    }

    [Fact]
    public void Technical_Testing_has_Testplaner_and_its_tools_in_the_sidebar_with_API_Quality_Review_first()
    {
        var groups = WorkspaceViews.Of(WorkspaceView.TechnicalTester).Groups!;
        groups.Single(g => g.Id == "tt-workspace").Links!.Select(l => l.Route).Should().Contain(TechnicalTestingPresentation.PlansRoute);
        groups.Single(g => g.Id == "tt-tools").Routes.First().Should().Be("api-quality-review");
    }

    [Fact]
    public void The_overview_tools_start_with_API_Quality_Review_as_the_primary_tool()
    {
        TechnicalTestingPresentation.Tools[0].Key.Should().Be("api-quality-review");
        TechnicalTestingPresentation.Tools.Where(t => t.Primary).Should().ContainSingle();
        TechnicalTestingPresentation.Tools.Select(t => t.Key).Should().Contain(["endpoint-discovery", "plans", "frontend-quality-review", "contract-testing", "integrations", "performance"]);
        TechnicalTestingPresentation.Tools.Single(t => t.Key == "plans").Href.Should().Be("technical-testing/plans");
    }
}
