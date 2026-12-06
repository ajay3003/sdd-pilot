using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>System Settings → Test Planning has a fourth tab, «Scenario classification» (2026-12-04), reachable by its address (Testoversikt's
/// «Klassifiseringsregler» tile links to it).</summary>
public partial class SystemSettingsEnvironmentDiagnosticsTests
{
    [Fact]
    public void Manual_Testing_has_the_Scenario_classification_tab_and_its_address_opens_it()
    {
        var cut = RenderFeatureVisibility();
        Services.GetRequiredService<NavigationManager>().NavigateTo("admin/system-settings?section=manual-testing&tab=classification");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mt-settings-tab]").Select(t => t.GetAttribute("data-tab")).Should().Equal("overview", "technical-overview", "plans", "sharing", "classification"));
        cut.Find("[data-testid=mt-settings-tab][data-tab=classification]").TextContent.Should().Be("Manual vs technical rules");
        cut.Find("[data-testid=mt-settings-tab][data-tab=classification]").GetAttribute("aria-selected").Should().Be("true");
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc]"));
    }
}
