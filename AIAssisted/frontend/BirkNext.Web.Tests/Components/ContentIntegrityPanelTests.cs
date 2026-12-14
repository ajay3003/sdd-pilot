using System.Text.RegularExpressions;
using BirkNext.MarkdownDiagnostics;
using BirkNext.Web.Components.Admin;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 (Content Integrity overhaul, the Explorer Text Coverage model): System Settings › Content Integrity in the Diagnostics layout — one
/// headline computed from the counts, honest states (the same text in other bytes passes; a changed or cut-off file fails; a file the import
/// skipped is «Partly checked», never a pass; the current project names «ZIP not compared»), the «Needs attention» filter by default,
/// pagination, plain labels, groups open only with a problem (and the person's choice kept across a rerun), the real-project rows, a failed
/// rerun keeping the results and kit-only markup.
/// </summary>
public sealed class ContentIntegrityPanelTests : BunitContext
{
    public ContentIntegrityPanelTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static ContentIntegrityDocument Doc(string name, string role = "Plan", string origin = ExplorerCoverageOrigins.BuiltInFixture,
        bool exact = true, bool canonical = true, bool eof = true, bool read = true, bool compared = true, bool? extractor = true,
        IReadOnlyList<string>? warnings = null, string? path = null, int lines = 10)
    {
        var d = new ContentIntegrityDocument(name, role, path ?? name, 100, 100, lines, new string('a', 64), new string('b', 64),
            read ? 100 : 0, read ? 100 : 0, read ? lines : 0, read ? new string('c', 64) : "", read ? new string('d', 64) : "", exact && read && compared,
            canonical && read && compared, !read ? "NotCapturedByImportReader" : !compared ? "NotCompared" : exact ? "Exact" : canonical ? "NormalizedEquivalent" : "Mismatch",
            eof && read, 100, lines, eof ? lines : 3, "Rollback", warnings ?? [], true, true, true, read && ((compared && !canonical) || !eof),
            DiagnosticStatus.Pass, origin, read, compared, read && role != "Unclassified" ? extractor : null);
        return d with { Status = ContentIntegrityAssessment.Status(d) };
    }

    private static ContentIntegrityDocument Zip(string path, bool exact = true, bool canonical = true, bool eof = true, bool read = true,
        IReadOnlyList<string>? warnings = null, string role = "Tasks") =>
        Doc(path.Split('/')[^1], role, ExplorerCoverageOrigins.ConfiguredArchive, exact, canonical, eof, read, warnings: warnings, path: path);

    private static ContentIntegrityDocument[] Samples() =>
    [
        Doc("requirements.md", "Specification"), Doc("governance.md", "Constitution"), Doc("delivery-plan.md", "Plan"),
        Doc("work-items.md", "Tasks"), Doc("domain.md", "Data Model"),
    ];

    private static ContentIntegrityRun Run(params ContentIntegrityDocument[] docs) =>
        new(Guid.Parse("00000000-0000-0000-0000-000000000001"), DateTimeOffset.Parse("2026-12-14T10:00:00Z"), DateTimeOffset.Parse("2026-12-14T10:00:02Z"),
            ContentIntegrityAssessment.Status(docs), docs,
            RealProjectFixtureUsed: docs.Any(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive),
            RealFixtureStatus: docs.Any(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive)
                ? ContentIntegrityAssessment.Status(docs.Where(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive)) : DiagnosticStatus.NotRun);

    private IRenderedComponent<ContentIntegrityPanel> Panel(ContentIntegrityRun? run, bool running = false, IReadOnlyList<string>? files = null, string? error = null) =>
        Render<ContentIntegrityPanel>(p => p.Add(x => x.Run, run).Add(x => x.IsRunning, running).Add(x => x.Error, error)
            .Add(x => x.CurrentProjectFiles, files ?? []));

    private static void Toggle(IRenderedComponent<ContentIntegrityPanel> cut, string origin, bool open) =>
        cut.Find($"details[data-testid=cint-group][data-origin={origin}]").TriggerEvent("ondetailstoggle", new BirkNext.Ui.DetailsToggleEventArgs { Open = open });

    [Fact]
    public void The_headline_is_computed_from_the_counts()
    {
        var cut = Panel(Run(Samples()));

        cut.Find("[data-testid=cint-headline]").TextContent.Should().Be("5 Markdown files checked · nothing changed or cut off");
        cut.Find("[data-testid=cint-summary]").GetAttribute("data-status").Should().Be("Passed");
        cut.Find("[data-testid=cint-count-files]").TextContent.Trim().Should().Be("5 files");
        cut.Find("[data-testid=cint-count-whole]").TextContent.Trim().Should().Be("5 whole");
        cut.Find("[data-testid=cint-count-failed]").TextContent.Trim().Should().Be("0 changed or cut off");
        cut.Find("[data-testid=cint-count-failed]").GetAttribute("data-status").Should().Be("Passed");
    }

    [Fact]
    public void The_same_text_in_other_bytes_passes_as_information_never_partial_or_red()
    {
        var cut = Panel(Run([.. Samples(), Zip("specs/001/tasks.md", exact: false)]));

        cut.Find("[data-testid=cint-summary]").GetAttribute("data-status").Should().Be("Passed");
        cut.Find("[data-testid=cint-headline]").TextContent.Should().Contain("1 same text in other bytes");
        cut.Find("[data-testid=cint-count-other-bytes]").TextContent.Trim().Should().Be("1 same text, other bytes");
        var zip = cut.Find("[data-testid=cint-group][data-origin=ConfiguredArchive]");
        zip.GetAttribute("data-status").Should().Be("Passed");
        zip.HasAttribute("open").Should().BeFalse("nothing needs attention");
        cut.Find("[data-testid=cint-group][data-origin=ConfiguredArchive] [data-testid=cint-group-status]").TextContent.Trim().Should().Be("Passed");
        Regex.IsMatch(Visible(cut), @"\bPartial\b").Should().BeFalse();
        cut.Markup.Should().NotContain("ui-color-danger");
    }

    [Fact]
    public void A_changed_file_fails_the_headline_and_opens_only_its_group()
    {
        var cut = Panel(Run([.. Samples(), Zip("specs/001/plan.md", exact: false, canonical: false, role: "Plan")]));

        cut.Find("[data-testid=cint-headline]").TextContent.Should().StartWith("1 changed by the import · 6 Markdown files checked");
        cut.Find("[data-testid=cint-summary]").GetAttribute("data-status").Should().Be("Failed");
        cut.Find("[data-testid=cint-count-failed]").GetAttribute("data-status").Should().Be("Failed");
        var zip = cut.Find("[data-testid=cint-group][data-origin=ConfiguredArchive]");
        zip.GetAttribute("data-status").Should().Be("Failed");
        zip.HasAttribute("open").Should().BeTrue("a source with a problem opens by itself");
        cut.Find("[data-testid=cint-group][data-origin=BuiltInFixture]").HasAttribute("open").Should().BeFalse("healthy samples stay closed");
        cut.FindAll("[data-testid=cint-group][data-origin=BuiltInFixture] [data-testid=cint-file]").Should().BeEmpty("a closed group renders no rows");
        cut.Find("[data-testid=cint-file-label]").TextContent.Trim().Should().Be("Changed by the import");
    }

    [Fact]
    public void A_file_the_import_skipped_is_partly_checked_never_a_pass()
    {
        var cut = Panel(Run([.. Samples(), Zip("specs/001/tasks.md"), Zip("specs/002/huge.md", read: false, role: "Unclassified")]));

        cut.Find("[data-testid=cint-summary]").GetAttribute("data-status").Should().Be("Warning");
        cut.Find("[data-testid=cint-headline]").TextContent.Should().Contain("nothing changed or cut off in the files read").And.Contain("1 not read by the import");
        var zip = cut.Find("[data-testid=cint-group][data-origin=ConfiguredArchive]");
        zip.GetAttribute("data-status").Should().Be("Warning");
        cut.Find("[data-testid=cint-group][data-origin=ConfiguredArchive] [data-testid=cint-group-status]").TextContent.Trim().Should().Be("Partly checked");
        var row = cut.Find("[data-testid=cint-file][data-path='specs/002/huge.md']");
        row.GetAttribute("data-status").Should().Be("Warning");
        row.QuerySelector("[data-testid=cint-file-label]")!.TextContent.Trim().Should().Be("Not read by the import (size or count limit)");
        row.QuerySelectorAll("li.ui-stage").Select(s => s.GetAttribute("data-state")).Should().Equal("Done", "NotChecked", "NotChecked", "NotChecked", "NotChecked");
        cut.Find("[data-testid=cint-project][data-project=acceptance-zip]").GetAttribute("data-status").Should().Be("Warning");
    }

    [Fact]
    public void The_current_project_names_zip_not_compared_as_a_limit()
    {
        var current = Doc("plan.md", "Plan", ExplorerCoverageOrigins.CurrentProject, compared: false);
        var run = Run([.. Samples(), current]) with { CurrentProjectStatus = DiagnosticStatus.Limited, CurrentProjectNote = "Checked 1 document of the current project." };
        var cut = Panel(run, files: ["plan.md"]);

        var row = cut.Find("[data-testid=cint-project][data-project=current-project]");
        row.QuerySelector(".ui-check-row-status")!.TextContent.Trim().Should().Be("Passed with limits");
        row.QuerySelector(".ui-check-row-value-text")!.TextContent.Should().Contain("ZIP not compared for 1");
        cut.Find("[data-testid=cint-headline]").TextContent.Should().Contain("ZIP not compared for 1");
        cut.Find("details[data-origin=CurrentProject]").HasAttribute("open").Should().BeFalse("a pass with a named limit is not a problem to open");
        Toggle(cut, "CurrentProject", true);
        var file =cut.Find("[data-testid=cint-group][data-origin=CurrentProject] [data-testid=cint-file]");
        file.QuerySelector("[data-testid=cint-file-label]")!.TextContent.Trim().Should().Be("Read to the end · ZIP not compared");
        file.QuerySelector("li[data-stage=zip]")!.GetAttribute("data-state").Should().Be("NotApplicable");
        file.QuerySelector("li[data-stage=same] svg")!.GetAttribute("aria-label").Should().Be("Same text: not checked — no ZIP to compare with");
        cut.FindAll("[data-testid=cint-group]").First().GetAttribute("data-origin").Should().Be("CurrentProject", "the current project is listed first");
    }

    [Fact]
    public void The_default_filter_is_needs_attention_and_lists_problems_first()
    {
        var cut = Panel(Run(
            Zip("a/clean.md"), Zip("b/bytes.md", exact: false),
            Zip("c/fence.md", warnings: ["Unclosed fenced code block; tokenizer continued through EOF as code content."]),
            Zip("d/changed.md", exact: false, canonical: false)));

        cut.Find("[data-testid=cint-filter] option[selected]").GetAttribute("value").Should().Be(ContentIntegrityPresentation.FilterAttention);
        cut.FindAll("[data-testid=cint-file]").Select(r => r.GetAttribute("data-path")).Should().Equal("d/changed.md", "c/fence.md");

        cut.Find("[data-testid=cint-filter]").Change(ContentIntegrityPresentation.FilterAll);
        cut.FindAll("[data-testid=cint-file]").Select(r => r.GetAttribute("data-path")).Should().Equal("d/changed.md", "c/fence.md", "b/bytes.md", "a/clean.md");
    }

    [Fact]
    public void A_healthy_source_says_nothing_needs_attention_and_offers_show_all_files()
    {
        var cut = Panel(Run(Samples()));
        Toggle(cut, "BuiltInFixture", true);

        cut.Find("[data-testid=cint-empty]").TextContent.Should().Contain("No file here is in «Needs attention»");
        cut.Find("[data-testid=cint-show-all]").Click();
        cut.FindAll("[data-testid=cint-file]").Should().HaveCount(5);
    }

    [Fact]
    public void Long_lists_are_paginated()
    {
        var docs = Enumerable.Range(1, 60).Select(i => Zip($"specs/{i:000}/tasks.md", exact: false, canonical: false)).ToArray();
        var cut = Panel(Run(docs));

        cut.FindAll("[data-testid=cint-file]").Should().HaveCount(ContentIntegrityPresentation.FilePageSize);
        cut.Find("[data-testid=cint-files-page]").TextContent.Should().Contain("1–25 of 60 files");
        cut.Find("[data-testid=cint-files-next]").Click();
        cut.Find("[data-testid=cint-files-page]").TextContent.Should().Contain("26–50 of 60 files");
        cut.FindAll("[data-testid=cint-file]")[0].GetAttribute("data-path").Should().Be("specs/026/tasks.md");
    }

    [Fact]
    public void Search_finds_files_by_name_path_and_role()
    {
        var cut = Panel(Run(Zip("specs/001-auth/plan.md", canonical: false, role: "Plan"), Zip("specs/002-pay/tasks.md", canonical: false)));

        cut.Find("[data-testid=cint-search]").Input("001-auth");
        cut.FindAll("[data-testid=cint-file]").Select(r => r.GetAttribute("data-path")).Should().Equal("specs/001-auth/plan.md");
        cut.Find("[data-testid=cint-search]").Input("tasks");
        cut.FindAll("[data-testid=cint-file]").Select(r => r.GetAttribute("data-path")).Should().Equal("specs/002-pay/tasks.md");
        cut.Find("[data-testid=cint-search]").Input("nothing-like-this");
        cut.Find("[data-testid=cint-empty]").TextContent.Should().Contain("matches «nothing-like-this»");
    }

    [Fact]
    public void Labels_are_plain_words_and_raw_names_are_only_in_tooltips_and_technical_details()
    {
        var cut = Panel(Run(
            Zip("a/changed.md", exact: false, canonical: false), Zip("b/cut.md", eof: false), Zip("c/readme.md", role: "Unclassified"),
            Zip("d/cp1252.md", exact: false, warnings: ["The archive document is Windows-1252, not UTF-8; the import stored the same text as UTF-8."])));
        cut.Find("[data-testid=cint-filter]").Change(ContentIntegrityPresentation.FilterAll);

        var labels = cut.FindAll("[data-testid=cint-file-label]");
        labels.Select(l => l.TextContent.Trim()).Should().Equal("Changed by the import", "Not read to the end (stopped at line 3)", "Same text (stored as UTF-8)", "Unchanged");
        labels.Should().OnlyContain(l => !Regex.IsMatch(l.TextContent, "Mismatch|NormalizedEquivalent|Exact|NotCaptured|\\bPass\\b|\\bFail\\b"));
        labels[0].GetAttribute("title").Should().Contain("1 file changed by the import").And.EndWith("(Mismatch · Fail)");
        cut.Find("[data-testid=cint-file][data-path='c/readme.md'] .cint-role").TextContent.Should().Be("Not an Explorer document");
        Visible(cut).Should().NotContain("Unclassified");

        var row = cut.Find("[data-testid=cint-file][data-path='a/changed.md']");
        row.QuerySelectorAll("li.ui-stage").Select(s => s.GetAttribute("data-state")).Should().Equal("Done", "Done", "Missing", "Done", "Done");
        var tech = row.QuerySelector("details.cint-file-tech")!;
        tech.HasAttribute("open").Should().BeFalse("hashes and sizes are collapsed");
        tech.TextContent.Should().Contain(new string('a', 64)).And.Contain("Mismatch · Fail");
        row.QuerySelector(".cint-file-name")!.TextContent.Should().Be("changed.md");
    }

    [Fact]
    public void Groups_open_only_with_problems_and_the_persons_choice_survives_a_rerun()
    {
        var run = Run([.. Samples(), Zip("specs/001/plan.md", canonical: false, role: "Plan")]);
        var cut = Panel(run);
        cut.Find("details[data-origin=BuiltInFixture]").HasAttribute("open").Should().BeFalse();

        Toggle(cut, "BuiltInFixture", true);
        Toggle(cut, "ConfiguredArchive", false);
        cut.Render(p => p.Add(x => x.Run, run with { RunId = Guid.NewGuid() }));

        cut.Find("details[data-origin=BuiltInFixture]").HasAttribute("open").Should().BeTrue("the person opened it");
        cut.Find("details[data-origin=ConfiguredArchive]").HasAttribute("open").Should().BeFalse("the person closed it");
    }

    [Fact]
    public void A_rerun_keeps_the_shown_results_and_the_run_button_says_why_it_is_disabled()
    {
        var cut = Panel(Run(Samples()), running: true);

        cut.Find("[data-testid=cint-headline]").TextContent.Should().StartWith("5 Markdown files checked", "the earlier results stay while the rerun is busy");
        cut.FindAll("[data-testid=cint-group]").Should().HaveCount(1);
        var run = cut.Find("[data-testid=cint-run]");
        run.HasAttribute("disabled").Should().BeTrue();
        run.GetAttribute("title").Should().Contain("A check is running");
    }

    [Fact]
    public void A_failed_rerun_keeps_the_previous_results_and_says_so()
    {
        var cut = Panel(Run(Samples()), error: "The local BirkNext API could not be reached, or it refused the request.");

        cut.Find("[data-testid=cint-error]").TextContent.Should().Contain("The results below are from the previous run.");
        cut.Find("[data-testid=cint-headline]").TextContent.Should().StartWith("5 Markdown files checked");
        cut.FindAll("[data-testid=cint-group]").Should().HaveCount(1);
    }

    [Fact]
    public void Before_the_first_run_nothing_pretends_to_be_a_result()
    {
        var cut = Panel(null);

        cut.Find("[data-testid=cint-headline]").TextContent.Should().Be("Not run yet");
        cut.Find("[data-testid=cint-summary]").GetAttribute("data-status").Should().Be("NotRun");
        cut.FindAll("[data-testid=cint-group]").Should().BeEmpty();
        cut.FindAll("[data-testid=cint-filters]").Should().BeEmpty();
        cut.Find("[data-testid=cint-run]").GetAttribute("title").Should().Be(ContentIntegrityPresentation.RunTooltip);
        Panel(null, running: true).Find("[data-testid=cint-headline]").TextContent.Should().Be("Checking the Markdown files…");
    }

    [Fact]
    public void How_to_read_is_closed_and_above_the_run_button()
    {
        var cut = Panel(null);

        var howTo = cut.Find("[data-testid=cint-how-to-read]");
        howTo.HasAttribute("open").Should().BeFalse();
        howTo.TextContent.Should().Contain("Changed by the import").And.Contain("This is a defect");
        howTo.QuerySelectorAll("li.ui-stage").Should().HaveCount(5);
        var markup = cut.Markup;
        markup.IndexOf("data-testid=\"cint-how-to-read\"", StringComparison.Ordinal).Should()
            .BeLessThan(markup.IndexOf("data-testid=\"cint-run\"", StringComparison.Ordinal), "explanation goes above the action");
    }

    [Fact]
    public void Real_projects_say_what_to_do_instead_of_a_raw_not_run()
    {
        var cut = Panel(Run(Samples()) with { RealFixtureNote = "No configured acceptance ZIP was available; generated fixtures were checked." },
            files: ["spec.md", "plan.md"]);

        var zip = cut.Find("[data-testid=cint-project][data-project=acceptance-zip]");
        zip.QuerySelector(".ui-check-row-value-text")!.TextContent.Should().Be("Not configured: only the built-in samples were checked.");
        zip.QuerySelector(".ui-check-row-detail")!.TextContent.Should().Contain("ProjectCompatibility:AcceptanceArchivePath");
        zip.QuerySelector(".ui-check-row-status")!.TextContent.Trim().Should().Be("Not run");
        Visible(cut).Should().NotContain("NotRun");

        var current = cut.Find("[data-testid=cint-project][data-project=current-project]");
        current.QuerySelector(".ui-check-row-value-text")!.TextContent.Should().Contain("2 Explorer documents imported: spec.md, plan.md");
        current.QuerySelector("[data-testid=cint-current-project-action]")!.TextContent.Should().Contain("Check the current project");
        Panel(null).Find("[data-testid=cint-project][data-project=current-project] [data-testid=cint-current-project-action]")
            .GetAttribute("href").Should().Be("project-import");
    }

    [Fact]
    public void A_zip_without_markdown_is_nothing_to_check_not_a_pass()
    {
        var cut = Panel(Run(Samples()) with
        {
            RealProjectFixtureUsed = true, RealFixtureStatus = DiagnosticStatus.NotRun,
            RealFixtureNote = "The configured ZIP holds no Markdown document; nothing was compared.",
        });

        var zip = cut.Find("[data-testid=cint-project][data-project=acceptance-zip]");
        zip.GetAttribute("data-status").Should().Be("Info");
        zip.QuerySelector(".ui-check-row-status")!.TextContent.Trim().Should().Be("Nothing to check");
    }

    [Fact]
    public void The_page_uses_kit_components_only()
    {
        var cut = Panel(Run([.. Samples(), Zip("specs/001/plan.md", canonical: false, role: "Plan")]), files: ["tasks.md"]);

        cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Contains("ui-btn"));
        cut.FindAll("table").Should().OnlyContain(t => t.ClassList.Contains("ui-table") && t.ClassList.Contains("ui-table-compact"));
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.FindAll("dl").Should().OnlyContain(d => d.ClassList.Contains("ui-description-list"));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon"));
        cut.Markup.EnumerateRunes().Where(r => r.Value is (>= 0x2190 and <= 0x21FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x1F300 and <= 0x1FAFF))
            .Should().BeEmpty("no Unicode arrows, triangles or emoji");
    }

    /// <summary>The visible text: without tooltips (title attributes) and collapsed technical details.</summary>
    private static string Visible(IRenderedComponent<ContentIntegrityPanel> cut)
    {
        var clone = cut.Find("[data-testid=cint]").Clone() as AngleSharp.Dom.IElement;
        foreach (var hidden in clone!.QuerySelectorAll("[data-testid=cint-technical], details.cint-file-tech, svg title").ToList()) hidden.Remove();
        return clone.TextContent;
    }
}
