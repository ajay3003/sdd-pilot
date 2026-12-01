using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using P = BirkNext.Web.Services.TestPlanSuggestionsPresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Finn og analyser (2026-12-01): a page check (the UI analyzer found only that a page opens) is Frontend &amp; UI work of Technical Testing. It
/// never enters Manual Testing's default lists, its handoff opens exactly the page checks in Technical Testing (before: Critical E2E Regression,
/// which does not read them, so the link showed an empty page), and the area cards show what discovery found with links to exactly those scenarios.
/// </summary>
public sealed class TechnicalDiscoveryOwnershipTests : BunitContext
{
    private static DiscoveredScenario PageCheck(string id) => new()
    {
        CandidateId = id, ProjectKey = "library", CapabilityId = "ui-source", SourceCategory = "ui-source", Area = "Rapporter", Title = $"Rapportside {id} åpnes",
        Purpose = "Siden åpnes", Type = ScenarioCandidateType.UiSmoke, Confidence = CandidateConfidence.ExplicitSpecification, ExpectedBehaviour = "Siden vises",
        CanonicalKey = "page-" + id, Evidence = [new("ui", "Pages/Report.razor", "@page \"/report\"")], SourceIdentity = "tss-" + id,
    };

    [Fact]
    public void A_page_check_is_Technical_Testing_work_and_stays_out_of_Manual_Testing()
    {
        var c = PageCheck("p1");
        var o = ScenarioOwnership.Of(c);

        o.Technical.Should().BeTrue();
        o.ManualRelevant.Should().BeFalse("a page check is not manual work");
        o.Specialist.Should().Be(SpecialistArea.FrontendQualityReview, "page checks are Frontend & UI, not Critical E2E Regression");
        P.InView(c, o, P.CandidateView.Manual).Should().BeFalse("Manual Testing's default list never shows it");
        P.InView(c, o, P.CandidateView.Technical).Should().BeTrue();
    }

    [Fact]
    public void The_page_check_handoff_opens_exactly_the_page_checks_in_Technical_Testing()
    {
        var c = PageCheck("p1");
        var handoff = P.HandoffOf(c, ScenarioOwnership.Of(c));

        handoff!.Href.Should().Be("technical-testing/assess?work=pages");
        handoff.Label.Should().Be("Åpne i Teknisk testing");
    }

    [Fact]
    public void The_dashboard_counts_page_checks_under_their_own_figure_and_not_as_E2E()
    {
        var board = TechnicalTestingDashboard.Build([PageCheck("p1"), PageCheck("p2")], []);

        board.Find(TechnicalTestingDashboard.Pages)!.Value.Should().Be(2);
        board.Find(TechnicalTestingDashboard.E2EConfirmed)?.Value.Should().Be(0, "a page that opens is not an end-to-end flow");
    }

    private static AreaFacts Area(TechnicalArea a) => new(a, null, [], [], []);

    [Fact]
    public void The_Frontend_card_shows_the_discovered_page_checks_with_a_link_to_exactly_them()
    {
        var cut = Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Frontend)).Add(x => x.Stage, "assess")
            .Add(x => x.Discovered, new Dictionary<string, int> { ["pages"] = 10, ["api"] = 388 }));

        var item = cut.Find("[data-testid=tt-found-item]");
        item.GetAttribute("data-work").Should().Be("pages");
        item.TextContent.Should().Contain("10 sidesjekker");
        item.QuerySelector("a")!.GetAttribute("href").Should().Be("technical-testing/assess?work=pages");
        cut.FindAll("[data-testid=tt-found-item]").Should().ContainSingle("REST operations belong to the API card");
    }

    [Fact]
    public void The_API_card_shows_contract_operations_and_authorization_checks_and_zero_figures_are_left_out()
    {
        var cut = Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Api)).Add(x => x.Stage, "assess")
            .Add(x => x.Discovered, new Dictionary<string, int> { ["api"] = 388, ["graphql"] = 0, ["auth"] = 51 }));

        cut.FindAll("[data-testid=tt-found-item]").Select(i => i.GetAttribute("data-work")).Should().Equal("api", "auth");
    }

    [Fact]
    public void Without_discovery_or_outside_Finn_og_analyser_no_found_section_is_shown()
    {
        Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Performance)).Add(x => x.Stage, "assess")
            .Add(x => x.Discovered, new Dictionary<string, int> { ["pages"] = 10 })).FindAll("[data-testid=tt-found]").Should().BeEmpty();
        Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Frontend)).Add(x => x.Stage, "verify")
            .Add(x => x.Discovered, new Dictionary<string, int> { ["pages"] = 10 })).FindAll("[data-testid=tt-found]").Should().BeEmpty();
    }
}
