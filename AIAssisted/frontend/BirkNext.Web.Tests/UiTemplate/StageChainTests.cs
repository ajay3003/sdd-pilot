using BirkNext.Ui;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>2026-12-14 (Explorer Text Coverage overhaul): the kit's StageChain — an ordered, named list of stage icons whose accessible name and
/// hover text say the stage and its state; only Done and Missing are coloured; ShowNames writes the names as a legend.</summary>
[Trait("Category", "UiTemplate")]
public sealed class StageChainTests : BunitContext
{
    private static readonly IReadOnlyList<StageChain.Stage> Stages =
    [
        new("source", "Source", StageState.Done, "found"),
        new("model", "Page model", StageState.Missing, "missing"),
        new("shown", "Shown in browser", StageState.NotChecked, "not checked", "Shown in browser: not checked — no browser evidence"),
        new("extra", "Extra", StageState.NotApplicable, "does not apply"),
    ];

    [Fact]
    public void A_chain_is_a_named_ordered_list_with_one_labelled_icon_per_stage()
    {
        var cut = Render<StageChain>(p => p.Add(x => x.Label, "Stages of line 4").Add(x => x.Stages, Stages));

        var list = cut.Find("ol.ui-stage-chain");
        list.GetAttribute("aria-label").Should().Be("Stages of line 4");
        var items = cut.FindAll("li.ui-stage");
        items.Select(i => i.GetAttribute("data-stage")).Should().Equal("source", "model", "shown", "extra");
        items.Select(i => i.GetAttribute("data-state")).Should().Equal("Done", "Missing", "NotChecked", "NotApplicable");
        items[0].QuerySelector("svg")!.GetAttribute("aria-label").Should().Be("Source: found");
        items[2].QuerySelector("svg title")!.TextContent.Should().Be("Shown in browser: not checked — no browser evidence", "the caller's hover text wins");
        cut.FindAll(".ui-stage-name").Should().BeEmpty("names are only written with ShowNames");
    }

    [Fact]
    public void Only_done_and_missing_are_coloured_and_each_state_has_its_own_icon()
    {
        var cut = Render<StageChain>(p => p.Add(x => x.Label, "x").Add(x => x.Stages, Stages));
        var items = cut.FindAll("li.ui-stage");

        items[0].ClassList.Should().Contain("ui-color-success");
        items[1].ClassList.Should().Contain("ui-color-danger");
        items[2].ClassList.Should().Contain("ui-color-neutral");
        items[3].ClassList.Should().Contain("ui-color-neutral");
        items.Select(i => i.QuerySelector("svg")!.GetAttribute("data-icon")).Should().OnlyHaveUniqueItems("a chain is readable without colour");
    }

    [Fact]
    public void Show_names_writes_a_legend_under_the_icons()
    {
        var cut = Render<StageChain>(p => p.Add(x => x.Label, "The stages").Add(x => x.Stages, Stages).Add(x => x.ShowNames, true));

        cut.Find("ol").ClassList.Should().Contain("ui-stage-chain-named");
        cut.FindAll(".ui-stage-name").Select(n => n.TextContent).Should().Equal("Source", "Page model", "Shown in browser", "Extra");
    }
}
