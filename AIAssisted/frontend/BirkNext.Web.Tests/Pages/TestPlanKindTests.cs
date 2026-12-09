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
        Names(cut).Should().BeEquivalentTo(["Regresjon M2LB"], "2026-12-06: Manuell testing lists only plans tagged Manuell");
        cut.Find("[data-testid=mt-plans-active]").TextContent.Should().Be("Aktive (1)");
        var elsewhere = cut.Find("[data-testid=mt-plans-elsewhere]");
        elsewhere.TextContent.Should().Contain("2 testplaner er i Teknisk testing").And.Contain("Teknisk testing → Testplaner");
        elsewhere.QuerySelector("a")!.GetAttribute("href").Should().Be(TechnicalTestingPresentation.PlansRoute);
    }

    [Fact]
    public void Technical_Testing_lists_technical_and_both()
    {
        var cut = List("technical", new Mock<ITestPlanSuggestionsApiService>().Object);
        Names(cut).Should().BeEquivalentTo("M2LB – Iterasjon 14", "Tilgangstest");
        cut.Find("[data-testid=mt-plans-elsewhere]").TextContent.Should().Contain("i Manuell testing").And.Contain("Manuell testing → Testplaner");
    }

    /// <summary>2026-12-09 (user: «no point of tagging testplan … as technical in Manual testing»): the workspace is the plan's place — no tag.</summary>
    [Fact]
    public void No_plan_shows_a_tag_the_workspace_is_its_place()
    {
        var cut = List("technical", new Mock<ITestPlanSuggestionsApiService>().Object);
        cut.FindAll("[data-testid=mt-plan-kind]").Should().BeEmpty();
    }

    [Fact]
    public void Moving_a_plan_to_Technical_Testing_sends_the_revision_shown_and_reloads()
    {
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.SetKindAsync(Manual, It.IsAny<TestPlanKindRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Plan(Manual, "Regresjon M2LB", ScenarioTestKind.Technical, 4), (string?)null));
        var reloaded = 0;
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, Workspace()).Add(x => x.Api, api.Object).Add(x => x.Changed, () => reloaded++));

        var row = cut.Find($"[data-testid=mt-plan][data-plan='{Manual}']");
        row.QuerySelectorAll("[data-testid=mt-plan-kind-set]").Select(b => b.GetAttribute("data-kind")).Should().Equal("Technical");
        row.QuerySelector("[data-testid=mt-plan-kind-set]")!.TextContent.Should().Contain("Flytt til Teknisk testing");
        cut.Find($"[data-testid=mt-plan][data-plan='{Manual}'] [data-testid=mt-plan-kind-set][data-kind=Technical]").Click();

        cut.WaitForAssertion(() => api.Verify(x => x.SetKindAsync(Manual, new TestPlanKindRequest(3, ScenarioTestKind.Technical), It.IsAny<CancellationToken>()), Times.Once));
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans-message]").TextContent.Should().Contain("flyttet til Teknisk testing"));
        reloaded.Should().BeGreaterThan(0);
    }

    [Fact]
    public void An_empty_technical_list_says_how_to_create_or_move_a_plan_there()
    {
        var ws = new TestPlanWorkspace { ProjectKey = "m2lb", CanWrite = true, Drafts = [Plan(Manual, "Regresjon M2LB", ScenarioTestKind.Manual)] };
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, ws).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object).Add(x => x.Audience, "technical"));
        cut.Find("[data-testid=mt-plans-none]").TextContent.Should().Contain("Ingen teknisk testplan ennå").And.Contain("Flytt til Teknisk testing");
    }

    /// <summary>
    /// 2026-12-06 (blocker): «M2LB – Personverntest» opened from Technical Testing → Testplaner landed in Manual Testing → Planlegg og klargjør.
    /// Every plan link in a workspace's list stays in that workspace.
    /// </summary>
    [Theory]
    [InlineData("technical", "technical-testing/")]
    [InlineData("manual", "manual-testing/")]
    public void A_plan_opened_from_a_workspaces_list_stays_in_that_workspace(string audience, string prefix)
    {
        var cut = List(audience, new Mock<ITestPlanSuggestionsApiService>().Object);

        var links = cut.FindAll("[data-testid=mt-plan] a[href*='draft='], [data-testid=mt-plan] a[href*='plan=']").Select(a => a.GetAttribute("href")!).ToList();
        links.Should().NotBeEmpty();
        links.Should().OnlyContain(h => h.StartsWith(prefix, StringComparison.Ordinal), "open and Testgjennomføring stay in the workspace the list is shown in");
        cut.Find("[data-testid=mt-plan-open]").GetAttribute("href").Should().StartWith(TestingWorkspaceRoutes.Plan(audience == "technical") + "?draft=");
    }

    /// <summary>
    /// The same kind of problem anywhere a page or component is shared by Manual Testing and Technical Testing: a link to a Manual Testing page with
    /// a plan, case or execution in it is always chosen by the workspace (a ternary or <see cref="TestingWorkspaceRoutes"/>), never written fixed.
    /// </summary>
    [Fact]
    public void Shared_pages_never_link_a_plan_or_case_to_Manual_Testing_alone()
    {
        var web = Path.Combine(FindFrontend(), "BirkNext.Web");
        string[] shared = ["Pages/ManualTestingPlan.razor", "Pages/ManualTestingDiscover.razor", "Pages/ManualTestingPlanExecution.razor",
            "Components/ManualTesting/SavedPlans.razor", "Components/ManualTesting/PlanExecution.razor"];
        var fixedLink = new System.Text.RegularExpressions.Regex(@"\{M\.(PlanRoute|PlansRoute|DiscoverRoute)\}\?(draft|case|structure|plans|plan)=|""/?manual-testing/(plan|plan-execution|discover)\?(draft|case|plan|structure)=");
        var offenders = shared.SelectMany(f => File.ReadAllLines(Path.Combine(web, f)).Select((l, i) => (f, i + 1, l)))
            .Where(x => fixedLink.IsMatch(x.l)).Select(x => $"{x.f}:{x.Item2}").ToList();
        offenders.Should().BeEmpty("a fixed Manual Testing link sends Technical Testing users to the other workspace");
    }

    private static string FindFrontend([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "")
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "BirkNext.Web", "BirkNext.Web.csproj"))) return dir.FullName;
            else if (File.Exists(Path.Combine(dir.FullName, "frontend", "BirkNext.Web", "BirkNext.Web.csproj"))) return Path.Combine(dir.FullName, "frontend");
        // Built under another --artifacts-path: find the sources from this file (frontend/BirkNext.Web.Tests/Pages/TestPlanKindTests.cs).
        var fromSource = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(thisFile)));
        if (fromSource is not null && File.Exists(Path.Combine(fromSource, "BirkNext.Web", "BirkNext.Web.csproj"))) return fromSource;
        throw new DirectoryNotFoundException("frontend not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void The_tag_rules_are_one_place()
    {
        TestPlanKinds.InManualTesting(null).Should().BeTrue("a plan never tagged is manual");
        TestPlanKinds.InTechnicalTesting(null).Should().BeFalse();
        TestPlanKinds.InManualTesting(ScenarioTestKind.Both).Should().BeFalse("2026-12-06: «Manuell og teknisk» is listed in Teknisk testing only");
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
        groups.Single(g => g.Id == "tt-tools").Routes.Last().Should().Be("dependency-review", "2026-12-08: Dependency Review is under Verktøy");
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
