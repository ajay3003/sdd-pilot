using BirkNext.Applicability;
using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using P = BirkNext.Web.Services.TestPlanSuggestionsPresentation;
using AreaEvidence = BirkNext.Web.Services.AreaEvidence;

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

        handoff!.Href.Should().Be("technical-testing/discover?work=pages");
        handoff.Label.Should().Be("Åpne i Teknisk testing");
    }

    [Fact]
    public void The_dashboard_counts_page_checks_under_their_own_figure_and_not_as_E2E()
    {
        var board = TechnicalTestingDashboard.Build([PageCheck("p1"), PageCheck("p2")], []);

        board.Find(TechnicalTestingDashboard.Pages)!.Value.Should().Be(2);
        board.Find(TechnicalTestingDashboard.E2EConfirmed)?.Value.Should().Be(0, "a page that opens is not an end-to-end flow");
    }

    private static AreaFacts Area(TechnicalArea a, Dictionary<string, int>? found = null, ApplicabilityStatus? status = null) =>
        new(a, status is { } st ? new ReviewApplicability { Status = st, Reason = "An API target is configured." } : null, [], [], [],
            Found: found is null ? null : [.. TechnicalTestingPresentation.DiscoveredWork(a).Select(w => new FoundWork(w.Key, w.Label, found.GetValueOrDefault(w.Key)))]);

    [Fact]
    public void The_Frontend_card_shows_the_discovered_page_checks_with_a_link_to_exactly_them()
    {
        var cut = Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Frontend, new() { ["pages"] = 10, ["api"] = 388 })).Add(x => x.Stage, "assess"));

        var item = cut.Find("[data-testid=tt-found-item]");
        item.GetAttribute("data-work").Should().Be("pages");
        item.TextContent.Should().Contain("10 sidesjekker");
        item.QuerySelector("a")!.GetAttribute("href").Should().Be("technical-testing/discover?work=pages");
        cut.FindAll("[data-testid=tt-found-item]").Should().ContainSingle("REST operations belong to the API card");
    }

    [Fact]
    public void The_API_card_shows_contract_operations_and_authorization_checks_and_zero_figures_are_left_out()
    {
        var cut = Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Api, new() { ["api"] = 388, ["graphql"] = 0, ["auth"] = 51 })).Add(x => x.Stage, "assess"));

        cut.FindAll("[data-testid=tt-found-item]").Select(i => i.GetAttribute("data-work")).Should().Equal("api", "auth");
    }

    [Fact]
    public void Discovered_scenarios_are_source_evidence_so_the_badge_never_says_no_source_evidence_next_to_them()
    {
        var found = Area(TechnicalArea.Api, new() { ["api"] = 388 }, ApplicabilityStatus.Applicable);
        TechnicalTestingPresentation.Evidence(found).Should().Be(AreaEvidence.Applies);
        TechnicalTestingPresentation.Evidence(Area(TechnicalArea.Api, new() { ["api"] = 0 }, ApplicabilityStatus.Applicable)).Should().Be(AreaEvidence.EnvironmentOnly,
            "nothing found and nothing in Technology Coverage: only the environment");
        TechnicalTestingPresentation.Evidence(Area(TechnicalArea.Integration, new() { ["integration"] = 19 }, ApplicabilityStatus.NotEnoughEvidence)).Should().Be(AreaEvidence.Applies);
        TechnicalTestingPresentation.Evidence(Area(TechnicalArea.Api, new() { ["api"] = 5 }, ApplicabilityStatus.Unsupported)).Should().Be(AreaEvidence.Unsupported);
    }

    [Fact]
    public void Every_stage_links_the_module_that_tests_the_area()
    {
        TechnicalTestingPresentation.Links(TechnicalArea.Frontend, "assess").Should().Contain(("Frontend Quality Review", "frontend-quality-review"));
        TechnicalTestingPresentation.Links(TechnicalArea.Api, "assess").Should().Contain(("API Quality Review", "api-quality-review")).And.Contain(("Contract checks", "api-quality-review?view=contracts"));
        TechnicalTestingPresentation.Links(TechnicalArea.Integration, "assess").Should().Contain(("Integration Quality Review", "integration-quality-review"))
            .And.Contain(("Integration Journeys", "integration-journeys"));
        TechnicalTestingPresentation.Links(TechnicalArea.Performance, "assess").Should().Contain(("Performance Test Review", "performance-test-review"));
    }

    [Fact]
    public void Without_discovery_or_outside_Finn_og_analyser_no_found_section_is_shown()
    {
        Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Performance, [])).Add(x => x.Stage, "assess")).FindAll("[data-testid=tt-found]").Should().BeEmpty();
        Render<TechnicalAreaCard>(p => p.Add(x => x.Area, Area(TechnicalArea.Frontend, new() { ["pages"] = 10 })).Add(x => x.Stage, "verify"))
            .FindAll("[data-testid=tt-found]").Should().BeEmpty();
    }
}
