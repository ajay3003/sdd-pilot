using System.Globalization;
using BirkNext.MarkdownDiagnostics;
using BirkNext.Readiness;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>The files of one source (current project, acceptance ZIP, built-in samples) as a group: its key (the origin, stable across reruns),
/// state, one-line summary and tooltip.</summary>
public sealed record ContentIntegrityGroup(string Key, string Name, string Description, IReadOnlyList<ContentIntegrityDocument> Documents,
    CheckState Status, string StatusText, string Line, string Tooltip);

/// <summary>A row of the «Real projects» list: what was checked, its state in words and its tooltip.</summary>
public sealed record ContentIntegrityProjectRow(string Id, string Label, string Value, string? Detail, CheckState Status, string StatusText, string StatusTooltip);

/// <summary>
/// 2026-12-14 (Content Integrity overhaul; the Explorer Text Coverage model): the words and kit states of System Settings › Content Integrity,
/// computed from the run's counts only. The status itself is decided by the shared <see cref="ContentIntegrityAssessment"/> (readiness engine):
/// a file the import changed or that was not read to the end fails; a file that could not be compared is a named limit (a file the import reader
/// skipped makes the source «Partly checked», never a pass); the same text in other bytes is information. English (System Settings).
/// </summary>
public static class ContentIntegrityPresentation
{
    public const string Title = "Content Integrity";

    public const string Intro =
        "Checks that importing a project ZIP keeps every Markdown file whole: the imported text is the ZIP's text, and BirkNext's Markdown reader and the file's Explorer read it to the end. It reads sample files and changes nothing in your workspace.";

    public const string RunTooltip =
        "Checks the built-in sample files again (and the acceptance ZIP when the API has one). Nothing in your workspace changes.";

    public const string CurrentProjectAction = "Check the current project";

    /// <summary>The five stages a file passes through, with their precise meaning (How to read, and each stage icon's hover text).</summary>
    public static readonly IReadOnlyList<(string Key, string Name, string Meaning)> Stages =
    [
        ("zip", "In the ZIP", "The Markdown file is in the project ZIP. The current project has no ZIP in the browser, so this stage does not apply to it."),
        ("imported", "Imported", "Project Import's own ZIP reader read the file. It skips a file over its size or count limit; such a file is «not read by the import»."),
        ("same", "Same text", "The imported text is the ZIP's text. Line endings, a byte-order mark and Windows-1252 stored as UTF-8 count as the same text."),
        ("end", "Read to the end", "BirkNext's Markdown reader (the shared tokenizer) read every line, up to the last one."),
        ("explorer", "Explorer read it", "The Explorer of the file's role (specification, constitution, plan, tasks or data model) read it without stopping. Other files have no Explorer."),
    ];

    /// <summary>How to read the labels and the statuses.</summary>
    public static readonly IReadOnlyList<(string Term, string Meaning)> Reading =
    [
        ("Unchanged", "The imported text is the ZIP's text, and it was read to the end."),
        ("Same text, other bytes", "Only line endings, a byte-order mark or the encoding differ (a Windows-1252 file is stored as UTF-8). Information, not a failure."),
        ("Changed by the import", "The imported text differs from the ZIP's text. This is a defect, and the file fails."),
        ("Not read to the end", "The Markdown reader or the Explorer stopped before the last line. This is a defect, and the file fails."),
        ("Not read by the import", "The import reader skipped the file (size or count limit), so nothing about it was checked. Its source is «Partly checked»."),
        ("Unclosed code fence", "The file has a ``` without its closing ```: it is read to the end, but everything after it is read as code. A named limit."),
        ("ZIP not compared", "The current project is checked from the text imported into this browser; there is no ZIP to compare it with. A named limit."),
        ("Passed with limits", "Nothing failed, but something was not checked; the limit is named."),
    ];

    public const string FilterAttention = "attention", FilterFailed = "failed", FilterLimits = "limits", FilterOtherBytes = "other-bytes",
        FilterPassed = "passed", FilterAll = "all";

    /// <summary>The file filter; «Needs attention» (failed, not fully checked) is the default.</summary>
    public static readonly IReadOnlyList<Select.Item> Filters =
    [
        new(FilterAttention, "Needs attention"), new(FilterFailed, "Changed or not read to the end"), new(FilterLimits, "Not fully checked"),
        new(FilterOtherBytes, "Same text, other bytes"), new(FilterPassed, "Passed"), new(FilterAll, "All files"),
    ];

    /// <summary>Rows per page in a source's file list (an acceptance ZIP can hold hundreds).</summary>
    public const int FilePageSize = 25;

    /// <summary>Where the files came from, in the order the page lists them.</summary>
    public static readonly IReadOnlyList<(string Origin, string Name, string Description)> Origins =
    [
        (ExplorerCoverageOrigins.CurrentProject, "Current project", "The Explorer documents imported into this browser session."),
        (ExplorerCoverageOrigins.ConfiguredArchive, "Acceptance ZIP", "The project ZIP set for the API (ProjectCompatibility:AcceptanceArchivePath)."),
        (ExplorerCoverageOrigins.BuiltInFixture, "Built-in samples", "Generated sample files, one per Explorer role, that always run."),
    ];

    // ── Files ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The Markdown reader reached the last line (the Explorer may still have stopped).</summary>
    public static bool TokenizerReachedEnd(ContentIntegrityDocument d) =>
        d.ParserReachedEof || (ContentIntegrityAssessment.ExplorerStopped(d) && d.LastProcessedLine >= d.StoredLines);

    /// <summary>A file's state: not read by the import is «Not checked» (a warning, never a pass); otherwise the engine's state.</summary>
    public static (CheckState Status, string Text) FileState(ContentIntegrityDocument d) =>
        ContentIntegrityAssessment.NotRead(d) ? (CheckState.Warning, "Not checked") : State(ContentIntegrityAssessment.Evaluate(d));

    /// <summary>What happened to the file, in plain words (the first problem; the tooltip names them all).</summary>
    public static string FileLabel(ContentIntegrityDocument d)
    {
        if (ContentIntegrityAssessment.NotRead(d)) return "Not read by the import (size or count limit)";
        if (ContentIntegrityAssessment.Changed(d)) return "Changed by the import";
        if (ContentIntegrityAssessment.ExplorerStopped(d)) return $"{RoleLabel(d.ArtifactRole)} Explorer stopped";
        if (ContentIntegrityAssessment.NotReadToEnd(d)) return $"Not read to the end (stopped at line {N(d.LastProcessedLine)})";
        if (ContentIntegrityAssessment.UnclosedFence(d)) return "Read to the end · unclosed code fence";
        if (ContentIntegrityAssessment.NotCompared(d)) return "Read to the end · ZIP not compared";
        if (ContentIntegrityAssessment.ReEncoded(d)) return "Same text (stored as UTF-8)";
        if (ContentIntegrityAssessment.SameTextOtherBytes(d)) return "Same text (line endings or BOM differ)";
        return "Unchanged";
    }

    /// <summary>Hover text of the label: every fact of the file, then the raw names for developers.</summary>
    public static string FileTooltip(ContentIntegrityDocument d) => $"{Tooltip(ContentIntegrityAssessment.Evaluate(d))} ({d.RawImportStatus} · {d.Status})";

    /// <summary>The role in plain words: «Not an Explorer document» for an unclassified file.</summary>
    public static string RoleLabel(string role) => role is "" or "Unclassified" ? "Not an Explorer document" : role;

    private static int Rank(ContentIntegrityDocument d) => FileState(d).Status switch
    {
        CheckState.Failed => 0,
        CheckState.Warning => 1,
        _ => d.Status == DiagnosticStatus.Limited ? 2 : ContentIntegrityAssessment.SameTextOtherBytes(d) ? 3 : 4,
    };

    /// <summary>Failed, not checked, or passed with a limit.</summary>
    public static bool NeedsAttention(ContentIntegrityDocument d) => Rank(d) <= 2;

    public static bool Matches(ContentIntegrityDocument d, string filter) => filter switch
    {
        FilterAttention => NeedsAttention(d),
        FilterFailed => ContentIntegrityAssessment.Changed(d) || ContentIntegrityAssessment.NotReadToEnd(d),
        FilterLimits => ContentIntegrityAssessment.NotRead(d) || ContentIntegrityAssessment.NotCompared(d) || ContentIntegrityAssessment.UnclosedFence(d),
        FilterOtherBytes => ContentIntegrityAssessment.SameTextOtherBytes(d),
        FilterPassed => FileState(d).Status == CheckState.Passed,
        _ => true,
    };

    /// <summary>The files that match the filter and the search (file name, path or role), problems first, then by path.</summary>
    public static IReadOnlyList<ContentIntegrityDocument> Visible(IEnumerable<ContentIntegrityDocument> docs, string filter, string? search)
    {
        var term = search?.Trim();
        return docs
            .Where(d => Matches(d, filter))
            .Where(d => string.IsNullOrEmpty(term)
                || d.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || d.SafeRelativePath.Contains(term, StringComparison.OrdinalIgnoreCase)
                || RoleLabel(d.ArtifactRole).Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(Rank)
            .ThenBy(d => d.SafeRelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The five stages of a file for the kit StageChain; the hover text says the stage, its state and why.</summary>
    public static IReadOnlyList<StageChain.Stage> StagesOf(ContentIntegrityDocument d)
    {
        var read = d.ReadByImport;
        var notRead = (StageState.NotChecked, "not checked", "the import reader skipped the file");
        var list = new (StageState State, string Text, string? Why)[]
        {
            d.ArchiveCompared || !read ? (StageState.Done, "found", null) : (StageState.NotApplicable, "does not apply", "no ZIP in the browser"),
            read ? (StageState.Done, "read", null) : (StageState.NotChecked, "not read", "skipped by the import reader's size or count limit"),
            !read ? notRead
                : !d.ArchiveCompared ? (StageState.NotChecked, "not checked", "no ZIP to compare with")
                : d.CanonicalMatch ? (StageState.Done, d.ExactMatch ? "same bytes" : "same text", d.ExactMatch ? null : "line endings, byte-order mark or encoding differ")
                : (StageState.Missing, "changed", "the imported text differs from the ZIP's text"),
            !read ? notRead
                : TokenizerReachedEnd(d) ? (StageState.Done, "read to the end", ContentIntegrityAssessment.UnclosedFence(d) ? "an unclosed code fence: the rest is read as code" : null)
                : (StageState.Missing, $"stopped at line {N(d.LastProcessedLine)}", $"the file has {N(d.StoredLines)} lines"),
            !read ? notRead
                : d.ExtractorCompleted switch
                {
                    true => (StageState.Done, "read", null),
                    false => (StageState.Missing, "stopped", "the Explorer stopped with an error"),
                    _ => (StageState.NotApplicable, "does not apply", "not an Explorer document"),
                },
        };
        return Stages.Select((stage, i) =>
        {
            var (state, text, why) = list[i];
            return new StageChain.Stage(stage.Key, stage.Name, state, text, $"{stage.Name}: {text}{(why is null ? "" : $" — {why}")}");
        }).ToList();
    }

    /// <summary>The chain used as the legend in How to read.</summary>
    public static IReadOnlyList<StageChain.Stage> LegendStages() =>
        Stages.Select(s => new StageChain.Stage(s.Key, s.Name, StageState.Done, "found", $"{s.Name}: {s.Meaning}")).ToList();

    /// <summary>Developer details of a file (in its collapsed Technical details): sizes, hashes, reader, markers, warnings and raw names.</summary>
    public static IReadOnlyList<DescriptionList.Entry> TechnicalDetails(ContentIntegrityDocument d)
    {
        var list = new List<DescriptionList.Entry>
        {
            new("Path", d.SafeRelativePath, Mono: true),
            new("Raw status", $"{d.RawImportStatus} · {d.Status}", Mono: true),
        };
        if (d.ArchiveCompared)
        {
            list.Add(new("In the ZIP", $"{N(d.ArchiveBytes)} bytes · {N(d.ArchiveChars)} characters · {N(d.ArchiveLines)} lines"));
            list.Add(new("ZIP SHA-256", d.ArchiveSha256, Mono: true));
            list.Add(new("ZIP canonical SHA-256", d.ArchiveCanonicalSha256, Mono: true, Tooltip: "After line endings and the byte-order mark are normalised"));
        }
        if (d.ReadByImport)
        {
            list.Add(new("Imported", $"{N(d.StoredBytes)} bytes · {N(d.StoredChars)} characters · {N(d.StoredLines)} lines"));
            list.Add(new("Imported SHA-256", d.StoredSha256, Mono: true));
            list.Add(new("Imported canonical SHA-256", d.StoredCanonicalSha256, Mono: true, Tooltip: "After line endings and the byte-order mark are normalised"));
            list.Add(new("Reader", $"{N(d.ParserConsumedChars)} characters · {N(d.ParserConsumedLines)} lines · last line {N(d.LastProcessedLine)}"
                + (d.LastProcessedHeading is { Length: > 0 } h ? $" · last heading «{h}»" : "")));
            list.Add(new("Explorer", d.ExtractorCompleted switch { true => "Completed", false => "Stopped", _ => "Not an Explorer document" }));
        }
        if (d.SourceOrigin == ExplorerCoverageOrigins.BuiltInFixture)
            list.Add(new("Sample markers", $"start {YesNo(d.StartMarkerPreserved)} · middle {YesNo(d.MiddleMarkerPreserved)} · end {YesNo(d.EndMarkerPreserved)}",
                Tooltip: "Markers written at the start, middle and end of each sample; all three survive a whole import"));
        if (d.ParserWarnings.Count > 0) list.Add(new("Notes", string.Join(" ", d.ParserWarnings)));
        return list;

        static string YesNo(bool b) => b ? "kept" : "lost";
    }

    // ── Groups ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One group per source that has files, in <see cref="Origins"/> order; the key is the origin (stable across reruns).</summary>
    public static IReadOnlyList<ContentIntegrityGroup> Groups(ContentIntegrityRun run) =>
        Origins.Select(o => (o, docs: run.Documents.Where(d => d.SourceOrigin == o.Origin).ToList()))
            .Where(x => x.docs.Count > 0)
            .Select(x =>
            {
                var (status, text, tooltip) = FromDocs(x.docs);
                return new ContentIntegrityGroup(x.o.Origin, x.o.Name, x.o.Description, x.docs, status, text, DocumentsLine(x.docs), tooltip);
            }).ToList();

    /// <summary>
    /// The engine's state as a kit state and words: Not ready → Failed; a file not read by the import → Partly checked (warning); Ready with limits →
    /// Passed with limits; Ready → Passed.
    /// </summary>
    public static (CheckState Status, string Text, string Tooltip) FromDocs(IReadOnlyCollection<ContentIntegrityDocument> docs)
    {
        var evaluation = ContentIntegrityAssessment.Evaluate(docs);
        var (status, text) = State(evaluation);
        if (status != CheckState.Failed && docs.Any(ContentIntegrityAssessment.NotRead)) (status, text) = (CheckState.Warning, "Partly checked");
        return (status, text, Tooltip(evaluation));
    }

    public static (CheckState Status, string Text) State(ReadinessEvaluation evaluation) => evaluation.State switch
    {
        ReadinessState.NotReady => (CheckState.Failed, "Failed"),
        ReadinessState.ReadyWithLimits => (CheckState.Passed, "Passed with limits"),
        _ => (CheckState.Passed, "Passed"),
    };

    /// <summary>What the status means, from the facts: every problem and limit, then the information.</summary>
    public static string Tooltip(ReadinessEvaluation evaluation)
    {
        var parts = evaluation.Facts.Where(f => f.Kind != ReadinessFactKind.Ok).Select(f => f.Text.TrimEnd('.')).ToList();
        return parts.Count == 0 ? "Every file was imported unchanged and read to the end." : string.Join("; ", parts) + ".";
    }

    /// <summary>«12 files · nothing changed or cut off · 2 same text in other bytes» / «1 changed by the import · 12 files».</summary>
    public static string DocumentsLine(IReadOnlyCollection<ContentIntegrityDocument> docs)
    {
        var parts = Problems(docs);
        parts.Add(Count(docs.Count, "file", "files"));
        parts.AddRange(Remarks(docs));
        return string.Join(" · ", parts);
    }

    private static List<string> Problems(IReadOnlyCollection<ContentIntegrityDocument> docs)
    {
        var parts = new List<string>();
        var changed = docs.Count(ContentIntegrityAssessment.Changed);
        var cut = docs.Count(ContentIntegrityAssessment.NotReadToEnd);
        if (changed > 0) parts.Add($"{N(changed)} changed by the import");
        if (cut > 0) parts.Add($"{N(cut)} not read to the end");
        return parts;
    }

    private static List<string> Remarks(IReadOnlyCollection<ContentIntegrityDocument> docs)
    {
        var parts = new List<string>();
        var failed = docs.Count(d => ContentIntegrityAssessment.Changed(d) || ContentIntegrityAssessment.NotReadToEnd(d));
        var notRead = docs.Count(ContentIntegrityAssessment.NotRead);
        if (failed == 0) parts.Add(notRead > 0 ? "nothing changed or cut off in the files read" : "nothing changed or cut off");
        if (notRead > 0) parts.Add($"{N(notRead)} not read by the import");
        var notCompared = docs.Count(ContentIntegrityAssessment.NotCompared);
        if (notCompared > 0) parts.Add($"ZIP not compared for {N(notCompared)}");
        var fence = docs.Count(ContentIntegrityAssessment.UnclosedFence);
        if (fence > 0) parts.Add($"{N(fence)} with an unclosed code fence");
        var otherBytes = docs.Count(ContentIntegrityAssessment.SameTextOtherBytes);
        if (otherBytes > 0) parts.Add($"{N(otherBytes)} same text in other bytes");
        return parts;
    }

    // ── The run ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The headline and its state from the counts alone, e.g. «5 Markdown files checked · nothing changed or cut off».</summary>
    public static (string Headline, CheckState Status) Describe(ContentIntegrityRun? run)
    {
        if (run is null) return ("Not run yet", CheckState.NotRun);
        if (run.Documents.Count == 0) return ("No files were checked", CheckState.Info);
        var docs = run.Documents;
        var parts = Problems(docs);
        parts.Add($"{Count(docs.Count, "Markdown file", "Markdown files")} checked");
        parts.AddRange(Remarks(docs));
        var (status, _, _) = FromDocs(docs);
        return (string.Join(" · ", parts), status);
    }

    /// <summary>The count tags under the headline; «0 changed or cut off» is always there once the check ran.</summary>
    public static IReadOnlyList<StatusCount> Counts(ContentIntegrityRun? run)
    {
        if (run is null || run.Documents.Count == 0) return [];
        var docs = run.Documents;
        var failed = docs.Count(d => ContentIntegrityAssessment.Changed(d) || ContentIntegrityAssessment.NotReadToEnd(d));
        var unchanged = docs.Count(d => d.ReadByImport && !ContentIntegrityAssessment.Changed(d) && !ContentIntegrityAssessment.NotReadToEnd(d));
        var notRead = docs.Count(ContentIntegrityAssessment.NotRead);
        var notCompared = docs.Count(ContentIntegrityAssessment.NotCompared);
        var fence = docs.Count(ContentIntegrityAssessment.UnclosedFence);
        var otherBytes = docs.Count(ContentIntegrityAssessment.SameTextOtherBytes);
        var list = new List<StatusCount>
        {
            new(Count(docs.Count, "file", "files"), CheckState.Info, "Markdown files checked in this run.", "cint-count-files"),
            new($"{N(unchanged)} whole", CheckState.Passed, "Files whose imported text is the ZIP's text (or has no ZIP to compare) and that were read to the end.", "cint-count-whole"),
            new($"{N(failed)} changed or cut off", failed > 0 ? CheckState.Failed : CheckState.Passed,
                "Files the import changed, or that the Markdown reader or the Explorer did not read to the end.", "cint-count-failed"),
        };
        if (notRead > 0) list.Add(new($"{N(notRead)} not read by the import", CheckState.Warning, "Skipped by the import reader's size or count limit; not compared.", "cint-count-not-read"));
        if (notCompared > 0) list.Add(new($"{N(notCompared)} ZIP not compared", CheckState.NotRun, "The current project has no ZIP in the browser. A limit, not a failure.", "cint-count-not-compared"));
        if (fence > 0) list.Add(new($"{N(fence)} unclosed code fence", CheckState.NotRun, "Read to the end, but the rest of the file is read as code. A limit, not a failure.", "cint-count-fence"));
        if (otherBytes > 0) list.Add(new($"{N(otherBytes)} same text, other bytes", CheckState.Info, "Line endings, a byte-order mark or the encoding differ; the text is the same.", "cint-count-other-bytes"));
        return list;
    }

    /// <summary>The quieter line under the counts: when it ran and what it covered.</summary>
    public static string? Note(ContentIntegrityRun? run)
    {
        if (run is null) return "Runs in a few seconds. Nothing in your workspace changes.";
        var sources = Origins.Where(o => run.Documents.Any(d => d.SourceOrigin == o.Origin)).Select(o => o.Name.ToLowerInvariant()).Reverse().ToList();
        return $"Checked {run.CompletedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}: {string.Join(", ", sources)}.";
    }

    // ── Real projects ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// «Current project» and «Acceptance ZIP» as rows. Before a current-project check the first row says what is imported (and offers the check);
    /// the ZIP row says it is not configured and where to set it, instead of the raw «NotRun».
    /// </summary>
    public static IReadOnlyList<ContentIntegrityProjectRow> ProjectRows(ContentIntegrityRun? run, IReadOnlyList<string> currentProjectFiles)
    {
        var rows = new List<ContentIntegrityProjectRow>();
        if (run is not null && run.CurrentProjectStatus != DiagnosticStatus.NotRun)
        {
            var docs = run.Documents.Where(d => d.SourceOrigin == ExplorerCoverageOrigins.CurrentProject).ToList();
            var (status, text, tooltip) = docs.Count > 0
                ? FromDocs(docs)
                : (CheckState.Failed, "Failed", run.CurrentProjectNote ?? "The current project could not be checked.");
            rows.Add(new("current-project", "Current project", docs.Count > 0 ? DocumentsLine(docs) : run.CurrentProjectNote ?? "",
                docs.Count > 0 ? "The Explorer documents imported into this browser session, read in memory. The browser has no ZIP, so their text is not compared with one." : null,
                status, text, tooltip));
        }
        else if (currentProjectFiles.Count > 0)
        {
            rows.Add(new("current-project", "Current project", $"{Count(currentProjectFiles.Count, "Explorer document", "Explorer documents")} imported: {string.Join(", ", currentProjectFiles)}",
                "Not checked yet. The check sends them to the local BirkNext API, which reads them in memory and keeps nothing.", CheckState.NotRun, "Not run",
                "The current project has not been checked in this run."));
        }
        else
        {
            rows.Add(new("current-project", "Current project", "No project is imported in this browser session.",
                "Import a project to check its Explorer documents here.", CheckState.Info, "Nothing imported", "A fact, not a check: there is nothing to check."));
        }

        if (run is null) return rows;
        var archive = run.Documents.Where(d => d.SourceOrigin == ExplorerCoverageOrigins.ConfiguredArchive).ToList();
        rows.Add(run.RealFixtureStatus switch
        {
            DiagnosticStatus.NotRun when !run.RealProjectFixtureUsed => new("acceptance-zip", "Acceptance ZIP", "Not configured: only the built-in samples were checked.",
                "To check a project ZIP on every run, set ProjectCompatibility:AcceptanceArchivePath for the API (for example to AIAssisted\\testdata\\M2LB.zip) and restart it.",
                CheckState.NotRun, "Not run", run.RealFixtureNote ?? "No acceptance ZIP is configured for the API."),
            DiagnosticStatus.NotRun => new("acceptance-zip", "Acceptance ZIP", "No Markdown file in the configured ZIP.", run.RealFixtureNote, CheckState.Info, "Nothing to check",
                run.RealFixtureNote ?? "The configured ZIP holds no Markdown file."),
            DiagnosticStatus.Fail when archive.Count == 0 => new("acceptance-zip", "Acceptance ZIP", "The configured ZIP could not be read.", run.RealFixtureNote,
                CheckState.Failed, "Failed", run.RealFixtureNote ?? "The configured ZIP could not be read."),
            _ => Archive(archive, run.RealFixtureNote),
        });
        return rows;

        static ContentIntegrityProjectRow Archive(List<ContentIntegrityDocument> docs, string? note)
        {
            var (status, text, tooltip) = FromDocs(docs);
            return new("acceptance-zip", "Acceptance ZIP", DocumentsLine(docs), note, status, text, tooltip);
        }
    }

    private static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string Count(int n, string one, string many) => $"{N(n)} {(n == 1 ? one : many)}";
}
