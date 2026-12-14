using Microsoft.EntityFrameworkCore;
using BirkNext.TestPlanning;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Testoversikt (2026-11-25): the project's saved test work and its specifications' scenarios, read-only. Scenarios come from the specification
/// evidence stored at import (every specification of the project, not only the one selected in Finn og forstå) through the same mapping discovery
/// uses (<see cref="D.FromSpecification"/>), so their identities are the ones saved cases carry. Each case is attributed by its own source; the
/// page aggregates per project, module or specification. No discovery is run, nothing is written, no revision is created.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    public const string NoModule = "Uten modultilknytning";

    /// <summary>Reviewers' scenario-type decisions per specification (normalized path → scenario source identity → newest decision); read-only,
    /// one query. Each decision belongs to ONE acceptance scenario — nothing here is a story-level type.</summary>
    internal async Task<Dictionary<string, Dictionary<string, ScenarioTypeDecision>>> TypeDecisionsAsync(string key, CancellationToken ct) =>
        (await GroupingDecisionsAsync(key, ct)).Types;

    /// <summary>Both kinds of per-scenario decisions of every grouping document of the project, from one query (read-only).</summary>
    internal async Task<(Dictionary<string, Dictionary<string, ScenarioTypeDecision>> Types, Dictionary<string, List<ScenarioPreparationDecision>> Preparation)> GroupingDecisionsAsync(string key, CancellationToken ct)
    {
        var preparation = new Dictionary<string, List<ScenarioPreparationDecision>>(StringComparer.OrdinalIgnoreCase);
        var typeDecisions = new Dictionary<string, Dictionary<string, ScenarioTypeDecision>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in await db.StoryGroupings.AsNoTracking().Where(r => r.ProjectKey == key).ToListAsync(ct))
        {
            try
            {
                if (System.Text.Json.JsonSerializer.Deserialize<StoryGroupingDocument>(row.ContentJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) is { } doc)
                {
                    typeDecisions[StoryGroupingService.NormalizePath(row.SpecificationPath)] = StoryGroupingEngine.ScenarioTypeDecisions(doc);
                    preparation[StoryGroupingService.NormalizePath(row.SpecificationPath)] = doc.Preparation ?? [];
                }
            }
            catch (System.Text.Json.JsonException) { }
        }
        return (typeDecisions, preparation);
    }

    /// <summary>The scenario's readiness from its own facts and the testers' decisions in its document (cases are evidence only, so this is the
    /// same status every tab shows).</summary>
    private static PreparationStatus Readiness(DiscoveredScenario c, Dictionary<string, List<ScenarioPreparationDecision>> preparation) =>
        ScenarioPreparationEngine.Evaluate(ScenarioPreparationEngine.FactsOf(c, []),
            ScenarioPreparationEngine.DocumentKey(c) is { } doc ? preparation.GetValueOrDefault(StoryGroupingService.NormalizePath(doc)) : null,
            c.SourceIdentity, c.Fingerprint).Status;

    /// <summary>The newest reviewer decision for this acceptance scenario, if any.</summary>
    internal static ScenarioTypeDecision? DecisionFor(Dictionary<string, Dictionary<string, ScenarioTypeDecision>> all, DiscoveredScenario c) =>
        c.Story?.SpecificationPath is { Length: > 0 } spec && c.SourceIdentity.Length > 0 && all.TryGetValue(StoryGroupingService.NormalizePath(spec), out var bySpec)
            ? bySpec.GetValueOrDefault(c.SourceIdentity) : null;

    /// <summary>Standalone documented tests (2026-11-26) of the project's latest discovery, one entry per test document (its module from the path).
    /// Read-only; nothing is discovered here. Each test is one unique scenario with its own type and its DECLARED level.</summary>
    private async Task<List<OverviewSpecification>> DocumentedTestSpecificationsAsync(string key, Dictionary<string, Dictionary<string, ScenarioTypeDecision>> typeDecisions,
        Dictionary<string, List<ScenarioPreparationDecision>> preparation, CancellationToken ct)
    {
        if (discoveries is null) return [];
        if (discoveryStore is not null)
            try { await discoveryStore.RestoreAsync(key, null, ct); } catch (Exception e) when (e is not OperationCanceledException) { }
        // DEF-DASH-02 (2026-11-30): the project's COMPLETE discovery, never the newest one — a Finn og forstå view of one selected document made
        // the project-wide «Scenarioer» figure lose every other document's tests (and opening the page at all changed it).
        if (discoveries.ProjectPopulation(key) is not { } latest) return [];
        return [.. latest.Candidates.Where(c => c.CapabilityId == D.TestSpecification && c.SourceIdentity.Length > 0)
            .DistinctBy(c => c.SourceIdentity, StringComparer.Ordinal)
            .GroupBy(c => c.CanonicalKey["testspec:".Length..].Split('#')[0], StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new OverviewSpecification(g.Key, "", System.IO.Path.GetFileNameWithoutExtension(g.Key), [.. g.Select(c =>
            {
                var type = ScenarioTypeClassifier.Classify(c, DecisionFor(typeDecisions, c));
                var level = TestLevelClassifier.Of(c.Type);
                return new OverviewScenario(c.SourceIdentity, null, null, null, null, null, c.Title, type.Type, [.. type.Qualities])
                    { Level = level.Level, LevelDeclared = level.Candidate, Standalone = true, Preparation = Readiness(c, preparation) };
            })]))];
    }

    /// <summary>
    /// 2026-12-07 (component as module): the project's specifications as its complete discovery read them — with components (another source line in
    /// the discovery's basis), every member's catalog, each component's under its component folder (the same reader as discovery, so the rows have
    /// the scenarios' paths and identities); otherwise the project's newest catalog, as before.
    /// </summary>
    private async Task<(BirkNext.Specifications.SpecificationCatalogView Catalog, List<BirkNext.Api.Services.Specifications.StoredSpecificationEvidence> Evidence)?> ProjectSpecificationsAsync(
        string key, CancellationToken ct)
    {
        if (discoveryStore is not null)
            try { await discoveryStore.RestoreAsync(key, null, ct); } catch (Exception e) when (e is not OperationCanceledException) { }
        var basis = discoveries?.ProjectPopulation(key)?.Basis;
        var components = ScenarioSourceBasisResolver.Components(basis);
        if (basis is not null && components.Values.Any(c => c is not null))
        {
            var sources = basis.Members.Where(m => m.SnapshotId is not null).OrderBy(m => m.RepositoryKey == basis.ApplicationKey ? 0 : 1)
                .Select(m => new BirkNext.Api.Services.Specifications.SpecificationCatalogService.ProjectSpecificationSource(m.SnapshotId, m.ImportId, components[m.SnapshotId!.Value]))
                .ToList();
            if (await specificationCatalogs!.ProjectEvidenceAsync(sources, ct) is { } all) return all;
        }
        return await specificationCatalogs!.EvidenceAsync(null, key, ct);
    }

    public async Task<ManualTestingOverview> OverviewAsync(string projectKey, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        var workspace = await ProjectWorkspaceAsync(key, null, false, ct);

        // Scenarios per specification, from the stored evidence of the project's newest specification catalog.
        var specifications = new List<OverviewSpecification>();
        var stored = specificationCatalogs is null ? null : await ProjectSpecificationsAsync(key, ct);
        // Reviewers' scenario-type decisions of every specification of the project (one query; 2026-11-26).
        var (typeDecisions, preparationDecisions) = await GroupingDecisionsAsync(key, ct);
        foreach (var spec in stored?.Evidence ?? [])
        {
            var decisions = typeDecisions.GetValueOrDefault(StoryGroupingService.NormalizePath(spec.Path));
            var requirementTexts = spec.Evidence.Requirements.GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Text, StringComparer.OrdinalIgnoreCase);
            // Twins (same Given/When, different Then) are separated by the same rule as discovery before de-duplication (Data Quality finding
            // 2026-11-27: one scenario of each twin pair was missing here, and a case for a twin carries the separated identity).
            // Testoversikt complete fix (2026-12-02): the module key of a requirement's identity («requirement:{key}|{id}») is the one the project's
            // discovery uses (ScenarioSourceBasisResolver, no selection): the document path when the catalog holds several documents, none for one.
            // Before, the stored evidence's module name was used, so every «krav uten scenario» here had another identity than in Finn og forstå —
            // a drill-down from Testoversikt found none of them (M2LB SkoleService: 0 of 66). Acceptance scenario identities do not use the key.
            var asDiscovered = spec.Evidence with { ArtifactScope = (stored?.Evidence.Count ?? 0) > 1 ? spec.Path : null };
            var scenarios = D.SeparateTwins(D.FromSpecification(key, asDiscovered).Candidates
                    .Where(c => c.CapabilityId == D.Specification && c.SourceIdentity.Length > 0))
                .DistinctBy(c => c.SourceIdentity, StringComparer.Ordinal)
                .Select(c =>
                {
                    var requirementOnly = c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal);
                    var type = requirementOnly ? null : ScenarioTypeClassifier.Classify(c, decisions?.GetValueOrDefault(c.SourceIdentity), requirementTexts);
                    return new OverviewScenario(c.SourceIdentity, c.Story?.Key, c.Story?.StoryId, c.Story?.Title, c.NumberInStory, NormalPriority(c.Story?.Priority), c.Title,
                        type?.Type ?? ScenarioRequirementType.Unclassified, type is null ? null : [.. type.Qualities], requirementOnly)
                        { Level = TestLevelClassifier.Of(c.Type).Level, Preparation = requirementOnly ? null : Readiness(c, preparationDecisions),
                          RequirementId = requirementOnly && c.RequirementIds.Count == 1 ? c.RequirementIds[0] : null };
                })
                .ToList();
            var folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(spec.Path.Replace('\\', '/')) ?? "");
            specifications.Add(new OverviewSpecification(spec.Path, "", folder.Length > 0 ? folder : spec.Path, scenarios));
        }
        specifications.AddRange(await DocumentedTestSpecificationsAsync(key, typeDecisions, preparationDecisions, ct));
        // Project-level audit (2026-11-27): the canonical module rule (ModuleStructure, the explorers' rule) over every document of the project.
        // Before, a simpler rule («second folder is specs») put a module's own documents (HendelseService/docs/…Testspesifikasjon.md, a module's
        // requirements documents) under «Prosjektnivå», together with the project's own specs/ and loose project documents.
        // OpenSpec (2026-12-01): the shared rule itself treats the folder holding «openspec/» as the root, so root OpenSpec capabilities are
        // «Prosjektnivå» here exactly as in Finn og forstå, the plans, Teknisk testoversikt and the explorers (one label, G1).
        var roots = new HashSet<string>(ModuleStructure.RootsOf(specifications.Select(s => (string?)s.Path)
            .Concat(discoveries?.Latest(key)?.Candidates.Select(c => c.Story?.SpecificationPath) ?? [])), StringComparer.Ordinal);
        // A document's own Spec-Kit structure is module evidence too (a case's specification the catalog does not hold).
        string ModuleFor(string path)
        {
            if (ModuleStructure.StrongRoot(path) is { } own) roots.Add(own);
            return ModuleStructure.OverviewModule(path, roots);
        }
        specifications = [.. specifications.Select(s => s with { Module = ModuleFor(s.Path) })];
        // 2026-12-08: the project's real modules (Testoversikt's rows), for a case without a specification whose «System eller komponent» names one.
        var knownModules = specifications.Select(s => s.Module).Where(m => m is not (NoModule or ModuleStructure.ProjectWide) && m.Length > 0)
            .Distinct(StringComparer.Ordinal).ToList();

        // Every case of the active plans, flagged against its own source (the same per-case resolution as Planlegg og klargjør).
        var cases = new List<OverviewCase>();
        var removed = new List<OverviewRemovedCase>();
        var plans = new List<OverviewPlan>();
        var revisions = new List<OverviewRevision>();
        // Scenario-level execution per plan (one query for every active plan; read-only).
        var draftIds = workspace.Drafts.Select(d => d.Id).ToList();
        var runRows = await db.ManualTestRuns.AsNoTracking().Where(r => draftIds.Contains(r.DraftId) && r.CaseId.StartsWith("occ:")).ToListAsync(ct);
        // 2026-12-07: each plan's current test round (round 1 when none was started); its counts and case results are that round's.
        var currentRound = (await db.ManualTestRuns.AsNoTracking().Where(r => draftIds.Contains(r.DraftId) && r.CaseId.StartsWith("round:")).Select(r => new { r.DraftId, r.CaseId }).ToListAsync(ct))
            .GroupBy(r => r.DraftId).ToDictionary(g => g.Key, g => g.Select(r => int.TryParse(r.CaseId[6..], out var n) ? n : 1).Max());
        // Technical Testing V2 (2026-11-28): the recorded events per occurrence, to give each case its own latest result (a result for the case, or
        // for the whole occurrence). Unreadable rows are skipped.
        var eventsByOccurrence = runRows
            .Select(r => { try { return (r.DraftId, Key: r.CaseId[4..], Event: System.Text.Json.JsonSerializer.Deserialize<ScenarioExecutionEvent>(r.ContentJson, BirkNext.Api.Services.TestPlanning.TestPlanSuggestionEngine.Json)); } catch (System.Text.Json.JsonException) { return (r.DraftId, Key: r.CaseId[4..], Event: (ScenarioExecutionEvent?)null); } })
            .Where(x => x.Event is not null && x.Event.RoundNumber == currentRound.GetValueOrDefault(x.DraftId, 1))
            .GroupBy(x => (x.DraftId, x.Key))
            .ToDictionary(g => g.Key, g => g.Select(x => x.Event!).OrderByDescending(x => x.At).ThenByDescending(x => x.Id).ToList());
        foreach (var summary in workspace.Drafts)
        {
            TestPlanDraft plan;
            try { plan = await DraftAsync(summary.Id, ct); }
            catch (TestPlanException) { continue; }
            var active = plan.Cases.Where(c => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded)).ToList();
            // DEF-V12-01 (2026-11-28): a newer source version of the application that no discovery has compared the plan with yet. Its cases are
            // then «Ikke sammenlignet» — never «i samsvar» with a version nobody compared them with (a change or removal already found is kept).
            var status = workspace.PlanStatus?.GetValueOrDefault(summary.Id) ?? await StatusAsync(plan, ct);
            var uncompared = status.NewerSources.Count > 0;
            var parents = plan.Cases.Where(c => c.Source.Kind != ScenarioSourceKind.Manual).ToDictionary(c => c.Source.ScenarioId, StringComparer.Ordinal);
            var occurrenceOf = Occurrences(plan).SelectMany(o => o.CaseIds.Select(id => (Case: id, o.Key))).GroupBy(x => x.Case, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
            ScenarioExecutionEvent? LatestFor(string caseId) => occurrenceOf.TryGetValue(caseId, out var occ) && eventsByOccurrence.TryGetValue((plan.Id, occ), out var list)
                ? list.FirstOrDefault(x => x.CaseId is null || string.Equals(x.CaseId, caseId, StringComparison.Ordinal)) : null;
            foreach (var c in active)
            {
                var own = c.Source.Kind == ScenarioSourceKind.Manual && c.ScenarioKey is { } parentKey && parents.TryGetValue(parentKey, out var parent) ? parent : c;
                // A scenario with no specification file of its own (2026-11-26): the specification folder its cited files lie in, never its title.
                var path = SpecificationPathOf(own) ?? SpecificationFolderEvidence.SpecificationOf(own.Generated.Evidence.Select(e => e.Reference));
                // A hand-written case with source links belongs to the specification of its first found (direct first) source scenario.
                var linkedPath = c.SourceLinks?.Where(l => l.Counts).OrderBy(l => l.Strength == "direct" ? 0 : 1).Select(l => l.SpecificationPath).FirstOrDefault();
                // 2026-12-08: one module per case — the specification's, else «System eller komponent» when it names a real module (ModuleStructure.OfCase).
                var system = TechnicalCaseTemplates.Value(c.Edits, "system");
                var (caseModule, moduleSource) = ModuleStructure.OfCase((path ?? linkedPath) is { } modulePath ? ModuleFor(modulePath) : null, system, knownModules);
                var systemModule = ModuleStructure.MatchModule(system, knownModules);
                cases.Add(new OverviewCase
                {
                    PlanId = plan.Id, PlanName = plan.PlanName, CaseId = c.Source.ScenarioId, StableId = StableId(c), Title = c.EffectiveTitle,
                    SpecificationPath = path ?? linkedPath, Module = caseModule, ModuleSource = moduleSource,
                    UnmatchedSystem = !string.IsNullOrWhiteSpace(system) && systemModule is null ? system.Trim() : null,
                    SystemOtherModule = moduleSource == CaseModuleSource.Specification && systemModule is not null && systemModule != caseModule ? systemModule : null,
                    ScenarioIdentity = own.Generated.SourceIdentity, StoryKey = own.Generated.Story?.Key, StoryId = own.Generated.Story?.StoryId,
                    // 2026-12-03: a hand-written case linked to source scenarios («Kildegrunnlag») covers each scenario that is still in the specification.
                    AlsoCovers = c.SourceLinks?.Where(l => l.Counts).Select(l => new OverviewScenarioRef(l.SpecificationPath, l.Identity!)).ToList() is { Count: > 0 } also ? also : null,
                    Priority = NormalPriority(c.Edits.Priority ?? own.Generated.Story?.Priority),
                    Review = c.Review, Ready = c.Testability.Ready,
                    MissingExpected = c.Missing.Any(m => m.StartsWith("Expected result: NEEDS", StringComparison.Ordinal)),
                    NoTestData = c.TestData.Count == 0, Hindrance = !string.IsNullOrWhiteSpace(c.Edits.BlockedBy), MissingSteps = c.EffectiveSteps.Count == 0,
                    SourceState = c.SourceLinks?.Any(l => l.NeedsReview) == true || c.DocumentLinks?.Any(l => l.NeedsReview) == true || c.DefinitionUpdate is not null ? CaseSourceState.Changed
                        : uncompared && c.Source.Kind == ScenarioSourceKind.ProjectDiscovery && c.SourceState is null or CaseSourceState.Current ? CaseSourceState.NotCompared : c.SourceState,
                    TestKind = c.Edits.TestKind,
                    Execution = LatestFor(c.Source.ScenarioId)?.Status, ExecutedAt = LatestFor(c.Source.ScenarioId)?.At, ExecutedIn = LatestFor(c.Source.ScenarioId)?.Environment,
                    ExecutedOrigin = LatestFor(c.Source.ScenarioId)?.Origin, ExecutedBasis = LatestFor(c.Source.ScenarioId)?.Basis,
                    Translation = ScenarioPlanning.StateOf(c), TranslationOrigin = c.Translation(ScenarioPlanning.Norwegian)?.Origin,
                });
            }
            // 2026-12-08: removed cases (status «Fjernet») with their scenario, so Testoversikt says «Fjernet fra testplanen» instead of «uten testtilfelle».
            foreach (var c in plan.Cases.Where(c => c.Review == TestCaseReviewState.Excluded))
            {
                var own = c.Source.Kind == ScenarioSourceKind.Manual && c.ScenarioKey is { } parentKey && parents.TryGetValue(parentKey, out var parent) ? parent : c;
                var path = SpecificationPathOf(own) ?? SpecificationFolderEvidence.SpecificationOf(own.Generated.Evidence.Select(e => e.Reference));
                removed.Add(new OverviewRemovedCase(plan.Id, plan.PlanName, c.Source.ScenarioId, c.EffectiveTitle, path, own.Generated.SourceIdentity,
                    c.ReviewHistory.LastOrDefault(e => e.State == TestCaseReviewState.Excluded)?.Rationale));
            }
            var mine = cases.Where(x => x.PlanId == plan.Id).ToList();
            plans.Add(new OverviewPlan(plan.Id, plan.PlanName, mine.Count, mine.Count(x => x.Review == TestCaseReviewState.Accepted),
                mine.Count(x => x.Review is TestCaseReviewState.Generated or TestCaseReviewState.UnderReview or TestCaseReviewState.NeedsClarification),
                mine.Count(x => x.SourceState is CaseSourceState.Changed or CaseSourceState.Removed or CaseSourceState.SourceUnavailable),
                [.. mine.Select(x => x.Module).Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCultureIgnoreCase)], plan.UpdatedAt)
            {
                SprintLabel = plan.DeliveryLabel, Permanent = plan.PermanentKey is not null, Seeded = plan.SeedKey is not null, DefinitionKey = plan.PermanentKey ?? plan.SeedKey,
                SharedBy = plan.SharedFrom?.Owner, SharedRevision = plan.SharedFrom?.Revision, Published = plan.Published is not null,
                Generated = plan.PermanentKey is null && !string.IsNullOrEmpty(plan.DiscoveryId), Kind = plan.Kind, Readiness = TestPlanReadiness.Of(plan.Cases, Occurrences(plan).Count(o => o.ScenarioOnly)),
                NewerSharedRevision = plan.SharedFrom is { } from && NewerSharedRevision(from) is { } newer && newer > from.Revision ? newer : null,
                SharedMissing = plan.SharedFrom is null || specifications.Count == 0 ? null : MissingHere(plan, specifications),
                Execution = ExecutionCounts(plan, eventsByOccurrence),
                Suites = plan.Suites.Count,
                PlannedOnly = Occurrences(plan).Count(o => o.ScenarioOnly),
            });
            foreach (var r in (await RevisionsAsync(plan.Id, ct)).Take(5))
                revisions.Add(new OverviewRevision(plan.Id, plan.PlanName, r.Revision, r.Reason, r.SavedBy, r.SavedAt));
        }

        var methodDecisions = await MethodDecisionsAsync(key, ct);
        if (await ClassificationSettingsAsync(key, ct) is { Enabled: true } ruleSettings)
            methodDecisions.AddRange(RowRuleDecisions(specifications, methodDecisions, ruleSettings));
        return new ManualTestingOverview
        {
            MethodDecisions = methodDecisions,
            ProjectKey = key, ComputedAt = Now, ScenariosAvailable = specifications.Count > 0, Specifications = specifications, Cases = WithInheritedKinds(cases, methodDecisions), RemovedCases = removed, Plans = plans,
            RecentRevisions = [.. revisions.OrderByDescending(r => r.SavedAt).Take(10)],
        };
    }

    /// <summary>
    /// 2026-12-06: a case without its own tag inherits its scenario's decision (a person's choice first — <paramref name="decisions"/> holds a
    /// person's choices and, only where no person decided, the rules' — matched by specification and stable source identity). Manuell or Teknisk
    /// only; «Manuell og teknisk» and a scenario nobody and no rule decided leave the case «Ikke angitt». The case's own tag is never changed.
    /// </summary>
    internal static List<OverviewCase> WithInheritedKinds(List<OverviewCase> cases, IReadOnlyList<OverviewMethodDecision> decisions)
    {
        static string Key(string? path, string identity) => $"{(path ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant()}|{identity}";
        var byScenario = new Dictionary<string, ScenarioTestKind>(StringComparer.Ordinal);
        foreach (var d in decisions)
            if (d.SourceIdentity is { Length: > 0 } id && !byScenario.ContainsKey(Key(d.SpecificationPath, id))) byScenario[Key(d.SpecificationPath, id)] = d.Kind;
        return [.. cases.Select(c => c.TestKind is null && c.ScenarioIdentity is { Length: > 0 } identity
            && byScenario.TryGetValue(Key(c.SpecificationPath, identity), out var kind) && kind is ScenarioTestKind.Manual or ScenarioTestKind.Technical
            ? c with { InheritedTestKind = kind } : c)];
    }

    /// <summary>
    /// 2026-12-04: the classification rules applied to Testoversikt's own rows, so its manual figures do not depend on what the project's last
    /// discovery covered (a partial discovery gave M2LB 234 rule decisions instead of 1011). A row no decision covers yet gets a «Teknisk» rule
    /// decision when the document's (or story's) rule is technical; a requirement without a scenario follows the document's rule. Rows outside the
    /// rules' modules, and rows a person (or the discovery's rules) already decided, are left alone.
    /// </summary>
    internal static List<OverviewMethodDecision> RowRuleDecisions(IReadOnlyList<OverviewSpecification> specifications, IReadOnlyCollection<OverviewMethodDecision> existing, ScenarioClassificationSettings settings)
    {
        static string Key(string? path, string identity) => $"{(path ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant()}|{identity}";
        var decided = existing.Where(d => d.SourceIdentity is { Length: > 0 }).Select(d => Key(d.SpecificationPath, d.SourceIdentity!)).ToHashSet(StringComparer.Ordinal);
        var result = new List<OverviewMethodDecision>();
        foreach (var spec in specifications)
        {
            if (settings.Modules.Count > 0 && !settings.Modules.Contains(ScenarioClassification.ModuleOfPath(spec.Path), StringComparer.OrdinalIgnoreCase)) continue;
            foreach (var sc in spec.Scenarios)
            {
                if (decided.Contains(Key(spec.Path, sc.Identity))) continue;
                // 2026-12-06: a person's tag on the user story, or on a requirement without a scenario, decides the row whatever its kind.
                if (ScenarioClassification.ParentRuleFor(spec.Path, sc.RequirementOnly ? sc.RequirementId : sc.StoryId, settings) is { } tag)
                {
                    result.Add(new OverviewMethodDecision(spec.Path, sc.Identity, sc.Identity, tag.Kind, ScenarioClassification.RuleActor, DateTimeOffset.MinValue));
                    continue;
                }
                var rule = ScenarioClassification.RuleFor(spec.Path, sc.RequirementOnly ? null : sc.StoryId, settings);
                if (rule?.Kind != ScenarioTestKind.Technical) continue;
                result.Add(new OverviewMethodDecision(spec.Path, sc.Identity, sc.Identity, ScenarioTestKind.Technical, ScenarioClassification.RuleActor, DateTimeOffset.MinValue));
            }
        }
        return result;
    }

    /// <summary>
    /// Technical Testing V2 (2026-11-28): every explicit Manuell/Teknisk/Begge choice of the project's specification documents (Finn og forstå), newest
    /// per scenario, with the scenario's source identity from the project's current discovery. A choice whose candidate is not in that discovery is
    /// returned without an identity (kept and shown, never mapped by title). Read-only.
    /// </summary>
    /// <remarks>V4 round 5 (2026-11-29): each choice's identity is its stored source identity, or — for an older choice — the identity its candidate id
    /// resolves to UNIQUELY within its own specification over the project's known discoveries (<see cref="ScenarioDecisionIdentity"/>). Before, only
    /// the project's latest discovery was asked; a discovery of another selection (other candidate ids) left every choice without an identity and the
    /// work dropped out of both populations. The newest choice per identity wins (a choice can be made under several candidate ids of one scenario);
    /// an ambiguous older choice is never applied.</remarks>
    /// <param name="withRules">2026-12-04: also the classification rules' default choices for scenarios no person decided (when the project's rules
    /// are on). Every consumer reads this list, so Testoversikt, plan generation and Technical Testing follow the rules; false = a person's choices only.</param>
    internal async Task<List<OverviewMethodDecision>> MethodDecisionsAsync(string key, CancellationToken ct, bool withRules = true)
    {
        var people = await PersonDecisionsAsync(key, ct);
        if (withRules) people.AddRange(await RuleDecisionsAsync(key, people, ct));
        return people;
    }

    private async Task<List<OverviewMethodDecision>> PersonDecisionsAsync(string key, CancellationToken ct)
    {
        if (discoveryStore is not null) { await discoveryStore.RestoreAsync(key, null, ct); await discoveryStore.RestoreScopesAsync(key, ct); }
        var known = ScenarioDecisionIdentity.Known(discoveries, key);
        var list = new List<OverviewMethodDecision>();
        var own = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); // spec path → scenarios and identities this import decided (also «back to the suggestion»)
        foreach (var row in await db.StoryGroupings.AsNoTracking().Where(r => r.ProjectKey == key).ToListAsync(ct))
        {
            StoryGroupingDocument? doc;
            try { doc = System.Text.Json.JsonSerializer.Deserialize<StoryGroupingDocument>(row.ContentJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)); }
            catch (System.Text.Json.JsonException) { continue; }
            var resolved = (doc?.TestKinds ?? []).Select(d => (Decision: d, Id: ScenarioDecisionIdentity.Resolve(d.ScenarioId, d.SourceIdentity, row.SpecificationPath, known))).ToList();
            var latest = resolved.Where(x => x.Id.State != ScenarioDecisionIdentity.State.Ambiguous)
                .GroupBy(x => x.Id.Identity ?? "#" + x.Decision.ScenarioId, StringComparer.Ordinal).Select(g => g.Last()).ToList();
            own[row.SpecificationPath] = [.. resolved.Select(x => x.Decision.ScenarioId), .. resolved.Where(x => x.Id.Identity is not null).Select(x => "@" + x.Id.Identity)];
            foreach (var (d, id) in latest.Where(x => x.Decision.Kind is not null))
                list.Add(new(row.SpecificationPath, d.ScenarioId, id.Identity, d.Kind!.Value, d.By, d.At));
        }
        // Technical Testing V3: decisions of earlier imports of the same application, carried by exact source identity (TestKindContinuityResolver),
        // unless this import decided the scenario itself. Both workspaces read this list, so a carried choice places the work in the same population.
        foreach (var path in await EarlierDecisionPathsAsync(key, ct))
            foreach (var c in await TestKindContinuityResolver.ResolveAsync(db, key, path, ct))
                if (c.State == TestKindContinuity.Carried && c.ScenarioId is { } sid
                    && !(own.TryGetValue(path, out var decided) && (decided.Contains(sid) || c.SourceIdentity is { } ci && decided.Contains("@" + ci))))
                    list.Add(new(path, sid, c.SourceIdentity, c.Kind, c.By, c.At));
        return list;
    }

    /// <summary>Specification paths with decision documents in OTHER imports of this import's application (cheap: no JSON is read).</summary>
    private async Task<List<string>> EarlierDecisionPathsAsync(string key, CancellationToken ct)
    {
        var application = await db.ScenarioDiscoveryResults.AsNoTracking().Where(r => r.ProjectKey == key && r.ApplicationKey != null)
            .OrderByDescending(r => r.DiscoveredAt).Select(r => r.ApplicationKey).FirstOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(application)) return [];
        var others = await db.ScenarioDiscoveryResults.AsNoTracking().Where(r => r.ApplicationKey == application && r.ProjectKey != key).Select(r => r.ProjectKey).Distinct().ToListAsync(ct);
        return others.Count == 0 ? [] : await db.StoryGroupings.AsNoTracking().Where(r => others.Contains(r.ProjectKey)).Select(r => r.SpecificationPath).Distinct().ToListAsync(ct);
    }

    /// <summary>2026-12-07: each scenario's status rolled up from its cases' results (ScenarioExecutionRollup), as Testgjennomføring shows it.</summary>
    private static PlanExecutionCounts ExecutionCounts(TestPlanDraft plan, IReadOnlyDictionary<(Guid, string), List<ScenarioExecutionEvent>> events)
    {
        var occurrences = Occurrences(plan);
        IReadOnlyList<ScenarioExecutionEvent> History(ScenarioOccurrence o) => events.TryGetValue((plan.Id, o.Key), out var h) ? h : [];
        var statuses = occurrences.Select(o => ScenarioExecutionRollup.Status(History(o), o.CaseIds)).ToList();
        int N(ScenarioExecutionStatus s) => statuses.Count(x => x == s);
        // 2026-12-13 (status honesty): the case counts behind the scenarios, so a plan is «Gjennomført» only when every case has a result.
        var cases = occurrences.Sum(o => o.CaseIds.Count);
        var casesRun = occurrences.Sum(o => o.CaseIds.Count(id => (ScenarioExecutionRollup.LatestForCase(History(o), id)?.Status ?? ScenarioExecutionStatus.NotRun) != ScenarioExecutionStatus.NotRun));
        return new(statuses.Count, N(ScenarioExecutionStatus.NotRun), N(ScenarioExecutionStatus.Passed), N(ScenarioExecutionStatus.Failed), N(ScenarioExecutionStatus.Blocked))
        {
            Cases = cases, CasesRun = casesRun,
        };
    }

    /// <summary>The module a specification belongs to: «SkoleService» for «SkoleService/specs/001-…/spec.md»; «Prosjektnivå» for a specification at the root.</summary>
    internal static string ModuleOf(string specificationPath)
    {
        var parts = specificationPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 && parts[1].Equals("specs", StringComparison.OrdinalIgnoreCase) ? parts[0] : "Prosjektnivå";
    }

    /// <summary>«P1», «P2», «P3» as the source states it; anything else is not a priority.</summary>
    private static string? NormalPriority(string? priority) =>
        priority?.Trim().ToUpperInvariant() is { Length: 2 } p && p[0] == 'P' && char.IsDigit(p[1]) ? p : null;
}
