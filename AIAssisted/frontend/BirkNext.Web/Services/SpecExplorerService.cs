using System.Text;
using System.Text.RegularExpressions;
#if !BIRKNEXT_SERVER // UI-only: not part of document classification, which the backend compiles too
using BirkNext.Web.GraphQL;
#endif
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

public static class SpecExplorerService
{
    // ── Regexes ───────────────────────────────────────────────────────────────

    // Spec item anchored to line start — prevents mid-sentence reference matches.
    // Keep the built-in compact forms (FR1, US2) while also accepting project IDs
    // such as ABC-123, US-A1, and JIRA-42 without requiring a global prefix list.
    private static readonly Regex SpecItemStartRe = new(
        @"^(?:[-*]\s+|>\s+)?\*{0,2}(?<id>(?:(?:FR|NFR|SC|US|UC|AC|TS|REQ)-?\d{1,4}|[A-Z][A-Z0-9]*-[A-Z0-9]*\d[A-Z0-9]*))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Spec references anywhere in text — used only for extracting linked IDs. The grammar is shared with source-test
    // reference extraction (BirkNext.Sdd.RequirementReferenceParser) so both read identifiers the same way.
    private static readonly Regex SpecRefRe = new(
        BirkNext.Sdd.RequirementReferenceParser.ReferencePattern,
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ConstitutionRuleRefRe = new(
        @"\b(PP|PS|GL|FP|MC|AC|FC|GV)-?\s*(\d{1,4})\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UserStoryInlineRe = new(
        @"^[-*]\s+(?:User Story|US|Story)\s*[:\-–]\s*(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UserStoryHeadingRe = new(
        @"^(?:User\s+Stor(?:y|ies)|Brukerhistori(?:e|er))\s*(?:#?\d+|[:\-–]|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ClarificationInlineRe = new(
        @"^[-*]\s+(?:Clarification|OPEN|TBD|Question)\s*[:\-–]?\s*(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Inline Q/A on a single line: "- Q: question text → A: answer text"
    // Supports → (U+2192), ->, –> as the Q-to-A separator.
    private static readonly Regex InlineQaRe = new(
        @"^[-*]\s+\*{0,2}Q[:\.\)]\*{0,2}\s+(.+?)\s*(?:→|->|–>)\s*\*{0,2}A[:\.\)]\*{0,2}\s+(.+)$",
        RegexOptions.Compiled);

    // Multi-line Q/A — Q on its own line: "Q: text", "**Q:** text", "1. Q: text"
    private static readonly Regex QaQuestionRe = new(
        @"^\s*(?:\d+[\.\)]\s*)?\*{0,2}Q[:\.\)]\*{0,2}\s+(.+)$",
        RegexOptions.Compiled);

    // Multi-line Q/A — A on its own line: "A: text", "**A:** text"
    private static readonly Regex QaAnswerRe = new(
        @"^\s*\*{0,2}A[:\.\)]\*{0,2}\s+(.+)$",
        RegexOptions.Compiled);

    // Traditional BDD scenario header: "**Scenario 1:** title", "Scenario: title", "### Scenario 1: Title"
    // DEF-V3-02 (2026-11-28): "Scenario" must be the whole word — a prose sentence such as "Scenarios 1 and 2 are replaced by: **Given** …" (a
    // revision note in M2LB) is not a scenario header; without the guard it became a scenario titled "s 1 and 2 are replaced by: …".
    private static readonly Regex BddScenarioRe = new(
        @"^\s*(?:[-*]\s*)?\*{0,2}Scenario(?!\p{L})\s*(?:#?\d+)?[:\*\s–-]*\*{0,2}\s*(.*?)[\*]*\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Scenario heading: "### Scenario 1: Title" or "## Scenario 1: Title"
    private static readonly Regex ScenarioHeadingRe = new(
        @"^Scenario\s*(?:#|\d+|[:\-–])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Numbered inline BDD item: "1. **Given** ..." or "1. Given ..." (Norwegian: "1. **Gitt** ...")
    private static readonly Regex NumberedBddStartRe = new(
        @"^\d+\.\s+\*{0,2}(?:Given|Gitt)\*{0,2}\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // BDD step keywords on their own line — supports English and Norwegian
    private static readonly Regex BddKeywordRe = new(
        @"^\s*(?:[-*]\s*)?\*{0,2}(Given|When|Then|And|But|Gitt|Når|Så)\*{0,2}\s+(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Entity definition in Key Entities section: "- **EntityName**: description", also with a code name: "- **Skolenærværsrapport** (`Report`): …"
    private static readonly Regex EntityDefRe = new(
        @"^[-*]\s+\*{1,2}([^\*\n]+?)\*{1,2}\s*(?:\([^)\n]*\)\s*)?:\s*(.*)?$",
        RegexOptions.Compiled);

    // Frontmatter metadata: "**Feature Branch**: value", "**Source**: value"
    private static readonly Regex MetadataRe = new(
        @"^\*{1,2}(Feature Branch|Feature|Created|Status|Source|Input|Document|Imported from|Branch)\*{1,2}\s*:\s*(.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // FR identifier — used to deduplicate sub-bullet fragments in BuildFromCandidates
    private static readonly Regex FrIdRe = new(@"(?<![\w-])FR-\d{3,4}\b", RegexOptions.Compiled);

    // ISO-date heading: "2026-03-06" — marks a Q/A decision session, not a user-story lane
    private static readonly Regex DateHeadingRe = new(@"^\d{4}-\d{2}-\d{2}\b", RegexOptions.Compiled);

    // Continuation line (2+ leading spaces)
    private static readonly Regex ContinuationRe = new(
        @"^\s{2,}", RegexOptions.Compiled);

    private static readonly Regex TableSepRe = new(
        @"^\|[\s\-\|:]+\|$", RegexOptions.Compiled);

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>Prefix of an internal user-story identity when the Specification gives none; never shown as an authored ID.</summary>
    public const string GeneratedUserStoryPrefix = "US-";

    /// <summary>"User Story 1 — Search" → "US1" (the Spec Kit convention tasks use); null when the heading carries no number.</summary>
    public static string? AuthoredUserStoryId(string title) =>
        System.Text.RegularExpressions.Regex.Match(title ?? "", @"^\s*User Story\s+(\d+)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? "US" + int.Parse(m.Groups[1].Value) : null;

    /// <summary>True for an internal id generated for a user story without an authored ID (US-ab1), never for US1 or US-001.</summary>
    public static bool IsGeneratedUserStoryId(string? id) =>
        id is not null && System.Text.RegularExpressions.Regex.IsMatch(id, @"^US-[0-9a-f]{3}$") && !System.Text.RegularExpressions.Regex.IsMatch(id, @"^US-\d{3}$");

    public static SpecTree Parse(string markdown)
    {
        var tokens = MarkdownTokenizer.Tokenize(markdown);
        var documentFingerprint = MarkdownTokenizer.DocumentFingerprint(markdown);
        var roots = new List<SpecNode>();
        var headingStack = new List<(int Level, SpecNode Node, SectionSemantics Semantics)>();

        // Health counters
        int hHeadings = 0, hReq = 0, hUs = 0, hTest = 0, hBdd = 0,
            hClr = 0, hSc = 0, hEnt = 0, hDomain = 0, hTables = 0,
            hAssumptions = 0, hEdgeCases = 0, hDecision = 0;

        // Table buffer
        var tableBuffer = new List<string>();
        int? tableStartLine = null;

        // Heading-level prose accumulator
        var contentLines = new List<string>();

        // ── Pending multi-line item ──────────────────────────────────────────
        // Used for FR/SC, Assumption, EdgeCase, Entity, ApiSurfaceItem blocks.
        // Fixed fields (Title, NodeType, SpecItemId) are set at detection time;
        // FullContent and Excerpt are set when the item is committed.
        SpecNode? pendingItem = null;
        var pendingLines = new List<string>();
        var pendingStartLine = 0;
        var pendingEndLine = 0;
        var currentLineIndex = 0;

        // ── Inline BDD accumulator ───────────────────────────────────────────
        // For numbered "1. **Given** ... **When** ... **Then** ..." items.
        // BddGiven/BddWhen/BddThen are init-only, so the node is created at commit.
        bool inInlineBdd = false;
        var inlineBddLines = new List<string>();
        var inlineBddStartLine = 0;
        var inlineBddEndLine = 0;

        // ── Traditional BDD state ────────────────────────────────────────────
        string? bddTitle = null;
        bool bddFromHeading = false; // the open scenario was started by a "Scenario N:" heading
        var bddGiven = new List<string>();
        var bddWhen = new List<string>();
        var bddThen = new List<string>();
        int bddPhase = 0; // 1=given, 2=when, 3=then
        var bddStartLine = 0;
        var bddEndLine = 0;

        // ── Multi-line Q/A state ─────────────────────────────────────────────
        string? qaQuestion = null;
        var qaAnswerLines = new List<string>();
        bool qaInAnswer = false;
        var qaStartLine = 0;
        var qaEndLine = 0;

        // ── Context helpers ───────────────────────────────────────────────────
        SectionSemantics ActiveSemantics() =>
            headingStack.Count > 0 ? headingStack[^1].Semantics : SectionSemantics.Generic;

        bool InAnyContext(SectionSemantics sem) =>
            headingStack.Any(h => h.Semantics == sem);

        SpecNode? ActiveParent() =>
            headingStack.Count > 0 ? headingStack[^1].Node : null;

        ProjectionProvenance MakeProvenance(string kind, string key, int startLine, int endLine, string sourceText) =>
            ProjectionProvenance.Create("Specification", kind, key,
                ProjectionProvenance.Source(documentFingerprint, startLine + 1, Math.Max(startLine, endLine) + 1, kind, sourceText));

        bool InClarificationsContext() => InAnyContext(SectionSemantics.Clarifications);
        bool IsInDecisionSession() => headingStack.Any(h => DateHeadingRe.IsMatch(h.Node.Title));
        // A nested "### Edge Cases" (or Assumptions / Key Entities) under "## User Scenarios & Testing" is its own section, not scenario prose
        // (2026-11-25: SkoleService's 13 edge cases were swallowed as scenario text, so the model had none).
        bool InBddContext() => (InAnyContext(SectionSemantics.UserStory) || InAnyContext(SectionSemantics.AcceptanceScenarios))
            && ActiveSemantics() is not (SectionSemantics.EdgeCases or SectionSemantics.Assumptions or SectionSemantics.KeyEntities);
        bool InKeyEntitiesContext() => InAnyContext(SectionSemantics.KeyEntities);
        bool InAssumptionsContext() => ActiveSemantics() == SectionSemantics.Assumptions;
        bool InEdgeCasesContext() => ActiveSemantics() == SectionSemantics.EdgeCases;
        bool InApiSurfaceContext() => InAnyContext(SectionSemantics.ApiSurface);

        // ── Flush helpers ─────────────────────────────────────────────────────

        void CommitPending()
        {
            if (pendingItem == null) { pendingLines.Clear(); return; }
            var par = ActiveParent();
            if (par != null)
            {
                var relevant = pendingLines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
                if (relevant.Count > 0)
                {
                    pendingItem.FullContent = string.Join("\n", pendingLines).Trim();
                    var sourceText = string.Join("\n", pendingLines).Trim();
                    var source = ProjectionProvenance.Source(documentFingerprint, pendingStartLine + 1,
                        Math.Max(pendingStartLine, pendingEndLine) + 1, pendingItem.NodeType.ToString(), sourceText);
                    pendingItem.Provenance = ProjectionProvenance.Create("Specification", pendingItem.NodeType.ToString(),
                        pendingItem.SpecItemId ?? pendingItem.Title, source);
                    var excerptRaw = StripMarkdown(relevant[0]);
                    pendingItem.Excerpt = excerptRaw.Length > 200 ? excerptRaw[..200] : excerptRaw;
                    par.Children.Add(pendingItem);
                    switch (pendingItem.NodeType)
                    {
                        case SpecNodeType.Requirement: hReq++; break;
                        case SpecNodeType.SuccessCriterion: hSc++; break;
                        case SpecNodeType.AcceptanceTest: hTest++; break;
                        case SpecNodeType.Entity: hEnt++; break;
                        case SpecNodeType.Assumption: hAssumptions++; break;
                        case SpecNodeType.EdgeCase: hEdgeCases++; break;
                        case SpecNodeType.UserStory: hUs++; break;
                    }
                }
            }
            pendingItem = null;
            pendingLines.Clear();
        }

        void CommitInlineBdd()
        {
            if (!inInlineBdd || inlineBddLines.Count == 0)
            {
                inInlineBdd = false;
                inlineBddLines.Clear();
                return;
            }
            var par = ActiveParent();
            if (par != null)
            {
                var fullText = string.Join(" ", inlineBddLines.Select(l => l.Trim()));
                fullText = Regex.Replace(fullText, @"^\d+\.\s+", "");
                var (given, when, then) = SplitInlineBdd(fullText);
                var title = StripMarkdown(given ?? fullText);
                if (title.Length > 200) title = title[..200];
                par.Children.Add(new SpecNode
                {
                    Title = title,
                    NodeType = SpecNodeType.BddScenario,
                    HeadingLevel = 0,
                    BddGiven = given,
                    BddWhen = when,
                    BddThen = then,
                    FullContent = fullText,
                    Provenance = MakeProvenance("BddScenario", title, inlineBddStartLine, inlineBddEndLine, string.Join("\n", inlineBddLines)),
                });
                hBdd++;
                hTest++;
            }
            inInlineBdd = false;
            inlineBddLines.Clear();
            inlineBddStartLine = 0;
            inlineBddEndLine = 0;
        }

        void FlushQaPair()
        {
            if (qaQuestion == null) { qaAnswerLines.Clear(); qaInAnswer = false; return; }
            var par = ActiveParent();
            if (par != null)
            {
                var answer = string.Join(" ", qaAnswerLines).Trim();
                var titleText = StripMarkdown(qaQuestion);
                if (titleText.Length > 160) titleText = titleText[..160];
                var content = string.IsNullOrEmpty(answer)
                    ? $"Q: {qaQuestion}"
                    : $"Q: {qaQuestion}\nA: {answer}";
                var isDecision = IsInDecisionSession();
                par.Children.Add(new SpecNode
                {
                    Title = titleText,
                    NodeType = isDecision ? SpecNodeType.DecisionNode : SpecNodeType.QaPair,
                    HeadingLevel = 0,
                    QuestionText = qaQuestion,
                    AnswerText = answer.Length > 0 ? answer : null,
                    FullContent = content,
                    Provenance = MakeProvenance(isDecision ? "DecisionNode" : "Clarification", titleText, qaStartLine, qaEndLine, content),
                });
                if (isDecision) hDecision++; else hClr++;
            }
            qaQuestion = null;
            qaAnswerLines.Clear();
            qaInAnswer = false;
            qaStartLine = 0;
            qaEndLine = 0;
        }

        void FlushBddScenario()
        {
            // A "Scenario N:" heading opens a scenario; without step lines under it, it is a section title, never an empty scenario.
            if (bddFromHeading && bddGiven.Count == 0 && bddWhen.Count == 0 && bddThen.Count == 0) { bddTitle = null; bddFromHeading = false; return; }
            bddFromHeading = false;
            if (bddTitle == null && bddGiven.Count == 0 && bddWhen.Count == 0 && bddThen.Count == 0)
                return;
            var par = ActiveParent();
            if (par != null)
            {
                var title = bddTitle ?? (bddGiven.Count > 0 ? bddGiven[0] : "Scenario");
                if (title.Length > 200) title = title[..200];
                var given = string.Join("\n", bddGiven);
                var when  = string.Join("\n", bddWhen);
                var then  = string.Join("\n", bddThen);
                var sb = new StringBuilder();
                if (given.Length > 0) { sb.AppendLine("Given"); foreach (var g in bddGiven) sb.AppendLine($"  {g}"); }
                if (when.Length > 0)  { sb.AppendLine("When");  foreach (var w in bddWhen)  sb.AppendLine($"  {w}"); }
                if (then.Length > 0)  { sb.AppendLine("Then");  foreach (var t in bddThen)  sb.AppendLine($"  {t}"); }
                par.Children.Add(new SpecNode
                {
                    Title = title,
                    NodeType = SpecNodeType.BddScenario,
                    HeadingLevel = 0,
                    BddGiven = given.Length > 0 ? given : null,
                    BddWhen  = when.Length > 0  ? when  : null,
                    BddThen  = then.Length > 0  ? then  : null,
                    FullContent = sb.ToString().Trim(),
                    Provenance = MakeProvenance("BddScenario", title, bddStartLine, bddEndLine, sb.ToString().Trim()),
                });
                hBdd++;
                hTest++;
            }
            bddTitle = null;
            bddGiven.Clear();
            bddWhen.Clear();
            bddThen.Clear();
            bddPhase = 0;
            bddStartLine = 0;
            bddEndLine = 0;
        }

        void FlushContent()
        {
            if (headingStack.Count == 0 || contentLines.Count == 0) { contentLines.Clear(); return; }
            var node = headingStack[^1].Node;
            var relevant = contentLines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            if (relevant.Count == 0) { contentLines.Clear(); return; }
            var full = string.Join("\n", contentLines).Trim();
            if (!string.IsNullOrEmpty(full) && string.IsNullOrEmpty(node.FullContent))
                node.FullContent = full;
            if (string.IsNullOrEmpty(node.Excerpt))
                node.Excerpt = string.Join(" ", relevant.Take(5)).Trim();
            contentLines.Clear();
        }

        void FlushAll()
        {
            FlushTableBuffer(tableBuffer, headingStack, roots, ref hTables, documentFingerprint, tableStartLine ?? 0);
            tableStartLine = null;
            CommitPending();
            CommitInlineBdd();
            FlushQaPair();
            FlushBddScenario();
            FlushContent();
        }

        // ── Main parse loop ───────────────────────────────────────────────────

        foreach (var tok in tokens)
        {
            currentLineIndex = tok.LineIndex;
            var line = tok.RawLine;

            // ── Heading ───────────────────────────────────────────────────────
            if (tok.Kind == MarkdownTokenKind.Heading)
            {
                FlushAll();
                var level = tok.HeadingLevel;
                var rawTitle = tok.Content;
                var title = StripMarkdown(rawTitle);
                var semantics = DetectSemantics(title);
                var nodeType = semantics == SectionSemantics.UserStory ? SpecNodeType.UserStory
                             : level == 1 ? SpecNodeType.Module
                             : level == 2 ? SpecNodeType.Section
                             : level == 3 ? SpecNodeType.SubSection
                             : SpecNodeType.DeepSection;
                hHeadings++;
                if (nodeType == SpecNodeType.UserStory) hUs++;
                var node = new SpecNode
                {
                    Title = title,
                    NodeType = nodeType,
                    HeadingLevel = level,
                    Semantics = semantics,
                    Provenance = MakeProvenance(nodeType.ToString(), title, tok.LineIndex, tok.LineIndex, tok.RawLine),
                };
                while (headingStack.Count > 0 && headingStack[^1].Level >= level)
                    headingStack.RemoveAt(headingStack.Count - 1);
                if (headingStack.Count == 0) roots.Add(node);
                else headingStack[^1].Node.Children.Add(node);
                headingStack.Add((level, node, semantics));
                if (ScenarioHeadingRe.IsMatch(title))
                {
                    bddTitle = ExtractScenarioTitle(title);
                    bddFromHeading = true;
                    bddStartLine = tok.LineIndex;
                    bddEndLine = tok.LineIndex;
                    bddPhase = 0;
                }
                continue;
            }

            // ── Table ─────────────────────────────────────────────────────────
            if (tok.Kind is MarkdownTokenKind.TableRow or MarkdownTokenKind.TableSeparator)
            {
                CommitPending();
                CommitInlineBdd();
                FlushQaPair();
                FlushBddScenario();
                tableBuffer.Add(tok.RawLine);
                tableStartLine ??= tok.LineIndex;
                continue;
            }
            if (tableBuffer.Count > 0)
            {
                FlushTableBuffer(tableBuffer, headingStack, roots, ref hTables, documentFingerprint, tableStartLine ?? tok.LineIndex);
                tableStartLine = null;
            }

            // ── Blank line ────────────────────────────────────────────────────
            if (tok.Kind == MarkdownTokenKind.Blank)
            {
                // Blank line terminates pending FR/SC spec items.
                if (pendingItem != null &&
                    pendingItem.NodeType is SpecNodeType.Requirement
                                        or SpecNodeType.SuccessCriterion
                                        or SpecNodeType.AcceptanceTest)
                    CommitPending();

                // Blank line terminates an inline BDD scenario.
                CommitInlineBdd();

                // Blank line terminates a multi-line Q/A that has an answer.
                if (qaInAnswer && qaAnswerLines.Count > 0)
                    FlushQaPair();

                contentLines.Add(line);
                continue;
            }

            // ── Content before any heading ────────────────────────────────────
            if (headingStack.Count == 0)
            {
                contentLines.Add(line);
                continue;
            }

            var parent = headingStack[^1].Node;

            // ── Metadata (frontmatter-style lines near top-level heading) ─────
            // Only fire when we are directly inside the H1 (headingStack depth == 1).
            if (headingStack.Count == 1)
            {
                var mm = MetadataRe.Match(line);
                if (mm.Success)
                {
                    CommitPending();
                    CommitInlineBdd();
                    var key = mm.Groups[1].Value.Trim();
                    var value = StripMarkdown(mm.Groups[2].Value.Trim());
                    parent.Children.Add(new SpecNode
                    {
                        Title = $"{key}: {value}",
                        NodeType = SpecNodeType.Metadata,
                        HeadingLevel = 0,
                        FullContent = line.Trim(),
                        Provenance = MakeProvenance("Metadata", key, tok.LineIndex, tok.LineIndex, line),
                    });
                    continue;
                }
            }

            // ── Clarifications context: Q/A handling ──────────────────────────
            if (InClarificationsContext())
            {
                // Inline format: "- Q: question → A: answer" (all on one line)
                var iqm = InlineQaRe.Match(line);
                if (iqm.Success)
                {
                    CommitPending();
                    FlushQaPair();
                    var q = iqm.Groups[1].Value.Trim();
                    var a = iqm.Groups[2].Value.Trim();
                    var titleText = StripMarkdown(q);
                    if (titleText.Length > 160) titleText = titleText[..160];
                    var isDecision = IsInDecisionSession();
                    parent.Children.Add(new SpecNode
                    {
                        Title = titleText,
                        NodeType = isDecision ? SpecNodeType.DecisionNode : SpecNodeType.QaPair,
                        HeadingLevel = 0,
                        QuestionText = q,
                        AnswerText = a,
                        FullContent = $"Q: {q}\nA: {a}",
                        Provenance = MakeProvenance(isDecision ? "DecisionNode" : "Clarification", titleText, tok.LineIndex, tok.LineIndex, line),
                    });
                    if (isDecision) hDecision++; else hClr++;
                    continue;
                }

                // Multi-line: "Q: question" starts a new pair
                var qm = QaQuestionRe.Match(line);
                if (qm.Success)
                {
                    CommitPending();
                    FlushQaPair();
                    qaQuestion = qm.Groups[1].Value.Trim();
                    qaInAnswer = false;
                    qaStartLine = tok.LineIndex;
                    qaEndLine = tok.LineIndex;
                    continue;
                }

                // Multi-line: "A: answer" belongs to the open question
                var am = QaAnswerRe.Match(line);
                if (am.Success && qaQuestion != null)
                {
                    qaAnswerLines.Add(am.Groups[1].Value.Trim());
                    qaInAnswer = true;
                    qaEndLine = tok.LineIndex;
                    continue;
                }

                // Continuation of multi-line question (before "A:")
                if (qaQuestion != null && !qaInAnswer)
                {
                    qaQuestion += " " + line.Trim();
                    qaEndLine = tok.LineIndex;
                    continue;
                }

                // Continuation of multi-line answer
                if (qaInAnswer)
                {
                    qaAnswerLines.Add(line.Trim());
                    qaEndLine = tok.LineIndex;
                    continue;
                }

                // No active Q/A state — accumulate as section content, do NOT create spec items
                contentLines.Add(line);
                continue;
            }

            // ── BDD context: acceptance scenario handling ──────────────────────
            // A structured requirement may follow the final scenario without a new section heading.
            // Let explicit spec-item identifiers leave the BDD prose branch so they retain their own node/provenance.
            if (InBddContext() && !SpecItemStartRe.IsMatch(line))
            {
                // Numbered inline BDD: "1. **Given** ..."
                if (NumberedBddStartRe.IsMatch(line))
                {
                    CommitPending();
                    CommitInlineBdd();
                    FlushBddScenario();
                    inInlineBdd = true;
                    inlineBddLines.Clear();
                    inlineBddStartLine = tok.LineIndex;
                    inlineBddEndLine = tok.LineIndex;
                    inlineBddLines.Add(line.Trim());
                    continue;
                }

                // Continuation of an in-progress inline BDD item (indented wrap)
                if (inInlineBdd)
                {
                    if (ContinuationRe.IsMatch(line))
                    {
                        inlineBddLines.Add(line.Trim());
                        inlineBddEndLine = tok.LineIndex;
                        continue;
                    }
                    // Non-indented line ends the inline BDD; fall through
                    CommitInlineBdd();
                }

                // Traditional BDD scenario header: "**Scenario 1:** title"
                var scenarioM = BddScenarioRe.Match(line);
                if (scenarioM.Success && Regex.IsMatch(line, @"Scenario", RegexOptions.IgnoreCase))
                {
                    var check = line.Replace("*", "").Replace("-", "").Trim();
                    if (!string.IsNullOrWhiteSpace(check))
                    {
                        CommitPending();
                        FlushBddScenario();
                        var rawT = scenarioM.Groups[1].Value.Trim();
                        bddTitle = string.IsNullOrEmpty(rawT)
                            ? ExtractScenarioTitle(line)
                            : StripMarkdown(rawT);
                        bddStartLine = tok.LineIndex;
                        bddEndLine = tok.LineIndex;
                        bddPhase = 0;
                        continue;
                    }
                }

                // Traditional BDD step keywords
                if (bddTitle != null)
                {
                    bddEndLine = tok.LineIndex;
                    var km = BddKeywordRe.Match(line);
                    if (km.Success)
                    {
                        bddEndLine = tok.LineIndex;
                        var keyword = km.Groups[1].Value.ToLowerInvariant();
                        var stepText = km.Groups[2].Value.Trim();
                        switch (keyword)
                        {
                            case "given":
                            case "gitt": bddGiven.Add(stepText); bddPhase = 1; break;
                            case "when":
                            case "når":  bddWhen.Add(stepText);  bddPhase = 2; break;
                            case "then":
                            case "så":  bddThen.Add(stepText);  bddPhase = 3; break;
                            default:
                                if (bddPhase == 1) bddGiven.Add(stepText);
                                else if (bddPhase == 2) bddWhen.Add(stepText);
                                else bddThen.Add(stepText);
                                break;
                        }
                        continue;
                    }
                    var cleanLine = StripMarkdown(line.TrimStart('-', '*', ' '));
                    if (!string.IsNullOrWhiteSpace(cleanLine))
                    {
                        if (bddPhase == 1) bddGiven.Add(cleanLine);
                        else if (bddPhase == 2) bddWhen.Add(cleanLine);
                        else if (bddPhase == 3) bddThen.Add(cleanLine);
                        else contentLines.Add(line);
                        continue;
                    }
                }

                // Non-BDD content within a BDD section (narrative, headers)
                contentLines.Add(line);
                continue;
            }

            // ── Key Entities context: entity definitions ───────────────────────
            if (InKeyEntitiesContext())
            {
                // Entity start: "- **EntityName**: description"
                var em = EntityDefRe.Match(line);
                if (em.Success)
                {
                    CommitPending();
                    var entityName = em.Groups[1].Value.Trim();
                    pendingItem = new SpecNode
                    {
                        Title = entityName,
                        NodeType = SpecNodeType.Entity,
                        HeadingLevel = 0,
                        SpecItemId = entityName,
                    };
                    pendingStartLine = tok.LineIndex;
                    pendingEndLine = tok.LineIndex;
                    pendingLines.Clear();
                    pendingLines.Add(line.Trim());
                    continue;
                }
                // Continuation of entity description
                if (pendingItem?.NodeType == SpecNodeType.Entity)
                {
                    pendingLines.Add(line.TrimStart());
                    pendingEndLine = tok.LineIndex;
                    continue;
                }
                contentLines.Add(line);
                continue;
            }

            // ── Assumptions context: bullet items ─────────────────────────────
            if (InAssumptionsContext())
            {
                if (tok.Kind == MarkdownTokenKind.BulletItem)
                {
                    CommitPending();
                    var bulletText = tok.Content;
                    var titleText = StripMarkdown(bulletText);
                    if (titleText.Length > 200) titleText = titleText[..200];
                    pendingItem = new SpecNode
                    {
                        Title = titleText,
                        NodeType = SpecNodeType.Assumption,
                        HeadingLevel = 0,
                    };
                    pendingStartLine = tok.LineIndex;
                    pendingEndLine = tok.LineIndex;
                    pendingLines.Clear();
                    pendingLines.Add(bulletText);
                    continue;
                }
                if (pendingItem?.NodeType == SpecNodeType.Assumption)
                {
                    pendingLines.Add(line.TrimStart());
                    pendingEndLine = tok.LineIndex;
                    continue;
                }
                contentLines.Add(line);
                continue;
            }

            // ── Edge Cases context: bullet items ──────────────────────────────
            if (InEdgeCasesContext())
            {
                if (tok.Kind == MarkdownTokenKind.BulletItem)
                {
                    CommitPending();
                    var bulletText = tok.Content;
                    var titleText = StripMarkdown(bulletText);
                    if (titleText.Length > 200) titleText = titleText[..200];
                    pendingItem = new SpecNode
                    {
                        Title = titleText,
                        NodeType = SpecNodeType.EdgeCase,
                        HeadingLevel = 0,
                    };
                    pendingStartLine = tok.LineIndex;
                    pendingEndLine = tok.LineIndex;
                    pendingLines.Clear();
                    pendingLines.Add(bulletText);
                    continue;
                }
                if (pendingItem?.NodeType == SpecNodeType.EdgeCase)
                {
                    pendingLines.Add(line.TrimStart());
                    pendingEndLine = tok.LineIndex;
                    continue;
                }
                contentLines.Add(line);
                continue;
            }

            // ── API Surface context: bullet items ─────────────────────────────
            if (InApiSurfaceContext())
            {
                if (tok.Kind == MarkdownTokenKind.BulletItem)
                {
                    CommitPending();
                    var bulletText = tok.Content;
                    var titleText = StripMarkdown(bulletText);
                    if (titleText.Length > 200) titleText = titleText[..200];
                    pendingItem = new SpecNode
                    {
                        Title = titleText,
                        NodeType = SpecNodeType.ApiSurfaceItem,
                        HeadingLevel = 0,
                    };
                    pendingStartLine = tok.LineIndex;
                    pendingEndLine = tok.LineIndex;
                    pendingLines.Clear();
                    pendingLines.Add(bulletText);
                    continue;
                }
                if (pendingItem?.NodeType == SpecNodeType.ApiSurfaceItem)
                {
                    if (ContinuationRe.IsMatch(line))
                    {
                        pendingLines.Add(line.TrimStart());
                        pendingEndLine = tok.LineIndex;
                        continue;
                    }
                    // Non-indented line ends the API Surface bullet
                    CommitPending();
                }
                contentLines.Add(line);
                continue;
            }

            // ── SpecItem at line start (FR / SC / US / AC / TS / REQ / NFR) ───
            {
                var sm = SpecItemStartRe.Match(line);
                if (sm.Success)
                {
                    CommitPending();
                    var itemId = NormalizeSpecItemId(sm.Groups["id"].Value);
                    var nodeType = GetSpecNodeType(itemId);
                    var rawTitle = StripMarkdown(line.Trim().TrimStart('-', '*', '>', ' '));
                    if (rawTitle.Length > 200) rawTitle = rawTitle[..200];
                    pendingItem = new SpecNode
                    {
                        Title = rawTitle,
                        NodeType = nodeType,
                        HeadingLevel = 0,
                        SpecItemId = itemId,
                    };
                    pendingStartLine = tok.LineIndex;
                    pendingEndLine = tok.LineIndex;
                    pendingLines.Clear();
                    pendingLines.Add(line.Trim());
                    continue;
                }
            }

            // ── Continuation of a pending FR / SC spec item ───────────────────
            if (pendingItem != null &&
                pendingItem.NodeType is SpecNodeType.Requirement
                                    or SpecNodeType.SuccessCriterion
                                    or SpecNodeType.AcceptanceTest)
            {
                pendingLines.Add(line);
                pendingEndLine = tok.LineIndex;
                continue;
            }

            // ── Inline user story (fallback for list-form user stories) ────────
            var um = UserStoryInlineRe.Match(line);
            if (um.Success)
            {
                CommitPending();
                var title = StripMarkdown(um.Groups[1].Value.Trim());
                parent.Children.Add(new SpecNode
                {
                    Title = title,
                    NodeType = SpecNodeType.UserStory,
                    HeadingLevel = 0,
                    Provenance = ProjectionProvenance.Create("Specification", "UserStory", title,
                        ProjectionProvenance.Source(documentFingerprint, tok.LineIndex + 1, tok.LineIndex + 1, "UserStory", tok.RawLine)),
                });
                hUs++;
                continue;
            }

            // ── Inline clarification (fallback — only outside clarification sections)
            var cm = ClarificationInlineRe.Match(line);
            if (cm.Success)
            {
                CommitPending();
                var title = StripMarkdown(cm.Groups[1].Value.Trim());
                parent.Children.Add(new SpecNode
                {
                    Title = title,
                    NodeType = SpecNodeType.Clarification,
                    HeadingLevel = 0,
                    Provenance = ProjectionProvenance.Create("Specification", "Clarification", title,
                        ProjectionProvenance.Source(documentFingerprint, tok.LineIndex + 1, tok.LineIndex + 1, "Clarification", tok.RawLine)),
                });
                hClr++;
                continue;
            }

            // ── Default: heading-level prose accumulator ──────────────────────
            contentLines.Add(line);
        }

        // ── EOF flushes ───────────────────────────────────────────────────────
        FlushAll();

        foreach (var root in roots)
            PropagateStats(root);

        var parsedTree = new SpecTree
        {
            Roots = roots,
            Health = new SpecHealth
            {
                TotalHeadings  = hHeadings,
                Requirements   = hReq,
                UserStories    = hUs,
                Tests          = hTest,
                BddScenarios   = hBdd,
                Clarifications = hClr,
                Decisions      = hDecision,
                SuccessCriteria = hSc,
                Entities       = hEnt,
                DomainItems    = hDomain,
                TablesDetected = hTables,
                Assumptions    = hAssumptions,
                EdgeCases      = hEdgeCases,
            },
        };
        parsedTree.UnmappedSourceBlocks.AddRange(MarkdownTokenizer.FindUnrepresentedBlocks(markdown, parsedTree));
        return parsedTree;
    }

    // ── Inline BDD splitter ───────────────────────────────────────────────────
    // Splits "Given X, When Y, Then Z" into (X, Y, Z). The keywords are the bold-marked ones when the item uses bold ("**Given** …"), otherwise
    // capitalised keywords only: a lowercase "when"/"then" inside a clause ("saves and then reloads") is prose, never a step boundary. A keyword may
    // be followed by a colon. Everything after Then (including "And …"/"But …" clauses and continuation lines) stays in Then; a step that is
    // absent in the source stays null — it is never manufactured.

    // Norwegian keywords count as the same steps: Gitt = Given, Når/Naar = When, Så/Saa = Then (M2LB Frontend specifications).
    private static readonly Regex BoldBddKeyword = new(@"\*\*\s*(Given|When|Then|Gitt|Når|Naar|Så|Saa)\s*\*\*\s*:?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PlainBddKeyword = new(@"\b(Given|When|Then|Gitt|Når|Så)\b\s*:?", RegexOptions.Compiled);

    private static string BddStep(string keyword) => keyword.ToLowerInvariant() switch
    {
        "gitt" => "given", "når" or "naar" => "when", "så" or "saa" => "then", var k => k,
    };

    internal static (string? Given, string? When, string? Then) SplitInlineBdd(string text)
    {
        var bold = BoldBddKeyword.Matches(text);
        var marks = (bold.Count > 0 ? bold : PlainBddKeyword.Matches(text))
            .Select(m => (Key: BddStep(m.Groups[1].Value), m.Index, End: m.Index + m.Length)).ToList();
        var given = marks.FirstOrDefault(m => m.Key == "given");
        var hasGiven = given.Key is not null;
        var when = marks.FirstOrDefault(m => m.Key == "when" && (!hasGiven || m.Index > given.Index));
        var hasWhen = when.Key is not null;
        var after = hasWhen ? when.Index : hasGiven ? given.Index : -1;
        var then = marks.FirstOrDefault(m => m.Key == "then" && m.Index > after);
        var hasThen = then.Key is not null;

        string? Segment((string Key, int Index, int End) mark, bool present, params (string Key, int Index, int End)[] next)
        {
            if (!present) return null;
            var stop = next.Where(n => n.Key is not null && n.Index > mark.Index).Select(n => n.Index).DefaultIfEmpty(text.Length).Min();
            var value = Regex.Replace(text[mark.End..stop], @"\*+", "").Trim().TrimEnd(',', ';', ' ');
            return value.Length == 0 ? null : value;
        }

        return (Segment(given, hasGiven, when, then), Segment(when, hasWhen, then), Segment(then, hasThen));
    }

    // ── Semantic section detection ────────────────────────────────────────────

    private static SectionSemantics DetectSemantics(string title)
    {
        var t = title.ToLowerInvariant().Trim();

        // ISO-date headings (e.g. "2026-03-06 Q/A Session") are decision sessions
        if (DateHeadingRe.IsMatch(title)) return SectionSemantics.Clarifications;
        if (UserStoryHeadingRe.IsMatch(title)) return SectionSemantics.UserStory;
        // Scenario headings (e.g. "Scenario 1: Title") are treated like user stories
        if (ScenarioHeadingRe.IsMatch(title)) return SectionSemantics.UserStory;
        if (Regex.IsMatch(t, @"\bclarification"))  return SectionSemantics.Clarifications;
        if (Regex.IsMatch(t, @"\bedge\s+case"))    return SectionSemantics.EdgeCases;
        if (Regex.IsMatch(t, @"\bassumption"))     return SectionSemantics.Assumptions;
        if (Regex.IsMatch(t, @"\bapi\s+surface|\bapi\b.*\binterface|\bapi\b.*\bdesign"))
            return SectionSemantics.ApiSurface;
        if (Regex.IsMatch(t, @"\bobservabilit"))   return SectionSemantics.Observability;
        if (Regex.IsMatch(t, @"\bsecurity\b|\baccess\s+control")) return SectionSemantics.Security;
        if (Regex.IsMatch(t, @"\bperformance\b|\bscalab"))        return SectionSemantics.Performance;
        if (Regex.IsMatch(t, @"\bacceptance\s+scenario|\bscenarios?\b"))
            return SectionSemantics.AcceptanceScenarios;
        if (Regex.IsMatch(t, @"\bfunctional\s+req|\brequirements?\b"))
            return SectionSemantics.RequirementsSection;
        if (Regex.IsMatch(t, @"\bsuccess\s+criteri|\bmeasurable\s+outcome"))
            return SectionSemantics.SuccessCriteriaSection;
        if (Regex.IsMatch(t, @"\bkey\s+entit|\bentities\b"))
            return SectionSemantics.KeyEntities;
        if (Regex.IsMatch(t, @"\bdomain\s+event"))
            return SectionSemantics.DomainEvents;
        if (Regex.IsMatch(t, @"\binfrastructure"))
            return SectionSemantics.Infrastructure;
        if (Regex.IsMatch(t, @"\bexternal\s+system"))
            return SectionSemantics.ExternalSystems;
        if (Regex.IsMatch(t, @"\bintegration\s+point"))
            return SectionSemantics.IntegrationPoints;

        return SectionSemantics.Generic;
    }

    private static string ExtractScenarioTitle(string line)
    {
        var m = Regex.Match(line, @"Scenario\s*\d*[:\s–-]+\*{0,2}\s*(.+?)[\*]*\s*$",
            RegexOptions.IgnoreCase);
        return m.Success ? StripMarkdown(m.Groups[1].Value.Trim()) : "Scenario";
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static void FlushTableBuffer(
        List<string> buffer,
        List<(int Level, SpecNode Node, SectionSemantics Semantics)> stack,
        List<SpecNode> roots,
        ref int hTables,
        string documentFingerprint,
        int startLine)
    {
        if (buffer.Count < 2) { buffer.Clear(); return; }
        var tableNode = ParseTable(buffer, ref hTables, documentFingerprint, startLine);
        if (tableNode is not null)
        {
            if (stack.Count > 0) stack[^1].Node.Children.Add(tableNode);
            else roots.Add(tableNode);
        }
        buffer.Clear();
    }

    private static SpecNode? ParseTable(List<string> lines, ref int tableCount, string documentFingerprint, int startLine)
    {
        if (lines.Count < 2) return null;
        var headers = SplitCells(lines[0]);
        if (headers.Count == 0) return null;
        var dataStart = TableSepRe.IsMatch(lines[1]) ? 2 : 1;
        if (dataStart >= lines.Count) return null;

        var tableKind = ClassifyTable(headers);
        var title = "Table: " + string.Join(" | ", headers.Take(3));
        var tableNode = new SpecNode
        {
            Title = title,
            NodeType = SpecNodeType.TableSection,
            HeadingLevel = 0,
            TableKind = tableKind,
            ColumnHeaders = headers,
            Provenance = ProjectionProvenance.Create("Specification", "TableSection", title,
                ProjectionProvenance.Source(documentFingerprint, startLine + 1, startLine + lines.Count, "Table", string.Join("\n", lines))),
        };

        for (var i = dataStart; i < lines.Count; i++)
        {
            var cells = SplitCells(lines[i]);
            if (cells.Count == 0) continue;
            var cellText = string.Join(" ", cells);
            var specRefs = ExtractSpecRefs(cellText);
            var rowTitle = cells[0].Length > 120 ? cells[0][..120] : cells[0];
            if (string.IsNullOrWhiteSpace(rowTitle))
                rowTitle = cellText.Length > 120 ? cellText[..120] : cellText;

            tableNode.Children.Add(new SpecNode
            {
                Title = rowTitle,
                NodeType = SpecNodeType.TableRow,
                HeadingLevel = 0,
                CellValues = cells,
                LinkedSpecItemIds = specRefs,
                Provenance = ProjectionProvenance.Create("Specification", "TableRow", $"{title}:{i}",
                    ProjectionProvenance.Source(documentFingerprint, startLine + i + 1, startLine + i + 1, "TableRow", lines[i])),
            });
        }

        if (tableNode.Children.Count == 0) return null;
        tableCount++;
        return tableNode;
    }

    private static TableType ClassifyTable(List<string> headers)
    {
        var joined = string.Join(" ", headers).ToLowerInvariant();
        if (Regex.IsMatch(joined, @"\bsc\b|success criteria|criterion")) return TableType.Traceability;
        if (Regex.IsMatch(joined, @"\bfr\b|requirement"))                return TableType.RequirementMap;
        if (Regex.IsMatch(joined, @"\bus\b|user stor"))                  return TableType.UserStoryMap;
        if (Regex.IsMatch(joined, @"\bts\b|\btc\b|test case|expected"))  return TableType.TestMapping;
        if (Regex.IsMatch(joined, @"entity|field|\btype\b|attribute|property")) return TableType.EntityModel;
        if (Regex.IsMatch(joined, @"endpoint|\bmethod\b|\bpath\b|operation"))   return TableType.ApiSpec;
        if (Regex.IsMatch(joined, @"depend|prerequisite|blocking"))      return TableType.DependencyMap;
        return TableType.Generic;
    }

    private static List<string> ExtractSpecRefs(string text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (Match m in SpecRefRe.Matches(text))
        {
            var key = NormalizeSpecItemId(m.Groups["id"].Value);
            if (seen.Add(key)) result.Add(key);
        }
        return result;
    }

    private static List<string> SplitCells(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|')) trimmed = trimmed[..^1];
        return [.. trimmed.Split('|').Select(c => c.Trim()).Where(c => c.Length > 0)];
    }

    private static void PropagateStats(SpecNode node)
    {
        node.ReqCount = 0;
        node.UserStoryCount = 0;
        node.TestCount = 0;
        node.ClarCount = 0;
        node.ScCount = 0;
        node.DecisionCount = 0;
        node.TotalDescendants = 0;

        foreach (var child in node.Children)
        {
            if (child.HeadingLevel == 0 && child.Children.Count == 0)
            {
                switch (child.NodeType)
                {
                    case SpecNodeType.Requirement:   node.ReqCount++;  break;
                    case SpecNodeType.UserStory:     node.UserStoryCount++; break;
                    case SpecNodeType.AcceptanceTest:
                    case SpecNodeType.BddScenario:  node.TestCount++; break;
                    case SpecNodeType.Clarification:
                    case SpecNodeType.QaPair:       node.ClarCount++; break;
                    case SpecNodeType.SuccessCriterion: node.ScCount++; break;
                    case SpecNodeType.DecisionNode: node.DecisionCount++; break;
                    // Assumption, EdgeCase, Entity, Metadata, ApiSurfaceItem:
                    // counted in TotalDescendants but intentionally excluded from
                    // req/test/clr semantic counts so they don't inflate those metrics.
                }
                node.TotalDescendants++;
            }
            else
            {
                PropagateStats(child);
                node.ReqCount       += child.ReqCount;
                node.UserStoryCount += child.UserStoryCount;
                node.TestCount      += child.TestCount;
                node.ClarCount      += child.ClarCount;
                node.ScCount        += child.ScCount;
                node.DecisionCount  += child.DecisionCount;
                node.TotalDescendants += child.TotalDescendants + 1;
            }
        }
    }

    private static bool IsDecisionHeadingTitle(string heading)
    {
        if (DateHeadingRe.IsMatch(heading)) return true;
        var lower = heading.ToLowerInvariant();
        return lower.StartsWith("q/a", StringComparison.Ordinal)
            || lower.StartsWith("q&a", StringComparison.Ordinal)
            || lower.StartsWith("decisions", StringComparison.Ordinal)
            || (lower.Contains("clarification") && lower.Contains("session"));
    }

    private static string StripMarkdown(string s) =>
        Regex.Replace(s, @"[*_`#\[\]]", "").Trim();

    // ── Tree navigation utilities ─────────────────────────────────────────────

    public static SpecNode? FindNode(IEnumerable<SpecNode> nodes, string id)
    {
        foreach (var node in nodes)
        {
            if (node.Id == id) return node;
            var found = FindNode(node.Children, id);
            if (found is not null) return found;
        }
        return null;
    }

    public static List<(SpecNode Node, int Depth, bool IsMatch)> GetFlatVisible(
        IEnumerable<SpecNode> roots,
        HashSet<string> expandedIds,
        string searchQuery)
    {
        var result = new List<(SpecNode, int, bool)>();
        HashSet<string>? matchIds = null;
        HashSet<string>? ancestorIds = null;

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            matchIds = [];
            ancestorIds = [];
            CollectMatches(roots, searchQuery, matchIds, ancestorIds, []);
        }

        foreach (var root in roots)
            FlattenNode(root, 0, result, expandedIds, matchIds, ancestorIds);

        return result;
    }

    private static void FlattenNode(
        SpecNode node, int depth,
        List<(SpecNode, int, bool)> result,
        HashSet<string> expanded,
        HashSet<string>? matchIds,
        HashSet<string>? ancestorIds)
    {
        var isMatch    = matchIds?.Contains(node.Id) ?? false;
        var isAncestor = ancestorIds?.Contains(node.Id) ?? false;

        if (matchIds is not null && !isMatch && !isAncestor) return;

        result.Add((node, depth, isMatch));

        var forceExpand = matchIds is not null && isAncestor;
        if ((expanded.Contains(node.Id) || forceExpand) && node.Children.Count > 0)
            foreach (var child in node.Children)
                FlattenNode(child, depth + 1, result, expanded, matchIds, ancestorIds);
    }

    private static bool CollectMatches(
        IEnumerable<SpecNode> nodes, string query,
        HashSet<string> matchIds, HashSet<string> ancestorIds,
        List<string> path)
    {
        var anyMatch = false;
        foreach (var node in nodes)
        {
            var isMatch =
                node.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (node.SpecItemId?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (node.QuestionText?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (node.AnswerText?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (node.FullContent?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (node.BddGiven?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (node.BddWhen?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (node.BddThen?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

            path.Add(node.Id);
            var childMatch = CollectMatches(node.Children, query, matchIds, ancestorIds, path);
            path.RemoveAt(path.Count - 1);

            if (isMatch || childMatch)
            {
                if (isMatch) matchIds.Add(node.Id);
                foreach (var id in path) ancestorIds.Add(id);
                anyMatch = true;
            }
        }
        return anyMatch;
    }

    public static HashSet<string> GetDefaultExpanded(IEnumerable<SpecNode> roots)
    {
        var expanded = new HashSet<string>();
        var collapseSemantics = new HashSet<SectionSemantics>
        {
            SectionSemantics.Clarifications,
            SectionSemantics.EdgeCases,
            SectionSemantics.Assumptions,
            SectionSemantics.ApiSurface,
            SectionSemantics.KeyEntities,
            SectionSemantics.Observability,
            SectionSemantics.Security,
            SectionSemantics.Performance,
        };

        foreach (var root in roots)
        {
            expanded.Add(root.Id);
            foreach (var l2 in root.Children)
            {
                if (l2.HeadingLevel <= 0) continue;
                if (collapseSemantics.Contains(l2.Semantics)) continue;
                expanded.Add(l2.Id);
            }
        }
        return expanded;
    }

    // ── Candidate-based tree (fallback when markdown has no headings) ─────────

#if !BIRKNEXT_SERVER // UI-only: not part of document classification, which the backend compiles too
    public static SpecTree BuildFromCandidates(IReadOnlyList<ExtractionCandidate> candidates)
    {
        if (candidates.Count == 0) return new SpecTree();

        var roots = new List<SpecNode>();
        int reqCount = 0, testCount = 0, clrCount = 0, decisionCount = 0;

        var hasContext = candidates.Any(c => !string.IsNullOrWhiteSpace(c.ContextHeading));

        if (hasContext)
        {
            var groups = candidates
                .GroupBy(c => string.IsNullOrWhiteSpace(c.ContextHeading) ? "(Uncategorized)" : c.ContextHeading!)
                .OrderBy(g => g.Key == "(Uncategorized)" ? "￿" : g.Key);

            foreach (var g in groups)
            {
                var section = new SpecNode { Title = g.Key, NodeType = SpecNodeType.Section, HeadingLevel = 2 };

                if (g.Key != "(Uncategorized)" && IsDecisionHeadingTitle(g.Key))
                {
                    // All candidates under decision headings (ISO-date Q/A sessions) become DecisionNode
                    foreach (var c in g)
                    {
                        section.Children.Add(new SpecNode
                        {
                            Title = c.Title.Length > 200 ? c.Title[..200] : c.Title,
                            NodeType = SpecNodeType.DecisionNode,
                            HeadingLevel = 0,
                        });
                        decisionCount++;
                    }
                }
                else
                {
                    // Non-decision heading: deduplicate requirements by FR-ID to eliminate sub-bullet fragments
                    var seenFrIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var normalized = g
                        .Where(c =>
                        {
                            if (c.Classification != ScenarioKind.Requirement) return true;
                            var m = FrIdRe.Match(c.Title);
                            return !m.Success || seenFrIds.Add(m.Value);
                        })
                        .ToList();
                    AddKindSubGroups(section.Children, normalized, headingLevel: 3, ref reqCount, ref testCount, ref clrCount);
                }

                if (section.Children.Count > 0) roots.Add(section);
            }
        }
        else
        {
            // No context headings — normalize requirements globally by FR-ID and wrap under a
            // synthetic root heading so no artifact node appears at document root level.
            var seenFrIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var normalized = candidates
                .Where(c =>
                {
                    if (c.Classification != ScenarioKind.Requirement) return true;
                    var m = FrIdRe.Match(c.Title);
                    return !m.Success || seenFrIds.Add(m.Value);
                })
                .ToList();
            var wrapper = new SpecNode { Title = "Extracted Artifacts", NodeType = SpecNodeType.Section, HeadingLevel = 2 };
            AddKindSubGroups(wrapper.Children, normalized, headingLevel: 3, ref reqCount, ref testCount, ref clrCount);
            if (wrapper.Children.Count > 0) roots.Add(wrapper);
        }

        foreach (var root in roots) PropagateStats(root);

        return new SpecTree
        {
            Roots = roots,
            Health = new SpecHealth
            {
                TotalHeadings  = roots.Count,
                Requirements   = reqCount,
                Tests          = testCount,
                Clarifications = clrCount,
                Decisions      = decisionCount,
            },
        };
    }
#endif

#if !BIRKNEXT_SERVER // UI-only: not part of document classification, which the backend compiles too
    private static void AddKindSubGroups(
        List<SpecNode> target,
        List<ExtractionCandidate> candidates,
        int headingLevel,
        ref int reqCount, ref int testCount, ref int clrCount)
    {
        var nodeType = headingLevel <= 2 ? SpecNodeType.Section : SpecNodeType.SubSection;
        var ordered = candidates
            .GroupBy(c => c.Classification)
            .OrderBy(g => g.Key switch
            {
                ScenarioKind.Requirement => 0,
                ScenarioKind.Test => 1,
                _ => 2,
            });

        foreach (var kg in ordered)
        {
            var label = kg.Key switch
            {
                ScenarioKind.Requirement => "Requirements",
                ScenarioKind.Test => "Tests",
                _ => "Clarifications",
            };

            var group = new SpecNode { Title = label, NodeType = nodeType, HeadingLevel = headingLevel };

            foreach (var c in kg)
            {
                var itemType = c.Classification switch
                {
                    ScenarioKind.Requirement => SpecNodeType.Requirement,
                    ScenarioKind.Test => SpecNodeType.AcceptanceTest,
                    _ => SpecNodeType.Clarification,
                };
                group.Children.Add(new SpecNode
                {
                    Title = c.Title.Length > 200 ? c.Title[..200] : c.Title,
                    NodeType = itemType,
                    HeadingLevel = 0,
                });
                switch (c.Classification)
                {
                    case ScenarioKind.Requirement: reqCount++; break;
                    case ScenarioKind.Test: testCount++; break;
                    default: clrCount++; break;
                }
            }

            if (group.Children.Count > 0) target.Add(group);
        }
    }
#endif

    // ── Semantic Model Building ─────────────────────────────────────────────────

    /// <summary>
    /// Build the canonical SpecificationSemanticModel from parsed spec tree.
    /// This is the single source of truth for all specification review pages.
    /// </summary>
    public static SpecificationSemanticModel BuildSemanticModel(SpecTree specTree, string markdown)
    {
        var model = new SpecificationSemanticModel
        {
            Title = ExtractTitle(specTree),
            Feature = ExtractMetadata(specTree, "Feature"),
            Branch = ExtractMetadata(specTree, "Branch"),
            Status = ExtractMetadata(specTree, "Status"),
            Created = ExtractMetadata(specTree, "Created"),
            Inputs = ExtractInputs(specTree),
        };

        // Extract semantic elements from the tree
        var userStories = ExtractUserStories(specTree);
        var requirements = ExtractRequirements(specTree);
        // The requirement's own functional area as the source writes it (bold line or sub-heading under the requirements heading), 2026-11-25.
        var sections = BirkNext.Sdd.RequirementSections.Read(markdown);
        foreach (var r in requirements) if (sections.Find(r.Id)?.Section is { } area) r.Category = area;
        var successCriteria = ExtractSuccessCriteria(specTree);
        var acceptanceScenarios = ExtractAcceptanceScenarios(specTree);
        var clarifications = ExtractClarifications(specTree);
        var edgeCases = ExtractEdgeCases(specTree);
        var assumptions = ExtractAssumptions(specTree);
        var securityConsiderations = ExtractSecurityConsiderations(specTree);
        var entities = ExtractEntities(specTree);

        // Build semantic relationships
        LinkUserStoriesToRequirements(userStories, requirements);
        LinkRequirementsToSuccessCriteria(requirements, successCriteria);
        LinkUserStoriesToAcceptanceScenarios(userStories, acceptanceScenarios);
        LinkUserStoriesToAcceptanceScenariosStructurally(specTree, userStories, acceptanceScenarios);
        LinkRequirementsToAcceptanceScenarios(requirements, acceptanceScenarios);
        LinkClarifications(clarifications, userStories, requirements, successCriteria);
        LinkSecurityToRequirements(securityConsiderations, requirements);
        LinkEdgeCasesToRequirements(edgeCases, requirements);
        AnnotateClarifications(clarifications, markdown);
        var (dependencies, outOfScope) = ExtractBoundaries(markdown, requirements);

        return new SpecificationSemanticModel
        {
            Title = model.Title,
            Feature = model.Feature,
            Branch = model.Branch,
            Status = model.Status,
            Created = model.Created,
            Inputs = model.Inputs,
            UserStories = userStories,
            Requirements = requirements,
            SuccessCriteria = successCriteria,
            AcceptanceScenarios = acceptanceScenarios,
            Clarifications = clarifications,
            EdgeCases = edgeCases,
            Assumptions = assumptions,
            SecurityConsiderations = securityConsiderations,
            KeyEntities = entities,
            Dependencies = dependencies,
            OutOfScope = outOfScope,
        };
    }

    private static readonly Regex ClarificationStatusRe = new(@"\*(?<kind>Superseded|Amended)\b(?<note>[^*]*)\*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SessionHeadingRe = new(@"^#{2,5}\s+Session\s+(?<date>\d{4}-\d{2}-\d{2})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// The session and the source's own status of each clarification (2026-11-25): "*Superseded …*" / "*Amended …*" in the answer. The question
    /// line is located in the text to find its "#### Session yyyy-mm-dd" heading. Nothing is inferred from position.
    /// </summary>
    private static void AnnotateClarifications(List<SemanticClarification> clarifications, string markdown)
    {
        var lines = (markdown ?? "").Replace("\r\n", "\n").Split('\n');
        string? session = null;
        var sessionOfLine = new string?[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            if (SessionHeadingRe.Match(lines[i]) is { Success: true } m) session = m.Groups["date"].Value;
            else if (lines[i].StartsWith("## ", StringComparison.Ordinal)) session = null;
            sessionOfLine[i] = session;
        }
        foreach (var c in clarifications)
        {
            var probe = c.Question.Length > 40 ? c.Question[..40] : c.Question;
            var at = Array.FindIndex(lines, l => probe.Length > 0 && l.Contains(probe, StringComparison.Ordinal));
            if (at >= 0) c.Session = sessionOfLine[at];
            if (ClarificationStatusRe.Match(c.Answer ?? "") is { Success: true } s)
            {
                c.Status = s.Groups["kind"].Value.StartsWith("S", StringComparison.OrdinalIgnoreCase) ? SemanticClarification.Superseded : SemanticClarification.Amended;
                c.StatusNote = (s.Groups["kind"].Value + s.Groups["note"].Value).Trim();
            }
        }
    }

    /// <summary>
    /// «Dependencies &amp; Open Items» (table rows or bullets) and «Out of Scope» (bullets), read from the same text the tree came from (2026-11-25).
    /// Supporting context only: a dependency informs preparation, an out-of-scope item marks a boundary; neither is a requirement or a test.
    /// </summary>
    private static (List<SemanticDependency>, List<SemanticScopeItem>) ExtractBoundaries(string markdown, List<SemanticRequirement> requirements)
    {
        var lines = (markdown ?? "").Replace("\r\n", "\n").Split('\n');
        var deps = new List<SemanticDependency>(); var scope = new List<SemanticScopeItem>();
        string? section = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (Regex.IsMatch(line, @"^#{1,3}\s"))
            {
                var title = line.TrimStart('#').Trim().ToLowerInvariant();
                section = Regex.IsMatch(title, @"^(dependencies|open items|avhengigheter)") ? "deps" : Regex.IsMatch(title, @"^(out of scope|utenfor omfang)") ? "scope" : null;
                continue;
            }
            if (section == "deps" && line.StartsWith('|') && !Regex.IsMatch(line, @"^\|\s*-{2,}") && !Regex.IsMatch(line, @"^\|\s*ID\s*\|", RegexOptions.IgnoreCase))
            {
                var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToList();
                if (cells.Count < 2) continue;
                var withdrawn = cells[0].StartsWith("~~", StringComparison.Ordinal);
                string Clean(string v) => v.Replace("~~", "").Trim();
                var statement = Clean(cells[1]);
                deps.Add(new SemanticDependency
                {
                    Id = Clean(cells[0]), Statement = statement, Owner = cells.Count > 2 ? Clean(cells[2]) : null, Blocks = cells.Count > 3 ? Clean(cells[3]) : null,
                    Closed = Regex.IsMatch(statement, @"\*\*\s*Closed\b", RegexOptions.IgnoreCase), Withdrawn = withdrawn, Line = i + 1,
                    RequirementIds = [.. requirements.Where(r => CanLinkByReference(line, r.Id)).Select(r => r.Id)],
                });
            }
            else if (section == "deps" && Regex.IsMatch(line, @"^[-*]\s+"))
                deps.Add(new SemanticDependency { Id = $"D{deps.Count + 1}", Statement = StripMarkdown(line[1..].Trim()), Line = i + 1,
                    RequirementIds = [.. requirements.Where(r => CanLinkByReference(line, r.Id)).Select(r => r.Id)] });
            else if (section == "scope" && Regex.IsMatch(line, @"^[-*]\s+"))
                scope.Add(new SemanticScopeItem { Text = StripMarkdown(line[1..].Trim()), Line = i + 1 });
            else if (section == "scope" && scope.Count > 0 && lines[i].StartsWith("  ", StringComparison.Ordinal) && line.Trim().Length > 0)
                scope[^1] = new SemanticScopeItem { Text = scope[^1].Text + " " + line.Trim(), Line = scope[^1].Line };
        }
        return (deps, scope);
    }

    private static string ExtractTitle(SpecTree tree)
    {
        var h1 = tree.Roots.FirstOrDefault(n => n.HeadingLevel == 1);
        return h1?.Title ?? "Specification";
    }

    private static string? ExtractMetadata(SpecTree tree, string key)
    {
        var allNodes = AllNodes(tree.Roots);
        var metaNode = allNodes.FirstOrDefault(n => n.NodeType == SpecNodeType.Metadata && n.Title.Contains(key, StringComparison.OrdinalIgnoreCase));
        return metaNode?.FullContent?.Split(':', 2).LastOrDefault()?.Trim();
    }

    private static List<string> ExtractInputs(SpecTree tree)
    {
        var allNodes = AllNodes(tree.Roots);
        var inputs = new List<string>();
        var inputSection = allNodes.FirstOrDefault(n => n.Title.Contains("Input", StringComparison.OrdinalIgnoreCase));
        if (inputSection != null)
            inputs.AddRange(inputSection.Children.Where(c => !string.IsNullOrWhiteSpace(c.Title)).Select(c => c.Title));
        return inputs;
    }

    private static List<SemanticUserStory> ExtractUserStories(SpecTree tree)
    {
        var userStories = new List<SemanticUserStory>();
        var allNodes = AllNodes(tree.Roots);
        var usNodes = allNodes.Where(n => n.NodeType == SpecNodeType.UserStory).ToList();
        var ordinal = 0;

        foreach (var usNode in usNodes)
        {
            // A real story heading ("### User Story 6 - …", "### Brukerhistorie 1 — …"); an in-text reference ("[US-A3]") or a "Scenario N:" heading is not.
            var heading = usNode.HeadingLevel > 0 && !ScenarioHeadingRe.IsMatch(usNode.Title);
            var parts = StoryParts(usNode.FullContent);
            var authored = usNode.SpecItemId is { Length: > 0 } item ? NormalizeSpecItemId(item) : AuthoredUserStoryId(usNode.Title) ?? AuthoredStoryNumber(usNode.Title);
            var story = new SemanticUserStory
            {
                Id = usNode.SpecItemId ?? AuthoredUserStoryId(usNode.Title) ?? GeneratedUserStoryPrefix + usNode.Id[..3],
                Title = usNode.Title,
                Description = heading ? parts.Description ?? usNode.FullContent : usNode.FullContent,
                Priority = heading ? StoryPriority(usNode.Title, usNode.FullContent) : null,
                Why = heading ? parts.Why : null,
                IndependentTest = heading ? parts.IndependentTest : null,
                AuthoredId = authored,
                IsStoryHeading = heading,
                Ordinal = heading ? ++ordinal : 0,
                LineStart = usNode.Provenance?.Sources.FirstOrDefault()?.StartLine,
                LineEnd = AllNodes([usNode]).SelectMany(n => n.Provenance?.Sources ?? []).Select(x => (int?)x.EndLine).DefaultIfEmpty(null).Max(),
            };
            userStories.Add(story);
        }

        return userStories;
    }

    // Story fields Spec Kit writes as bold labels (English and Norwegian): "**Why this priority**:", "**Independent Test**:", "**Acceptance Scenarios**:".
    private static readonly Regex StoryLabelRe = new(
        @"\*\*\s*(Why this priority|Hvorfor denne prioriteten|Independent Test|Selvstendig test|Acceptance Scenarios|Acceptance Criteria|Akseptansekriterier|Akseptansescenarier)\s*\*\*\s*:?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StoryPriorityRe = new(@"\((?:Priority|Prioritet)\s*:\s*(P\d+)\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StoryNumberRe = new(@"^\s*Brukerhistorie\s+(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"Brukerhistorie 3 — …" → "US3" (the same convention as "User Story 3"); null when the heading carries no number.</summary>
    private static string? AuthoredStoryNumber(string title) => StoryNumberRe.Match(title) is { Success: true } m ? "US" + int.Parse(m.Groups[1].Value) : null;

    /// <summary>The priority the heading (or its text) states: "(Priority: P1)", "(Prioritet: P2)"; null when none is written.</summary>
    public static string? StoryPriority(string title, string? content) =>
        StoryPriorityRe.Match(title) is { Success: true } t ? t.Groups[1].Value.ToUpperInvariant()
        : content is not null && Regex.Match(content, @"\*{0,2}(?:Priority|Prioritet)\*{0,2}\s*:\s*\*{0,2}\s*(P\d+)", RegexOptions.IgnoreCase) is { Success: true } c ? c.Groups[1].Value.ToUpperInvariant()
        : null;

    /// <summary>A story's text split at its bold labels: the description before them, "Why this priority" and "Independent Test" (source text, unchanged).</summary>
    public static (string? Description, string? Why, string? IndependentTest) StoryParts(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return (null, null, null);
        var marks = StoryLabelRe.Matches(content).ToList();
        string? Clean(string text) => Regex.Replace(text, @"\s+", " ").Trim() is { Length: > 0 } t ? t : null;
        var description = Clean(marks.Count == 0 ? content : content[..marks[0].Index]);
        string? Section(params string[] labels)
        {
            for (var i = 0; i < marks.Count; i++)
                if (labels.Any(l => marks[i].Groups[1].Value.Equals(l, StringComparison.OrdinalIgnoreCase)))
                    return Clean(content[(marks[i].Index + marks[i].Length)..(i + 1 < marks.Count ? marks[i + 1].Index : content.Length)]);
            return null;
        }
        return (description, Section("Why this priority", "Hvorfor denne prioriteten"), Section("Independent Test", "Selvstendig test"));
    }

    /// <summary>
    /// Each acceptance scenario's parent story from the document structure: the nearest story heading above it in the heading hierarchy. A scenario
    /// under no story heading (directly under the feature, or under a "Scenario N:" heading) has none; an in-text story reference never becomes a
    /// parent. Numbers the scenarios within their story and links both ways (in addition to the text-reference links).
    /// </summary>
    private static void LinkUserStoriesToAcceptanceScenariosStructurally(SpecTree tree, List<SemanticUserStory> userStories, List<SemanticAcceptanceScenario> scenarios)
    {
        var allNodes = AllNodes(tree.Roots);
        var storyByNode = allNodes.Where(n => n.NodeType == SpecNodeType.UserStory).Zip(userStories).ToDictionary(x => x.First, x => x.Second);
        var scenarioNodes = allNodes.Where(n => n.NodeType is SpecNodeType.BddScenario or SpecNodeType.AcceptanceTest).ToList();
        if (scenarioNodes.Count != scenarios.Count) return; // defensive: the two walks must agree, otherwise nothing is linked
        var counts = new Dictionary<SemanticUserStory, int>();
        void Walk(SpecNode node, SemanticUserStory? story)
        {
            var here = storyByNode.TryGetValue(node, out var s) && s.IsStoryHeading ? s : story;
            var index = scenarioNodes.IndexOf(node);
            if (index >= 0)
            {
                var scenario = scenarios[index];
                scenario.LineStart = node.Provenance?.Sources.FirstOrDefault()?.StartLine;
                if (here is not null)
                {
                    counts[here] = counts.GetValueOrDefault(here) + 1;
                    scenario.ParentStoryKey = here.StableKey;
                    scenario.NumberInStory = counts[here];
                    if (!here.LinkedAcceptanceScenarios.Contains(scenario)) here.LinkedAcceptanceScenarios.Add(scenario);
                    if (!scenario.LinkedUserStories.Contains(here)) scenario.LinkedUserStories.Add(here);
                }
            }
            foreach (var child in node.Children) Walk(child, here);
        }
        foreach (var root in tree.Roots) Walk(root, null);
    }

    private static List<SemanticRequirement> ExtractRequirements(SpecTree tree)
    {
        var requirements = new List<SemanticRequirement>();
        var allNodes = AllNodes(tree.Roots);
        var reqNodes = allNodes
            .Where(n => n.NodeType == SpecNodeType.Requirement
                || IsRequirementHeading(n))
            .ToList();

        foreach (var reqNode in reqNodes)
        {
            var content = string.Join('\n', reqNode.Title, reqNode.FullContent).Trim();
            var headingId = ExtractSpecItemId(reqNode.Title);
            var requirement = new SemanticRequirement
            {
                Id = reqNode.SpecItemId ?? headingId ?? $"FR-{reqNode.Id[..3]}",
                Text = reqNode.FullContent ?? reqNode.Title,
                Category = DetectRequirementCategory(reqNode),
                LinkedConstitutionRules = ExtractConstitutionRuleReferences(content),
                LinkedArchitectureDecisions = ExtractArchitectureDecisionReferences(content),
            };
            requirements.Add(requirement);
        }

        return requirements;
    }

    /// <summary>The semantic model's Requirement rule: a Requirement item, or a sub-heading that starts with a requirement identifier.
    /// Returns the normalized identifier when the node has one.</summary>
    public static bool IsRequirementNode(SpecNode node, out string? requirementId)
    {
        requirementId = node.NodeType == SpecNodeType.Requirement
            ? (node.SpecItemId is { Length: > 0 } id ? NormalizeSpecItemId(id) : ExtractSpecItemId(node.Title))
            : IsRequirementHeading(node) ? ExtractSpecItemId(node.Title) : null;
        return node.NodeType == SpecNodeType.Requirement || IsRequirementHeading(node);
    }

    private static bool IsRequirementHeading(SpecNode node) =>
        node.HeadingLevel > 0
        && node.NodeType is SpecNodeType.SubSection or SpecNodeType.DeepSection
        && ExtractSpecItemId(node.Title) is not null;

    private static string? ExtractSpecItemId(string text)
    {
        var match = SpecItemStartRe.Match(text);
        if (!match.Success) return null;

        var id = NormalizeSpecItemId(match.Groups["id"].Value);
        return GetSpecNodeType(id) == SpecNodeType.Requirement ? id : null;
    }

    private static string NormalizeSpecItemId(string value) => BirkNext.Sdd.RequirementReferenceParser.Normalize(value);

    private static SpecNodeType GetSpecNodeType(string id)
    {
        var prefix = id.Split('-', 2)[0];
        return prefix switch
        {
            "US" or "UC" => SpecNodeType.UserStory,
            "SC" => SpecNodeType.SuccessCriterion,
            "AC" or "TS" or "TC" => SpecNodeType.AcceptanceTest,
            _ => SpecNodeType.Requirement,
        };
    }

    private static List<string> ExtractConstitutionRuleReferences(string text) =>
        ConstitutionRuleRefRe.Matches(text)
            .Select(m => $"{m.Groups[1].Value.ToUpperInvariant()}-{int.Parse(m.Groups[2].Value):00}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static List<string> ExtractArchitectureDecisionReferences(string text) =>
        Regex.Matches(text, @"\bADR-?\s*(\d{1,4})\b", RegexOptions.IgnoreCase)
            .Select(m => $"ADR-{int.Parse(m.Groups[1].Value):000}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static List<SemanticSuccessCriterion> ExtractSuccessCriteria(SpecTree tree)
    {
        var criteria = new List<SemanticSuccessCriterion>();
        var allNodes = AllNodes(tree.Roots);
        var scNodes = allNodes.Where(n => n.NodeType == SpecNodeType.SuccessCriterion).ToList();

        foreach (var scNode in scNodes)
        {
            var sc = new SemanticSuccessCriterion
            {
                Id = scNode.SpecItemId ?? $"SC-{scNode.Id[..3]}",
                Text = scNode.FullContent ?? scNode.Title,
            };
            criteria.Add(sc);
        }

        return criteria;
    }

    private static List<SemanticAcceptanceScenario> ExtractAcceptanceScenarios(SpecTree tree)
    {
        var scenarios = new List<SemanticAcceptanceScenario>();
        var allNodes = AllNodes(tree.Roots);
        var bddNodes = allNodes.Where(n => n.NodeType == SpecNodeType.BddScenario || n.NodeType == SpecNodeType.AcceptanceTest).ToList();

        foreach (var bddNode in bddNodes)
        {
            var scenario = new SemanticAcceptanceScenario
            {
                Id = bddNode.SpecItemId,
                Title = bddNode.Title,
                Given = bddNode.BddGiven,
                When = bddNode.BddWhen,
                Then = bddNode.BddThen,
            };
            scenarios.Add(scenario);
        }

        return scenarios;
    }

    private static List<SemanticClarification> ExtractClarifications(SpecTree tree)
    {
        var clarifications = new List<SemanticClarification>();
        var allNodes = AllNodes(tree.Roots);
        var clrNodes = allNodes.Where(n => n.NodeType == SpecNodeType.QaPair || n.NodeType == SpecNodeType.Clarification).ToList();

        foreach (var clrNode in clrNodes)
        {
            var clarification = new SemanticClarification
            {
                Id = clrNode.SpecItemId,
                Question = clrNode.QuestionText ?? clrNode.Title,
                Answer = clrNode.AnswerText,
            };
            clarifications.Add(clarification);
        }

        return clarifications;
    }

    private static List<SemanticEdgeCase> ExtractEdgeCases(SpecTree tree)
    {
        var edgeCases = new List<SemanticEdgeCase>();
        var allNodes = AllNodes(tree.Roots);
        var ecNodes = allNodes.Where(n => n.NodeType == SpecNodeType.EdgeCase).ToList();

        foreach (var ecNode in ecNodes)
        {
            var edgeCase = new SemanticEdgeCase
            {
                Title = ecNode.Title,
                Description = ecNode.FullContent,
            };
            edgeCases.Add(edgeCase);
        }

        return edgeCases;
    }

    private static List<SemanticAssumption> ExtractAssumptions(SpecTree tree)
    {
        var assumptions = new List<SemanticAssumption>();
        var allNodes = AllNodes(tree.Roots);
        var asNodes = allNodes.Where(n => n.NodeType == SpecNodeType.Assumption).ToList();

        foreach (var asNode in asNodes)
        {
            var assumption = new SemanticAssumption
            {
                Title = asNode.Title,
                Description = asNode.FullContent,
            };
            assumptions.Add(assumption);
        }

        return assumptions;
    }

    private static List<SemanticSecurity> ExtractSecurityConsiderations(SpecTree tree)
    {
        var securities = new List<SemanticSecurity>();
        var allNodes = AllNodes(tree.Roots);
        var secNodes = allNodes.Where(n => n.Semantics == SectionSemantics.Security).ToList();

        foreach (var secNode in secNodes.SelectMany(s => s.Children))
        {
            var security = new SemanticSecurity
            {
                Title = secNode.Title,
                Description = secNode.FullContent,
            };
            securities.Add(security);
        }

        return securities;
    }

    private static List<SemanticEntity> ExtractEntities(SpecTree tree)
    {
        var entities = new List<SemanticEntity>();
        var allNodes = AllNodes(tree.Roots);
        var entNodes = allNodes.Where(n => n.NodeType == SpecNodeType.Entity).ToList();

        foreach (var entNode in entNodes)
        {
            var entity = new SemanticEntity
            {
                Name = entNode.Title,
                Description = entNode.FullContent,
                Attributes = entNode.Children.Select(c => c.Title).ToList(),
            };
            entities.Add(entity);
        }

        return entities;
    }

    private static void LinkUserStoriesToRequirements(
        List<SemanticUserStory> userStories,
        List<SemanticRequirement> requirements)
    {
        // Explicit references only (2026-11-25). Two shared title words ("the", "a", "report") linked SkoleService US1 to 58 of 65 requirements;
        // a behavioural relationship is a reviewable suggestion elsewhere (ScenarioPlanning.SuggestRequirements), never a source link.
        foreach (var us in userStories)
        {
            var text = $"{us.Title}\n{us.Description}\n{us.Why}\n{us.IndependentTest}";
            var linked = requirements.Where(r => CanLinkByReference(text, r.Id)).ToList();
            ((List<SemanticRequirement>)us.LinkedRequirements).AddRange(linked);
            foreach (var req in linked)
                ((List<SemanticUserStory>)req.LinkedUserStories).Add(us);
        }
    }

    private static void LinkRequirementsToSuccessCriteria(
        List<SemanticRequirement> requirements,
        List<SemanticSuccessCriterion> criteria)
    {
        foreach (var req in requirements)
        {
            var linked = criteria.Where(sc => CanLinkByReference(req.Text, sc.Id)).ToList();
            ((List<SemanticSuccessCriterion>)req.LinkedSuccessCriteria).AddRange(linked);
            foreach (var sc in linked)
                ((List<SemanticRequirement>)sc.LinkedRequirements).Add(req);
        }
    }

    private static void LinkUserStoriesToAcceptanceScenarios(
        List<SemanticUserStory> userStories,
        List<SemanticAcceptanceScenario> scenarios)
    {
        foreach (var us in userStories)
        {
            var linked = scenarios.Where(s => !string.IsNullOrWhiteSpace(s.Id) && CanLinkByReference(us.Description, s.Id)).ToList();
            ((List<SemanticAcceptanceScenario>)us.LinkedAcceptanceScenarios).AddRange(linked);
            foreach (var scenario in linked)
                ((List<SemanticUserStory>)scenario.LinkedUserStories).Add(us);
        }
    }

    private static void LinkRequirementsToAcceptanceScenarios(
        List<SemanticRequirement> requirements,
        List<SemanticAcceptanceScenario> scenarios)
    {
        foreach (var req in requirements)
        {
            // A requirement naming a scenario id, or (2026-11-25) a scenario whose own Given/When/Then names the requirement ("… the counting
            // option in FR-009 …"). Before, only the first direction existed, so no SkoleService scenario had a requirement.
            var linked = scenarios.Where(s => (!string.IsNullOrWhiteSpace(s.Id) && CanLinkByReference(req.Text, s.Id))
                || CanLinkByReference($"{s.Title}\n{s.Given}\n{s.When}\n{s.Then}", req.Id)).ToList();
            ((List<SemanticAcceptanceScenario>)req.LinkedAcceptanceScenarios).AddRange(linked);
            foreach (var scenario in linked)
                ((List<SemanticRequirement>)scenario.LinkedRequirements).Add(req);
        }
    }

    private static void LinkClarifications(
        List<SemanticClarification> clarifications,
        List<SemanticUserStory> userStories,
        List<SemanticRequirement> requirements,
        List<SemanticSuccessCriterion> criteria)
    {
        foreach (var clr in clarifications)
        {
            var affected = new List<string>();
            foreach (var us in userStories)
                if (CanLinkByReference(clr.Answer, us.Id))
                    affected.Add(us.Id);
            foreach (var req in requirements)
                if (CanLinkByReference(clr.Answer, req.Id))
                    affected.Add(req.Id);
            foreach (var sc in criteria)
                if (CanLinkByReference(clr.Answer, sc.Id))
                    affected.Add(sc.Id);
            ((List<string>)clr.AffectedElements).AddRange(affected);
        }
    }

    private static void LinkSecurityToRequirements(
        List<SemanticSecurity> securities,
        List<SemanticRequirement> requirements)
    {
        foreach (var sec in securities)
        {
            var affected = requirements.Where(r => CanLinkSemantically(sec.Title, r.Text)).Select(r => r.Id).ToList();
            ((List<string>)sec.AffectedRequirementIds).AddRange(affected);
            foreach (var req in requirements.Where(r => affected.Contains(r.Id)))
                ((List<SemanticSecurity>)req.LinkedSecurityConsiderations).Add(sec);
        }
    }

    private static void LinkEdgeCasesToRequirements(
        List<SemanticEdgeCase> edgeCases,
        List<SemanticRequirement> requirements)
    {
        foreach (var ec in edgeCases)
        {
            var affected = requirements.Where(r => CanLinkByReference(ec.Description, r.Id)).Select(r => r.Id).ToList();
            ((List<string>)ec.RelatedRequirementIds).AddRange(affected);
            foreach (var req in requirements.Where(r => affected.Contains(r.Id)))
                ((List<SemanticEdgeCase>)req.LinkedEdgeCases).Add(ec);
        }
    }

    /// <summary>
    /// Whether the text names the identifier as a whole identifier (2026-11-25): FR-008 never matches FR-008a or FR-0081, and an identifier of
    /// another document's namespace (UT-FR-001, [SR-FR-013]) is not this one's FR-001 / FR-013. The hyphen stays optional (FR008 = FR-008).
    /// </summary>
    private static bool CanLinkByReference(string? content, string specId)
    {
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(specId)) return false;
        var m = Regex.Match(specId.Trim(), @"^(?<p>[A-Za-z]+)-?(?<n>\d+)(?<s>[A-Za-z]?)$");
        if (!m.Success) return content.Contains(specId, StringComparison.OrdinalIgnoreCase);
        var number = m.Groups["n"].Value.TrimStart('0');
        var pattern = $@"(?<![\w-]){Regex.Escape(m.Groups["p"].Value)}-?0*{Regex.Escape(number.Length == 0 ? "0" : number)}{Regex.Escape(m.Groups["s"].Value)}(?![A-Za-z0-9])";
        return Regex.IsMatch(content, pattern, RegexOptions.IgnoreCase);
    }

    private static bool CanLinkSemantically(string title1, string text2)
    {
        if (string.IsNullOrWhiteSpace(title1) || string.IsNullOrWhiteSpace(text2)) return false;
        var t1 = title1.ToLowerInvariant();
        var t2 = text2.ToLowerInvariant();
        var keywords1 = t1.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
        var keywords2 = t2.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
        var commonKeywords = keywords1.Intersect(keywords2, StringComparer.OrdinalIgnoreCase).Count();
        return commonKeywords >= 2;  // At least 2 keywords in common
    }

    private static string? DetectRequirementCategory(SpecNode node)
    {
        var ancestors = FindAncestors(node).Select(n => n.Title.ToLowerInvariant()).ToList();
        if (ancestors.Any(a => a.Contains("functional"))) return "Functional";
        if (ancestors.Any(a => a.Contains("non-functional") || a.Contains("nfr"))) return "Non-Functional";
        if (ancestors.Any(a => a.Contains("api"))) return "API";
        if (ancestors.Any(a => a.Contains("security"))) return "Security";
        if (ancestors.Any(a => a.Contains("performance"))) return "Performance";
        return "General";
    }

    private static List<SpecNode> FindAncestors(SpecNode node)
    {
        var ancestors = new List<SpecNode>();
        // This is a simplified version — in real use, you'd track parent references in the tree
        return ancestors;
    }

    internal static string? TryExtractUserStoryId(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;

        // Format 1: "User Story 1 —" or "User Story 1 -" (real sample data)
        // Matches: "User Story 1 —...", "User Story 1 - ...", "User Story #1 — ..."
        var match = Regex.Match(title, @"^User\s+Stor(?:y|ies)\s+#?(\d+)\b", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return $"US-{match.Groups[1].Value.PadLeft(3, '0')}";
        }

        // Format 2: "US1: Title" (test data format)
        // Matches: "US1:", "US-001:", "us123:", etc.
        match = Regex.Match(title, @"^(US|UC)-?(\d+):", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return $"US-{match.Groups[2].Value.PadLeft(3, '0')}";
        }

        return null;
    }

    private static List<SpecNode> AllNodes(IEnumerable<SpecNode> roots)
    {
        var result = new List<SpecNode>();
        foreach (var root in roots)
        {
            result.Add(root);
            CollectRecursive(root.Children, result);
        }
        return result;
    }

    private static void CollectRecursive(IEnumerable<SpecNode> nodes, List<SpecNode> result)
    {
        foreach (var node in nodes)
        {
            result.Add(node);
            CollectRecursive(node.Children, result);
        }
    }
}
