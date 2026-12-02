using System.Text.Json.Serialization;

namespace BirkNext.TestPlanning;

// ── Suggested test plans (2026-11-30) ─────────────────────────────────────────────────────────────────────────────────────────────────────
// «Foreslått testplan»: a named PRESET selects discovered scenarios by explicit, visible criteria read from each scenario's own stable source
// identity — the module its specification lies in (PlanStructure.ModuleOf), its test pack or System Understanding guide (canonical key), or the UI
// source — never from a title. The preview lists every scenario the presets reach, included or excluded, with the reason. Nothing is created until
// the tester confirms; then the ordinary plan creation runs with the included scenario ids (server-validated against the same discovery). A
// suggestion never approves, executes or passes anything, and never turns a candidate into a confirmed E2E.

[JsonConverter(typeof(JsonStringEnumConverter))]
/// <summary><see cref="Capability"/> (2026-12-01): one OpenSpec capability (openspec/specs/&lt;capability&gt;/spec.md); an OpenSpec scenario gets this
/// preset instead of the module one, since an OpenSpec project at the root is one project-level module.</summary>
public enum SuggestedPlanPresetKind { Module, TestPack, Guide, UiPages, Capability }

/// <param name="Criterion">The rule in plain Norwegian, shown beside the preset (what it selects and from where).</param>
/// <param name="Scenarios">How many discovered scenarios the preset reaches (before the options).</param>
public sealed record SuggestedPlanPreset(string Id, SuggestedPlanPresetKind Kind, string Label, string Criterion, int Scenarios);

/// <summary>What a preset leaves out by default; each can be included explicitly.</summary>
public sealed record SuggestedPlanOptions
{
    /// <summary>Scenarios whose method is Technical (by the tester's choice, else the proposal). Default: left out of a manual plan.</summary>
    public bool IncludeTechnical { get; init; }
    /// <summary>Scenarios without an expected result in the source (they start as «Må avklares»).</summary>
    public bool IncludeWithoutExpectedResult { get; init; }
    /// <summary>Requirements no acceptance scenario describes (no steps to test yet).</summary>
    public bool IncludeRequirementsWithoutScenario { get; init; }
    /// <summary>E2E candidates (declared or suggested, not confirmed by the source). Default: included, and marked.</summary>
    public bool IncludeE2ECandidates { get; init; } = true;

    // ── Narrowing (2026-12-01): what the suggestion is FOR, applied to whatever the sources reach. ──
    /// <summary>«Bare ende-til-ende-flyter»: only scenarios of end-to-end flows (source-confirmed; candidates when <see cref="IncludeE2ECandidates"/>).
    /// Without a chosen source the whole project is read — the flows Testoversikt's «Ende-til-ende» card counts.</summary>
    public bool OnlyE2E { get; init; }
    /// <summary>Highest priority to include (1 = P1 only, 2 = P1 and P2); null = every priority. A scenario without a stated priority is left out
    /// when a limit is set (said, with the reason).</summary>
    public int? MaxPriority { get; init; }
    /// <summary>
    /// Leave out scenarios already in ANOTHER active test plan of the project. Default: off (2026-12-02) — a scenario may legitimately be in
    /// several plans (a manual and a technical plan, a new regression cycle); it is then included and marked
    /// (<see cref="SuggestedPlanFlag.InOtherActivePlan"/>, with the plan named). A plan never holds a scenario twice (the plan itself refuses a
    /// duplicate); scenarios only in archived plans are never restricted.
    /// </summary>
    public bool SkipPlanned { get; init; }
    /// <summary>
    /// 2026-12-02 («Lag E2E-testplan»): which E2E work the plan is for, by the SAME rules as the figures — <see cref="SuggestedE2EMethod.Manual"/>
    /// takes what Testoversikt's «Ende-til-ende» counts (manual and Begge work, <see cref="TestWorkClassification.ManualDefault"/>),
    /// <see cref="SuggestedE2EMethod.Technical"/> what Technical Testing counts (technical and Begge work, <see cref="TestWorkClassification.TechnicalDefault"/>),
    /// <see cref="SuggestedE2EMethod.Both"/> every E2E scenario. Null: the method is decided by <see cref="IncludeTechnical"/> as before.
    /// </summary>
    public SuggestedE2EMethod? E2EMethod { get; init; }

    /// <summary>«Lag E2E-testplan for hele prosjektet» (2026-12-02): the ONE set of options its counts, its preview and its plan are made with —
    /// end-to-end flows only, no source (the whole project), confirmed and candidates, those without an expected result included (marked), the
    /// chosen method; scenarios in another active plan included and marked unless <paramref name="skipPlanned"/>.</summary>
    public static SuggestedPlanOptions E2EPlan(SuggestedE2EMethod method, bool skipPlanned = false) =>
        new() { OnlyE2E = true, IncludeE2ECandidates = true, IncludeTechnical = true, IncludeWithoutExpectedResult = true, E2EMethod = method, SkipPlanned = skipPlanned };
}

/// <summary>2026-12-02: the counts under «Lag E2E-testplan for hele prosjektet»; <paramref name="Reason"/> says why none can be given.</summary>
public sealed record E2EPlanCounts(bool Available, string? Reason, List<SuggestedE2EMethodCount> Methods);

/// <summary>Manuell E2E, Teknisk E2E or Begge (2026-12-02).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SuggestedE2EMethod { Manual, Technical, Both }

/// <summary>2026-12-02: the exact outcome of one E2E method choice over the same population — what a plan with that choice takes.</summary>
/// <param name="Included">Scenarios the plan would take.</param>
/// <param name="AlreadyPlanned">Left out: already in an active test plan.</param>
/// <param name="OverLimit">Left out: over the plan limit.</param>
/// <param name="InOtherActivePlan">Of <paramref name="Included"/>: also in another active test plan (included, marked).</param>
public sealed record SuggestedE2EMethodCount(SuggestedE2EMethod Method, int Included, int AlreadyPlanned, int OverLimit, int InOtherActivePlan = 0);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SuggestedPlanExclusion { RequirementWithoutScenario, WithoutExpectedResult, E2ECandidate, TechnicalMethod, OverLimit, NotE2E, PriorityOutside, AlreadyPlanned, ManualMethod }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SuggestedPlanFlag { SourceConfirmedE2E, E2ECandidate, NoSteps, NotAssessedDownstream, PossibleOverlap, TechnicalMethod, WithoutExpectedResult, RequirementOnly, PrerequisiteMissing, ParticipatingModule, InOtherActivePlan }

/// <param name="Group">Where the scenario belongs: its module, else its area (journey, guide stage) or source.</param>
/// <param name="Presets">The chosen presets that reach it (a scenario reached by two presets is listed once).</param>
/// <param name="PlannedIn">The other active plan(s) the scenario is already in (excluded with <see cref="SuggestedPlanExclusion.AlreadyPlanned"/>, or
/// included and marked <see cref="SuggestedPlanFlag.InOtherActivePlan"/>).</param>
public sealed record SuggestedPlanItem(string CandidateId, string Title, string Group, string SourceCategory, List<string> Presets, List<SuggestedPlanFlag> Flags,
    SuggestedPlanExclusion? Excluded = null, string? PlannedIn = null);

public sealed record SuggestPlanRequest
{
    public string ProjectKey { get; init; } = "";
    public List<string> PresetIds { get; init; } = [];
    public SuggestedPlanOptions Options { get; init; } = new();
}

public sealed record SuggestedPlanPreview
{
    /// <summary>The discovery the suggestion was read from; the plan is created from exactly this one (a newer discovery makes the preview stale).</summary>
    public string DiscoveryId { get; init; } = "";
    public string? SnapshotLabel { get; init; }
    public DateTimeOffset DiscoveredAt { get; init; }
    /// <summary>Every preset the project's discovery offers.</summary>
    public List<SuggestedPlanPreset> Presets { get; init; } = [];
    public List<string> Chosen { get; init; } = [];
    public SuggestedPlanOptions Options { get; init; } = new();
    public List<SuggestedPlanItem> Included { get; init; } = [];
    public List<SuggestedPlanItem> Excluded { get; init; } = [];
    public int Limit { get; init; }
    /// <summary>What the tester must know about the basis (partial discovery, source problems) — never hidden.</summary>
    public List<string> Notes { get; init; } = [];
    /// <summary>A plan name proposed from the chosen presets.</summary>
    public string ProposedName { get; init; } = "";
    /// <summary>2026-12-02: with «Bare ende-til-ende-flyter», the exact outcome of each E2E method choice (Manuell, Teknisk, Begge) over this same
    /// population and options — computed by the same evaluation as <see cref="Included"/>, so a count shown before creation is what a plan takes.</summary>
    public List<SuggestedE2EMethodCount> E2EMethods { get; init; } = [];
}

public static class SuggestedTestPlans
{
    public const string RuleVersion = "suggested-plans/1";
    public const string UiPresetId = "ui";

    /// <summary>The presets a scenario belongs to (each by its own source identity; none for a contract operation or a declared test).</summary>
    public static IEnumerable<(string Id, SuggestedPlanPresetKind Kind, string Name)> PresetsOf(DiscoveredScenario c)
    {
        if (PlanStructure.OpenSpecSpecificationOf(c) is { } capability)
            yield return ("capability:" + capability.ToLowerInvariant(), SuggestedPlanPresetKind.Capability, capability);
        else if (c.CapabilityId == "specification" && PlanStructure.ModuleOf(c) is { } module) yield return ("module:" + module, SuggestedPlanPresetKind.Module, module);
        if (c.CapabilityId == "integration-journeys" && c.CanonicalKey.StartsWith("journey:", StringComparison.Ordinal)
            && c.CanonicalKey["journey:".Length..].Split(':') is { Length: >= 2 } parts && parts[0].Length > 0)
            yield return ("pack:" + parts[0], SuggestedPlanPresetKind.TestPack,
                c.Evidence.FirstOrDefault(e => e.Kind == "journey")?.Detail is { Length: > 0 } name && c.Engine.StartsWith("Test pack", StringComparison.Ordinal) ? name : parts[0]);
        if (c.CapabilityId == "system-guide" && c.CanonicalKey.StartsWith("guide:", StringComparison.Ordinal)
            && c.CanonicalKey["guide:".Length..].Split('/')[0] is { Length: > 0 } guide)
            yield return ("guide:" + guide, SuggestedPlanPresetKind.Guide, guide);
        if (c.CapabilityId == "ui-source") yield return (UiPresetId, SuggestedPlanPresetKind.UiPages, "UI");
    }

    /// <summary>Every preset of the population with its count, in a stable order: test packs and guides, modules, then the UI pages.</summary>
    public static List<SuggestedPlanPreset> Catalog(IEnumerable<DiscoveredScenario> population) =>
        [.. population.SelectMany(c => PresetsOf(c).Select(p => (p, c.CandidateId)))
            .GroupBy(x => x.p.Id, StringComparer.Ordinal)
            .Select(g => (First: g.First().p, Count: g.Select(x => x.CandidateId).Distinct(StringComparer.Ordinal).Count()))
            .Select(x => new SuggestedPlanPreset(x.First.Id, x.First.Kind, Label(x.First.Kind, x.First.Name), Criterion(x.First.Kind, x.First.Name, x.First.Id), x.Count))
            .OrderBy(p => p.Kind switch { SuggestedPlanPresetKind.TestPack => 0, SuggestedPlanPresetKind.Guide => 1, SuggestedPlanPresetKind.Module or SuggestedPlanPresetKind.Capability => 2, _ => 3 })
            .ThenBy(p => p.Label, StringComparer.CurrentCultureIgnoreCase)];

    public static string Label(SuggestedPlanPresetKind kind, string name) => kind switch
    {
        SuggestedPlanPresetKind.Module => name == ModuleStructure.ProjectWide ? "Prosjektets felles spesifikasjoner" : $"Modul {name}",
        SuggestedPlanPresetKind.Capability => PlanStructure.SpecificationModule(name) is { } owner
            ? $"Capability {PlanStructure.OpenSpecCapabilityName(name)} ({owner})" : $"Capability {PlanStructure.OpenSpecCapabilityName(name)}",
        SuggestedPlanPresetKind.TestPack => $"Testpakke {name}",
        SuggestedPlanPresetKind.Guide => $"Systemguide «{name}»",
        _ => "Sider i brukergrensesnittet",
    };

    public static string Criterion(SuggestedPlanPresetKind kind, string name, string id) => kind switch
    {
        SuggestedPlanPresetKind.Module => name == ModuleStructure.ProjectWide ? "specs/ på rotnivå (gjelder hele prosjektet)" : $"{name}/specs/",
        SuggestedPlanPresetKind.Capability => $"Scenarioene og kravene i OpenSpec-spesifikasjonen {name} (gjeldende grunnlag; endringsforslag og arkiv er ikke med).",
        SuggestedPlanPresetKind.TestPack => $"Reisene og scenarioene i testpakken ({id[5..]}): tekniske kjeder på tvers av moduler.",
        SuggestedPlanPresetKind.Guide => $"Scenarioene og stegsjekkene i System Understanding-guiden «{name}»: forretningsflyten slik guiden beskriver den.",
        _ => "Sider med egen rute funnet i UI-kilden (Razor/HTML). Én side er ikke en ende-til-ende-flyt.",
    };

    /// <summary>
    /// The suggestion: every scenario the chosen presets reach (once, in the population's order), included or excluded with the first reason that
    /// applies. <paramref name="decisions"/> are the project's explicit Manuell/Teknisk/Begge choices by source identity (they decide the method).
    /// </summary>
    /// <param name="planned">2026-12-01: source identity → the active plan(s) it is already in (for <see cref="SuggestedPlanOptions.SkipPlanned"/>).</param>
    public static (List<SuggestedPlanItem> Included, List<SuggestedPlanItem> Excluded) Evaluate(IEnumerable<DiscoveredScenario> population, IReadOnlyCollection<string> presetIds,
        SuggestedPlanOptions options, IReadOnlyDictionary<string, ScenarioTestKind> decisions, int limit, IReadOnlyDictionary<string, string>? planned = null)
    {
        var chosen = presetIds.ToHashSet(StringComparer.Ordinal);
        // PD-1 (2026-12-01, read-only projection): with «Bare ende-til-ende-flyter», an application-level flow is reached by a chosen module when one of
        // its participating systems IS that module (same name, case and separators ignored). It stays application-level and is counted once.
        var chosenModules = chosen.Where(id => id.StartsWith("module:", StringComparison.Ordinal)).ToDictionary(id => id, id => ModuleName(id["module:".Length..]), StringComparer.Ordinal);
        // E2E-only without a chosen source reads the whole project (every scenario is «reached»).
        var wholeProject = chosen.Count == 0 && options.OnlyE2E;
        var included = new List<SuggestedPlanItem>();
        var excluded = new List<SuggestedPlanItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in population)
        {
            var presets = PresetsOf(c).Select(p => p.Id).Where(chosen.Contains).ToList();
            var participating = false;
            if (presets.Count == 0 && options.OnlyE2E && chosenModules.Count > 0 && PlanStructure.IsApplicationFlow(c) && c.ParticipatingSystems is { Count: > 0 } systems)
            {
                var names = systems.Select(ModuleName).ToHashSet(StringComparer.Ordinal);
                presets = [.. chosenModules.Where(m => names.Contains(m.Value)).Select(m => m.Key)];
                participating = presets.Count > 0;
            }
            // 2026-12-02: one scenario once — by its source identity, as the figures count it (TechnicalTestingDashboard.Classify) and as a plan holds
            // it (never twice); a candidate without an identity by its id.
            if (presets.Count == 0 && !wholeProject || !seen.Add(c.SourceIdentity is { Length: > 0 } once ? "id:" + once : "c:" + c.CandidateId)) continue;
            var work = TestWorkClassifier.Classify(c, c.SourceIdentity is { Length: > 0 } id && decisions.TryGetValue(id, out var kind) ? kind : null);
            var flags = new List<SuggestedPlanFlag>();
            if (work.E2E.Status == E2EStatus.Confirmed) flags.Add(SuggestedPlanFlag.SourceConfirmedE2E);
            if (work.E2E.Status == E2EStatus.Candidate) flags.Add(SuggestedPlanFlag.E2ECandidate);
            var requirementOnly = c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal);
            if (requirementOnly) flags.Add(SuggestedPlanFlag.RequirementOnly);
            if (c.NeedsClarification) flags.Add(SuggestedPlanFlag.WithoutExpectedResult);
            if (c.Steps.Count == 0) flags.Add(SuggestedPlanFlag.NoSteps);
            // No permitted way to observe the result yet (or evidence not examined): those steps stay Ikke vurdert when the test is run.
            if (c.Gaps.Any(g => g.Kind is EvidenceGapKind.VerificationMechanismMissing or EvidenceGapKind.EvidenceNotEvaluated)) flags.Add(SuggestedPlanFlag.NotAssessedDownstream);
            if (c.Gaps.Any(g => g.Kind == EvidenceGapKind.TestPrerequisiteMissing)) flags.Add(SuggestedPlanFlag.PrerequisiteMissing);
            if (c.Relations.Count > 0) flags.Add(SuggestedPlanFlag.PossibleOverlap);
            if (participating) flags.Add(SuggestedPlanFlag.ParticipatingModule);
            var technical = work.E2E.Execution == TestExecutionStyle.Technical;
            if (technical) flags.Add(SuggestedPlanFlag.TechnicalMethod);
            // 2026-12-02: an explicit E2E method choice uses the figures' own rules (ManualDefault / TechnicalDefault), never a second definition.
            SuggestedPlanExclusion? methodOut = options.E2EMethod switch
            {
                SuggestedE2EMethod.Manual when !work.ManualDefault => SuggestedPlanExclusion.TechnicalMethod,
                SuggestedE2EMethod.Technical when !work.TechnicalDefault => SuggestedPlanExclusion.ManualMethod,
                null when technical && !options.IncludeTechnical => SuggestedPlanExclusion.TechnicalMethod,
                _ => null,
            };
            // 2026-12-02: being in another active plan is shown, and only leaves the scenario out when the tester asks for that (SkipPlanned).
            var plannedIn = planned is not null && c.SourceIdentity is { Length: > 0 } sid && planned.TryGetValue(sid, out var inPlan) ? inPlan : null;
            if (plannedIn is not null && !options.SkipPlanned) flags.Add(SuggestedPlanFlag.InOtherActivePlan);
            SuggestedPlanExclusion? reason =
                options.OnlyE2E && work.E2E.Status is not (E2EStatus.Confirmed or E2EStatus.Candidate) ? SuggestedPlanExclusion.NotE2E
                // 2026-12-02: the method before «already planned» — a flow the chosen method never takes is not counted as left out for being planned.
                : options.E2EMethod is not null && methodOut is { } byMethod ? byMethod
                : options.MaxPriority is { } max && (PriorityOf(c) is not { } prio || prio > max) ? SuggestedPlanExclusion.PriorityOutside
                : plannedIn is not null && options.SkipPlanned ? SuggestedPlanExclusion.AlreadyPlanned
                : requirementOnly && !options.IncludeRequirementsWithoutScenario ? SuggestedPlanExclusion.RequirementWithoutScenario
                : c.NeedsClarification && !options.IncludeWithoutExpectedResult ? SuggestedPlanExclusion.WithoutExpectedResult
                : work.E2E.Status == E2EStatus.Candidate && !options.IncludeE2ECandidates ? SuggestedPlanExclusion.E2ECandidate
                : methodOut is { } m ? m
                : included.Count >= limit ? SuggestedPlanExclusion.OverLimit
                : null;
            var item = new SuggestedPlanItem(c.CandidateId, c.Title, PlanStructure.ModuleOf(c) ?? (string.IsNullOrWhiteSpace(c.Area) ? c.SourceCategory : c.Area!),
                c.SourceCategory, presets, flags, reason, plannedIn);
            (reason is null ? included : excluded).Add(item);
        }
        return (included, excluded);
    }

    /// <summary>The scenario's stated priority (1 for «P1», …) from its user story; null when none is stated.</summary>
    /// <summary>A module or system name for the PD-1 comparison: the last folder of a module path, lower-case, letters and digits only.</summary>
    public static string ModuleName(string name) =>
        new string([.. name.Replace('\\', '/').TrimEnd('/').Split('/')[^1].ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    public static int? PriorityOf(DiscoveredScenario c) =>
        c.Story?.Priority is { } p && System.Text.RegularExpressions.Regex.Match(p, @"P\s*(\d)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m
            ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;

    public static string ExclusionLabel(SuggestedPlanExclusion reason) => reason switch
    {
        SuggestedPlanExclusion.RequirementWithoutScenario => "Krav uten akseptansescenario (ingen steg å teste ennå)",
        SuggestedPlanExclusion.WithoutExpectedResult => "Mangler forventet resultat i kilden",
        SuggestedPlanExclusion.E2ECandidate => "E2E-kandidat (ikke kildebekreftet)",
        SuggestedPlanExclusion.TechnicalMethod => "Testmetode Teknisk (verifiseres i Teknisk testing)",
        SuggestedPlanExclusion.ManualMethod => "Testmetode Manuell (ikke med i en teknisk E2E-testplan)",
        SuggestedPlanExclusion.NotE2E => "Ikke en ende-til-ende-flyt",
        SuggestedPlanExclusion.PriorityOutside => "Utenfor valgt prioritet (eller prioritet ikke oppgitt)",
        SuggestedPlanExclusion.AlreadyPlanned => "Allerede i en aktiv testplan",
        _ => "Over grensen for antall testtilfeller i én testplan",
    };

    public static string FlagLabel(SuggestedPlanFlag flag) => flag switch
    {
        SuggestedPlanFlag.SourceConfirmedE2E => "Kildebekreftet E2E",
        SuggestedPlanFlag.E2ECandidate => "E2E-kandidat",
        SuggestedPlanFlag.NoSteps => "Ingen steg i kilden",
        SuggestedPlanFlag.NotAssessedDownstream => "Resultat som ikke kan observeres ennå (forblir Ikke vurdert)",
        SuggestedPlanFlag.PossibleOverlap => "Mulig overlapp",
        SuggestedPlanFlag.InOtherActivePlan => "Også i en annen aktiv testplan",
        SuggestedPlanFlag.ParticipatingModule => "Ende-til-ende-flyt som går gjennom valgt modul (applikasjonsnivå)",
        SuggestedPlanFlag.TechnicalMethod => "Teknisk metode",
        SuggestedPlanFlag.WithoutExpectedResult => "Uten forventet resultat",
        SuggestedPlanFlag.PrerequisiteMissing => "Mangler testforutsetning (testdata, tilgang eller miljø)",
        _ => "Krav uten scenario",
    };

    /// <summary>«Forslag – Testpakke Skolenærvær 1.0 + Modul SkoleService»: the chosen presets' labels (at most three named).</summary>
    public static string ProposedName(IReadOnlyList<SuggestedPlanPreset> catalog, IReadOnlyCollection<string> chosen)
    {
        var labels = catalog.Where(p => chosen.Contains(p.Id)).Select(p => p.Label).ToList();
        return labels.Count == 0 ? "Foreslått testplan"
            : "Forslag – " + string.Join(" + ", labels.Take(3)) + (labels.Count > 3 ? $" + {labels.Count - 3} til" : "");
    }

    /// <summary>2026-12-01: the name with the narrowing said («Forslag – Ende-til-ende · P1 – Modul SkoleService»).</summary>
    public static string ProposedName(IReadOnlyList<SuggestedPlanPreset> catalog, IReadOnlyCollection<string> chosen, SuggestedPlanOptions options)
    {
        var focus = string.Join(" · ", new[] { options.OnlyE2E ? options.E2EMethod switch
            {
                SuggestedE2EMethod.Manual => "Manuell ende-til-ende", SuggestedE2EMethod.Technical => "Teknisk ende-til-ende", SuggestedE2EMethod.Both => "Ende-til-ende (manuell og teknisk)", _ => "Ende-til-ende",
            } : null, options.MaxPriority is { } m ? (m == 1 ? "P1" : $"P1–P{m}") : null }.OfType<string>());
        if (focus.Length == 0) return ProposedName(catalog, chosen);
        var labels = catalog.Where(p => chosen.Contains(p.Id)).Select(p => p.Label).ToList();
        return labels.Count == 0 ? $"Forslag – {focus} – hele prosjektet"
            : $"Forslag – {focus} – " + string.Join(" + ", labels.Take(3)) + (labels.Count > 3 ? $" + {labels.Count - 3} til" : "");
    }
}
