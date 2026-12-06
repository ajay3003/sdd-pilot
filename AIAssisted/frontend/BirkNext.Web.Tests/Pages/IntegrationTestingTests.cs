using BirkNext.Integrations;
using BirkNext.IntegrationTopology;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-06: Technical Testing → Integration Testing was retired (user: «Go with B»). Its old address lands on the Technical Testing overview
/// without a Back loop; integration handoffs open the owning module directly with its exact identity (declared journey id); topology wording
/// never reads as a pass. The journey editor builds the chain from discovered systems and connections (and still by typing), with reordering.
/// </summary>
public sealed class IntegrationTestingTests : BunitContext
{
    private readonly DeclaredJourneyApiFake _journeys = new();

    private static TopologyComponent C(string id, string name) => new() { Id = id, Name = name, Kind = TopologyComponentKind.Application };
    private static TopologyConnection Conn(string from, string to, TopologyRelationshipState state, string? catalogId = null) => new()
    {
        Id = $"{from}->{to}", ProducerComponentId = from, ConsumerComponentId = to, Relationship = state, Type = TopologyInterfaceType.Messaging,
        Provenance = catalogId is null ? [new(TopologySource.SourceAnalysis, "src", "source")] : [new(TopologySource.IntegrationCatalog, catalogId, "catalog")],
    };
    private static IntegrationTopologyView Topology() => new()
    {
        EnvironmentId = "qa", Components = [C("a", "Orders.Api"), C("b", "order-events"), C("c", "Orders.Notifier")],
        Connections = [Conn("a", "b", TopologyRelationshipState.Resolved, "qa:sb:orders"), Conn("b", "c", TopologyRelationshipState.Candidate)],
    };

    // ---- retirement --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_old_address_lands_on_the_Technical_Testing_overview_without_a_back_loop()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("technical-testing/integrations?stage=prepare&journey=project.library%3Aorder-flow");
        Render<TechnicalTestingIntegrationsRedirect>();
        nav.Uri.Should().Be(nav.BaseUri + "technical-testing");
    }

    [Fact]
    public void Nothing_links_to_the_retired_page()
    {
        foreach (var area in TechnicalTestingPresentation.Areas)
            foreach (var stage in new[] { "assess", "configure", "verify" })
                TechnicalTestingPresentation.Links(area, stage).Should().NotContain(l => l.Href.StartsWith("technical-testing/integrations", StringComparison.Ordinal));
        TechnicalTestingPresentation.AreaTool(TechnicalArea.Integration).Href.Should().Be("integration-quality-review?view=review");
        TechnicalTestingPresentation.Tools.Single(t => t.Key == "integrations").Href.Should().Be("integration-quality-review");
    }

    // ---- links and wording -------------------------------------------------------------------------------------------------------

    [Fact]
    public void Handoffs_use_exact_identities_only()
    {
        IntegrationLinks.SuitesForJourneyHref("project.library:order-flow").Should().Be("integration-suites?journey=project.library%3Aorder-flow");
        IntegrationLinks.DeclaredJourneyHref("project.library:order-flow").Should().Be("integration-journeys/declare?journey=order-flow");
        IntegrationLinks.DeclaredJourneyHref("skolenaervaer:rapportmottak").Should().BeNull("a registered test-pack journey has no declaration editor");
        IntegrationLinks.ComponentName(Topology(), "c").Should().Be("Orders.Notifier");
        IntegrationLinks.ComponentName(null, "c").Should().Be("c");
    }

    [Fact]
    public void Evidence_labels_never_read_as_a_pass()
    {
        IntegrationLinks.RelationshipLabel(TopologyRelationshipState.Candidate).Should().Be("Candidate – needs review");
        IntegrationLinks.RelationshipLabel(TopologyRelationshipState.Observed).Should().Be("Seen at runtime");
        IntegrationLinks.RelationshipLabel(TopologyRelationshipState.ExpectedUnresolved).Should().Be("Expected, not confirmed");
    }

    // ---- journey editor: systems and steps ---------------------------------------------------------------------------------------

    [Fact]
    public void The_journey_editor_builds_the_chain_from_discovered_systems_and_connections_and_reorders_it()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IDeclaredIntegrationJourneyApiService>(_journeys);
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new FrontendAnalysisContext { ActiveProfile = new FrontendAnalysisProfile { Id = "qa", Name = "QA" } });
        Services.AddSingleton(context.Object);
        var topology = new Mock<IIntegrationTopologyApiService>();
        topology.Setup(t => t.GetAsync("qa", It.IsAny<IReadOnlyList<TopologyObservation>>(), It.IsAny<CancellationToken>())).ReturnsAsync((Topology(), (string?)null));
        Services.AddSingleton(topology.Object);
        var page = Render<DeclaredIntegrationJourneys>();
        page.WaitForAssertion(() => page.Find("[data-testid=ijd-page]").GetAttribute("aria-busy").Should().Be("false"));

        page.Find("[data-testid=ijd-steps-none]");
        page.Find("[data-testid=ijd-add-system][data-name=\"Orders.Notifier\"]").Click();
        page.FindAll("[data-testid=ijd-connection]").Select(c => c.GetAttribute("data-state")).Should().Equal("Resolved", "Candidate");
        page.FindAll("[data-testid=ijd-add-connection]")[0].Click();                          // Orders.Api → order-events
        Steps().Should().Equal("Orders.Notifier", "Orders.Api", "order-events");
        page.FindAll("[data-testid=ijd-step-down]")[0].Click();
        page.FindAll("[data-testid=ijd-step-down]")[1].Click();
        Steps().Should().Equal("Orders.Api", "order-events", "Orders.Notifier");
        page.FindAll("[data-testid=ijd-step-up]")[0].HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=ijd-system-search]").Input("notif");
        page.FindAll("[data-testid=ijd-add-system]").Select(b => b.GetAttribute("data-name")).Should().Equal("Orders.Notifier");

        page.Find("[data-testid=ijd-name]").Input("Order flow");
        page.Find("[data-testid=ijd-declared-by]").Input("Kari");
        page.Find("[data-testid=ijd-save]").Click();
        _journeys.Sent.Should().ContainSingle().Which.Components.Should().Equal("Orders.Api", "order-events", "Orders.Notifier");

        List<string> Steps() => [.. page.FindAll("[data-testid=ijd-step] > span").Select(s => s.TextContent[(s.TextContent.IndexOf(". ") + 2)..])];
    }

    [Fact]
    public void Without_discovered_systems_the_journey_can_still_be_typed()
    {
        Services.AddSingleton<IDeclaredIntegrationJourneyApiService>(_journeys);
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        var page = Render<DeclaredIntegrationJourneys>();
        page.WaitForAssertion(() => page.Find("[data-testid=ijd-page]").GetAttribute("aria-busy").Should().Be("false"));
        page.Find("[data-testid=ijd-no-topology]");
        page.Find("[data-testid=ijd-components]").Input("A\nB");
        page.FindAll("[data-testid=ijd-step]").Should().HaveCount(2);
    }
}
