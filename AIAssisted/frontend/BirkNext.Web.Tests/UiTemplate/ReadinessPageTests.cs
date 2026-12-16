using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-15 (user: «the same template for pages where readiness is checked»; AIAssisted/docs/ui-rules.md rule 0): the kit ReadinessPage. The
/// rules are built into it, so a page on it cannot break them: one pill and one card from the same report, setup above the action and results
/// after it, the action's disabled reason is the report's first blocker, and the purpose line keeps the text budget. This replaces the
/// PageLayoutOrderTests markers for the order of the slots on the migrated pages.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class ReadinessPageTests : BunitContext
{
    private static readonly DateTimeOffset Checked = new(2026, 12, 15, 9, 30, 0, TimeSpan.Zero);

    public ReadinessPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    private static ReadinessReport NotReady() => ReadinessReport.From([new("No target URL"), new("Only public pages", Blocking: false)], "Ready to run.", Checked);

    private static RenderFragment Text(string testId, string text) => b =>
    {
        b.OpenElement(0, "p");
        b.AddAttribute(1, "data-testid", testId);
        b.AddContent(2, text);
        b.CloseElement();
    };

    private IRenderedComponent<ReadinessPage> Page(ReadinessReport? report, Action<ComponentParameterCollectionBuilder<ReadinessPage>>? more = null) =>
        Render<ReadinessPage>(p =>
        {
            p.Add(x => x.Title, "Example review").Add(x => x.Report, report).Add(x => x.TestIdPrefix, "rp").Add(x => x.Purpose, "Checks the routes before a release.")
             .Add(x => x.GuideHref, "/user-guide#klarhet")
             .Add(x => x.Setup, Text("setup", "Scope"))
             .Add(x => x.Action, (RenderFragment<ReadinessActionContext>)(ctx => b =>
             {
                 b.OpenElement(0, "p");
                 b.AddAttribute(1, "data-testid", "action");
                 b.AddAttribute(2, "data-why", ctx.DisabledReason ?? "");
                 b.AddContent(3, "Run");
                 b.CloseElement();
             }))
             .Add(x => x.Results, Text("results", "Latest run"))
             .Add(x => x.Details, Text("details", "History"))
             .Add(x => x.Diagram, Text("diagram", "Diagram"));
            more?.Invoke(p);
        });

    // 2026-12-15 (ReadinessPage migration — remaining pages, part A): a workspace page keeps its stage navigation above the title, its old title
    // test id, and page notices between the purpose and the tabs.
    [Fact]
    public void Navigation_sits_above_the_title_notices_after_the_purpose_and_the_title_keeps_its_test_id()
    {
        var cut = Render<ReadinessPage>(p => p.Add(x => x.Title, "Testplaner").Add(x => x.TestIdPrefix, "rp").Add(x => x.Report, NotReady())
            .Add(x => x.TitleTestId, "twh-title").Add(x => x.Navigation, Text("nav", "Stages")).Add(x => x.Notices, Text("notice", "Read only")));
        cut.Find("[data-testid=twh-title]").TextContent.Should().Contain("Testplaner");
        var order = cut.FindAll("[data-testid=nav], [data-ui-page-title-row], [data-testid=notice], [data-ui-readiness]")
            .Select(e => e.GetAttribute("data-testid") ?? (e.HasAttribute("data-ui-page-title-row") ? "title" : "card")).ToList();
        order.Should().Equal("nav", "title", "notice", "rp-readiness-card");
    }

    [Fact]
    public void One_pill_and_one_card_from_the_same_report_and_the_slots_in_the_fixed_order()
    {
        var cut = Page(NotReady());
        cut.FindAll("[data-ui-readiness-pill]").Should().ContainSingle();
        cut.FindAll("[data-ui-readiness]").Should().ContainSingle();
        cut.Find("[data-testid=rp-readiness-pill]").GetAttribute("data-state").Should().Be(cut.Find("[data-testid=rp-readiness-card]").GetAttribute("data-state"), "the pill and the card read one report");
        cut.Find("[data-ui-page-title-row] [data-ui-readiness-pill]").Should().NotBeNull("the pill is in the title row");

        var order = cut.FindAll("[data-testid=setup], [data-ui-readiness], [data-testid=action], [data-testid=results], [data-testid=details], [data-testid=diagram]")
            .Select(e => e.GetAttribute("data-testid") ?? "card").ToList();
        order.Should().Equal("rp-readiness-card", "setup", "action", "results", "details", "diagram");
    }

    [Fact]
    public void The_action_is_closed_by_the_reports_first_blocker_and_open_when_it_can_run()
    {
        Page(NotReady()).Find("[data-testid=action]").GetAttribute("data-why").Should().Be("No target URL");
        Page(ReadinessReport.From([new("Only public pages", Blocking: false)], "Ready to run.", Checked), p => p.Add(x => x.ActionDisabledReason, null))
            .Find("[data-testid=action]").GetAttribute("data-why").Should().BeEmpty("Ready with limits can run");
        Page(ReadinessReport.From([], "Ready to run.", Checked), p => p.Add(x => x.ActionDisabledReason, "Waiting for git …"))
            .Find("[data-testid=action]").GetAttribute("data-why").Should().Be("Waiting for git …", "what only the action knows is said when nothing blocks");
    }

    [Fact]
    public void The_card_stands_on_one_tab_and_the_pill_stays_on_the_others()
    {
        var cut = Page(NotReady(), p => p.Add(x => x.ShowCard, false));
        cut.FindAll("[data-ui-readiness]").Should().BeEmpty();
        cut.FindAll("[data-ui-readiness-pill]").Should().ContainSingle();
    }

    [Fact]
    public void The_first_run_state_replaces_the_slots_and_no_report_shows_no_readiness()
    {
        var cut = Page(null, p => p.Add(x => x.Empty, Text("empty", "Nothing yet")));
        cut.Find("[data-testid=empty]");
        cut.FindAll("[data-testid=setup], [data-testid=action], [data-testid=results]").Should().BeEmpty();
        cut.FindAll("[data-ui-readiness-pill], [data-ui-readiness]").Should().BeEmpty();
    }

    [Fact]
    public void The_title_has_evidence_tags_and_the_purpose_line_has_the_guide_link()
    {
        var cut = Page(NotReady(), p => p.Add(x => x.Evidence, ["YARP"]).Add(x => x.Language, "nb"));
        cut.Find("h1").TextContent.Should().Be("Example review", "the product is never part of the title (rule 5)");
        cut.Find("[data-ui-evidence=YARP]").TextContent.Should().Contain("YARP");
        cut.Find("[data-testid=rp-lead]").TextContent.Should().Be("Checks the routes before a release.");
        var link = cut.Find("[data-testid=rp-guide-link]");
        link.GetAttribute("href").Should().Be("/user-guide#klarhet");
        link.GetAttribute("data-anchor").Should().Be("klarhet");
        link.TextContent.Should().Contain("Slik gjør du");
    }

#if DEBUG
    [Fact]
    public void A_purpose_over_the_text_budget_is_refused()
    {
        var purpose = string.Join(' ', Enumerable.Repeat("word", ReadinessPage.PurposeMaxWords + 1));
        var act = () => Render<ReadinessPage>(p => p.Add(x => x.Title, "Example").Add(x => x.Purpose, purpose));
        act.Should().Throw<InvalidOperationException>().WithMessage("*at most 15*");
    }

    /// <summary>G5 at render time: a disabled kit Button without a reason, and an icon-only one without a name, are reported (UiLint).</summary>
    [Fact]
    public void A_disabled_button_without_a_reason_is_reported()
    {
        var seen = new List<string>();
        void Listen(string rule, string _) { lock (seen) seen.Add(rule); }
        UiLint.Warning += Listen;
        try
        {
            Render<Button>(p => p.Add(x => x.Disabled, true).AddChildContent("Run"));
            Render<Button>(p => p.Add(x => x.Icon, IconName.Trash));
            var withReason = Render<Button>(p => p.Add(x => x.Disabled, true).Add(x => x.DisabledReason, "Choose a target first.").AddChildContent("Run"));
            withReason.Find("button").GetAttribute("title").Should().Be("Choose a target first.", "the reason is the disabled button's tooltip");
        }
        finally { UiLint.Warning -= Listen; }
        seen.Should().Contain("disabled-without-reason").And.Contain("icon-only-without-name");
    }
#endif
}
