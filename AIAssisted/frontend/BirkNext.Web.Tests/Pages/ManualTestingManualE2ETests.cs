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
