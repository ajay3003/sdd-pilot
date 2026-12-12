using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>System Settings → Test Planning → Testoversikt (2026-11-25): grouped switches with defaults, save sends only changes, failures are said.</summary>
public sealed class ManualTestingDashboardSettingsCardTests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();

    private IRenderedComponent<ManualTestingDashboardSettingsCard> Render()
    {
        _api.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<ManualTestingDashboardSettingsCard>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mtds-toggle]").Should().NotBeEmpty());
        return cut;
    }

    [Fact]
    public void Redesign_2026_12_04_groups_count_their_parts_all_on_and_off_count_unsaved_changes_and_discard()
    {
        SaveManualTestingDashboardSettingsRequest? sent = null;
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.IsAny<SaveManualTestingDashboardSettingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback((SaveManualTestingDashboardSettingsRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        var cut = Render();
        var display = ManualTestingDashboard.Widgets.Where(w => w.Group == ManualTestingDashboard.Metrics).ToList(); // some on, some off by default
        string Count() => cut.Find("[data-testid=mtds-group][data-group='Nøkkeltall'] [data-testid=mtds-group-count]").TextContent;
        Count().Should().Be($"{display.Count(w => w.DefaultOn)} of {display.Count} on");

        cut.Find("[data-testid=mtds-group][data-group='Nøkkeltall'] [data-testid=mtds-group-all-off]").Click();
        Count().Should().Be($"0 of {display.Count} on");
        cut.Find("[data-testid=mtds-unsaved]").TextContent.Should().Be($"{display.Count(w => w.DefaultOn)} unsaved change{(display.Count(w => w.DefaultOn) == 1 ? "" : "s")}");
        cut.FindAll("[data-testid=mtds-group][data-group='Nøkkeltall'] li.is-changed").Should().HaveCount(display.Count(w => w.DefaultOn), "changed switches are marked");

        cut.Find("[data-testid=mtds-discard]").Click();
        Count().Should().Be($"{display.Count(w => w.DefaultOn)} of {display.Count} on");
        cut.FindAll("[data-testid=mtds-unsaved]").Should().BeEmpty();

        cut.Find("[data-testid=mtds-group][data-group='Nøkkeltall'] [data-testid=mtds-group-all-on]").Click();
        cut.Find("[data-testid=mtds-save]").Click();
        sent!.Visible.Should().BeEquivalentTo(display.Where(w => !w.DefaultOn).ToDictionary(w => w.Id, _ => true), "only the switches that changed are sent");
    }

    [Fact]
    public void The_structure_part_shows_only_the_test_plan_structure_and_the_overview_part_only_the_dashboard()
    {
        _api.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        Services.AddSingleton(_api.Object);
        var structure = Render<ManualTestingDashboardSettingsCard>(p => p.Add(x => x.Part, "structure"));
        structure.WaitForAssertion(() => structure.Find("[data-testid=mtds-plan-structure]"));
        structure.FindAll("[data-testid=mtds-toggle]").Should().BeEmpty();
        structure.FindAll("[data-testid=mtds-tiles]").Should().BeEmpty();
        var overview = Render<ManualTestingDashboardSettingsCard>(p => p.Add(x => x.Part, "overview"));
        overview.WaitForAssertion(() => overview.FindAll("[data-testid=mtds-toggle]").Should().HaveCount(ManualTestingDashboard.Widgets.Count));
        overview.FindAll("[data-testid=mtds-plan-structure]").Should().BeEmpty();
        overview.Find("[data-testid=mtds-tiles]").Should().NotBeNull();
    }

    [Fact]
    public void Every_widget_is_a_grouped_switch_with_its_default_and_saving_sends_only_the_changes()
    {
        SaveManualTestingDashboardSettingsRequest? sent = null;
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.IsAny<SaveManualTestingDashboardSettingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback((SaveManualTestingDashboardSettingsRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((new ManualTestingDashboardSettings { Visible = new() { ["chart.history"] = true } }, (string?)null));
        var cut = Render();

        cut.FindAll("[data-testid=mtds-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("Seksjoner", "Nøkkeltall", "Grafer", "Oppfølging", "Visning");
        cut.FindAll("[data-testid=mtds-toggle]").Should().HaveCount(ManualTestingDashboard.Widgets.Count);
        cut.Find("[data-testid=mtds-toggle][data-widget='chart.history']").HasAttribute("checked").Should().BeFalse();
        cut.Find("[data-testid=mtds-save]").HasAttribute("disabled").Should().BeTrue("nothing changed yet");

        cut.Find("[data-testid=mtds-toggle][data-widget='chart.history']").Change(true);
        cut.Find("[data-testid=mtds-save]").Click();

        sent!.Visible.Should().BeEquivalentTo(new Dictionary<string, bool> { ["chart.history"] = true });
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

        cut.Find("[data-testid=mtds-reset]").Click();
        _api.Verify(x => x.SaveDashboardSettingsAsync(It.Is<SaveManualTestingDashboardSettingsRequest>(r => r.ResetToDefaults), It.IsAny<CancellationToken>()), Times.Never, "a confirmation first");
        cut.Find("[data-testid=mtds-reset-yes]").Click();
        _api.Verify(x => x.SaveDashboardSettingsAsync(It.Is<SaveManualTestingDashboardSettingsRequest>(r => r.ResetToDefaults), It.IsAny<CancellationToken>()), Times.Once);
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
    /// the board's sections; the four US tiles and the US chart are gone from the setup.</summary>
    [Theory]
    [InlineData("overview", ManualTestingDashboard.StoriesSection, 4)]
    [InlineData("technical", ManualTestingDashboard.TechnicalStoriesSection, 3)]
    public void Brukerhistorier_is_a_section_switch_on_by_default_that_can_be_switched_off_and_moved(string part, string id, int slots)
    {
        SaveManualTestingDashboardSettingsRequest? sent = null;
        _api.Setup(x => x.DashboardSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        _api.Setup(x => x.SaveDashboardSettingsAsync(It.IsAny<SaveManualTestingDashboardSettingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback((SaveManualTestingDashboardSettingsRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((new ManualTestingDashboardSettings(), (string?)null));
        Services.AddSingleton(_api.Object);
        var cut = Render<ManualTestingDashboardSettingsCard>(p => p.Add(x => x.Part, part));
        cut.WaitForAssertion(() => cut.Find($"[data-testid=mtds-toggle][data-widget='{id}']"));

        var toggle = cut.Find($"[data-testid=mtds-toggle][data-widget='{id}']");
        toggle.HasAttribute("checked").Should().BeTrue("on by default");
        toggle.ClassList.Should().Contain("ui-switch-input", "the kit's Switch");
        cut.Find("[data-testid=mtds-group][data-group='Seksjoner']").Should().NotBeNull();
        cut.FindAll("[data-testid=mtds-toggle]").Select(t => t.GetAttribute("data-widget")).Should().NotContain(ManualTestingDashboard.RetiredStoryParts);

        var slot = cut.Find($"[data-testid=mtds-slot][data-widget='{id}']");
        slot.GetAttribute("data-slot").Should().Be("0");
        cut.Find($"[data-testid=mtds-slot][data-widget='{id}'] [data-testid=mtds-slot-up]").HasAttribute("disabled").Should().BeTrue();
        for (var i = 1; i < slots; i++) cut.Find($"[data-testid=mtds-slot][data-widget='{id}'] [data-testid=mtds-slot-down]").Click();
        cut.Find($"[data-testid=mtds-slot][data-widget='{id}']").GetAttribute("data-slot").Should().Be((slots - 1).ToString());
        cut.Find($"[data-testid=mtds-slot][data-widget='{id}'] [data-testid=mtds-slot-name]").TextContent.Should().Be("Position: Nederst");
        cut.Find($"[data-testid=mtds-slot][data-widget='{id}'] [data-testid=mtds-slot-down]").HasAttribute("disabled").Should().BeTrue();

        cut.Find($"[data-testid=mtds-toggle][data-widget='{id}']").Change(false);
        cut.Find("[data-testid=mtds-unsaved]").TextContent.Should().Be("2 unsaved changes");
        cut.Find("[data-testid=mtds-save]").Click();
        sent!.Visible.Should().BeEquivalentTo(new Dictionary<string, bool> { [id] = false });
        sent.Slots.Should().BeEquivalentTo(new Dictionary<string, int> { [id] = slots - 1 });
    }
}
