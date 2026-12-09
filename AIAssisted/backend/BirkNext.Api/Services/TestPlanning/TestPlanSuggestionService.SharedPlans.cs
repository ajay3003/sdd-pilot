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

    /// <summary>
    /// 2026-12-09 (user: «Testplan json export is necessary-- same with import»): the plan as a BirkNext testplan file — the shared-plan format, so
    /// «Importer testplan» reads it. The plan's content only: its run results are never in a plan, and sharing, protected/seeded marks and Azure
    /// DevOps ids are left out (an import is a new plan of its own).
    /// </summary>
    public async Task<TestPlanJsonExport> ExportJsonAsync(Guid id, string actor, CancellationToken ct)
    {
        var plan = Read(await Row(id, ct));
        if (plan.ProjectKey is null || plan.Purpose is not null) throw new TestPlanException(400, "plan-not-exportable", "Bare prosjektets testplaner kan eksporteres.");
        var content = plan with
        {
            Published = null, SharedFrom = null, SharedExport = null, PermanentKey = null, SeedKey = null, PermanentCases = null, PermanentLinked = null,
            CreationRequestId = null, WorkspaceNotice = null,
            Cases = [.. plan.Cases.Select(c => c with { VerifiedAzureDevOpsTestCaseId = null })],
        };
        var json = JsonSerializer.Serialize(new SharedTestPlanFile
        {
            ShareKey = plan.Id.ToString("N"), Exported = true, Owner = actor, Revision = plan.Revision, PublishedAt = Now, ApplicationKey = plan.ApplicationKey,
            ProjectName = plan.ProjectName, Plan = content,
        }, SharedWriteJson) + "\n";
        var stem = new string([.. plan.PlanName.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-')]).Trim('-');
        return new TestPlanJsonExport($"{(stem.Length == 0 ? "testplan" : stem[..Math.Min(stem.Length, 80)])}.testplan.json", json);
    }

    /// <summary>Starts or stops sharing a plan. Starting writes the file at once; stopping removes this tester's own file (copies others imported stay).</summary>
    public async Task<TestPlanDraft> SetSharingAsync(Guid id, ShareTestPlanRequest request, string actor, CancellationToken ct)
    {
        if (sharing is null) throw new TestPlanException(409, "sharing-unavailable", "Deling av testplaner er ikke tilgjengelig i denne BirkNext.");
        var row = await Mutable(id, ct);
        if (row.Revision != request.BaseRevision) throw Stale(row);
        var plan = Read(row);
        if (plan.PermanentKey is not null)
            throw new TestPlanException(409, "plan-permanent-shared", "Felles testplaner fra BirkNext deles allerede hver gang de lagres (Systeminnstillinger → Manual Testing).");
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
        catch (JsonException) { return (null, "Ikke en testplanfil fra BirkNext (JSON-innholdet kan ikke leses)."); }
        if (file is null || file.Format != SharedTestPlanFile.FormatName) return (null, "Ikke en delt testplanfil fra BirkNext.");
        if (file.FormatVersion != 1) return (file, $"Filen er fra en nyere BirkNext (format {file.FormatVersion}). Oppdater BirkNext for å importere den.");
        if (file.Plan is null || !System.Text.RegularExpressions.Regex.IsMatch(file.ShareKey, "^[0-9a-f]{32}$") || file.Revision < 1)
            return (file, "Den delte testplanfilen er ufullstendig.");
        if (file.Plan.ProjectKey is null || file.Plan.Purpose is not null) return (file, "Filen er ikke en testplan for et prosjekt.");
        if (file.Plan.Cases.Count > MaxCases) return (file, $"Testplanen har mer enn {MaxCases} testtilfeller.");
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
            if (string.IsNullOrWhiteSpace(request.FolderFile)) throw new TestPlanException(400, "import-no-file", "Velg en testplanfil.");
            if (sharing is null) throw new TestPlanException(409, "sharing-unavailable", "Deling av testplaner er ikke tilgjengelig i denne BirkNext.");
            var (read, unreadable) = sharing.ReadFile(request.FolderFile);
            text = read ?? throw new TestPlanException(400, "import-file-unreadable", unreadable ?? "Filen kan ikke leses.");
        }
        if (text.Length > ProtectedPlanSharing.MaxFileBytes) throw new TestPlanException(413, "import-too-large", "Filen er større enn 2 MB.");
        var (file, invalid) = ParseSharedFile(text);
        if (file?.Plan is not { } plan || invalid is not null) throw new TestPlanException(400, "import-invalid", invalid ?? "Ikke en delt testplanfil fra BirkNext.");

        if (request.AsOwnCopy || file.Exported) return await ImportOwnCopyAsync(request, file, plan, actor, ct); // an exported file is never a read-only shared copy
        var local = await SharingPlansAsync(ct);
        var (localState, held) = LocalStateOf(file, local);
        if (localState == "own" || await db.TestPlanDrafts.AsNoTracking().AnyAsync(r => r.Id == plan.Id, ct))
            return Preview(file, plan) with { Problem = "Dette er din egen delte testplan. Den endres når du lagrer den, ikke ved import." };
        var existing = held?.Plan;
        var preview = Preview(file, plan) with
        {
            Projects = await ProjectChoicesAsync(plan, file.ApplicationKey, existing?.ProjectKey, ct),
            ExistingPlanId = existing?.Id, ExistingRevision = existing?.SharedFrom?.Revision, ExistingProjectKey = existing?.ProjectKey,
            ExistingArchived = held is { } h && h.Row.Lifecycle != ActiveState,
        };
        preview = await DescribeImportAsync(preview, file, plan, existing, ct);
        if (localState == "older")
            return preview with { Problem = $"Filen er versjon {file.Revision}, og du har allerede versjon {existing!.SharedFrom!.Revision}. Ingenting importeres." };
        if (!request.Apply) return preview;

        var projectKey = request.ProjectKey ?? existing?.ProjectKey ?? preview.Projects.FirstOrDefault(p => p.Recommended)?.ProjectKey;
        var choice = preview.Projects.FirstOrDefault(p => p.ProjectKey == projectKey)
            ?? throw new TestPlanException(400, "import-choose-project", "Velg prosjektet testplanen skal høre til her.");
        var copy = plan with
        {
            Id = existing?.Id ?? Guid.NewGuid(), CreationRequestId = null, ProjectKey = choice.ProjectKey, GuideKey = ProjectOwner(choice.ProjectKey),
            ProjectName = choice.Name, ApplicationKey = choice.ApplicationKey ?? plan.ApplicationKey,
            Published = null, PermanentKey = null, SeedKey = null, PermanentCases = null, PermanentLinked = null, SharedExport = null,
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

    /// <summary>
    /// 2026-12-09: an exported (or shared) testplan file as the tester's OWN testplan — always a new plan with a new id, editable, in the chosen project.
    /// Nothing is trusted from the file but its content: no sharing or protected/seeded marks, no Azure DevOps ids, no review history; an approved case
    /// comes in «Til vurdering» (never approved by import), and the plan has no run results (they are never in a file). Its Manuell/Teknisk place
    /// (<see cref="TestPlanDraft.Kind"/>) and «Automatisert» with tools are kept.
    /// </summary>
    private async Task<SharedPlanImportPreview> ImportOwnCopyAsync(ImportSharedPlanRequest request, SharedTestPlanFile file, TestPlanDraft plan, string actor, CancellationToken ct)
    {
        var preview = Preview(file, plan) with { Projects = await ProjectChoicesAsync(plan, file.ApplicationKey, null, ct) };
        if (!request.Apply) return preview;
        var choice = preview.Projects.FirstOrDefault(p => p.ProjectKey == (request.ProjectKey ?? preview.Projects.FirstOrDefault(x => x.Recommended)?.ProjectKey))
            ?? throw new TestPlanException(400, "import-choose-project", "Velg prosjektet testplanen skal høre til her.");
        var copy = plan with
        {
            Id = Guid.NewGuid(), CreationRequestId = null, ProjectKey = choice.ProjectKey, GuideKey = ProjectOwner(choice.ProjectKey), ProjectName = choice.Name,
            ApplicationKey = choice.ApplicationKey ?? plan.ApplicationKey, PlanName = Name(plan.PlanName), Purpose = null, DeveloperReview = null,
            Published = null, PermanentKey = null, SeedKey = null, PermanentCases = null, PermanentLinked = null, SharedExport = null, SharedFrom = null, WorkspaceNotice = null,
            Cases = [.. plan.Cases.Select(c => c with
            {
                VerifiedAzureDevOpsTestCaseId = null, ReviewHistory = [], DefinitionUpdate = null,
                Review = c.Review == TestCaseReviewState.Accepted ? TestCaseReviewState.UnderReview : c.Review,
            })],
            Revision = 1, CreatedBy = actor, CreatedAt = Now, UpdatedBy = actor, UpdatedAt = Now,
        };
        Bound(copy);
        if (PlanStructure.Validate(copy.Suites) is { } badStructure) throw new TestPlanException(400, "import-invalid", $"Testplanfilen har en ugyldig struktur: {badStructure}");
        db.TestPlanDrafts.Add(new TestPlanDraftRecord
        {
            Id = copy.Id, GuideKey = copy.GuideKey, PlanName = copy.PlanName, DeliveryLabel = copy.DeliveryLabel, Revision = 1, ContentJson = JsonSerializer.Serialize(copy, E.Json),
            CreatedBy = actor, CreatedAt = Now, UpdatedBy = actor, UpdatedAt = Now,
        });
        AddRevision(copy, $"Importert fra testplanfil («{plan.PlanName}», eksportert av {file.Owner})");
        await db.SaveChangesAsync(ct);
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
        static string N(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
        var imported = new List<string>
        {
            $"{N(plan.Suites.Count, "testgruppe", "testgrupper")} og {N(occurrences.Count, "element", "elementer")}: {N(withCases, "scenario", "scenarioer")} med testtilfeller, {N(scenarioOnly, "scenario", "scenarioer")} uten testtilfelle, {N(handWritten, "håndskrevet testtilfelle", "håndskrevne testtilfeller")}.",
            $"{N(active.Count, "testtilfelle", "testtilfeller")} slik {file.Owner} skrev dem: teststeg, forventede resultater, forutsetninger, prioritet, estimater, testdatabeskrivelser og kommentarer.",
            $"Status og statushistorikk ({active.Count(c => c.Review == TestCaseReviewState.Accepted)} godkjent) slik {file.Owner} registrerte dem.",
            $"{N(stories, "brukerhistorie", "brukerhistorier")} som scenarioene hører til, og {N(storyLinks, "kravkobling", "kravkoblinger")}.",
        };
        if (active.Any(c => c.TranslatedLanguages.Any()) || plan.StoryTranslations is { Count: > 0 }) imported.Add("Oversettelser av testtilfeller og brukerhistorier.");
        if (plan.ScenarioEdits is { Count: > 0 } edits) imported.Add($"{N(edits.Count, "endring", "endringer")} av scenarioteksten gjort i testplanen.");
        var assets = await AssetsAsync(ct);
        var missingData = active.SelectMany(c => c.TestData).Select(d => d.AssetId).Distinct(StringComparer.Ordinal).Count(id => Link(id, assets) is null);
        var notImported = new List<string>
        {
            $"Testresultatene til {file.Owner}: resultatene du registrerer, er dine egne.",
            "Skjermbilder og filer lagt ved testtilfellene.",
            "Koblinger og overføringer til Azure DevOps.",
            $"Redigering: kopien kan ikke endres her (den gjennomføres, arkiveres eller kopieres). For å endre den, lag en kopi, eller be {file.Owner} endre den og dele på nytt.",
        };
        if (missingData > 0) notImported.Add($"{N(missingData, "testdataelement", "testdataelementer")} finnes ikke i denne BirkNext: testtilfellene viser koblingen som manglende.");
        var choice = preview.Projects.FirstOrDefault(p => p.Recommended);
        if (choice is { ScenariosFound: { } found } && found < choice.ScenariosTotal)
            notImported.Add($"{choice.ScenariosTotal - found} av testplanens scenarioer finnes ikke i «{choice.Name}»: de importeres og vises som «Finnes ikke i prosjektet ditt».");

        if (existing is null) return preview with { Imported = imported, NotImported = notImported };

        string Key(TestCaseDraft c) => c.Source.ScenarioId;
        var before = existing.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).ToDictionary(Key, StringComparer.Ordinal);
        var after = active.ToDictionary(Key, StringComparer.Ordinal);
        var added = after.Values.Where(c => !before.ContainsKey(Key(c))).Select(c => new SharedPlanCaseChange(Key(c), c.EffectiveTitle, [])).ToList();
        var removed = before.Values.Where(c => !after.ContainsKey(Key(c))).Select(c => new SharedPlanCaseChange(Key(c), c.EffectiveTitle, [])).ToList();
        var changed = after.Values.Where(c => before.ContainsKey(Key(c))).Select(c => new SharedPlanCaseChange(Key(c), c.EffectiveTitle, ChangedFields(before[Key(c)], c)))
            .Where(x => x.Fields.Count > 0).ToList();
        var planChanges = new List<string>();
        if (existing.PlanName != plan.PlanName) planChanges.Add($"Navn: «{existing.PlanName}» → «{plan.PlanName}»");
        if ((existing.Description ?? "") != (plan.Description ?? "")) planChanges.Add("Beskrivelsen er endret");
        if ((existing.DeliveryLabel ?? "") != (plan.DeliveryLabel ?? "")) planChanges.Add($"Sprint: «{existing.DeliveryLabel}» → «{plan.DeliveryLabel}»");
        if (!existing.Suites.Select(s => (s.Id, s.Name, s.ParentId)).SequenceEqual(plan.Suites.Select(s => (s.Id, s.Name, s.ParentId)))) planChanges.Add("Testgruppene er endret");
        var plannedBefore = (existing.PlannedScenarios ?? []).Select(p => p.ScenarioId).ToHashSet(StringComparer.Ordinal);
        var plannedAfter = (plan.PlannedScenarios ?? []).Select(p => p.ScenarioId).ToHashSet(StringComparer.Ordinal);
        if (!plannedBefore.SetEquals(plannedAfter)) planChanges.Add($"Scenarioer uten testtilfelle: {plannedAfter.Except(plannedBefore).Count()} lagt til, {plannedBefore.Except(plannedAfter).Count()} fjernet");
        return preview with
        {
            Imported = imported, NotImported = notImported, Added = added, Removed = removed, Changed = changed,
            Unchanged = after.Count - added.Count - changed.Count, PlanChanges = planChanges,
            Overwritten =
            [
                $"Kopien din av versjon {existing.SharedFrom!.Revision} erstattes av versjon {file.Revision}: navn, beskrivelse, testgrupper, scenarioer og innholdet og statusen i hvert testtilfelle.",
                $"Ingenting du har skrevet, går tapt: kopien kan ikke endres, så alt innholdet er fra {file.Owner}.",
            ],
            Kept =
            [
                "Testresultatene dine og historikken deres. Resultater for testtilfeller som fjernes, lagres fortsatt, men vises ikke lenger i testplanen.",
                $"Prosjektet den hører til her{(existing.ProjectKey is { } p && preview.Projects.FirstOrDefault(x => x.ProjectKey == p) is { } where ? $" («{where.Name}»)" : "")}, med mindre du velger et annet.",
                preview.ExistingArchived ? "Den forblir arkivert." : "Den forblir aktiv.",
                "Den forrige versjonen ligger i testplanens versjonshistorikk.",
            ],
        };
    }

    /// <summary>The fields of a case that differ between two versions (plain words for the preview).</summary>
    private static List<KeyValuePair<string, string>> TechnicalValues(TestCaseDraft c) =>
        [.. (c.Edits.TemplateValues ?? []).Where(kv => kv.Key.StartsWith(TechnicalCaseTemplates.Prefix, StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal)];

    private static List<string> ChangedFields(TestCaseDraft a, TestCaseDraft b)
    {
        var fields = new List<string>();
        void Check(string name, object? x, object? y) { if (JsonSerializer.Serialize(x, E.Json) != JsonSerializer.Serialize(y, E.Json)) fields.Add(name); }
        Check("tittel", a.EffectiveTitle, b.EffectiveTitle);
        Check("formål", a.EffectivePurpose, b.EffectivePurpose);
        Check("teststeg", a.EffectiveSteps, b.EffectiveSteps);
        Check("forventede resultater", a.EffectiveStepExpected, b.EffectiveStepExpected);
        Check("forutsetninger", a.EffectivePreconditions, b.EffectivePreconditions);
        Check("prioritet", a.Edits.Priority, b.Edits.Priority);
        Check("testdata", (a.Edits.TestDataDescription, a.TestData.Select(d => d.AssetId)), (b.Edits.TestDataDescription, b.TestData.Select(d => d.AssetId)));
        Check("kommentarer", a.Edits.Comments, b.Edits.Comments);
        // 2026-12-07: the case type and its section, roles, dependencies and the plan's hindrance are named too (not only «andre detaljer»).
        Check("samlet forventet resultat", a.EffectiveExpected, b.EffectiveExpected);
        Check("testtype", (a.EffectiveType, a.Edits.TestKind, a.EffectiveExecutionMethod), (b.EffectiveType, b.Edits.TestKind, b.EffectiveExecutionMethod));
        Check("ytelse", a.Edits.Performance, b.Edits.Performance);
        Check("roller og avhengigheter", (a.Edits.Roles, a.Edits.Dependencies), (b.Edits.Roles, b.Edits.Dependencies));
        Check("detaljer for testtypen", TechnicalValues(a), TechnicalValues(b));
        Check("hindring", a.Edits.BlockedBy, b.Edits.BlockedBy);
        Check("status", a.Review, b.Review);
        Check("testgruppe", a.SuiteId, b.SuiteId);
        Check("kildescenario", (a.Generated.SourceIdentity, a.Source.Fingerprint), (b.Generated.SourceIdentity, b.Source.Fingerprint));
        if (fields.Count == 0 && JsonSerializer.Serialize(a with { SourceState = null, SourceStateReason = null, SourceChanged = false }, E.Json)
            != JsonSerializer.Serialize(b with { SourceState = null, SourceStateReason = null, SourceChanged = false }, E.Json)) fields.Add("andre detaljer");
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
