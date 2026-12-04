using BirkNext.Web.Pages.Admin;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// System Settings → Feature Visibility (redesign 2026-12-04): one summary line, the sidebar sections side by side with «N of M shown» and
/// «All on / All off», one line per entry with its rule in the tooltip, search and Shown/Hidden — and none of the former noise (metric tiles,
/// retired keys, «pages reached from other pages», Details panels). Maintenance has its own card: off by default, a warning and the word
/// MAINTENANCE to switch it on, a banner with «Switch off now» while it is on, and its menu item only while it is on. Expected values come from the
/// inventory of the shipped configuration (FeatureVisibilityFixture), never from the page.
/// </summary>
public partial class SystemSettingsEnvironmentDiagnosticsTests
{
    private static string Entries(IEnumerable<(string Key, string Label, bool Value)> features, bool locked = false) =>
        string.Join(",", features.Select(f => $$"""{ "key": "{{f.Key}}", "label": "{{f.Label}}", "value": {{(f.Value ? "true" : "false")}}, "locked": {{(locked ? "true" : "false")}} }"""));

    private static FeatureInventory Shipped(Dictionary<string, bool>? overrides = null) => FeatureVisibilityInventory.Build(FeatureVisibilityFixture.Settings(overrides));

    private IRenderedComponent<SystemSettings> RenderFeatureVisibility(Dictionary<string, bool>? overrides = null, bool maintenanceOn = false)
    {
        var settings = FeatureVisibilityFixture.Settings(overrides);
        _handler.EditableJson = $$"""
            {
              "featureVisibility": { "platform": [{{Entries(FeatureVisibilityFixture.Platform.Select(p => (p.Key, p.Label, true)), locked: true)}}],
                                     "core": [{{Entries(settings.Core.Select(e => (e.Key, e.Label, e.Value)))}}],
                                     "advanced": [{{Entries(settings.Advanced.Select(e => (e.Key, e.Label, e.Key == "Maintenance" ? maintenanceOn : e.Value)))}}] },
              "logging": { "minimumLevel": "Information", "seqUrl": "" },
              "admin": { "showDiagnostics": true }
            }
            """;
        if (!maintenanceOn) _handler.SettingsJson = SystemSettingsJson.Replace("\"maintenance\": true", "\"maintenance\": false");
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, "Feature Visibility").Should().NotBeNull());
        cut.FindAll(".ss-nav-item").First(b => b.TextContent.Contains("Feature Visibility")).Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=fv-panel]").Should().ContainSingle());
        return cut;
    }

    private static AngleSharp.Dom.IElement EntryRow(IRenderedComponent<SystemSettings> cut, string route) =>
        cut.FindAll("[data-testid=fv-entry]").Single(r => r.GetAttribute("data-route") == route);

    [Fact]
    public void FeatureVisibility_is_one_summary_line_and_the_sidebar_sections_side_by_side_without_the_former_noise()
    {
        var inv = Shipped();
        var cut = RenderFeatureVisibility();

        cut.Find(".fvp-title").TextContent.Should().Be("Feature Visibility");
        cut.Find("[data-testid=fv-summary]").TextContent.Should().StartWith($"{inv.ShownEntries} of {inv.Entries.Count} sidebar entries shown · {inv.HiddenEntries} hidden.");
        var groups = cut.FindAll("[data-testid=fv-groups] > .fvp-group");
        groups.Count.Should().Be(inv.Entries.Select(e => e.SectionId).Distinct().Count() + 1, "one card per sidebar section, plus «Other switches»");
        var review = cut.Find("[data-testid=fv-group-document-review]");
        var reviewEntries = inv.Entries.Where(e => e.SectionId == "document-review").ToList();
        review.QuerySelector("[data-testid=fv-group-count]")!.TextContent.Should().Be($"{reviewEntries.Count(e => e.Shown)} of {reviewEntries.Count} shown");
        review.QuerySelectorAll("[data-testid=fv-entry] .fvp-name").Select(n => n.TextContent).Should().Equal(reviewEntries.Select(e => e.Label));

        cut.FindAll("[data-testid^=fv-metric-]").Should().BeEmpty("no metric tiles");
        cut.FindAll("[data-testid=fv-retired], [data-testid=fv-page], [data-testid=fv-detail-toggle]").Should().BeEmpty("no retired list, no other pages, no Details panels");
        cut.FindAll("[data-testid=fv-group-switches] [data-testid=fv-switch]").Select(s => s.GetAttribute("data-key")).Should().Equal("LegacyTraceabilityNavigationEnabled");
        cut.FindAll("[data-testid=fv-issues]").Should().BeEmpty("the shipped navigation is consistent; Maintenance is a settings switch, never «gates nothing»");
    }

    [Fact]
    public void FeatureVisibility_says_why_an_entry_is_hidden_and_keeps_the_rule_address_and_key_in_the_tooltip()
    {
        var cut = RenderFeatureVisibility();

        var impact = EntryRow(cut, "impact-analysis");
        impact.GetAttribute("data-state").Should().Be("hidden");
        impact.QuerySelector("[data-testid=fv-reason]")!.TextContent.Should().Be("Off: Impact Analysis");
        impact.GetAttribute("title").Should().Contain("Shown when Impact Analysis is on").And.Contain("Address: /impact-analysis")
            .And.Contain("FeatureVisibility:ImpactAnalysis = off").And.Contain("Use instead: Relationship Review");
        EntryRow(cut, "schema-studio").TextContent.Should().Contain("Always");
        EntryRow(cut, "azure-environment").TextContent.Should().Contain("Unavailable");
    }

    [Fact]
    public void FeatureVisibility_search_and_Shown_Hidden_use_the_actual_state()
    {
        var inv = Shipped();
        var cut = RenderFeatureVisibility();

        cut.FindAll("[data-testid^=fv-filter-]").Select(b => b.GetAttribute("data-testid")).Should().Equal("fv-filter-all", "fv-filter-shown", "fv-filter-hidden");
        cut.Find("[data-testid=fv-search]").Input("drift");
        cut.FindAll("[data-testid=fv-entry]").Select(r => r.GetAttribute("data-route")).Should().Equal("documentation-drift");
        cut.Find("[data-testid=fv-search]").Input("zzz-nothing");
        cut.Find("[data-testid=fv-empty]").TextContent.Should().Contain("zzz-nothing");

        cut.Find("[data-testid=fv-search]").Input("");
        cut.Find("[data-testid=fv-filter-hidden]").Click();
        cut.FindAll("[data-testid=fv-entry]").Should().HaveCount(inv.HiddenEntries).And.OnlyContain(r => r.GetAttribute("data-state") == "hidden");
        cut.Find("[data-testid=fv-filter-shown]").Click();
        cut.FindAll("[data-testid=fv-entry]").Should().HaveCount(inv.ShownEntries);
    }

    [Fact]
    public void FeatureVisibility_editing_is_unavailable_with_the_backends_reason_when_this_session_may_not_change_configuration()
    {
        _handler.ConfigurationAccessJson = """{ "allowed": false, "reason": "Changing configuration is not permitted for this session. Local system configuration is not enabled for this backend." }""";
        var cut = RenderFeatureVisibility();

        var edit = cut.Find("[data-testid=ss-edit]");
        edit.HasAttribute("disabled").Should().BeTrue();
        edit.GetAttribute("title").Should().Contain("not permitted");
        cut.Find("[data-testid=fv-edit-denied]").TextContent.Should().Contain("Local system configuration is not enabled");
    }

    [Fact]
    public void FeatureVisibility_toggling_and_All_off_preview_the_sidebar_and_save_the_stable_keys_only()
    {
        var cut = RenderFeatureVisibility();
        FindButton(cut, "Edit Settings")!.Click();

        cut.FindAll("[data-testid=fv-toggle-QaArtifactLibrary]").Should().BeEmpty("a retired switch is never offered");
        cut.Find("[data-testid=fv-toggle-SpecDrift]").Change(false);
        EntryRow(cut, "documentation-drift").GetAttribute("data-state").Should().Be("hidden");

        cut.Find("[data-testid=fv-group-document-review] [data-testid=fv-group-all-off]").Click();
        cut.FindAll("[data-testid=fv-group-document-review] [data-testid=fv-entry]").Should().OnlyContain(r => r.GetAttribute("data-state") == "hidden",
            "every Document Review entry has a switch of its own");
        cut.Find("[data-testid=fv-group-document-review] [data-testid=fv-group-all-off]").HasAttribute("disabled").Should().BeTrue();
        FindButton(cut, "Save Settings")!.Click();

        cut.WaitForAssertion(() => _handler.LastSaveBody.Should().NotBeNull());
        _handler.LastSaveBody.Should().Contain("\"SpecDrift\":false").And.Contain("\"QualityReview\":false").And.NotContain("DocumentationDrift")
            .And.NotContain("maintenanceConfirmation\":\"");
    }

    [Fact]
    public void Maintenance_is_off_hidden_from_the_menu_and_its_address_explains_how_to_switch_it_on()
    {
        var cut = RenderFeatureVisibility();
        var card = cut.Find("[data-testid=fv-maintenance]");
        card.GetAttribute("data-state").Should().Be("off");
        card.QuerySelector("[data-testid=fv-maintenance-state]")!.TextContent.Trim().Should().Be("○ Off");
        cut.FindAll(".ss-nav-item").Should().NotContain(b => b.TextContent.Trim() == "Maintenance", "the menu item shows only while Maintenance is on");
        cut.FindAll("[data-testid=maintenance-banner]").Should().BeEmpty();

        Services.GetRequiredService<NavigationManager>().NavigateTo("admin/system-settings?section=maintenance");
        cut.WaitForAssertion(() => cut.Find("[data-testid=maintenance-off]").TextContent.Should().Contain("Maintenance is off").And.Contain("type MAINTENANCE"));
        cut.FindAll("[data-testid=reset-open]").Should().BeEmpty("no reset is offered while Maintenance is off");
    }

    [Fact]
    public void Switching_Maintenance_on_warns_about_the_consequences_and_needs_the_word_MAINTENANCE()
    {
        var cut = RenderFeatureVisibility();
        FindButton(cut, "Edit Settings")!.Click();
        cut.FindAll("[data-testid=fv-maintenance-warning]").Should().BeEmpty("no warning before it is switched on");

        cut.Find("[data-testid=fv-toggle-Maintenance]").Change(true);
        cut.Find("[data-testid=fv-maintenance-warning]").TextContent.Should().Contain("Reset everything").And.Contain("permanently deletes")
            .And.Contain("only if ticked").And.Contain("switches itself off");
        FindButton(cut, "Save Settings")!.Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Type MAINTENANCE in the Maintenance card"));
        _handler.LastSaveBody.Should().BeNull("nothing is saved without the word");

        cut.Find("[data-testid=fv-maintenance-word]").Input("MAINTENANCE");
        FindButton(cut, "Save Settings")!.Click();
        cut.WaitForAssertion(() => _handler.LastSaveBody.Should().Contain("\"Maintenance\":true").And.Contain("\"maintenanceConfirmation\":\"MAINTENANCE\""));
    }

    [Fact]
    public void While_Maintenance_is_on_every_section_shows_a_banner_and_Switch_off_now_switches_it_off()
    {
        var cut = RenderFeatureVisibility(maintenanceOn: true);

        cut.Find("[data-testid=maintenance-banner]").TextContent.Should().Contain("Maintenance is on");
        cut.FindAll(".ss-nav-item").Should().Contain(b => b.TextContent.Trim() == "Maintenance");
        cut.Find("[data-testid=maintenance-switch-off]").Click();

        cut.WaitForAssertion(() => _handler.LastSaveBody.Should().Contain("\"Maintenance\":false").And.NotContain("\"maintenanceConfirmation\":\"MAINTENANCE\""));
    }
}
