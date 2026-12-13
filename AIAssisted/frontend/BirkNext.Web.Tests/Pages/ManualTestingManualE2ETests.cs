using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// DEF-V4-01 (V4, 2026-11-28): Testoversikt «Manuell E2E» was computed from the specification-first discovery window — and, because Testoversikt
/// reads the light workspace (no discovery), was not shown at all on an ordinary visit. It now reads the COMPLETE manual E2E population from the
/// server (<c>focus=manual-e2e</c>) together with the overview, and never shows figures of a cut population.
/// </summary>
public sealed class ManualTestingManualE2ETests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();

    private static DiscoveredScenario Flow(string id) => new()
    {
        CandidateId = id, ProjectKey = "library", CapabilityId = ScenarioOwnership.SystemGuide, Type = ScenarioCandidateType.BusinessE2E,
        Title = $"Flow {id}", SourceIdentity = "tss-" + id, CanonicalKey = $"guide:{id}",
        Steps = [new DiscoveredStep($"Start {id}", null)], ExpectedBehaviour = $"Outcome {id}",
        Evidence = [new CandidateEvidenceRef("source", $"Library/specs/001-loans/spec.md#{id}")],
    };

    private void Setup(ScenarioDiscoveryResult? manualE2E)
    {
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true }, (string?)null));
        _api.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ManualTestingOverview { ProjectKey = "library" }, (string?)null));
        _api.Setup(x => x.ManualE2EDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync((manualE2E, (string?)null));
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<ManualTesting> Open()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing");
        var cut = Render<ManualTesting>();
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        return cut;
    }

    [Fact]
    public void Fixture_premise_a_guide_flow_is_manual_end_to_end_work()
    {
        var w = TestWorkClassifier.Classify(Flow("a"));
        (w.ManualDefault, w.E2E.IsE2E).Should().Be((true, true));
    }

    [Fact]
    public void Manual_E2E_is_shown_on_an_ordinary_visit_from_the_complete_population_without_loading_the_discovery_window()
    {
        Setup(new ScenarioDiscoveryResult
        {
            DiscoveryId = "d", ProjectKey = "library", Candidates = [Flow("a"), Flow("b"), Flow("c")],
            Population = new(TestPlanningRules.ManualE2EPopulationRule, 2500, 3, 2497, 0),
        });
        var cut = Open();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mto-e2e-figure]").Should().NotBeEmpty());
        var shown = cut.FindAll("[data-testid=mto-e2e-figure]").Where(f => f.GetAttribute("data-key") is TechnicalTestingDashboard.ManualE2EConfirmed or TechnicalTestingDashboard.ManualE2ECandidate)
            .Sum(f => int.Parse(f.GetAttribute("data-value")!));
        shown.Should().Be(3, "every flow of the complete population, whatever its place in the stored discovery");
        _api.Verify(x => x.LastDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never(),
            "Testoversikt still never loads the 9 MB discovery window for its figures");
    }

    [Fact]
    public void In_a_module_scope_an_E2E_scenario_whose_case_is_attributed_outside_the_module_is_not_counted_as_without_a_case()
    {
        // 2026-12-02 (M2LB browser journey): an E2E case is attributed to the flow's own source, often outside every module. Testoversikt now hands
        // ALL manual cases to the figures (the flows are scoped by their sources; cases match by identity). Expected values from the fixture: flow a
        // has a case («Uten modultilknytning»), flow b has none.
        var scope = new ManualTestingOverviewPresentation.Scope(ManualTestingOverviewPresentation.Level.Module, "Library", null);
        var allCases = new[] { new OverviewCase { PlanId = Guid.NewGuid(), CaseId = "e2e-a", Title = "Flow a", Module = "Uten modultilknytning", ScenarioIdentity = "tss-a" } };
        var figures = TechnicalTestingDashboard.ManualE2E([Flow("a"), Flow("b")], allCases, null, scope, ["Library/specs/001-loans/spec.md"]).ToDictionary(f => f.Key);

        (figures[TechnicalTestingDashboard.ManualE2EConfirmed].Value + figures[TechnicalTestingDashboard.ManualE2ECandidate].Value).Should().Be(2, "both flows run through Library");
        figures[TechnicalTestingDashboard.ManualE2EMissing].Candidates.Select(w => w.Candidate.SourceIdentity).Should().Equal("tss-b");
        figures[TechnicalTestingDashboard.ManualE2ECases].Value.Should().Be(1);
        // The module's own cases alone (what the page passed before) lose the case: the figure would say both lack one.
        TechnicalTestingDashboard.ManualE2E([Flow("a"), Flow("b")], [], null, scope, ["Library/specs/001-loans/spec.md"])
            .Single(f => f.Key == TechnicalTestingDashboard.ManualE2EMissing).Value.Should().Be(2);
    }

    /// <summary>2026-12-04: the E2E card keeps the flow count and «Scenarioer med testtilfelle» visible and the rest (scope, scenario lines, readiness,
    /// the plan action) behind «Se detaljer», collapsed by default, so it no longer makes the whole key-figure row tall.</summary>
    [Fact]
    public void The_E2E_card_keeps_its_details_behind_Se_detaljer_collapsed_by_default()
    {
        var plan = Guid.NewGuid();
        Setup(new ScenarioDiscoveryResult
        {
            DiscoveryId = "d", ProjectKey = "library", Candidates = [Flow("a"), Flow("b"), Flow("c")],
            Population = new(TestPlanningRules.ManualE2EPopulationRule, 3, 3, 0, 0),
        });
        _api.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ManualTestingOverview { ProjectKey = "library", Cases = [new() { PlanId = plan, CaseId = "e2e-a", Title = "Flow a", Module = "Library", ScenarioIdentity = "tss-a" }] }, (string?)null));
        var cut = Open();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-e2e-details]"));
        var details = cut.Find("[data-testid=mto-kpi][data-widget='metric.e2e'] [data-testid=mto-e2e-details]");
        details.HasAttribute("open").Should().BeFalse("collapsed by default");
        cut.Find("[data-testid=mto-e2e-more]").TextContent.Should().Be("Se detaljer");
        details.QuerySelector("[data-testid=mto-e2e-scope]").Should().NotBeNull("the scope and the scenario lines are inside");
        details.QuerySelector("[data-testid=mto-e2e-scenarios]").Should().NotBeNull();
        details.QuerySelector("[data-testid=mto-e2e-prep]").Should().BeNull("«Scenarioer med testtilfelle» stays visible");
        cut.Find("[data-testid=mto-e2e] > .mto-e2e-figure.is-big").Should().NotBeNull("the flow count stays visible");
    }
    /// <summary>
    /// 2026-12-03 (M2LB screenshot: «2kildebekreftede», «1E2E-kandidat», «3E2E-testtilfeller», «0klare», «0påvirket av kildeendring», and «100 %»
    /// beside «0 klare»): every number is separated from its word, preparation and readiness are labelled fractions with their own unit, and the
    /// wording is singular/plural correct. Expected values from the fixture: three flows, a case for each, none ready, one with a changed source.
    /// </summary>
    [Fact]
    public void The_E2E_card_separates_numbers_from_words_and_says_preparation_and_readiness_as_labelled_fractions()
    {
        var plan = Guid.NewGuid();
        OverviewCase Case(string flow, CaseSourceState source = CaseSourceState.Current) =>
            new() { PlanId = plan, CaseId = "e2e-" + flow, Title = "Flow " + flow, Module = "Library", ScenarioIdentity = "tss-" + flow, Ready = false, SourceState = source };
        Setup(new ScenarioDiscoveryResult
        {
            DiscoveryId = "d", ProjectKey = "library", Candidates = [Flow("a"), Flow("b"), Flow("c")],
            Population = new(TestPlanningRules.ManualE2EPopulationRule, 3, 3, 0, 0),
        });
        _api.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ManualTestingOverview { ProjectKey = "library", Cases = [Case("a"), Case("b"), Case("c", CaseSourceState.Changed)] }, (string?)null));
        var cut = Open();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-e2e-readiness]"));
        var card = cut.Find("[data-testid=mto-kpi][data-widget='metric.e2e']");
        var text = System.Text.RegularExpressions.Regex.Replace(card.TextContent, @"\s+", " ");

        System.Text.RegularExpressions.Regex.Matches(text, @"(?<![\p{L}\d])\d+\p{L}").Select(m => m.Value).Should().BeEmpty("a number is never glued to its word");
        text.Should().Contain("3 logiske E2E-flyter").And.Contain("3 manuelle E2E-scenarioer:");
        cut.Find("[data-testid=mto-e2e-prep-value]").TextContent.Should().Be("3 av 3");
        var meter = cut.Find("[data-testid=mto-e2e-prep] [data-testid=mto-meter]");
        meter.GetAttribute("aria-label").Should().Be("3 av 3 scenarioer har testtilfelle (100 %)", "the bar's own metric, named");
        meter.TextContent.Trim().Should().BeEmpty("the labelled fraction stands right above the bar: not said twice");
        (meter.GetAttribute("role"), meter.GetAttribute("aria-valuenow"), meter.GetAttribute("aria-valuemax"), meter.GetAttribute("data-tone")).Should().Be(("progressbar", "3", "3", "None"),
            "the kit ProgressBar: a full share is still not a test result");
        cut.Find("[data-testid=mto-e2e-ready-value]").TextContent.Should().Be("Klare til kjøring: 0 av 3 E2E-testtilfeller");
        text.Should().Contain("3 E2E-testtilfeller opprettet").And.Contain("1 påvirket av kildeendringer").And.NotContain("100 %");
    }

    [Fact]
    public void A_cut_result_never_produces_manual_E2E_figures()
    {
        Setup(new ScenarioDiscoveryResult { DiscoveryId = "d", ProjectKey = "library", Candidates = [Flow("a")], NotKept = 260 });
        var cut = Open();
        cut.FindAll("[data-testid=mto-e2e]").Should().BeEmpty();
    }
}

/// <summary>The population rule ids as the server names them (the frontend does not reference the backend engine).</summary>
internal static class TestPlanningRules
{
    public const string ManualE2EPopulationRule = "manual-e2e-population-v1";
}
