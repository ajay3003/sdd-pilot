using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// Testoversikt (2026-11-25): the figures of one scope — the whole project, one module or one specification — from the server's read-only overview.
/// One set of definitions for every card, chart and table, so they never contradict each other:
/// <list type="bullet">
/// <item>Scenarioforslag: unique scenarios (by source identity) of the specifications in scope; unknown (null) when no specification is stored.</item>
/// <item>Testtilfeller: saved cases of active plans, excluded and superseded left out, attributed by their own specification (never the selection).</item>
/// <item>Dekket scenario: a scenario with at least one saved case for the same identity in the same specification (five cases = one covered scenario).</item>
/// <item>Godkjent: review state Accepted. Klar til testing: the testability check says ready. They overlap and are never added together.</item>
/// </list>
/// Never execution: no «Gjennomført», «Bestått» or «Feilet».
/// </summary>
public static class ManualTestingOverviewPresentation
{
    public enum Level { Project, Module, Specification }

    public sealed record Scope(Level Level, string? Module, string? SpecificationPath, string? SpecificationPack = null)
    {
        public static readonly Scope Project = new(Level.Project, null, null);
    }

    public sealed record Figures(int? Scenarios, int? Covered, int Cases, int Approved, int Ready, int NeedsClarification, int Plans);

    /// <summary>One row of the overview table. <see cref="Scenarios"/> and <see cref="Covered"/> count acceptance scenarios and documented tests only
    /// (decision 2026-11-27); requirements without an acceptance scenario are kept in the data and shown separately in <see cref="Requirements"/>.</summary>
    public sealed record Row(string Key, string Label, int? Scenarios, int? Covered, int Cases, int Approved, int FollowUp, string? Module, string? SpecificationPath)
    {
        /// <summary>Requirements without an acceptance scenario in the row's documents (null when not available).</summary>
        public int? Requirements { get; init; }

        /// <summary>
        /// 2026-12-03: a documentation source, not a specification — a document the catalog reads requirements from that is neither a Spec Kit
        /// feature specification, an OpenSpec document nor a test specification, and that states no scenario (M2LB SkoleService/docs/
        /// avhengigheter-bestilling.md: DEP-01, DEP-07, DEP-09, ADR-028). Its records are kept and counted; only its place in the table differs.
        /// </summary>
        public bool Documentation { get; init; }
    }

    /// <summary>Whether a catalog document is a documentation source (<see cref="Row.Documentation"/>): structure only, never a guess from its words.</summary>
    public static bool IsDocumentationSource(string path, int scenarios) => scenarios == 0
        && !Explorers.ArtifactPacks.IsPackFile(path, WorkspaceArtifactType.Specification) && !ModuleStructure.IsOpenSpecPath(path)
        && !DocumentedTestReader.IsTestSpecification(path);

    /// <summary>A documentation source's label: its path inside the module («docs/avhengigheter-bestilling.md»), never a bare folder name.</summary>
    public static string SourceLabel(string path, string? module)
    {
        var p = path.Replace('\\', '/');
        return module is { Length: > 0 } m && p.StartsWith(m + "/", StringComparison.OrdinalIgnoreCase) ? p[(m.Length + 1)..] : p;
    }

    public sealed record Slice(IReadOnlyList<OverviewSpecification> Specifications, IReadOnlyList<OverviewCase> Cases, bool ScenariosAvailable)
    {
        /// <summary>The user stories of the scope with their task status (2026-11-26); empty when the status was not computed.</summary>
        public IReadOnlyList<OverviewStoryStatus> Stories { get; init; } = [];
        /// <summary>False when the project's import holds no task lines (story figures are then unavailable, never zero).</summary>
        public bool StoriesAvailable { get; init; }
        /// <summary>2026-12-08: scenario keys (specification + identity) whose case was removed from an active plan with a reason (status «Fjernet»).</summary>
        public IReadOnlySet<string> Removed { get; init; } = new HashSet<string>(StringComparer.Ordinal);
    }

    public static string ScopeLabel(Scope s) => s.Level switch
    {
        Level.Module => $"Valgt modul: {(string.IsNullOrWhiteSpace(s.Module) ? "Prosjektnivå" : s.Module)}",
        Level.Specification => s.SpecificationPath is { } path ? $"Valgt dokument: {SpecName(path)}"
            : s.SpecificationPack is { } pack ? $"Valgt spesifikasjon: {pack}" : "Valgte spesifikasjoner",
        _ => "Hele prosjektet",
    };

    /// <summary>The scope in a few words for a figure's «Valgt utvalg» line: «Alle moduler», «SkoleService», «SkoleService · 001-skoleservice».</summary>
    public static string ScopeName(Scope s) => s.Level switch
    {
        Level.Module => string.IsNullOrWhiteSpace(s.Module) ? ModuleStructure.ProjectWide : s.Module!,
        Level.Specification => $"{(string.IsNullOrWhiteSpace(s.Module) ? "" : s.Module + " · ")}{(s.SpecificationPath is { } p ? SpecName(p) : s.SpecificationPack ?? "valgte spesifikasjoner")}",
        _ => "Alle moduler",
    };

    public static string SpecName(string? path)
    {
        var parts = (path ?? "").Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? (parts.Length >= 3 && parts[1].Equals("specs", StringComparison.OrdinalIgnoreCase) ? $"{parts[0]} / {parts[^2]}" : parts[^2]) : path ?? "";
    }

    private static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Replace('\\', '/').Trim('/'), b.Replace('\\', '/').Trim('/'), StringComparison.OrdinalIgnoreCase);

    private static string ScopeModuleName(string? module) => string.IsNullOrEmpty(module) ? ModuleStructure.ProjectWide : module;

    /// <summary>The specifications and cases of a scope. A case outside every stored specification still counts in the project and its module.</summary>
    public static Slice Of(ManualTestingOverview o, Scope s) => OfScope(o, s) with
    {
        Removed = new HashSet<string>(o.RemovedCases.Where(r => r.SpecificationPath is not null && r.ScenarioIdentity is not null)
            .Select(r => Key(r.SpecificationPath!, r.ScenarioIdentity!)), StringComparer.Ordinal),
    };

    private static Slice OfScope(ManualTestingOverview o, Scope s) => s.Level switch
    {
        Level.Module => new([.. o.Specifications.Where(x => x.Module == (string.IsNullOrEmpty(s.Module) ? ModuleStructure.ProjectWide : s.Module))],
                [.. o.Cases.Where(c => c.Module == (string.IsNullOrEmpty(s.Module) ? ModuleStructure.ProjectWide : s.Module))], o.ScenariosAvailable)
            { Stories = [.. o.Stories.Where(x => x.Module == (string.IsNullOrEmpty(s.Module) ? ModuleStructure.ProjectWide : s.Module))], StoriesAvailable = o.StoryStatusAvailable },
        Level.Specification when s.SpecificationPath is not null => new(
            [.. o.Specifications.Where(x => SamePath(x.Path, s.SpecificationPath) && (s.Module is null || x.Module == ScopeModuleName(s.Module)))],
            [.. o.Cases.Where(c => SamePath(c.SpecificationPath, s.SpecificationPath) && (s.Module is null || c.Module == ScopeModuleName(s.Module)))], o.ScenariosAvailable)
            { Stories = [.. o.Stories.Where(x => SamePath(x.SpecificationPath, s.SpecificationPath) && (s.Module is null || x.Module == ScopeModuleName(s.Module)))], StoriesAvailable = o.StoryStatusAvailable },
        // DEF-V12-01 follow-up (2026-11-28): a module of null is «all modules» here too (one module is implied and the picker shows none), the same rule
        // as the path branch above. Before, null became «Prosjektnivå», so a specification with several documents (another import's copy listed beside
        // the current one) was reported as not in the source basis.
        Level.Specification when s.SpecificationPack is not null => new(
            [.. o.Specifications.Where(x => (s.Module is null || x.Module == ScopeModuleName(s.Module)) && string.Equals(Explorers.ArtifactModules.FeatureOf(x.Path), s.SpecificationPack, StringComparison.OrdinalIgnoreCase))],
            [.. o.Cases.Where(c => (s.Module is null || c.Module == ScopeModuleName(s.Module)) && string.Equals(Explorers.ArtifactModules.FeatureOf(c.SpecificationPath), s.SpecificationPack, StringComparison.OrdinalIgnoreCase))], o.ScenariosAvailable)
            { Stories = [.. o.Stories.Where(x => (s.Module is null || x.Module == ScopeModuleName(s.Module)) && string.Equals(Explorers.ArtifactModules.FeatureOf(x.SpecificationPath), s.SpecificationPack, StringComparison.OrdinalIgnoreCase))], StoriesAvailable = o.StoryStatusAvailable },
        Level.Specification => new([], [], o.ScenariosAvailable) { StoriesAvailable = o.StoryStatusAvailable },
        _ => new(o.Specifications, o.Cases, o.ScenariosAvailable) { Stories = o.Stories, StoriesAvailable = o.StoryStatusAvailable },
    };

    /// <summary>Scenario identities with at least one saved case in the same specification.</summary>
    private static HashSet<string> CoveredKeys(IEnumerable<OverviewCase> cases) =>
        [.. cases.Where(c => c.ScenarioIdentity is not null).Select(c => Key(c.SpecificationPath, c.ScenarioIdentity!)),
            // 2026-12-03: a hand-written case linked to source scenarios («Kildegrunnlag») covers each of them.
            .. cases.SelectMany(c => c.AlsoCovers ?? []).Select(r => Key(r.SpecificationPath, r.Identity))];

    /// <summary>
    /// Manual Testoversikt population (Technical Testing V2, 2026-11-28). Before: every scenario of the stored specifications and every saved case of
    /// the active plans. Now the same, minus technical-only work:
    /// <list type="bullet">
    /// <item>a case the tester typed «Teknisk»;</item>
    /// <item>a scenario (and its cases without a type of their own) a tester decided «Teknisk» in Finn og forstå;</item>
    /// <item>a documented module test that does not declare end-to-end (technical by the E2E rules; a declared TEST-E stays — it is hybrid).</item>
    /// </list>
    /// «Manuell», «Begge», hybrid flows and unclassified legacy records stay (they never vanish from both workspaces). A plan card's own totals are
    /// the plan's. Nothing is deleted or moved: the filter is the view's.
    /// 2026-12-06 (bug: «Testoversikt in Manual Testing shows Technical testplans as well»): only the plans Manual Testing → Testplaner lists
    /// (tagged Manuell or untagged) — their cards, figures, open plans and recent changes; the cases of a plan tagged Teknisk or Manuell og teknisk
    /// belong to Technical Testing and are left out too.
    /// </summary>
    public static ManualTestingOverview ForManual(ManualTestingOverview o)
    {
        var technical = o.MethodDecisions.Where(d => d.Kind == ScenarioTestKind.Technical && d.SourceIdentity is not null)
            .Select(d => Key(d.SpecificationPath, d.SourceIdentity!)).ToHashSet(StringComparer.Ordinal);
        bool TechnicalOnly(OverviewSpecification spec, OverviewScenario sc) =>
            technical.Contains(Key(spec.Path, sc.Identity)) || sc.Standalone && sc.Level != ScenarioTestLevel.EndToEnd;
        var hidden = o.Specifications.SelectMany(spec => spec.Scenarios.Where(sc => TechnicalOnly(spec, sc)).Select(sc => Key(spec.Path, sc.Identity))).ToHashSet(StringComparer.Ordinal);
        var technicalPlans = o.Plans.Where(p => !BirkNext.TestPlanning.TestPlanKinds.InManualTesting(p.Kind)).Select(p => p.Id).ToHashSet();
        return o with
        {
            Specifications = [.. o.Specifications.Select(spec => spec with { Scenarios = [.. spec.Scenarios.Where(sc => !TechnicalOnly(spec, sc))] })],
            Plans = [.. o.Plans.Where(p => !technicalPlans.Contains(p.Id))],
            RecentRevisions = [.. o.RecentRevisions.Where(r => !technicalPlans.Contains(r.PlanId))],
            Cases = [.. o.Cases.Where(c => !technicalPlans.Contains(c.PlanId) && c.EffectiveTestKind != ScenarioTestKind.Technical
                && !(c.EffectiveTestKind is null && c.ScenarioIdentity is { } id && hidden.Contains(Key(c.SpecificationPath, id))))],
        };
    }

    private static string Key(string? path, string identity) => $"{(path ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant()}|{identity}";

    private static bool IsCovered(OverviewSpecification spec, OverviewScenario sc, HashSet<string> covered) => covered.Contains(Key(spec.Path, sc.Identity));

    public static Figures Compute(Slice s, IReadOnlyCollection<OverviewPlan> plans)
    {
        var covered = CoveredKeys(s.Cases);
        int? scenarios = s.ScenariosAvailable ? s.Specifications.Sum(x => x.Scenarios.Count) : null;
        int? coveredCount = s.ScenariosAvailable ? s.Specifications.Sum(x => x.Scenarios.Count(sc => IsCovered(x, sc, covered))) : null;
        var planIds = s.Cases.Select(c => c.PlanId).ToHashSet();
        return new(scenarios, coveredCount, s.Cases.Count, s.Cases.Count(c => c.Review == TestCaseReviewState.Accepted), s.Cases.Count(c => c.Ready),
            s.Cases.Count(c => c.Review == TestCaseReviewState.NeedsClarification), plans.Count(p => planIds.Contains(p.Id)));
    }

    private static DeliveryBar Bar(string key, string label, int value, DeliveryDashboardTone tone, string info) => new(key, label, value, tone, info);

    private static readonly System.Globalization.CultureInfo Nb = System.Globalization.CultureInfo.GetCultureInfo("nb-NO");

    /// <summary>One display policy for every share on Testoversikt (2026-11-26): «0 %» only when nothing is counted; under 1 % with one decimal
    /// («0,5 %» for 6 av 1 218); never «100 %» while something is missing («99,9 %»); otherwise whole percent.</summary>
    public static string Share(int part, int whole)
    {
        // 2026-12-03: no share of nothing — a population without scenarios has no coverage («—», «Ikke relevant» where it is explained).
        if (whole <= 0) return "—";
        if (part <= 0) return "0 %";
        if (part >= whole) return "100 %";
        var pct = 100.0 * part / whole;
        return pct < 1 ? $"{Math.Max(0.1, Math.Round(pct, 1)).ToString("0.0", Nb)} %"
            : pct >= 99.5 ? $"{Math.Min(99.9, Math.Floor(pct * 10) / 10).ToString("0.0", Nb)} %"
            : $"{Math.Round(pct).ToString("0", Nb)} %";
    }

    /// <summary>Testforberedelse: overlapping milestones over the saved cases (never stacked, never added).</summary>
    public static IReadOnlyList<DeliveryBar> Preparation(Slice s)
    {
        if (s.Cases.Count == 0) return [];
        var n = s.Cases.Count;
        return
        [
            Bar("created", "Opprettet", n, DeliveryDashboardTone.Progress, $"{n} lagrede testtilfeller"),
            Bar("steps", "Med teststeg", s.Cases.Count(c => !c.MissingSteps), DeliveryDashboardTone.Progress, $"{s.Cases.Count(c => !c.MissingSteps)} av {n} har minst ett teststeg"),
            Bar("approved", "Godkjent", s.Cases.Count(c => c.Review == TestCaseReviewState.Accepted), DeliveryDashboardTone.Ready, $"{s.Cases.Count(c => c.Review == TestCaseReviewState.Accepted)} av {n} er godkjent"),
            Bar("ready", "Klar til testing", s.Cases.Count(c => c.Ready), DeliveryDashboardTone.Ready, $"{s.Cases.Count(c => c.Ready)} av {n} er klare til testing"),
        ];
    }

    /// <summary>Testdekning: per module (project), per specification (module) or per user story (specification) — percent of scenarios with a case.</summary>
    public static IReadOnlyList<DeliveryBar> Coverage(Slice s, Level level)
    {
        if (!s.ScenariosAvailable) return [];
        var covered = CoveredKeys(s.Cases);
        IEnumerable<(string Key, string Label, int Total, int Covered)> groups = level switch
        {
            // Acceptance scenarios and documented tests only (decision 2026-11-27): requirements without a scenario are not scenarios.
            Level.Project => s.Specifications.GroupBy(x => x.Module).Select(g => (g.Key, g.Key, g.Sum(x => x.Scenarios.Count(sc => sc.IsAcceptanceScenario)),
                g.Sum(x => x.Scenarios.Count(sc => sc.IsAcceptanceScenario && IsCovered(x, sc, covered))))),
            Level.Module => s.Specifications.Select(x => (x.Path, x.Title, x.Scenarios.Count(sc => sc.IsAcceptanceScenario), x.Scenarios.Count(sc => sc.IsAcceptanceScenario && IsCovered(x, sc, covered)))),
            _ => s.Specifications.SelectMany(x => x.Scenarios.Where(sc => sc.IsAcceptanceScenario).Select(sc => (Spec: x, Sc: sc))).GroupBy(t => t.Sc.StoryId ?? "Uten brukerhistorie")
                .Select(g => (g.Key, g.Key, g.Count(), g.Count(t => IsCovered(t.Spec, t.Sc, covered)))),
        };
        return [.. groups.Where(g => g.Total > 0).OrderBy(g => g.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => Bar(g.Key, $"{g.Label} ({g.Covered}/{g.Total})", (int)Math.Round(100.0 * g.Covered / g.Total), g.Covered == g.Total ? DeliveryDashboardTone.Ready : DeliveryDashboardTone.Progress,
                $"{g.Covered} av {g.Total} scenarioer har testtilfeller") with { ValueText = Share(g.Covered, g.Total) })];
    }

    private static readonly string[] Priorities = ["P1", "P2", "P3"];

    /// <summary>The key of the group of scenarios whose source states no priority (shown as «Ikke prioritert»; never treated as P3).</summary>
    public const string Unprioritized = "Ikke prioritert";

    /// <summary>Every priority the source states, in order (P1, P2, P3 always first, then any other the specifications use, e.g. P4–P7), so the
    /// priority buckets plus «Ikke prioritert» always add up to the scenario count (2026-11-26: P4–P7 stories were dropped from the chart).</summary>
    public static IReadOnlyList<string> PriorityKeys(IEnumerable<OverviewScenario> scenarios) =>
        [.. Priorities.Concat(scenarios.Select(sc => sc.Priority).OfType<string>()).Distinct(StringComparer.Ordinal)
            .OrderBy(p => int.TryParse(p.AsSpan(1), out var n) ? n : 99).ThenBy(p => p, StringComparer.Ordinal)];

    /// <summary>The group of every stated priority other than P1–P3 (P4–P7 in M2LB): one row in the charts (2026-12-07, user: four rows of 6–7
    /// scenarios each were noise). The group's drill-down opens exactly those scenarios; the row's label names the priorities it holds.</summary>
    public const string OtherPriorities = "Annen prioritet";

    /// <summary>The chart group of a scenario's stated priority: P1, P2, P3, «Annen prioritet» or «Ikke prioritert».</summary>
    public static string PriorityGroup(string? priority) => priority is null ? Unprioritized : Priorities.Contains(priority) ? priority : OtherPriorities;

    /// <summary>«P1 — Høy», «P2 — Middels», «P3 — Lav», «Ikke prioritert», «Annen prioritet (P4–P7)»; a single other priority as the source writes it.</summary>
    public static string PriorityLabel(string key, IEnumerable<string>? others = null) => key switch
    {
        "P1" => "P1 — Høy", "P2" => "P2 — Middels", "P3" => "P3 — Lav", Unprioritized => "Ikke prioritert",
        OtherPriorities => others?.ToList() is { Count: > 0 } o ? $"Annen prioritet ({(o.Count == 1 ? o[0] : $"{o[0]}–{o[^1]}")})" : "Annen prioritet",
        _ => $"{key} — annen prioritet",
    };

    /// <summary>
    /// Testoversikt complete fix (2026-12-02): the scenarios the priority and coverage figures are about — acceptance scenarios and standalone
    /// documented tests, one per identity in its specification. Requirements without an acceptance scenario are NOT in it: they have no priority of
    /// their own and are never shown as «Ikke prioritert» scenarios.
    /// </summary>
    public static IReadOnlyList<DrillScenario> Eligible(Slice s)
    {
        if (!s.ScenariosAvailable) return [];
        var covered = CoveredKeys(s.Cases);
        return [.. AllScenarios(s, covered).Where(d => !d.Scenario.RequirementOnly).DistinctBy(d => Key(d.Specification.Path, d.Scenario.Identity), StringComparer.Ordinal)];
    }

    /// <summary>
    /// «Testgrunnlag» (2026-12-02): the discovery suggestions of the scope split into units that are never added up as if they were the same thing.
    /// <see cref="Total"/> = <see cref="Acceptance"/> + <see cref="Documented"/> + <see cref="RequirementOnly"/> (every suggestion is exactly one of
    /// them); <see cref="Eligible"/> = acceptance scenarios + documented tests (the priority denominator); <see cref="EligibleCovered"/> those with at
    /// least one saved case in an active plan. Null figures when no specification is stored.
    /// </summary>
    public sealed record Basis(int? Total, int? Acceptance, int? Documented, int? RequirementOnly, int? Eligible, int? EligibleCovered);

    public static Basis BasisOf(Slice s)
    {
        if (!s.ScenariosAvailable) return new(null, null, null, null, null, null);
        var all = s.Specifications.SelectMany(x => x.Scenarios.Select(sc => (Spec: x, Sc: sc))).DistinctBy(t => Key(t.Spec.Path, t.Sc.Identity), StringComparer.Ordinal).ToList();
        var eligible = Eligible(s);
        return new(all.Count, all.Count(t => !t.Sc.RequirementOnly && !t.Sc.Standalone), all.Count(t => !t.Sc.RequirementOnly && t.Sc.Standalone),
            all.Count(t => t.Sc.RequirementOnly), eligible.Count, eligible.Count(d => d.Covered));
    }

    /// <summary>
    /// Scenarios per stated priority — mutually exclusive groups over <see cref="Eligible"/>, so they add up to it exactly. P1, P2, P3 and «Ikke
    /// prioritert» are always shown (a 0 is information: «no P3 scenarios», «every scenario has a priority»); any other stated priority when present.
    /// </summary>
    public static IReadOnlyList<DeliveryBar> Priority(Slice s)
    {
        if (!s.ScenariosAvailable) return [];
        var eligible = Eligible(s);
        var all = eligible.Select(d => d.Scenario).ToList();
        // 2026-12-03: each group also says how many of its scenarios have a test case (with / without in one place).
        int Covered(string key) => eligible.Count(d => d.Covered && PriorityGroup(d.Scenario.Priority) == key);
        return PriorityBars(all, (key, n) => Bar(key, PriorityLabel(key, OtherKeys(all)), n, key == "P1" ? DeliveryDashboardTone.Change : DeliveryDashboardTone.Neutral,
            $"{n} av {all.Count} akseptansescenarioer og dokumenterte tester · {Covered(key)} av {n} har testtilfelle"));
    }

    private static IReadOnlyList<DeliveryBar> PriorityBars(IReadOnlyList<OverviewScenario> scenarios, Func<string, int, DeliveryBar> bar) =>
        [.. Priorities.Append(OtherPriorities).Append(Unprioritized).Select(g => (g, scenarios.Count(sc => PriorityGroup(sc.Priority) == g)))
            .Where(x => x.Item2 > 0 || x.Item1 != OtherPriorities).Select(x => bar(x.Item1, x.Item2))];

    /// <summary>The other stated priorities present, in order (for the «Annen prioritet (P4–P7)» label).</summary>
    private static IReadOnlyList<string> OtherKeys(IEnumerable<OverviewScenario> scenarios) =>
        [.. PriorityKeys(scenarios).Where(p => PriorityGroup(p) == OtherPriorities && scenarios.Any(sc => sc.Priority == p))];

    /// <summary>Manglende testdekning: eligible scenarios without a saved case in an active plan, by priority (the same groups as the priority chart).</summary>
    public static IReadOnlyList<DeliveryBar> Gaps(Slice s)
    {
        if (!s.ScenariosAvailable) return [];
        var open = Eligible(s).Where(d => d.Open).Select(d => d.Scenario).ToList();
        return PriorityBars(open, (key, n) => Bar(key, $"{PriorityLabel(key, OtherKeys(open))}: uten testtilfelle", n, key == "P1" ? DeliveryDashboardTone.Blocker : DeliveryDashboardTone.Review,
            $"{n} scenarioer uten lagret testtilfelle i en aktiv testplan"));
    }

    /// <summary>What stands in the way: one case can have several reasons (the bars overlap); <see cref="NotReady"/> is the distinct count.</summary>
    public static IReadOnlyList<DeliveryBar> Blockers(Slice s)
    {
        var c = s.Cases;
        return [.. new[]
        {
            ("hindrance", "Hindring registrert", c.Count(x => x.Hindrance), DeliveryDashboardTone.Blocker),
            ("clarify", "Venter på svar", c.Count(x => x.Review == TestCaseReviewState.NeedsClarification), DeliveryDashboardTone.Review),
            ("expected", "Forventet resultat må avklares", c.Count(x => x.MissingExpected), DeliveryDashboardTone.Review),
            ("steps", "Mangler teststeg", c.Count(x => x.MissingSteps), DeliveryDashboardTone.Review),
            ("data", "Uten koblet testdata", c.Count(x => x.NoTestData), DeliveryDashboardTone.Neutral),
        }.Where(x => x.Item3 > 0).Select(x => Bar(x.Item1, x.Item2, x.Item3, x.Item4, $"{x.Item3} av {c.Count} testtilfeller"))];
    }

    public static int NotReady(Slice s) => s.Cases.Count(c => !c.Ready);

    /// <summary>Kildeendringer: cases whose own source needs attention, by verified state (another selected specification is never «missing»).</summary>
    public static IReadOnlyList<DeliveryBar> SourceChanges(Slice s) =>
    [.. new[]
        {
            ("changed", "Kilden er endret", s.Cases.Count(c => c.SourceState == CaseSourceState.Changed), DeliveryDashboardTone.Review),
            ("removed", "Kilden er fjernet", s.Cases.Count(c => c.SourceState == CaseSourceState.Removed), DeliveryDashboardTone.Blocker),
            ("unavailable", "Kunne ikke sammenlignes", s.Cases.Count(c => c.SourceState == CaseSourceState.SourceUnavailable), DeliveryDashboardTone.Neutral),
            // DEF-V12-01 (2026-11-28): not compared with the current source version yet (a newer import nobody has compared the plan with).
            ("notCompared", "Ikke sammenlignet ennå", s.Cases.Count(c => c.SourceState == CaseSourceState.NotCompared), DeliveryDashboardTone.Neutral),
        }.Where(x => x.Item3 > 0).Select(x => Bar(x.Item1, x.Item2, x.Item3, x.Item4, $"{x.Item3} testtilfeller"))];

    /// <summary>Saved and approved cases per module (counts, not a comparable percentage).</summary>
    public static IReadOnlyList<DeliveryBar> ModuleApproval(Slice s) =>
    [.. s.Cases.GroupBy(c => c.Module).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
        .Select(g => Bar(g.Key, $"{g.Key} ({g.Count(c => c.Review == TestCaseReviewState.Accepted)}/{g.Count()})", g.Count(c => c.Review == TestCaseReviewState.Accepted),
            DeliveryDashboardTone.Ready, $"{g.Count(c => c.Review == TestCaseReviewState.Accepted)} av {g.Count()} godkjent"))];

    /// <summary>The breakdown table: modules (project), specifications (module) or user stories (specification). Cases without a module get their own row.</summary>
    /// <summary>0 for a real module; 1 for the project's own specifications (<see cref="ModuleStructure.ProjectWide"/>); 2 for documents outside every
    /// module (<see cref="ModuleStructure.Unassigned"/>).</summary>
    public static int OutsideModulesRank(string? module) => module switch { ModuleStructure.ProjectWide => 1, ModuleStructure.Unassigned => 2, _ => 0 };

    /// <summary>Why the scenarios of a group outside the modules are there, in the tester's words (null for a real module).</summary>
    public static string? OutsideModulesWhy(string? module) => module switch
    {
        ModuleStructure.ProjectWide => "Spesifikasjoner på rotnivå som gjelder hele prosjektet (specs/ eller OpenSpec-capabilities i openspec/).",
        ModuleStructure.Unassigned => "Kilder uten registrert eller identifisert modultilknytning.",
        _ => null,
    };

    public static IReadOnlyList<Row> Rows(Slice s, Level level)
    {
        var covered = CoveredKeys(s.Cases);
        static int FollowUp(IEnumerable<OverviewCase> cs) => cs.Count(c => !c.Ready || c.Review == TestCaseReviewState.NeedsClarification
            || c.SourceState is CaseSourceState.Changed or CaseSourceState.Removed or CaseSourceState.SourceUnavailable);
        switch (level)
        {
            case Level.Project:
                // Project-level audit (2026-11-27): real modules first; then the two groups outside every module, never mixed in as a module.
                var modules = s.Specifications.Select(x => x.Module).Concat(s.Cases.Select(c => c.Module)).Distinct(StringComparer.Ordinal)
                    .OrderBy(OutsideModulesRank).ThenBy(m => m, StringComparer.CurrentCultureIgnoreCase);
                return [.. modules.Select(m =>
                {
                    var specs = s.Specifications.Where(x => x.Module == m).ToList(); var cs = s.Cases.Where(c => c.Module == m).ToList();
                    return new Row(m, m, s.ScenariosAvailable ? specs.Sum(x => x.Scenarios.Count(sc => sc.IsAcceptanceScenario)) : null,
                        s.ScenariosAvailable ? specs.Sum(x => x.Scenarios.Count(sc => sc.IsAcceptanceScenario && IsCovered(x, sc, covered))) : null,
                        cs.Count, cs.Count(c => c.Review == TestCaseReviewState.Accepted), FollowUp(cs), m, null)
                        { Requirements = s.ScenariosAvailable ? specs.Sum(x => x.Scenarios.Count(sc => sc.RequirementOnly)) : null };
                })];
            case Level.Module:
                return [.. s.Specifications.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).Select(x =>
                {
                    var cs = s.Cases.Where(c => SamePath(c.SpecificationPath, x.Path)).ToList();
                    var scenarioCount = x.Scenarios.Count(sc => sc.IsAcceptanceScenario);
                    var documentation = IsDocumentationSource(x.Path, scenarioCount);
                    return new Row(x.Path, documentation ? SourceLabel(x.Path, x.Module) : x.Title, scenarioCount, x.Scenarios.Count(sc => sc.IsAcceptanceScenario && IsCovered(x, sc, covered)), cs.Count,
                        cs.Count(c => c.Review == TestCaseReviewState.Accepted), FollowUp(cs), x.Module, x.Path) { Requirements = x.Scenarios.Count(sc => sc.RequirementOnly), Documentation = documentation };
                }), .. CaseFieldRow(s, FollowUp)];
            default:
                var scenarios = s.Specifications.SelectMany(x => x.Scenarios.Select(sc => (Spec: x, Sc: sc))).ToList();
                return [.. scenarios.GroupBy(t => (Path: t.Spec.Path, StoryKey: t.Sc.StoryKey ?? ""))
                    .OrderBy(g => g.First().Sc.StoryId ?? "~", StringComparer.Ordinal).ThenBy(g => g.Key.Path, StringComparer.Ordinal).Select(g =>
                {
                    var cs = s.Cases.Where(c => SamePath(c.SpecificationPath, g.Key.Path) && (c.StoryKey ?? "") == g.Key.StoryKey).ToList();
                    var label = g.Key.StoryKey.Length == 0 ? "Uten brukerhistorie" : $"{g.First().Sc.StoryId} {g.First().Sc.StoryTitle}";
                    return new Row($"{g.Key.Path}|{g.Key.StoryKey}", label, g.Count(), g.Count(t => IsCovered(t.Spec, t.Sc, covered)), cs.Count, cs.Count(c => c.Review == TestCaseReviewState.Accepted), FollowUp(cs), null, g.Key.Path);
                })];
        }
    }

    /// <summary>Key of the module-level row for cases placed in the module by their «System eller komponent» field (no specification of their own).</summary>
    public const string CaseFieldRowKey = "case-field";

    /// <summary>2026-12-08 (case ↔ module risk «counts must add up»): a module's cases without a specification (their module comes from «System eller
    /// komponent») have no specification row; they get one row of their own, so the module's rows sum to the module's case count.</summary>
    private static IEnumerable<Row> CaseFieldRow(Slice s, Func<IEnumerable<OverviewCase>, int> followUp)
    {
        var cs = s.Cases.Where(c => c.SpecificationPath is null && c.ModuleSource == CaseModuleSource.CaseField).ToList();
        if (cs.Count == 0) yield break;
        yield return new Row(CaseFieldRowKey, "Valgt i testtilfellet (uten spesifikasjon)", null, null, cs.Count, cs.Count(c => c.Review == TestCaseReviewState.Accepted),
            followUp(cs), cs[0].Module, null);
    }

    /// <summary>Viktig å følge opp: P1 work, as counts with what they mean.</summary>
    public static IReadOnlyList<(string Key, string Text)> P1Attention(Slice s)
    {
        var covered = CoveredKeys(s.Cases);
        var list = new List<(string, string)>();
        if (s.ScenariosAvailable)
        {
            var open = Eligible(s).Count(d => d.Scenario.Priority == "P1" && d.Open);
            if (open > 0) list.Add(("p1-uncovered", $"{open} P1-scenario{(open == 1 ? "" : "er")} uten testtilfelle"));
        }
        var p1 = s.Cases.Where(c => c.Priority == "P1").ToList();
        var waiting = p1.Count(c => c.Review != TestCaseReviewState.Accepted);
        if (waiting > 0) list.Add(("p1-approval", $"{waiting} P1-testtilfelle{(waiting == 1 ? "" : "r")} venter på godkjenning"));
        var notReady = p1.Count(c => !c.Ready);
        if (notReady > 0) list.Add(("p1-ready", $"{notReady} P1-testtilfelle{(notReady == 1 ? "" : "r")} er ikke klare til testing"));
        var source = p1.Count(c => c.SourceState is CaseSourceState.Changed or CaseSourceState.Removed);
        if (source > 0) list.Add(("p1-source", $"{source} P1-testtilfelle{(source == 1 ? "" : "r")} må gjennomgås etter kildeendring"));
        return list;
    }

    // ── Drill-down (2026-11-26) ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One scenario of a drill-down, with the specification it belongs to.</summary>
    /// <param name="Removed">2026-12-08: no active case, but one was removed from a plan with a reason (status «Fjernet»): a decision, not a gap.</param>
    public sealed record DrillScenario(OverviewSpecification Specification, OverviewScenario Scenario, bool Covered, bool Removed = false)
    {
        /// <summary>Without a test case and not removed on purpose: what the gap figures count.</summary>
        public bool Open => !Covered && !Removed;
    }

    // ── Follow-up workspace (UX-107, 2026-11-27) ──

    /// <summary>The tester's search and filters in a follow-up list (kept per tab and project; restored on return).</summary>
    public sealed record FollowUpFilter(string Query = "", string? Module = null, string? Specification = null)
    {
        public bool Active => Query.Trim().Length > 0 || Module is not null || Specification is not null;
    }

    /// <summary>How a scenario is named in a follow-up row: «US3 · AC 2» for an acceptance scenario; a documented test carries its id in its title.</summary>
    public static string ScenarioLabel(OverviewScenario sc) => sc.StoryId is { } st ? $"{st}{(sc.Number is { } n ? $" · AC {n}" : "")}" : sc.Standalone ? "Dokumentert test" : "Uten brukerhistorie";

    /// <summary>The scenarios of a drill-down that match the follow-up filter: every word in the title, the label, the story title or the source identity.
    /// The overview holds the complete population (computed on the server), so nothing beyond a loaded batch is missed.</summary>
    public static List<DrillScenario> FilterDrill(IEnumerable<DrillScenario> all, FollowUpFilter f)
    {
        var words = f.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. all.Where(d => (f.Module is null || d.Specification.Module == f.Module)
            && (f.Specification is null || SamePath(d.Specification.Path, f.Specification))
            && words.All(w => $"{d.Scenario.Title} {ScenarioLabel(d.Scenario)} {d.Scenario.StoryTitle} {d.Scenario.Identity}".Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(d => d.Specification.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Scenario.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(d => d.Scenario.Identity, StringComparer.Ordinal)];
    }

    /// <summary>What a follow-up list means, in the tester's words (null when the title says it all).</summary>
    public static string? DrillMeaning(string chart, string key) => (chart, key) switch
    {
        ("panel.p1Attention", "p1-uncovered") => "Akseptansescenarioer og dokumenterte tester med prioritet P1 som ikke har noe lagret testtilfelle i en aktiv testplan. "
            + "Et scenario som er lagt i en testplan uten testtilfelle, er med. Ikke alle trenger et manuelt testtilfelle: noen dekkes best av automatiske tester.",
        ("chart.scenarioReadiness", nameof(PreparationStatus.NeedsPreparation)) => ReadinessMeaning(PreparationStatus.NeedsPreparation),
        ("chart.scenarioReadiness", nameof(PreparationStatus.NeedsAssessment)) => ReadinessMeaning(PreparationStatus.NeedsAssessment),
        ("chart.scenarioReadiness", nameof(PreparationStatus.Ready)) => ReadinessMeaning(PreparationStatus.Ready),
        _ => null,
    };

    /// <summary>«Klargjøring av scenarioer» (UX-109/110): what each state means and the next step.</summary>
    public static string ReadinessMeaning(PreparationStatus status) => status switch
    {
        PreparationStatus.Ready => "Alle påkrevde klargjøringspunkter er oppfylt. Det er ikke et testresultat.",
        PreparationStatus.NeedsPreparation => "Minst ett påkrevd klargjøringspunkt mangler (for eksempel testdata, tilgang eller kjøremåte).",
        _ => "Klargjøringspunktene er ikke vurdert ennå, eller må vurderes på nytt etter en endring. Det betyr ikke at noe mangler.",
    };

    /// <summary>The state's name on Testoversikt (2026-12-02): «Må vurderes» read as «something is wrong»; it means «not reviewed yet».</summary>
    public static string ReadinessLabel(PreparationStatus status) => status switch
    {
        PreparationStatus.NeedsAssessment => "Scenarioer som trenger gjennomgang",
        _ => ScenarioPreparationEngine.Label(status),
    };

    public static string ReadinessAction(PreparationStatus status) => status switch
    {
        PreparationStatus.NeedsPreparation => "Åpne scenarioer",
        PreparationStatus.NeedsAssessment => "Start vurdering",
        _ => "Se scenarioene",
    };

    /// <summary>
    /// The exact records behind one bar or follow-up line: the scenarios (by identity, per specification) or the saved cases it counts. Built from the
    /// same definitions as the bar, so the list always has as many records as the bar says. <see cref="Narrow"/>: the module or specification a
    /// coverage bar stands for, so the overview can be narrowed to it.
    /// </summary>
    public sealed record Drill(string Chart, string Key, string Title, IReadOnlyList<DrillScenario> Scenarios, IReadOnlyList<OverviewCase> Cases, Scope? Narrow = null)
    {
        /// <summary>The user stories behind a story-status bar (2026-11-26).</summary>
        public IReadOnlyList<OverviewStoryStatus> Stories { get; init; } = [];
        /// <summary>For a story-status bar: the status every listed story has (Finn og forstå filters on it).</summary>
        public UserStoryTaskStatus? StoryStatus { get; init; }
        public int Count => Scenarios.Count + Cases.Count + Stories.Count;
    }

    private static string PriorityTitle(string key) => key switch { Unprioritized => "uten oppgitt prioritet", OtherPriorities => "med annen prioritet (P4 og lavere)", _ => key };

    /// <summary>A bar's key is a priority group (P1–P3, «Annen prioritet», «Ikke prioritert»); a single stated priority (an older link) still matches.</summary>
    private static bool HasPriority(OverviewScenario sc, string key) => PriorityGroup(sc.Priority) == key || sc.Priority == key;

    private static IEnumerable<DrillScenario> AllScenarios(Slice s, HashSet<string> covered) =>
        s.Specifications.SelectMany(x => x.Scenarios.Select(sc => new DrillScenario(x, sc, IsCovered(x, sc, covered), s.Removed.Contains(Key(x.Path, sc.Identity)))));

    /// <summary>Whether a scenario belongs to the table row <paramref name="key"/> (the same keys as <see cref="Rows"/>).</summary>
    private static bool InRow(DrillScenario d, Level level, string key) => level switch
    {
        Level.Project => d.Specification.Module == key,
        Level.Module => d.Specification.Path == key,
        _ => $"{d.Specification.Path}|{d.Scenario.StoryKey ?? ""}" == key,
    };

    private static string RowTitle(Slice s, Level level, string key, string what) => level switch
    {
        Level.Project => $"{key}: {what}",
        Level.Module => s.Specifications.FirstOrDefault(x => x.Path == key) is { } spec
            ? $"{(IsDocumentationSource(spec.Path, spec.Scenarios.Count(sc => sc.IsAcceptanceScenario)) ? SourceLabel(spec.Path, spec.Module) : spec.Title)}: {what}" : $"{key}: {what}",
        _ => $"Brukerhistorie: {what}",
    };

    /// <summary>The records behind <paramref name="key"/> of <paramref name="chart"/> in the scope; null when the chart or bar is unknown.</summary>
    public static Drill? DrillDown(Slice s, Level level, string chart, string key)
    {
        var covered = CoveredKeys(s.Cases);
        var c = s.Cases;
        Drill Cases(string title, Func<OverviewCase, bool> match) => new(chart, key, title, [], [.. c.Where(match)]);
        Drill Scenarios(string title, Func<DrillScenario, bool> match, Scope? narrow = null) =>
            new(chart, key, title, s.ScenariosAvailable ? [.. AllScenarios(s, covered).Where(match).DistinctBy(d => Key(d.Specification.Path, d.Scenario.Identity), StringComparer.Ordinal)] : [], [], narrow);
        Drill EligibleDrill(string title, Func<DrillScenario, bool> match) => new(chart, key, title, [.. Eligible(s).Where(match)], []);
        return (chart, key) switch
        {
            ("chart.preparation", "created") => Cases("Lagrede testtilfeller", _ => true),
            ("chart.preparation", "steps") => Cases("Testtilfeller med teststeg", x => !x.MissingSteps),
            ("chart.preparation", "approved") => Cases("Godkjente testtilfeller", x => x.Review == TestCaseReviewState.Accepted),
            ("chart.preparation", "ready") => Cases("Testtilfeller klare til testing", x => x.Ready),
            ("chart.moduleCoverage", _) => level switch
            {
                Level.Project => Scenarios($"{key}: scenarioer uten testtilfeller", d => d.Specification.Module == key && d.Scenario.IsAcceptanceScenario && d.Open, new Scope(Level.Module, key, null)),
                Level.Module => s.Specifications.FirstOrDefault(x => x.Path == key) is { } spec
                    ? Scenarios($"{spec.Title}: scenarioer uten testtilfeller", d => d.Specification.Path == key && d.Scenario.IsAcceptanceScenario && d.Open, new Scope(Level.Specification, spec.Module, spec.Path)) : null,
                _ => Scenarios($"{key}: scenarioer uten testtilfeller", d => (d.Scenario.StoryId ?? "Uten brukerhistorie") == key && d.Scenario.IsAcceptanceScenario && d.Open),
            },
            // 2026-12-02: the same population as the bars (Eligible: one per identity, requirements without a scenario left out).
            ("chart.priority", _) => EligibleDrill($"Scenarioer {PriorityTitle(key)}", d => HasPriority(d.Scenario, key)),
            ("chart.coverageGaps", _) => EligibleDrill(key == Unprioritized ? "Scenarioer uten oppgitt prioritet og uten testtilfeller" : key == OtherPriorities ? "Scenarioer med annen prioritet og uten testtilfeller" : $"{key} uten testtilfeller", d => HasPriority(d.Scenario, key) && d.Open),
            // «Testgrunnlag» (2026-12-02): every unit of the card opens exactly the suggestions it counts.
            // 2026-12-03 (§18): a table row's counts open exactly the records the cell counts — the row's acceptance scenarios, or its requirements
            // without a scenario (a documentation source's records included) — with the same row definition as Rows (module / document / story).
            ("row.scenarios", _) => Scenarios(RowTitle(s, level, key, "scenarioer"), d => InRow(d, level, key) && (level == Level.Specification || d.Scenario.IsAcceptanceScenario)),
            ("row.requirements", _) when level != Level.Specification => Scenarios(RowTitle(s, level, key, "krav uten scenario"), d => InRow(d, level, key) && d.Scenario.RequirementOnly),
            ("basis", "all") =>Scenarios("Alle scenarioforslag i utvalget", _ => true),
            ("basis", "acceptance") => Scenarios("Akseptansescenarioer", d => !d.Scenario.RequirementOnly && !d.Scenario.Standalone),
            ("basis", "documented") => Scenarios("Dokumenterte tester", d => !d.Scenario.RequirementOnly && d.Scenario.Standalone),
            ("basis", "requirements") => Scenarios("Krav uten akseptansescenario", d => d.Scenario.RequirementOnly),
            ("basis", "uncovered") => EligibleDrill("Akseptansescenarioer og dokumenterte tester uten testtilfelle", d => d.Open),
            ("chart.blockers", "hindrance") => Cases("Testtilfeller med registrert hindring", x => x.Hindrance),
            ("chart.blockers", "clarify") => Cases("Testtilfeller som venter på svar", x => x.Review == TestCaseReviewState.NeedsClarification),
            ("chart.blockers", "expected") => Cases("Testtilfeller der forventet resultat må avklares", x => x.MissingExpected),
            ("chart.blockers", "steps") => Cases("Testtilfeller uten teststeg", x => x.MissingSteps),
            ("chart.blockers", "data") => Cases("Testtilfeller uten koblet testdata", x => x.NoTestData),
            ("chart.sourceChanges", "changed") => Cases("Testtilfeller der kilden er endret", x => x.SourceState == CaseSourceState.Changed),
            ("chart.sourceChanges", "removed") => Cases("Testtilfeller der kilden er fjernet", x => x.SourceState == CaseSourceState.Removed),
            ("chart.sourceChanges", "unavailable") => Cases("Testtilfeller som ikke kunne sammenlignes", x => x.SourceState == CaseSourceState.SourceUnavailable),
            ("chart.sourceChanges", "notCompared") => Cases("Testtilfeller som ikke er sammenlignet med gjeldende kildeversjon", x => x.SourceState == CaseSourceState.NotCompared),
            ("chart.moduleApproval", _) => Cases($"{key}: godkjente testtilfeller", x => x.Module == key && x.Review == TestCaseReviewState.Accepted),
            ("panel.translationReview", "missing") => Cases("Testtilfeller som mangler norsk tekst", x => x.Translation == TranslationState.None),
            ("panel.translationReview", "machine") => Cases("Maskinoversatte testtilfeller som ikke er gjennomgått", x => x.Translation == TranslationState.Current && x.TranslationOrigin == TranslationOrigin.Machine),
            ("panel.translationReview", "stale") => Cases("Oversettelser som må gjennomgås", x => x.Translation == TranslationState.SourceChanged),
            ("panel.translationReview", "reviewed") => Cases("Oversettelser redigert eller skrevet av en person", x => x.Translation == TranslationState.Current && x.TranslationOrigin is TranslationOrigin.MachineEdited or TranslationOrigin.Manual),
            ("chart.scenarioReadiness", _) => Scenarios(Enum.TryParse<PreparationStatus>(key, out var ps) ? ReadinessLabel(ps) : key,
                d => d.Scenario.IsAcceptanceScenario && d.Scenario.Preparation?.ToString() == key),
            ("chart.scenarioTypes", _) => Scenarios($"{TypeTitle(key)} akseptansescenarioer", d => d.Scenario.IsAcceptanceScenario && d.Scenario.Type.ToString() == key),
            ("chart.nfrCategories", _) => Enum.TryParse<QualityAttribute>(key, out var quality)
                ? Scenarios($"Scenarioer som gjelder {ScenarioTypeClassifier.Label(quality).ToLowerInvariant()}", d => d.Scenario.IsAcceptanceScenario && (d.Scenario.Qualities ?? []).Contains(quality)) : null,
            ("chart.gapsByType", _) => Scenarios($"{TypeTitle(key)} akseptansescenarioer uten testtilfeller", d => d.Scenario.IsAcceptanceScenario && d.Scenario.Type.ToString() == key && d.Open),
            ("chart.usImplementation", _) => Enum.TryParse<UserStoryTaskStatus>(key, out var status)
                ? new(chart, key, $"Brukerhistorier: {UserStoryStatusText.Label(status)}", [], []) { Stories = [.. s.Stories.Where(x => x.Status == status)], StoryStatus = status } : null,
            // 2026-12-02: the count leaves requirements without a scenario out; the list did not (a P1 requirement-only row would have been listed).
            ("panel.p1Attention", "p1-uncovered") => EligibleDrill("P1-scenarioer uten testtilfeller", d => d.Scenario.Priority == "P1" && d.Open),
            ("panel.p1Attention", "p1-approval") => Cases("P1-testtilfeller som venter på godkjenning", x => x.Priority == "P1" && x.Review != TestCaseReviewState.Accepted),
            ("panel.p1Attention", "p1-ready") => Cases("P1-testtilfeller som ikke er klare til testing", x => x.Priority == "P1" && !x.Ready),
            ("panel.p1Attention", "p1-source") => Cases("P1-testtilfeller som må gjennomgås etter kildeendring", x => x.Priority == "P1" && x.SourceState is CaseSourceState.Changed or CaseSourceState.Removed),
            _ => null,
        };
    }

    // ── User story status and scenario type (2026-11-26) ────────────────────────────────────────────────────────────────────

    private static string TypeTitle(string key) => Enum.TryParse<ScenarioRequirementType>(key, out var t) ? ScenarioTypeClassifier.GroupLabel(t) : key;

    private static IEnumerable<OverviewScenario> Acceptance(Slice s) => s.Specifications.SelectMany(x => x.Scenarios).Where(sc => sc.IsAcceptanceScenario);

    /// <summary>Unique user stories per figure (a story counts once; each has exactly one task status). Null when the status is unavailable.</summary>
    public static int? StoryCount(Slice s, Func<OverviewStoryStatus, bool> match) => s.StoriesAvailable
        ? s.Stories.DistinctBy(x => Key(x.SpecificationPath, x.StoryKey)).Count(match) : null;

    public static int? StoriesInProgress(Slice s) => StoryCount(s, x => x.Status == UserStoryTaskStatus.InProgress);
    public static int? StoriesWithOpenTasks(Slice s) => StoryCount(s, x => x.Eligible > 0 && x.Remaining > 0);
    public static int? StoriesTasksCompleted(Slice s) => StoryCount(s, x => x.Status == UserStoryTaskStatus.TasksCompleted);
    public static int? StoriesNeedingClarification(Slice s) => StoryCount(s, x => x.Status == UserStoryTaskStatus.NeedsClarification);

    /// <summary>«Klargjøring av scenarioer»: unique scenarios per readiness status (mutually exclusive; optional items never count as missing).</summary>
    public static IReadOnlyList<DeliveryBar> ScenarioReadiness(Slice s) =>
        [.. new[] { PreparationStatus.Ready, PreparationStatus.NeedsPreparation, PreparationStatus.NeedsAssessment }
            .Select(st => (st, TileScenarios(s).Count(sc => sc.Preparation == st))).Where(x => x.Item2 > 0)
            .Select(x => Bar(x.st.ToString(), ReadinessLabel(x.st), x.Item2,
                x.st switch { PreparationStatus.Ready => DeliveryDashboardTone.Ready, PreparationStatus.NeedsPreparation => DeliveryDashboardTone.Blocker, _ => DeliveryDashboardTone.Review },
                $"{x.Item2} scenarioer"))];

    // ── Custom KPI tiles (2026-11-26) ──

    /// <summary>The unique scenarios a tile can count: acceptance scenarios and standalone documented tests (requirements without a scenario,
    /// user stories, cases and plan occurrences are never counted), one per identity even when it appears in several places.</summary>
    public static IReadOnlyList<OverviewScenario> TileScenarios(Slice s) =>
        [.. s.Specifications.SelectMany(x => x.Scenarios.Select(sc => (Path: x.Path, Scenario: sc)))
            .Where(x => x.Scenario.IsAcceptanceScenario || x.Scenario.Standalone)
            .DistinctBy(x => Key(x.Path, x.Scenario.Identity), StringComparer.Ordinal).Select(x => x.Scenario)];

    public static bool Matches(OverviewScenario sc, DashboardKpiTile t) => t.Dimension switch
    {
        KpiTileDimension.TestLevel => sc.Level.ToString() == t.Metric,
        KpiTileDimension.ScenarioType => sc.Type.ToString() == t.Metric,
        _ => false,
    };

    /// <summary>The tile's count in the scope; null when the scenarios are not available (shown as «—», never an invented 0).</summary>
    public static int? TileCount(Slice s, DashboardKpiTile t) => s.ScenariosAvailable ? TileScenarios(s).Count(sc => Matches(sc, t)) : null;

    /// <summary>How many of the counted scenarios have their level only DECLARED by a document («Dokumentert E2E», not verified).</summary>
    public static int TileDeclared(Slice s, DashboardKpiTile t) => s.ScenariosAvailable ? TileScenarios(s).Count(sc => Matches(sc, t) && sc.LevelDeclared) : 0;

    /// <summary>
    /// FUN-014 (2026-11-27): the exact scenarios a tile counts — the same population and rule as <see cref="TileCount"/> (unique identities of
    /// acceptance scenarios and documented tests, across the project). Before, a tile opened Finn og forstå with only a level filter, which there
    /// applies to the selected module/specification and to every suggestion of that level: «8 E2E» opened 11 (8 documented tests + 3 suggestions).
    /// </summary>
    public static Drill TileDrill(Slice s, DashboardKpiTile t, string title)
    {
        var covered = CoveredKeys(s.Cases);
        var counted = s.Specifications.SelectMany(spec => spec.Scenarios.Where(sc => (sc.IsAcceptanceScenario || sc.Standalone) && Matches(sc, t)
            ).Select(sc => Key(spec.Path, sc.Identity))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = s.ScenariosAvailable
            ? AllScenarios(s, covered).Where(d => !d.Scenario.RequirementOnly && counted.Contains(Key(d.Specification.Path, d.Scenario.Identity)))
                .DistinctBy(d => Key(d.Specification.Path, d.Scenario.Identity), StringComparer.Ordinal).ToList()
            : [];
        return new Drill("tile", t.Id, title, rows, []);
    }

    /// <summary>What an E2E tile counts and what it does not (FUN-014).</summary>
    public static string? TileMeaning(DashboardKpiTile t) => t.Dimension == KpiTileDimension.TestLevel && t.Metric == nameof(ScenarioTestLevel.EndToEnd)
        ? "Dokumenterte E2E-tester: tester i kildens testspesifikasjoner som selv sier at de er ende til ende (for eksempel TEST-E). Nivået er oppgitt i dokumentet, "
          + "ikke verifisert. E2E-scenarioforslag (fra andre kilder, som integrasjonsflyter) telles ikke her. «Har testtilfelle» betyr forberedt, ikke kjørt eller bestått."
        : null;

    /// <summary>Finn og forstå's filter for a tile: exactly the tile's dimension and value; nothing else is changed.</summary>
    public static ScenarioBrowserPresentation.Filter TileFilter(DashboardKpiTile t) => t.Dimension == KpiTileDimension.TestLevel
        ? new ScenarioBrowserPresentation.Filter(All: true, TestLevel: t.Metric)
        : new ScenarioBrowserPresentation.Filter(All: true, ScenarioType: t.Metric);

    /// <summary>Acceptance scenarios of exactly one type (a mixed scenario is only «Blandet»). Null when no specification is stored.</summary>
    public static int? ScenariosOfType(Slice s, ScenarioRequirementType type) => s.ScenariosAvailable ? Acceptance(s).Count(sc => sc.Type == type) : null;

    /// <summary>Implementeringsframdrift: user stories per task status — mutually exclusive, so the bars add up to the stories in scope.</summary>
    public static IReadOnlyList<DeliveryBar> StoryImplementation(Slice s) => !s.StoriesAvailable ? [] :
        [.. UserStoryStatusText.FilterOrder.Select(st => (st, s.Stories.DistinctBy(x => Key(x.SpecificationPath, x.StoryKey)).Count(x => x.Status == st))).Where(x => x.Item2 > 0)
            .Select(x => Bar(x.st.ToString(), UserStoryStatusText.Label(x.st), x.Item2, x.st switch
            {
                UserStoryTaskStatus.TasksCompleted => DeliveryDashboardTone.Ready, UserStoryTaskStatus.InProgress => DeliveryDashboardTone.Progress,
                UserStoryTaskStatus.DependencyPending or UserStoryTaskStatus.NeedsClarification => DeliveryDashboardTone.Review, _ => DeliveryDashboardTone.Neutral,
            }, $"{x.Item2} brukerhistorier"))];

    /// <summary>Scenarioer etter type: acceptance scenarios, each in exactly one type.</summary>
    public static IReadOnlyList<DeliveryBar> ScenarioTypes(Slice s) => !s.ScenariosAvailable ? [] :
        [.. ScenarioTypeClassifier.Order.Select(t => (t, Acceptance(s).Count(sc => sc.Type == t))).Where(x => x.Item2 > 0)
            .Select(x => Bar(x.t.ToString(), ScenarioTypeClassifier.GroupLabel(x.t), x.Item2, x.t == ScenarioRequirementType.Unclassified ? DeliveryDashboardTone.Review : DeliveryDashboardTone.Neutral,
                $"{x.Item2} akseptansescenarioer"))];

    /// <summary>Ikke-funksjonelle scenarioer per kategori: a scenario with two qualities is in both bars (the note says so).</summary>
    public static IReadOnlyList<DeliveryBar> NonFunctionalCategories(Slice s) => !s.ScenariosAvailable ? [] :
        [.. Enum.GetValues<QualityAttribute>().Select(q => (q, Acceptance(s).Count(sc => sc.Type is ScenarioRequirementType.NonFunctional or ScenarioRequirementType.Mixed && (sc.Qualities ?? []).Contains(q))))
            .Where(x => x.Item2 > 0).Select(x => Bar(x.q.ToString(), ScenarioTypeClassifier.Label(x.q), x.Item2, DeliveryDashboardTone.Neutral, $"{x.Item2} scenarioer"))];

    /// <summary>Manglende dekning etter type: acceptance scenarios without a saved case, by type.</summary>
    public static IReadOnlyList<DeliveryBar> GapsByType(Slice s)
    {
        if (!s.ScenariosAvailable) return [];
        var covered = CoveredKeys(s.Cases);
        var open = s.Specifications.SelectMany(x => x.Scenarios.Where(sc => sc.IsAcceptanceScenario && !IsCovered(x, sc, covered))).ToList();
        return [.. ScenarioTypeClassifier.Order.Select(t => (t, open.Count(sc => sc.Type == t))).Where(x => x.Item2 > 0)
            .Select(x => Bar(x.t.ToString(), $"{ScenarioTypeClassifier.GroupLabel(x.t)} uten testtilfeller", x.Item2, DeliveryDashboardTone.Review, $"{x.Item2} akseptansescenarioer uten lagret testtilfelle"))];
    }

    /// <summary>Oversettelser til gjennomgang: from the stored translation state only (nothing is translated to compute it).</summary>
    public static IReadOnlyList<DeliveryBar> Translations(Slice s) =>
    [.. new[]
        {
            ("missing", "Mangler norsk tekst", s.Cases.Count(c => c.Translation == TranslationState.None), DeliveryDashboardTone.Neutral),
            ("machine", "Maskinoversatt — ikke gjennomgått", s.Cases.Count(c => c.Translation == TranslationState.Current && c.TranslationOrigin == TranslationOrigin.Machine), DeliveryDashboardTone.Review),
            ("stale", "Må gjennomgås (originalen er endret)", s.Cases.Count(c => c.Translation == TranslationState.SourceChanged), DeliveryDashboardTone.Blocker),
            ("reviewed", "Redigert eller skrevet av en person", s.Cases.Count(c => c.Translation == TranslationState.Current && c.TranslationOrigin is TranslationOrigin.MachineEdited or TranslationOrigin.Manual), DeliveryDashboardTone.Ready),
        }.Where(x => x.Item3 > 0).Select(x => Bar(x.Item1, x.Item2, x.Item3, x.Item4, $"{x.Item3} testtilfeller"))];
}
