using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-06 (user, Teknisk testoversikt: «Can we trust this board? … Can't see testplans as tiles?? I thought it used same settings as Manual
/// Testing»): «Kildebeholdning 1485» was explained as «21 REST · 126 GraphQL · 0 sider · 0 integrasjoner» (147); «Planlagt» counted the technical
/// cases of every testplan, Manual Testing's too; «Flere tall» could be an empty heading; and the board had no «Testplaner» panel.
/// </summary>
public sealed class TechnicalDashboardTrustTests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private static readonly Guid TechnicalPlan = Guid.NewGuid(), BothPlan = Guid.NewGuid(), ManualPlan = Guid.NewGuid();

    private static DiscoveredScenario Rest(string id) => new()
    {
        CandidateId = id, ProjectKey = "p", CapabilityId = ScenarioOwnership.ApiContract, SourceCategory = "API contract", Title = "GET /api/" + id,
        CanonicalKey = "contract:ModulA/openapi.yaml#GET /" + id, SourceIdentity = "tss-" + id,
        Evidence = [new("contract-operation", "ModulA/openapi.yaml:12#GET /" + id, "OpenApi")],
    };

    private static DiscoveredScenario Spec(string id) => new()
    {
        CandidateId = id, ProjectKey = "p", CapabilityId = ScenarioOwnership.Specification, Title = "Data synchronised " + id, SourceIdentity = "tss-" + id,
        CanonicalKey = "scenario:" + id, Evidence = [new("specification", "ModulA/specs/001-sync/spec.md#US1", null)],
        Story = new CoverageUserStory { Key = "ModulA/specs/001-sync/spec.md#US1", StoryId = "US1", Title = "Sync", SpecificationPath = "ModulA/specs/001-sync/spec.md" },
    };

    private static OverviewPlan Plan(Guid id, string name, ScenarioTestKind? kind) =>
        new(id, name, 1, 0, 0, 0, ["ModulA"], DateTimeOffset.UtcNow) { Kind = kind, Execution = new PlanExecutionCounts(1, 1, 0, 0, 0) };

    private static OverviewCase Case(Guid plan, string id, string identity) =>
        new() { PlanId = plan, CaseId = id, Title = id, ScenarioIdentity = identity, TestKind = ScenarioTestKind.Technical };

    private void Host(ManualTestingDashboardSettings? settings = null, bool discovered = true)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "p", "P")).Object);
        _api.Setup(a => a.ProjectAsync("p", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "p", GuideKey = "project:p", CanWrite = true }, (string?)null));
        List<DiscoveredScenario> candidates = [Rest("a"), Rest("b"), Spec("s1"), Spec("s2"), Spec("s3")];
        _api.Setup(a => a.TechnicalDiscoveryAsync("p", It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(discovered
            ? (new ScenarioDiscoveryResult { DiscoveryId = "d", ProjectKey = "p", SelectionScope = "|*", Candidates = candidates, Population = new("technical-population-v1", 5, 5, 0, 0) }, (string?)null)
            : ((ScenarioDiscoveryResult?)null, (string?)null));
        _api.Setup(a => a.DiscoverAsync(It.IsAny<ScenarioDiscoveryRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((ScenarioDiscoveryResult?)null, (string?)"Kildegrunnlaget er ikke tilgjengelig."));
        var decisions = new[] { "s1", "s2", "s3" }.Select(s => new OverviewMethodDecision("ModulA/specs/001-sync/spec.md", s, "tss-" + s, ScenarioTestKind.Technical, "tester", DateTimeOffset.UtcNow)).ToList();
        _api.Setup(a => a.OverviewAsync("p", It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingOverview
        {
            ProjectKey = "p", MethodDecisions = decisions,
            Plans = [Plan(TechnicalPlan, "Teknisk testplan", ScenarioTestKind.Technical), Plan(BothPlan, "Felles testplan", ScenarioTestKind.Both), Plan(ManualPlan, "Manuell testplan", null)],
            // One technical case in each kind of plan: the one in Manual Testing's testplan is not Technical Testing's.
            Cases = [Case(TechnicalPlan, "c1", "tss-a"), Case(BothPlan, "c2", "tss-s1"), Case(ManualPlan, "c3", "tss-s2")],
        }, (string?)null));
        if (settings is not null) _api.Setup(a => a.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((settings, (string?)null));
        Services.AddSingleton(_api.Object);
    }

    private IRenderedComponent<TechnicalDashboard> Board()
    {
        var cut = Render<TechnicalDashboard>(p => p.Add(x => x.ProjectKey, "p"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=ttd-primary]").Should().NotBeEmpty());
        return cut;
    }

    private static string Value(IRenderedComponent<TechnicalDashboard> cut, string key) =>
        cut.FindAll("[data-testid=ttd-primary]").Single(k => k.GetAttribute("data-key") == key).GetAttribute("data-value")!;

    [Fact]
    public void Kildebeholdning_names_every_part_so_the_headline_equals_what_is_under_it()
    {
        Host();
        var cut = Board();
        Value(cut, "suggestions").Should().Be("5");
        cut.Find("[data-testid=ttd-inventory-detail]").TextContent.Should().StartWith("2 REST · 0 GraphQL · 3 fra spesifikasjoner",
            "the specification scenarios classified Teknisk are part of the inventory and are said (before only REST, GraphQL, pages and integrations: 2 of 5)");
        var parts = TechnicalTestingDashboard.InventoryParts(TechnicalTestingDashboard.Build([Rest("a"), Rest("b"), Spec("s1")], [],
            TechnicalTestingDashboard.Decisions([new("ModulA/specs/001-sync/spec.md", "s1", "tss-s1", ScenarioTestKind.Technical, "t", DateTimeOffset.UtcNow)])));
        parts.Sum(p => p.Count).Should().Be(3);
        // «Ikke verifisert» says how it relates to the headline: 5 = 0 with a test in the source + 2 with only a case + 3 unverified.
        Value(cut, "no-known-test").Should().Be("3");
        cut.Find("[data-testid=ttd-unverified-detail]").TextContent.Should().Contain("av 5: 0 har test i kilden, 2 har bare testtilfelle");
    }

    [Fact]
    public void Planned_and_the_testplan_panel_hold_only_the_testplans_Technical_Testing_lists()
    {
        Host();
        var cut = Board();
        Value(cut, "prepared").Should().Be("2", "the cases of the Teknisk and the Manuell og teknisk testplans — not the one in Manual Testing's testplan");
        var cards = cut.FindAll("[data-testid=ttd-plans] [data-testid=mto-plan-card]");
        cards.Select(c => c.GetAttribute("data-plan")).Should().BeEquivalentTo([TechnicalPlan.ToString(), BothPlan.ToString()]);
        cut.FindAll("[data-testid=ttd-plans] a.mto-plan-name").Should().OnlyContain(a => a.GetAttribute("href")!.StartsWith(TechnicalTestingPresentation.PlanRoute + "?draft="),
            "a card opens the testplan in Technical Testing, never in Manual Testing");
        cut.Find("[data-testid=ttd-plans] [data-testid=mto-plans-all]").GetAttribute("href").Should().Be(TechnicalTestingPresentation.PlansRoute);
    }

    [Fact]
    public void The_testplan_panel_and_the_tool_results_follow_the_shared_setup()
    {
        Host(new ManualTestingDashboardSettings { Visible = new() { ["tt.testPlans"] = false, ["tt.toolResults"] = false } });
        var cut = Board();
        cut.FindAll("[data-testid=ttd-plans]").Should().BeEmpty();
        cut.FindAll("[data-testid=ttd-tool-results]").Should().BeEmpty();
        ManualTestingDashboard.TechnicalWidgets.Select(w => w.Id).Should().Contain(["tt.testPlans", "tt.toolResults"], "switched in the same System Settings card as the other «tt.» parts");
    }

    /// <summary>2026-12-12: «Brukerhistorier» is on Technical Testing's board by default with the technical part only: the cases of the Teknisk and
    /// Felles testplans (never Manual Testing's testplan). This overview stores no specification, so their cases have no spec story and are the
    /// closing «Uten brukerhistorie» row, named by testplan.</summary>
    [Fact]
    public void Brukerhistorier_is_on_Technical_Testings_board_by_default_with_the_technical_part_only()
    {
        Host();
        var cut = Board();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ttd-stories] [data-testid=sto]"));
        cut.Find("[data-testid=sto]").GetAttribute("data-board").Should().Be("technical");
        var rows = cut.FindAll("[data-testid=sto-row]");
        rows.Should().ContainSingle();
        rows[0].GetAttribute("data-without-story").Should().Be("true");
        rows[0].QuerySelector("[data-testid=sto-plans]")!.TextContent.Should().Be("Felles testplan · Teknisk testplan");
        // 2026-12-13: the same shared section as Manual Testing — results bar per row (kit StatusBar), summary bar, status chips, search.
        rows[0].QuerySelector("[data-testid=sto-bar] .ui-statusbar-track")!.GetAttribute("aria-label").Should().StartWith("Bestått ").And.Contain("Ikke kjørt");
        // 2026-12-13: the summary is a plain heading first; its bar is drawn once a case has a result (bestått, feilet or blokkert).
        cut.Find("[data-testid=sto-summary] .ui-statusbar-heading").TextContent.Should().StartWith("Til sammen for 1 brukerhistorie: ");
        var results = rows[0].QuerySelector("[data-testid=sto-results]")!;
        var tested = new[] { "data-passed", "data-failed", "data-blocked" }.Sum(a => int.TryParse(results.GetAttribute(a), out var n) ? n : 0) > 0;
        cut.Find("[data-testid=sto-summary]").GetAttribute("data-tested").Should().Be(tested ? "true" : "false");
        if (tested) cut.Find("[data-testid=sto-summary] .ui-statusbar-track").GetAttribute("aria-label").Should().StartWith("Til sammen for 1 brukerhistorie: Bestått");
        else cut.Find("[data-testid=sto-summary] .ui-statusbar-heading").TextContent.Should().EndWith("— ingen scenarioer testet ennå.");
        cut.FindAll("[data-testid=sto-filter]").Select(c => c.GetAttribute("data-filter")).Should().Equal("All", "NeedsTest", "Failed", "FollowUp");
        cut.FindAll("[data-testid=sto-search]").Should().ContainSingle();
    }

    [Fact]
    public void Brukerhistorier_follows_its_switch_on_Technical_Testings_board()
    {
        Host(new ManualTestingDashboardSettings { Visible = new() { [ManualTestingDashboard.TechnicalStoriesSection] = false } });
        var cut = Board();
        cut.FindAll("[data-testid=ttd-stories]").Should().BeEmpty();
    }

    [Fact]
    public void Flere_tall_is_not_rendered_when_nothing_would_be_under_it()
    {
        // No discovery and only «Funnet i kilden» switched on: that group is not counted, so there is no «Flere tall» at all.
        Host(new ManualTestingDashboardSettings { Visible = new() { ["tt.more.prepared"] = false, ["tt.more.execution"] = false } }, discovered: false);
        var cut = Render<TechnicalDashboard>(p => p.Add(x => x.ProjectKey, "p"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ttd-no-discovery]"));
        cut.FindAll("[data-testid=ttd-more]").Should().BeEmpty();
    }
}
