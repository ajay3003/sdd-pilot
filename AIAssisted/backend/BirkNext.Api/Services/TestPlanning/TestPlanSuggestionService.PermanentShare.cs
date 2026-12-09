using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Sharing protected plans between BirkNext installations (2026-12-04). «Lagre» on a protected plan saves it as always and then writes the whole plan,
/// as a plan definition (the format of PermanentPlans/*.json), to the shared folder (<see cref="ProtectedPlanSharing"/>). A case a tester added gets
/// the plan's next stable id first («MT-10»), stored on the case, so the same case is recognised in every installation and in a later release.
/// The file is what a reviewer puts into BirkNext's repository; until then another tester can import it: only cases the plan has never had are
/// added, nothing a tester wrote is changed, and a case removed in this installation stays removed.
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    private static readonly Regex StableIdPattern = new(@"^([A-ZÆØÅ]+)-(\d+)$", RegexOptions.CultureInvariant);

    /// <summary>The save from the plan page: the normal save, then — for a protected plan — the shared plan file.</summary>
    public async Task<TestPlanDraft> SaveAndShareAsync(Guid id, SaveTestPlanDraftRequest request, string actor, CancellationToken ct) =>
        await ShareAsync(await SaveAsync(id, request, actor, ct), actor, ct);

    /// <summary>Writes the protected plan's file to the shared folder (stable ids given first). Ordinary plans and BirkNext's own writes are not shared.</summary>
    internal async Task<TestPlanDraft> ShareAsync(TestPlanDraft plan, string actor, CancellationToken ct)
    {
        if (sharing is null || actor == PermanentActor) return plan;
        // 2026-12-04: an ordinary plan its owner shares — the whole plan, as the shared plan file.
        if (plan.Published is { } published) return plan with { SharedExport = sharing.WriteFile(published.FileName, SharedFileJson(plan, published), [], []) };
        if (plan.PermanentKey is not { } key) return plan;
        if (PermanentTestPlans.All.FirstOrDefault(d => d.Key == key) is not { } definition) return plan;
        var (shared, newIds) = await AssignStableIdsAsync(plan, definition, actor, ct);
        var exported = ToDefinition(shared, definition);
        var json = JsonSerializer.Serialize(exported, PermanentTestPlans.WriteJson) + "\n";
        return shared with { SharedExport = sharing.Write(key, json, newIds, Incomplete(exported)) };
    }

    /// <summary>
    /// Gives every case without a stable id the plan's next one («MT-10», after the highest id the definition or the plan has ever had), stores it on
    /// the case (template value and title, as the definition's own cases have it) and records it as received (removing it later keeps it removed).
    /// </summary>
    internal async Task<(TestPlanDraft Plan, List<string> NewIds)> AssignStableIdsAsync(TestPlanDraft plan, PermanentTestPlanDefinition d, string actor, CancellationToken ct)
    {
        var lacking = plan.Cases.Where(c => StableId(c) is null && c.Review != TestCaseReviewState.Superseded).Select(c => c.Source.ScenarioId).ToHashSet(StringComparer.Ordinal);
        if (lacking.Count == 0) return (plan, []);
        var known = d.Cases.Select(c => c.Id).Concat(plan.PermanentCases ?? []).Concat(plan.Cases.Select(StableId).OfType<string>()).Select(i => StableIdPattern.Match(i)).Where(m => m.Success).ToList();
        var prefix = known.GroupBy(m => m.Groups[1].Value).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "TC";
        var next = known.Where(m => m.Groups[1].Value == prefix).Select(m => int.TryParse(m.Groups[2].Value, out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        var row = await Mutable(plan.Id, ct);
        var current = Read(row);
        var given = new List<string>();
        var cases = current.Cases.Select(c =>
        {
            if (!lacking.Contains(c.Source.ScenarioId) || StableId(c) is not null) return c;
            var id = $"{prefix}-{next++:00}";
            given.Add(id);
            var values = new Dictionary<string, string>(c.Edits.TemplateValues ?? new Dictionary<string, string>(), StringComparer.Ordinal) { [PermanentTestCase.StableIdKey] = id };
            return c with
            {
                Edits = c.Edits with { TemplateValues = values, Title = $"{id} {c.EffectiveTitle}" },
                EditHistory = [.. c.EditHistory.TakeLast(99), new TestCaseEditEvent(actor, Now, [PermanentTestCase.StableIdKey])],
            };
        }).ToList();
        if (given.Count == 0) return (plan, []);
        var written = await WriteAsync(row, current with
        {
            Cases = cases, PermanentCases = [.. (current.PermanentCases ?? []).Concat(given).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now,
        }, ct, $"Fast testplan: test-ID gitt nye testtilfeller ({string.Join(", ", given)})");
        return (FlagProject(written), given);
    }

    /// <summary>The plan as a plan definition: its groups in plan order, every case with a stable id, in the fields the definition's cases came from.</summary>
    internal static PermanentTestPlanDefinition ToDefinition(TestPlanDraft plan, PermanentTestPlanDefinition d)
    {
        var defined = d.Cases.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var definedGroups = d.Groups.ToDictionary(g => g.Id, StringComparer.Ordinal);
        var ordered = new List<TestSuiteDraft>();
        void Walk(string? parent)
        {
            foreach (var s in plan.Suites.Where(x => x.ParentId == parent).OrderBy(x => x.Order))
                if (!ordered.Contains(s)) { ordered.Add(s); Walk(s.Id); }
        }
        Walk(null);
        ordered.AddRange(plan.Suites.Where(s => !ordered.Contains(s)));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var cases = plan.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).Select(c => (Case: c, Id: StableId(c))).Where(x => x.Id is not null && seen.Add(x.Id)).ToList();
        var groups = new List<PermanentTestGroup>();
        var exported = new List<PermanentTestCase>();
        void AddGroup(string id, string name, ScenarioTestLevel? level, IEnumerable<(TestCaseDraft Case, string? Id)> members)
        {
            var list = members.ToList();
            if (list.Count == 0) return;
            definedGroups.TryGetValue(id, out var known);
            var group = new PermanentTestGroup(id, name, [.. list.Select(m => m.Id!)]) { TestLevel = known?.TestLevel ?? level, ScenarioType = known?.ScenarioType };
            groups.Add(group);
            exported.AddRange(list.Select(m => ToCase(m.Case, m.Id!, group, defined.GetValueOrDefault(m.Id!), plan.Kind ?? d.Kind)));
        }
        foreach (var s in ordered) AddGroup(s.Id, s.Name, s.TestLevel, cases.Where(x => x.Case.SuiteId == s.Id));
        var suiteIds = plan.Suites.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        AddGroup("uten-testgruppe", "Uten testgruppe", null, cases.Where(x => !suiteIds.Contains(x.Case.SuiteId)));
        return d with
        {
            PlanName = plan.PlanName, DeliveryLabel = plan.DeliveryLabel,
            Description = plan.Description is { } text ? [.. text.Replace("\r", "").Split('\n')] : d.Description,
            Groups = groups, Cases = exported, Kind = plan.Kind ?? d.Kind, Automated = plan.Automation is { } au ? au.Automated : d.Automated, Tools = plan.Automation is { } at ? [.. at.Tools] : d.Tools,
        };
    }

    private static PermanentTestCase ToCase(TestCaseDraft c, string id, PermanentTestGroup group, PermanentTestCase? defined, ScenarioTestKind? planKind = null)
    {
        var (preconditions, dependencies) = SplitPreconditions(c.EffectivePreconditions);
        var (deviation, note, comments) = SplitComments(c.Edits.Comments);
        var expected = c.EffectiveStepExpected;
        var steps = c.EffectiveSteps.Select((action, i) => new PermanentTestStep((action ?? "").Trim(), (i < expected.Count ? expected[i] : null)?.Trim() ?? ""))
            .Where(s => s.Action.Length > 0 || s.Expected.Length > 0).ToList();
        var clarification = c.Review == TestCaseReviewState.NeedsClarification
            ? c.ReviewHistory.LastOrDefault(e => e.State == TestCaseReviewState.NeedsClarification)?.Rationale is { } why ? StripPrefix(why, "Må avklares:") : null
            : null;
        var title = Regex.Replace(c.EffectiveTitle ?? "", "^" + Regex.Escape(id) + @"\s+", "").Trim();
        return new PermanentTestCase
        {
            Id = id, Title = title, Priority = c.Edits.Priority ?? "", EstimateMinutes = c.Edits.EstimateMinutes ?? 0, Purpose = (c.EffectivePurpose ?? "").Trim(),
            Preconditions = preconditions, Steps = steps, TestData = (c.Edits.TestDataDescription ?? "").Trim(),
            Evidence = TestCaseFields.Evidence(c.Edits) ?? "",
            Dependencies = c.Edits.Dependencies is { Length: > 0 } own ? own : dependencies,
            SourceNote = note, KnownDeviation = deviation, Comments = comments, Clarification = clarification,
            Environment = c.EffectiveEnvironment is { Length: > 0 } env ? env : null,
            Roles = c.Edits.Roles is { Length: > 0 } roles ? roles : null,
            TestLevel = c.Edits.TestLevel == group.TestLevel ? null : c.Edits.TestLevel,
            ScenarioType = c.Edits.ScenarioType == group.ScenarioType ? null : c.Edits.ScenarioType,
            Sources = defined?.Sources ?? SourcesOf(c),
            // 2026-12-06: the case's technical values (Verktøy, API call, changes, expected answer) are written back with the plan.
            Technical = (c.Edits.TemplateValues ?? []).Where(kv => kv.Key.StartsWith(TechnicalCaseTemplates.Prefix, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key[TechnicalCaseTemplates.Prefix.Length..], kv => kv.Value, StringComparer.Ordinal) is { Count: > 0 } technical ? technical : null,
            // 2026-12-07: the case's Testform, Utførelse, Testtype and performance fields are written back too (before, a shared file lost them and
            // an import made every case Manuell and unclassified). The overall expected result only when it is more than the last step's.
            // A value the definition left out and the plan filled in with its default (Testform from the plan's kind, Utførelse Manuell) stays out,
            // so an untouched case is written exactly as the repository's definition has it and a diff shows only real changes.
            TestKind = defined is { TestKind: null } && c.Edits.TestKind == defined.KindIn(planKind) ? null : c.Edits.TestKind ?? defined?.TestKind,
            ExecutionMethod = defined is { ExecutionMethod: null } && c.Edits.ExecutionMethod is null or TestExecutionMethod.Manual ? null : c.Edits.ExecutionMethod ?? defined?.ExecutionMethod,
            TestType = c.Edits.TestType ?? defined?.TestType, Performance = c.Edits.Performance ?? defined?.Performance,
            ExpectedResult = c.Edits.ExpectedResult?.Trim() is { Length: > 0 } overall && (steps.Count == 0 || overall != steps[^1].Expected) ? overall : null,
        };
    }

    /// <summary>The bullet list of preconditions, and the «Avhengigheter:» line the definition writes after it.</summary>
    private static (List<string> Items, string? Dependencies) SplitPreconditions(string? text)
    {
        var items = new List<string>();
        string? dependencies = null;
        foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Avhengigheter:", StringComparison.Ordinal)) { dependencies = StripPrefix(line, "Avhengigheter:"); continue; }
            line = line.TrimStart('•', '-', '*', ' ').Trim();
            if (line.Length > 0) items.Add(line);
        }
        return (items, dependencies is { Length: > 0 } ? dependencies : null);
    }

    /// <summary>The comment paragraphs the definition writes («Kjent avvik:», «Kildeverifisering:») and the rest.</summary>
    private static (string? Deviation, string? Note, string? Other) SplitComments(string? text)
    {
        string? deviation = null, note = null;
        var rest = new List<string>();
        foreach (var part in (text ?? "").Replace("\r", "").Split("\n\n").Select(p => p.Trim()).Where(p => p.Length > 0))
        {
            if (deviation is null && part.StartsWith("Kjent avvik:", StringComparison.Ordinal)) deviation = StripPrefix(part, "Kjent avvik:");
            else if (note is null && part.StartsWith("Kildeverifisering:", StringComparison.Ordinal)) note = StripPrefix(part, "Kildeverifisering:");
            else rest.Add(part);
        }
        return (deviation, note, rest.Count > 0 ? string.Join("\n\n", rest) : null);
    }

    private static string StripPrefix(string text, string prefix) => (text.StartsWith(prefix, StringComparison.Ordinal) ? text[prefix.Length..] : text).Trim();

    /// <summary>A new case's sources: its linked acceptance scenarios (found again by the start of their expected result) and its requirement links.</summary>
    private static List<PermanentSourceRef> SourcesOf(TestCaseDraft c) =>
    [
        .. (c.SourceLinks ?? []).Select(l => new PermanentSourceRef
        {
            Specification = l.SpecificationPath, Story = l.StoryId, Ac = l.Number, Strength = l.Strength,
            Then = (l.BaselineThen ?? l.Then) is { Length: > 0 } then ? then[..Math.Min(then.Length, 160)] : null,
        }),
        .. c.RequirementLinks.Select(r => new PermanentSourceRef { Specification = r.SpecificationPath ?? "", Requirement = r.RequirementId }),
        // 2026-12-06: the success criteria and document sections the case rests on (a requirement is already a requirement link).
        .. (c.DocumentLinks ?? []).Where(l => l.Kind != CaseDocumentLinkKind.Requirement).Select(l => new PermanentSourceRef
        {
            Specification = l.Path, Strength = l.Strength,
            Criterion = l.Kind == CaseDocumentLinkKind.Criterion ? l.Id : null, Section = l.Kind == CaseDocumentLinkKind.Section ? l.Id : null,
        }),
    ];

    /// <summary>What a reviewer must complete before the file can go into BirkNext's repository (the start-up check's rules), per case.</summary>
    internal static List<string> Incomplete(PermanentTestPlanDefinition d) =>
    [
        .. d.Cases.Select(c => (c.Id, Missing: new[]
        {
            c.Purpose.Length == 0 ? "formål" : null, c.Priority.Length == 0 ? "prioritet" : null, c.Preconditions.Count == 0 ? "forutsetninger" : null,
            c.TestData.Length == 0 ? "testdata" : null,
            c.Steps.Count == 0 ? "teststeg" : c.Steps.Any(s => s.Action.Length == 0 || s.Expected.Length == 0) ? "handling og forventet resultat på hvert steg" : null,
        }.OfType<string>().ToList())).Where(x => x.Missing.Count > 0).Select(x => $"{x.Id}: mangler {string.Join(", ", x.Missing)}"),
    ];

    /// <summary>
    /// Reads a shared plan file the way an import does. Lenient where a tester's draft may still be incomplete (test data, evidence …), strict where
    /// the plan would break: the plan must be a protected plan of this BirkNext, every case listed in exactly one group, ids unique and stable, and
    /// every case a title and at least one step.
    /// </summary>
    public static (PermanentTestPlanDefinition? Definition, string? Problem) ParsePlanFile(string json)
    {
        PermanentTestPlanDefinition? d;
        try { d = JsonSerializer.Deserialize<PermanentTestPlanDefinition>(json, PermanentTestPlans.Json); }
        catch (JsonException) { return (null, "Ikke en testplanfil fra BirkNext (JSON-innholdet kan ikke leses)."); }
        if (d is null || d.Key.Length == 0) return (null, "Ikke en testplanfil fra BirkNext.");
        if (PermanentTestPlans.All.All(x => x.Key != d.Key)) return (d, $"Filen gjelder «{d.Key}», som ikke er en beskyttet testplan i denne BirkNext.");
        if (d.Cases.Count > MaxCases) return (d, $"Filen har mer enn {MaxCases} testtilfeller.");
        var listed = d.Groups.SelectMany(g => g.Cases).ToList();
        if (listed.Count != listed.Distinct(StringComparer.Ordinal).Count() || !listed.ToHashSet(StringComparer.Ordinal).SetEquals(d.Cases.Select(c => c.Id))
            || d.Cases.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != d.Cases.Count)
            return (d, "Testgruppene i filen viser ikke hvert testtilfelle nøyaktig én gang.");
        if (d.Groups.Any(g => g.Id.Length == 0 || g.Name.Trim().Length == 0) || d.Groups.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count() != d.Groups.Count)
            return (d, "En testgruppe i filen mangler ID eller navn, eller to grupper har samme ID.");
        if (d.Cases.FirstOrDefault(c => !StableIdPattern.IsMatch(c.Id)) is { } badId) return (d, $"«{badId.Id}» er ikke en test-ID som MT-10.");
        if (d.Cases.FirstOrDefault(c => c.Title.Trim().Length == 0 || c.Steps.Count == 0 || c.Steps.All(s => s.Action.Trim().Length == 0)) is { } bad)
            return (d, $"{bad.Id} mangler tittel eller teststeg.");
        return (d, null);
    }

    /// <summary>A protected plan file in the folder (System Settings listing).</summary>
    internal static ProtectedPlanShareFile DescribeProtected(string name, string text, long size, DateTimeOffset modified)
    {
        var (d, problem) = ParsePlanFile(text);
        return new(name, d?.Key, d?.PlanName, d?.Cases.Count ?? 0, size, modified, problem);
    }

    /// <summary>
    /// Imports a shared plan file into this installation's protected plan (fallback until the cases come with a release). Preview unless
    /// <see cref="ImportProtectedPlanRequest.Apply"/>: lists what would be added and what is left out, and why. Adding uses the same steps as a
    /// release (a hand-written case each, its content in one normal save), as the tester.
    /// </summary>
    public async Task<ProtectedPlanImportResult> ImportProtectedAsync(ImportProtectedPlanRequest request, string actor, CancellationToken ct)
    {
        var text = request.Json;
        if (string.IsNullOrWhiteSpace(text))
        {
            if (string.IsNullOrWhiteSpace(request.FolderFile)) throw new TestPlanException(400, "import-no-file", "Velg en testplanfil.");
            if (sharing is null) throw new TestPlanException(409, "sharing-unavailable", "Deling av beskyttede testplaner er ikke tilgjengelig i denne BirkNext.");
            var (read, problem) = sharing.ReadFile(request.FolderFile);
            text = read ?? throw new TestPlanException(400, "import-file-unreadable", problem ?? "Filen kan ikke leses.");
        }
        if (text.Length > ProtectedPlanSharing.MaxFileBytes) throw new TestPlanException(413, "import-too-large", "Filen er større enn 2 MB.");
        var (d, invalid) = ParsePlanFile(text);
        if (d is null || invalid is not null) throw new TestPlanException(400, "import-invalid", invalid ?? "Ikke en testplanfil fra BirkNext.");
        var plan = await PermanentPlanAsync(d.Key, ct)
            ?? throw new TestPlanException(404, "protected-plan-missing", $"«{d.PlanName}» finnes ikke i denne BirkNext ennå: importer prosjektet den hører til først (da opprettes den beskyttede testplanen), og importer filen på nytt.");
        var applied = (plan.PermanentCases ?? []).ToHashSet(StringComparer.Ordinal);
        var present = plan.Cases.Select(StableId).OfType<string>().ToList();
        var added = new List<(PermanentTestGroup Group, PermanentTestCase Case)>();
        var skipped = new List<ProtectedPlanImportCase>();
        foreach (var (group, c) in d.Ordered())
        {
            // 2026-12-08: a case of a protected plan is never deleted, only removed (status «Fjernet»); it stays in the plan and is not added again.
            if (plan.Cases.FirstOrDefault(x => StableId(x) == c.Id) is { Review: TestCaseReviewState.Excluded })
                skipped.Add(new(c.Id, c.Title, "Er fjernet fra testplanen her (status «Fjernet»); et fjernet testtilfelle legges ikke til igjen."));
            else if (plan.Cases.FirstOrDefault(x => StableId(x) == c.Id) is { } here)
            {
                var hereTitle = Regex.Replace(here.EffectiveTitle ?? "", "^" + Regex.Escape(c.Id) + @"\s+", "").Trim();
                skipped.Add(new(c.Id, c.Title, string.Equals(hereTitle, c.Title.Trim(), StringComparison.Ordinal)
                    ? "Finnes allerede i testplanen (beholdes slik den er her)."
                    : $"Testplanen har allerede {c.Id} med en annen tittel («{hereTitle}»). Den beholdes slik den er her; den som går gjennom planen, gir ett av dem ny test-ID."));
            }
            else if (applied.Contains(c.Id)) skipped.Add(new(c.Id, c.Title, "Var i testplanen og er fjernet her; et fjernet testtilfelle legges ikke til igjen."));
            else added.Add((group, c));
        }
        var lines = added.Select(x => new ProtectedPlanImportCase(x.Case.Id, x.Case.Title, null)).ToList();
        if (!request.Apply || added.Count == 0) return new(d.Key, plan.PlanName, plan.Id, false, lines, skipped, plan.Revision);
        var (result, ids) = await AddDefinitionCasesAsync(d, plan, added, actor, ct);
        result = await MarkAppliedAsync(result, [.. applied, .. present, .. added.Select(x => x.Case.Id)], ct);
        result = await LinkImportedSourcesAsync(result, added, ids, actor, ct);
        result = await ShareAsync(result, actor, ct);
        return new(d.Key, result.PlanName, result.Id, true, lines, skipped, result.Revision);
    }

    /// <summary>The imported cases' source acceptance scenarios, resolved against the project's current specification (as for the definition's cases).</summary>
    private async Task<TestPlanDraft> LinkImportedSourcesAsync(TestPlanDraft plan, List<(PermanentTestGroup Group, PermanentTestCase Case)> added, Dictionary<string, string> ids,
        string actor, CancellationToken ct)
    {
        if (plan.ProjectKey is null || !added.Any(x => x.Case.Sources.Any(s => s.Story is { Length: > 0 } && s.Ac is not null))) return plan;
        var scenarios = await SpecificationScenariosAsync(plan.ProjectKey, ct);
        if (scenarios.Count == 0) return plan;
        var byCase = added.Where(x => ids.ContainsKey(x.Case.Id)).ToDictionary(x => ids[x.Case.Id], x => x.Case, StringComparer.Ordinal);
        var row = await Mutable(plan.Id, ct);
        var current = Read(row);
        var cases = current.Cases.Select(c => byCase.TryGetValue(c.Source.ScenarioId, out var def) && ResolveSources(def.Sources, scenarios) is { Count: > 0 } links
            ? c with { SourceLinks = links } : c).ToList();
        return await WriteAsync(row, current with { Cases = cases, Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now }, ct,
            "Fast testplan: kildegrunnlag for importerte testtilfeller");
    }
}
