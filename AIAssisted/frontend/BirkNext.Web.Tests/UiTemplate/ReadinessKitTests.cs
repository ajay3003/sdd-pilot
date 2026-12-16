using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-13: the kit's readiness — <see cref="ReadinessReport"/>, <see cref="ReadinessCard"/>, <see cref="ReadinessPill"/> and
/// <see cref="PageTitleRow"/>. Every Verktøy page shows its readiness through these, so the four states, the tones, the one line, the
/// «what's missing» list and the «checked HH:mm · Check again» row are the same everywhere, and the pill and the card never disagree.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class ReadinessKitTests : BunitContext
{
    private static readonly DateTimeOffset Checked = new(2026, 12, 13, 14, 2, 0, TimeSpan.Zero);

    public ReadinessKitTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    private static ReadinessReport NotReady() => ReadinessReport.From(
        [new("No target URL", FixHref: "/admin/system-settings", FixLabel: "Configure target"), new("The engine is not available"), new("Only public pages", Blocking: false)],
        "Ready to run.", Checked, notReadyLine: "Cannot run yet: 2 things are missing.");

    // ── The report: the state follows the items, so nothing can contradict it ─────────────────────────────────────────────────────────

    [Fact]
    public void The_state_follows_the_items()
    {
        ReadinessReport.From([], "Ready to run", Checked).State.Should().Be(ToolReadinessState.Ready);
        ReadinessReport.From([new("Only public pages", Blocking: false)], "Ready to run", Checked).State.Should().Be(ToolReadinessState.ReadyWithLimits);
        ReadinessReport.From([new("Only public pages", Blocking: false), new("No target")], "Ready to run", Checked).State.Should().Be(ToolReadinessState.NotReady);
        ReadinessReport.Checking().State.Should().Be(ToolReadinessState.Checking);
    }

    [Fact]
    public void A_not_ready_report_never_says_ready_and_lists_blockers_first()
    {
        var report = NotReady();
        report.CanRun.Should().BeFalse();
        report.Line.Should().Be("Cannot run yet: 2 things are missing.");
        report.Items.Select(i => i.Blocking).Should().Equal(true, true, false);
        report.Missing.Should().HaveCount(2);
        report.Limits.Should().ContainSingle();
    }

    [Fact]
    public void The_default_lines_are_whole_sentences_and_say_the_reason()
    {
        ReadinessReport.From([new("No target URL")], "Ready to run", Checked).Line.Should().Be("No target URL.");
        ReadinessReport.From([new("Only public pages", Blocking: false)], "Ready to run", Checked).Line.Should().Be("Ready with limits: ready to run. Limit: Only public pages.",
            "a run with limits never reads as a bare «Ready», and the line (the pill's tooltip) names the limit");
        ReadinessReport.From([], "Ready to run", Checked).Line.Should().Be("Ready to run.");
    }

    [Theory]
    [InlineData(ToolReadinessState.Ready, UiColor.Success, IconName.CheckmarkCircleFill)]
    [InlineData(ToolReadinessState.ReadyWithLimits, UiColor.Warning, IconName.ExclamationmarkTriangleFill)]
    [InlineData(ToolReadinessState.NotReady, UiColor.Danger, IconName.XMarkOctagonFill)]
    [InlineData(ToolReadinessState.Checking, UiColor.Info, IconName.Hourglass)]
    public void Each_state_has_one_tone_and_one_icon(ToolReadinessState state, UiColor color, IconName icon)
    {
        ReadinessReport.ColorOf(state).Should().Be(color);
        ReadinessReport.IconOf(state).Should().Be(icon);
    }

    [Fact]
    public void Readiness_reads_as_the_kit_check_states_so_the_tones_match_CheckList_and_StatusSummary()
    {
        ReadinessReport.CheckStateOf(ToolReadinessState.Ready).Should().Be(CheckState.Passed);
        ReadinessReport.CheckStateOf(ToolReadinessState.ReadyWithLimits).Should().Be(CheckState.Warning);
        ReadinessReport.CheckStateOf(ToolReadinessState.NotReady).Should().Be(CheckState.Failed);
        foreach (var state in new[] { ToolReadinessState.Ready, ToolReadinessState.ReadyWithLimits, ToolReadinessState.NotReady })
        {
            ReadinessReport.ColorOf(state).Should().Be(CheckStateStyle.Color(ReadinessReport.CheckStateOf(state)));
            ReadinessReport.IconOf(state).Should().Be(CheckStateStyle.Icon(ReadinessReport.CheckStateOf(state)));
        }
    }

    [Fact]
    public void The_pill_text_names_the_state_and_counts_what_is_missing()
    {
        ReadinessReport.From([], "Ready", Checked).PillText.Should().Be("Readiness: Ready");
        ReadinessReport.From([new("x", Blocking: false)], "Ready", Checked).PillText.Should().Be("Readiness: Ready with limits");
        NotReady().PillText.Should().Be("Readiness: Not ready · 2 missing");
        ReadinessReport.Checking().PillText.Should().Be("Readiness: Checking…");
    }

    // ── The card ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_card_shows_the_state_the_line_the_time_and_check_again()
    {
        var checks = 0;
        var cut = Render<ReadinessCard>(p => p.Add(c => c.Report, NotReady()).Add(c => c.TestId, "x")
            .Add(c => c.OnCheckAgain, EventCallback.Factory.Create(this, () => checks++)));
        var card = cut.Find("[data-testid=x]");
        card.GetAttribute("data-state").Should().Be("NotReady");
        card.ClassList.Should().Contain("ui-color-danger", "the left edge and the icon carry the state's tone");
        card.GetAttribute("tabindex").Should().Be("-1", "the pill moves focus here");
        cut.Find("[data-testid=x-state]").TextContent.Should().Be("Not ready");
        cut.Find("[data-testid=x-line]").TextContent.Should().Be("Cannot run yet: 2 things are missing.");
        cut.Find("[data-testid=x-checked]").TextContent.Should().Be($"checked {Checked.ToLocalTime():HH:mm}");
        cut.Find("[data-testid=x-check-again]").Click();
        checks.Should().Be(1);
    }

    [Fact]
    public void Missing_items_are_folded_by_default_and_keep_their_fix_links_when_not_ready()
    {
        var cut = Render<ReadinessCard>(p => p.Add(c => c.Report, NotReady()).Add(c => c.TestId, "x"));
        cut.Find("details").HasAttribute("open").Should().BeFalse("the readiness line and pill already state what is missing");
        cut.Find("details").TriggerEvent("ondetailstoggle", new DetailsToggleEventArgs { Open = true });
        cut.Find("details").HasAttribute("open").Should().BeTrue("the person can expand the list when they need the fix");
        cut.Find("[data-testid=x-toggle]").TextContent.Should().Contain("What's missing (2)").And.Contain("Limits (1)");
        var items = cut.FindAll("[data-testid=x-items] li");
        items.Should().HaveCount(3);
        items[0].GetAttribute("data-blocking").Should().Be("true");
        items[2].GetAttribute("data-blocking").Should().Be("false");
        var fix = cut.Find("[data-testid=x-fix]");
        fix.GetAttribute("href").Should().Be("/admin/system-settings");
        fix.TextContent.Should().Be("Configure target");
    }

    [Fact]
    public void Limits_are_collapsed_and_a_ready_card_has_no_list()
    {
        var limited = Render<ReadinessCard>(p => p.Add(c => c.Report, ReadinessReport.From([new("Only public pages", Blocking: false)], "Ready", Checked)));
        limited.Find("details").HasAttribute("open").Should().BeFalse();
        var ready = Render<ReadinessCard>(p => p.Add(c => c.Report, ReadinessReport.From([], "Ready", Checked)));
        ready.FindAll("details").Should().BeEmpty();
        ready.Find("[data-ui-readiness]").ClassList.Should().Contain("ui-color-success");
    }

    [Fact]
    public void Check_again_is_disabled_while_checking_and_says_why()
    {
        var cut = Render<ReadinessCard>(p => p.Add(c => c.Report, ReadinessReport.Checking()).Add(c => c.TestId, "x")
            .Add(c => c.OnCheckAgain, EventCallback.Factory.Create(this, () => { })));
        var button = cut.Find("[data-testid=x-check-again]");
        button.HasAttribute("disabled").Should().BeTrue();
        button.GetAttribute("title").Should().Be("The check is running.");
        cut.FindAll("[data-testid=x-checked]").Should().BeEmpty("nothing was checked yet");
        cut.Find("[data-testid=x-state]").TextContent.Should().Be("Checking…");
    }

    [Fact]
    public void The_latest_saved_result_is_shown_with_its_link()
    {
        var cut = Render<ReadinessCard>(p => p.Add(c => c.Report, ReadinessReport.From([], "Ready", Checked)).Add(c => c.TestId, "x")
            .Add(c => c.Latest, "Run 2026-12-13 14:02 UTC · 3 findings").Add(c => c.LatestHref, "/runs/1"));
        cut.Find("[data-testid=x-latest]").TextContent.Should().Contain("Latest saved").And.Contain("Run 2026-12-13 14:02 UTC · 3 findings");
        cut.Find("[data-testid=x-latest-link]").GetAttribute("href").Should().Be("/runs/1");
        Render<ReadinessCard>(p => p.Add(c => c.Report, ReadinessReport.From([], "Ready", Checked)).Add(c => c.TestId, "y"))
            .FindAll("[data-testid=y-latest]").Should().BeEmpty("nothing saved: no «Latest saved» line");
    }

    [Fact]
    public void The_list_keeps_the_persons_choice_and_never_flips_on_the_echo()
    {
        var cut = Render<ReadinessCard>(p => p.Add(c => c.Report, NotReady()));
        cut.Find("details").TriggerEvent("ondetailstoggle", new DetailsToggleEventArgs { Open = true }); // echo of the open render
        cut.Find("details").HasAttribute("open").Should().BeTrue();
        cut.Find("details").TriggerEvent("ondetailstoggle", new DetailsToggleEventArgs { Open = false }); // the person closes it
        cut.Find("details").HasAttribute("open").Should().BeFalse();
        cut.Render(p => p.Add(c => c.Report, NotReady())); // a later render keeps the choice
        cut.Find("details").HasAttribute("open").Should().BeFalse();
    }

    [Fact]
    public void The_card_speaks_Norwegian_when_asked()
    {
        var cut = Render<ReadinessCard>(p => p.Add(c => c.Report, NotReady()).Add(c => c.Language, "nb").Add(c => c.TestId, "x")
            .Add(c => c.OnCheckAgain, EventCallback.Factory.Create(this, () => { })));
        cut.Find("[data-testid=x-state]").TextContent.Should().Be("Ikke klar");
        cut.Find("[data-testid=x-check-again]").TextContent.Should().Contain("Sjekk på nytt");
        cut.Find("[data-testid=x-toggle]").TextContent.Should().Contain("Dette mangler (2)");
    }

    // ── The pill ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_pill_has_the_cards_tone_icon_and_its_line_as_tooltip()
    {
        var report = NotReady();
        var cut = Render<ReadinessPill>(p => p.Add(c => c.Report, report).Add(c => c.TestId, "pill"));
        var pill = cut.Find("[data-testid=pill]");
        pill.TagName.Should().Be("BUTTON", "a click leads to the card");
        pill.ClassList.Should().Contain("ui-status-pill").And.Contain("ui-color-danger");
        pill.GetAttribute("title").Should().Be(report.Line);
        pill.GetAttribute("data-state").Should().Be("NotReady");
        pill.TextContent.Should().Contain("Readiness: Not ready · 2 missing");
        pill.QuerySelector("svg").Should().NotBeNull("an icon, not only a colour");
    }

    [Fact]
    public void The_pill_pulses_only_while_checking()
    {
        Render<ReadinessPill>(p => p.Add(c => c.Report, ReadinessReport.Checking())).Find("[data-ui-readiness-pill]").ClassList.Should().Contain("ui-status-pill-pulse");
        Render<ReadinessPill>(p => p.Add(c => c.Report, NotReady())).Find("[data-ui-readiness-pill]").ClassList.Should().NotContain("ui-status-pill-pulse");
    }

    [Fact]
    public void A_pill_click_runs_the_page_step_then_opens_and_reveals_the_card()
    {
        var anchor = new ReadinessAnchor();
        var limited = ReadinessReport.From([new("Only public pages", Blocking: false)], "Ready", Checked);
        var card = Render<ReadinessCard>(p => p.Add(c => c.Report, limited).Add(c => c.Anchor, anchor));
        card.Find("details").HasAttribute("open").Should().BeFalse();
        var steps = 0;
        var pill = Render<ReadinessPill>(p => p.Add(c => c.Report, limited).Add(c => c.Anchor, anchor).Add(c => c.TestId, "pill")
            .Add(c => c.OnClick, EventCallback.Factory.Create(this, () => steps++)));
        pill.Find("[data-testid=pill]").Click();
        steps.Should().Be(1, "the page shows the setup first (a tab, a result)");
        card.WaitForAssertion(() => card.Find("details").HasAttribute("open").Should().BeTrue("the pill opens the card when it is collapsed"));
    }

    [Fact]
    public async Task A_reveal_before_the_card_is_on_screen_waits_for_it()
    {
        var anchor = new ReadinessAnchor();
        await anchor.RevealAsync(); // e.g. the pill switched tab; the card renders after
        var card = Render<ReadinessCard>(p => p.Add(c => c.Report, ReadinessReport.From([new("x", Blocking: false)], "Ready", Checked)).Add(c => c.Anchor, anchor));
        card.WaitForAssertion(() => card.Find("details").HasAttribute("open").Should().BeTrue());
    }

    [Fact]
    public void The_title_row_keeps_the_heading_name_and_puts_the_status_beside_it()
    {
        var cut = Render<PageTitleRow>(p => p.Add(c => c.Title, "Pipeline Review").Add(c => c.HeadingClass, "pr-title")
            .Add(c => c.Status, (RenderFragment)(b => { b.OpenComponent<ReadinessPill>(0); b.AddAttribute(1, nameof(ReadinessPill.Report), NotReady()); b.CloseComponent(); })));
        var h1 = cut.Find("h1");
        h1.TextContent.Should().Be("Pipeline Review", "the status is outside the heading");
        h1.ClassList.Should().Contain("pr-title");
        cut.Find("[data-ui-page-status] [data-ui-readiness-pill]").Should().NotBeNull();
    }

    [Fact]
    public void The_gallery_shows_the_readiness_components()
    {
        var gallery = Render<UiGallery>();
        foreach (var name in new[] { "ReadinessCard", "ReadinessPill", "PageTitleRow" })
            gallery.FindAll($"[data-ui-component={name}]").Should().ContainSingle(name);
        gallery.FindAll("[data-ui-readiness]").Select(e => e.GetAttribute("data-state")).Should().Contain(["Ready", "ReadyWithLimits", "NotReady", "Checking"]);
    }
}
