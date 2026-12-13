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
        // 2026-12-13: the kit's Tabs with short labels; the keys in the address are unchanged and each tab says more in its tooltip.
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mt-settings-tabs] [role=tab]").Select(t => t.GetAttribute("data-key")).Should().Equal("overview", "technical-overview", "plans", "sharing", "classification"));
        cut.Find("[data-testid=mt-settings-tab-classification]").TextContent.Should().Be("Classification rules");
        cut.Find("[data-testid=mt-settings-tab-classification]").GetAttribute("aria-selected").Should().Be("true");
        cut.WaitForAssertion(() => cut.Find("[data-testid=scc]"));
    }

    /// <summary>2026-12-13 («See the long tab names. Too much text.»): short tab labels, each with a tooltip saying what it holds.</summary>
    [Fact]
    public void Test_Planning_tabs_have_short_labels_with_tooltips()
    {
        var cut = RenderFeatureVisibility();
        Services.GetRequiredService<NavigationManager>().NavigateTo("admin/system-settings?section=manual-testing");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mt-settings-tabs] [role=tab]").Should().HaveCount(5));
        var tabs = cut.FindAll("[data-testid=mt-settings-tabs] [role=tab]");
        tabs.Select(t => t.TextContent).Should().Equal("Manual dashboard", "Technical dashboard", "Grouping & templates", "Shared plans", "Classification rules");
        tabs.Should().OnlyContain(t => t.TextContent.Length <= 20, "short labels");
        tabs.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.GetAttribute("title")), "the details are in each tab's tooltip");
        cut.Find("[data-testid=mt-settings-tab-overview]").GetAttribute("title").Should().Contain("Testoversikt");
        cut.Find("[data-testid=mt-settings-tab-overview]").GetAttribute("aria-selected").Should().Be("true", "the first tab by default");
    }

    /// <summary>2026-12-13: «section=test-planning» (the menu's name) and short tab names in the address open the right tab.</summary>
    [Fact]
    public void The_test_planning_address_and_short_tab_names_open_the_right_tab()
    {
        var cut = RenderFeatureVisibility();
        Services.GetRequiredService<NavigationManager>().NavigateTo("admin/system-settings?section=test-planning&tab=shared");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-settings-tab-sharing]").GetAttribute("aria-selected").Should().Be("true"));
    }
}
