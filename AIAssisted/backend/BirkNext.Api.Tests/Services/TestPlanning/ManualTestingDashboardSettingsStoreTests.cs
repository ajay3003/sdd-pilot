using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>System Settings → Manuell testing → Testoversikt (2026-11-25): defaults until changed, only known widgets, reset, persistence.</summary>
public sealed class ManualTestingDashboardSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-dashboard-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Defaults_apply_until_a_switch_is_saved_and_a_saved_switch_survives_a_new_store()
    {
        var store = new ManualTestingDashboardSettingsStore(_dir);
        var fresh = store.Read();
        fresh.IsOn("metric.scenarios").Should().BeTrue();
        fresh.IsOn("chart.history").Should().BeFalse("optional charts are off by default");
        fresh.IsOn("metric.testPlans").Should().BeFalse();

        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["chart.priority"] = false, ["chart.history"] = true }), "lead", DateTimeOffset.UtcNow);
        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["panel.translationReview"] = true }), "lead", DateTimeOffset.UtcNow);

        var reread = new ManualTestingDashboardSettingsStore(_dir).Read();   // after a restart
        reread.IsOn("chart.priority").Should().BeFalse();
        reread.IsOn("chart.history").Should().BeTrue();
        reread.IsOn("panel.translationReview").Should().BeTrue("saves merge; earlier switches are kept");
        reread.IsOn("metric.approved").Should().BeTrue("untouched widgets keep their default");
        reread.UpdatedBy.Should().Be("lead");
    }

    [Fact]
    public void Unknown_widgets_are_refused_and_nothing_is_written_and_reset_returns_to_defaults()
    {
        var store = new ManualTestingDashboardSettingsStore(_dir);
        var bad = () => store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["chart.passed"] = true }), "x", DateTimeOffset.UtcNow);
        bad.Should().Throw<ArgumentException>();
        File.Exists(Path.Combine(_dir, "dashboard-settings.json")).Should().BeFalse();

        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["chart.priority"] = false }), "lead", DateTimeOffset.UtcNow);
        store.Save(new SaveManualTestingDashboardSettingsRequest(null, ResetToDefaults: true), "lead", DateTimeOffset.UtcNow).Visible.Should().BeEmpty();
        store.Read().IsOn("chart.priority").Should().BeTrue();
    }

    [Fact]
    public void The_registry_never_offers_execution_results()
    {
        ManualTestingDashboard.Widgets.Select(w => w.Title).Should().NotContain(t => t.Contains("Gjennomført") || t.Contains("Bestått") || t.Contains("Feilet"));
        ManualTestingDashboard.Widgets.Select(w => w.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Custom_tiles_default_to_the_E2E_tile_persist_as_a_list_and_reset_without_touching_other_widgets()
    {
        var store = new ManualTestingDashboardSettingsStore(_dir);
        store.Read().EffectiveTiles.Should().Equal(DashboardKpiTiles.Defaults);
        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["chart.history"] = true }), "lead", DateTimeOffset.UtcNow);
        store.Save(new SaveManualTestingDashboardSettingsRequest(null)
        {
            Tiles = [new("tile.e2e", " E2E – Skolenærvær ", KpiTileDimension.TestLevel, "EndToEnd"), new("tile.nf", null, KpiTileDimension.ScenarioType, "NonFunctional", false, 1)],
        }, "lead", DateTimeOffset.UtcNow);
        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["chart.priority"] = false }), "lead", DateTimeOffset.UtcNow);

        var reread = new ManualTestingDashboardSettingsStore(_dir).Read();
        reread.EffectiveTiles.Select(t => (t.Id, t.Title, t.Visible, t.Order)).Should().Equal(("tile.e2e", "E2E – Skolenærvær", true, 0), ("tile.nf", (string?)null, false, 1));
        reread.IsOn("chart.history").Should().BeTrue("a tile save keeps the switches, a switch save keeps the tiles");

        FluentActions.Invoking(() => store.Save(new SaveManualTestingDashboardSettingsRequest(null) { Tiles = [new("x", null, KpiTileDimension.TestLevel, "Functional")] }, "lead", DateTimeOffset.UtcNow))
            .Should().Throw<ArgumentException>("Functional is not a test level");
        new ManualTestingDashboardSettingsStore(_dir).Read().EffectiveTiles.Should().HaveCount(2, "a refused save changes nothing");

        var reset = store.Save(new SaveManualTestingDashboardSettingsRequest(null) { ResetTiles = true }, "lead", DateTimeOffset.UtcNow);
        reset.EffectiveTiles.Should().Equal(DashboardKpiTiles.Defaults);
        (reset.IsOn("chart.history"), reset.IsOn("chart.priority")).Should().Be((true, false), "only the tiles are reset");
        store.Save(new SaveManualTestingDashboardSettingsRequest(null) { Tiles = [] }, "lead", DateTimeOffset.UtcNow).EffectiveTiles.Should().BeEmpty("every tile removed is kept as a choice");
    }

    [Fact]
    public void Kpi_order_persists_unknown_ids_are_tolerated_and_a_layout_reset_keeps_the_plan_structure()
    {
        var store = new ManualTestingDashboardSettingsStore(_dir);
        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["metric.approved"] = false }, PlanStructure: PlanStructureTemplates.TypeLevel), "lead", DateTimeOffset.UtcNow);
        store.Save(new SaveManualTestingDashboardSettingsRequest(null) { KpiOrder = ["metric.ready", "gone.widget", "metric.ready"] }, "lead", DateTimeOffset.UtcNow);
        var read = new ManualTestingDashboardSettingsStore(_dir).Read();
        read.KpiOrder.Should().Equal("metric.ready", "gone.widget");
        ManualTestingDashboard.KpiSequence(read).Should().Equal("metric.ready", "metric.scenarios", "metric.testCases", "metric.approved", "metric.e2e"); // «Ende-til-ende» replaced the old tile (d3e8feca)
        FluentActions.Invoking(() => store.Save(new SaveManualTestingDashboardSettingsRequest(null) { KpiOrder = ["<script>"] }, "lead", DateTimeOffset.UtcNow)).Should().Throw<ArgumentException>();

        var reset = store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["chart.history"] = true }) { ResetLayout = true }, "lead", DateTimeOffset.UtcNow);
        (reset.IsOn("metric.approved"), reset.IsOn("chart.history"), reset.KpiOrder, reset.Tiles).Should().Be((true, true, (List<string>?)null, (List<DashboardKpiTile>?)null),
            "the layout returns to the defaults, then the request's own change applies");
        reset.PlanStructure.Should().Be(PlanStructureTemplates.TypeLevel, "the plan-structure setting is not part of the layout");
    }

    /// <summary>2026-12-06 (user: «Testoversikt in manual and technical testing … should use same settings panel»): one setup for both boards; each
    /// board's «Restore defaults» resets only its own parts.</summary>
    [Fact]
    public void Technical_testings_parts_share_the_setup_and_each_boards_reset_keeps_the_other_board()
    {
        var store = new ManualTestingDashboardSettingsStore(_dir);
        store.Read().IsOn("tt.next").Should().BeTrue();
        store.Read().IsOn("tt.moreOpen").Should().BeFalse();
        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["tt.next"] = false, ["chart.priority"] = false }), "lead", DateTimeOffset.UtcNow);

        var manualReset = store.Save(new SaveManualTestingDashboardSettingsRequest(null) { ResetLayout = true }, "lead", DateTimeOffset.UtcNow);
        manualReset.IsOn("chart.priority").Should().BeTrue("Manual Testing's layout is back to its defaults");
        manualReset.IsOn("tt.next").Should().BeFalse("Technical Testing's parts are kept");

        store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["chart.priority"] = false }), "lead", DateTimeOffset.UtcNow);
        var technicalReset = store.Save(new SaveManualTestingDashboardSettingsRequest(null) { ResetTechnicalLayout = true }, "lead", DateTimeOffset.UtcNow);
        technicalReset.IsOn("tt.next").Should().BeTrue();
        technicalReset.IsOn("chart.priority").Should().BeFalse("Manual Testing's layout is kept");
    }

    /// <summary>2026-12-12: «Brukerhistorier» is on by default on both boards and replaces the four US tiles and the US chart; a stored setup (or an
    /// older client) that names them does not break: an explicit «on» turns the section on, the rest is dropped quietly.</summary>
    [Fact]
    public void Brukerhistorier_is_on_by_default_and_a_stored_setup_naming_the_retired_US_parts_is_migrated()
    {
        var store = new ManualTestingDashboardSettingsStore(_dir);
        store.Read().IsOn(ManualTestingDashboard.StoriesSection).Should().BeTrue();
        store.Read().IsOn(ManualTestingDashboard.TechnicalStoriesSection).Should().BeTrue();
        ManualTestingDashboard.AllWidgets.Select(w => w.Id).Should().NotContain(ManualTestingDashboard.RetiredStoryParts);

        // A file written by an earlier version: the US chart on, a US tile off, a US tile in the KPI order, and the section switched off elsewhere.
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "dashboard-settings.json"), """
            {"visible":{"chart.usImplementation":true,"metric.usOpenTasks":false,"chart.priority":false},"kpiOrder":["metric.usInProgress","metric.scenarios"]}
            """);
        var migrated = store.Read();
        migrated.Visible.Keys.Should().NotContain(ManualTestingDashboard.RetiredStoryParts);
        migrated.Visible[ManualTestingDashboard.StoriesSection].Should().BeTrue("the US chart was on");
        migrated.IsOn("chart.priority").Should().BeFalse("other choices are kept");
        migrated.KpiOrder.Should().Equal("metric.scenarios");

        // An older client sending the retired ids is not refused.
        var saved = store.Save(new SaveManualTestingDashboardSettingsRequest(new() { ["metric.usTasksCompleted"] = false, [ManualTestingDashboard.StoriesSection] = false }), "lead", DateTimeOffset.UtcNow);
        saved.IsOn(ManualTestingDashboard.StoriesSection).Should().BeFalse("the section's own choice wins");
        saved.Visible.Keys.Should().NotContain("metric.usTasksCompleted");
        new ManualTestingDashboardSettingsStore(_dir).Read().IsOn(ManualTestingDashboard.StoriesSection).Should().BeFalse("it survives a restart");
    }

    [Fact]
    public void The_section_slot_is_stored_validated_and_reset_with_its_own_board_only()
    {
        var store = new ManualTestingDashboardSettingsStore(_dir);
        ManualTestingDashboard.SlotOf(store.Read(), ManualTestingDashboard.StoriesSection).Should().Be(0, "right after the key figures by default");
        store.Save(new SaveManualTestingDashboardSettingsRequest(null) { Slots = new() { [ManualTestingDashboard.StoriesSection] = 3, [ManualTestingDashboard.TechnicalStoriesSection] = 2 } }, "lead", DateTimeOffset.UtcNow);
        var reread = new ManualTestingDashboardSettingsStore(_dir).Read();
        ManualTestingDashboard.SlotOf(reread, ManualTestingDashboard.StoriesSection).Should().Be(3);
        ManualTestingDashboard.SlotOf(reread, ManualTestingDashboard.TechnicalStoriesSection).Should().Be(2);

        var bad = () => store.Save(new SaveManualTestingDashboardSettingsRequest(null) { Slots = new() { [ManualTestingDashboard.TechnicalStoriesSection] = 3 } }, "x", DateTimeOffset.UtcNow);
        bad.Should().Throw<ArgumentException>("Technical Testing's board has three slots");
        var unknown = () => store.Save(new SaveManualTestingDashboardSettingsRequest(null) { Slots = new() { ["chart.priority"] = 1 } }, "x", DateTimeOffset.UtcNow);
        unknown.Should().Throw<ArgumentException>();

        var manualReset = store.Save(new SaveManualTestingDashboardSettingsRequest(null) { ResetLayout = true }, "lead", DateTimeOffset.UtcNow);
        ManualTestingDashboard.SlotOf(manualReset, ManualTestingDashboard.StoriesSection).Should().Be(0);
        ManualTestingDashboard.SlotOf(manualReset, ManualTestingDashboard.TechnicalStoriesSection).Should().Be(2, "Technical Testing's layout is kept");
    }
}
