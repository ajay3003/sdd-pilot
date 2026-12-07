using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Scenario classification (2026-12-04): the project's settings (saved, or seeded for its application like the protected plans), the rules' outcome
/// as default Manuell/Teknisk/Begge choices for every server consumer (Testoversikt, «Foreslå testplan», «Lag E2E-testplan», Technical Testing —
/// they all read <see cref="MethodDecisionsAsync"/>), and the settings page's preview. Rules off = no rule choice is added: the earlier behaviour.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    /// <summary>The project's classification settings; null in a host without the setting (nothing changes then).</summary>
    public async Task<ScenarioClassificationSettings?> ClassificationSettingsAsync(string projectKey, CancellationToken ct)
    {
        if (classification is null) return null;
        var key = TestScenarioDiscoveryService.Key(projectKey);
        return classification.Effective(key, await ClassificationSeedAsync(key, ct));
    }

    /// <summary>The seed of the project's application (recognised like the protected plans), or null.</summary>
    internal async Task<ClassificationSeedDefinition?> ClassificationSeedAsync(string key, CancellationToken ct)
    {
        if (ClassificationSeeds.All.Count == 0) return null;
        try
        {
            var facts = await ImportFactsAsync(key, ct);
            var application = facts.Application ?? await db.ScenarioDiscoveryResults.AsNoTracking().Where(r => r.ProjectKey == key && r.ApplicationKey != null)
                .OrderByDescending(r => r.DiscoveredAt).Select(r => r.ApplicationKey).FirstOrDefaultAsync(ct);
            // Components (2026-12-04): a project may hold several imports (M2LB + Tiltak 2 + Terraform); their scenarios' own documents and source
            // files are read too, so every component's seed is found by its folders, and each import's recorded application key counts.
            var applications = await db.ScenarioDiscoveryResults.AsNoTracking().Where(r => r.ProjectKey == key && r.ApplicationKey != null).Select(r => r.ApplicationKey).Distinct().ToListAsync(ct);
            var population = discoveries?.ProjectPopulation(key, null);
            var paths = facts.Paths.Concat(population?.Candidates.Select(c => ScenarioClassification.SpecificationPathOf(c) ?? ScenarioClassification.SourcePathOf(c)).OfType<string>() ?? []);
            return ClassificationSeeds.For([application, .. applications], paths);
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    public async Task<ScenarioClassificationSettings> SaveClassificationAsync(SaveScenarioClassificationRequest request, string actor, CancellationToken ct)
    {
        if (classification is null) throw new TestPlanException(501, "classification-unavailable", "Klassifiseringsregler er ikke tilgjengelige her.");
        var key = TestScenarioDiscoveryService.Key(request.ProjectKey);
        try { return classification.Save(key, request.Settings ?? new(), request.ResetToSeed, await ClassificationSeedAsync(key, ct), actor, Now); }
        catch (ArgumentException e) { throw new TestPlanException(400, "classification-invalid", e.Message); }
        catch (IOException) { throw new TestPlanException(500, "classification-not-saved", "Innstillingene kunne ikke lagres."); }
    }

    /// <summary>2026-12-07: the people's Manuell/Teknisk/Begge choices of the whole project per source identity — exactly the choices Testoversikt and
    /// Teknisk testoversikt apply (every specification's, and those carried from earlier imports), without the rules' defaults (Finn og forstå
    /// classifies with the rules itself). Finn og forstå applies them to every scenario its open specification does not decide. Read-only.</summary>
    public async Task<Dictionary<string, ScenarioTestKind>> ProjectKindDecisionsAsync(string projectKey, CancellationToken ct) =>
        new(TestScenarioDiscoveryEngine.DecisionsByIdentity(await MethodDecisionsAsync(TestScenarioDiscoveryService.Key(projectKey), ct, withRules: false)), StringComparer.Ordinal);

    /// <summary>The rules' default choices for the project's current population, as decisions (actor <see cref="ScenarioClassification.RuleActor"/>,
    /// the earliest time so a person's choice is always newer) — only for scenarios no person decided.</summary>
    private async Task<List<OverviewMethodDecision>> RuleDecisionsAsync(string key, IReadOnlyCollection<OverviewMethodDecision> explicitDecisions, CancellationToken ct)
    {
        if (await ClassificationSettingsAsync(key, ct) is not { Enabled: true } settings) return [];
        if (discoveries?.ProjectPopulation(key, null) is not { } population) return [];
        var decided = explicitDecisions.Where(d => d.SourceIdentity is { Length: > 0 }).Select(d => d.SourceIdentity!).ToHashSet(StringComparer.Ordinal);
        var byId = population.Candidates.Where(c => c.SourceIdentity is { Length: > 0 }).GroupBy(c => c.SourceIdentity, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return [.. ScenarioClassification.RuleDecisions(population.Candidates, settings).Where(kv => !decided.Contains(kv.Key))
            .Select(kv => new OverviewMethodDecision(kv.Value.SpecificationPath ?? "", byId[kv.Key].CandidateId, kv.Key, kv.Value.Kind, ScenarioClassification.RuleActor, DateTimeOffset.MinValue))];
    }

    /// <summary>
    /// The settings page's preview: what the given (unsaved) settings do to the project's current scenarios, against what is saved now — the
    /// Manuell/Teknisk/Begge totals and one row per specification document (with the rule that applies, or none). A person's own choices count
    /// on both sides. Read-only.
    /// </summary>
    public async Task<ScenarioClassificationPreview> ClassificationPreviewAsync(ScenarioClassificationPreviewRequest request, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(request.ProjectKey);
        if (discoveryStore is not null) await discoveryStore.RestoreAsync(key, null, ct);
        if (discoveries?.ProjectPopulation(key, null) is not { } population)
            return new ScenarioClassificationPreview { Available = false, Reason = "Scenarioene for prosjektet er ikke lest ennå. Åpne Finn og forstå først." };
        var saved = await ClassificationSettingsAsync(key, ct) ?? ScenarioClassificationSettings.Off(key);
        var draft = request.Settings ?? saved;
        var explicitDecisions = TestScenarioDiscoveryEngine.DecisionsByIdentity(await MethodDecisionsAsync(key, ct, withRules: false));
        ScenarioTestKind KindOf(DiscoveredScenario c, ScenarioClassificationSettings s) =>
            c.SourceIdentity is { Length: > 0 } id && explicitDecisions.TryGetValue(id, out var k) ? k : ScenarioClassification.Classify(c, s).Kind;
        var candidates = population.Candidates.Where(c => !BirkNext.Web.Services.ScenarioBrowserPresentation.IsScreenSuggestion(c)).ToList();
        var now = candidates.Select(c => KindOf(c, saved)).ToList();
        var next = candidates.Select(c => KindOf(c, draft)).ToList();
        var (hasDocuments, units) = ClassificationUnits(candidates);
        var documents = units
            .Select(g =>
            {
                var rule = draft.Enabled ? ScenarioClassification.RuleFor(g.Key, null, draft, sourcesOnly: !hasDocuments) : null;
                var storyRules = draft.Enabled ? draft.Rules.Count(r => r.Enabled && r.Story is { Length: > 0 } && ScenarioClassification.Matches(r.Pattern, g.Key)) : 0;
                var kinds = g.Select(c => KindOf(c, draft)).ToList();
                return new ScenarioClassificationDocument(g.Key, ScenarioClassification.ModuleOfPath(g.Key), g.Count(), kinds.Count(k => k == ScenarioTestKind.Manual), kinds.Count(k => k == ScenarioTestKind.Technical),
                    kinds.Count(k => k == ScenarioTestKind.Both), rule?.Id, rule is null ? null : ScenarioClassification.RuleReason(rule), storyRules);
            })
            .OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var modules = documents.Select(d => d.Module).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return new ScenarioClassificationPreview
        {
            Available = true, HasDocuments = hasDocuments, DiscoveryId = population.DiscoveryId, Total = candidates.Count,
            Manual = next.Count(k => k == ScenarioTestKind.Manual), Technical = next.Count(k => k == ScenarioTestKind.Technical), Both = next.Count(k => k == ScenarioTestKind.Both),
            SavedManual = now.Count(k => k == ScenarioTestKind.Manual), SavedTechnical = now.Count(k => k == ScenarioTestKind.Technical), SavedBoth = now.Count(k => k == ScenarioTestKind.Both),
            PersonDecisions = explicitDecisions.Count, Documents = documents,
            RuleMatches = draft.Rules.ToDictionary(r => r.Id, r => documents.Count(d => ScenarioClassification.Matches(r.Pattern, d.Path)), StringComparer.Ordinal),
            Modules = modules,
            MissingModules = [.. draft.Modules.Where(m => !modules.Contains(m, StringComparer.OrdinalIgnoreCase))],
        };
    }

    /// <summary>
    /// Testoversikt's «Klassifiseringsregler» tile: rules on or off, how many scenarios the rules count as technical, modules new since the rules were
    /// saved (covered by a rule or not), modules that are gone, and rules that match no document. Modules are those holding specification documents
    /// or documented tests (the documents rules apply to). Read-only.
    /// </summary>
    public async Task<ScenarioClassificationStatus> ClassificationStatusAsync(string projectKey, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        if (await ClassificationSettingsAsync(key, ct) is not { } settings) return new ScenarioClassificationStatus { Available = false, Reason = "Klassifiseringsregler er ikke tilgjengelige her." };
        if (discoveryStore is not null) await discoveryStore.RestoreAsync(key, null, ct);
        if (discoveries?.ProjectPopulation(key, null) is not { } population)
            return new ScenarioClassificationStatus { Available = false, Enabled = settings.Enabled, Seed = settings.Seed, Rules = settings.Rules.Count, Reason = "Scenarioene er ikke lest ennå." };
        var (hasDocuments, units) = ClassificationUnits(population.Candidates.Where(c => !BirkNext.Web.Services.ScenarioBrowserPresentation.IsScreenSuggestion(c)).ToList());
        var documents = units.Select(g => (Path: g.Key, Module: ScenarioClassification.ModuleOfPath(g.Key), Count: g.Count())).ToList();
        var modules = documents.GroupBy(d => d.Module, StringComparer.OrdinalIgnoreCase).ToList();
        var known = settings.KnownModules.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var enabledRules = settings.Rules.Where(r => r.Enabled && (hasDocuments || r.AllSources)).ToList();
        bool Covered(string path) => enabledRules.Any(r => ScenarioClassification.Matches(r.Pattern, path));
        var people = await MethodDecisionsAsync(key, ct, withRules: false);
        // 2026-12-07 (Testoversikt showed «Modul finnes ikke lenger» for PersonService, SkoleService … which are in the module table): a module is gone
        // only when none of the project's files are in it any more — a module whose specifications have no scenarios (or only source) still exists.
        var (present, specificationPaths) = await PresentModulesAsync(key, population.Candidates, ct);
        return new ScenarioClassificationStatus
        {
            Available = true, Enabled = settings.Enabled, Seed = settings.Seed, Rules = enabledRules.Count,
            TechnicalByRules = settings.Enabled ? (await RuleDecisionsAsync(key, people, ct)).Count(d => d.Kind == ScenarioTestKind.Technical) : 0,
            NewModules = known.Count == 0 ? [] : [.. modules.Where(m => !known.Contains(m.Key))
                .Select(m => new ClassificationModuleState(m.Key, m.Count(), m.Sum(d => d.Count), m.Any(d => Covered(d.Path)))).OrderBy(m => m.Module, StringComparer.OrdinalIgnoreCase)],
            DeletedModules = [.. known.Where(k => !modules.Any(m => string.Equals(m.Key, k, StringComparison.OrdinalIgnoreCase)) && !present.Contains(k)).Order(StringComparer.OrdinalIgnoreCase)],
            // 2026-12-07 (user, Testoversikt «28 regler treffer ingen spesifikasjon» with Frontend chosen): a rule is checked against every
            // specification document of the project, not only those whose scenarios have been read (a chosen module or specification read only those).
            RulesWithoutMatch = [.. enabledRules.Where(r => !documents.Any(d => ScenarioClassification.Matches(r.Pattern, d.Path))
                && !specificationPaths.Any(path => ScenarioClassification.Matches(r.Pattern, path))).Select(ScenarioClassification.RuleReason)],
        };
    }

    /// <summary>The modules the project still has files in: its specification documents' modules and the first folder of every path its scenarios
    /// were read from (sources, contracts, tests).</summary>
    private async Task<(HashSet<string> Modules, List<string> SpecificationPaths)> PresentModulesAsync(string key, IReadOnlyList<DiscoveredScenario> candidates, CancellationToken ct)
    {
        var paths = new List<string>(candidates.SelectMany(DiscoveryModuleScope.PathsOf));
        var specifications = new List<string>();
        if (specificationCatalogs is not null)
            try { if (await ProjectSpecificationsAsync(key, ct) is { } stored) specifications.AddRange(stored.Evidence.Select(e => e.Path)); }
            catch (Exception e) when (e is not OperationCanceledException) { }
        return (PresentModules(paths.Concat(specifications)), specifications);
    }

    internal static HashSet<string> PresentModules(IEnumerable<string> paths)
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            present.Add(ScenarioClassification.ModuleOfPath(path));
            if (ModuleStructure.Segments(path.Split('#')[0]) is { Length: >= 2 } parts) present.Add(parts[0]);
        }
        return present;
    }

    /// <summary>
    /// What the rules are set per: the specification documents (and documented tests) of an SDD project; for a project without any (non-SDD, e.g. only
    /// source code), the source folders its suggestions were read from (the first two folders of each source file), so rules there are folder rules.
    /// </summary>
    internal static (bool HasDocuments, List<IGrouping<string, DiscoveredScenario>> Units) ClassificationUnits(IReadOnlyList<DiscoveredScenario> candidates)
    {
        var documents = candidates.Where(ScenarioClassification.RuleApplies)
            .GroupBy(c => ScenarioClassification.SpecificationPathOf(c) ?? "", StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
        if (documents.Count > 0) return (true, documents);
        static string Folder(string path)
        {
            var parts = ModuleStructure.Segments(path);
            return parts.Length <= 1 ? path : string.Join('/', parts[..Math.Min(2, parts.Length - 1)]);
        }
        return (false, [.. candidates.Where(c => ScenarioClassification.SourcePathOf(c) is not null)
            .GroupBy(c => Folder(ScenarioClassification.SourcePathOf(c)!), StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)]);
    }
}