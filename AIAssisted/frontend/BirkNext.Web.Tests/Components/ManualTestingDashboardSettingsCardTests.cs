using BirkNext.TestPlanning;
using BirkNext.Ui;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>System Settings → Test Planning → Testoversikt (2026-11-25): grouped switches with defaults, save sends only changes, failures are said.
/// 2026-12-13 overhaul: one list of collapsible kit groups, compact rows (descriptions only in tooltips), a live preview, «All on / All off» in each
/// group's menu, a «Move» menu for «Brukerhistorier», the top row reordered with the kit ReorderList, and a sticky kit ActionBar.</summary>
public sealed class ManualTestingDashboardSettingsCardTests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private readonly Mock<IConfirmService> _confirm = new();

    public ManualTestingDashboardSettingsCardTests()
    {
        _confirm.Setup(c => c.AskAsync(It.IsAny<ConfirmOptions>())).ReturnsAsync(true);
        Services.AddSingleton(_confirm.Object);
    }

    private IRenderedComponent<ManualTestingDashboardSettingsCard> Render(string? part = null, ManualTestingDashboardSettings? saved = null)
    {
        _api.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((saved ?? new ManualTestingDashboardSettings(), (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = part is null ? Render<ManualTestingDashboardSettingsCard>() : Render<ManualTestingDashboardSettingsCard>(p => p.Add(x => x.Part, part));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mtds-toggle], [data-testid=mtds-plan-structure-option]").Should().NotBeEmpty());
        return cut;
    }

    /// <summary>Every save answers with the defaults; the last request is kept in <see cref="_sent"/>.</summary>
    private void CaptureSaves()
    {
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.IsAny<SaveManualTestingDashboardSettingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback((SaveManualTestingDashboardSettingsRequest r, CancellationToken _) => _sent = r)
            .ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
    }

    private SaveManualTestingDashboardSettingsRequest? _sent;

    [Fact]
    public void Redesign_2026_12_04_groups_count_their_parts_all_on_and_off_count_unsaved_changes_and_discard()
    {
        CaptureSaves();
        var cut = Render();
        var display = ManualTestingDashboard.Widgets.Where(w => w.Group == ManualTestingDashboard.Metrics).ToList(); // some on, some off by default
        string Count() => cut.Find("[data-testid=mtds-group][data-group='Nøkkeltall'] [data-testid=mtds-group-count]").TextContent;
        Count().Should().Be($"{display.Count(w => w.DefaultOn)} of {display.Count} on");

        // 2026-12-13: «All on / All off» live in the group header's menu.
        cut.Find("[data-testid=mtds-group][data-group='Nøkkeltall'] [data-testid=mtds-group-all-off]").Click();
        Count().Should().Be($"0 of {display.Count} on");
        cut.Find("[data-testid=mtds-unsaved]").TextContent.Should().Be($"{display.Count(w => w.DefaultOn)} unsaved change{(display.Count(w => w.DefaultOn) == 1 ? "" : "s")}");
        cut.FindAll("[data-testid=mtds-group][data-group='Nøkkeltall'] li.is-changed").Should().HaveCount(display.Count(w => w.DefaultOn), "changed switches are marked");

        cut.Find("[data-testid=mtds-discard]").Click();
        Count().Should().Be($"{display.Count(w => w.DefaultOn)} of {display.Count} on");
        cut.FindAll("[data-testid=mtds-unsaved]").Should().BeEmpty();

        cut.Find("[data-testid=mtds-group][data-group='Nøkkeltall'] [data-testid=mtds-group-all-on]").Click();
        cut.Find("[data-testid=mtds-save]").Click();
        _sent!.Visible.Should().BeEquivalentTo(display.Where(w => !w.DefaultOn).ToDictionary(w => w.Id, _ => true), "only the switches that changed are sent");
    }

    [Fact]
    public void The_structure_part_shows_only_the_test_plan_structure_and_the_overview_part_only_the_dashboard()
    {
        var structure = Render("structure");
        structure.Find("[data-testid=mtds-plan-structure]");
        structure.FindAll("[data-testid=mtds-toggle]").Should().BeEmpty();
        structure.FindAll("[data-testid=mtds-tiles]").Should().BeEmpty();
        structure.FindAll("[data-testid=mtds-preview]").Should().BeEmpty("the grouping tab has no dashboard preview");
        var overview = Render<ManualTestingDashboardSettingsCard>(p => p.Add(x => x.Part, "overview"));
        overview.WaitForAssertion(() => overview.FindAll("[data-testid=mtds-toggle]").Should().HaveCount(ManualTestingDashboard.Widgets.Count));
        overview.FindAll("[data-testid=mtds-plan-structure]").Should().BeEmpty();
        overview.Find("[data-testid=mtds-tiles]").Should().NotBeNull();
    }

    [Fact]
    public void Every_widget_is_a_grouped_switch_with_its_default_and_saving_sends_only_the_changes()
    {
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.IsAny<SaveManualTestingDashboardSettingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback((SaveManualTestingDashboardSettingsRequest r, CancellationToken _) => _sent = r)
            .ReturnsAsync((new ManualTestingDashboardSettings { Visible = new() { ["chart.history"] = true } }, (string?)null));
        var cut = Render();

        cut.FindAll("[data-testid=mtds-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("Seksjoner", "Nøkkeltall", "Grafer", "Oppfølging", "Visning");
        cut.FindAll("[data-testid=mtds-toggle]").Should().HaveCount(ManualTestingDashboard.Widgets.Count);
        cut.Find("[data-testid=mtds-toggle][data-widget='chart.history']").HasAttribute("checked").Should().BeFalse();
        cut.Find("[data-testid=mtds-save]").HasAttribute("disabled").Should().BeTrue("nothing changed yet");

        cut.Find("[data-testid=mtds-toggle][data-widget='chart.history']").Change(true);
        cut.Find("[data-testid=mtds-save]").Click();

        _sent!.Visible.Should().BeEquivalentTo(new Dictionary<string, bool> { ["chart.history"] = true });
        cut.Find("[data-testid=mtds-notice]").TextContent.Should().StartWith("Saved");
    }

    [Fact]
    public void A_failed_save_is_never_shown_as_saved_and_restoring_defaults_asks_first()
    {
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.Is<SaveManualTestingDashboardSettingsRequest>(r => !r.ResetToDefaults), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((ManualTestingDashboardSettings?)null, "You do not have permission to change Test Plan proposals."));
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.Is<SaveManualTestingDashboardSettingsRequest>(r => r.ResetToDefaults), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Render();

        cut.Find("[data-testid=mtds-toggle][data-widget='chart.priority']").Change(false);
        cut.Find("[data-testid=mtds-save]").Click();
        cut.Find("[data-testid=mtds-error]").TextContent.Should().Contain("could not be saved").And.Contain("permission");
        cut.FindAll("[data-testid=mtds-notice]").Should().BeEmpty();

        // 2026-12-13: the question is the kit's confirmation dialog; «Cancel» changes nothing.
        _confirm.Setup(c => c.AskAsync(It.IsAny<ConfirmOptions>())).ReturnsAsync(false);
        cut.Find("[data-testid=mtds-reset]").Click();
        _confirm.Verify(c => c.AskAsync(It.Is<ConfirmOptions>(o => o.Title.StartsWith("Restore") && o.Danger)), Times.Once, "a confirmation first");
        _api.Verify(x => x.SaveDashboardSettingsAsync(It.Is<SaveManualTestingDashboardSettingsRequest>(r => r.ResetToDefaults), It.IsAny<CancellationToken>()), Times.Never, "cancelled");

        _confirm.Setup(c => c.AskAsync(It.IsAny<ConfirmOptions>())).ReturnsAsync(true);
        cut.Find("[data-testid=mtds-reset]").Click();
        cut.WaitForAssertion(() => _api.Verify(x => x.SaveDashboardSettingsAsync(It.Is<SaveManualTestingDashboardSettingsRequest>(r => r.ResetToDefaults), It.IsAny<CancellationToken>()), Times.Once));
    }

    [Theory]
    [InlineData("overview", "Restore the default Testoversikt layout?", "grouping of generated test plans")]
    [InlineData("technical", "Restore Technical Testing's default layout?", "Manual Testing's layout is kept")]
    public void Restore_defaults_asks_with_what_is_kept_and_resets_only_its_own_board(string part, string title, string kept)
    {
        CaptureSaves();
        var cut = Render(part);
        cut.Find("[data-testid=mtds-reset]").TextContent.Should().Be("Restore defaults…");
        cut.Find("[data-testid=mtds-reset]").Click();
        _confirm.Verify(c => c.AskAsync(It.Is<ConfirmOptions>(o => o.Title == title && o.Message!.Contains(kept) && o.ConfirmText == "Restore defaults")), Times.Once);
        cut.WaitForAssertion(() => _sent.Should().NotBeNull());
        (_sent!.ResetLayout, _sent.ResetTechnicalLayout, _sent.ResetToDefaults).Should().Be((part == "overview", part == "technical", false));
    }

    [Fact]
    public void The_test_plan_structure_for_new_plans_is_chosen_here_and_saved_without_touching_the_switches()
    {
        var cut = Render();
        cut.FindAll("[data-testid=mtds-plan-structure-option]").Select(o => o.GetAttribute("data-structure")).Should().Equal(PlanStructureTemplates.All.Select(t => t.Key));
        cut.Find("[data-testid=mtds-plan-structure-option][data-structure=level-area]").HasAttribute("checked").Should().BeTrue("the recommended default");
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.IsAny<SaveManualTestingDashboardSettingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ManualTestingDashboardSettings { PlanStructure = PlanStructureTemplates.ModuleStory }, (string?)null));
        cut.Find("[data-testid=mtds-plan-structure-option][data-structure=module-story]").Change(true);
        cut.Find("[data-testid=mtds-save]").Click();
        _api.Verify(x => x.SaveDashboardSettingsAsync(It.Is<SaveManualTestingDashboardSettingsRequest>(r => r.PlanStructure == PlanStructureTemplates.ModuleStory && r.Visible!.Count == 0), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>2026-12-12: «Brukerhistorier» is a section of each board — a kit switch, on by default, that can be switched off and moved between
    /// the board's sections; the four US tiles and the US chart are gone from the setup. 2026-12-13: moved with one «Move» menu (no ↑/↓); its place
    /// is a tag only when it is not the default.</summary>
    [Theory]
    [InlineData("overview", ManualTestingDashboard.StoriesSection, 4)]
    [InlineData("technical", ManualTestingDashboard.TechnicalStoriesSection, 3)]
    public void Brukerhistorier_is_a_section_switch_on_by_default_that_can_be_switched_off_and_moved(string part, string id, int slots)
    {
        CaptureSaves();
        var cut = Render(part);

        var toggle = cut.Find($"[data-testid=mtds-toggle][data-widget='{id}']");
        toggle.HasAttribute("checked").Should().BeTrue("on by default");
        toggle.ClassList.Should().Contain("ui-switch-input", "the kit's Switch");
        cut.Find("[data-testid=mtds-group][data-group='Seksjoner']").Should().NotBeNull();
        cut.FindAll("[data-testid=mtds-toggle]").Select(t => t.GetAttribute("data-widget")).Should().NotContain(ManualTestingDashboard.RetiredStoryParts);

        var slot = $"[data-testid=mtds-slot][data-widget='{id}']";
        cut.Find(slot).GetAttribute("data-slot").Should().Be("0");
        cut.FindAll($"{slot} [data-testid=mtds-slot-name]").Should().BeEmpty("the default place is not tagged");
        cut.FindAll($"{slot} [data-testid=mtds-slot-up], {slot} [data-testid=mtds-slot-down]").Should().BeEmpty("no ↑/↓ on the row");
        var options = cut.FindAll($"{slot} [data-testid=mtds-slot-option]");
        options.Should().HaveCount(slots);
        options[0].GetAttribute("aria-checked").Should().Be("true");
        options[0].GetAttribute("role").Should().Be("menuitemradio");

        cut.Find($"{slot} [data-testid=mtds-slot-move]").Click();
        cut.FindAll($"{slot} [data-testid=mtds-slot-option]")[slots - 1].Click();
        cut.Find(slot).GetAttribute("data-slot").Should().Be((slots - 1).ToString());
        cut.Find($"{slot} [data-testid=mtds-slot-name]").TextContent.Should().Be(ManualTestingDashboard.SectionSlots(id)[slots - 1]);

        cut.Find($"[data-testid=mtds-toggle][data-widget='{id}']").Change(false);
        cut.Find("[data-testid=mtds-unsaved]").TextContent.Should().Be("2 unsaved changes");
        cut.Find("[data-testid=mtds-unsaved-detail]").TextContent.Should().Contain("1 switch").And.Contain("1 position");
        cut.Find("[data-testid=mtds-save]").Click();
        _sent!.Visible.Should().BeEquivalentTo(new Dictionary<string, bool> { [id] = false });
        _sent.Slots.Should().BeEquivalentTo(new Dictionary<string, int> { [id] = slots - 1 });
    }

    // ── 2026-12-13 overhaul: one behaviour per test ──

    [Theory]
    [InlineData("overview")]
    [InlineData("technical")]
    public void Rows_are_grouped_in_collapsible_kit_groups_by_section_with_English_group_names(string part)
    {
        var cut = Render(part);
        var widgets = part == "technical" ? ManualTestingDashboard.TechnicalWidgets : ManualTestingDashboard.Widgets;
        foreach (var group in widgets.GroupBy(w => w.Group))
        {
            var element = cut.Find($"[data-testid=mtds-group][data-group='{group.Key}']");
            element.QuerySelector("details.ui-details").Should().NotBeNull("each group is the kit's Details");
            element.QuerySelector("summary")!.TextContent.Should().Contain(ManualTestingDashboardSettingsCard.GroupName(group.Key));
            element.QuerySelectorAll("[data-testid=mtds-toggle]").Select(t => t.GetAttribute("data-widget")).Should().Equal(group.Select(w => w.Id), "each row sits in its own section's group");
        }
        cut.Find("[data-testid=mtds-group][data-group='Seksjoner'] details").HasAttribute("open").Should().BeTrue("Sections start open");
        cut.Find("[data-testid=mtds-group][data-group='Visning'] details").HasAttribute("open").Should().BeFalse("the rest start closed; the preview says what they hold");
    }

    [Fact]
    public void No_description_is_rendered_inline_only_in_a_tooltip_and_there_is_no_position_line()
    {
        var cut = Render("overview");
        foreach (var widget in ManualTestingDashboard.Widgets)
        {
            var row = cut.Find($"[data-testid=mtds-row][data-widget='{widget.Id}']");
            row.QuerySelector("[role=tooltip]")!.TextContent.Should().Be(widget.Description, "the description is the tooltip");
            var inline = row.Clone(true) as AngleSharp.Dom.IElement;
            foreach (var tip in inline!.QuerySelectorAll("[role=tooltip]").ToList()) tip.Remove();
            inline.TextContent.Should().NotContain(widget.Description, $"«{widget.Title}» shows no description inline");
            row.QuerySelector(".ui-switch-description").Should().BeNull();
        }
        cut.Markup.Should().NotContain("Position:", "the «Position:» line on every row is gone");
        cut.FindAll("[data-testid=mtds-intro]").Should().ContainSingle().Which.TextContent.Should().Be("Choose what Manual Testing's Testoversikt shows, and in what order.");
        cut.Find("details[data-testid=mtds-how-body]").HasAttribute("open").Should().BeFalse("«How it works» starts closed (without Actions the kit Details carries the data-testid itself)");
    }

    [Fact]
    public void The_preview_counts_what_is_on_per_group_and_follows_unsaved_changes()
    {
        var cut = Render("overview");
        var widgets = ManualTestingDashboard.Widgets;
        var metrics = widgets.Where(w => w.Group == ManualTestingDashboard.Metrics).ToList();
        var charts = widgets.Where(w => w.Group == ManualTestingDashboard.Charts).ToList();
        string Headline() => cut.Find("[data-testid=mtds-preview-headline]").TextContent;
        List<string> Counts() => [.. cut.FindAll("[data-testid=mtds-preview-count]").Select(c => c.TextContent)];

        Headline().Should().Be($"Preview: {widgets.Count(w => w.DefaultOn)} of {widgets.Count} parts on");
        Counts().Should().Contain($"{metrics.Count(w => w.DefaultOn)} of {metrics.Count} key figures").And.Contain($"{charts.Count(w => w.DefaultOn)} of {charts.Count} charts");

        cut.Find("[data-testid=mtds-toggle][data-widget='chart.history']").Change(true);
        Headline().Should().Be($"Preview: {widgets.Count(w => w.DefaultOn) + 1} of {widgets.Count} parts on");
        Counts().Should().Contain($"{charts.Count(w => w.DefaultOn) + 1} of {charts.Count} charts");
        cut.Find("[data-testid=mtds-preview]").TextContent.Should().Contain("not saved yet");
    }

    [Fact]
    public void The_top_row_is_reordered_by_keyboard_and_saved_as_the_KpiOrder()
    {
        CaptureSaves();
        var cut = Render("overview");
        var before = ManualTestingDashboard.KpiSequence(new ManualTestingDashboardSettings()).ToList();
        List<string?> Order() => [.. cut.FindAll("[data-testid=mtds-kpi-item]").Select(i => i.GetAttribute("data-id"))];
        Order().Should().Equal(before);
        cut.FindAll("[data-testid=mtds-kpi-order] .ui-reorder-item").Should().OnlyContain(li => li.QuerySelectorAll("[data-testid=mtds-kpi-handle]").Length == 1, "one handle per row");

        // Arrow Up on the third card's handle: it moves one place up; the move is announced.
        cut.FindAll("[data-testid=mtds-kpi-handle]")[2].ParentElement!.KeyDown("ArrowUp");
        var expected = before.ToList();
        (expected[1], expected[2]) = (expected[2], expected[1]);
        Order().Should().Equal(expected);
        cut.Find("[data-testid=mtds-kpi-announce]").TextContent.Should().Contain("position 2 of");
        cut.Find("[data-testid=mtds-unsaved-detail]").TextContent.Should().Contain("top-row order");

        cut.Find("[data-testid=mtds-save]").Click();
        _sent!.KpiOrder.Should().Equal(expected);
        _sent.Visible.Should().BeEmpty("only the order changed");
    }

    [Fact]
    public void The_save_bar_says_what_is_unsaved_and_why_Save_is_disabled()
    {
        var cut = Render("overview");
        cut.Find("[data-testid=mtds-actions]").ClassList.Should().Contain("ui-action-bar", "the kit ActionBar");
        cut.Find("[data-testid=mtds-save]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mtds-save-why]").TextContent.Should().Be("Nothing to save: no changes yet.");
        cut.FindAll("[data-testid=mtds-unsaved]").Should().BeEmpty();

        cut.Find("[data-testid=mtds-toggle][data-widget='chart.history']").Change(true);
        cut.Find("[data-testid=mtds-group][data-group='Grafer'] [data-testid=mtds-group-all-off]").Click();
        cut.Find("[data-testid=mtds-save]").HasAttribute("disabled").Should().BeFalse();
        cut.FindAll("[data-testid=mtds-save-why]").Should().BeEmpty("Save can be pressed");
        var charts = ManualTestingDashboard.Widgets.Count(w => w.Group == ManualTestingDashboard.Charts && w.DefaultOn);
        cut.Find("[data-testid=mtds-unsaved]").TextContent.Should().Be($"{charts} unsaved changes");
        cut.Find("[data-testid=mtds-unsaved-detail]").TextContent.Should().Be($" · {charts} switches");
    }

    [Fact]
    public void A_group_menu_item_that_does_nothing_is_disabled_and_says_why()
    {
        var cut = Render("overview");
        var allOn = cut.Find("[data-testid=mtds-group][data-group='Seksjoner'] [data-testid=mtds-group-all-on]");
        allOn.GetAttribute("aria-disabled").Should().Be("true", "every section is already on");
        allOn.GetAttribute("title").Should().Be("Every part is already on");
        allOn.Click();
        cut.FindAll("[data-testid=mtds-unsaved]").Should().BeEmpty("a disabled item changes nothing");
    }

    [Fact]
    public void KPI_tiles_are_their_own_collapsed_group_with_an_empty_state_and_Add_tile()
    {
        var cut = Render("overview", new ManualTestingDashboardSettings { Tiles = [] });
        var tiles = cut.Find("[data-testid=mtds-tiles]");
        tiles.QuerySelector("details")!.HasAttribute("open").Should().BeFalse("collapsed");
        tiles.QuerySelector("[data-testid=mtds-tiles-none]")!.TextContent.Should().Contain("No KPI tiles");
        tiles.QuerySelector("[data-testid=mtds-tile-add]")!.TextContent.Should().Be("Add tile");
        tiles.QuerySelector("[data-testid=mtds-tiles-reset]").Should().NotBeNull("Restore default tiles is in the group's menu");
    }
}
