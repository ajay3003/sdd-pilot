using System.Text.RegularExpressions;
using BirkNext.MarkdownDiagnostics;
using BirkNext.Web.Components.Admin;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 (user: «This page needs an overhaul like System Diagnostics»): System Settings › Explorer Text Coverage in the Diagnostics layout —
/// one headline computed from the counts, honest states (nothing missing with render not checked is a pass with a named limit, never «Partial»
/// or red; missing fails), the «Needs attention» filter by default, pagination, plain labels, groups open only with a problem (and the
/// person's choice kept across a rerun), the real-project rows and kit-only markup.
/// </summary>
public sealed class ExplorerTextCoveragePanelTests : BunitContext
{
    public ExplorerTextCoveragePanelTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static ExplorerCoverageBlock Shown(int line, bool structured = true, string preview = "A requirement") =>
        new($"b{line}", line, line, "ListItem", new string('a', 64), preview,
            structured ? CoverageClassification.RepresentedStructurally : CoverageClassification.RepresentedDirectly,
            structured ? "p-1" : "Explorer source notes (full source text)", "Construction-time source ranges link this block to explicit structured projection provenance.",
            null, CoverageEvidenceStatus.Present, CoverageEvidenceStatus.Present, CoverageEvidenceStatus.Present, CoverageEvidenceStatus.Present,
            CoverageEvidenceStatus.NotVerified, "RenderedComponentEvidenceNotExercised", structured ? ["p-1"] : []);

    private static ExplorerCoverageBlock Missing(int line, string preview = "Rollback procedure") =>
        new($"m{line}", line, line, "Paragraph", new string('b', 64), preview, CoverageClassification.Missing, null,
            "No construction-time structured projection provenance or direct source-note destination accounts for this block.", null,
            CoverageEvidenceStatus.Present, CoverageEvidenceStatus.Present, CoverageEvidenceStatus.Absent, CoverageEvidenceStatus.Absent,
            CoverageEvidenceStatus.NotVerified, "ProjectionEvidenceMissing");

    private static ExplorerCoverageBlock Ignored(int line) =>
        new($"i{line}", line, line, "TableSeparator", new string('c', 64), "| --- | --- |", CoverageClassification.IntentionallyIgnored, null,
            "Decorative table and horizontal separators do not carry domain content.", "markdown.decorative-separator",
            CoverageEvidenceStatus.Present, CoverageEvidenceStatus.NotApplicable, CoverageEvidenceStatus.NotApplicable, CoverageEvidenceStatus.NotApplicable,
            CoverageEvidenceStatus.NotApplicable);

    private static ExplorerCoverageBlock Unsupported(int line) =>
        new($"u{line}", line, line, "FencedCodeLine", new string('d', 64), "var x = 1;", CoverageClassification.Unsupported, null,
            "Task Explorer does not parse fenced code as task evidence.", "tasks.fenced-code-not-modeled",
            CoverageEvidenceStatus.Present, CoverageEvidenceStatus.Present, CoverageEvidenceStatus.NotApplicable, CoverageEvidenceStatus.NotApplicable,
            CoverageEvidenceStatus.NotApplicable, "UnsupportedConstruct");

    private static ExplorerCoverageDocument Doc(string role, string name, params ExplorerCoverageBlock[] blocks)
    {
        var d = new ExplorerCoverageDocument(role, name, blocks.Length,
            blocks.Count(b => b.Classification == CoverageClassification.RepresentedDirectly),
            blocks.Count(b => b.Classification == CoverageClassification.RepresentedStructurally),
            blocks.Count(b => b.Classification == CoverageClassification.IntentionallyIgnored),
            blocks.Count(b => b.Classification == CoverageClassification.Unsupported),
            blocks.Count(b => b.Classification == CoverageClassification.Missing),
            DiagnosticStatus.Pass, blocks);
        return d with { Status = ExplorerCoverageAssessment.Status(d) };
    }

    /// <summary>Five healthy files, one per role (as the built-in samples), with ignored and unsupported blocks in two of them.</summary>
    private static ExplorerCoverageRun Healthy() => Run(
        Doc("Specification", "requirements.md", Shown(1), Shown(2), Ignored(3)),
        Doc("Constitution", "governance.md", Shown(1), Shown(2, structured: false)),
        Doc("Plan", "delivery-plan.md", Shown(1)),
        Doc("Tasks", "work-items.md", Shown(1), Unsupported(2)),
        Doc("Data Model", "domain.md", Shown(1)));

    private static ExplorerCoverageRun Run(params ExplorerCoverageDocument[] docs) =>
        new(Guid.Parse("00000000-0000-0000-0000-000000000001"), DateTimeOffset.Parse("2026-12-14T10:00:00Z"), DateTimeOffset.Parse("2026-12-14T10:00:02Z"),
            ExplorerCoverageAssessment.Status(docs), docs);

    private IRenderedComponent<ExplorerTextCoveragePanel> Panel(ExplorerCoverageRun? run, bool running = false, IReadOnlyList<string>? files = null, string? error = null) =>
        Render<ExplorerTextCoveragePanel>(p => p.Add(x => x.Run, run).Add(x => x.IsRunning, running).Add(x => x.Error, error)
            .Add(x => x.CurrentProjectFiles, files ?? []));

    [Fact]
    public void The_headline_is_computed_from_the_counts()
    {
        var cut = Panel(Healthy());

        cut.Find("[data-testid=etc-headline]").TextContent.Should()
            .Be("5 Explorer roles checked · 9 blocks · nothing missing · 1 not supported · render not checked (no browser evidence)");
        cut.Find("[data-testid=etc-count-files]").TextContent.Trim().Should().Be("5 files");
        cut.Find("[data-testid=etc-count-missing]").TextContent.Trim().Should().Be("0 missing");
        cut.Find("[data-testid=etc-count-unsupported]").TextContent.Trim().Should().Be("1 not supported");
        cut.Find("[data-testid=etc-count-ignored]").TextContent.Trim().Should().Be("1 ignored");
        cut.Find("[data-testid=etc-count-render-not-checked]").TextContent.Trim().Should().Be("7 render not checked");
    }

    [Fact]
    public void Nothing_missing_with_render_not_checked_is_a_pass_with_a_named_limit_never_partial_or_red()
    {
        var cut = Panel(Healthy());

        cut.Find("[data-testid=etc-summary]").GetAttribute("data-status").Should().Be("Passed");
        cut.Find("[data-testid=etc-headline]").TextContent.Should().Contain("render not checked (no browser evidence)", "the limit is named");
        var groups = cut.FindAll("[data-testid=etc-group]");
        groups.Should().HaveCount(5);
        groups.Should().OnlyContain(g => g.GetAttribute("data-status") == "Passed");
        cut.FindAll("[data-testid=etc-group-status]").Select(t => t.TextContent.Trim()).Should().OnlyContain(t => t == "Passed with limits");
        cut.FindAll("[data-testid=etc-group-status]")[0].GetAttribute("title").Should().Contain("Render not checked: no browser evidence for 2 blocks");
        Regex.IsMatch(Visible(cut), @"\bPartial\b").Should().BeFalse("«Partial» said nothing was partial");
        cut.Markup.Should().NotContain("ui-color-danger");
    }

    [Fact]
    public void Missing_blocks_fail_the_file_and_the_headline_and_open_the_group()
    {
        var cut = Panel(Run(Doc("Plan", "delivery-plan.md", Shown(1), Missing(4)), Doc("Tasks", "work-items.md", Shown(1))));

        cut.Find("[data-testid=etc-headline]").TextContent.Should().StartWith("1 block missing in 1 file · 2 Explorer roles checked · 3 blocks");
        cut.Find("[data-testid=etc-summary]").GetAttribute("data-status").Should().Be("Failed");
        cut.Find("[data-testid=etc-count-missing]").GetAttribute("data-status").Should().Be("Failed");
        var failed = cut.Find("[data-testid=etc-group][data-file='delivery-plan.md']");
        failed.GetAttribute("data-status").Should().Be("Failed");
        failed.HasAttribute("open").Should().BeTrue("a file with a problem opens by itself");
        cut.Find("[data-testid=etc-group][data-file='work-items.md']").HasAttribute("open").Should().BeFalse("a healthy file stays closed");
        cut.FindAll("[data-testid=etc-group][data-file='work-items.md'] [data-testid=etc-block]").Should().BeEmpty("a closed group renders no rows");
    }

    [Fact]
    public void The_default_filter_is_needs_attention()
    {
        var cut = Panel(Run(Doc("Tasks", "work-items.md", Shown(1), Unsupported(2), Ignored(3), Missing(4))));

        cut.Find("[data-testid=coverage-classification-filter] option[selected]").GetAttribute("value").Should().Be(ExplorerTextCoveragePresentation.FilterAttention);
        var rows = cut.FindAll("[data-testid=etc-block]");
        rows.Select(r => r.GetAttribute("data-classification")).Should().BeEquivalentTo(["Missing", "Unsupported", "IntentionallyIgnored"]);
        rows[0].GetAttribute("data-classification").Should().Be("Missing", "problems are listed first");

        cut.Find("[data-testid=coverage-classification-filter]").Change(ExplorerTextCoveragePresentation.FilterAll);
        cut.FindAll("[data-testid=etc-block]").Should().HaveCount(4);
    }

    [Fact]
    public void A_healthy_file_says_nothing_needs_attention_and_offers_show_all_blocks()
    {
        var cut = Panel(Run(Doc("Plan", "delivery-plan.md", Shown(1), Shown(2))));
        cut.Find("details[data-testid=etc-group]").TriggerEvent("ondetailstoggle", new BirkNext.Ui.DetailsToggleEventArgs { Open = true });

        cut.Find("[data-testid=etc-empty]").TextContent.Should().Contain("No block in this file is in «Needs attention»");
        cut.Find("[data-testid=etc-show-all]").Click();
        cut.FindAll("[data-testid=etc-block]").Should().HaveCount(2);
    }

    [Fact]
    public void Long_lists_are_paginated()
    {
        var blocks = Enumerable.Range(1, 60).Select(i => Missing(i, $"Missing line {i}")).ToArray();
        var cut = Panel(Run(Doc("Plan", "delivery-plan.md", blocks)));

        cut.FindAll("[data-testid=etc-block]").Should().HaveCount(ExplorerTextCoveragePresentation.BlockPageSize);
        cut.Find("[data-testid=etc-blocks-page]").TextContent.Should().Contain("1–25 of 60 blocks");
        cut.Find("[data-testid=etc-blocks-next]").Click();
        cut.Find("[data-testid=etc-blocks-page]").TextContent.Should().Contain("26–50 of 60 blocks");
        cut.FindAll("[data-testid=etc-block]")[0].QuerySelector(".etc-lines")!.TextContent.Should().Be("26");
    }

    [Fact]
    public void Search_finds_blocks_by_text_and_line()
    {
        var cut = Panel(Run(Doc("Plan", "delivery-plan.md", Missing(4, "Rollback procedure"), Missing(9, "Operations note"))));

        cut.Find("[data-testid=etc-search]").Input("rollback");
        cut.FindAll("[data-testid=etc-block]").Select(r => r.QuerySelector(".etc-preview-text")!.TextContent).Should().Equal("Rollback procedure");
        cut.Find("[data-testid=etc-search]").Input("9");
        cut.FindAll("[data-testid=etc-block]").Select(r => r.QuerySelector(".etc-preview-text")!.TextContent).Should().Equal("Operations note");
    }

    [Fact]
    public void Labels_are_plain_words_and_raw_names_are_only_in_tooltips_and_technical_details()
    {
        var cut = Panel(Run(Doc("Tasks", "work-items.md", Shown(1), Shown(2, structured: false), Unsupported(3), Ignored(4), Missing(5))));
        cut.Find("[data-testid=coverage-classification-filter]").Change(ExplorerTextCoveragePresentation.FilterAll);

        var labels = cut.FindAll("[data-testid=etc-block-label]");
        labels.Select(l => l.TextContent.Trim()).Should().BeEquivalentTo(
            ["Missing (no place in the Explorer)", "Not supported (code block in a tasks file)", "Ignored (separator line)", "Shown as structure", "Shown as is"]);
        labels.Should().OnlyContain(l => !Regex.IsMatch(l.TextContent, "Represented|IntentionallyIgnored|NotVerified"));
        labels.Single(l => l.TextContent.Contains("Shown as structure")).GetAttribute("title").Should().EndWith("(RepresentedStructurally)");

        var stages = cut.Find("tr[data-source-block-id=b1] [data-testid=etc-block-stages]");
        stages.QuerySelectorAll("li.ui-stage").Select(s => s.GetAttribute("data-state")).Should().Equal("Done", "Done", "Done", "Done", "NotChecked");
        stages.QuerySelector("li[data-stage=shown] svg")!.GetAttribute("aria-label").Should().Be("Shown in browser: not checked — no browser evidence");
        cut.Find("tr[data-source-block-id=b2] li[data-stage=shown] svg").GetAttribute("aria-label").Should().Contain("no block-level identity");

        // Hashes and long reasons are in the row's collapsed technical details, not in the visible cells.
        var row = cut.Find("tr[data-source-block-id=b1]");
        row.QuerySelector("details.etc-block-tech")!.HasAttribute("open").Should().BeFalse();
        row.QuerySelector("details.etc-block-tech")!.TextContent.Should().Contain(new string('a', 64)).And.Contain("RenderedComponentEvidenceNotExercised");
        row.QuerySelector(".etc-preview-text")!.TextContent.Should().NotContain(new string('a', 64));
    }

    [Fact]
    public void Groups_open_only_with_problems_and_the_persons_choice_survives_a_rerun()
    {
        var run = Run(Doc("Plan", "delivery-plan.md", Missing(4)), Doc("Tasks", "work-items.md", Shown(1)));
        var cut = Panel(run);
        cut.Find("details[data-file='work-items.md']").HasAttribute("open").Should().BeFalse();

        cut.Find("details[data-file='work-items.md']").TriggerEvent("ondetailstoggle", new BirkNext.Ui.DetailsToggleEventArgs { Open = true });
        cut.Find("details[data-file='delivery-plan.md']").TriggerEvent("ondetailstoggle", new BirkNext.Ui.DetailsToggleEventArgs { Open = false });
        cut.Render(p => p.Add(x => x.Run, run with { RunId = Guid.NewGuid() }));

        cut.Find("details[data-file='work-items.md']").HasAttribute("open").Should().BeTrue("the person opened it");
        cut.Find("details[data-file='delivery-plan.md']").HasAttribute("open").Should().BeFalse("the person closed it");
    }

    [Fact]
    public void A_rerun_keeps_the_shown_results_and_the_run_button_says_why_it_is_disabled()
    {
        var cut = Panel(Healthy(), running: true);

        cut.Find("[data-testid=etc-headline]").TextContent.Should().StartWith("5 Explorer roles checked", "the earlier results stay while the rerun is busy");
        cut.FindAll("[data-testid=etc-group]").Should().HaveCount(5);
        var run = cut.Find("[data-testid=etc-run]");
        run.HasAttribute("disabled").Should().BeTrue();
        run.GetAttribute("title").Should().Contain("A check is running");
    }

    [Fact]
    public void Before_the_first_run_nothing_pretends_to_be_a_result()
    {
        var cut = Panel(null);

        cut.Find("[data-testid=etc-headline]").TextContent.Should().Be("Not run yet");
        cut.Find("[data-testid=etc-summary]").GetAttribute("data-status").Should().Be("NotRun");
        cut.FindAll("[data-testid=etc-group]").Should().BeEmpty();
        cut.Find("[data-testid=etc-run]").GetAttribute("title").Should().Be(ExplorerTextCoveragePresentation.RunTooltip);
        Panel(null, running: true).Find("[data-testid=etc-headline]").TextContent.Should().Be("Checking the Explorer documents…");
    }

    [Fact]
    public void Real_projects_say_what_to_do_instead_of_a_raw_not_run()
    {
        var cut = Panel(Healthy() with { RealFixtureNote = "No configured acceptance ZIP was available; generated fixtures were checked." },
            files: ["spec.md", "plan.md"]);

        var zip = cut.Find("[data-testid=etc-project][data-project=acceptance-zip]");
        zip.QuerySelector(".ui-check-row-value-text")!.TextContent.Should().Be("Not configured: only the built-in samples were checked.");
        zip.QuerySelector(".ui-check-row-detail")!.TextContent.Should().Contain("ProjectCompatibility:AcceptanceArchivePath").And.Contain(@"AIAssisted\testdata\M2LB.zip");
        zip.QuerySelector(".ui-check-row-status")!.TextContent.Trim().Should().Be("Not run");
        Visible(cut).Should().NotContain("NotRun");

        var current = cut.Find("[data-testid=etc-project][data-project=current-project]");
        current.QuerySelector(".ui-check-row-value-text")!.TextContent.Should().Contain("2 Explorer documents imported: spec.md, plan.md");
        current.QuerySelector("[data-testid=etc-current-project-action]")!.TextContent.Should().Contain("Check the current project");
    }

    [Fact]
    public void Without_an_imported_project_the_fix_is_to_import_one()
    {
        var cut = Panel(null);

        var current = cut.Find("[data-testid=etc-project][data-project=current-project]");
        current.QuerySelector(".ui-check-row-value-text")!.TextContent.Should().Be("No project is imported in this browser session.");
        current.QuerySelector("[data-testid=etc-current-project-action]")!.GetAttribute("href").Should().Be("project-import");
    }

    [Fact]
    public void A_checked_current_project_is_its_own_group_and_row()
    {
        var current = Doc("Plan", "plan.md", Shown(1), Missing(2)) with { SourceOrigin = ExplorerCoverageOrigins.CurrentProject };
        var run = Run(Doc("Plan", "delivery-plan.md", Shown(1)), current) with
        {
            CurrentProjectStatus = DiagnosticStatus.Fail, CurrentProjectNote = "Checked 1 document of the current project.",
        };
        var cut = Panel(run, files: ["plan.md"]);

        var row = cut.Find("[data-testid=etc-project][data-project=current-project]");
        row.GetAttribute("data-status").Should().Be("Failed");
        row.QuerySelector(".ui-check-row-value-text")!.TextContent.Should().StartWith("1 file · 2 blocks · 1 missing");
        cut.Find("[data-testid=etc-origin][data-origin=CurrentProject]").QuerySelectorAll("[data-testid=etc-group]").Should().ContainSingle();
        cut.FindAll("[data-testid=etc-origin]").First().GetAttribute("data-origin").Should().Be("CurrentProject", "the current project is listed first");
        cut.Find("[data-testid=etc-headline]").TextContent.Should().Contain("2 files in 1 Explorer role checked");
    }

    [Fact]
    public void The_page_uses_kit_components_only()
    {
        var cut = Panel(Run(Doc("Tasks", "work-items.md", Shown(1), Unsupported(2), Ignored(3), Missing(4))), files: ["tasks.md"]);

        cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Contains("ui-btn"));
        cut.FindAll("table").Should().OnlyContain(t => t.ClassList.Contains("ui-table") && t.ClassList.Contains("ui-table-compact"));
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon"));
        cut.Markup.EnumerateRunes().Where(r => r.Value is (>= 0x2190 and <= 0x21FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x1F300 and <= 0x1FAFF))
            .Should().BeEmpty("no Unicode arrows, triangles or emoji");
    }

    /// <summary>The visible text: without tooltips (title attributes) and collapsed technical details.</summary>
    private static string Visible(IRenderedComponent<ExplorerTextCoveragePanel> cut)
    {
        var clone = cut.Find("[data-testid=etc]").Clone() as AngleSharp.Dom.IElement;
        foreach (var hidden in clone!.QuerySelectorAll("[data-testid=etc-technical], details.etc-block-tech, svg title").ToList()) hidden.Remove();
        return clone.TextContent;
    }
}
