using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// «UI Template»: each kit component renders the semantics the standards ask for (Designsystemet roles, WCAG 2.2 AA): names for icon-only
/// controls, pressed/selected/checked state, headings, live regions, dialogs. A change that breaks one of these fails here, before a page
/// shows it. Run: dotnet test --filter Category=UiTemplate.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class UiKitComponentTests : BunitContext
{
    public UiKitComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    [Fact]
    public void Every_icon_has_a_24px_Aksel_drawing()
    {
        foreach (var name in Enum.GetValues<IconName>())
        {
            var svg = Render<Icon>(p => p.Add(i => i.Name, name)).Find("svg");
            svg.GetAttribute("viewBox").Should().Be("0 0 24 24", name.ToString());
            svg.QuerySelectorAll("path, circle, rect").Should().NotBeEmpty($"{name} has a drawing");
            svg.InnerHtml.Should().NotContainAny(["<script", "href", "onload"], "icon data is plain shapes");
        }
    }

    [Fact]
    public void An_icon_is_decorative_unless_it_is_given_a_name()
    {
        var plain = Render<Icon>(p => p.Add(i => i.Name, IconName.Checkmark)).Find("svg");
        plain.GetAttribute("aria-hidden").Should().Be("true");
        plain.HasAttribute("role").Should().BeFalse();

        var named = Render<Icon>(p => p.Add(i => i.Name, IconName.Checkmark).Add(i => i.Label, "Passed")).Find("svg");
        named.GetAttribute("role").Should().Be("img");
        named.GetAttribute("aria-label").Should().Be("Passed");
        named.HasAttribute("aria-hidden").Should().BeFalse();
    }

    [Fact]
    public void A_button_is_type_button_and_an_icon_only_button_has_a_name()
    {
        var button = Render<Button>(p => p.Add(b => b.Icon, IconName.Trash).Add(b => b.AriaLabel, "Delete")).Find("button");
        button.GetAttribute("type").Should().Be("button", "a kit button never submits a form by accident");
        button.GetAttribute("aria-label").Should().Be("Delete");
        button.ClassList.Should().Contain(["ui-btn", "ui-btn-secondary", "ui-btn-icon-only"]);
    }

    [Fact]
    public void A_busy_button_is_disabled_and_says_so()
    {
        var clicks = 0;
        var cut = Render<Button>(p => p.Add(b => b.Busy, true).Add(b => b.OnClick, () => clicks++).AddChildContent("Save"));
        var button = cut.Find("button");
        button.HasAttribute("disabled").Should().BeTrue();
        button.GetAttribute("aria-busy").Should().Be("true");
        clicks.Should().Be(0);
    }

    [Fact]
    public void A_button_with_a_link_is_an_anchor()
    {
        var a = Render<Button>(p => p.Add(b => b.Href, "/guide").Add(b => b.Target, "_blank").AddChildContent("Guide")).Find("a");
        a.GetAttribute("href").Should().Be("/guide");
        a.GetAttribute("rel").Should().Contain("noopener");
    }

    [Fact]
    public void A_tag_is_a_static_label_and_a_chip_is_a_control()
    {
        var tag = Render<Tag>(p => p.Add(t => t.Text, "Passed").Add(t => t.Color, UiColor.Success)).Find(".ui-tag");
        tag.TagName.Should().Be("SPAN");
        tag.ClassList.Should().Contain("ui-color-success");

        var selected = false;
        var cut = Render<Chip>(p => p.Add(c => c.Text, "Manual").Add(c => c.Selected, selected).Add(c => c.SelectedChanged, v => selected = v));
        var chip = cut.Find("button");
        chip.GetAttribute("aria-pressed").Should().Be("false");
        chip.Click();
        selected.Should().BeTrue();
    }

    [Fact]
    public void A_removable_chip_says_what_it_removes()
    {
        var removed = false;
        var chip = Render<Chip>(p => p.Add(c => c.Kind, ChipKind.Removable).Add(c => c.Text, "Module: M03").Add(c => c.OnRemove, () => removed = true)).Find("button");
        chip.GetAttribute("aria-label").Should().Be("Remove Module: M03");
        chip.HasAttribute("aria-pressed").Should().BeFalse();
        chip.Click();
        removed.Should().BeTrue();
    }

    [Fact]
    public void A_badge_count_has_a_screen_reader_label_and_caps_at_max()
    {
        var badge = Render<Badge>(p => p.Add(b => b.Count, 150).Add(b => b.Label, "150 findings")).Find(".ui-badge");
        badge.TextContent.Should().Contain("99+");
        badge.QuerySelector(".ui-visually-hidden")!.TextContent.Should().Be("150 findings");

        var dot = Render<Badge>(p => p.Add(b => b.Dot, true).Add(b => b.Label, "New")).Find(".ui-badge");
        dot.GetAttribute("role").Should().Be("img");
        dot.GetAttribute("aria-label").Should().Be("New");
    }

    [Fact]
    public void A_card_title_is_a_real_heading_that_names_the_card()
    {
        var cut = Render<Card>(p => p.Add(c => c.Title, "Testplan").Add(c => c.HeadingLevel, 3).Add(c => c.Id, "plan").AddChildContent("<p>Body</p>"));
        var card = cut.Find("section.ui-card");
        var heading = cut.Find("h3.ui-card-title");
        heading.Id.Should().Be("plan-title");
        card.GetAttribute("aria-labelledby").Should().Be("plan-title");
        cut.Find(".ui-card-body").TextContent.Should().Be("Body");
    }

    [Fact]
    public void A_card_without_a_title_has_no_header()
    {
        var cut = Render<Card>(p => p.AddChildContent("x"));
        cut.FindAll(".ui-card-header").Should().BeEmpty();
        cut.Find(".ui-card").HasAttribute("aria-labelledby").Should().BeFalse();
    }

    [Theory]
    [InlineData(AlertSeverity.Info, "status")]
    [InlineData(AlertSeverity.Success, "status")]
    [InlineData(AlertSeverity.Warning, "alert")]
    [InlineData(AlertSeverity.Danger, "alert")]
    public void An_alert_is_announced_by_severity_and_has_an_icon(AlertSeverity severity, string role)
    {
        var alert = Render<Alert>(p => p.Add(a => a.Severity, severity).AddChildContent("Message")).Find(".ui-alert");
        alert.GetAttribute("role").Should().Be(role);
        alert.QuerySelector("svg.ui-alert-icon").Should().NotBeNull("severity is never colour alone");

        Render<Alert>(p => p.Add(a => a.Severity, severity).Add(a => a.Live, false)).Find(".ui-alert").HasAttribute("role").Should().BeFalse();
    }

    [Fact]
    public void An_empty_state_has_an_icon_a_title_and_the_next_step()
    {
        var cut = Render<EmptyState>(p => p.Add(e => e.Title, "No testplans yet").Add(e => e.Message, "Create one.")
            .Add(e => e.Actions, (RenderFragment)(b => b.AddMarkupContent(0, "<a href='/new'>New</a>"))));
        cut.Find(".ui-empty-icon svg").GetAttribute("aria-hidden").Should().Be("true");
        cut.Find(".ui-empty-title").TextContent.Should().Be("No testplans yet");
        cut.Find(".ui-empty-actions a").GetAttribute("href").Should().Be("/new");
    }

    [Fact]
    public void Button_tabs_are_a_tablist_and_link_tabs_mark_the_current_page()
    {
        string? picked = null;
        var buttons = Render<Tabs>(p => p.Add(t => t.Label, "Views").Add(t => t.Selected, "a").Add(t => t.SelectedChanged, v => picked = v)
            .Add(t => t.Items, new Tabs.TabItem[] { new("a", "A"), new("b", "B", IconName.Tag, 4) }));
        buttons.Find("[role=tablist]").GetAttribute("aria-label").Should().Be("Views");
        buttons.FindAll("[role=tab]").Select(t => t.GetAttribute("aria-selected")).Should().Equal("true", "false");
        buttons.FindAll("[role=tab]")[1].Click();
        picked.Should().Be("b");

        var links = Render<Tabs>(p => p.Add(t => t.Label, "Views").Add(t => t.Selected, "b")
            .Add(t => t.Items, new Tabs.TabItem[] { new("a", "A", Href: "?tab=a"), new("b", "B", Href: "?tab=b") }));
        links.Find("nav").GetAttribute("aria-label").Should().Be("Views");
        links.FindAll("a").Select(a => a.GetAttribute("aria-current")).Should().Equal(null, "page");
    }

    [Fact]
    public void A_toggle_group_is_a_radio_group()
    {
        string? value = null;
        var cut = Render<ToggleGroup>(p => p.Add(t => t.Label, "Density").Add(t => t.Value, "a").Add(t => t.ValueChanged, v => value = v)
            .Add(t => t.Items, new ToggleGroup.ToggleItem[] { new("a", "Compact"), new("b", "Comfortable") }));
        cut.Find("[role=radiogroup]").GetAttribute("aria-label").Should().Be("Density");
        cut.FindAll("[role=radio]").Select(r => r.GetAttribute("aria-checked")).Should().Equal("true", "false");
        cut.FindAll("[role=radio]")[1].Click();
        value.Should().Be("b");
    }

    [Fact]
    public void A_switch_is_a_labelled_role_switch_with_its_description()
    {
        bool? changed = null;
        var cut = Render<Switch>(p => p.Add(s => s.Label, "Show technical content").Add(s => s.Description, "Adds API details.").Add(s => s.CheckedChanged, v => changed = v));
        var input = cut.Find("input[type=checkbox]");
        input.GetAttribute("role").Should().Be("switch");
        cut.Find("label").TextContent.Should().Contain("Show technical content");
        cut.Find($"#{input.GetAttribute("aria-describedby")}").TextContent.Should().Be("Adds API details.");
        input.Change(true);
        changed.Should().BeTrue();
    }

    [Fact]
    public void A_field_links_its_label_help_and_error()
    {
        var cut = Render<Field>(p => p.Add(f => f.For, "name").Add(f => f.Label, "Name").Add(f => f.Description, "Shown in reports.").Add(f => f.Error, "Required.")
            .AddChildContent("<input id='name' />"));
        cut.Find("label").GetAttribute("for").Should().Be("name");
        cut.Find("#name-desc").TextContent.Should().Be("Shown in reports.");
        cut.Find("#name-error").TextContent.Should().Contain("Required.");
        cut.Find("#name-error svg").Should().NotBeNull("an error is never colour alone");
        Field.DescribedBy("name", true, true).Should().Be("name-desc name-error");
    }

    [Fact]
    public void A_table_is_named_by_its_caption_and_scrolls_on_narrow_screens()
    {
        var cut = Render<Table>(p => p.Add(t => t.Caption, "Cases").Add(t => t.Zebra, true).AddChildContent("<tbody><tr><td>1</td></tr></tbody>"));
        cut.Find(".ui-table-wrap > table.ui-table.ui-table-zebra").Should().NotBeNull();
        cut.Find("caption").TextContent.Should().Be("Cases");
        cut.Find("table").ClassList.Should().NotContain("ui-table-stacked");
    }

    [Fact] // 2026-12-14 (Resilience overview): Stacked — rows become cards on a narrow screen, each cell labelled by its data-label.
    public void A_stacked_table_marks_itself_and_the_kit_styles_its_cells_by_their_column_name()
    {
        var cut = Render<Table>(p => p.Add(t => t.Caption, "Calls").Add(t => t.Stacked, true)
            .AddChildContent("<thead><tr><th>Timeout</th></tr></thead><tbody><tr><td data-label=\"Timeout\">2 s</td></tr></tbody>"));
        cut.Find(".ui-table-wrap > table.ui-table.ui-table-stacked").Should().NotBeNull();
        cut.Find("td").GetAttribute("data-label").Should().Be("Timeout");
        var css = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "wwwroot", "ui-kit.css"));
        css.Should().Contain(".ui-table-stacked td[data-label]::before").And.Contain("content: attr(data-label)");
        File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "Components", "UiGallery.razor")).Should().Contain("Stacked=\"true\"");
    }

    [Fact]
    public void A_tooltip_describes_its_trigger()
    {
        var cut = Render<Tooltip>(p => p.Add(t => t.Text, "Read from the ZIP.").Add(t => t.Focusable, true).AddChildContent("i"));
        var trigger = cut.Find(".ui-tooltip-trigger");
        trigger.GetAttribute("tabindex").Should().Be("0");
        var bubble = cut.Find($"#{trigger.GetAttribute("aria-describedby")}");
        bubble.GetAttribute("role").Should().Be("tooltip");
        bubble.TextContent.Should().Be("Read from the ZIP.");
    }

    [Fact]
    public void A_dialog_is_modal_named_by_its_title_and_closes_on_Escape()
    {
        var closed = 0;
        var cut = Render<Dialog>(p => p.Add(d => d.Title, "Export").Add(d => d.Description, "Where the file goes.").Add(d => d.OnClose, () => closed++).AddChildContent("body"));
        var dialog = cut.Find("[role=dialog]");
        dialog.GetAttribute("aria-modal").Should().Be("true");
        cut.Find($"#{dialog.GetAttribute("aria-labelledby")}").TextContent.Should().Be("Export");
        cut.Find($"#{dialog.GetAttribute("aria-describedby")}").TextContent.Should().Be("Where the file goes.");
        dialog.KeyDown("Escape");
        closed.Should().Be(1);
        cut.Find(".ui-dialog-close").GetAttribute("aria-label").Should().Be("Close");
    }

    [Fact]
    public void A_dialog_that_must_be_answered_ignores_Escape()
    {
        var closed = 0;
        var cut = Render<Dialog>(p => p.Add(d => d.Title, "Wait").Add(d => d.CanClose, false).Add(d => d.Alert, true).Add(d => d.OnClose, () => closed++));
        cut.Find("[role=alertdialog]").KeyDown("Escape");
        closed.Should().Be(0);
        cut.FindAll(".ui-dialog-close").Should().BeEmpty();
    }

    [Fact]
    public async Task Confirm_asks_in_the_kit_dialog_and_returns_the_answer()
    {
        var host = Render<ConfirmHost>();
        var confirm = Services.GetRequiredService<IConfirmService>();

        var yes = confirm.AskAsync(new ConfirmOptions("Delete the testplan?", "It cannot be undone.", "Delete", "Cancel", Danger: true));
        host.WaitForElement("[data-testid=ui-confirm]");
        host.Find("[role=alertdialog]").GetAttribute("aria-modal").Should().Be("true");
        host.Find("[data-testid=ui-confirm-message]").TextContent.Should().Be("It cannot be undone.");
        host.Find("[data-testid=ui-confirm-ok]").ClassList.Should().Contain("ui-color-danger");
        host.Find("[data-testid=ui-confirm-ok]").Click();
        (await yes).Should().BeTrue();
        host.WaitForAssertion(() => host.FindAll("[data-testid=ui-confirm]").Should().BeEmpty());

        var no = confirm.AskAsync(new ConfirmOptions("Leave?"));
        host.WaitForElement("[data-testid=ui-confirm]").KeyDown("Escape");
        (await no).Should().BeFalse("Escape is «no»");
        host.WaitForAssertion(() => host.FindAll("[data-testid=ui-confirm]").Should().BeEmpty());
    }

    [Fact]
    public async Task Confirm_without_a_host_is_never_a_silent_yes()
    {
        var confirm = new ConfirmService();
        (await confirm.AskAsync(new ConfirmOptions("Delete?"))).Should().BeFalse();
    }

    [Fact]
    public void Details_use_the_native_disclosure()
    {
        var cut = Render<Details>(p => p.Add(d => d.Summary, "What is checked").Add(d => d.Open, true).AddChildContent("x"));
        cut.Find("details").HasAttribute("open").Should().BeTrue();
        cut.Find("summary").TextContent.Should().Contain("What is checked");
    }

    /// <summary>The browser fires toggle for its render's own open-attribute change too. Details reports only a real change, with the element's
    /// real state; guessing «!Open» answered each echo with the opposite value and a bound parent flickered for ever (Pipeline Review › Flow).</summary>
    [Fact]
    public async Task Details_report_the_real_state_and_ignore_the_echo_of_their_own_render()
    {
        var reported = new List<bool>();
        var cut = Render<Details>(p => p.Add(d => d.Summary, "Flow").Add(d => d.Open, true)
            .Add(d => d.OpenChanged, EventCallback.Factory.Create<bool>(this, v => reported.Add(v))).AddChildContent("x"));
        var renders = cut.RenderCount;

        await cut.Find("details").TriggerEventAsync("ondetailstoggle", new DetailsToggleEventArgs { Open = true }); // echo: created open
        reported.Should().BeEmpty("the element is in the state the parent asked for");

        await cut.Find("details").TriggerEventAsync("ondetailstoggle", new DetailsToggleEventArgs { Open = false }); // the user closes it
        reported.Should().Equal(false);
        await cut.Find("details").TriggerEventAsync("ondetailstoggle", new DetailsToggleEventArgs { Open = false }); // a second event for the same state
        reported.Should().Equal([false, false], "a still-open parameter means the parent has not caught up; the real state is reported, never flipped");
        cut.RenderCount.Should().BeLessThanOrEqualTo(renders + 3, "one render per event, never a loop");
    }

    [Fact]
    public void A_spinner_announces_what_is_loading_and_a_skeleton_is_hidden()
    {
        var spinner = Render<Spinner>(p => p.Add(s => s.Label, "Reading testplans …"));
        spinner.Find("[role=status]").TextContent.Should().Contain("Reading testplans …");
        spinner.Find(".ui-spinner").GetAttribute("aria-hidden").Should().Be("true");
        Render<Skeleton>().Find(".ui-skeleton").GetAttribute("aria-hidden").Should().Be("true");
    }
}
