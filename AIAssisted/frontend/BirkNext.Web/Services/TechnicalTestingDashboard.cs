using BirkNext.TestPlanning;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;

namespace BirkNext.Web.Services;

/// <summary>
/// Teknisk testoversikt and the manual E2E area of Testoversikt (Technical Testing V1/V2, 2026-11-28): figures over the SAME inventory and plans as
/// Manual Testing — the project's last scenario discovery (classified by <see cref="TestWorkClassifier"/> / <see cref="E2ERules"/>, with the testers'
/// explicit method choices) and the saved cases of the shared plans. Every figure carries the exact records behind it (candidate ids, or plan/case
/// ids), so a drilldown opens exactly what was counted. Unique flows (one per source identity), scenario candidates, prepared cases and recorded
/// results are separate figures; a discovered or automated candidate is never an executed test. Pure; no I/O.
/// </summary>
public static class TechnicalTestingDashboard
{
    public const string E2E = "e2e", E2EFlowsKey = "e2e-flows", E2EConfirmed = "e2e-confirmed", E2ECandidate = "e2e-candidate", Api = "api", GraphQl = "graphql", Integration = "integration",
        Clarify = "clarify", Automated = "automated", Deviation = "deviation",
        // 2026-12-01: the area cards of Finn og analyser open these too (page checks → Frontend & UI; authorization checks → APIs & contracts).
        Pages = "pages", AuthorizationChecks = "auth",
        // 2026-12-06: technical work with neither a test in the source that names it nor a technical case — coverage unknown (not «uncovered»).
        NoKnownTest = "no-known-test";
    public const string Prepared = "prepared", Ready = "ready", Approved = "approved", SourceAffected = "source";
    public const string Executed = "executed", Passed = "passed", Failed = "failed", Blocked = "blocked";
    public const string ManualE2EFlows = "m-e2e-flows", ManualE2EConfirmed = "m-e2e-confirmed", ManualE2ECandidate = "m-e2e-candidate", ManualE2ECases = "m-e2e-cases", ManualE2EReady = "m-e2e-ready",
        ManualE2EMissing = "m-e2e-missing", ManualE2ESource = "m-e2e-source";

    /// <param name="Paths">The source files the candidate's evidence names (its specification, contract, test document …).</param>
    /// <param name="Modules">The modules of those files (canonical module rule); more than one = a cross-module flow.</param>
    public sealed record Work(DiscoveredScenario Candidate, TestWorkClassification Classification)
    {
        public IReadOnlyList<string> Paths { get; init; } = [];
        public IReadOnlyList<string> Modules { get; init; } = [];
        /// <summary>2026-12-06: crosses modules by the shared rule (<see cref="DiscoveryModuleScope.IsCrossModule"/>: files in two or more modules, or
        /// an application-level end-to-end flow) — listed under «På tvers av moduler», not in each module it touches; the server uses the same rule.</summary>
        public bool CrossModule { get; init; }
    }

    /// <param name="Value">The count; equals <see cref="Candidates"/> or <see cref="Cases"/> count.</param>
    public sealed record Figure(string Key, string Label, int Value, string Detail, IReadOnlyList<Work> Candidates, IReadOnlyList<OverviewCase> Cases, bool OfCases = false)
    {
        public bool OpensCases => OfCases;
    }

    public sealed record Dashboard(IReadOnlyList<Figure> Discovered, IReadOnlyList<Figure> Prepared, IReadOnlyList<Figure> Execution, IReadOnlyList<Work> All,
        IReadOnlyList<OverviewCase> TechnicalCases)
    {
        /// <summary>The candidate ids of the work in the dashboard's scope (2026-12-06: per-area coverage uses the same scope as the figures).</summary>
        public IReadOnlySet<string> InScopeIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>2026-12-06 (user: «Can we trust this board?»): the technical work of the scope — the population «Kildebeholdning» counts and
        /// «Automatisert i kilden», «Ikke verifisert» and every «Funnet i kilden» figure are subsets of, so the figures add up.</summary>
        public IReadOnlyList<Work> Technical { get; init; } = [];
        public Figure? Find(string key) => Discovered.Concat(Prepared).Concat(Execution).FirstOrDefault(f => f.Key == key);
        /// <summary>DEF-DASH-04: work no source file places in a module (test-pack journeys, guide flows without file evidence): counted for the whole
        /// project only, so a module or document view says how many it does not include instead of silently showing fewer.</summary>
        public int ApplicationLevel => All.Count(w => w.Modules.Count == 1 && w.Modules[0] == ModuleStructure.Unassigned);
    }

    // ── Method decisions (precedence: evidence → rules → the person's choice) ───────────────────────────────────────────────────────────────────

    /// <summary>The newest explicit choice per scenario source identity (a legacy choice without an identity is not applied to anything).</summary>
    /// <remarks>2026-12-04: the map also knows which choices the project's classification rules made (<see cref="DecisionMap.ByRule"/>), so a
    /// reason says «Klassifiseringsregel», never «Personens valg», for those.</remarks>
    public static IReadOnlyDictionary<string, ScenarioTestKind> Decisions(IEnumerable<OverviewMethodDecision> decisions)
    {
        var map = new DecisionMap();
        foreach (var g in decisions.Where(d => d.SourceIdentity is not null).GroupBy(d => d.SourceIdentity!, StringComparer.Ordinal))
        {
            var newest = g.OrderBy(d => d.At).Last();
            map[g.Key] = newest.Kind;
            if (newest.By == ScenarioClassification.RuleActor) map.ByRule.Add(g.Key);
        }
        return map;
    }

    /// <summary>The newest choice per identity, and which of them a classification rule made (not a person).</summary>
    public sealed class DecisionMap() : Dictionary<string, ScenarioTestKind>(StringComparer.Ordinal)
    {
        public HashSet<string> ByRule { get; } = new(StringComparer.Ordinal);
    }

    // ── Source attribution and scope ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The source files a candidate's evidence names: its user story's specification, then the path part of each evidence reference
    /// («file:line#op», «file#id»). Never a title.</summary>
    public static IReadOnlyList<string> PathsOf(DiscoveredScenario c)
    {
        var list = new List<string>();
        if (c.Story?.SpecificationPath is { Length: > 0 } spec) list.Add(spec);
        foreach (var e in c.Evidence)
        {
            var r = e.Reference;
            if (string.IsNullOrWhiteSpace(r)) continue;
            // DEF-DASH-04 (2026-11-30): a guide's source evidence is «label:file:lines …» («M2LB.zip (AIAssisted/testdata; …):SkoleService/specs/…:lines 46»);
            // only the file part is a path — the archive label made the flow a module of its own («M2LB.zip (AIAssisted»).
            if (e.Kind == "source-evidence")
            {
                if (r.Split(':').FirstOrDefault(p => p.Contains('/') && !p.Contains(".zip", StringComparison.OrdinalIgnoreCase) && !p.StartsWith("lines", StringComparison.Ordinal)) is { } file)
                    list.Add(file.Trim().Replace('\\', '/'));
                continue;
            }
            var hash = r.IndexOf('#');
            var path = hash > 0 ? r[..hash] : r;
            var colon = path.LastIndexOf(':');
            if (colon > 1 && path[(colon + 1)..].All(char.IsDigit)) path = path[..colon];
            if (path.Contains('/') || path.Contains('.')) list.Add(path.Replace('\\', '/'));
        }
        // 2026-12-07: a component's files are its module's files («[Tiltak 2]/…»).
        return [.. list.Select(p => ModuleStructure.WithComponent(c.Component, p)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>One entry per scenario identity (the same operation in two contract files is one piece of work), classified with the person's choice,
    /// attributed to its source files and modules by the canonical module rule.</summary>
    public static IReadOnlyList<Work> Classify(IEnumerable<DiscoveredScenario> candidates, IReadOnlyDictionary<string, ScenarioTestKind>? reviewed = null,
        IEnumerable<string>? knownSpecificationPaths = null)
    {
        var unique = candidates.GroupBy(c => c.SourceIdentity is { Length: > 0 } id ? id : "#" + c.CandidateId, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var paths = unique.ToDictionary(c => c.CandidateId, PathsOf, StringComparer.Ordinal);
        var roots = new HashSet<string>(ModuleStructure.RootsOf(paths.Values.SelectMany(p => p).Concat(knownSpecificationPaths ?? []).Select(p => (string?)p)), StringComparer.Ordinal);
        string ModuleFor(string path) { if (ModuleStructure.StrongRoot(path) is { } own) roots.Add(own); return ModuleStructure.OverviewModule(path, roots); }
        return [.. unique.Select(c =>
        {
            var own = paths[c.CandidateId];
            var decided = reviewed is not null && c.SourceIdentity is { Length: > 0 } sid && reviewed.TryGetValue(sid, out var d) ? d : (ScenarioTestKind?)null;
            var byRule = decided is not null && reviewed is DecisionMap map && map.ByRule.Contains(c.SourceIdentity);
            return new Work(c, TestWorkClassifier.Classify(c, decided, byRule))
            {
                Paths = own,
                Modules = own.Count == 0 ? [ModuleStructure.Unassigned] : [.. own.Select(ModuleFor).Distinct(StringComparer.Ordinal)],
                CrossModule = DiscoveryModuleScope.IsCrossModule(c, DiscoveryModuleScope.ModulesOf(c, roots)),
            };
        })];
    }

    /// <summary>
    /// Scope membership of a candidate, with the same scope contract as Testoversikt (<see cref="O.Scope"/>): project = all; module = any of its
    /// files lies in the module — except a scenario that crosses modules, which is under «På tvers av moduler» (2026-12-06, the user's choice; before,
    /// it was counted in every module it touches); specification pack = any file of that pack (in the module, when one is chosen); document = that file exactly.
    /// </summary>
    public static bool InScope(Work w, O.Scope scope) => InScope(w, scope, technicalFollowsModule: false);

    /// <summary>
    /// 2026-12-12 (final hardening, A-1: Finn og forstå said «Ingenting funnet i kilden» for API/Integrasjon/Ytelse on real M2LB with SkoleService
    /// and its specification chosen): contract operations, page checks and integrations cite contract and source files
    /// (SkoleService/autodoc/openapi.yaml), never a specification document, so a specification choice removed every one of them although the
    /// scenario list (<see cref="DiscoveryModuleScope.InModule"/>) keeps them. With <paramref name="technicalFollowsModule"/> (a valid choice, checked
    /// against the project's specifications by <see cref="TechnicalWorkFollowsModule"/>), work that does not come from a specification follows the
    /// chosen MODULE, exactly as the scenario list does; specification scenarios stay narrowed to the document/pack. An invalid or stale choice
    /// never widens (T30, TECH-B26).
    /// </summary>
    public static bool InScope(Work w, O.Scope scope, bool technicalFollowsModule)
    {
        if (technicalFollowsModule && scope.Level == O.Level.Specification && scope.Module is { } chosenModule
            && w.Candidate.CapabilityId is not ("specification" or "test-specification"))
            return InScope(w, new O.Scope(O.Level.Module, chosenModule, null), false);
        string Name(string? module) => string.IsNullOrEmpty(module) ? ModuleStructure.ProjectWide : module;
        bool InModule() => scope.Module is null || w.Modules.Contains(Name(scope.Module), StringComparer.Ordinal);
        return scope.Level switch
        {
            O.Level.Module when scope.Module == DiscoveryModuleScope.CrossModule => w.CrossModule,
            O.Level.Module => !w.CrossModule && w.Modules.Contains(Name(scope.Module), StringComparer.Ordinal),
            O.Level.Specification when scope.SpecificationPath is { } doc => InModule() && w.Paths.Any(p => ManualTestingDrillNavigation.SamePath(p, doc)),
            O.Level.Specification when scope.SpecificationPack is { } pack => InModule()
                && w.Paths.Any(p => string.Equals(Explorers.ArtifactModules.FeatureOf(p), pack, StringComparison.OrdinalIgnoreCase)),
            O.Level.Specification => false,
            _ => true,
        };
    }

    // ── Populations ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Technical cases: a case typed «Teknisk»; or — without a type of its own — a case whose scenario (same source identity) is technical or hybrid
    /// work (including a person's «Teknisk»/«Begge» choice). A case typed «Manuell» is never technical work. Each physical case counts once.
    /// </summary>
    public static IReadOnlyList<OverviewCase> TechnicalCases(IEnumerable<OverviewCase> cases, IReadOnlyList<Work> work)
    {
        var technical = work.Where(w => w.Classification.TechnicalDefault && w.Candidate.SourceIdentity is { Length: > 0 })
            .Select(w => w.Candidate.SourceIdentity).ToHashSet(StringComparer.Ordinal);
        // 2026-12-06 (filter review): «Manuell og teknisk» is technical work too (and manual work in Testoversikt); before, only «Teknisk» counted here.
        return [.. cases.Where(c => c.EffectiveTestKind is ScenarioTestKind.Technical or ScenarioTestKind.Both || c.EffectiveTestKind is null && c.ScenarioIdentity is { } id && technical.Contains(id))
            .DistinctBy(c => (c.PlanId, c.CaseId))];
    }

    /// <summary>Of <paramref name="technicalCases"/>: those that are also manual work — the case's own type «Begge», else (no own type) its
    /// scenario's method «Begge» (manual and technical by default). A plan of such cases is not «technical» alone (fidelity audit 2026-12-02).</summary>
    public static IReadOnlyList<OverviewCase> AlsoManual(IEnumerable<OverviewCase> technicalCases, IReadOnlyList<Work> work)
    {
        var both = work.Where(w => w.Classification.ManualDefault && w.Classification.TechnicalDefault && w.Candidate.SourceIdentity is { Length: > 0 })
            .Select(w => w.Candidate.SourceIdentity).ToHashSet(StringComparer.Ordinal);
        return [.. technicalCases.Where(c => c.TestKind == ScenarioTestKind.Both || c.TestKind is null && c.ScenarioIdentity is { } id && both.Contains(id))];
    }

    /// <summary>A test in the source names this scenario (a shared requirement is supporting evidence, never a link). A test exists — it is not run.</summary>
    public static bool HasAutomatedTest(Work w) => w.Candidate.ExistingTests.Any(t => t.Origin == TestScenarioLinkOrigin.Scenario);

    private static bool Affected(OverviewCase c) => c.SourceState is CaseSourceState.Changed or CaseSourceState.Removed or CaseSourceState.NotCompared or CaseSourceState.SourceUnavailable;

    /// <summary>2026-12-12: whether a specification-level choice is valid — one of the project's specification documents matches it (the document,
    /// in the pack when both are given) and lies in the chosen module — so technical work may follow the module. Unknown specifications: false.</summary>
    public static bool TechnicalWorkFollowsModule(O.Scope scope, IReadOnlyCollection<string>? knownSpecificationPaths)
    {
        if (scope.Level != O.Level.Specification || scope.Module is not { } module || module == DiscoveryModuleScope.CrossModule) return false;
        if (scope.SpecificationPath is null && scope.SpecificationPack is null) return false;
        if (knownSpecificationPaths is not { Count: > 0 } known) return false;
        var roots = new HashSet<string>(ModuleStructure.RootsOf(known.Select(p => (string?)p)), StringComparer.Ordinal);
        var wanted = string.IsNullOrEmpty(module) ? ModuleStructure.ProjectWide : module;
        return known.Any(p =>
            (scope.SpecificationPath is not { } doc || ManualTestingDrillNavigation.SamePath(p, doc))
            && (scope.SpecificationPack is not { } pack || string.Equals(Explorers.ArtifactModules.FeatureOf(p), pack, StringComparison.OrdinalIgnoreCase))
            && string.Equals(ModuleStructure.OverviewModule(p.Replace('\\', '/'), roots), wanted, StringComparison.Ordinal));
    }

    /// <param name="cases">The cases of the scope (the same slice Testoversikt uses: <see cref="O.Of"/>).</param>
    /// <summary>Technical Testing V3 (DEF-V3-01): how many stored candidates the page did NOT receive. 0 only for the server's complete technical
    /// population (<see cref="ScenarioDiscoveryResult.Population"/>) or an uncut result; any cut result is partial — whatever its source, because a
    /// specification scenario can be technical too (a Teknisk/Begge choice, one that needs classification).</summary>
    public static int TechnicalNotSent(ScenarioDiscoveryResult result) => result.Population is not null ? 0 : result.NotKept ?? 0;

    public static Dashboard Build(IEnumerable<DiscoveredScenario> candidates, IEnumerable<OverviewCase> cases, IReadOnlyDictionary<string, ScenarioTestKind>? reviewed = null,
        O.Scope? scope = null, IEnumerable<string>? knownSpecificationPaths = null)
    {
        var known = knownSpecificationPaths?.ToList();
        var all = Classify(candidates, reviewed, known);
        var widen = scope is not null && TechnicalWorkFollowsModule(scope, known);
        var inScope = scope is null ? all : [.. all.Where(w => InScope(w, scope, widen))];
        var caseList = cases.ToList();
        IReadOnlyList<OverviewCase>? technicalCasesCache = null;
        IReadOnlyList<OverviewCase> technicalCasesOf() => technicalCasesCache ??= TechnicalCases(caseList, all);
        IReadOnlySet<string>? caseIdsCache = null;
        IReadOnlySet<string> caseIds() => caseIdsCache ??= CaseIdentities(technicalCasesOf());
        var technical = inScope.Where(w => w.Classification.TechnicalDefault).ToList();
        Figure C(string key, string label, string detail, Func<Work, bool> match)
        {
            var list = technical.Where(match).ToList();
            return new(key, label, list.Count, detail, list, []);
        }
        // V4: logical flows and scenarios are different figures — one flow (a test-pack journey) can have several scenarios (E2EFlows).
        var e2eWork = technical.Where(w => w.Classification.E2E.Status is E2EStatus.Confirmed or E2EStatus.Candidate).ToList();
        var discovered = new List<Figure>
        {
            Flows(E2EFlowsKey, "Logiske tekniske E2E-flyter", e2eWork),
            C(E2EConfirmed, "Bekreftede tekniske E2E-scenarioer", "startpunkt, flere systemer, utfall og kilde", w => w.Classification.E2E.Status == E2EStatus.Confirmed),
            C(E2ECandidate, "E2E-kandidater (scenarioer)", "erklært eller antydet – må vurderes", w => w.Classification.E2E.Status == E2EStatus.Candidate),
            C(Api, "REST/API", "operasjoner i API-kontrakter", w => w.Classification.Category == TestWorkCategory.TechnicalApi),
            C(GraphQl, "GraphQL", "operasjoner i GraphQL-skjema", w => w.Classification.Category == TestWorkCategory.TechnicalGraphQl),
            C(Integration, "Integrasjon", "meldings- og systemintegrasjoner", w => w.Classification.Category == TestWorkCategory.TechnicalIntegration),
            C(Pages, "Sidesjekker", "sider med egen rute i UI-kilden: åpner siden", w => w.Candidate.CapabilityId == "ui-source" && w.Candidate.Type == ScenarioCandidateType.UiSmoke),
            C(AuthorizationChecks, "Tilgangskontroller", "operasjoner der kontrakten krever tilgang", w => w.Candidate.Type == ScenarioCandidateType.SecurityAuthorization),
            // Only a test that names THIS scenario (a shared requirement is supporting evidence, never a link to the scenario).
            C(Automated, "Automatisert test finnes", "i kilden – ikke kjørt", HasAutomatedTest),
            C(NoKnownTest, "Uten kjent test", "verken automatisert test i kilden eller teknisk testtilfelle – dekning ikke verifisert",
                w => !HasAutomatedTest(w) && !caseIds().Contains(w.Candidate.SourceIdentity)),
            C(Clarify, "Må klassifiseres", "kilden avgjør ikke hvem som tester", w => w.Classification.Category == TestWorkCategory.NeedsClassification
                || w.Classification.E2E.Status == E2EStatus.NeedsClarification),
            C(Deviation, "Valg avviker fra forslag", "personens valg gjelder", w => w.Classification.E2E.Deviates),
        };
        var technicalCases = technicalCasesOf();
        Figure K(string key, string label, string detail, Func<OverviewCase, bool> match)
        {
            var list = technicalCases.Where(match).ToList();
            return new(key, label, list.Count, detail, [], list, OfCases: true);
        }
        var prepared = new List<Figure>
        {
            K(Prepared, "Tekniske testtilfeller", "lagret i testplanene", _ => true),
            K(Ready, "Klare", "klare til kjøring", c => c.Ready),
            K(Approved, "Godkjent", "av de tekniske testtilfellene", c => c.Review == TestCaseReviewState.Accepted),
            K(SourceAffected, "Påvirket av kildeendring", "endret, fjernet eller ikke sammenlignet", Affected),
        };
        var execution = new List<Figure>
        {
            K(Executed, "Kjørt", "registrert resultat", c => c.Execution is ScenarioExecutionStatus.Passed or ScenarioExecutionStatus.Failed or ScenarioExecutionStatus.Blocked),
            K(Passed, "Bestått", "siste resultat", c => c.Execution == ScenarioExecutionStatus.Passed),
            K(Failed, "Feilet", "siste resultat", c => c.Execution == ScenarioExecutionStatus.Failed),
            K(Blocked, "Blokkert", "siste resultat", c => c.Execution == ScenarioExecutionStatus.Blocked),
        };
        return new(discovered, prepared, execution, all, technicalCases) { InScopeIds = inScope.Select(w => w.Candidate.CandidateId).ToHashSet(StringComparer.Ordinal), Technical = technical };
    }

    /// <summary>One part of «Kildebeholdning»: a label and the work it counts (every technical element of the scope is in exactly one part).</summary>
    public sealed record InventoryPart(string Key, string Label, int Count);

    /// <summary>
    /// 2026-12-06 (user: «1485 … 21 REST · 126 GraphQL · 0 sider · 0 integrasjoner» — the parts summed to 147): the parts of «Kildebeholdning» over
    /// the same work it counts (<see cref="Dashboard.Technical"/>), first match wins, so they always sum to the headline. Before, only the contract,
    /// page and integration parts were named; the specification scenarios classified Teknisk (the larger part) and the rest were not said.
    /// Empty parts are left out except REST and GraphQL (named even at 0, as before).
    /// </summary>
    public static IReadOnlyList<InventoryPart> InventoryParts(Dashboard d)
    {
        var parts = new (string Key, string Label, Func<Work, bool> Match)[]
        {
            (Api, "REST", w => w.Classification.Category == TestWorkCategory.TechnicalApi),
            (GraphQl, "GraphQL", w => w.Classification.Category == TestWorkCategory.TechnicalGraphQl),
            (Pages, "sider", w => w.Candidate.CapabilityId == ScenarioOwnership.UiSource && w.Candidate.Type == ScenarioCandidateType.UiSmoke),
            (Integration, "integrasjoner", w => w.Classification.Category == TestWorkCategory.TechnicalIntegration),
            ("specification", "fra spesifikasjoner", w => w.Candidate.CapabilityId is ScenarioOwnership.Specification or E2ERules.TestSpecification),
            ("other", "øvrige", _ => true),
        };
        var counts = new int[parts.Length];
        foreach (var w in d.Technical) counts[Array.FindIndex(parts, p => p.Match(w))]++;
        return [.. parts.Select((p, i) => new InventoryPart(p.Key, p.Label, counts[i])).Where(p => p.Count > 0 || p.Key is Api or GraphQl)];
    }

    /// <summary>The plans Technical Testing lists (tagged Teknisk or Manuell og teknisk, <see cref="TestPlanKinds.InTechnicalTesting"/>), their recent
    /// changes and their cases — the mirror of <see cref="O.ForManual"/>'s plan filter, so Teknisk testoversikt never counts or shows a testplan of
    /// Manual Testing (2026-12-06: «Planlagt 70» counted the technical cases of every testplan). Scenarios are left as they are.</summary>
    public static ManualTestingOverview ForTechnical(ManualTestingOverview o)
    {
        var plans = o.Plans.Where(p => TestPlanKinds.InTechnicalTesting(p.Kind)).Select(p => p.Id).ToHashSet();
        return o with
        {
            Plans = [.. o.Plans.Where(p => plans.Contains(p.Id))],
            RecentRevisions = [.. o.RecentRevisions.Where(r => plans.Contains(r.PlanId))],
            Cases = [.. o.Cases.Where(c => plans.Contains(c.PlanId))],
        };
    }

    /// <summary>The scenario identities these cases cover (their own scenario and the ones they also cover).</summary>
    public static IReadOnlySet<string> CaseIdentities(IEnumerable<OverviewCase> cases) =>
        cases.SelectMany(c => (c.AlsoCovers ?? []).Select(r => r.Identity).Prepend(c.ScenarioIdentity)).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The manual E2E area of Testoversikt: end-to-end flows a person executes (manual or both), by certainty — confirmed flows never include
    /// unreviewed candidates — and the manual population's cases of those flows. <paramref name="manualCases"/> is the manual population of the scope.
    /// </summary>
    public static IReadOnlyList<Figure> ManualE2E(IEnumerable<DiscoveredScenario> candidates, IEnumerable<OverviewCase> manualCases,
        IReadOnlyDictionary<string, ScenarioTestKind>? reviewed = null, O.Scope? scope = null, IEnumerable<string>? knownSpecificationPaths = null)
    {
        var flows = Classify(candidates, reviewed, knownSpecificationPaths)
            .Where(w => w.Classification.ManualDefault && w.Classification.E2E.IsE2E && (scope is null || InScope(w, scope))).ToList(); // scenarios of E2E flows
        var identities = flows.Select(w => w.Candidate.SourceIdentity).Where(i => i.Length > 0).ToHashSet(StringComparer.Ordinal);
        var cases = manualCases.Where(c => c.ScenarioIdentity is { } id && identities.Contains(id) || (c.AlsoCovers ?? []).Any(r => identities.Contains(r.Identity))).DistinctBy(c => (c.PlanId, c.CaseId)).ToList();
        var withCases = cases.SelectMany(c => (c.AlsoCovers ?? []).Select(r => r.Identity).Prepend(c.ScenarioIdentity)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        Figure F(string key, string label, string detail, IEnumerable<Work> list) { var l = list.ToList(); return new(key, label, l.Count, detail, l, []); }
        Figure K(string key, string label, string detail, Func<OverviewCase, bool> match) { var l = cases.Where(match).ToList(); return new(key, label, l.Count, detail, [], l, OfCases: true); }
        return
        [
            Flows(ManualE2EFlows, "Logiske E2E-flyter", flows.Where(w => w.Classification.E2E.Status is E2EStatus.Confirmed or E2EStatus.Candidate)),
            F(ManualE2EConfirmed, "Kildebekreftede E2E-scenarioer", "manuell eller begge", flows.Where(w => w.Classification.E2E.Status == E2EStatus.Confirmed)),
            F(ManualE2ECandidate, "E2E-kandidater (scenarioer)", "må vurderes", flows.Where(w => w.Classification.E2E.Status == E2EStatus.Candidate)),
            F(ManualE2EMissing, "Scenarioer uten testtilfelle", "kildebekreftede og kandidater", flows.Where(w => !withCases.Contains(w.Candidate.SourceIdentity))),
            K(ManualE2ECases, "E2E-testtilfeller", "forberedt", _ => true),
            K(ManualE2EReady, "Klare", "av E2E-testtilfellene", c => c.Ready),
            K(ManualE2ESource, "Påvirket av kildeendring", "av E2E-testtilfellene", Affected),
        ];
    }

    /// <summary>V4: the number of distinct LOGICAL flows of these E2E scenarios (<see cref="E2EFlows"/>); the figure opens all their scenarios.
    /// The detail says how many of the flows have at least one confirmed scenario, so a flow is never counted once per scenario.</summary>
    private static Figure Flows(string key, string label, IEnumerable<Work> e2eScenarios)
    {
        var list = e2eScenarios.ToList();
        var groups = list.GroupBy(w => E2EFlows.KeyOf(w.Candidate), StringComparer.Ordinal).ToList();
        var confirmed = groups.Count(g => g.Any(w => w.Classification.E2E.Status == E2EStatus.Confirmed));
        return new(key, label, groups.Count, $"{confirmed} med bekreftet scenario · {list.Count} scenarioer", list, []);
    }

    /// <summary>The drilldown address of a technical candidate figure: Finn og analyser filtered to exactly that figure (in the shared scope).</summary>
    public static string Href(string key) => $"{TechnicalTestingPresentation.AssessRoute}?work={Uri.EscapeDataString(key)}";

    /// <summary>One recommended next step, from the tester's actual technical testing status (Technical Testing UI review, 2026-11-30).</summary>
    public sealed record NextStep(string Key, string Label, string Href, string Why);

    /// <summary>
    /// The one next step on Teknisk testoversikt, from the figures of the shown scope — never from a specialist module's empty configuration (before:
    /// «Configure Critical E2E» whenever no critical flow existed, also with hundreds of scenarios waiting). Order: nothing discovered → source
    /// coverage; failed or blocked results → investigate; suggestions without prepared cases → Finn og analyser; prepared but none ready →
    /// Planlegg og klargjør; ready but not executed → Verifiser og undersøk; otherwise the plans and their results.
    /// </summary>
    public static NextStep Next(Dashboard d, bool discovered, int suggestions)
    {
        int V(string key) => d.Find(key)?.Value ?? 0;
        if (!discovered || suggestions == 0)
            return new("coverage", "Se kildedekningen", TechnicalTestingPresentation.AssessRoute,
                discovered ? "Ingen tekniske scenarioforslag i dette utvalget. Se hvilke kilder som er lest, og hva som mangler." : "Scenarioforslagene er ikke beregnet ennå.");
        if (V(Failed) + V(Blocked) is var problems and > 0)
            return new("investigate", "Undersøk feilede og blokkerte tester", TechnicalTestingPresentation.VerifyRoute, $"{problems} teknisk{(problems == 1 ? "" : "e")} test{(problems == 1 ? "" : "er")} feilet eller ble blokkert.");
        // 2026-12-06 (workflow correction): not «analyse 1 842 suggestions» — the area with the most work without a known test, and why.
        if (V(Prepared) == 0)
        {
            var coverage = TechnicalTestingPresentation.CoverageByArea(d);
            if (coverage.Where(c => c.Value.NoKnownTest > 0).OrderByDescending(c => c.Value.NoKnownTest).Select(c => (TechnicalArea?)c.Key).FirstOrDefault() is { } area)
            {
                var title = TechnicalTestingPresentation.Title(area);
                return new("assess", $"Se dekningen for {title}", $"{TechnicalTestingPresentation.AssessRoute}?area={TechnicalTestingPresentation.Slug(area)}",
                    $"{coverage[area].NoKnownTest} av {coverage[area].Found} kildeelementer i {title} har verken automatisert test i kilden eller testtilfelle. Start med ett område og velg hva som skal testes — ikke alt som er funnet, må få en test.");
            }
            return new("assess", "Se dekningen", TechnicalTestingPresentation.AssessRoute, "Det som er funnet, har en kjent test i kilden eller et testtilfelle. Se dekningen og hva som er verifisert.");
        }
        if (V(Ready) == 0)
            return new("configure", "Planlegg og klargjør", TechnicalTestingPresentation.ConfigureRoute, $"{V(Prepared)} forberedte testtilfeller, ingen klare til kjøring ennå.");
        if (V(Executed) == 0)
            return new("verify", "Åpne testplanene", TechnicalTestingPresentation.PlansRoute,$"{V(Ready)} testtilfeller er klare, ingen er kjørt ennå.");
        return new("plans", "Se testplanene", TechnicalTestingPresentation.PlansRoute, $"{V(Executed)} tester er kjørt. Se resultatene per testplan.");
    }

    public static string Label(TechnicalSurface surface) => surface switch
    {
        TechnicalSurface.Rest => "REST",
        TechnicalSurface.GraphQl => "GraphQL",
        TechnicalSurface.Messaging => "Meldinger",
        TechnicalSurface.Ui => "Brukergrensesnitt",
        _ => "–",
    };

    public static string Label(TestExecutionStyle style) => E2ERules.Label(style);
}
