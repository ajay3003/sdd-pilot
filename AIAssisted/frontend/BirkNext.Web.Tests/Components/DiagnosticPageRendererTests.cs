using BirkNext.Ui;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-13 (Diagnostics overhaul): the shared Diagnostics page is a kit StatusSummary (headline from the counts), full-width kit Details
/// groups (open only with a problem) and kit CheckRows. Updated deliberately from the old table/pill markup (tr.diag-row, .ss-health-sev,
/// «Overall Status», «Checks Executed»).
/// </summary>
public class DiagnosticPageRendererTests : BunitContext
{
    public DiagnosticPageRendererTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static SettingsItemDto Item(string name, SystemSettingsStatus status, string value = "v", string? recommendation = null,
        DiagnosticInfoKind kind = DiagnosticInfoKind.NotEvaluated, string? technicalId = null) =>
        new() { Name = name, Value = value, Status = status, Recommendation = recommendation, InfoKind = kind, TechnicalId = technicalId };

    private IRenderedComponent<DiagnosticPageRenderer> RenderPage(StatusSummaryDto? summary, params SettingsSectionDto[] sections) =>
        Render<DiagnosticPageRenderer>(p => p
            .Add(x => x.Title, "Diagnostics")
            .Add(x => x.HasRun, true)
            .Add(x => x.ShowRunArea, false)
            .Add(x => x.Summary, summary)
            .Add(x => x.Sections, sections.ToList()));

    [Fact]
    public void RendersOwnedCardTitleAndDescriptionStructure()
    {
        var cut = Render<DiagnosticPageRenderer>(parameters => parameters
            .Add(p => p.Title, "Environment Diagnostics")
            .Add(p => p.Description, "A diagnostic description."));

        cut.Find("section.settings-card").GetAttribute("aria-labelledby")
            .Should().Be("diagnostic-page-environment-diagnostics");
        cut.Find("h2.settings-card-title").TextContent.Should().Be("Environment Diagnostics");
        cut.Find("p.settings-card-note").TextContent.Should().Be("A diagnostic description.");
    }

    /// <summary>2026-12-13 layout rule: with ContentAfterStatus the status and sections that explain the action render first, the action after.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContentAfterStatus_puts_the_action_after_the_sections_that_explain_it(bool after)
    {
        var cut = Render<DiagnosticPageRenderer>(parameters => parameters
            .Add(p => p.Title, "Maintenance")
            .Add(p => p.HasRun, true)
            .Add(p => p.ShowRunArea, false)
            .Add(p => p.ContentAfterStatus, after)
            .Add(p => p.Sections, new List<SettingsSectionDto>
            {
                new() { Title = "Maintenance", Status = SystemSettingsStatus.Pass, Items = [Item("Reset capability", SystemSettingsStatus.Pass, "Allowed")] }
            })
            .AddChildContent("<button data-testid=\"reset-open\">Reset data…</button>"));

        var section = cut.Markup.IndexOf("Reset capability", StringComparison.Ordinal);
        var action = cut.Markup.IndexOf("data-testid=\"reset-open\"", StringComparison.Ordinal);
        section.Should().BeGreaterThan(0);
        action.Should().BeGreaterThan(0);
        (action > section).Should().Be(after);
        cut.FindAll("[data-testid=reset-open]").Should().ContainSingle("the action renders once either way");
    }

    [Fact]
    public void RendersNotRunState()
    {
        var cut = Render<DiagnosticPageRenderer>(parameters => parameters
            .Add(p => p.Title, "Runtime Diagnostics")
            .Add(p => p.HasRun, false));

        cut.Find("[data-testid=diag-headline]").TextContent.Should().Be("Not run yet");
        cut.Markup.Should().Contain("Diagnostics have not been executed yet.");
        cut.FindAll("[data-testid=diag-group]").Should().BeEmpty();
    }

    [Theory]
    [InlineData(16, 0, 0, 3, 18, "3 unavailable — nothing failed", CheckState.Unavailable)] // the screenshot: never «Warning» with 0 warnings
    [InlineData(16, 0, 0, 0, 2, "All 16 checks passed", CheckState.Passed)]
    [InlineData(1, 0, 0, 0, 0, "The check passed", CheckState.Passed)]
    [InlineData(4, 1, 0, 2, 0, "1 warning, 2 unavailable — nothing failed", CheckState.Warning)]
    [InlineData(4, 2, 2, 0, 0, "2 failed, 2 warnings", CheckState.Failed)]
    [InlineData(0, 0, 0, 0, 5, "Nothing to check yet — 5 not checked", CheckState.Info)]
    [InlineData(0, 0, 0, 0, 0, "No checks returned", CheckState.Info)]
    public void The_headline_is_computed_from_the_counts_and_never_contradicts_them(int pass, int warn, int fail, int unavailable, int info, string headline, CheckState state)
    {
        var summary = new StatusSummaryDto { PassCount = pass, WarningCount = warn, FailCount = fail, UnavailableCount = unavailable, InfoCount = info,
            OverallStatus = SystemSettingsStatus.Warning }; // the old OverallStatus (Warning for unavailable) is ignored on purpose

        var cut = RenderPage(summary, new SettingsSectionDto { Title = "A", Items = [Item("x", SystemSettingsStatus.Pass)] });

        cut.Find("[data-testid=diag-headline]").TextContent.Should().Be(headline);
        cut.Find("[data-testid=diag-summary]").GetAttribute("data-status").Should().Be(state.ToString());
        if (warn == 0) cut.Find("[data-testid=diag-summary]").TextContent.Should().NotContainEquivalentOf("warning");
        if (info > 0) cut.Find("[data-testid=diag-info-count]").TextContent.Should().Be($"{info} not checked");
    }

    [Fact]
    public void Count_tags_are_sentence_case_and_only_what_is_there()
    {
        var cut = RenderPage(new StatusSummaryDto { PassCount = 16, UnavailableCount = 3, InfoCount = 18 },
            new SettingsSectionDto { Title = "A", Items = [Item("x", SystemSettingsStatus.Pass)] });

        var tags = cut.FindAll("[data-testid=diag-summary] .ui-status-summary-counts .ui-tag").Select(t => t.TextContent.Trim()).ToList();
        tags.Should().Equal("19 checks run", "16 passed", "0 failed", "3 unavailable", "18 not checked");
        cut.FindAll("[data-testid=diag-warning-count]").Should().BeEmpty();
    }

    [Fact]
    public void Groups_with_a_problem_are_open_and_healthy_groups_closed_with_a_one_line_summary()
    {
        var cut = RenderPage(null,
            new SettingsSectionDto { Title = "Healthy", Items = [Item("a", SystemSettingsStatus.Pass), Item("b", SystemSettingsStatus.Info, kind: DiagnosticInfoKind.NotRun)] },
            new SettingsSectionDto { Title = "Broken", Items = [Item("c", SystemSettingsStatus.Fail), Item("d", SystemSettingsStatus.Pass)] },
            new SettingsSectionDto { Title = "Missing", Items = [Item("e", SystemSettingsStatus.Unavailable)] });

        var groups = cut.FindAll("[data-testid=diag-group]");
        groups.Select(g => g.GetAttribute("data-group")).Should().Equal("Healthy", "Broken", "Missing");
        groups[0].HasAttribute("open").Should().BeFalse("a healthy group starts closed");
        groups[1].HasAttribute("open").Should().BeTrue("a failed check opens its group");
        groups[2].HasAttribute("open").Should().BeTrue("an unavailable check opens its group");
        groups[0].QuerySelector(".diag-group-line")!.TextContent.Should().Be("1 passed · 1 not checked");
        groups[1].QuerySelector(".diag-group-line")!.TextContent.Should().Be("1 failed · 1 passed");
        cut.Find("[data-testid=diag-headline]").TextContent.Should().Be("1 failed, 1 unavailable", "without a Summary the counts come from the rows");
    }

    [Fact]
    public void Rows_are_kit_check_rows_with_sentence_case_status_and_info_kinds()
    {
        var cut = RenderPage(null, new SettingsSectionDto
        {
            Title = "Status Matrix",
            Items =
            [
                Item("Pass", SystemSettingsStatus.Pass),
                Item("Warn", SystemSettingsStatus.Warning, recommendation: "Review migrations"),
                Item("Fail", SystemSettingsStatus.Fail),
                Item("Gone", SystemSettingsStatus.Unavailable),
                Item("Evaluated?", SystemSettingsStatus.Info),
                Item("Ran?", SystemSettingsStatus.Info, kind: DiagnosticInfoKind.NotRun),
                Item("Selected project", SystemSettingsStatus.Info, "None selected", kind: DiagnosticInfoKind.Empty),
            ]
        });

        var rows = cut.FindAll("[data-testid=diag-row]");
        rows.Should().HaveCount(7);
        rows.Select(r => r.QuerySelector(".ui-check-row-status")!.TextContent.Trim())
            .Should().Equal("Passed", "Warning", "Failed", "Unavailable", "Not evaluated", "Not run", "Info");
        cut.Markup.Should().NotContain("NOT EVALUATED").And.NotContain("PASS<");
        rows[1].QuerySelector(".ui-check-row-detail")!.TextContent.Should().Be("Review migrations");
        rows[6].QuerySelector(".ui-check-row-status .ui-tag")!.GetAttribute("title").Should().Contain("not a check");
    }

    [Fact]
    public void A_technical_name_is_shown_under_the_plain_label_and_a_long_value_keeps_its_full_text()
    {
        var longValue = "https://localhost:5000/a/very/long/path/that/must/remain/inside/its/value/cell/and/never/run/over";
        var cut = RenderPage(null, new SettingsSectionDto
        {
            Title = "Runtime services",
            Items = [Item("Imported files", SystemSettingsStatus.Pass, longValue, technicalId: "WorkspaceArtifactRepository")]
        });

        var row = cut.Find("[data-testid=diag-row]");
        row.QuerySelector(".ui-check-row-label")!.TextContent.Should().Be("Imported files");
        row.QuerySelector("code.ui-check-row-id")!.TextContent.Should().Be("WorkspaceArtifactRepository");
        row.QuerySelector(".ui-check-row-value-text")!.GetAttribute("title").Should().Be(longValue);
        row.QuerySelector(".ui-check-row-more [role=tooltip]")!.TextContent.Should().Be(longValue);
    }

    [Fact]
    public void A_single_section_named_like_the_page_renders_without_a_group()
    {
        var cut = Render<DiagnosticPageRenderer>(parameters => parameters
            .Add(p => p.Title, "Documentation Health")
            .Add(p => p.HasRun, true)
            .Add(p => p.Sections, new List<SettingsSectionDto>
            {
                new()
                {
                    Title = "Documentation Health",
                    Description = "Documentation navigation and cross-link health",
                    Items = [Item("Documentation Health", SystemSettingsStatus.Pass, "No issues detected")]
                }
            }));

        cut.FindAll("h2.settings-card-title").Should().ContainSingle();
        cut.FindAll("[data-testid=diag-group]").Should().BeEmpty();
        cut.Find(".diag-section-description").TextContent.Should().Be("Documentation navigation and cross-link health");
        cut.FindAll("[data-testid=diag-row]").Should().ContainSingle();
    }

    [Fact]
    public void RendersEmptySection()
    {
        var cut = RenderPage(null, new SettingsSectionDto { Title = "Workspace", Items = [] });

        cut.Find("[data-testid=diag-group]").HasAttribute("open").Should().BeTrue("an empty group says so openly");
        cut.Markup.Should().Contain("No diagnostics returned for this section.");
    }

    [Fact]
    public void Summary_actions_sit_in_the_summary()
    {
        var cut = Render<DiagnosticPageRenderer>(p => p
            .Add(x => x.Title, "Runtime Diagnostics")
            .Add(x => x.HasRun, true)
            .Add(x => x.ShowRunArea, false)
            .Add(x => x.SummaryActions, b => b.AddMarkupContent(0, "<button data-testid=\"export\">Export diagnostics</button>")));

        cut.Find("[data-testid=diag-summary] .ui-status-summary-actions [data-testid=export]").Should().NotBeNull();
    }
}
