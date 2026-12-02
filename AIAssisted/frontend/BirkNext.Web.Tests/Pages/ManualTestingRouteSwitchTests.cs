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
/// 2026-12-02 (user report «Testoversikt sometimes becomes non-clickable after a figure link and the next stage»; reproduced by isolated browser
/// journey B25: the address was /manual-testing while the page still showed Testplaner). Testoversikt and Testplaner are ONE component reused by
/// the router; a route change without a changed query value set no parameter, so nothing re-rendered. The component is rendered directly here
/// (no router, no other render source): only its own reaction to the location change can redraw it.
/// </summary>
public sealed class ManualTestingRouteSwitchTests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();

    private IRenderedComponent<ManualTesting> Open(string url)
    {
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true }, (string?)null));
        _api.Setup(x => x.OverviewAsync("library", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ManualTestingOverview { ProjectKey = "library" }, (string?)null));
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var cut = Render<ManualTesting>();
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        return cut;
    }

    private static string Title(IRenderedComponent<ManualTesting> cut) => cut.Find("[data-testid=twh-title]").TextContent.Trim();

    [Fact]
    public void Going_from_Testplaner_to_Testoversikt_and_back_redraws_the_page_for_the_new_address()
    {
        var cut = Open("manual-testing/plans");
        Title(cut).Should().Be("Testplaner");
        var nav = Services.GetRequiredService<NavigationManager>();

        nav.NavigateTo("manual-testing");
        cut.WaitForAssertion(() => Title(cut).Should().Be("Testoversikt", "the address is Testoversikt; before the fix the page stayed Testplaner"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mt-plan-actions]").Should().BeEmpty("no Testplaner content under the Testoversikt address"));
        _api.Verify(x => x.OverviewAsync("library", It.IsAny<CancellationToken>()), Times.AtLeastOnce(), "Testoversikt reads its figures when it is shown");

        nav.NavigateTo("manual-testing/plans");
        cut.WaitForAssertion(() => Title(cut).Should().Be("Testplaner"));
        cut.FindAll("[data-testid=mto-kpis]").Should().BeEmpty("no Testoversikt figures under the Testplaner address");
    }

    /// <summary>2026-12-02: Testoversikt opens «Velg modul og spesifikasjon» expanded (the shared picker, configured on this page).</summary>
    [Fact]
    public void Testoversikt_opens_the_module_and_specification_choice_expanded()
    {
        var cut = Open("manual-testing");
        cut.FindComponent<BirkNext.Web.Components.SpecificationScopePicker>().Instance.ExpandedByDefault.Should().BeTrue();
    }

    [Fact]
    public void A_query_change_on_the_same_route_is_not_treated_as_a_route_change()
    {
        var cut = Open("manual-testing");
        Title(cut).Should().Be("Testoversikt");
        var reads = _api.Invocations.Count(i => i.Method.Name == nameof(ITestPlanSuggestionsApiService.OverviewAsync));
        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing#figures");
        Title(cut).Should().Be("Testoversikt");
        _api.Invocations.Count(i => i.Method.Name == nameof(ITestPlanSuggestionsApiService.OverviewAsync)).Should().Be(reads, "the same route: the figures are not read again");
    }
}
