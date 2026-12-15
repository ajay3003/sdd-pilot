using System.Reflection;
using System.Text.Json;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// A test plan written by people and kept in BirkNext's own repository (<c>PermanentPlans/*.json</c>, embedded). It is not generated from any source:
/// the content is the approved text. <see cref="Application"/> names the application (the logical identity an import records); the plan follows it
/// across imports and source versions like every other plan.
/// </summary>
public sealed record PermanentTestPlanDefinition
{
    public string Key { get; init; } = "";
    public string ApplicationKey { get; init; } = "";
    public string ApplicationName { get; init; } = "";
    public string PlanName { get; init; } = "";
    public string? DeliveryLabel { get; init; }
    public List<string> Description { get; init; } = [];
    public List<PermanentTestGroup> Groups { get; init; } = [];
    /// <summary>What still stops every case until the environment, test data and teams are confirmed (the case's «Hindring»).</summary>
    public string? BlockedBy { get; init; }
    public List<PermanentTestCase> Cases { get; init; } = [];
    /// <summary>
    /// Folders that together identify the application in any import of it (2026-12-03): every one must be a folder of the import's source projects
    /// or specification documents, at any depth (an archive may wrap everything in one folder). The import's own application key matching
    /// <see cref="ApplicationKey"/> is enough on its own; the markers make the plan independent of what the archive file is called.
    /// </summary>
    public List<string> SourceMarkers { get; init; } = [];
    /// <summary>
    /// 2026-12-04: true (the default) = a protected plan (never archived, deleted or removed by a reset; saving writes the shared file). False = a
    /// SEEDED plan: created once per application the same way, then an ordinary plan a tester may change, archive, delete or share. It is not created
    /// again while it exists in any lifecycle (a reset that removes it lets it be seeded again, like a fresh installation).
    /// </summary>
    public bool Protected { get; init; } = true;
    /// <summary>2026-12-04: the tag the plan starts with (Manual, Technical or Both); null = Manual. Set once: a tester's later choice is kept.</summary>
    public ScenarioTestKind? Kind { get; init; }
    /// <summary>2026-12-09: the plan starts «Automatisert» with these tools (<see cref="TestPlanDraft.Automation"/>). Set once: a tester's later choice is kept.</summary>
    public bool Automated { get; init; }
    public List<string> Tools { get; init; } = [];
    public TestPlanAutomation? Automation => Automated && Tools.Count > 0 ? new(true, [.. Tools]) : null;

    /// <summary>Whether an import with this application key and these source paths is this definition's application.</summary>
    public bool Matches(string? application, IEnumerable<string> paths)
    {
        if (string.Equals(application, ApplicationKey, StringComparison.OrdinalIgnoreCase)) return true;
        if (SourceMarkers.Count == 0) return false;
        var folders = paths.SelectMany(p => p.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return SourceMarkers.All(folders.Contains);
    }

    /// <summary>The cases in plan order: group by group, in each group's stated order.</summary>
    public IEnumerable<(PermanentTestGroup Group, PermanentTestCase Case)> Ordered() =>
        Groups.SelectMany(g => g.Cases.Select(id => Cases.Single(c => c.Id == id)).Select(c => (g, c with { TestLevel = c.TestLevel ?? g.TestLevel, ScenarioType = c.ScenarioType ?? g.ScenarioType })));
}

public sealed record PermanentTestGroup(string Id, string Name, List<string> Cases)
{
    public ScenarioTestLevel? TestLevel { get; init; }
    public ScenarioRequirementType? ScenarioType { get; init; }
}

public sealed record PermanentTestStep(string Action, string Expected);

public sealed record PermanentTestCase
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Priority { get; init; } = "";
    public int EstimateMinutes { get; init; }
    public string Purpose { get; init; } = "";
    public List<string> Preconditions { get; init; } = [];
    public List<PermanentTestStep> Steps { get; init; } = [];
    public string TestData { get; init; } = "";
    public string Evidence { get; init; } = "";
    /// <summary>Services, teams and data the case depends on (optional).</summary>
    public string? Dependencies { get; init; }
    /// <summary>What the application's source shows for this case, when it matters to the tester (optional; never replaces the expected result).</summary>
    public string? SourceNote { get; init; }
    /// <summary>An open question that must be answered before the case can be approved: the case starts «Må avklares» with this as the reason.</summary>
    public string? Clarification { get; init; }
    /// <summary>A known deviation: the application does not (yet) behave as the expected result says. The expected result stays the wanted behaviour;
    /// the case says what differs and who fixes it, and can be prepared and run (it fails until the deviation is fixed).</summary>
    public string? KnownDeviation { get; init; }
    /// <summary>Access and environment for this case («Tilgang og miljø»), when it has its own (optional; the plan states the shared ones).</summary>
    public string? Environment { get; init; }
    /// <summary>The case's test level and scenario type (optional; a group's values apply when the case has none).</summary>
    public ScenarioTestLevel? TestLevel { get; init; }
    public ScenarioRequirementType? ScenarioType { get; init; }
    /// <summary>2026-12-03: the source acceptance scenarios and requirements the case verifies («Kildegrunnlag»; scenarios count as covered).</summary>
    public List<PermanentSourceRef> Sources { get; init; } = [];
    /// <summary>2026-12-04: other comments on the case (the tester's own notes, kept when a plan is shared; optional).</summary>
    public string? Comments { get; init; }
    /// <summary>2026-12-04: the test users the case needs, by the plan's own names («Bruker A – full tilgang …») — the case's «Roller» field (optional).</summary>
    public string? Roles { get; init; }
    /// <summary>2026-12-06: the case's tag (Manual or Technical; null = Manual, as every case before) and how it is carried out (null = Manual).</summary>
    public ScenarioTestKind? TestKind { get; init; }
    public TestExecutionMethod? ExecutionMethod { get; init; }
    /// <summary>2026-12-06: the case's test type (Performance, Security …); null = not classified.</summary>
    public TestCaseType? TestType { get; init; }
    /// <summary>2026-12-06: a performance case's workload, thresholds and their source, in the existing performance fields.</summary>
    public PerformanceCaseDetails? Performance { get; init; }
    /// <summary>2026-12-06: technical template values without the «tech.» prefix — «tools» (Verktøy), «operation» (REST/GraphQL call), «api-changes»,
    /// «api-expect» … (see TechnicalCaseTemplates, ApiCaseTesting). Seeded into the case's template values; editable like every other field.</summary>
    public Dictionary<string, string>? Technical { get; init; }
    /// <summary>2026-12-07: the case's own overall expected result («Samlet forventet resultat»), when it says more than the steps do (optional).</summary>
    public string? ExpectedResult { get; init; }

    private Dictionary<string, string> TemplateValuesWithTechnical()
    {
        var values = new Dictionary<string, string> { [StableIdKey] = Id };
        if (Evidence.Trim() is { Length: > 0 } evidence) values[TestCaseFields.EvidenceKey] = evidence;
        foreach (var (key, value) in Technical ?? [])
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value)) values[TechnicalCaseTemplates.Prefix + key.Trim()] = value.Trim();
        return values;
    }

    /// <summary>The template-value key that holds the stable case id («MT-01», «ADM-01»): how a case of the definition is recognised in the plan.</summary>
    public const string StableIdKey = "Fast test-ID";

    /// <summary>The case title as testers see it: its human id first («MT-01 …»), never an internal id.</summary>
    public string DisplayTitle => $"{Id} {Title}";

    /// <summary>The human-owned content of the case, in the existing fields (nothing is generated), as a plan receives it. 2026-12-06: a case without its own type takes its plan's — Teknisk in a plan tagged
    /// Teknisk (before, every such case became Manuell, so a technical seeded plan said «Testtilfellene tilsier Manuell»).</summary>
    public TestCaseEdits Edits(string? blockedBy, ScenarioTestKind? planKind = null) => new()
    {
        Title = DisplayTitle, Purpose = Purpose, Priority = Priority, EstimateMinutes = EstimateMinutes > 0 ? EstimateMinutes : null,
        // 2026-12-07: the dependencies are their own field («Avhengigheter»), no longer a line appended to the preconditions.
        Preconditions = string.Join("\n", Preconditions.Select(p => "• " + p)),
        // 2026-12-03: the test data in its own field; a known deviation and the source verification are comments on the case.
        TestDataDescription = TestData,
        Comments = string.Join("\n\n", new[] { KnownDeviation is { Length: > 0 } deviation ? "Kjent avvik: " + deviation : null,
            SourceNote is { Length: > 0 } note ? "Kildeverifisering: " + note : null, Comments is { Length: > 0 } own ? own : null }.OfType<string>()) is { Length: > 0 } comments ? comments : null,
        TestLevel = TestLevel, ScenarioType = ScenarioType,
        Dependencies = Dependencies, Roles = Roles,
        TemplateValues = TemplateValuesWithTechnical(),
        Steps = [.. Steps.Select(s => s.Action)], StepExpected = [.. Steps.Select(s => (string?)s.Expected)],
        // 2026-12-07: only the case's own overall expected result; the last step's is no longer copied here (the field only repeated it).
        ExpectedResult = ExpectedResult is { Length: > 0 } overall ? overall : null,
        // 2026-12-08: «Ta vare på», no longer the retired «Slik ser du resultatet» (TestCaseFields).
        EnvironmentPrerequisites = Environment,
        TestDataNeed = BirkNext.TestPlanning.TestDataNeed.Required,
        TestKind = KindIn(planKind),
        // 2026-12-09 (user screenshot: «Teknisk» with «Utfører: Manuell»): a technical case without its own method is tool-assisted, not manual.
        ExecutionMethod = ExecutionMethod ?? (KindIn(planKind) is ScenarioTestKind.Technical ? TestExecutionMethod.ToolAssisted : TestExecutionMethod.Manual),
        TestType = TestType, Performance = Performance,
        BlockedBy = blockedBy,
    };

    /// <summary>The case's own type, else Teknisk in a plan tagged Teknisk, else Manuell.</summary>
    public ScenarioTestKind KindIn(ScenarioTestKind? planKind) => TestKind ?? (planKind == ScenarioTestKind.Technical ? ScenarioTestKind.Technical : ScenarioTestKind.Manual);
}

/// <summary>The permanent plans embedded in the backend.</summary>
public static class PermanentTestPlans
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>The written form (2026-12-04, shared plan files): indented like the files in PermanentPlans, Norwegian letters as written, empty
    /// optional fields left out.</summary>
    internal static readonly JsonSerializerOptions WriteJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>The embedded definitions. Definitions built from an import (Gateway Review's smoke plan, «Meldinger røyktest») are tool-seeded:
    /// see <see cref="TestPlanSuggestionService.ToolSeededDefinitionsAsync"/>.</summary>
    public static IReadOnlyList<PermanentTestPlanDefinition> All { get; } = Load();

    private static List<PermanentTestPlanDefinition> Load()
    {
        var assembly = typeof(PermanentTestPlans).Assembly;
        var list = new List<PermanentTestPlanDefinition>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.Contains(".PermanentPlans.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var definition = JsonSerializer.Deserialize<PermanentTestPlanDefinition>(stream, Json) ?? throw new InvalidDataException($"Empty permanent test plan {name}.");
            Validate(definition, name);
            list.Add(definition);
        }
        return list;
    }

    /// <summary>A definition that would create a broken plan is refused at start-up, never half applied.</summary>
    public static void Validate(PermanentTestPlanDefinition d, string source)
    {
        var problems = new List<string>();
        if (d.Key.Length == 0 || d.ApplicationKey.Length == 0 || d.PlanName.Length == 0) problems.Add("key, applicationKey and planName are required");
        if (d.Groups.Count == 0) problems.Add("no groups");
        var listed = d.Groups.SelectMany(g => g.Cases).ToList();
        if (listed.Count != listed.Distinct(StringComparer.Ordinal).Count()) problems.Add("a case is listed in two groups");
        if (!listed.ToHashSet(StringComparer.Ordinal).SetEquals(d.Cases.Select(c => c.Id))) problems.Add("the groups do not list exactly the cases");
        if (d.Groups.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count() != d.Groups.Count) problems.Add("duplicate group id");
        foreach (var c in d.Cases)
            if (c.Title.Length == 0 || c.Purpose.Length == 0 || c.Steps.Count == 0 || c.Steps.Any(s => s.Action.Length == 0 || s.Expected.Length == 0) || c.EstimateMinutes < 0 || c.Priority.Length == 0 || c.TestData.Length == 0 || c.Preconditions.Count == 0)
                problems.Add($"{c.Id}: title, purpose, priority, preconditions, test data and steps with expected results are required");
        // 2026-12-06: every source is exactly one thing — an acceptance scenario (story + number), a requirement, a success criterion or a section.
        foreach (var c in d.Cases)
            foreach (var s in c.Sources)
            {
                var kinds = new[] { s.Story is { Length: > 0 } && s.Ac is not null, s.Requirement is { Length: > 0 }, s.Criterion is { Length: > 0 }, s.Section is { Length: > 0 } }.Count(x => x);
                if (kinds != 1 || s.Specification.Length == 0) problems.Add($"{c.Id}: a source names its document and exactly one of story+ac, requirement, criterion or section");
            }
        if (problems.Count > 0) throw new InvalidDataException($"Permanent test plan {source}: {string.Join("; ", problems)}.");
    }
}

/// <summary>
/// Permanent plans (2026-12-03): created once per application, through the same steps as «Ny testplan → Helt tom testplan» in the UI (an empty plan,
/// its groups, hand-written cases, then the case content in one save). Created when the application's plans are read (Testplaner, Testoversikt) and
/// the plan is not there — after a fresh database, a reset that removed plans, or a first import. An existing plan is never changed: what testers have
/// edited stays. The plan cannot be archived or deleted, and no reset removes it (<see cref="TestPlanDraft.PermanentKey"/>).
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    public const string PermanentActor = "BirkNext (fast testplan)";
    private static readonly SemaphoreSlim PermanentGate = new(1, 1);

    /// <summary>The creation id of a permanent plan (also what a double-run is recognised by).</summary>
    public static string PermanentCreationId(string key) => "permanent:" + key;

    /// <summary>Creates the permanent plans of the project's application that do not exist yet. Never throws for the reader.</summary>
    /// <summary>
    /// Creates the permanent plans the project's import matches and that do not exist yet; returns every permanent plan the import matches (to be
    /// listed with the project's plans, whichever import created them). Never throws for the reader.
    /// </summary>
    internal async Task<IReadOnlyList<TestPlanDraft>> EnsurePermanentPlansAsync(string projectKey, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        (string? Application, IReadOnlyCollection<string> Paths) facts;
        try { facts = await ImportFactsAsync(key, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return []; }
        var wanted = PermanentTestPlans.All.Where(d => d.Matches(facts.Application, facts.Paths)).ToList();
        // 2026-12-14: tool-seeded plans (Gateway Review's smoke plan when the import has a reviewed gateway, «Meldinger røyktest» when it uses
        // Wolverine messaging), by the same seeding rule.
        wanted.AddRange(await ToolSeededDefinitionsAsync(key, facts.Application, ct));
        // 2026-12-09 (one seeding rule): the application's Test Data seeds, and those its testplans name, are added with its testplans.
        if (testDataSeeds is not null)
            try { testDataSeeds?.EnsureFor(facts.Application, facts.Paths, [.. wanted.Select(d => JsonSerializer.Serialize(d, PermanentTestPlans.Json))]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
        if (wanted.Count == 0) return [];
        var plans = new List<TestPlanDraft>();
        await PermanentGate.WaitAsync(ct);
        try
        {
            foreach (var definition in wanted)
            {
                try { plans.Add(await EnsurePermanentPlanAsync(definition, key, facts.Application ?? definition.ApplicationKey, ct)); }
                catch (Exception e) when (e is TestPlanException or DbUpdateException or InvalidOperationException) { PermanentPlanErrors[definition.Key] = e.Message; }
            }
        }
        finally { PermanentGate.Release(); }
        return plans;
    }

    /// <summary>What an import says about its application: the application it recorded, and the paths of its source projects and specification
    /// documents (what <see cref="PermanentTestPlanDefinition.Matches"/> recognises the application by, whatever the archive was called).</summary>
    private async Task<(string? Application, IReadOnlyCollection<string> Paths)> ImportFactsAsync(string projectKey, CancellationToken ct)
    {
        if (specificationCatalogs is null || await specificationCatalogs.CurrentAsync(projectKey, ct) is not { } catalog) return (null, []);
        var paths = catalog.Documents.Select(d => d.Path).ToList();
        string? application = null;
        if (catalog.SnapshotId is { } snapshotId && (await baselines.SnapshotsAsync(ct)).FirstOrDefault(s => s.Id == snapshotId) is { } snapshot)
        {
            application = SourceBaselineService.KeyOf(snapshot);
            paths.AddRange(snapshot.Projects.Select(p => p.Path));
        }
        return (application, paths);
    }

    /// <summary>The last reason a permanent plan could not be created (for diagnostics; empty when every plan exists).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> PermanentPlanErrors = new(StringComparer.Ordinal);

    /// <summary>The application's permanent plan of <paramref name="definitionKey"/>, in any import of it and any lifecycle (null = none).</summary>
    public async Task<TestPlanDraft?> PermanentPlanAsync(string definitionKey, CancellationToken ct)
    {
        var marker = $"\"{definitionKey}\"";
        var rows = await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains(marker)).ToListAsync(ct);
        // One plan per definition in the installation: every import of the application shows the same plan (never a second one).
        return rows.Select(Read).Where(p => p.PermanentKey == definitionKey || p.SeedKey == definitionKey).OrderBy(p => p.CreatedAt).FirstOrDefault();
    }

    internal async Task<TestPlanDraft> EnsurePermanentPlanAsync(PermanentTestPlanDefinition d, string projectKey, string application, CancellationToken ct)
    {
        var plan = await PermanentPlanAsync(d.Key, ct);
        // 2026-12-12 (DEF-D1 recovery): a plan that an interrupted seeding gave empty duplicate cases is repaired first (see RepairInterruptedSeedingAsync).
        if (plan is not null) plan = await RepairInterruptedSeedingAsync(d, plan, ct);
        // Backfill newly defined technical check values only when no tester has edited that case's template values. Seeded plans remain
        // tester-owned; this repairs BirkNext-authored older seeds without replacing a person's deliberate edits.
        if (plan is not null && await PlanLifecycleAsync(plan.Id, ct) == TestPlanLifecycle.Active)
            plan = await RepairMissingPermanentTechnicalValuesAsync(d, plan, ct);
        // A seeded plan (2026-12-04) belongs to the testers once it exists: nothing is added to it or refreshed again, in any lifecycle.
        if (!d.Protected && plan is { SeedKey: not null } && plan.PermanentCases is { Count: > 0 }) return await RealignCaseKindsAsync(d, await InitialKindAsync(d, plan, ct), ct);
        if (plan is null)
        {
            // 1. «Ny testplan → Helt tom testplan»: the same create call (idempotent per creation id).
            plan = await CreateProjectAsync(new CreateProjectTestPlanRequest
            {
                ProjectKey = projectKey, ProjectName = d.ApplicationName, PlanName = d.PlanName, DeliveryLabel = d.DeliveryLabel, AllowEmpty = true,
                CreationRequestId = PermanentCreationId(d.Key),
            }, PermanentActor, ct);
        }
        // 2. Marked permanent at once (an interrupted run is continued, never duplicated), with the description and the application.
        if ((d.Protected ? plan.PermanentKey : plan.SeedKey) is null || plan.ApplicationKey is null)
        {
            var row = await Mutable(plan.Id, ct);
            var current = Read(row);
            plan = await WriteAsync(row, current with
            {
                PermanentKey = d.Protected ? d.Key : null, SeedKey = d.Protected ? null : d.Key, ApplicationKey = current.ApplicationKey ?? application, Description = current.Description ?? string.Join("\n", d.Description),
                Kind = current.Kind ?? d.Kind, Automation = current.Automation ?? d.Automation,
                Revision = row.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now,
            }, ct, d.Protected ? "Fast testplan: opprettet fra BirkNext sin plandefinisjon" : "Seedet testplan: opprettet fra BirkNext sin plandefinisjon");
        }
        // Only cases the definition holds and this plan never received are added: a case a tester removed stays removed; nothing is overwritten.
        var present = plan.Cases.Select(StableId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var applied = (plan.PermanentCases ?? []).ToHashSet(StringComparer.Ordinal);
        var missing = d.Ordered().Where(x => !applied.Contains(x.Case.Id) && !present.Contains(x.Case.Id)).ToList();
        if (missing.Count == 0)
        {
            if (!present.IsSubsetOf(applied)) plan = await MarkAppliedAsync(plan, [.. applied, .. present], ct);
            plan = await RefreshPermanentSourcesAsync(d, plan, projectKey, ct);
            PermanentPlanErrors.TryRemove(d.Key, out _);
            return await RealignCaseKindsAsync(d, plan, ct);
        }
        (plan, _) = await AddDefinitionCasesAsync(d, plan, missing, PermanentActor, ct);
        plan = await MarkAppliedAsync(plan, [.. applied, .. present, .. missing.Select(x => x.Case.Id)], ct);
        plan = await RefreshPermanentSourcesAsync(d, plan, projectKey, ct);
        PermanentPlanErrors.TryRemove(d.Key, out _);
        return plan;
    }

    private async Task<TestPlanDraft> RepairMissingPermanentTechnicalValuesAsync(PermanentTestPlanDefinition d, TestPlanDraft plan, CancellationToken ct)
    {
        var definitions = d.Cases.Where(c => c.Technical is { Count: > 0 }).ToDictionary(c => c.Id, StringComparer.Ordinal);
        foreach (var current in plan.Cases.Where(c => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded)))
        {
            var id = StableId(current);
            if (id is null || !definitions.TryGetValue(id, out var definition)) continue;
            if (current.EditHistory.Any(e => e.Editor != PermanentActor && e.Fields.Contains("Template values", StringComparer.Ordinal))) continue;
            var expected = definition.Edits(d.BlockedBy, d.Kind).TemplateValues?
                .Where(kv => kv.Key.StartsWith(TechnicalCaseTemplates.Prefix, StringComparison.Ordinal)).ToList() ?? [];
            if (expected.Count == 0) continue;
            var values = new Dictionary<string, string>(current.Edits.TemplateValues ?? [], StringComparer.Ordinal);
            var added = expected.Where(kv => !values.ContainsKey(kv.Key)).ToList();
            if (added.Count == 0) continue;
            foreach (var (key, value) in added) values[key] = value;
            plan = await SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
                ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
                Cases = [new TestCaseHumanPart { ScenarioId = current.Source.ScenarioId, SuiteId = current.SuiteId, Edits = current.Edits with { TemplateValues = values } }],
            }, PermanentActor, ct);
        }
        return plan;
    }

    /// <summary>
    /// 2026-12-06 (user chose «realign the seeded test cases that still have BirkNext's original Manuell and that nobody has edited»): before the fix
    /// in <see cref="PermanentTestCase.KindIn"/>, a definition case without its own type was created «Manuell» even in a plan tagged Teknisk. Such a
    /// case is set to «Teknisk» when ALL hold: the definition and the plan are both tagged Teknisk (a person who retagged the plan is followed), the
    /// definition case has no type of its own, the case is still «Manuell», and no person ever edited the case (every edit-history entry is
    /// BirkNext's). One write, recorded in the case's history; nothing else changes. Runs on every read, so it is a no-op once aligned.
    /// </summary>
    internal async Task<TestPlanDraft> RealignCaseKindsAsync(PermanentTestPlanDefinition d, TestPlanDraft plan, CancellationToken ct)
    {
        if (d.Kind != ScenarioTestKind.Technical || plan.Kind != ScenarioTestKind.Technical) return plan;
        var untyped = d.Cases.Where(c => c.TestKind is null).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        bool Stale(TestCaseDraft c) => StableId(c) is { } id && untyped.Contains(id) && c.Edits.TestKind == ScenarioTestKind.Manual
            && c.EditHistory.All(e => e.Editor == PermanentActor);
        if (!plan.Cases.Any(Stale)) return plan;
        var row = await Row(plan.Id, ct);
        var current = Read(row);
        var cases = current.Cases.Select(c => Stale(c) ? c with
        {
            Edits = c.Edits with { TestKind = ScenarioTestKind.Technical },
            EditHistory = [.. c.EditHistory.TakeLast(99), new TestCaseEditEvent(PermanentActor, Now, ["Testtype: Manuell → Teknisk (testplanen er merket Teknisk)"])],
        } : c).ToList();
        return await WriteAsync(row, current with { Cases = cases, Revision = row.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now }, ct,
            "Testtype rettet til Teknisk for testtilfeller BirkNext opprettet som Manuell (fra BirkNext sin plandefinisjon)");
    }

    /// <summary>
    /// The definition's tag for a plan that was never tagged (a seeded plan created before tags existed). A plan a person tagged keeps its tag.
    /// </summary>
    private async Task<TestPlanDraft> InitialKindAsync(PermanentTestPlanDefinition d, TestPlanDraft plan, CancellationToken ct)
    {
        // 2026-12-09: likewise the definition's automation for a plan that never had one (a person's choice, even «not automated», is kept).
        if (d.Automation is { } automation && plan.Automation is null)
        {
            var arow = await Row(plan.Id, ct);
            plan = await WriteAsync(arow, Read(arow) with { Automation = automation, Revision = arow.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now }, ct,
                $"Merket som automatisert ({string.Join(", ", automation.Tools)}) (fra BirkNext sin plandefinisjon)");
        }
        if (d.Kind is null || plan.Kind is not null) return plan;
        var row = await Row(plan.Id, ct);
        return await WriteAsync(row, Read(row) with { Kind = d.Kind, Revision = row.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now }, ct,
            $"Merket som {TestPlanKinds.Label(d.Kind)} (fra BirkNext sin plandefinisjon)");
    }

    /// <summary>
    /// Adds definition cases to the plan the way a tester would (steps 3–6), as <paramref name="actor"/>: missing groups, one hand-written case each,
    /// their content in one normal save, and «Må avklares» for an open question. Existing cases are sent without a part, so they stay exactly as they
    /// are. Returns the plan and the plan case id of each added definition case.
    /// </summary>
    private async Task<(TestPlanDraft Plan, Dictionary<string, string> Ids)> AddDefinitionCasesAsync(PermanentTestPlanDefinition d, TestPlanDraft plan,
        List<(PermanentTestGroup Group, PermanentTestCase Case)> missing, string actor, CancellationToken ct)
    {
        // 3. The groups, as a tester adds them (existing groups are kept as they are; a missing one is added at the end).
        var suites = plan.Suites.ToList();
        foreach (var g in d.Groups.Where(g => missing.Any(m => m.Group.Id == g.Id) && suites.All(s => s.Id != g.Id)))
            suites.Add(new TestSuiteDraft(g.Id, g.Name, "reviewer", null) { Order = suites.Count });
        if (suites.Count != plan.Suites.Count)
            plan = await SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = suites,
                ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)], Cases = [],
            }, actor, ct);
        // 4. One hand-written case per missing definition case, in its group («+ Nytt testtilfelle»).
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (group, c) in missing)
        {
            var before = plan.Cases.Select(x => x.Source.ScenarioId).ToHashSet(StringComparer.Ordinal);
            plan = await AddManualCaseAsync(plan.Id, new AddManualTestCaseRequest(plan.Revision, c.DisplayTitle, c.Purpose, null, TestKind: c.KindIn(d.Kind), SuiteId: group.Id),
                actor, ct);
            ids[c.Id] = plan.Cases.Single(x => !before.Contains(x.Source.ScenarioId)).Source.ScenarioId;
        }
        // 5. The content of the new cases in one save (the normal save: validation, history and readiness as for any edit). Existing cases are sent
        // without a part, so the save keeps them exactly as they are; new cases follow in definition order.
        var added = ids.Values.ToHashSet(StringComparer.Ordinal);
        var existing = plan.Cases.Select(c => c.Source.ScenarioId).Where(id => !added.Contains(id)).ToList();
        plan = await SaveAsync(plan.Id, new SaveTestPlanDraftRequest
        {
            BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
            ScenarioIds = [.. existing, .. missing.Select(x => ids[x.Case.Id])],
            Cases = [.. missing.Select(x => new TestCaseHumanPart { ScenarioId = ids[x.Case.Id], SuiteId = x.Group.Id, Edits = x.Case.Edits(d.BlockedBy, d.Kind) })],
        }, actor, ct);
        // 6. An open question starts the case as «Må avklares», through the normal review step (its reason is in the review history).
        foreach (var (_, c) in missing.Where(x => x.Case.Clarification is { Length: > 0 }))
            plan = await ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, ids[c.Id], TestCaseReviewState.NeedsClarification, "Må avklares: " + c.Clarification), actor, ct);
        return (plan, ids);
    }

    /// <summary>The last DEF-D1 repair per definition key: what was removed and what was kept for a person to decide (diagnostics and tests).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SeedingRepair> SeedingRepairs = new(StringComparer.Ordinal);

    /// <summary>What <see cref="RepairInterruptedSeedingAsync"/> did to one plan.</summary>
    public sealed record SeedingRepair(Guid PlanId, IReadOnlyList<string> Removed, IReadOnlyList<string> KeptForReview);

    /// <summary>
    /// 2026-12-12 (DEF-D1 recovery, final hardening): before 210030c3 a seeding interrupted between «+ Nytt testtilfelle» (step 4: the case with
    /// its title only) and the content save (step 5) did not recognise ids such as «US52881-UT01» on resume, so the definition case was added a
    /// SECOND time — the US 52881 plan had 20 cases, 7 of them empty duplicates without technical values. The fix stops new duplicates; this repairs
    /// plans that already have them. A case is an empty duplicate of a definition case only when ALL hold: another active case of the plan carries
    /// the same stable id in its template values (the complete one, kept), the duplicate has no template values of its own, it was written only by
    /// BirkNext (no person edited or reviewed it), it has no recorded result in any round and was never sent to Azure DevOps. Such a case is deleted
    /// with the normal save (a new revision; earlier revisions keep it), or in a protected plan removed («Fjernet», with the reason) — a case of a
    /// protected plan is never deleted. Anything else is kept and listed for a person; nothing a tester wrote, ran or attached is ever touched.
    /// Runs inside the seeding gate on every seeding pass; a no-op once repaired.
    /// </summary>
    internal async Task<TestPlanDraft> RepairInterruptedSeedingAsync(PermanentTestPlanDefinition d, TestPlanDraft plan, CancellationToken ct)
    {
        var definitionIds = d.Cases.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        static bool Active(TestCaseDraft c) => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded);
        static string? Filled(TestCaseDraft c) => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey);
        var definitions = d.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var incomplete = plan.Cases.Where(Active).Where(c => StableId(c) is { } id && definitions.ContainsKey(id)
            && c.EffectiveSteps.Count == 0 && c.EditHistory.Count > 0 && c.EditHistory.All(e => e.Editor == PermanentActor)
            && c.ReviewHistory.All(r => r.Reviewer == PermanentActor) && string.IsNullOrWhiteSpace(c.VerifiedAzureDevOpsTestCaseId))
            .ToList();
        var groups = plan.Cases.Where(Active).Select(c => (Case: c, Id: StableId(c))).Where(x => x.Id is not null && definitionIds.Contains(x.Id))
            .GroupBy(x => x.Id!, StringComparer.Ordinal).Where(g => g.Count() > 1).ToList();
        if (groups.Count == 0 && incomplete.Count == 0) return plan;
        var events = await EventsAsync(plan.Id, ct);
        var repairable = incomplete.Where(c => !TestCaseRemoval.HasResults(c, events)).ToList();
        if (repairable.Count > 0)
        {
            plan = await SaveAsync(plan.Id, new SaveTestPlanDraftRequest
            {
                BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
                ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId)],
                Cases = [.. repairable.Select(c => new TestCaseHumanPart
                {
                    ScenarioId = c.Source.ScenarioId, SuiteId = c.SuiteId, Edits = definitions[StableId(c)!].Edits(d.BlockedBy, d.Kind),
                })],
            }, PermanentActor, ct);
        }
        var protectedPlan = plan.PermanentKey is not null;
        var remove = new List<TestCaseDraft>();
        var keep = new List<string>();
        foreach (var g in groups)
        {
            var complete = g.Where(x => Filled(x.Case) == g.Key).ToList();
            foreach (var (c, _) in g.Where(x => Filled(x.Case) is null))
            {
                var onlyBirkNext = c.EditHistory.All(e => e.Editor == PermanentActor) && c.ReviewHistory.All(r => r.Reviewer == PermanentActor);
                var safe = complete.Count == 1 && TestCaseRemoval.IsHandWritten(c) && onlyBirkNext && !TestCaseRemoval.HasResults(c, events)
                    && string.IsNullOrWhiteSpace(c.VerifiedAzureDevOpsTestCaseId);
                if (safe) remove.Add(c);
                else keep.Add($"{g.Key} ({c.Source.ScenarioId}): " + (complete.Count != 1 ? "ingen entydig komplett kopi" : !onlyBirkNext ? "endret av en person"
                    : TestCaseRemoval.HasResults(c, events) ? "har resultater" : "overført til Azure DevOps"));
            }
        }
        if (remove.Count > 0)
        {
            const string reason = "Tom kopi fra en avbrutt seeding (DEF-D1): det komplette testtilfellet med samme id er beholdt.";
            // Deleted only where the normal delete rule allows it (TestCaseRemoval.DeleteBlocker); otherwise removed («Fjernet») with the reason.
            List<TestCaseDraft> deletable = protectedPlan ? [] : remove.Where(c => TestCaseRemoval.DeleteBlocker(c, hasResults: false, protectedPlan: false) is null).ToList();
            foreach (var c in remove.Except(deletable))
                plan = await ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, c.Source.ScenarioId, TestCaseReviewState.Excluded, reason), PermanentActor, ct);
            if (deletable.Count > 0)
            {
                var dropped = deletable.Select(c => c.Source.ScenarioId).ToHashSet(StringComparer.Ordinal);
                plan = await SaveAsync(plan.Id, new SaveTestPlanDraftRequest
                {
                    BaseRevision = plan.Revision, PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel, Suites = plan.Suites,
                    ScenarioIds = [.. plan.Cases.Select(c => c.Source.ScenarioId).Where(id => !dropped.Contains(id)).Distinct(StringComparer.Ordinal)], Cases = [],
                }, PermanentActor, ct);
            }
        }
        SeedingRepairs[d.Key] = new(plan.Id, [.. remove.Select(c => $"{StableId(c)} ({c.Source.ScenarioId})")], keep);
        return plan;
    }

    /// <summary>A case's stable definition id («MT-01»), from its template values or (a case added but not yet filled) its hand-written title.</summary>
    /// 2026-12-11 (DEF-D1): every id shape a definition uses («MT-01», «R52-01», «K67-API-11», «US52881-UT01») — before, only «LETTERS-digits», so a
    /// seeding interrupted after adding «US52881-UT01…» added those cases a second time on resume.
    internal static string? StableId(TestCaseDraft c) =>
        c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey)
        ?? (c.Source.Kind == ScenarioSourceKind.Manual && System.Text.RegularExpressions.Regex.Match(c.Generated.Title ?? "", @"^([A-ZÆØÅ][A-ZÆØÅ0-9]*(?:-[A-ZÆØÅ0-9]+)+) ") is { Success: true } m ? m.Groups[1].Value : null);

    private async Task<TestPlanDraft> MarkAppliedAsync(TestPlanDraft plan, IEnumerable<string> applied, CancellationToken ct)
    {
        var row = await Mutable(plan.Id, ct);
        var current = Read(row);
        return await WriteAsync(row, current with
        {
            PermanentCases = [.. applied.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], Revision = row.Revision + 1, UpdatedBy = PermanentActor, UpdatedAt = Now,
        }, ct, "Fast testplan: testtilfeller fra plandefinisjonen registrert");
    }
}
