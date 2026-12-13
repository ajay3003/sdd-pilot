using BirkNext.Integrations;
using BirkNext.ProjectImport;
using BirkNext.Web.Models;
using BirkNext.Web.Services.Explorers;
using BirkNext.Web.Services.ProjectEvidence;
using BirkNext.Web.Services.SampleProjects;

namespace BirkNext.Web.Services.ProjectImport;

/// <summary>
/// Overall outcome of an import. Never one score: documents and source are reported separately below it.
/// <list type="bullet">
/// <item><see cref="Imported"/>: everything found was activated without anything to follow up.</item>
/// <item><see cref="ImportedWithNotes"/>: imported, with something partial (a role to choose, documents not classified, unsupported
/// technology, a source snapshot not created yet). Partial is never failed.</item>
/// <item><see cref="NothingToImport"/>: a valid archive with neither supported documents nor source. Neutral; nothing was activated.</item>
/// <item><see cref="Rejected"/>: the archive failed validation or could not be read. Nothing was staged or activated.</item>
/// </list>
/// </summary>
public enum ProjectImportOutcome { Imported, ImportedWithNotes, NothingToImport, Rejected }

/// <summary>Visual tone of a status. Colour is never the only signal: every tone is shown with its text label.</summary>
public enum ProjectImportTone { Available, Neutral, Partial, Rejected }

public sealed record ProjectImportRoleRow(WorkspaceArtifactType Role, string Label, ProjectImportTone Tone, string Status, string Detail);

public sealed record ProjectImportSourceRow(ProjectImportTone Tone, string Status, string Detail);

/// <summary>
/// The source part of the current imported project, from its stored outcome. <see cref="SnapshotId"/> is set only when Source Analysis holds
/// the snapshot (Created/Reused); <see cref="CanRetry"/> only while the staged archive can still create it without choosing the ZIP again.
/// </summary>
public sealed record ProjectImportCurrentSource(ProjectImportTone Tone, string Status, string Detail, Guid? SnapshotId, bool CanRetry, bool SourceDetected);

public static class ProjectImportPresentation
{
    /// <summary>Whether the preview has anything to import: at least one detected artifact document or detected source.</summary>
    public static bool HasImportableContent(ProjectImportPreview preview, ProjectImportArtifactDiscovery discovery) =>
        discovery.HasArtifacts || preview.Source.Detected;

    public static ProjectImportOutcome Outcome(ProjectImportPreview preview, ProjectImportArtifactDiscovery discovery, ProjectImportSourceResult? source)
    {
        if (!HasImportableContent(preview, discovery)) return ProjectImportOutcome.NothingToImport;
        return Notes(preview, discovery, source).Count == 0 ? ProjectImportOutcome.Imported : ProjectImportOutcome.ImportedWithNotes;
    }

    /// <summary>
    /// 2026-12-13 (status honesty): the result card's outcome from everything the card shows, not only the archive notes. <paramref name="pageNotes"/>
    /// are the other limits the same card lists (an OpenSpec specification that was not read, a partner source still to import, XML test data that
    /// was not created, a workspace that could not be saved); any of them makes it «Importert med merknader», never a green «Importert».
    /// </summary>
    public static ProjectImportOutcome Outcome(ProjectImportPreview preview, ProjectImportArtifactDiscovery discovery, ProjectImportSourceResult? source,
        IReadOnlyCollection<string> pageNotes)
    {
        var outcome = Outcome(preview, discovery, source);
        return outcome == ProjectImportOutcome.Imported && pageNotes.Count > 0 ? ProjectImportOutcome.ImportedWithNotes : outcome;
    }

    /// <summary>The other limits on the result card, in plain sentences (see <see cref="Outcome(ProjectImportPreview, ProjectImportArtifactDiscovery, ProjectImportSourceResult?, IReadOnlyCollection{string})"/>).</summary>
    public static IReadOnlyList<string> PageNotes(bool openSpecNotRead, IEnumerable<string> missingPartnerSources, int testDataNotCreated, bool saveFailed)
    {
        var notes = new List<string>();
        if (openSpecNotRead) notes.Add("OpenSpec: ingen spesifikasjon ble lest.");
        foreach (var partner in missingPartnerSources) notes.Add($"Kilden {partner} er ikke importert ennå.");
        if (testDataNotCreated > 0) notes.Add($"{Count(testDataNotCreated, "XML-testdatautkast", "XML-testdatautkast")} ble ikke laget.");
        if (saveFailed) notes.Add("Arbeidsområdet kunne ikke lagres.");
        return notes;
    }

    public static string OutcomeTitle(ProjectImportOutcome outcome) => outcome switch
    {
        ProjectImportOutcome.Imported => "Prosjektet er importert",
        ProjectImportOutcome.ImportedWithNotes => "Prosjektet er importert — noe trenger oppfølging",
        ProjectImportOutcome.NothingToImport => "Ingenting å importere",
        _ => "Arkivet ble avvist",
    };

    public static ProjectImportTone OutcomeTone(ProjectImportOutcome outcome) => outcome switch
    {
        ProjectImportOutcome.Imported => ProjectImportTone.Available,
        ProjectImportOutcome.ImportedWithNotes => ProjectImportTone.Partial,
        ProjectImportOutcome.NothingToImport => ProjectImportTone.Neutral,
        _ => ProjectImportTone.Rejected,
    };

    /// <summary>What is partial about an import, in plain sentences. Empty for a clean import. A neutral absence (no source, no documents) is not a note.</summary>
    public static IReadOnlyList<string> Notes(ProjectImportPreview preview, ProjectImportArtifactDiscovery discovery, ProjectImportSourceResult? source)
    {
        var notes = new List<string>();
        foreach (var role in discovery.AmbiguousRoles)
            notes.Add(HasExplorer(role.Role)
                ? $"{ImportProjectOverview.Title(role.Role)}: {role.Documents.Count} dokumenter ble funnet, og alle tas vare på. Gå gjennom dem under Prosjektdokumenter eller i {ArtifactExplorerRoles.Label(role.Role)} Explorer."
                : $"{ImportProjectOverview.Title(role.Role)}: {role.Documents.Count} dokumenter ble funnet og tatt vare på; ingen er valgt.");
        if (discovery.NeedsReview.Count > 0)
            notes.Add($"{Count(discovery.NeedsReview.Count, "dokument", "dokumenter")} kan passe til mer enn én rolle og ble ikke importert som prosjektdokumenter.");
        if (discovery.Skipped.Count > 0)
            notes.Add($"{Count(discovery.Skipped.Count, "dokument", "dokumenter")} kunne ikke leses (for stort, binært eller over grensen for antall dokumenter).");
        // 2026-12-13 (status honesty): a source analysis that was not made is a note even when the server gave no message.
        if (source is { State: ProjectImportSourceState.NotCreated or ProjectImportSourceState.Failed })
            notes.Add(string.IsNullOrWhiteSpace(source.Message) ? "Kildekode ble funnet, men ingen kildeanalyse ble laget." : source.Message!);
        else if (source is null && preview.Source.Detected)
            notes.Add("Kildekode ble funnet, men ingen kildeanalyse ble laget.");
        if (source is { State: ProjectImportSourceState.Created or ProjectImportSourceState.Reused, SnapshotStatus: { } status } && status != SourceAnalysisStatus.Ready)
            notes.Add(status == SourceAnalysisStatus.Failed
                ? "Kildeanalysen ble laget, men Source Analysis fant ikke noe produksjonsprosjekt den støtter (se Technology Coverage)."
                : "Kildeanalysen er delvis: Source Analysis kunne ikke analysere alt i arkivet (se Technology Coverage).");
        if (preview.Source.UnsupportedSourceFiles > 0)
            notes.Add($"{Count(preview.Source.UnsupportedSourceFiles, "kildefil", "kildefiler")} i et språk Source Analysis ikke analyserer.");
        return notes;
    }

    /// <summary>
    /// One row per supported role: detected, several candidates, or not found (neutral — every role is optional). Candidates are counted per
    /// module (Spec-Kit sub-project) when the archive has several: a module with one candidate is selected automatically, a module with
    /// several waits for the user. One artifact per role is never reported as "complete".
    /// </summary>
    public static IReadOnlyList<ProjectImportRoleRow> Roles(ProjectImportArtifactDiscovery discovery)
    {
        // Same evidence as the workspace after import: the paths of the detected artifact documents.
        var roots = ArtifactModules.RootsOf(discovery.ArtifactDocuments.Select(d => d.RelativePath));
        var moduleCount = discovery.ArtifactDocuments.Select(d => ArtifactModules.ModuleOf(d.RelativePath, roots)).Distinct(StringComparer.Ordinal).Count();
        return discovery.Roles.Select(role =>
        {
            var label = ImportProjectOverview.Title(role.Role);
            if (role.State == SampleRoleState.NotFound)
                return new ProjectImportRoleRow(role.Role, label, ProjectImportTone.Neutral, "Ikke funnet", "Valgfri");
            var byModule = role.Documents.GroupBy(d => ArtifactModules.ModuleOf(d.RelativePath, roots), StringComparer.Ordinal).ToList();
            if (moduleCount > 1)
            {
                var ambiguous = byModule.Count(g => ArtifactPacks.AmbiguousWithinPack(g.Select(d => d.RelativePath), roots, role.Role));
                var detail = ambiguous == 0
                    ? $"Én per modul — valgt automatisk for hver av {byModule.Count} modul{(byModule.Count == 1 ? "" : "er")}"
                    : $"{byModule.Count - ambiguous} modul{(byModule.Count - ambiguous == 1 ? "" : "er")} valgt automatisk · {ambiguous} må velges";
                return new ProjectImportRoleRow(role.Role, label, ambiguous == 0 ? ProjectImportTone.Available : ProjectImportTone.Partial,
                    $"{Count(role.Documents.Count, "kandidat", "kandidater")} i {byModule.Count} modul{(byModule.Count == 1 ? "" : "er")}", detail);
            }
            if (role.State == SampleRoleState.Multiple && role.Documents.Select(d => ArtifactModules.FeatureOf(d.RelativePath)).Distinct().Count() > 1)
            {
                // Feature packs (specs/001-…, specs/002-…): one document per pack is organisation, not ambiguity.
                var packs = role.Documents.Select(d => ArtifactModules.FeatureOf(d.RelativePath)).OfType<string>().Distinct(StringComparer.Ordinal).Count();
                var samePack = ArtifactPacks.AmbiguousWithinPack(role.Documents.Select(d => d.RelativePath), roots, role.Role);
                return new ProjectImportRoleRow(role.Role, label, samePack ? ProjectImportTone.Partial : ProjectImportTone.Available,
                    $"{Count(role.Documents.Count, "dokument", "dokumenter")} i {Count(packs, "pakke", "pakker")}",
                    samePack ? "En pakke har mer enn ett — må velges i den pakken" : "Ett per dokumentpakke");
            }
            return role.State == SampleRoleState.Detected
                ? new ProjectImportRoleRow(role.Role, label, ProjectImportTone.Available, "Funnet", role.Documents[0].RelativePath)
                : new ProjectImportRoleRow(role.Role, label, ProjectImportTone.Partial, $"{role.Documents.Count} kandidater",
                    "Importeres uten valg — må velges etter importen");
        }).ToList();
    }

    /// <summary>The source part before the import runs.</summary>
    public static ProjectImportSourceRow SourcePreview(ProjectImportSourceDetection source, bool sourceAnalysisAvailable = true)
    {
        if (!source.Detected)
            return new(ProjectImportTone.Neutral, "Ingen kildekode funnet", "Arkivet har ingen kildefiler som Source Analysis leser. Prosjektdokumenter kan fortsatt importeres.");
        if (!sourceAnalysisAvailable)
            return new(ProjectImportTone.Partial, "Kildekode funnet", "Source Analysis er slått av, så det lages ingen kildeanalyse.");
        return new(ProjectImportTone.Available, "Kildekode funnet", $"{Count(source.SourceFiles, "kildefil", "kildefiler")} — en ny kildeanalyse lages.");
    }

    /// <summary>The source part after the import ran.</summary>
    public static ProjectImportSourceRow SourceResult(ProjectImportSourceResult source) => source.State switch
    {
        ProjectImportSourceState.NotDetected => new(ProjectImportTone.Neutral, "Ingen kildekode funnet", "Ingen kildeanalyse ble laget for denne importen. Det er forventet for et prosjekt med bare dokumenter."),
        ProjectImportSourceState.Created => new(source.SnapshotStatus == SourceAnalysisStatus.Ready ? ProjectImportTone.Available : ProjectImportTone.Partial,
            source.SnapshotStatus == SourceAnalysisStatus.Ready ? "Kildeanalyse laget" : "Kildeanalyse laget — delvis dekning",
            "En ny, uforanderlig kildeanalyse ble laget fra dette arkivet. Laget betyr ikke gjennomgått: kjør de kildebaserte gjennomgangene etterpå."),
        ProjectImportSourceState.Reused => new(source.SnapshotStatus == SourceAnalysisStatus.Ready ? ProjectImportTone.Available : ProjectImportTone.Partial,
            "Gjeldende kildeanalyse gjenbrukt", "Det samme arkivet er allerede den gjeldende kildeanalysen, så det ble ikke analysert på nytt."),
        ProjectImportSourceState.NotCreated => new(ProjectImportTone.Partial, "Kildeanalyse ikke laget", source.Message ?? "Kildekode ble funnet, men ingen kildeanalyse ble laget."),
        _ => new(ProjectImportTone.Partial, "Kildeanalyse ikke laget — kan prøves igjen", source.Message ?? "Kildeanalysen ble ikke fullført. Ingen kildeanalyse ble laget."),
    };

    /// <summary>
    /// The current imported project's source part, from its stored outcome. Every state is distinct: a snapshot that exists, no source in the
    /// archive, Source Analysis turned off, and a failed snapshot (retryable only while the archive is still staged). An unknown or empty
    /// stored state never claims a snapshot.
    /// </summary>
    /// <param name="norwegian">2026-12-09: Prosjektkilder is Norwegian; Source Analysis (English) keeps the default.</param>
    public static ProjectImportCurrentSource CurrentSource(SddProjectImportRecord record, DateTimeOffset now, bool norwegian = false)
    {
        var state = Enum.TryParse<ProjectImportSourceState>(record.SourceState, out var parsed) ? parsed : (ProjectImportSourceState?)null;
        if (norwegian)
        {
            if (record.SourceSnapshotId is { } snap && state is ProjectImportSourceState.Created or ProjectImportSourceState.Reused or null)
                return new(ProjectImportTone.Available, $"Kildeanalyse {snap.ToString()[..8]}", state == ProjectImportSourceState.Reused
                    ? "Den gjeldende kildeanalysen av dette arkivet ble gjenbrukt." : "Kildeanalyse laget fra dette arkivet.", snap, false, true);
            var retry = record.SourceStagingId is not null && record.SourceStagedUntil is { } kept && kept > now;
            return state switch
            {
                ProjectImportSourceState.NotDetected => new(ProjectImportTone.Neutral, "Ingen kildekode i dette arkivet",
                    "Arkivet har ingen kildefiler som Source Analysis leser, så det finnes ingen kildeanalyse for dette prosjektet.", null, false, false),
                ProjectImportSourceState.NotCreated => new(ProjectImportTone.Partial, "Kildekode funnet — ingen kildeanalyse",
                    record.SourceMessage ?? "Source Analysis er slått av, så ingen kildeanalyse ble laget.", null, false, true),
                ProjectImportSourceState.Failed => new(ProjectImportTone.Partial, "Kildekode funnet — kildeanalysen ble ikke laget",
                    (record.SourceMessage ?? "Kildeanalysen ble ikke fullført, så det finnes ingen kildeanalyse.") + (retry
                        ? ""
                        : " Det opplastede arkivet er ikke lenger tatt vare på; velg den samme ZIP-en igjen for å lage kildeanalysen."), null, retry, true),
                _ => new(ProjectImportTone.Partial, "Ukjent kildestatus",
                    "Denne importen har ikke noe registrert resultat for kildekoden. Velg arkivet igjen for å lage kildeanalysen.", null, false, false),
            };
        }
        if (record.SourceSnapshotId is { } snapshot && state is ProjectImportSourceState.Created or ProjectImportSourceState.Reused or null)
            return new(ProjectImportTone.Available, $"Snapshot {snapshot.ToString()[..8]}", state == ProjectImportSourceState.Reused
                ? "The current Source Analysis snapshot of this archive was reused." : "Source Analysis snapshot created from this archive.", snapshot, false, true);
        var canRetry = record.SourceStagingId is not null && record.SourceStagedUntil is { } until && until > now;
        return state switch
        {
            ProjectImportSourceState.NotDetected => new(ProjectImportTone.Neutral, "No source in this archive",
                "The archive contains no source files that Source Analysis reads, so no snapshot exists for this project.", null, false, false),
            ProjectImportSourceState.NotCreated => new(ProjectImportTone.Partial, "Source detected — no snapshot",
                record.SourceMessage ?? "Source Analysis is turned off, so no source snapshot was created.", null, false, true),
            ProjectImportSourceState.Failed => new(ProjectImportTone.Partial, "Source detected — snapshot not created",
                (record.SourceMessage ?? "Source analysis did not complete, so no snapshot exists.") + (canRetry
                    ? ""
                    : " The uploaded archive is no longer kept; choose the same ZIP again to create the snapshot."), null, canRetry, true),
            _ => new(ProjectImportTone.Partial, "Source state unknown",
                "This import has no recorded source outcome. Choose the archive again to create its Source Analysis snapshot.", null, false, false),
        };
    }

    /// <summary>
    /// "Import source" from anywhere (this page's testing setup, Skolenærvær, Integration Catalog): Project Sources opened in import mode, the
    /// upload form shown and focused even while another project is current. A same-page fragment (#pi-choose-heading) resolved against the
    /// app base and navigated to the Dashboard, and the form is not rendered while a project is current, so those actions did nothing useful.
    /// </summary>
    public const string ImportSourceHref = "project-import?import=source";

    /// <summary>Source Analysis opened on one exact snapshot (by id, never by name or "the newest").</summary>
    public static string SourceAnalysisHref(Guid snapshotId) => $"source-analysis?snapshot={snapshotId:D}";

    /// <summary>
    /// The Target Environment beside an import. Never a prerequisite or a note about the import: source snapshots and documents need no
    /// target; a target is runtime context that only deployed/runtime reviews use, and it can be added or changed later without re-importing.
    /// </summary>
    public static ProjectImportSourceRow TargetEnvironment(bool configured) => TargetEnvironment(configured, null, false, null);

    /// <summary>
    /// The active Target Environment (from the canonical environment settings) and, when known, the Project it binds (Target Environment →
    /// Project). Selected but unresolvable is "Unavailable", never "Not selected"; a missing Project binding is stated, never treated as no
    /// environment.
    /// </summary>
    public static ProjectImportSourceRow TargetEnvironment(bool selected, string? name, bool unavailable, ProjectEvidenceView? project)
    {
        if (!selected)
            return unavailable
                ? new(ProjectImportTone.Partial, "Ikke tilgjengelig", "Et aktivt testmiljø er valgt, men kunne ikke lastes. Åpne Target Environments for å velge eller reparere det.")
                : new(ProjectImportTone.Neutral, "Ikke valgt", "Trengs bare for kjøringer (Frontend, API og Integration Quality Review). Legg til et senere uten å importere på nytt.");
        var status = name is { Length: > 0 } ? $"Valgt: {name}" : "Valgt";
        var binding = project switch
        {
            null => "",
            { IsConfigured: true } => $" Prosjekt: {project.ProjectName}.",
            _ => " Ingen prosjekt er koblet til det ennå (Target Environment → Project).",
        };
        return new(ProjectImportTone.Neutral, status, "Kjøringer bruker det. Det eier eller endrer ikke kildeanalysen." + binding);
    }

    /// <summary>Research artifacts are kept and counted, but no explorer opens them.</summary>
    private static bool HasExplorer(WorkspaceArtifactType role) => role != WorkspaceArtifactType.Research;

    public static string ToneClass(ProjectImportTone tone) => tone switch
    {
        ProjectImportTone.Available => "available",
        ProjectImportTone.Partial => "partial",
        ProjectImportTone.Rejected => "rejected",
        _ => "neutral",
    };

    public static string NameBasis(ProjectNameBasis basis) => basis == ProjectNameBasis.ArchiveRoot ? "fra rotmappen i arkivet" : "fra filnavnet til arkivet";

    public static string ShortFingerprint(string sha256) => sha256.Length > 12 ? sha256[..12] : sha256;

    public static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024):0.0} MB" : $"{Math.Max(1, bytes / 1024d):0} KB";

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
}
