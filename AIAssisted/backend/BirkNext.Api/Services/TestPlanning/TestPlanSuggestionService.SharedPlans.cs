using System.Text.Json;
using BirkNext.Api.Models;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;
using E = BirkNext.Api.Services.TestPlanning.TestPlanSuggestionEngine;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Shared test plans (2026-12-04). A tester shares an ordinary project plan («Del testplan»): from then on every «Lagre» writes the whole plan — groups,
/// scenario-only items, cases, user-story links, translations, review states — to the shared folder as one file. Another tester imports it into one
/// of THEIR projects as a read-only copy («Delt av …»): it is executed, archived or copied there, never edited, and a newer version from the folder
/// replaces its content while the receiver's own run results stay. Each case and scenario is compared with the receiver's project by its source
/// identity, never by project or archive name; what the receiver's source version lacks is shown as such («Finnes ikke i prosjektet ditt»).
/// </summary>
public sealed partial class TestPlanSuggestionService
{
    private static readonly JsonSerializerOptions SharedWriteJson = new(E.Json)
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The shared plan file of <paramref name="plan"/>.</summary>
    private string SharedFileJson(TestPlanDraft plan, PlanSharing published) => JsonSerializer.Serialize(new SharedTestPlanFile
    {
        ShareKey = published.ShareKey, Owner = published.Owner, Revision = plan.Revision, PublishedAt = Now, ApplicationKey = plan.ApplicationKey,
        ProjectName = plan.ProjectName, Plan = plan with { SharedExport = null },
    }, SharedWriteJson) + "\n";

    /// <summary>Starts or stops sharing a plan. Starting writes the file at once; stopping removes this tester's own file (copies others imported stay).</summary>
    public async Task<TestPlanDraft> SetSharingAsync(Guid id, ShareTestPlanRequest request, string actor, CancellationToken ct)
    {
        if (sharing is null) throw new TestPlanException(409, "sharing-unavailable", "Deling av testplaner er ikke tilgjengelig i denne BirkNext.");
        var row = await Mutable(id, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        if (plan.PermanentKey is not null)
            throw new TestPlanException(409, "plan-permanent-shared", "Beskyttede testplaner deles allerede hver gang de lagres (Systeminnstillinger → Manual Testing).");
        if (plan.ProjectKey is null || plan.Purpose is not null) throw new TestPlanException(400, "plan-not-shareable", "Bare prosjektets testplaner kan deles.");
        if (request.Share)
        {
            if (plan.Published is { } already) return await ShareAsync(FlagProject(plan), actor, ct);
            var key = plan.Id.ToString("N");
            var published = new PlanSharing(key, ProtectedPlanSharing.SharedFileName(plan.PlanName, key), sharing.UserName, Now);
            var shared = await WriteAsync(row, plan with { Published = published, Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now }, ct,
                $"Delt med andre testere ({published.FileName})");
            return await ShareAsync(FlagProject(shared), actor, ct);
        }
        if (plan.Published is not { } current) return FlagProject(plan);
        var stopped = await WriteAsync(row, plan with { Published = null, Revision = row.Revision + 1, UpdatedBy = actor, UpdatedAt = Now }, ct, "Ikke lenger delt");
        var removed = sharing.DeleteFile(current.FileName);
        return FlagProject(stopped) with
        {
            SharedExport = new(false, null, removed
                ? $"Testplanen deles ikke lenger: {current.FileName} er fjernet fra delingsmappen. De som har importert den, beholder kopien sin."
                : $"Testplanen deles ikke lenger. Filen {current.FileName} kunne ikke fjernes fra delingsmappen (den finnes ikke, eller mappen kan ikke nås).", [], []),
        };
    }

    // ── The folder listing ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The sharing folder and every plan file in it, each with its state in this BirkNext (System Settings).</summary>
    public async Task<ProtectedPlanSharingView> SharingViewAsync(ProtectedPlanSharing folder, CancellationToken ct)
    {
        var (path, origin, by, at) = folder.Effective();
        var (state, problem) = ProtectedPlanSharing.Check(path);
        var local = await SharingPlansAsync(ct);
        return new(path, origin, folder.DefaultFolder, by, at, state, problem, folder.Files((name, text, size, modified) =>
            IsSharedFile(text) ? DescribeShared(name, text, size, modified, local) : DescribeProtected(name, text, size, modified)));
    }

    private static bool IsSharedFile(string text) => text.Contains(SharedTestPlanFile.FormatName, StringComparison.Ordinal);

    private static ProtectedPlanShareFile DescribeShared(string name, string text, long size, DateTimeOffset modified, List<(TestPlanDraft Plan, TestPlanDraftRecord Row)> local)
    {
        var (file, problem) = ParseSharedFile(text);
        if (file?.Plan is not { } plan) return new(name, null, null, 0, size, modified, problem) { Kind = "shared" };
        var (localState, localPlan) = LocalStateOf(file, local);
        return new(name, null, plan.PlanName, plan.Cases.Count, size, modified, problem)
        {
            Kind = "shared", Owner = file.Owner, Revision = file.Revision, LocalState = localState, LocalPlanId = localPlan?.Plan.Id, LocalRevision = localPlan?.Plan.SharedFrom?.Revision,
        };
    }

    /// <summary>«own» (this BirkNext shares it), «new», «imported» (same version), «update» (the file is newer) or «older».</summary>
    private static (string State, (TestPlanDraft Plan, TestPlanDraftRecord Row)? Local) LocalStateOf(SharedTestPlanFile file, List<(TestPlanDraft Plan, TestPlanDraftRecord Row)> local)
    {
        if (local.Any(x => x.Plan.Id == file.Plan?.Id || x.Plan.Published?.ShareKey == file.ShareKey)) return ("own", null);
        var copy = local.Where(x => x.Plan.SharedFrom?.ShareKey == file.ShareKey).Select(x => ((TestPlanDraft, TestPlanDraftRecord)?)x).FirstOrDefault();
        if (copy is not { } held) return ("new", null);
        var have = held.Item1.SharedFrom!.Revision;
        return (file.Revision > have ? "update" : file.Revision < have ? "older" : "imported", held);
    }

    /// <summary>This BirkNext's shared and shared-copy plans (not deleted), and any plan whose id a file could carry.</summary>
    private async Task<List<(TestPlanDraft Plan, TestPlanDraftRecord Row)>> SharingPlansAsync(CancellationToken ct)
    {
        var list = new List<(TestPlanDraft, TestPlanDraftRecord)>();
        foreach (var row in await db.TestPlanDrafts.AsNoTracking().Where(r => r.ContentJson.Contains("\"sharedFrom\"") || r.ContentJson.Contains("\"published\"")).ToListAsync(ct))
            try { list.Add((Read(row), row)); } catch (JsonException) { }
        return list;
    }

    /// <summary>Reads a shared plan file: the format, a key, a plan with a project and at most <see cref="MaxCases"/> cases.</summary>
    public static (SharedTestPlanFile? File, string? Problem) ParseSharedFile(string json)
    {
        SharedTestPlanFile? file;
        try { file = JsonSerializer.Deserialize<SharedTestPlanFile>(json, E.Json); }
        catch (JsonException) { return (null, "Not a BirkNext test plan file (the JSON cannot be read)."); }
        if (file is null || file.Format != SharedTestPlanFile.FormatName) return (null, "Not a shared BirkNext test plan file.");
        if (file.FormatVersion != 1) return (file, $"The file is from a newer BirkNext (format {file.FormatVersion}). Update BirkNext to import it.");
        if (file.Plan is null || !System.Text.RegularExpressions.Regex.IsMatch(file.ShareKey, "^[0-9a-f]{32}$") || file.Revision < 1)
            return (file, "The shared plan file is incomplete.");
        if (file.Plan.ProjectKey is null || file.Plan.Purpose is not null) return (file, "The file is not a project test plan.");
        if (file.Plan.Cases.Count > MaxCases) return (file, $"The plan has more than {MaxCases} test cases.");
        return (file, null);
    }

    // ── Import ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Imports (or updates) a shared plan into one of this BirkNext's projects. Preview unless Apply: which projects can hold it (and how many of the
    /// plan's scenarios each has), what comes with the plan and what does not, and — when a copy exists — what is replaced and what is kept.
    /// </summary>
    public async Task<SharedPlanImportPreview> ImportSharedAsync(ImportSharedPlanRequest request, string actor, CancellationToken ct)
    {
        var text = request.Json;
        if (string.IsNullOrWhiteSpace(text))
        {
            if (string.IsNullOrWhiteSpace(request.FolderFile)) throw new TestPlanException(400, "import-no-file", "Choose a test plan file.");
            if (sharing is null) throw new TestPlanException(409, "sharing-unavailable", "Sharing of test plans is not available in this BirkNext.");
            var (read, unreadable) = sharing.ReadFile(request.FolderFile);
            text = read ?? throw new TestPlanException(400, "import-file-unreadable", unreadable ?? "The file cannot be read.");
        }
        if (text.Length > ProtectedPlanSharing.MaxFileBytes) throw new TestPlanException(413, "import-too-large", "The file is larger than 2 MB.");
        var (file, invalid) = ParseSharedFile(text);
        if (file?.Plan is not { } plan || invalid is not null) throw new TestPlanException(400, "import-invalid", invalid ?? "Not a shared BirkNext test plan file.");

        var local = await SharingPlansAsync(ct);
        var (localState, held) = LocalStateOf(file, local);
        if (localState == "own" || await db.TestPlanDrafts.AsNoTracking().AnyAsync(r => r.Id == plan.Id, ct))
            return Preview(file, plan) with { Problem = "This is your own shared test plan. It changes where you save it, not by importing it." };
        var existing = held?.Plan;
        var preview = Preview(file, plan) with
        {
            Projects = await ProjectChoicesAsync(plan, file.ApplicationKey, existing?.ProjectKey, ct),
            ExistingPlanId = existing?.Id, ExistingRevision = existing?.SharedFrom?.Revision, ExistingProjectKey = existing?.ProjectKey,
            ExistingArchived = held is { } h && h.Row.Lifecycle != ActiveState,
        };
        preview = await DescribeImportAsync(preview, file, plan, existing, ct);
        if (localState == "older")
            return preview with { Problem = $"The file is version {file.Revision}; you already have version {existing!.SharedFrom!.Revision}. Nothing is imported." };
        if (!request.Apply) return preview;

        var projectKey = request.ProjectKey ?? existing?.ProjectKey ?? preview.Projects.FirstOrDefault(p => p.Recommended)?.ProjectKey;
        var choice = preview.Projects.FirstOrDefault(p => p.ProjectKey == projectKey)
            ?? throw new TestPlanException(400, "import-choose-project", "Choose the project the shared test plan belongs to here.");
        var copy = plan with
        {
            Id = existing?.Id ?? Guid.NewGuid(), CreationRequestId = null, ProjectKey = choice.ProjectKey, GuideKey = ProjectOwner(choice.ProjectKey),
            ProjectName = choice.Name, ApplicationKey = choice.ApplicationKey ?? plan.ApplicationKey,
            Published = null, PermanentKey = null, PermanentCases = null, PermanentLinked = null, SharedExport = null,
            SharedFrom = new SharedPlanOrigin(file.ShareKey, request.FolderFile ?? existing?.SharedFrom?.FileName ?? "", file.Owner, file.Revision, file.PublishedAt, Now, actor, file.ProjectName),
            CreatedBy = existing?.CreatedBy ?? actor, CreatedAt = existing?.CreatedAt ?? Now, UpdatedBy = actor, UpdatedAt = Now,
        };
        Bound(copy);
        if (existing is not null)
        {
            var row = await Row(existing.Id, ct);
            row.GuideKey = copy.GuideKey;
            copy = await WriteAsync(row, copy with { Revision = row.Revision + 1 }, ct,
                $"Oppdatert fra delt testplan: versjon {file.Revision} fra {file.Owner} (hadde versjon {existing.SharedFrom!.Revision})");
        }
        else
        {
            copy = copy with { Revision = 1 };
            db.TestPlanDrafts.Add(new TestPlanDraftRecord
            {
                Id = copy.Id, GuideKey = copy.GuideKey, PlanName = copy.PlanName, DeliveryLabel = copy.DeliveryLabel, Revision = 1, ContentJson = JsonSerializer.Serialize(copy, E.Json),
                CreatedBy = actor, CreatedAt = copy.CreatedAt, UpdatedBy = actor, UpdatedAt = copy.UpdatedAt,
            });
            AddRevision(copy, $"Importert delt testplan: versjon {file.Revision} fra {file.Owner}");
            await db.SaveChangesAsync(ct);
        }
        return preview with { Applied = true, PlanId = copy.Id };
    }

    private static SharedPlanImportPreview Preview(SharedTestPlanFile file, TestPlanDraft plan) => new()
    {
        ShareKey = file.ShareKey, PlanName = plan.PlanName, Owner = file.Owner, Revision = file.Revision, PublishedAt = file.PublishedAt, SourceProjectName = file.ProjectName,
        Cases = plan.Cases.Count(c => c.Review != TestCaseReviewState.Superseded), Scenarios = Occurrences(plan).Count(o => o.ScenarioId is not null),
    };

    /// <summary>The source identities of the plan's scenarios (with or without cases): what is looked for in a project.</summary>
    private static HashSet<string> ScenarioIdentities(TestPlanDraft plan) =>
    [
        .. plan.Cases.Where(c => c.Review != TestCaseReviewState.Superseded && c.Source.Kind == ScenarioSourceKind.ProjectDiscovery).Select(c => c.Generated.SourceIdentity)
            .Concat((plan.PlannedScenarios ?? []).Select(p => p.SourceIdentity)).OfType<string>().Where(i => i.Length > 0),
    ];

    /// <summary>This BirkNext's projects (imports), newest first, each with its application and how many of the plan's scenarios it has.</summary>
    private async Task<List<SharedPlanProjectChoice>> ProjectChoicesAsync(TestPlanDraft plan, string? application, string? current, CancellationToken ct)
    {
        var catalogs = (await db.SpecificationCatalogs.AsNoTracking().Select(c => new { c.ProjectKey, c.Revision, c.SnapshotId, c.CapturedAt }).ToListAsync(ct))
            .GroupBy(c => c.ProjectKey, StringComparer.Ordinal).Select(g => g.OrderByDescending(c => c.Revision).First()).OrderByDescending(c => c.CapturedAt).Take(20).ToList();
        var snapshots = await baselines.SnapshotsAsync(ct);
        var wanted = ScenarioIdentities(plan);
        var list = new List<SharedPlanProjectChoice>();
        foreach (var c in catalogs)
        {
            var snapshot = snapshots.FirstOrDefault(s => s.Id == c.SnapshotId);
            var app = snapshot is null ? null : SourceBaselineService.KeyOf(snapshot);
            var name = snapshot is null ? c.ProjectKey : $"{ReviewSourceEvidenceProvider.Identity(snapshot).DisplayName} ({snapshot.Archive.FileName})";
            var identities = (await SpecificationScenariosAsync(c.ProjectKey, ct)).Select(x => x.Scenario.SourceIdentity).ToHashSet(StringComparer.Ordinal);
            // The project's OWN discovery only (documented tests and other sources): the application's newest discovery may be another import's.
            if (discoveries is not null)
            {
                if (discoveryStore is not null) try { await discoveryStore.RestoreAsync(c.ProjectKey, null, ct); } catch (Exception e) when (e is not OperationCanceledException) { }
                foreach (var x in discoveries.ProjectPopulation(c.ProjectKey)?.Candidates ?? []) if (x.SourceIdentity.Length > 0) identities.Add(x.SourceIdentity);
            }
            list.Add(new(c.ProjectKey, name, app, c.CapturedAt, identities.Count == 0 ? null : wanted.Count(identities.Contains), wanted.Count,
                app is not null && string.Equals(app, application, StringComparison.OrdinalIgnoreCase), false));
        }
        var best = list.FirstOrDefault(p => p.ProjectKey == current) ?? list.FirstOrDefault(p => p.SameApplication)
            ?? list.Where(p => p.ScenariosFound > 0).OrderByDescending(p => p.ScenariosFound).FirstOrDefault();
        return [.. list.Select(p => p with { Recommended = p == best })];
    }

    /// <summary>What comes with the plan and what does not; for an update, the case changes and what is replaced or kept.</summary>
    private async Task<SharedPlanImportPreview> DescribeImportAsync(SharedPlanImportPreview preview, SharedTestPlanFile file, TestPlanDraft plan, TestPlanDraft? existing,
        CancellationToken ct)
    {
        var active = plan.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).ToList();
        var occurrences = Occurrences(plan);
        var scenarioOnly = occurrences.Count(o => o.ScenarioOnly);
        var withCases = occurrences.Count(o => !o.ScenarioOnly && o.ScenarioId is not null);
        var handWritten = active.Count(c => c.Source.Kind == ScenarioSourceKind.Manual);
        var stories = active.Select(c => c.Generated.Story?.Key).Concat((plan.PlannedScenarios ?? []).Select(p => p.StoryKey)).OfType<string>().Distinct(StringComparer.Ordinal).Count();
        var storyLinks = (plan.StoryRequirementLinks?.Count ?? 0) + active.Sum(c => c.RequirementLinks.Count);
        var imported = new List<string>
        {
            $"{plan.Suites.Count} test group{(plan.Suites.Count == 1 ? "" : "s")} and {occurrences.Count} item{(occurrences.Count == 1 ? "" : "s")}: {withCases} scenario{(withCases == 1 ? "" : "s")} with test cases, {scenarioOnly} scenario{(scenarioOnly == 1 ? "" : "s")} without test cases, {handWritten} hand-written test case{(handWritten == 1 ? "" : "s")}.",
            $"{active.Count} test case{(active.Count == 1 ? "" : "s")} as {file.Owner} wrote them: steps, expected results, preconditions, priority, estimates, test data descriptions and comments.",
            $"Review state and review history ({active.Count(c => c.Review == TestCaseReviewState.Accepted)} approved) as {file.Owner} recorded them.",
            $"{stories} user stor{(stories == 1 ? "y" : "ies")} the scenarios belong to, and {storyLinks} requirement link{(storyLinks == 1 ? "" : "s")}.",
        };
        if (active.Any(c => c.TranslatedLanguages.Any()) || plan.StoryTranslations is { Count: > 0 }) imported.Add("Translations of test cases and user stories.");
        if (plan.ScenarioEdits is { Count: > 0 } edits) imported.Add($"{edits.Count} scenario wording change{(edits.Count == 1 ? "" : "s")} made in the plan.");
        var assets = await AssetsAsync(ct);
        var missingData = active.SelectMany(c => c.TestData).Select(d => d.AssetId).Distinct(StringComparer.Ordinal).Count(id => Link(id, assets) is null);
        var notImported = new List<string>
        {
            $"{file.Owner}'s run results: results you record are your own.",
            "Screenshots and files attached to test cases.",
            "Azure DevOps links and transfers.",
            "Editing: the copy is read-only here (it is executed, archived or copied). To change it, make a copy, or ask " + file.Owner + " to change it and share again.",
        };
        if (missingData > 0) notImported.Add($"{missingData} test data item{(missingData == 1 ? " is" : "s are")} not in this BirkNext: the cases show the link as missing.");
        var choice = preview.Projects.FirstOrDefault(p => p.Recommended);
        if (choice is { ScenariosFound: { } found } && found < choice.ScenariosTotal)
            notImported.Add($"{choice.ScenariosTotal - found} of the plan's scenarios are not in «{choice.Name}»: they are imported, and shown as «Finnes ikke i prosjektet ditt».");

        if (existing is null) return preview with { Imported = imported, NotImported = notImported };

        string Key(TestCaseDraft c) => c.Source.ScenarioId;
        var before = existing.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).ToDictionary(Key, StringComparer.Ordinal);
        var after = active.ToDictionary(Key, StringComparer.Ordinal);
        var added = after.Values.Where(c => !before.ContainsKey(Key(c))).Select(c => new SharedPlanCaseChange(Key(c), c.EffectiveTitle, [])).ToList();
        var removed = before.Values.Where(c => !after.ContainsKey(Key(c))).Select(c => new SharedPlanCaseChange(Key(c), c.EffectiveTitle, [])).ToList();
        var changed = after.Values.Where(c => before.ContainsKey(Key(c))).Select(c => new SharedPlanCaseChange(Key(c), c.EffectiveTitle, ChangedFields(before[Key(c)], c)))
            .Where(x => x.Fields.Count > 0).ToList();
        var planChanges = new List<string>();
        if (existing.PlanName != plan.PlanName) planChanges.Add($"Name: «{existing.PlanName}» → «{plan.PlanName}»");
        if ((existing.Description ?? "") != (plan.Description ?? "")) planChanges.Add("Description changed");
        if ((existing.DeliveryLabel ?? "") != (plan.DeliveryLabel ?? "")) planChanges.Add($"Sprint label: «{existing.DeliveryLabel}» → «{plan.DeliveryLabel}»");
        if (!existing.Suites.Select(s => (s.Id, s.Name, s.ParentId)).SequenceEqual(plan.Suites.Select(s => (s.Id, s.Name, s.ParentId)))) planChanges.Add("Test groups changed");
        var plannedBefore = (existing.PlannedScenarios ?? []).Select(p => p.ScenarioId).ToHashSet(StringComparer.Ordinal);
        var plannedAfter = (plan.PlannedScenarios ?? []).Select(p => p.ScenarioId).ToHashSet(StringComparer.Ordinal);
        if (!plannedBefore.SetEquals(plannedAfter)) planChanges.Add($"Scenarios without test cases: {plannedAfter.Except(plannedBefore).Count()} added, {plannedBefore.Except(plannedAfter).Count()} removed");
        return preview with
        {
            Imported = imported, NotImported = notImported, Added = added, Removed = removed, Changed = changed,
            Unchanged = after.Count - added.Count - changed.Count, PlanChanges = planChanges,
            Overwritten =
            [
                $"Your copy of version {existing.SharedFrom!.Revision} is replaced by version {file.Revision}: plan name, description, test groups, scenarios and every test case's content and review state.",
                "Nothing you wrote is lost: the copy is read-only, so its content is all " + file.Owner + "'s.",
            ],
            Kept =
            [
                "Your run results and their history. Results of test cases that are removed stay stored but are no longer shown in the plan.",
                $"The project it belongs to here{(existing.ProjectKey is { } p && preview.Projects.FirstOrDefault(x => x.ProjectKey == p) is { } where ? $" («{where.Name}»)" : "")}, unless you choose another one.",
                preview.ExistingArchived ? "It stays archived." : "It stays active.",
                "The earlier version stays in the plan's version history.",
            ],
        };
    }

    /// <summary>The fields of a case that differ between two versions (plain words for the preview).</summary>
    private static List<string> ChangedFields(TestCaseDraft a, TestCaseDraft b)
    {
        var fields = new List<string>();
        void Check(string name, object? x, object? y) { if (JsonSerializer.Serialize(x, E.Json) != JsonSerializer.Serialize(y, E.Json)) fields.Add(name); }
        Check("title", a.EffectiveTitle, b.EffectiveTitle);
        Check("purpose", a.EffectivePurpose, b.EffectivePurpose);
        Check("steps", a.EffectiveSteps, b.EffectiveSteps);
        Check("expected results", a.EffectiveStepExpected, b.EffectiveStepExpected);
        Check("preconditions", a.EffectivePreconditions, b.EffectivePreconditions);
        Check("priority", a.Edits.Priority, b.Edits.Priority);
        Check("test data", (a.Edits.TestDataDescription, a.TestData.Select(d => d.AssetId)), (b.Edits.TestDataDescription, b.TestData.Select(d => d.AssetId)));
        Check("comments", a.Edits.Comments, b.Edits.Comments);
        Check("review state", a.Review, b.Review);
        Check("test group", a.SuiteId, b.SuiteId);
        Check("source scenario", (a.Generated.SourceIdentity, a.Source.Fingerprint), (b.Generated.SourceIdentity, b.Source.Fingerprint));
        if (fields.Count == 0 && JsonSerializer.Serialize(a with { SourceState = null, SourceStateReason = null, SourceChanged = false }, E.Json)
            != JsonSerializer.Serialize(b with { SourceState = null, SourceStateReason = null, SourceChanged = false }, E.Json)) fields.Add("other details");
        return fields;
    }

    // ── Testoversikt ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The version of the shared plan now in the folder (null when the file cannot be read).</summary>
    private int? NewerSharedRevision(SharedPlanOrigin origin)
    {
        if (sharing is null || origin.FileName.Length == 0) return null;
        var (text, _) = sharing.ReadFile(origin.FileName);
        if (text is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("shareKey", out var key) && key.GetString() == origin.ShareKey && doc.RootElement.TryGetProperty("revision", out var r) && r.TryGetInt32(out var n) ? n : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Specification scenarios (with or without cases) of a shared copy that the project's specifications do not have.</summary>
    private static int MissingHere(TestPlanDraft plan, List<OverviewSpecification> specifications)
    {
        var here = specifications.SelectMany(s => s.Scenarios).Select(s => s.Identity).ToHashSet(StringComparer.Ordinal);
        var mine = plan.Cases.Where(c => c.Review is not (TestCaseReviewState.Superseded or TestCaseReviewState.Excluded) && c.Source.Kind == ScenarioSourceKind.ProjectDiscovery
                && c.Generated.Capability is D.Specification or D.TestSpecification).Select(c => c.Generated.SourceIdentity)
            .Concat((plan.PlannedScenarios ?? []).Where(p => p.SpecificationPath is not null).Select(p => p.SourceIdentity))
            .OfType<string>().Where(i => i.Length > 0).Distinct(StringComparer.Ordinal);
        return mine.Count(i => !here.Contains(i));
    }
}
