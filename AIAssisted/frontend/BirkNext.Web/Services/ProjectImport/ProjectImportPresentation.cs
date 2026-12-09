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

    public static string OutcomeTitle(ProjectImportOutcome outcome) => outcome switch
    {
        ProjectImportOutcome.Imported => "Project imported",
        ProjectImportOutcome.ImportedWithNotes => "Project imported — some items need attention",
        ProjectImportOutcome.NothingToImport => "Nothing to import",
        _ => "Archive rejected",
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
                ? $"{ArtifactExplorerRoles.Label(role.Role)}: {role.Documents.Count} documents were detected and all are kept. Review them under Artifact candidates or in the {ArtifactExplorerRoles.Label(role.Role)} Explorer."
                : $"{ArtifactExplorerRoles.Label(role.Role)}: {role.Documents.Count} documents were detected and kept; none is selected.");
        if (discovery.NeedsReview.Count > 0)
            notes.Add($"{Count(discovery.NeedsReview.Count, "document")} could fit more than one role and were not imported as artifacts.");
        if (discovery.Skipped.Count > 0)
            notes.Add($"{Count(discovery.Skipped.Count, "document")} could not be read (too large, binary or over the document limit).");
        if (source is { State: ProjectImportSourceState.NotCreated or ProjectImportSourceState.Failed } && !string.IsNullOrWhiteSpace(source.Message))
            notes.Add(source.Message!);
        else if (source is null && preview.Source.Detected)
            notes.Add("Source was detected, but no source snapshot was created.");
        if (source is { State: ProjectImportSourceState.Created or ProjectImportSourceState.Reused, SnapshotStatus: { } status } && status != SourceAnalysisStatus.Ready)
            notes.Add(status == SourceAnalysisStatus.Failed
                ? "The source snapshot was created, but Source Analysis found no production project it supports (see Technology Coverage)."
                : "The source snapshot is partial: Source Analysis could not analyze everything in the archive (see Technology Coverage).");
        if (preview.Source.UnsupportedSourceFiles > 0)
            notes.Add($"{Count(preview.Source.UnsupportedSourceFiles, "source file")} in a language Source Analysis does not analyze.");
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
            var label = ArtifactExplorerRoles.Label(role.Role);
            if (role.State == SampleRoleState.NotFound)
                return new ProjectImportRoleRow(role.Role, label, ProjectImportTone.Neutral, "Not detected", "Optional");
            var byModule = role.Documents.GroupBy(d => ArtifactModules.ModuleOf(d.RelativePath, roots), StringComparer.Ordinal).ToList();
            if (moduleCount > 1)
            {
                var ambiguous = byModule.Count(g => ArtifactPacks.AmbiguousWithinPack(g.Select(d => d.RelativePath), roots, role.Role));
                var detail = ambiguous == 0
                    ? $"One per module — selected automatically for each of {byModule.Count} module{(byModule.Count == 1 ? "" : "s")}"
                    : $"{byModule.Count - ambiguous} module{(byModule.Count - ambiguous == 1 ? "" : "s")} selected automatically · {ambiguous} need{(ambiguous == 1 ? "s" : "")} selection";
                return new ProjectImportRoleRow(role.Role, label, ambiguous == 0 ? ProjectImportTone.Available : ProjectImportTone.Partial,
                    $"{Count(role.Documents.Count, "candidate")} in {byModule.Count} module{(byModule.Count == 1 ? "" : "s")}", detail);
            }
            if (role.State == SampleRoleState.Multiple && role.Documents.Select(d => ArtifactModules.FeatureOf(d.RelativePath)).Distinct().Count() > 1)
            {
                // Feature packs (specs/001-…, specs/002-…): one document per pack is organisation, not ambiguity.
                var packs = role.Documents.Select(d => ArtifactModules.FeatureOf(d.RelativePath)).OfType<string>().Distinct(StringComparer.Ordinal).Count();
                var samePack = ArtifactPacks.AmbiguousWithinPack(role.Documents.Select(d => d.RelativePath), roots, role.Role);
                return new ProjectImportRoleRow(role.Role, label, samePack ? ProjectImportTone.Partial : ProjectImportTone.Available,
                    $"{Count(role.Documents.Count, "artifact")} across {Count(packs, "pack")}",
                    samePack ? "A pack has more than one — needs selection in that pack" : "One per artifact pack");
            }
            return role.State == SampleRoleState.Detected
                ? new ProjectImportRoleRow(role.Role, label, ProjectImportTone.Available, "Detected", role.Documents[0].RelativePath)
                : new ProjectImportRoleRow(role.Role, label, ProjectImportTone.Partial, $"{role.Documents.Count} candidates",
                    "Imported without a selection — needs selection after import");
        }).ToList();
    }

    /// <summary>The source part before the import runs.</summary>
    public static ProjectImportSourceRow SourcePreview(ProjectImportSourceDetection source, bool sourceAnalysisAvailable = true)
    {
        if (!source.Detected)
            return new(ProjectImportTone.Neutral, "No source detected", "This archive contains no source files that Source Analysis reads. Project documents can still be imported.");
        if (!sourceAnalysisAvailable)
            return new(ProjectImportTone.Partial, "Source detected", "Source Analysis is turned off, so no source snapshot will be created.");
        return new(ProjectImportTone.Available, "Source detected", $"{Count(source.SourceFiles, "source file")} — a new Source Analysis snapshot will be created.");
    }

    /// <summary>The source part after the import ran.</summary>
    public static ProjectImportSourceRow SourceResult(ProjectImportSourceResult source) => source.State switch
    {
        ProjectImportSourceState.NotDetected => new(ProjectImportTone.Neutral, "No source detected", "No source snapshot was created for this import. That is expected for a documents-only project."),
        ProjectImportSourceState.Created => new(source.SnapshotStatus == SourceAnalysisStatus.Ready ? ProjectImportTone.Available : ProjectImportTone.Partial,
            source.SnapshotStatus == SourceAnalysisStatus.Ready ? "Snapshot created" : "Snapshot created — partial coverage",
            "A new immutable Source Analysis snapshot was created from this archive. Created is not reviewed: run the source-based reviews next."),
        ProjectImportSourceState.Reused => new(source.SnapshotStatus == SourceAnalysisStatus.Ready ? ProjectImportTone.Available : ProjectImportTone.Partial,
            "Current snapshot reused", "The same archive is already the current Source Analysis snapshot, so it was not analyzed again."),
        ProjectImportSourceState.NotCreated => new(ProjectImportTone.Partial, "Snapshot not created", source.Message ?? "Source was detected, but no snapshot was created."),
        _ => new(ProjectImportTone.Partial, "Snapshot not created — retry available", source.Message ?? "Source analysis did not complete. No snapshot was created."),
    };

    /// <summary>
    /// The current imported project's source part, from its stored outcome. Every state is distinct: a snapshot that exists, no source in the
    /// archive, Source Analysis turned off, and a failed snapshot (retryable only while the archive is still staged). An unknown or empty
    /// stored state never claims a snapshot.
    /// </summary>
    public static ProjectImportCurrentSource CurrentSource(SddProjectImportRecord record, DateTimeOffset now)
    {
        var state = Enum.TryParse<ProjectImportSourceState>(record.SourceState, out var parsed) ? parsed : (ProjectImportSourceState?)null;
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
                ? new(ProjectImportTone.Partial, "Unavailable", "An active Target Environment is set but could not be loaded. Open Target Environments to select or repair it.")
                : new(ProjectImportTone.Neutral, "Not selected", "Required only for runtime reviews (Frontend, API and Integration Quality Review). Add one later without importing again.");
        var status = name is { Length: > 0 } ? $"Selected: {name}" : "Selected";
        var binding = project switch
        {
            null => "",
            { IsConfigured: true } => $" Project: {project.ProjectName}.",
            _ => " No Project is bound to it yet (Target Environment → Project).",
        };
        return new(ProjectImportTone.Neutral, status, "Runtime reviews use it. It does not own or change the source snapshot." + binding);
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

    public static string NameBasis(ProjectNameBasis basis) => basis == ProjectNameBasis.ArchiveRoot ? "from the archive's root folder" : "from the archive file name";

    public static string ShortFingerprint(string sha256) => sha256.Length > 12 ? sha256[..12] : sha256;

    public static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024):0.0} MB" : $"{Math.Max(1, bytes / 1024d):0} KB";

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
