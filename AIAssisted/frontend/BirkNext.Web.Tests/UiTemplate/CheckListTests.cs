using BirkNext.Ui;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>2026-12-13 (Diagnostics overhaul): the kit's CheckList, CheckRow and StatusSummary — markup that wraps or cuts instead of
/// overlapping, sentence-case status text from the caller, tooltips and accessible names.</summary>
[Trait("Category", "UiTemplate")]
public sealed class CheckListTests : BunitContext
{
    public CheckListTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    [Fact]
    public void A_check_row_has_name_value_and_status_cells_that_can_shrink()
    {
        var cut = Render<CheckList>(p => p.Add(x => x.Label, "Runtime services checks").AddChildContent<CheckRow>(r => r
            .Add(x => x.Label, "Imported files")
            .Add(x => x.LabelTooltip, "Files imported into this browser session")
            .Add(x => x.TechnicalId, "WorkspaceArtifactRepository")
            .Add(x => x.TechnicalIdTooltip, "Name in the code")
            .Add(x => x.Value, "0 artifacts loaded in browser/session state.")
            .Add(x => x.Detail, "Import a project to fill it.")
            .Add(x => x.Status, CheckState.Passed)
            .Add(x => x.StatusText, "Passed")
            .Add(x => x.StatusTooltip, "The check passed.")));

        var list = cut.Find("ul.ui-check-list");
        list.GetAttribute("role").Should().Be("list");
        list.GetAttribute("aria-label").Should().Be("Runtime services checks");
        var row = cut.Find("li.ui-check-row");
        row.GetAttribute("data-status").Should().Be("Passed");
        row.QuerySelector(".ui-check-row-label")!.TextContent.Should().Be("Imported files");
        row.QuerySelector(".ui-check-row-label")!.GetAttribute("title").Should().Be("Files imported into this browser session");
        row.QuerySelector("code.ui-check-row-id")!.TextContent.Should().Be("WorkspaceArtifactRepository");
        row.QuerySelector("code.ui-check-row-id")!.GetAttribute("title").Should().Be("Name in the code");
        row.QuerySelector(".ui-check-row-value-text")!.GetAttribute("title").Should().Be("0 artifacts loaded in browser/session state.");
        row.QuerySelector(".ui-check-row-detail")!.TextContent.Should().Be("Import a project to fill it.");
        var tag = row.QuerySelector(".ui-check-row-status .ui-tag")!;
        tag.TextContent.Trim().Should().Be("Passed");
        tag.GetAttribute("title").Should().Be("The check passed.");
        tag.ClassList.Should().Contain("ui-color-success");
        row.QuerySelector(".ui-check-row-more").Should().BeNull("a short value needs no «more»");
    }

    [Fact]
    public void A_long_value_is_cut_on_one_line_and_shown_whole_in_a_focusable_tooltip()
    {
        var value = new string('x', 120);
        var cut = Render<CheckRow>(p => p.Add(x => x.Label, "API base URL").Add(x => x.Value, value).Add(x => x.MoreLabel, "more")
            .Add(x => x.StatusText, "Passed").Add(x => x.Status, CheckState.Passed));

        cut.Find(".ui-check-row-value-text").GetAttribute("title").Should().Be(value);
        cut.Find(".ui-check-row-more .ui-tooltip-trigger").GetAttribute("tabindex").Should().Be("0");
        cut.Find(".ui-check-row-more [role=tooltip]").TextContent.Should().Be(value);
        cut.Find(".ui-check-row-more-label").TextContent.Should().Be("more");
    }

    [Theory]
    [InlineData(CheckState.Passed, "ui-color-success")]
    [InlineData(CheckState.Warning, "ui-color-warning")]
    [InlineData(CheckState.Failed, "ui-color-danger")]
    [InlineData(CheckState.Unavailable, "ui-color-neutral")]
    [InlineData(CheckState.NotRun, "ui-color-neutral")]
    [InlineData(CheckState.Info, "ui-color-neutral")]
    public void The_status_text_is_the_callers_and_only_warning_and_failed_are_problem_colours(CheckState state, string colour)
    {
        var cut = Render<CheckRow>(p => p.Add(x => x.Label, "x").Add(x => x.Status, state).Add(x => x.StatusText, "Not run"));
        var tag = cut.Find(".ui-check-row-status .ui-tag");
        tag.TextContent.Trim().Should().Be("Not run", "the kit adds no words; the caller writes sentence case");
        tag.ClassList.Should().Contain(colour);
    }

    [Fact]
    public void Worst_and_problem_follow_failed_warning_unavailable_passed()
    {
        CheckStateStyle.Worst([CheckState.Passed, CheckState.Unavailable, CheckState.Info]).Should().Be(CheckState.Unavailable);
        CheckStateStyle.Worst([CheckState.Passed, CheckState.Failed, CheckState.Warning]).Should().Be(CheckState.Failed);
        CheckStateStyle.Worst([CheckState.Info, CheckState.NotRun]).Should().Be(CheckState.NotRun);
        CheckStateStyle.Worst([]).Should().Be(CheckState.Info);
        CheckStateStyle.IsProblem(CheckState.Unavailable).Should().BeTrue();
        CheckStateStyle.IsProblem(CheckState.NotRun).Should().BeFalse();
    }

    [Fact]
    public void A_status_summary_announces_its_headline_and_lists_its_counts()
    {
        var cut = Render<StatusSummary>(p => p
            .Add(x => x.Headline, "3 unavailable — nothing failed")
            .Add(x => x.Status, CheckState.Unavailable)
            .Add(x => x.CountsLabel, "Counts")
            .Add(x => x.Counts, new List<StatusCount> { new("16 passed", CheckState.Passed), new("3 unavailable", CheckState.Unavailable, "Not a failure.", "u") })
            .Add(x => x.Note, "Generated 2026-12-13")
            .Add(x => x.Actions, b => b.AddMarkupContent(0, "<span data-testid=\"act\">Copy</span>")));

        var root = cut.Find(".ui-status-summary");
        root.GetAttribute("data-status").Should().Be("Unavailable");
        cut.Find(".ui-status-summary-headline").GetAttribute("role").Should().Be("status");
        cut.Find(".ui-status-summary-headline").TextContent.Should().Be("3 unavailable — nothing failed");
        cut.Find(".ui-status-summary-counts").GetAttribute("aria-label").Should().Be("Counts");
        cut.FindAll(".ui-status-summary-counts .ui-tag").Select(t => t.TextContent.Trim()).Should().Equal("16 passed", "3 unavailable");
        cut.Find("[data-testid=u]").GetAttribute("title").Should().Be("Not a failure.");
        cut.Find(".ui-status-summary-note").TextContent.Should().Be("Generated 2026-12-13");
        cut.Find(".ui-status-summary-actions [data-testid=act]").Should().NotBeNull();
        cut.Find(".ui-status-summary-icon").Should().NotBeNull();
    }
}
