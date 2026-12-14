using System.Globalization;
using BirkNext.MarkdownDiagnostics;
using BirkNext.Readiness;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>One Explorer document of the run as a group: its key (stable across reruns), status, one-line summary and tooltip.</summary>
public sealed record ExplorerCoverageGroup(string Key, ExplorerCoverageDocument Document, CheckState Status, string StatusText, string Line, string Tooltip,
    IReadOnlyList<string> Tags);

/// <summary>A row of the «Real projects» list: what was checked, its state in words and at most one fix.</summary>
public sealed record ExplorerCoverageProjectRow(string Id, string Label, string Value, string? Detail, CheckState Status, string StatusText, string StatusTooltip);

/// <summary>
/// 2026-12-14 (Explorer Text Coverage overhaul; user: «This page needs an overhaul like System Diagnostics»): the words and kit states of System
/// Settings › Explorer Text Coverage, computed from the run's counts only. The status itself is decided by the shared
/// <see cref="ExplorerCoverageAssessment"/> (readiness engine): missing blocks fail; «render not checked» is a named limit on a pass, never
/// «Partial»; unsupported and ignored blocks are information with their reasons. English (System Settings).
/// </summary>
public static class ExplorerTextCoveragePresentation
{
    public const string Title = "Explorer Text Coverage";

    public const string Intro =
        "Checks that the text of every Explorer document reaches its Explorer page: each Markdown block is read, extracted and placed in the page model, or is ignored or not supported for a stated reason. It reads sample documents and changes nothing in your workspace.";

    public const string RunTooltip =
        "Checks the built-in sample documents again (and the acceptance ZIP when the API has one). Nothing in your workspace changes.";

    public const string CurrentProjectAction = "Check the current project";

    public const string NoBrowserEvidence = "no browser evidence";

    /// <summary>The five stages a block passes through, with their precise meaning (How to read, and each stage icon's hover text).</summary>
    public static readonly IReadOnlyList<(string Key, string Name, string Meaning)> Stages =
    [
        ("source", "Source", "The block is in the Markdown file: a heading, a line of text, a list item, a table row or a code line."),
        ("parsed", "Parsed", "BirkNext's Markdown reader read the block (the shared tokenizer and the Explorer's parser completed)."),
        ("extracted", "Extracted", "The Explorer's extractor accounted for it: as structure (a requirement, task, entity or principle with source lines) or as source notes."),
        ("model", "Page model", "The Explorer page model holds it, so the page has something to show for it."),
        ("shown", "Shown in browser", "A browser test saw it on the rendered page. This page does not open a browser, so here it is «not checked»; the Playwright render tests attach that evidence. Blocks shown as is have no block-level identity in the page and stay «not checked»."),
    ];

    /// <summary>How to read the classifications and the statuses.</summary>
    public static readonly IReadOnlyList<(string Term, string Meaning)> Reading =
    [
        ("Shown as is", "The page shows the authored text itself: a free-form section, or the Explorer's source notes (the full source text)."),
        ("Shown as structure", "The page shows it as structure (a requirement, task, entity or principle) linked back to these source lines."),
        ("Ignored", "Layout only, such as table separators, horizontal rules and code fence markers. There is no content to show."),
        ("Not supported", "The Explorer does not model this kind of text; the row says why. Information, not a failure."),
        ("Missing", "Supported text with no place in the Explorer. This is a defect, and the file fails."),
        ("Passed with limits", "Nothing is missing, but a stage was not checked, usually «shown in browser» because there is no browser evidence. The limit is named."),
    ];

    public const string FilterAttention = "attention", FilterMissing = "missing", FilterUnsupported = "unsupported", FilterIgnored = "ignored",
        FilterShown = "shown", FilterAll = "all";

    /// <summary>The block filter; «Needs attention» (missing, not supported, ignored, or not shown in the browser) is the default.</summary>
    public static readonly IReadOnlyList<ToggleGroup.ToggleItem> Filters =
    [
        new(FilterAttention, "Needs attention"), new(FilterMissing, "Missing"), new(FilterUnsupported, "Not supported"),
        new(FilterIgnored, "Ignored"), new(FilterShown, "Shown"), new(FilterAll, "All blocks"),
    ];

    /// <summary>Rows per page in a file's block list.</summary>
    public const int BlockPageSize = 25;
    /// <summary>Files per page in a source's group list (an acceptance ZIP can hold hundreds).</summary>
    public const int GroupPageSize = 10;

    /// <summary>Where the documents came from, in the order the page lists them.</summary>
    public static readonly IReadOnlyList<(string Origin, string Name, string Description)> Origins =
    [
        (ExplorerCoverageOrigins.CurrentProject, "Current project", "The Explorer documents imported into this browser session."),
        (ExplorerCoverageOrigins.ConfiguredArchive, "Acceptance ZIP", "The project ZIP set for the API (ProjectCompatibility:AcceptanceArchivePath). Text previews are not returned."),
        (ExplorerCoverageOrigins.BuiltInFixture, "Built-in samples", "Generated sample documents, one per Explorer role, that always run."),
    ];

    // ── Blocks ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The classification in plain words; the raw name is only in <see cref="ClassificationTooltip"/>.</summary>
    public static string ClassificationLabel(CoverageClassification c) => c switch
    {
        CoverageClassification.RepresentedDirectly => "Shown as is",
        CoverageClassification.RepresentedStructurally => "Shown as structure",
        CoverageClassification.IntentionallyIgnored => "Ignored",
        CoverageClassification.Unsupported => "Not supported",
        _ => "Missing",
    };

    /// <summary>The label with its short reason for ignored, unsupported and missing blocks («Ignored (separator line)»).</summary>
    public static string BlockLabel(ExplorerCoverageBlock b)
    {
        var label = ClassificationLabel(b.Classification);
        if (b.Classification is CoverageClassification.RepresentedDirectly or CoverageClassification.RepresentedStructurally)
            return RenderMissing(b) ? $"{label} · not shown in browser" : RenderDuplicated(b) ? $"{label} · shown twice" : label;
        return $"{label} ({ShortReason(b)})";
    }

    /// <summary>Hover text of the label: the full reason, then the raw classification name for developers.</summary>
    public static string ClassificationTooltip(ExplorerCoverageBlock b) => $"{b.Reason.Trim()} ({b.Classification})";

    /// <summary>A few plain words for why a block is ignored, not supported or missing.</summary>
    public static string ShortReason(ExplorerCoverageBlock b) => b.RuleId switch
    {
        "markdown.decorative-separator" => "separator line",
        "markdown.fenced-code-delimiter" => "code fence marker",
        "tasks.fenced-code-not-modeled" => "code block in a tasks file",
        "data-model.fenced-code-not-modeled" => "code block in a data model file",
        _ => b.Classification switch
        {
            CoverageClassification.Missing => "no place in the Explorer",
            CoverageClassification.IntentionallyIgnored => "layout only",
            _ => "not modelled by this Explorer",
        },
    };

    private static bool RenderMissing(ExplorerCoverageBlock b) => b.RenderEvidence == CoverageEvidenceStatus.Absent;
    private static bool RenderDuplicated(ExplorerCoverageBlock b) => b.RootCause == "DuplicateRenderProjection";

    /// <summary>A block's state: missing or not shown in the browser fails; not supported and ignored are information; shown passes.</summary>
    public static CheckState BlockStatus(ExplorerCoverageBlock b) => b.Classification switch
    {
        CoverageClassification.Missing => CheckState.Failed,
        CoverageClassification.Unsupported or CoverageClassification.IntentionallyIgnored => CheckState.Info,
        _ => RenderMissing(b) || RenderDuplicated(b) ? CheckState.Failed : CheckState.Passed,
    };

    /// <summary>Missing, not supported, ignored, or the browser did not show it (or showed it twice).</summary>
    public static bool NeedsAttention(ExplorerCoverageBlock b) =>
        b.Classification is CoverageClassification.Missing or CoverageClassification.Unsupported or CoverageClassification.IntentionallyIgnored
        || RenderMissing(b) || RenderDuplicated(b);

    public static bool Matches(ExplorerCoverageBlock b, string filter) => filter switch
    {
        FilterAttention => NeedsAttention(b),
        FilterMissing => b.Classification == CoverageClassification.Missing || RenderMissing(b),
        FilterUnsupported => b.Classification == CoverageClassification.Unsupported,
        FilterIgnored => b.Classification == CoverageClassification.IntentionallyIgnored,
        FilterShown => b.Classification is CoverageClassification.RepresentedDirectly or CoverageClassification.RepresentedStructurally,
        _ => true,
    };

    /// <summary>The blocks of a document that match the filter and the search (text, block type or line number), problems first, then by line.</summary>
    public static IReadOnlyList<ExplorerCoverageBlock> Visible(ExplorerCoverageDocument d, string filter, string? search)
    {
        var term = search?.Trim();
        return d.Blocks
            .Where(b => Matches(b, filter))
            .Where(b => string.IsNullOrEmpty(term)
                || b.Preview.Contains(term, StringComparison.OrdinalIgnoreCase)
                || b.BlockType.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (int.TryParse(term, out var line) && line >= b.StartLine && line <= b.EndLine))
            .OrderBy(b => BlockStatus(b) switch { CheckState.Failed => 0, CheckState.Info => 1, _ => 2 })
            .ThenBy(b => b.StartLine)
            .ToList();
    }

    public static string Lines(ExplorerCoverageBlock b) => b.StartLine == b.EndLine ? b.StartLine.ToString(CultureInfo.InvariantCulture) : $"{b.StartLine}–{b.EndLine}";

    public static StageState ToStageState(CoverageEvidenceStatus s) => s switch
    {
        CoverageEvidenceStatus.Present => StageState.Done,
        CoverageEvidenceStatus.Absent => StageState.Missing,
        CoverageEvidenceStatus.NotVerified => StageState.NotChecked,
        _ => StageState.NotApplicable,
    };

    public static string StageStateText(StageState s) => s switch
    {
        StageState.Done => "found",
        StageState.Missing => "missing",
        StageState.NotChecked => "not checked",
        _ => "does not apply",
    };

    /// <summary>The five stages of a block for the kit StageChain; the hover text says the stage, its state and (for «not checked») why.</summary>
    public static IReadOnlyList<StageChain.Stage> StagesOf(ExplorerCoverageBlock b)
    {
        var states = new[] { b.SourceEvidence, b.ParserEvidence, b.ExtractorEvidence, b.PageModelEvidence, b.RenderEvidence };
        return Stages.Select((stage, i) =>
        {
            var state = ToStageState(states[i]);
            var text = StageStateText(state);
            var why = state == StageState.NotChecked && stage.Key == "shown"
                ? b.Classification == CoverageClassification.RepresentedDirectly ? " — no block-level identity in the page" : $" — {NoBrowserEvidence}"
                : "";
            return new StageChain.Stage(stage.Key, stage.Name, state, text, $"{stage.Name}: {text}{why}");
        }).ToList();
    }

    /// <summary>The chain used as the legend in How to read.</summary>
    public static IReadOnlyList<StageChain.Stage> LegendStages() =>
        Stages.Select(s => new StageChain.Stage(s.Key, s.Name, s.Key == "shown" ? StageState.NotChecked : StageState.Done,
            s.Key == "shown" ? "not checked" : "found", $"{s.Name}: {s.Meaning}")).ToList();

    /// <summary>Developer details of a block (in its collapsed Technical details): reason, destination, rule, root cause, ids.</summary>
    public static IReadOnlyList<(string Term, string Value)> TechnicalDetails(ExplorerCoverageBlock b)
    {
        var list = new List<(string, string)>
        {
            ("Reason", b.Reason),
            ("Classification", b.Classification.ToString()),
            ("Block type", b.BlockType),
        };
        if (b.Destination is { Length: > 0 } destination) list.Add(("Destination", destination));
        if (b.RuleId is { Length: > 0 } rule) list.Add(("Rule", rule));
        if (b.RootCause is { Length: > 0 } cause) list.Add(("Root cause", cause));
        list.Add(("Evidence", $"source {b.SourceEvidence} · parser {b.ParserEvidence} · extractor {b.ExtractorEvidence} · page model {b.PageModelEvidence} · render {b.RenderEvidence}"));
        list.Add(("Block id", b.BlockId));
        list.Add(("Source fingerprint", b.SourceFingerprint));
        if (b.ProjectionIds is { Count: > 0 } ids) list.Add(("Projection ids", string.Join(", ", ids)));
        return list;
    }

    // ── Documents ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The run's documents as groups, in their run order (the key is origin + index, stable across reruns of the same inputs).</summary>
    public static IReadOnlyList<ExplorerCoverageGroup> Groups(ExplorerCoverageRun run) =>
        run.Documents.Select((d, i) => Group(d, $"{d.SourceOrigin}:{i}")).ToList();

    public static ExplorerCoverageGroup Group(ExplorerCoverageDocument d, string key)
    {
        var evaluation = ExplorerCoverageAssessment.Evaluate(d);
        var (status, text) = State(evaluation);
        return new(key, d, status, text, DocumentLine(d), Tooltip(evaluation), DocumentTags(d));
    }

    /// <summary>The engine's state as a kit state and words: Not ready → Failed; Ready with limits → Passed with limits; Ready → Passed.</summary>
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
        return parts.Count == 0 ? "Every block reaches the Explorer page model; nothing is missing." : string.Join("; ", parts) + ".";
    }

    /// <summary>«773 blocks · nothing missing · render not checked» / «2 missing · 771 blocks · 1 not supported».</summary>
    public static string DocumentLine(ExplorerCoverageDocument d)
    {
        var parts = new List<string>();
        var renderMissing = ExplorerCoverageAssessment.RenderMissing(d);
        if (d.MissingCount > 0) parts.Add($"{N(d.MissingCount)} missing");
        if (renderMissing > 0) parts.Add($"{N(renderMissing)} not shown in browser");
        parts.Add(Count(d.SourceBlockCount, "block", "blocks"));
        if (d.MissingCount == 0 && renderMissing == 0) parts.Add("nothing missing");
        if (d.UnsupportedCount > 0) parts.Add($"{N(d.UnsupportedCount)} not supported");
        parts.Add(RenderPhrase(new[] { d }));
        return string.Join(" · ", parts.Where(p => p.Length > 0));
    }

    /// <summary>The counts of a document as short tags.</summary>
    public static IReadOnlyList<string> DocumentTags(ExplorerCoverageDocument d)
    {
        var tags = new List<string> { $"{N(d.RepresentedDirectlyCount)} shown as is", $"{N(d.RepresentedStructurallyCount)} shown as structure" };
        if (d.IntentionallyIgnoredCount > 0) tags.Add($"{N(d.IntentionallyIgnoredCount)} ignored");
        if (d.UnsupportedCount > 0) tags.Add($"{N(d.UnsupportedCount)} not supported");
        tags.Add($"{N(d.MissingCount)} missing");
        return tags;
    }

    /// <summary>«render not checked (no browser evidence)», «render not checked for 12 blocks», «shown in browser», or empty without represented blocks.</summary>
    public static string RenderPhrase(IReadOnlyCollection<ExplorerCoverageDocument> docs)
    {
        var notChecked = docs.Sum(ExplorerCoverageAssessment.RenderNotChecked);
        var shown = docs.Sum(ExplorerCoverageAssessment.RenderShown);
        if (notChecked == 0) return shown > 0 ? "shown in browser" : "";
        return shown == 0 ? $"render not checked ({NoBrowserEvidence})" : $"render not checked for {Count(notChecked, "block", "blocks")}";
    }

    // ── The run ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The headline and its state from the counts alone, e.g. «5 Explorer roles checked · 2,436 blocks · nothing missing · render not checked (no browser evidence)».</summary>
    public static (string Headline, CheckState Status) Describe(ExplorerCoverageRun? run)
    {
        if (run is null) return ("Not run yet", CheckState.NotRun);
        if (run.Documents.Count == 0) return ("No documents were checked", CheckState.Info);
        var docs = run.Documents;
        var evaluation = ExplorerCoverageAssessment.Evaluate(docs);
        var missing = docs.Sum(d => d.MissingCount);
        var renderMissing = docs.Sum(ExplorerCoverageAssessment.RenderMissing);
        var duplicated = docs.Sum(ExplorerCoverageAssessment.RenderDuplicated);
        var unsupported = docs.Sum(d => d.UnsupportedCount);
        var parts = new List<string>();
        if (missing > 0) parts.Add($"{Count(missing, "block", "blocks")} missing in {Count(docs.Count(d => d.MissingCount > 0), "file", "files")}");
        if (renderMissing > 0) parts.Add($"{Count(renderMissing, "block", "blocks")} not shown in browser");
        if (duplicated > 0) parts.Add($"{Count(duplicated, "block", "blocks")} shown twice");
        parts.Add(Scope(docs));
        parts.Add(Count(docs.Sum(d => d.SourceBlockCount), "block", "blocks"));
        if (missing == 0 && renderMissing == 0 && duplicated == 0) parts.Add("nothing missing");
        if (unsupported > 0) parts.Add($"{N(unsupported)} not supported");
        parts.Add(RenderPhrase(docs.ToList()));
        var (status, _) = State(evaluation);
        return (string.Join(" · ", parts.Where(p => p.Length > 0)), status);
    }

    /// <summary>«5 Explorer roles checked» when there is one file per role, otherwise «12 files in 5 Explorer roles checked».</summary>
    public static string Scope(IReadOnlyCollection<ExplorerCoverageDocument> docs)
    {
        var roles = docs.Select(d => d.ArtifactRole).Distinct(StringComparer.Ordinal).Count();
        var roleText = Count(roles, "Explorer role", "Explorer roles");
        return docs.Count == roles ? $"{roleText} checked" : $"{Count(docs.Count, "file", "files")} in {roleText} checked";
    }

    /// <summary>The count tags under the headline; «0 missing» is always there once the check ran.</summary>
    public static IReadOnlyList<StatusCount> Counts(ExplorerCoverageRun? run)
    {
        if (run is null || run.Documents.Count == 0) return [];
        var docs = run.Documents;
        var missing = docs.Sum(d => d.MissingCount) + docs.Sum(ExplorerCoverageAssessment.RenderMissing);
        var shown = docs.Sum(d => d.RepresentedDirectlyCount + d.RepresentedStructurallyCount);
        var unsupported = docs.Sum(d => d.UnsupportedCount);
        var ignored = docs.Sum(d => d.IntentionallyIgnoredCount);
        var notChecked = docs.Sum(ExplorerCoverageAssessment.RenderNotChecked);
        var list = new List<StatusCount>
        {
            new(Count(docs.Count, "file", "files"), CheckState.Info, "Explorer documents checked in this run.", "etc-count-files"),
            new($"{N(shown)} shown", CheckState.Passed, "Blocks that reach the Explorer page model, as is or as structure.", "etc-count-shown"),
            new($"{N(missing)} missing", missing > 0 ? CheckState.Failed : CheckState.Passed, "Supported text with no place in the Explorer, or not shown in the browser.", "etc-count-missing"),
        };
        if (unsupported > 0) list.Add(new($"{N(unsupported)} not supported", CheckState.Info, "Text this Explorer does not model; each row says why. Not a failure.", "etc-count-unsupported"));
        if (ignored > 0) list.Add(new($"{N(ignored)} ignored", CheckState.Info, "Layout only (separators, code fence markers); no content.", "etc-count-ignored"));
        if (notChecked > 0) list.Add(new($"{N(notChecked)} render not checked", CheckState.NotRun, "Blocks whose «shown in browser» stage has no browser evidence. A limit, not a failure.", "etc-count-render-not-checked"));
        return list;
    }

    /// <summary>The quieter line under the counts: when it ran and what it covered.</summary>
    public static string? Note(ExplorerCoverageRun? run)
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
    public static IReadOnlyList<ExplorerCoverageProjectRow> ProjectRows(ExplorerCoverageRun? run, IReadOnlyList<string> currentProjectFiles)
    {
        var rows = new List<ExplorerCoverageProjectRow>();
        if (run is not null && run.CurrentProjectStatus != DiagnosticStatus.NotRun)
        {
            var docs = run.Documents.Where(d => d.SourceOrigin == ExplorerCoverageOrigins.CurrentProject).ToList();
            var (status, text, tooltip) = docs.Count > 0
                ? FromDocs(docs)
                : (CheckState.Failed, "Failed", run.CurrentProjectNote ?? "The current project could not be checked.");
            rows.Add(new("current-project", "Current project", docs.Count > 0 ? $"{Count(docs.Count, "file", "files")} · {DocumentLineAll(docs)}" : run.CurrentProjectNote ?? "",
                docs.Count > 0 ? "The Explorer documents imported into this browser session, checked in memory." : null, status, text, tooltip));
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
            DiagnosticStatus.NotRun => new("acceptance-zip", "Acceptance ZIP", "No Explorer document in the configured ZIP.", run.RealFixtureNote, CheckState.Info, "Nothing to check",
                run.RealFixtureNote ?? "The configured ZIP holds no Explorer document."),
            DiagnosticStatus.Fail when archive.Count == 0 => new("acceptance-zip", "Acceptance ZIP", "The configured ZIP could not be read.", run.RealFixtureNote,
                CheckState.Failed, "Failed", run.RealFixtureNote ?? "The configured ZIP could not be read."),
            DiagnosticStatus.Partial => new("acceptance-zip", "Acceptance ZIP", $"{Count(archive.Count, "file", "files")} · {DocumentLineAll(archive)}", run.RealFixtureNote,
                CheckState.Warning, "Partly checked", "More Explorer documents than the check reads in one run; the rest were not checked."),
            _ => Archive(archive, run.RealFixtureNote),
        });
        return rows;

        static ExplorerCoverageProjectRow Archive(List<ExplorerCoverageDocument> docs, string? note)
        {
            var (status, text, tooltip) = FromDocs(docs);
            return new("acceptance-zip", "Acceptance ZIP", $"{Count(docs.Count, "file", "files")} · {DocumentLineAll(docs)}", note, status, text, tooltip);
        }
    }

    private static (CheckState, string, string) FromDocs(IReadOnlyCollection<ExplorerCoverageDocument> docs)
    {
        var evaluation = ExplorerCoverageAssessment.Evaluate(docs);
        var (status, text) = State(evaluation);
        return (status, text, Tooltip(evaluation));
    }

    private static string DocumentLineAll(IReadOnlyCollection<ExplorerCoverageDocument> docs)
    {
        var missing = docs.Sum(d => d.MissingCount);
        var parts = new List<string> { Count(docs.Sum(d => d.SourceBlockCount), "block", "blocks"), missing > 0 ? $"{N(missing)} missing" : "nothing missing" };
        var render = RenderPhrase(docs);
        if (render.Length > 0) parts.Add(render);
        return string.Join(" · ", parts);
    }

    /// <summary>The current project's Explorer documents, one per role, for «Check the current project».</summary>
    public static IReadOnlyList<ExplorerCoverageSourceDocument> CurrentProjectDocuments(IWorkspaceSessionService workspace)
    {
        var list = new List<ExplorerCoverageSourceDocument>();
        void Add(string role, WorkspaceArtifact? artifact)
        {
            if (artifact is { Text.Length: > 0 } a && a.Text.Length <= ExplorerCoverageAssessment.MaxCurrentProjectChars)
                list.Add(new(role, ExplorerCoverageAssessment.SafeDisplayName(a.FileName, role), a.Text));
        }
        Add("Specification", workspace.Specification);
        Add("Constitution", workspace.Constitution);
        Add("Plan", workspace.Plan);
        Add("Tasks", workspace.Tasks);
        Add("Data Model", workspace.DataModel);
        return list;
    }

    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string Count(int n, string one, string many) => $"{N(n)} {(n == 1 ? one : many)}";
}
