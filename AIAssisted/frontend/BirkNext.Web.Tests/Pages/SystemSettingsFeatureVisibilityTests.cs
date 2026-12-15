using BirkNext.Web.Pages.Admin;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// System Settings → Feature Visibility (redesign 2026-12-04, round 2): one summary line and a search box, the sidebar sections side by side as
/// titled cards with «N of M on» and «All on / All off», one line per entry with only its switch (no Shown/Hidden/Always words; a locked switch
/// when no switch controls the entry) and its rule in the tooltip — none of the former noise (metric tiles, filters, retired keys, «pages reached
/// from other pages», Details panels). The switches are always there: flipping one starts editing. Maintenance has its own card below the
/// sections: off by default, a warning and the word MAINTENANCE to switch it on, a banner with «Switch off now» while it is on, and its menu item
/// locked («Maintenance 🔒») while it is off. Expected values come from the inventory of the shipped configuration (FeatureVisibilityFixture).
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
        review.QuerySelector("[data-testid=fv-group-count]")!.TextContent.Should().Be($"{reviewEntries.Count(e => e.Shown)} of {reviewEntries.Count} on");
        review.QuerySelectorAll("[data-testid=fv-entry] .fvp-name").Select(n => n.TextContent).Should().Equal(reviewEntries.Select(e => e.Label));

        cut.FindAll("[data-testid^=fv-metric-]").Should().BeEmpty("no metric tiles");
        cut.FindAll("[data-testid=fv-retired], [data-testid=fv-page], [data-testid=fv-detail-toggle]").Should().BeEmpty("no retired list, no other pages, no Details panels");
        cut.FindAll("[data-testid=fv-group-switches] [data-testid=fv-switch]").Select(s => s.GetAttribute("data-key"))
            .Should().Equal(["GitHub", "Logging", "LegacyTraceabilityNavigationEnabled"], "2026-12-13: Logging shows or hides the System Settings section, listed here; 2026-12-15: GitHub (a provider, no page of its own) too");
        cut.FindAll("[data-testid=fv-issues]").Should().BeEmpty("the shipped navigation is consistent; Maintenance is a settings switch, never «gates nothing»");
    }

    [Fact]
    public void FeatureVisibility_rows_show_only_switches_and_a_locked_switch_when_nothing_controls_the_entry()
    {
        var cut = RenderFeatureVisibility();

        cut.FindAll("[data-testid=fv-entry]").Should().OnlyContain(r => r.QuerySelector("input[role=switch]") != null, "every row has a switch");
        cut.FindAll("[data-testid=fv-entry] .fvp-state").Should().BeEmpty("no «● Shown», «○ Hidden» or «● Always» words");

        var impact = EntryRow(cut, "impact-analysis");
        impact.GetAttribute("data-state").Should().Be("hidden");
        impact.QuerySelector("[data-testid=fv-toggle-ImpactAnalysis]")!.HasAttribute("checked").Should().BeFalse();
        impact.QuerySelector("[data-testid=fv-reason]").Should().BeNull("its own switch already says why it is hidden");
        impact.GetAttribute("title").Should().Contain("Shown when Impact Analysis is on").And.Contain("Address: /impact-analysis")
            .And.Contain("FeatureVisibility:ImpactAnalysis = off").And.Contain("Use instead: Relationship Review");

        var always = EntryRow(cut, "schema-studio").QuerySelector("input[role=switch]")!;
        always.HasAttribute("disabled").Should().BeTrue("no switch controls an always-shown entry");
        always.HasAttribute("checked").Should().BeTrue();
        always.ParentElement!.GetAttribute("title").Should().Contain("Always shown");
        EntryRow(cut, "azure-environment").QuerySelector("[data-testid=fv-unavailable]").Should().NotBeNull("an unavailable entry still says so");
    }

    [Fact]
    public void FeatureVisibility_search_finds_entries_and_there_are_no_Shown_Hidden_filters()
    {
        var cut = RenderFeatureVisibility();

        cut.FindAll("[data-testid^=fv-filter-]").Should().BeEmpty();
        cut.Find("[data-testid=fv-search]").Input("drift");
        cut.FindAll("[data-testid=fv-entry]").Select(r => r.GetAttribute("data-route")).Should().Equal("documentation-drift");
        cut.Find("[data-testid=fv-search]").Input("zzz-nothing");
        cut.Find("[data-testid=fv-empty]").TextContent.Should().Contain("zzz-nothing");
        cut.Find("[data-testid=fv-search]").Input("");
        cut.FindAll("[data-testid=fv-entry]").Should().HaveCount(Shipped().Entries.Count);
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
        cut.FindAll("[data-testid=fv-panel] input[role=switch]").Should().OnlyContain(s => s.HasAttribute("disabled"), "no switch can be flipped");
    }

    [Fact]
    public void FeatureVisibility_flipping_a_switch_outside_edit_mode_starts_editing_and_saves_nothing_by_itself()
    {
        var cut = RenderFeatureVisibility();
        FindButton(cut, "Save Settings").Should().BeNull();

        cut.Find("[data-testid=fv-toggle-SpecDrift]").Change(false);
        cut.WaitForAssertion(() => FindButton(cut, "Save Settings").Should().NotBeNull("flipping a switch puts the page in edit mode"));
        EntryRow(cut, "documentation-drift").GetAttribute("data-state").Should().Be("hidden");
        _handler.LastSaveBody.Should().BeNull("nothing is saved until Save Settings");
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
    public void Maintenance_is_off_below_the_sections_locked_in_the_menu_and_its_address_explains_how_to_switch_it_on()
    {
        var cut = RenderFeatureVisibility();
        var card = cut.Find("[data-testid=fv-maintenance]");
        card.GetAttribute("data-state").Should().Be("off");
        card.QuerySelector("[data-testid=fv-toggle-Maintenance]")!.HasAttribute("checked").Should().BeFalse();
        var order = cut.FindAll("[data-testid=fv-search], [data-testid=fv-groups], [data-testid=fv-maintenance]").Select(e => e.GetAttribute("data-testid"));
        order.Should().Equal(["fv-search", "fv-groups", "fv-maintenance"], "Maintenance comes after the sections, not next to the search box");
        cut.FindAll(".ss-nav-item").Should().Contain(b => b.TextContent.Trim() == "Maintenance 🔒", "the menu item stays, locked while Maintenance is off");
        cut.FindAll("[data-testid=maintenance-banner]").Should().BeEmpty();

        Services.GetRequiredService<NavigationManager>().NavigateTo("admin/system-settings?section=maintenance");
        cut.WaitForAssertion(() => cut.Find("[data-testid=maintenance-off]").TextContent.Should().Contain("Maintenance is off").And.Contain("type MAINTENANCE"));
        cut.FindAll("[data-testid=reset-open]").Should().BeEmpty("no reset is offered while Maintenance is off");
    }

    [Fact]
    public void Switching_Maintenance_on_warns_about_the_consequences_and_needs_the_word_MAINTENANCE()
    {
        var cut = RenderFeatureVisibility();
        cut.FindAll("[data-testid=fv-maintenance-warning]").Should().BeEmpty("no warning before it is switched on");

        // Without «Edit Settings» first: the switch starts editing itself.
        cut.Find("[data-testid=fv-toggle-Maintenance]").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=fv-maintenance-warning]").TextContent.Should().Contain("Reset everything").And.Contain("permanently deletes")
            .And.Contain("only if ticked").And.Contain("switches itself off"));
        FindButton(cut, "Save Settings")!.Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Type MAINTENANCE in the Maintenance card"));
        _handler.LastSaveBody.Should().BeNull("nothing is saved without the word");

        cut.Find("[data-testid=fv-maintenance-word]").Input("MAINTENANCE");
        FindButton(cut, "Save Settings")!.Click();
        cut.WaitForAssertion(() => _handler.LastSaveBody.Should().Contain("\"Maintenance\":true").And.Contain("\"maintenanceConfirmation\":\"MAINTENANCE\""));
    }

    [Fact]
    public void Switching_Maintenance_back_off_before_saving_takes_the_warning_and_the_word_field_away()
    {
        var cut = RenderFeatureVisibility();
        cut.Find("[data-testid=fv-toggle-Maintenance]").Change(true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=fv-maintenance-word]"));

        cut.Find("[data-testid=fv-toggle-Maintenance]").Change(false);
        cut.FindAll("[data-testid=fv-maintenance-warning]").Should().BeEmpty();
        cut.FindAll("[data-testid=fv-maintenance-word]").Should().BeEmpty();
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
