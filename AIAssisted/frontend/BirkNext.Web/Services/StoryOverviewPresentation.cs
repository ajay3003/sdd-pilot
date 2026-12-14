using BirkNext.TestPlanning;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-12 (user decision): «Brukerhistorier» on Testoversikt — one row per spec user story, on BOTH boards, each with its own part:
/// <list type="bullet">
/// <item>Manual Testing: the manual population (<see cref="O.ForManual"/>): scenarios not decided «Teknisk», cases of the testplans Manual Testing lists.</item>
/// <item>Technical Testing: the technical part (<see cref="TechnicalTestingDashboard.ForTechnical"/>): scenarios decided «Teknisk» or «Manuell og teknisk»
/// (a person's choice, a tag on the story or a classification rule — the overview's method decisions), and the cases of the Teknisk/Begge testplans.</item>
/// </list>
/// A story with both kinds is on both boards. Per row: «Implementert» (task status in tasks.md, <see cref="OverviewStoryStatus"/>), Scenarioer,
/// Med testtilfelle, the latest result per case in the plan's current round (Bestått · Feilet · Blokkert · Ikke kjørt, <see cref="OverviewCase.Execution"/>),
/// «Siden forrige import» and «Neste steg». Data that is not available is null (shown «—»), never 0. Cases whose story is not a spec story (ADO-named
/// seeded plans such as «US 52881 – kodemappinger …») are one closing «Uten brukerhistorie» row that names their testplans — no ADO mapping.
/// </summary>
public static class StoryOverviewPresentation
{
    public enum Board { Manual, Technical }

    /// <summary>The verdict of a row (its colour supports the text, never replaces it).</summary>
    public enum Tone
    {
        /// <summary>Tasks completed, but a result failed or no test has passed.</summary>
        Red,
        /// <summary>Tested, but the implementation is still in progress (or completed and only partly tested).</summary>
        Amber,
        /// <summary>Nothing to judge yet, or the status is unknown.</summary>
        Neutral,
        /// <summary>Tasks completed and every case passed.</summary>
        Green,
    }

    public const string WithoutStoryKey = "(uten brukerhistorie)";

    public sealed record Results(int Passed, int Failed, int Blocked, int NotRun)
    {
        public int Recorded => Passed + Failed + Blocked;
    }

    public enum NextKind { None, Prepare, Run, FollowUpFailed, Done, Removed }

    /// <summary>One row. Null figures are «—» (not available), never 0.</summary>
    public sealed record Row(string Key, string? StoryId, string Title, string? SpecificationPath, string Module, UserStoryTaskStatus? Status,
        int? Scenarios, int? WithCase, Results? Results, StoryChangeKind? Change, Tone Tone)
    {
        public int? Completed { get; init; }
        public int? Eligible { get; init; }
        /// <summary>The story's priority from the specification («P1»), from its scenarios; null when none is stated.</summary>
        public string? Priority { get; init; }
        /// <summary>The row's cases (to open them in Testplaner).</summary>
        public IReadOnlyList<PlanPreparePresentation.CaseRef> Cases { get; init; } = [];
        /// <summary>The scenario identities of the row without a test case on this board («Test nå»).</summary>
        public IReadOnlyList<string> Uncovered { get; init; } = [];
        /// <summary>The «Uten brukerhistorie» row: the testplans its cases are in.</summary>
        public IReadOnlyList<string> PlanNames { get; init; } = [];
        public bool WithoutStory { get; init; }
        public NextKind Next { get; init; }
        public string NextText { get; init; } = "—";
        /// <summary>2026-12-14 (missing things 3.3): the cases whose latest result came «fra testflyt», each as «case: fra testflyt · testflyt, steg,
        /// kjøring» (<see cref="PlanReportBuilder.TestflowRegistration"/>). Already counted in <see cref="Results"/>; this only says where they came from.</summary>
        public IReadOnlyList<string> FromTestflow { get; init; } = [];
        public bool Changed => Change is StoryChangeKind.CompletedNow or StoryChangeKind.New or StoryChangeKind.Regressed or StoryChangeKind.Progressing or StoryChangeKind.Removed;
    }

    /// <summary>The banner after a new import (null when there is nothing to compare with).</summary>
    public sealed record Banner(string Text, int CompletedNow, int New, int Regressed, int Uncovered, int Scenarios, IReadOnlyList<Row> Stories);

    // ── Labels ──

    public static string StatusLabel(UserStoryTaskStatus? s) => s is { } v && v != UserStoryTaskStatus.Unknown ? UserStoryStatusText.Label(v) : "—";

    public const string StatusCaveat = "Fra avkryssingene i tasks.md: at alle oppgaver er avkrysset er ikke det samme som implementert og testet.";

    public static string ToneLabel(Tone t) => t switch
    {
        Tone.Red => "Må følges opp", Tone.Amber => "Testet, ikke ferdig", Tone.Green => "Ferdig og bestått", _ => "Ikke vurdert",
    };

    public static string ToneExplanation(Tone t) => t switch
    {
        Tone.Red => "Oppgavene er fullført, men et testtilfelle feilet.",
        Tone.Amber => "Det er registrert resultater, men implementeringen pågår fortsatt, ikke alle testtilfeller er kjørt eller noen scenarioer mangler testtilfelle.",
        Tone.Green => "Oppgavene er fullført og alle testtilfellene har bestått.",
        _ => "Statusen er ukjent, eller ingenting er testet ennå.",
    };

    public static string Figure(int? n) => n?.ToString() ?? "—";

    // ── Rows ──

    private static string Key(string? path, string identity) => $"{(path ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant()}|{identity}";

    /// <summary>
    /// The one join between a story's status and its scenarios and cases (2026-12-12): the canonical story key («{specification path}#{story}») both
    /// carry; when a key differs only in how the path is written (case, slashes), the normalised form matches. Proven by
    /// UserStoryStatusHistoryTests.The_story_key_of_the_status_is_the_story_key_of_the_scenarios_Testoversikt_joins_on.
    /// </summary>
    public static string StoryJoinKey(string storyKey)
    {
        var hash = storyKey.LastIndexOf('#');
        return hash < 0 ? storyKey : $"{storyKey[..hash].Replace('\\', '/').Trim('/').ToLowerInvariant()}#{storyKey[(hash + 1)..]}";
    }

    /// <summary>The rows of one board in <paramref name="scope"/>, most urgent first, with the closing «Uten brukerhistorie» row when it has cases.</summary>
    /// <param name="full">The complete overview (the story status, scenarios and decisions of the project).</param>
    /// <param name="board">The board's population (<see cref="O.ForManual"/> or <see cref="TechnicalTestingDashboard.ForTechnical"/> of <paramref name="full"/>).</param>
    public static IReadOnlyList<Row> Rows(ManualTestingOverview full, ManualTestingOverview board, O.Scope scope, Board kind)
    {
        var all = O.Of(full, scope);
        var mine = O.Of(board, scope);
        var scenariosAvailable = all.ScenariosAvailable;

        // Every acceptance scenario of the scope with its story (requirements without a scenario are not scenarios; documented tests have no story).
        var scenarioStory = new Dictionary<string, string>(StringComparer.Ordinal);
        var byIdentity = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var allByStory = new Dictionary<string, List<(OverviewSpecification Spec, OverviewScenario Sc)>>(StringComparer.Ordinal);
        foreach (var spec in all.Specifications)
            foreach (var sc in spec.Scenarios.Where(sc => sc.IsAcceptanceScenario && sc.StoryKey is { Length: > 0 }))
            {
                var story = StoryJoinKey(sc.StoryKey!);
                scenarioStory[Key(spec.Path, sc.Identity)] = story;
                (byIdentity.TryGetValue(sc.Identity, out var set) ? set : byIdentity[sc.Identity] = new(StringComparer.Ordinal)).Add(story);
                (allByStory.TryGetValue(story, out var list) ? list : allByStory[story] = []).Add((spec, sc));
            }

        // The board's scenarios: Manual → what ForManual kept; Technical → scenarios decided «Teknisk» or «Manuell og teknisk», or covered by a technical case.
        var boardKeys = new HashSet<string>(StringComparer.Ordinal);
        if (kind == Board.Manual)
            foreach (var spec in mine.Specifications) foreach (var sc in spec.Scenarios) boardKeys.Add(Key(spec.Path, sc.Identity));
        else
            foreach (var d in full.MethodDecisions.Where(d => d.Kind is ScenarioTestKind.Technical or ScenarioTestKind.Both && d.SourceIdentity is not null))
                boardKeys.Add(Key(d.SpecificationPath, d.SourceIdentity!));

        var statuses = all.Stories.GroupBy(s => StoryJoinKey(s.StoryKey), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // Each case of the board to its stories: its own story key, else its scenario (and the scenarios it also covers) found in the specifications.
        IEnumerable<string> StoriesOf(OverviewCase c)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            // Only a story of the specifications: a seeded testplan's own story label («US 52881») is not a spec story (no ADO mapping).
            if (c.StoryKey is { Length: > 0 } own && StoryJoinKey(own) is var ownKey && (allByStory.ContainsKey(ownKey) || statuses.ContainsKey(ownKey))) found.Add(ownKey);
            void ByScenario(string? path, string? identity)
            {
                if (identity is null) return;
                if (scenarioStory.TryGetValue(Key(path, identity), out var s)) found.Add(s);
                else if (byIdentity.TryGetValue(identity, out var set) && set.Count == 1) found.Add(set.First());
            }
            if (found.Count == 0) ByScenario(c.SpecificationPath, c.ScenarioIdentity);
            foreach (var r in c.AlsoCovers ?? []) ByScenario(r.SpecificationPath, r.Identity);
            return found;
        }
        var casesByStory = new Dictionary<string, List<OverviewCase>>(StringComparer.Ordinal);
        var orphans = new List<OverviewCase>();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in mine.Cases)
        {
            if (c.ScenarioIdentity is { } id) covered.Add(Key(c.SpecificationPath, id));
            foreach (var r in c.AlsoCovers ?? []) covered.Add(Key(r.SpecificationPath, r.Identity));
            var stories = StoriesOf(c).ToList();
            if (stories.Count == 0) { orphans.Add(c); continue; }
            foreach (var s in stories) (casesByStory.TryGetValue(s, out var l) ? l : casesByStory[s] = []).Add(c);
        }
        if (kind == Board.Technical) boardKeys.UnionWith(covered.Where(scenarioStory.ContainsKey));

        var comparison = full.StoryChanges is { Available: true } cmp ? cmp : null;
        var changes = comparison?.Changes.GroupBy(c => StoryJoinKey(c.StoryKey), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (story, list) in allByStory) if (list.Any(x => boardKeys.Contains(Key(x.Spec.Path, x.Sc.Identity)))) keys.Add(story);
        keys.UnionWith(casesByStory.Keys);
        // A story without any acceptance scenario is shown on Manual Testing's board (its status is still news for a tester).
        if (kind == Board.Manual) keys.UnionWith(statuses.Keys.Where(k => !allByStory.ContainsKey(k)));

        var rows = new List<Row>();
        foreach (var story in keys)
        {
            var status = statuses.GetValueOrDefault(story);
            var scenarios = allByStory.GetValueOrDefault(story)?.Where(x => boardKeys.Contains(Key(x.Spec.Path, x.Sc.Identity))).DistinctBy(x => Key(x.Spec.Path, x.Sc.Identity)).ToList() ?? [];
            var first = allByStory.GetValueOrDefault(story)?.FirstOrDefault();
            var cases = casesByStory.GetValueOrDefault(story)?.DistinctBy(c => (c.PlanId, c.CaseId)).ToList() ?? [];
            var uncovered = scenarios.Where(x => !covered.Contains(Key(x.Spec.Path, x.Sc.Identity))).Select(x => x.Sc.Identity).ToList();
            var change = changes is null ? (StoryChangeKind?)null : changes.TryGetValue(story, out var ch) ? ch.Change : null;
            var title = status?.Title ?? first?.Sc.StoryTitle ?? cases.FirstOrDefault()?.StoryId ?? story;
            var path = status?.SpecificationPath ?? first?.Spec.Path ?? cases.FirstOrDefault()?.SpecificationPath;
            var module = status?.Module ?? first?.Spec.Module ?? cases.FirstOrDefault()?.Module ?? "";
            rows.Add(Build(story, status?.StoryId ?? first?.Sc.StoryId ?? cases.FirstOrDefault()?.StoryId, title, path, module,
                all.StoriesAvailable ? status?.Status : null, scenariosAvailable ? scenarios.Count : null,
                scenariosAvailable ? scenarios.Count - uncovered.Count : null, cases, change, uncovered) with
                {
                    Completed = status?.Completed, Eligible = status?.Eligible,
                    Priority = allByStory.GetValueOrDefault(story)?.Select(x => x.Sc.Priority).OfType<string>().OrderBy(PriorityRank).FirstOrDefault(),
                });
        }

        // Stories the new import no longer has (only on Manual Testing's board, where every story is shown; in the scope by their specification).
        if (kind == Board.Manual && changes is not null)
            foreach (var removed in changes.Values.Where(c => c.Change == StoryChangeKind.Removed && !keys.Contains(StoryJoinKey(c.StoryKey)) && InScope(c.SpecificationPath, scope)))
                rows.Add(new Row(StoryJoinKey(removed.StoryKey), removed.StoryId, removed.Title, removed.SpecificationPath, ModuleOf(removed.SpecificationPath), null, null, null, null,
                    StoryChangeKind.Removed, Tone.Neutral) { Next = NextKind.Removed, NextText = "Ingen – fjernet fra spesifikasjonen" });

        var sorted = Order(rows).ToList();
        if (orphans.Count > 0)
        {
            var distinct = orphans.DistinctBy(c => (c.PlanId, c.CaseId)).ToList();
            var orphan = Build(WithoutStoryKey, null, "Uten brukerhistorie", null, "", null, null, null, distinct, null, []);
            sorted.Add(orphan with
            {
                WithoutStory = true, Tone = Tone.Neutral,
                PlanNames = [.. distinct.Select(c => c.PlanName is { Length: > 0 } n ? n : full.Plans.FirstOrDefault(p => p.Id == c.PlanId)?.Name).OfType<string>()
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCultureIgnoreCase)],
            });
        }
        return sorted;
    }

    private static bool InScope(string path, O.Scope scope) => scope.Level switch
    {
        O.Level.Specification when scope.SpecificationPath is { } p => string.Equals(p.Replace('\\', '/').Trim('/'), path.Replace('\\', '/').Trim('/'), StringComparison.OrdinalIgnoreCase),
        O.Level.Specification => false,
        O.Level.Module => ModuleOf(path) == (string.IsNullOrEmpty(scope.Module) ? ModuleStructure.ProjectWide : scope.Module),
        _ => true,
    };

    private static string ModuleOf(string path) => ModuleStructure.OverviewModule(path, new HashSet<string>(StringComparer.Ordinal));

    private static int ChangeRank(StoryChangeKind? c) => c switch
    {
        StoryChangeKind.CompletedNow => 0, StoryChangeKind.Regressed => 1, StoryChangeKind.New => 2, StoryChangeKind.Progressing => 3,
        StoryChangeKind.Unchanged => 4, StoryChangeKind.Removed => 5, _ => 6,
    };

    /// <summary>
    /// 2026-12-13 (user: «page 1 shows what needs attention»): the default order, stable. First by attention —
    /// 0 completed since the previous import and not tested yet (no passed case, or scenarios without a test case: «Test nå»),
    /// 1 regressed («Tilbakegang»), 2 «Må følges opp» (red), 3 the rest, 4 removed from the specification — then by priority (P1 before P2 …,
    /// none last), then the verdict (red, amber, neutral, green), the change, the specification, the story number and the key.
    /// </summary>
    public static IEnumerable<Row> Order(IEnumerable<Row> rows) => rows.OrderBy(AttentionRank).ThenBy(r => PriorityRank(r.Priority)).ThenBy(r => (int)r.Tone)
        .ThenBy(r => ChangeRank(r.Change)).ThenBy(r => r.SpecificationPath ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(r => StoryNumber(r.StoryId))
        .ThenBy(r => r.Key, StringComparer.Ordinal);

    /// <summary>The attention group of <see cref="Order"/> (0 first).</summary>
    public static int AttentionRank(Row r) => r switch
    {
        { Change: StoryChangeKind.CompletedNow } when (r.Results?.Passed ?? 0) == 0 || r.Uncovered.Count > 0 => 0,
        { Change: StoryChangeKind.Regressed } => 1,
        { Tone: Tone.Red } => 2,
        { Change: StoryChangeKind.Removed } => 4,
        _ => 3,
    };

    /// <summary>«P1» → 1, «P2» → 2 …; anything else or none last.</summary>
    public static int PriorityRank(string? priority) =>
        priority is { Length: > 1 } p && (p[0] is 'P' or 'p') && int.TryParse(p[1..], out var n) ? n : int.MaxValue;

    // ── Filters and search (2026-12-13) ──

    /// <summary>The status filter chips of the section.</summary>
    public enum Filter { All, NeedsTest, Failed, FollowUp }

    public static readonly IReadOnlyList<Filter> Filters = [Filter.All, Filter.NeedsTest, Filter.Failed, Filter.FollowUp];

    public static string FilterLabel(Filter f) => f switch
    {
        Filter.NeedsTest => "Trenger test", Filter.Failed => "Feilet", Filter.FollowUp => "Må følges opp", _ => "Alle",
    };

    public static string FilterExplanation(Filter f) => f switch
    {
        Filter.NeedsTest => "Brukerhistorier med scenarioer uten testtilfelle eller testtilfeller som ikke er kjørt.",
        Filter.Failed => "Brukerhistorier der minst ett testtilfelle feilet i gjeldende testrunde.",
        Filter.FollowUp => "Oppgavene er fullført, men et testtilfelle feilet eller ingen test har bestått ennå.",
        _ => "Alle brukerhistoriene i utvalget.",
    };

    public static bool Matches(Row r, Filter f) => f switch
    {
        Filter.NeedsTest => r.Uncovered.Count > 0 || r.Results is { NotRun: > 0 },
        Filter.Failed => r.Results is { Failed: > 0 },
        Filter.FollowUp => r.Tone == Tone.Red || (r.Status == UserStoryTaskStatus.TasksCompleted && (r.Results?.Passed ?? 0) == 0),
        _ => true,
    };

    /// <summary>Search on story id, title, specification, module and (the closing row) testplan names; case-insensitive.</summary>
    public static bool Matches(Row r, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        bool Has(string? s) => s is not null && s.Contains(q, StringComparison.CurrentCultureIgnoreCase);
        return Has(r.StoryId) || Has(r.Title) || Has($"{r.StoryId} {r.Title}") || Has(r.SpecificationPath) || Has(r.Module) || r.PlanNames.Any(Has);
    }

    // ── The results bar (2026-12-13; kit StatusBar, the one status → colour rule) ──

    /// <summary>Bestått · Feilet · Blokkert · Ikke kjørt (cases, the current round) and Uten testtilfelle (scenarios), in that order.</summary>
    public static IReadOnlyList<BirkNext.Ui.StatusBarSegment> Segments(Results? r, int uncovered) =>
    [
        new("Bestått", r?.Passed ?? 0, BirkNext.Ui.TestStatus.Passed), new("Feilet", r?.Failed ?? 0, BirkNext.Ui.TestStatus.Failed),
        new("Blokkert", r?.Blocked ?? 0, BirkNext.Ui.TestStatus.Blocked), new("Ikke kjørt", r?.NotRun ?? 0, BirkNext.Ui.TestStatus.NotRun),
        new("Uten testtilfelle", uncovered, BirkNext.Ui.TestStatus.NoTestCase),
    ];

    public static IReadOnlyList<BirkNext.Ui.StatusBarSegment> Segments(Row r) => Segments(r.Results, r.Uncovered.Count);

    /// <summary>The sum of the rows' bars (the summary bar above the list).</summary>
    public static IReadOnlyList<BirkNext.Ui.StatusBarSegment> Segments(IEnumerable<Row> rows)
    {
        var list = rows.ToList();
        return Segments(new Results(list.Sum(r => r.Results?.Passed ?? 0), list.Sum(r => r.Results?.Failed ?? 0), list.Sum(r => r.Results?.Blocked ?? 0),
            list.Sum(r => r.Results?.NotRun ?? 0)), list.Sum(r => r.Uncovered.Count));
    }

    /// <summary>Whether any test case of the rows has a result (bestått, feilet or blokkert) — else the summary is a text line, not a mostly hatched bar.</summary>
    public static bool AnyTested(IEnumerable<Row> rows) => rows.Any(r => r.Results is { } x && x.Passed + x.Failed + x.Blocked > 0);

    /// <summary>
    /// The plain caption over the list (2026-12-13, user: «grey thick line … testers don't understand it»): «Til sammen for 17 brukerhistorier:
    /// 1 testtilfelle ikke kjørt · 16 scenarioer uten testtilfelle — ingen scenarioer testet ennå.» Test cases and scenarios are named apart (the
    /// results are per test case, «uten testtilfelle» counts scenarios); a 0 is left out.
    /// </summary>
    public static string SummaryCaption(IReadOnlyCollection<Row> rows)
    {
        var head = $"Til sammen for {rows.Count} {(rows.Count == 1 ? "brukerhistorie" : "brukerhistorier")}";
        int passed = rows.Sum(r => r.Results?.Passed ?? 0), failed = rows.Sum(r => r.Results?.Failed ?? 0), blocked = rows.Sum(r => r.Results?.Blocked ?? 0),
            notRun = rows.Sum(r => r.Results?.NotRun ?? 0), uncovered = rows.Sum(r => r.Uncovered.Count), cases = passed + failed + blocked + notRun;
        if (cases + uncovered == 0) return $"{head}: {ResultsEmpty.ToLowerInvariant()}.";
        var parts = new List<string>();
        if (cases > 0)
        {
            var statuses = new[] { (passed, "bestått"), (failed, "feilet"), (blocked, "blokkert"), (notRun, "ikke kjørt") }.Where(s => s.Item1 > 0).ToList();
            var noun = cases == 1 ? "testtilfelle" : "testtilfeller";
            parts.Add(statuses.Count == 1 ? $"{cases} {noun} {statuses[0].Item2}" : $"{cases} {noun} ({string.Join(", ", statuses.Select(s => $"{s.Item1} {s.Item2}"))})");
        }
        if (uncovered > 0) parts.Add($"{uncovered} {(uncovered == 1 ? "scenario" : "scenarioer")} uten testtilfelle");
        return $"{head}: {string.Join(" · ", parts)}{(passed + failed + blocked == 0 ? " — ingen scenarioer testet ennå" : "")}.";
    }

    /// <summary>After the counts in the bar's text: «av 5 scenarioer» (so «Uten testtilfelle 1 av 5 scenarioer»).</summary>
    public static string? ResultsSuffix(Row r) => r.Scenarios is { } n && n > 0 ? $"av {n} {(n == 1 ? "scenario" : "scenarioer")}" : null;

    /// <summary>The short visible text beside a row's bar: «2/4 bestått», «ikke testet», or null (nothing to show).</summary>
    public static string? ResultsCaption(Row r) => r.Results is { } x
        ? $"{x.Passed}/{x.Passed + x.Failed + x.Blocked + x.NotRun} bestått"
        : r.Uncovered.Count > 0 ? "ikke testet" : null;

    public const string ResultsEmpty = "Ingen testtilfeller eller scenarioer uten testtilfelle";

    /// <summary>The short text of the specification chip: the feature folder («001-translate-source-english»); the full text is its tooltip.</summary>
    public static string SpecChip(string path)
    {
        var name = O.SpecName(path);
        var slash = name.LastIndexOf(" / ", StringComparison.Ordinal);
        return slash < 0 ? name : name[(slash + 3)..];
    }

    /// <summary>The tooltip of the specification chip: module · specification name — path.</summary>
    public static string SpecTooltip(string module, string path) => $"{(string.IsNullOrEmpty(module) ? "" : module + " · ")}{O.SpecName(path)} — {path}";

    /// <summary>«US2» before «US10».</summary>
    private static int StoryNumber(string? id) => id is not null && System.Text.RegularExpressions.Regex.Match(id, @"\d+") is { Success: true } m && int.TryParse(m.Value, out var n) ? n : int.MaxValue;

    private static Row Build(string key, string? storyId, string title, string? path, string module, UserStoryTaskStatus? status, int? scenarios, int? withCase,
        IReadOnlyList<OverviewCase> cases, StoryChangeKind? change, IReadOnlyList<string> uncovered)
    {
        var results = cases.Count == 0 ? null : new Results(cases.Count(c => c.Execution == ScenarioExecutionStatus.Passed), cases.Count(c => c.Execution == ScenarioExecutionStatus.Failed),
            cases.Count(c => c.Execution == ScenarioExecutionStatus.Blocked), cases.Count(c => c.Execution is null or ScenarioExecutionStatus.NotRun));
        var tone = ToneOf(status, results, uncovered.Count);
        var (next, text) = NextOf(results, uncovered.Count, status, change);
        return new Row(key, storyId, title, path, module, status, scenarios, withCase, results, change, tone)
        {
            Cases = [.. cases.Select(c => new PlanPreparePresentation.CaseRef(c.PlanId, c.CaseId))], Uncovered = uncovered, Next = next, NextText = text,
            FromTestflow = TestflowResults(cases),
        };
    }

    /// <summary>2026-12-14 (missing things 3.3): the cases whose latest recorded result (bestått, feilet, blokkert) came «fra testflyt», labelled as
    /// the report's «Registrering» labels them.</summary>
    public static IReadOnlyList<string> TestflowResults(IEnumerable<OverviewCase> cases) =>
        [.. cases.Where(c => c.ExecutedOrigin == ScenarioResultOrigin.Testflow && c.Execution is ScenarioExecutionStatus.Passed or ScenarioExecutionStatus.Failed or ScenarioExecutionStatus.Blocked)
            .Select(c => $"{(c.StableId is { Length: > 0 } id ? id + " " : "")}{c.Title}: {PlanReportBuilder.TestflowRegistration(c.ExecutedBasis)}")];

    /// <summary>The short text of the «fra testflyt» tag: «2 fra testflyt».</summary>
    public static string TestflowTag(int count) => $"{count} {PlanReportBuilder.TestflowLabel}";

    /// <summary>The tag's tooltip: which results came from a testflyt (testflyt, step, run), and that they are already in the counts.</summary>
    public static string TestflowTooltip(IReadOnlyList<string> results) =>
        $"Siste resultat kom fra en generert test i Headless E2E (testflyt), importert fra en TRX-fil. Tallene i stolpen er de samme: {string.Join(" | ", results)}";

    /// <summary>The verdict: red = tasks completed and a case failed; amber = tested while still in progress (or completed, partly tested, or with
    /// scenarios without a test case); green = tasks completed, every case passed and every scenario has a test case; neutral = status unknown or
    /// nothing tested yet. 2026-12-13 (status honesty): «Ferdig og bestått» never sits next to «Uten testtilfelle», and «Må følges opp» (red) is
    /// only for a real failure — a story with nothing run is «Ikke vurdert», not a failure (it is still in the «Må følges opp» filter).</summary>
    public static Tone ToneOf(UserStoryTaskStatus? status, Results? results, int uncovered = 0)
    {
        if (status is null or UserStoryTaskStatus.Unknown) return Tone.Neutral;
        if (status == UserStoryTaskStatus.TasksCompleted)
        {
            if (results is { Failed: > 0 }) return Tone.Red;
            if (results is null || results.Recorded == 0) return Tone.Neutral;
            return uncovered == 0 && results.Passed == results.Passed + results.Failed + results.Blocked + results.NotRun ? Tone.Green : Tone.Amber;
        }
        return results is { Recorded: > 0 } ? Tone.Amber : Tone.Neutral;
    }

    private static (NextKind, string) NextOf(Results? r, int uncovered, UserStoryTaskStatus? status, StoryChangeKind? change)
    {
        // A failure first (the story is not done), then scenarios without a test case («Test nå» is offered for them in either case).
        if (r is { Failed: > 0 }) return (NextKind.FollowUpFailed, $"Følg opp {r.Failed} feilet");
        if (uncovered > 0) return (NextKind.Prepare, $"Klargjør {uncovered} scenario{(uncovered == 1 ? "" : "er")} uten testtilfelle");
        if (r is { NotRun: > 0 }) return (NextKind.Run, $"Kjør {r.NotRun} testtilfelle{(r.NotRun == 1 ? "" : "r")}");
        if (r is { Blocked: > 0 }) return (NextKind.FollowUpFailed, $"Følg opp {r.Blocked} blokkert");
        if (r is not null && status == UserStoryTaskStatus.TasksCompleted) return (NextKind.Done, "Ferdig testet");
        if (r is not null) return (NextKind.None, "Venter på implementering");
        return (NextKind.None, "—");
    }

    /// <summary>The rows «Bare endret siden forrige import» keeps: a change other than «Uendret» (the closing row is kept when it has cases).</summary>
    public static IReadOnlyList<Row> OnlyChanged(IEnumerable<Row> rows) => [.. rows.Where(r => r.Changed)];

    // ── Banner ──

    /// <summary>«M2LB (import 19.12): 2 brukerhistorier fullført siden forrige versjon · 1 ny · 0 tilbakegang. 7 av 9 scenarioer i dem har ikke
    /// testtilfelle ennå» — for this board's rows; null when there is no previous import to compare with.</summary>
    public static Banner? BannerOf(OverviewStoryComparison? comparison, IReadOnlyList<Row> rows, string? projectName)
    {
        if (comparison is not { Available: true }) return null;
        var completed = rows.Count(r => r.Change == StoryChangeKind.CompletedNow);
        var fresh = rows.Count(r => r.Change == StoryChangeKind.New);
        var regressed = rows.Count(r => r.Change == StoryChangeKind.Regressed);
        var them = rows.Where(r => r.Change is StoryChangeKind.CompletedNow or StoryChangeKind.New).ToList();
        var scenarios = them.Sum(r => r.Scenarios ?? 0);
        var uncovered = them.Sum(r => r.Uncovered.Count);
        var name = comparison.Application ?? projectName ?? "Prosjektet";
        var when = comparison.ImportedAt is { } at ? $" (import {at.ToLocalTime():dd.MM})" : "";
        var text = $"{name}{when}: {completed} {(completed == 1 ? "brukerhistorie" : "brukerhistorier")} fullført siden forrige versjon · {fresh} {(fresh == 1 ? "ny" : "nye")} · {regressed} tilbakegang.";
        if (scenarios > 0) text += $" {uncovered} av {scenarios} scenarioer i dem har ikke testtilfelle ennå.";
        return new Banner(text, completed, fresh, regressed, uncovered, scenarios, them);
    }

    /// <summary>Why the change column is «—» (the comparison's own reason), or null when it is shown.</summary>
    public static string? NoComparisonReason(OverviewStoryComparison? comparison) => comparison switch
    {
        null => "Endringen siden forrige import er ikke beregnet.",
        { Available: false } c => c.Reason ?? "Ingen tidligere import å sammenligne med.",
        _ => null,
    };
}
