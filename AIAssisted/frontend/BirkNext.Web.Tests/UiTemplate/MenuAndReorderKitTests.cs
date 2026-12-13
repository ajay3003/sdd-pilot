using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// «UI Template» (2026-12-13, Test Planning settings overhaul): the kit's MenuButton (WAI-ARIA menu button), ReorderList (one handle per row:
/// drag, arrow keys or a Move menu) and Details' Actions slot (controls next to the summary, outside it).
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class MenuAndReorderKitTests : BunitContext
{
    public MenuAndReorderKitTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    private static readonly IReadOnlyList<MenuButton.MenuItem> Items =
    [
        new("on", "All on", IconName.Eye, TestId: "on"),
        new("off", "All off", IconName.EyeSlash, Disabled: true, DisabledReason: "Every part is already off", TestId: "off"),
        new("reset", "Restore", TestId: "reset"),
    ];

    [Fact]
    public void MenuButton_is_a_menu_button_with_hidden_items_until_opened()
    {
        var cut = Render<MenuButton>(p => p.Add(m => m.Items, Items).Add(m => m.AriaLabel, "Charts: all on or all off"));
        var trigger = cut.Find("button.ui-menu-trigger");
        trigger.GetAttribute("aria-haspopup").Should().Be("menu");
        trigger.GetAttribute("aria-expanded").Should().Be("false");
        trigger.GetAttribute("aria-label").Should().Be("Charts: all on or all off", "an icon-only trigger has a name");
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeTrue();
        cut.FindAll("[role=menuitem]").Should().HaveCount(3, "the items stay in the page while closed");

        trigger.Click();
        cut.Find("button.ui-menu-trigger").GetAttribute("aria-expanded").Should().Be("true");
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeFalse();
        cut.Find("[role=menu]").GetAttribute("id").Should().Be(cut.Find("button.ui-menu-trigger").GetAttribute("aria-controls"));
    }

    [Fact]
    public void MenuButton_reports_the_chosen_key_closes_and_never_chooses_a_disabled_item()
    {
        string? chosen = null;
        var cut = Render<MenuButton>(p => p.Add(m => m.Items, Items).Add(m => m.AriaLabel, "More").Add(m => m.OnSelect, k => chosen = k));
        cut.Find("button.ui-menu-trigger").Click();

        var off = cut.Find("[data-testid=off]");
        off.GetAttribute("aria-disabled").Should().Be("true");
        off.GetAttribute("title").Should().Be("Every part is already off", "a disabled item says why");
        off.Click();
        chosen.Should().BeNull();

        cut.Find("[data-testid=on]").Click();
        chosen.Should().Be("on");
        cut.Find("button.ui-menu-trigger").GetAttribute("aria-expanded").Should().Be("false", "choosing closes the menu");
    }

    [Fact]
    public void MenuButton_keyboard_opens_moves_past_disabled_items_chooses_with_Enter_and_closes_with_Escape()
    {
        string? chosen = null;
        var cut = Render<MenuButton>(p => p.Add(m => m.Items, Items).Add(m => m.AriaLabel, "More").Add(m => m.OnSelect, k => chosen = k));
        var root = () => cut.Find(".ui-menu");

        root().KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        cut.Find("button.ui-menu-trigger").GetAttribute("aria-expanded").Should().Be("true", "Arrow Down opens");
        root().KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.Find("button.ui-menu-trigger").GetAttribute("aria-expanded").Should().Be("false", "Escape closes");

        root().KeyDown(new KeyboardEventArgs { Key = "ArrowDown" }); // focus: «All on»
        root().KeyDown(new KeyboardEventArgs { Key = "ArrowDown" }); // «All off» is disabled: skipped to «Restore»
        root().KeyDown(new KeyboardEventArgs { Key = "Enter" });
        chosen.Should().Be("reset");
    }

    [Fact]
    public void MenuButton_radio_items_say_which_one_is_chosen()
    {
        var cut = Render<MenuButton>(p => p.Add(m => m.Text, "Move").Add(m => m.Items,
            [new MenuButton.MenuItem("0", "After the key figures", Checked: true), new MenuButton.MenuItem("1", "At the bottom", Checked: false)]));
        cut.FindAll("[role=menuitemradio]").Select(i => i.GetAttribute("aria-checked")).Should().Equal("true", "false");
        cut.Find("button.ui-menu-trigger").TextContent.Should().Contain("Move");
    }

    private IRenderedComponent<ReorderList<string>> RenderList(List<string> items, bool norwegian = false)
    {
        // The same list object is the Items: the list re-renders itself after the move, showing what the caller now holds.
        return Render<ReorderList<string>>(p => p
            .Add(r => r.Items, items)
            .Add(r => r.ItemsChanged, (IReadOnlyList<string> v) => { var copy = v.ToList(); items.Clear(); items.AddRange(copy); })
            .Add(r => r.ItemKey, s => s).Add(r => r.ItemName, s => s)
            .Add(r => r.Label, "Order of the top row").Add(r => r.Norwegian, norwegian)
            .Add(r => r.HandleTestId, "handle").Add(r => r.AnnouncementTestId, "announce")
            .Add(r => r.ItemTemplate, (RenderFragment<string>)(s => b => b.AddContent(0, s))));
    }

    private static List<string> Rows(IRenderedComponent<ReorderList<string>> cut) => [.. cut.FindAll(".ui-reorder-item").Select(li => li.GetAttribute("data-key")!)];

    [Fact]
    public void ReorderList_has_one_named_handle_per_row_and_no_arrow_buttons()
    {
        var cut = RenderList(["A", "B", "C"]);
        cut.Find("ol").GetAttribute("aria-label").Should().Be("Order of the top row");
        cut.FindAll("[data-testid=handle]").Select(h => h.GetAttribute("aria-label")).Should().Equal("Move «A», position 1 of 3", "Move «B», position 2 of 3", "Move «C», position 3 of 3");
        cut.FindAll(".ui-reorder-item").Should().OnlyContain(li => li.GetAttribute("draggable") == "true");
        cut.Markup.Should().NotContain("↑").And.NotContain("↓", "no arrow characters: the kit's icons only");
        cut.FindAll("[data-testid=handle] svg").Should().HaveCount(3, "the handle is the kit's icon");
    }

    [Fact]
    public void ReorderList_moves_a_row_with_the_arrow_keys_Home_and_End_and_announces_it()
    {
        var items = new List<string> { "A", "B", "C", "D" };
        var cut = RenderList(items);

        cut.FindAll(".ui-reorder-handle")[2].KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        Rows(cut).Should().Equal("A", "C", "B", "D");
        cut.Find("[data-testid=announce]").TextContent.Should().Be("«C»: position 2 of 4.");
        cut.Find("[data-testid=announce]").GetAttribute("aria-live").Should().Be("polite");

        cut.FindAll(".ui-reorder-handle")[1].KeyDown(new KeyboardEventArgs { Key = "End" });
        Rows(cut).Should().Equal("A", "B", "D", "C");
        cut.FindAll(".ui-reorder-handle")[3].KeyDown(new KeyboardEventArgs { Key = "Home" });
        Rows(cut).Should().Equal("C", "A", "B", "D");
        cut.FindAll(".ui-reorder-handle")[0].KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        Rows(cut).Should().Equal(new[] { "C", "A", "B", "D" }, "the top row cannot move further up");
    }

    [Fact]
    public void ReorderList_moves_with_the_Move_menu_whose_impossible_moves_say_why()
    {
        var items = new List<string> { "A", "B", "C" };
        var cut = RenderList(items);
        var first = cut.FindAll(".ui-reorder-item")[0];
        first.QuerySelector("[data-testid=ui-reorder-up]")!.GetAttribute("aria-disabled").Should().Be("true");
        first.QuerySelector("[data-testid=ui-reorder-up]")!.GetAttribute("title").Should().Be("Already at the top");

        cut.FindAll(".ui-reorder-item")[0].QuerySelector("[data-testid=ui-reorder-bottom]")!.Click();
        Rows(cut).Should().Equal("B", "C", "A");
        cut.FindAll(".ui-reorder-item")[2].QuerySelector("[data-testid=ui-reorder-up]")!.Click();
        Rows(cut).Should().Equal("B", "A", "C");
    }

    [Fact]
    public void ReorderList_moves_a_dragged_row_to_where_it_is_dropped()
    {
        var items = new List<string> { "A", "B", "C" };
        var cut = RenderList(items);
        cut.FindAll(".ui-reorder-item")[0].DragStart();
        cut.FindAll(".ui-reorder-item")[2].Drop();
        Rows(cut).Should().Equal("B", "C", "A");
    }

    [Fact]
    public void ReorderList_speaks_Norwegian_when_asked()
    {
        var cut = RenderList(["Testgrunnlag", "Testtilfeller"], norwegian: true);
        cut.FindAll("[data-testid=handle]")[0].GetAttribute("aria-label").Should().Be("Flytt «Testgrunnlag», nummer 1 av 2");
        cut.FindAll(".ui-reorder-handle")[1].KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        cut.Find("[data-testid=announce]").TextContent.Should().Be("«Testtilfeller» er nå nummer 1 av 2.");
    }

    [Fact]
    public void Details_actions_sit_next_to_the_summary_outside_it_and_carry_the_attributes_on_the_wrapper()
    {
        var cut = Render<Details>(p => p.Add(d => d.Summary, "Charts").Add(d => d.Open, false)
            .Add(d => d.Actions, (RenderFragment)(b => { b.OpenElement(0, "span"); b.AddAttribute(1, "data-testid", "act"); b.CloseElement(); }))
            .AddUnmatched("data-testid", "group"));
        var wrapper = cut.Find("[data-testid=group]");
        wrapper.ClassList.Should().Contain("ui-details-wrap");
        wrapper.QuerySelector("details summary [data-testid=act]").Should().BeNull("a control inside <summary> would also toggle the group");
        wrapper.QuerySelector(".ui-details-actions [data-testid=act]").Should().NotBeNull();
        wrapper.QuerySelector("details")!.HasAttribute("open").Should().BeFalse("the actions are visible while the group is closed");

        var plain = Render<Details>(p => p.Add(d => d.Summary, "Plain").AddUnmatched("data-testid", "plain"));
        plain.Find("[data-testid=plain]").TagName.Should().Be("DETAILS", "without Actions the attributes stay on <details>");
    }
}
