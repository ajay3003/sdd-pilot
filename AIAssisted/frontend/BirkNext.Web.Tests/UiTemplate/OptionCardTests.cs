using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-13 (Data Quality overhaul): choices of a multi-select are kit OptionCards in an OptionCardGroup — a real checkbox (so a test ticks it
/// like any checkbox), a title, one plain sentence, tags, the details in a one-line tooltip, and a visible reason when it cannot be chosen.
/// A compact fact with its technical id aside is the kit's FactRow.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class OptionCardTests : BunitContext
{
    [Fact]
    public void An_option_card_is_a_checkbox_with_title_sentence_tags_and_tooltip_and_reports_its_choice()
    {
        bool? chosen = null;
        var cut = Render<OptionCard>(p => p.Add(x => x.Title, "Dashboard figures").Add(x => x.Description, "The numbers match a fresh count.")
            .Add(x => x.Help, "Stored data → API → display.").Add(x => x.Checked, false).Add(x => x.CheckedChanged, EventCallback.Factory.Create<bool>(this, v => chosen = v))
            .Add(x => x.Tags, b => b.AddMarkupContent(0, "<span class=\"t\">Heavier</span>"))
            .AddUnmatched("data-testid", "opt").AddUnmatched("data-category", "Dashboard"));

        var box = cut.Find("input[type=checkbox][data-testid=opt]");
        box.GetAttribute("data-category").Should().Be("Dashboard", "extra attributes land on the checkbox");
        cut.Find(".ui-option-card-title").TextContent.Should().Be("Dashboard figures");
        cut.Find(".ui-option-card-description").TextContent.Should().Be("The numbers match a fresh count.");
        box.GetAttribute("aria-describedby").Should().Be(cut.Find(".ui-option-card-description").Id);
        cut.Find(".ui-option-card-meta .t").TextContent.Should().Be("Heavier");
        cut.Find("label.ui-option-card").GetAttribute("title").Should().Be("Stored data → API → display.");
        cut.Find("label.ui-option-card").ClassList.Should().NotContain("is-checked");

        box.Change(true);
        chosen.Should().BeTrue();
    }

    [Fact]
    public void A_card_that_cannot_be_chosen_is_disabled_and_says_why()
    {
        var cut = Render<OptionCard>(p => p.Add(x => x.Title, "Archive check").Add(x => x.Checked, true).Add(x => x.Help, "details")
            .Add(x => x.DisabledReason, "The original ZIP is not kept after import."));
        cut.Find("input").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ui-option-card-why").TextContent.Should().Contain("The original ZIP is not kept after import.");
        var label = cut.Find("label.ui-option-card");
        label.GetAttribute("title").Should().Be("The original ZIP is not kept after import.", "the tooltip says why, not the details");
        label.ClassList.Should().Contain("is-disabled").And.Contain("is-checked");
    }

    [Fact]
    public void A_group_is_named_by_its_title_and_holds_actions_and_cards()
    {
        var cut = Render<OptionCardGroup>(p => p.Add(x => x.Title, "Checks").Add(x => x.Description, "Choose what to check.")
            .Add(x => x.Actions, b => b.AddMarkupContent(0, "<button>Select all</button>"))
            .Add(x => x.ChildContent, b => { b.OpenComponent<OptionCard>(0); b.AddAttribute(1, nameof(OptionCard.Title), "A"); b.CloseComponent(); })
            .AddUnmatched("data-testid", "grp"));
        var group = cut.Find("[data-testid=grp]");
        group.GetAttribute("role").Should().Be("group");
        cut.Find("#" + group.GetAttribute("aria-labelledby")).TextContent.Should().Be("Checks");
        cut.Find(".ui-option-cards-actions button").TextContent.Should().Be("Select all");
        cut.Find(".ui-option-cards-description").TextContent.Should().Be("Choose what to check.");
        cut.FindAll(".ui-option-cards-grid .ui-option-card").Should().HaveCount(1);
    }

    [Fact]
    public void A_fact_row_shows_the_plain_value_and_keeps_the_technical_id_small_with_its_full_form_in_the_tooltip()
    {
        var cut = Render<FactRow>(p => p.Add(x => x.Label, "Specification catalog").Add(x => x.Value, "Revision 1 · imported 13.12.2026 13:44")
            .Add(x => x.Tooltip, "The catalog the dashboard uses.").Add(x => x.Secondary, "94416e7ddc53").Add(x => x.SecondaryTooltip, "Archive fingerprint 94416e7ddc535550")
            .AddUnmatched("data-testid", "row"));
        cut.Find("[data-testid=row] .ui-fact-row-label").TextContent.Should().Be("Specification catalog");
        var value = cut.Find(".ui-fact-row-value");
        (value.TextContent, value.GetAttribute("title")).Should().Be(("Revision 1 · imported 13.12.2026 13:44", "The catalog the dashboard uses."));
        var secondary = cut.Find(".ui-fact-row-secondary");
        (secondary.TextContent, secondary.GetAttribute("title")).Should().Be(("94416e7ddc53", "Archive fingerprint 94416e7ddc535550"));
    }

    [Fact]
    public void A_fact_row_without_a_technical_id_shows_none()
    {
        var cut = Render<FactRow>(p => p.Add(x => x.Label, "Checked").Add(x => x.Value, "now"));
        cut.FindAll(".ui-fact-row-secondary").Should().BeEmpty();
    }
}
