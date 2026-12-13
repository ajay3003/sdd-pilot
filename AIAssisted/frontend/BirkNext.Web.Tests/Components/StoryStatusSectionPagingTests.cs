using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using Bunit;
using FluentAssertions;
using S = BirkNext.Web.Services.StoryOverviewPresentation;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-13 (user: «Brukerhistorier section should not be longer than this. Use pagination …»): the shared section on Manual Testing's
/// «Testoversikt» and Technical Testing's «Teknisk testoversikt» shows 10 rows per page with the kit Pagination; page 1 holds what needs
/// attention (S.Order); search and status chips with counts narrow it and go back to page 1; one line per row with the full text in tooltips;
/// the results are the kit StatusBar; plain Norwegian when nothing matches.
/// </summary>
public sealed class StoryStatusSectionPagingTests : BunitContext
{
    private const string Path = "AutorisasjonService/specs/001-translate-source-english/spec.md";

    public StoryStatusSectionPagingTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static S.Row R(string id, S.Tone tone = S.Tone.Neutral, StoryChangeKind? change = null, string? priority = null, S.Results? results = null,
        int uncovered = 0, string title = "Tittel") =>
        new S.Row($"{Path}#{id}", id, $"{title} {id}", Path, "AutorisasjonService", UserStoryTaskStatus.InProgress, uncovered + (results is null ? 0 : 1),
            results is null ? 0 : 1, results, change, tone)
        { Priority = priority, Uncovered = [.. Enumerable.Range(0, uncovered).Select(i => $"{id}-s{i}")], Cases = [] };

    private static IReadOnlyList<S.Row> Many(int n) => [.. S.Order(Enumerable.Range(1, n).Select(i => R("US" + i, results: new S.Results(1, 0, 0, 0))))];

    private IRenderedComponent<StoryStatusSection> Section(IReadOnlyList<S.Row> rows, S.Board board = S.Board.Manual, OverviewStoryComparison? comparison = null) =>
        Render<StoryStatusSection>(p => p.Add(x => x.Rows, rows).Add(x => x.Board, board).Add(x => x.ProjectKey, "p").Add(x => x.Comparison, comparison));

    private static string[] Shown(IRenderedComponent<StoryStatusSection> cut) => [.. cut.FindAll("[data-testid=sto-row]").Select(r => r.GetAttribute("data-story")!)];

    [Theory]
    [InlineData(S.Board.Manual, "manual")]
    [InlineData(S.Board.Technical, "technical")]
    public void Ten_rows_per_page_with_the_kit_pagination_on_both_boards(S.Board board, string name)
    {
        StoryStatusSection.PageSize.Should().Be(10);
        var cut = Section(Many(23), board);
        cut.Find("[data-testid=sto]").GetAttribute("data-board").Should().Be(name);
        Shown(cut).Should().Equal(Enumerable.Range(1, 10).Select(i => "US" + i));
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Be("Viser 1–10 av 23 brukerhistorier · side 1 av 3");
        cut.Find("[data-testid=sto-pg-prev]").HasAttribute("disabled").Should().BeTrue("page 1 has no previous page");

        cut.Find("[data-testid=sto-pg-next]").Click();
        Shown(cut).Should().Equal(Enumerable.Range(11, 10).Select(i => "US" + i));
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Be("Viser 11–20 av 23 brukerhistorier · side 2 av 3");
        cut.Find("[data-testid=sto-pg-next]").Click();
        Shown(cut).Should().Equal("US21", "US22", "US23");
        cut.Find("[data-testid=sto-pg-next]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=sto-pg-prev]").Click();
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().StartWith("Viser 11–20 av 23");
    }

    [Fact]
    public void Ten_or_fewer_rows_have_no_pager()
    {
        var cut = Section(Many(10));
        Shown(cut).Should().HaveCount(10);
        cut.FindAll("[data-testid=sto-pg-pager]").Should().BeEmpty();
    }

    [Fact]
    public void Attention_first_completed_and_untested_then_regressed_then_follow_up_then_by_priority_and_removed_last()
    {
        var passed = new S.Results(2, 0, 0, 0);
        var rows = new[]
        {
            R("US1", S.Tone.Green, StoryChangeKind.Unchanged, "P3", passed),
            R("US2", S.Tone.Neutral, StoryChangeKind.Removed),
            R("US3", S.Tone.Red, StoryChangeKind.Unchanged, "P2", new S.Results(0, 1, 0, 0)),
            R("US4", S.Tone.Amber, StoryChangeKind.Regressed, "P3", passed),
            R("US5", S.Tone.Red, StoryChangeKind.CompletedNow, "P2", uncovered: 2),
            R("US6", S.Tone.Neutral, StoryChangeKind.Unchanged, "P1"),
            R("US7", S.Tone.Neutral, StoryChangeKind.Unchanged),
            R("US8", S.Tone.Green, StoryChangeKind.CompletedNow, "P1", passed),
            R("US9", S.Tone.Amber, StoryChangeKind.CompletedNow, "P3", passed, uncovered: 1),
            R("US10", S.Tone.Red, StoryChangeKind.Unchanged, "P1", new S.Results(0, 1, 0, 0)),
        };
        S.Order(rows).Select(r => r.StoryId).Should().Equal(
            "US5", "US9",   // completed since the previous import and not tested yet («Test nå»): P2 before P3
            "US4",          // regressed
            "US10", "US3",  // «Må følges opp» (red): P1 before P2
            "US6", "US8", "US1", "US7", // the rest by priority (P1, then the verdict: neutral before green; P3; none last)
            "US2");         // removed from the specification
        S.Order(rows.Reverse()).Select(r => r.StoryId).Should().Equal(S.Order(rows).Select(r => r.StoryId), "stable whatever the input order");
        S.AttentionRank(R("US8", S.Tone.Green, StoryChangeKind.CompletedNow, "P1", passed)).Should().Be(3, "completed and passed with every scenario covered is not news");
        S.PriorityRank("P1").Should().BeLessThan(S.PriorityRank("P2"));
        S.PriorityRank(null).Should().Be(int.MaxValue);
    }

    [Fact]
    public void Status_chips_have_counts_filter_the_rows_and_search_narrows_the_counts()
    {
        var rows = S.Order(
        [
            R("US1", S.Tone.Red, results: new S.Results(0, 1, 0, 0)),
            R("US2", uncovered: 2),
            R("US3", results: new S.Results(0, 0, 0, 1)),
            R("US4", S.Tone.Green, results: new S.Results(1, 0, 0, 0)),
            R("US11", S.Tone.Red, results: new S.Results(1, 1, 0, 0), title: "Rapporter"),
        ]).ToList();
        var cut = Section(rows);
        Dictionary<string, string?> Counts() => cut.FindAll("[data-testid=sto-filter]").ToDictionary(c => c.GetAttribute("data-filter")!, c => c.GetAttribute("aria-label"));
        Counts().Should().BeEquivalentTo(new Dictionary<string, string?>
        {
            ["All"] = "Alle (5)", ["NeedsTest"] = "Trenger test (2)", ["Failed"] = "Feilet (2)", ["FollowUp"] = "Må følges opp (2)",
        });
        cut.Find("[data-testid=sto-filter][data-filter=All]").GetAttribute("aria-pressed").Should().Be("true", "«Alle» by default");
        cut.FindAll("[data-testid=sto-filter]").Should().OnlyContain(c => !string.IsNullOrEmpty(c.GetAttribute("title")), "every chip says what it shows");

        cut.Find("[data-testid=sto-filter][data-filter=Failed]").Click();
        Shown(cut).Should().BeEquivalentTo("US1", "US11");
        cut.Find("[data-testid=sto-filter][data-filter=NeedsTest]").Click();
        Shown(cut).Should().BeEquivalentTo("US2", "US3");

        cut.Find("[data-testid=sto-filter][data-filter=All]").Click();
        cut.Find("[data-testid=sto-search]").Input("rapport");
        Shown(cut).Should().Equal("US11");
        Counts()["Failed"].Should().Be("Feilet (1)", "the counts follow the search");
        cut.Find("[data-testid=sto-search]").Input("us1");
        Shown(cut).Should().BeEquivalentTo("US1", "US11");
        cut.Find("[data-testid=sto-summary] .ui-statusbar-track").GetAttribute("aria-label").Should()
            .Be("Til sammen for 2 brukerhistorier: Bestått 1 · Feilet 2 · Blokkert 0 · Ikke kjørt 0 · Uten testtilfelle 0", "the summary bar is the shown set");
    }

    [Fact]
    public void Filters_search_only_changed_and_a_new_selection_go_back_to_page_1()
    {
        var comparison = new OverviewStoryComparison { Available = true };
        var rows = Many(25).Select((r, i) => r with { Change = i % 2 == 0 ? StoryChangeKind.Progressing : StoryChangeKind.Unchanged }).ToList();
        var cut = Section(rows, comparison: comparison);
        void ToPage2() { cut.Find("[data-testid=sto-pg-next]").Click(); cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Contain("side 2"); }

        ToPage2();
        cut.Find("[data-testid=sto-filter][data-filter=All]").Click();
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Contain("side 1 av 3", "a filter goes to page 1");

        ToPage2();
        cut.Find("[data-testid=sto-search]").Input("US");
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Contain("side 1 av 3", "a search goes to page 1");

        ToPage2();
        cut.Find("[data-testid=sto-only-changed]").Click();
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Be("Viser 1–10 av 13 brukerhistorier · side 1 av 2", "«Bare endret» goes to page 1");
        cut.Find("[data-testid=sto-only-changed]").Click();

        ToPage2();
        cut.Render(p => p.Add(x => x.Rows, Many(30)));
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Be("Viser 1–10 av 30 brukerhistorier · side 1 av 3", "another selection starts on page 1");

        ToPage2();
        cut.Render(p => p.Add(x => x.Rows, Many(30).ToList()));
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().Contain("side 2", "the same rows rebuilt by the host keep the page");
    }

    [Fact]
    public void Long_titles_and_the_specification_chip_are_short_with_the_full_text_in_the_tooltip()
    {
        var title = "Som saksbehandler vil jeg se alle autorisasjoner for en barnehage gruppert etter type og dato";
        var cut = Section([R("US1", title: title, uncovered: 1)]);
        var open = cut.Find("[data-testid=sto-row] [data-testid=sto-open]");
        open.QuerySelector("[data-testid=sto-title]")!.ClassList.Should().Contain("sto-title", "cut with an ellipsis (CSS) on one line");
        open.GetAttribute("title").Should().StartWith($"US1 {title} US1 — ").And.Contain("Finn og forstå");
        var spec = cut.Find("[data-testid=sto-row] [data-testid=sto-spec]");
        spec.TextContent.Should().Be("001-translate-source-english", "the short chip: the feature folder");
        spec.GetAttribute("title").Should().Be($"AutorisasjonService · AutorisasjonService / 001-translate-source-english — {Path}", "nothing is lost: module, name and path");
        cut.Find("[data-testid=sto-row] [data-testid=sto-bar] .ui-statusbar-track").GetAttribute("title").Should().Be("Bestått 0 · Feilet 0 · Blokkert 0 · Ikke kjørt 0 · Uten testtilfelle 1 av 1 scenario");
        cut.Find("[data-testid=sto-row] [data-testid=sto-bar] .ui-statusbar-caption").TextContent.Should().Be("ikke testet");
    }

    [Fact]
    public void Nothing_matching_says_so_in_plain_Norwegian_and_Vis_alle_brings_the_rows_back()
    {
        var cut = Section(Many(12));
        cut.Find("[data-testid=sto-search]").Input("finnes ikke");
        cut.FindAll("[data-testid=sto-row]").Should().BeEmpty();
        cut.FindAll("[data-testid=sto-pg-pager]").Should().BeEmpty();
        var empty = cut.Find("[data-testid=sto-none-match]");
        empty.TextContent.Should().Contain("Ingen brukerhistorier passer").And.Contain("Ingen brukerhistorie passer søket «finnes ikke». Endre søket eller velg «Vis alle».");
        cut.Find("[data-testid=sto-reset]").Click();
        Shown(cut).Should().HaveCount(10);
        cut.Find("[data-testid=sto-pg-page]").TextContent.Should().StartWith("Viser 1–10 av 12");

        cut.Find("[data-testid=sto-filter][data-filter=Failed]").Click();
        cut.Find("[data-testid=sto-none-match]").TextContent.Should().Contain("filteret «Feilet»");
    }

    /// <summary>
    /// 2026-12-13 (user: «grey thick line under Søk på id eller tittel»): the summary stands before the search and filters, starts with a plain
    /// caption, and — while no test case has a result — is only that caption («ingen scenarioer testet ennå»), not a mostly hatched band.
    /// </summary>
    [Fact]
    public void Summary_before_the_filters_is_a_plain_caption_while_nothing_is_tested()
    {
        var rows = S.Order([R("US1", uncovered: 9), R("US2", uncovered: 7), R("US3", results: new S.Results(0, 0, 0, 1))]).ToList();
        var cut = Section(rows);
        var summary = cut.Find("[data-testid=sto-summary]");
        summary.GetAttribute("data-tested").Should().Be("false");
        cut.Find("[data-testid=sto-summary] .ui-statusbar-heading").TextContent.Should()
            .Be("Til sammen for 3 brukerhistorier: 1 testtilfelle ikke kjørt · 16 scenarioer uten testtilfelle — ingen scenarioer testet ennå.");
        summary.QuerySelectorAll(".ui-statusbar-track, .ui-statusbar-legend").Should().BeEmpty("nothing has a result yet: the caption says it, no bar");
        var order = cut.FindAll("[data-testid=sto-summary], [data-testid=sto-tools], [data-testid=sto-table]").Select(e => e.GetAttribute("data-testid")).ToList();
        order.Should().Equal(["sto-summary", "sto-tools", "sto-table"], "the summary comes before the search and filters, the list after them");
    }

    [Fact]
    public void Summary_has_a_caption_and_a_thin_bar_with_legend_once_a_case_has_a_result_and_follows_the_filters()
    {
        var rows = S.Order([R("US1", S.Tone.Red, results: new S.Results(1, 2, 0, 0)), R("US2", results: new S.Results(3, 0, 1, 0), uncovered: 1), R("US3", uncovered: 2)]).ToList();
        var cut = Section(rows);
        cut.Find("[data-testid=sto-summary]").GetAttribute("data-tested").Should().Be("true");
        cut.Find("[data-testid=sto-summary] .ui-statusbar-heading").TextContent.Should()
            .Be("Til sammen for 3 brukerhistorier: 7 testtilfeller (4 bestått, 2 feilet, 1 blokkert) · 3 scenarioer uten testtilfelle.");
        cut.Find("[data-testid=sto-summary] .ui-statusbar-track").GetAttribute("aria-label").Should()
            .Be("Til sammen for 3 brukerhistorier: Bestått 4 · Feilet 2 · Blokkert 1 · Ikke kjørt 0 · Uten testtilfelle 3");
        cut.FindAll("[data-testid=sto-summary] .ui-statusbar-key").Should().HaveCount(5, "the legend names every status with its count");

        cut.Find("[data-testid=sto-filter][data-filter=NeedsTest]").Click();
        var shown = Shown(cut);
        cut.Find("[data-testid=sto-summary] .ui-statusbar-heading").TextContent.Should().StartWith($"Til sammen for {shown.Length} {(shown.Length == 1 ? "brukerhistorie" : "brukerhistorier")}:",
            "the summary is the shown set");
    }

    [Fact]
    public void Summary_caption_reads_one_story_and_nothing_to_count()
    {
        S.SummaryCaption([R("US1", results: new S.Results(2, 0, 0, 0))]).Should().Be("Til sammen for 1 brukerhistorie: 2 testtilfeller bestått.");
        S.SummaryCaption([R("US1")]).Should().Be("Til sammen for 1 brukerhistorie: ingen testtilfeller eller scenarioer uten testtilfelle.");
        S.SummaryCaption([R("US1", uncovered: 1)]).Should().Be("Til sammen for 1 brukerhistorie: 1 scenario uten testtilfelle — ingen scenarioer testet ennå.");
        S.AnyTested([R("US1", results: new S.Results(0, 0, 0, 3))]).Should().BeFalse("«ikke kjørt» is not a result");
        S.AnyTested([R("US1", results: new S.Results(0, 0, 1, 3))]).Should().BeTrue();
    }
}
