using BirkNext.Integrations;
using BirkNext.ProjectImport;
using BirkNext.Web.Models;
using BirkNext.Web.Services.Explorers;
using BirkNext.Web.Services.SampleProjects;

namespace BirkNext.Web.Services.ProjectImport;

/// <summary>The documents of one preview, classified by the generic artifact discovery. Nothing here is activated.</summary>
public sealed record ProjectImportArtifactDiscovery(
    IReadOnlyList<DiscoveredDocument> Documents,
    IReadOnlyList<SampleRoleSummary> Roles,
    IReadOnlyList<ProjectImportSkippedDocument> Skipped)
{
    public IReadOnlyList<SampleRoleSummary> DetectedRoles => Roles.Where(r => r.State != SampleRoleState.NotFound).ToList();
    /// <summary>Roles with two documents in the same artifact pack (or both shared in one module). Documents in sibling packs are not ambiguous.</summary>
    public IReadOnlyList<SampleRoleSummary> AmbiguousRoles
    {
        get
        {
            var roots = ArtifactModules.RootsOf(ArtifactDocuments.Select(d => d.RelativePath));
            return Roles.Where(r => r.State == SampleRoleState.Multiple && ArtifactPacks.AmbiguousWithinPack(r.Documents.Select(d => d.RelativePath), roots, r.Role)).ToList();
        }
    }
    public IReadOnlyList<DiscoveredDocument> NeedsReview => Documents.Where(d => d.Status == ArtifactDiscoveryStatus.NeedsReview).ToList();
    public IReadOnlyList<DiscoveredDocument> Unclassified => Documents.Where(d => d.Status is ArtifactDiscoveryStatus.Unclassified or ArtifactDiscoveryStatus.ParseError).ToList();
    /// <summary>Documents that become artifact revisions: every detected document (a role with several keeps all of them, none selected).</summary>
    public IReadOnlyList<DiscoveredDocument> ArtifactDocuments => Roles.SelectMany(r => r.Documents).ToList();
    public bool HasArtifacts => ArtifactDocuments.Count > 0;

    public static ProjectImportArtifactDiscovery From(ProjectImportPreview preview) =>
        FromAsync(preview, progress: null, yieldEvery: 0).GetAwaiter().GetResult();

    /// <summary>
    /// The preview's document roles. The backend classifies with the same classifier (its source is compiled into both projects), so its
    /// result is used as is; only a preview without it (an older backend) is classified here, reporting progress.
    /// </summary>
    public static async Task<ProjectImportArtifactDiscovery> FromAsync(ProjectImportPreview preview, IProgress<(int Done, int Total)>? progress,
        int yieldEvery = 8, CancellationToken cancellationToken = default)
    {
        var documents = ServerDiscovery(preview) ?? await ArtifactDocumentDiscovery.ClassifyAsync(preview.Documents.Select(d =>
            new ArtifactDocumentDiscovery.Candidate(d.RelativePath, d.FileName, d.Content)), progress, yieldEvery, cancellationToken);
        return new(documents, ArtifactDocumentDiscovery.Roles(documents, _ => null), preview.SkippedDocuments);
    }

    /// <summary>The backend's classification when it covers exactly the preview's documents; otherwise null (classify here instead).</summary>
    public static List<DiscoveredDocument>? ServerDiscovery(ProjectImportPreview preview) =>
        preview.Discovery is { } server && server.Select(d => d.RelativePath).Order(StringComparer.Ordinal)
            .SequenceEqual(preview.Documents.Select(d => d.RelativePath).Order(StringComparer.Ordinal), StringComparer.Ordinal)
            ? server.OrderBy(d => d.RelativePath, StringComparer.Ordinal).ToList()
            : null;
}

/// <summary>
/// Activates a Project Import in the Shared Artifact Repository. Detected documents become artifact revisions in the import's own scope
/// (<see cref="ProjectImportScope"/>), with origin <c>ProjectImport</c> and the import id as provenance; a role with one document is selected,
/// a role with several waits for the user's choice. The import becomes the current project, replacing a selected Sample Project; the
/// manual workspace's documents and earlier imports stay in the repository as history and are not shown with this import.
/// Source Analysis owns the snapshot; this records only its id as shared provenance.
/// </summary>
public sealed class ProjectImportActivation(WorkspaceArtifactRepository repository, IWorkspaceUpdateCoordinator? updates = null)
{
    public const string Origin = "ProjectImport";

    /// <summary>Every import recorded in this workspace (history), the current one included.</summary>
    public IReadOnlyList<SddProjectImportRecord> Imports => repository.SddLifecycle.ProjectImports;

    /// <summary>The workspace's lifecycle state (applications and their import records).</summary>
    public SddLifecycleState Lifecycle => repository.SddLifecycle;

    public SddProjectImportRecord? Current =>
        repository.SddLifecycle.CurrentProjectImportId is { } id ? repository.SddLifecycle.ProjectImports.FirstOrDefault(i => i.ImportId == id) : null;

    /// <param name="makeCurrent">False when the user selected another project while the import ran: the import is recorded with its documents
    /// (history, "Use as current project") and the user's selection stays.</param>
    /// <param name="target">The logical application the package is evidence for: the current one (default) or a new one. The package never
    /// replaces the application; <see cref="SettleDocuments"/> decides afterwards whose documents are shown.</param>
    public SddProjectImportRecord Activate(ProjectImportPreview preview, ProjectImportArtifactDiscovery discovery, ProjectImportCommitResult? commit, bool makeCurrent = true,
        ImportTarget target = ImportTarget.CurrentApplication, string? targetApplicationId = null, string? newProjectName = null)
    {
        var lifecycle = repository.SddLifecycle;
        // A selected Sample Project is replaced by the imported project (one current project).
        if (makeCurrent) repository.ProjectName = null;
        var record = lifecycle.ProjectImports.FirstOrDefault(i => i.ImportId == preview.ImportId);
        if (record is null) lifecycle.ProjectImports.Add(record = new SddProjectImportRecord { ImportId = preview.ImportId });
        // Importing the same bytes again reuses this record: keep what the earlier import produced before the operational fields move on.
        else if (record.History.Count == 0 && record.SourceSnapshotId is not null) AppendHistory(record, contentFingerprint: null);
        record.ProjectName = preview.ProjectName;
        record.ProjectNameBasis = preview.ProjectNameBasis.ToString();
        record.ArchiveFileName = preview.Archive.FileName;
        record.ArchiveSha256 = preview.Archive.Sha256;
        record.ArchiveSizeBytes = preview.Archive.SizeBytes;
        record.ImportedAt = commit?.Provenance.ImportedAt ?? DateTimeOffset.UtcNow;
        record.Git = commit?.Provenance.Git ?? record.Git;
        record.DetectedRoles = discovery.Roles.Where(r => r.State == SampleRoleState.Detected).Select(r => r.Role.ToString()).ToList();
        record.AmbiguousRoles = discovery.AmbiguousRoles.Select(r => r.Role.ToString()).ToList();
        record.ArtifactDocumentCount = discovery.ArtifactDocuments.Count;
        ApplySource(record, commit?.Source, preview.Source.Detected, commit?.StagingId, commit?.StagedUntil);
        AppendHistory(record, preview.Archive.ContentSha256);
        RecordGeneratedSet(preview.ImportId, commit?.Source, [.. preview.Documents, .. preview.GeneratedArtifactTexts]);
        var applicationBefore = lifecycle.CurrentApplicationId;
        var existing = lifecycle.Applications.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        var assigned = ApplicationContexts.Assign(lifecycle, record, target, record.ImportedAt, targetApplicationId);
        // V4 round 6: the explicit relation to the source line's earlier imports (new version / supplementary); unknown without an explicit choice.
        ImportVersioning.Record(lifecycle, record, commit?.Application, joinedExistingProject: existing.Contains(assigned.Id));
        // The name the tester typed in the preview names the project this import creates (never an existing project, never the package).
        if (newProjectName is { Length: > 0 } && !existing.Contains(assigned.Id)
            && !string.Equals(newProjectName.Trim(), assigned.Name, StringComparison.Ordinal))
            ApplicationContexts.Rename(lifecycle, assigned.Id, newProjectName);
        if (!makeCurrent && applicationBefore is not null) lifecycle.CurrentApplicationId = applicationBefore;

        if (makeCurrent) lifecycle.CurrentProjectImportId = preview.ImportId;
        var scope = ProjectImportScope.For(preview.ImportId)!;
        foreach (var role in discovery.Roles)
        {
            foreach (var document in role.Documents)
            {
                var content = preview.Documents.First(d => d.RelativePath == document.RelativePath).Content;
                // The archive-relative path is the document identity within the import (two spec.md in different folders stay two documents).
                repository.AddArtifactRevision(role.Role, ArtifactDocumentDiscovery.Normalize(content), document.RelativePath, document.RelativePath,
                    scope, Origin, select: role.State == SampleRoleState.Detected, projectImportId: preview.ImportId);
            }
        }
        // Supporting documentation (quickstart, contracts, decisions …) of the feature packs, and documents they explicitly reference: kept with
        // the same provenance so reviews can read them. Never selected, never a role, never authoritative.
        string? Text(string path) => preview.Documents.FirstOrDefault(d => d.RelativePath == path)?.Content;
        foreach (var document in SupportingDocuments.Retained(discovery.Documents, Text))
            repository.AddArtifactRevision(WorkspaceArtifactType.SupportingDocument, ArtifactDocumentDiscovery.Normalize(Text(document.RelativePath)!),
                document.RelativePath, document.RelativePath, scope, Origin, select: false, projectImportId: preview.ImportId);
        // Session artifacts follow the import's scope only: roles the import does not provide (or has to choose) are not carried over.
        repository.RefreshSessionArtifacts();
        updates?.NotifyMutation();
        repository.NotifyArtifactsChanged();
        return record;
    }

    /// <summary>Records the source outcome of a retried commit on the current import (the documents are unchanged).</summary>
    public void UpdateSource(string importId, ProjectImportSourceResult source, Guid? stagingId = null, DateTimeOffset? stagedUntil = null)
    {
        if (repository.SddLifecycle.ProjectImports.FirstOrDefault(i => i.ImportId == importId) is not { } record) return;
        ApplySource(record, source, sourceDetected: true, stagingId ?? record.SourceStagingId, stagedUntil);
        AppendHistory(record, record.History.LastOrDefault()?.ContentFingerprint);
        RecordGeneratedSet(importId, source, documents: null);
        updates?.NotifyMutation();
        repository.NotifyArtifactsChanged();
    }

    /// <summary>
    /// Makes an earlier import the current project again, from what the repository already holds: its revisions (with their selections) in its
    /// own scope and its recorded source snapshot id. Nothing is uploaded, re-imported or re-analyzed, no Source Analysis snapshot is created, and
    /// IQR evidence bindings are not touched (they are per target environment, owned by Integration Quality Review). False for an unknown import.
    /// </summary>
    public bool UseAsCurrent(string importId)
    {
        var lifecycle = repository.SddLifecycle;
        if (lifecycle.ProjectImports.All(i => i.ImportId != importId)) return false;
        if (lifecycle.CurrentProjectImportId == importId) return true;
        // A selected Sample Project is replaced by the imported project (one current project).
        repository.ProjectName = null;
        lifecycle.CurrentProjectImportId = importId;
        // Showing a package's documents works on that package's application (never moves the package to another application).
        if (lifecycle.ProjectImports.First(i => i.ImportId == importId).ApplicationId is { } application) lifecycle.CurrentApplicationId = application;
        repository.RefreshSessionArtifacts();
        updates?.NotifyMutation();
        repository.NotifyArtifactsChanged();
        return true;
    }

    /// <summary>Leaves the imported project: the workspace returns to the manual workspace. The import's revisions stay as history.</summary>
    public void Close()
    {
        if (repository.SddLifecycle.CurrentProjectImportId is null) return;
        repository.SddLifecycle.CurrentProjectImportId = null;
        repository.RefreshSessionArtifacts();
        updates?.NotifyMutation();
        repository.NotifyArtifactsChanged();
    }

    /// <summary>The logical application the workspace works on (null before any import).</summary>
    public SddApplicationContext? CurrentApplication => ApplicationContexts.Current(repository.SddLifecycle);

    /// <summary>
    /// After an import (and once the backend's source setup classifies its packages): refreshes derived application names and shows the
    /// application's primary documents — the primary application source's, never a supporting package's just because it was imported last.
    /// Only when the imported package's application is the current one. Returns true when the shown package changed.
    /// </summary>
    public bool SettleDocuments(string importId, SourceSetupView? setup)
    {
        var lifecycle = repository.SddLifecycle;
        var renamed = ApplicationContexts.Reconcile(lifecycle, setup);
        if (lifecycle.ProjectImports.FirstOrDefault(i => i.ImportId == importId) is not { ApplicationId: { } application }
            || lifecycle.CurrentApplicationId != application || lifecycle.CurrentProjectImportId is null || !string.IsNullOrWhiteSpace(repository.ProjectName))
        {
            if (renamed) updates?.NotifyMutation();
            return false;
        }
        var shown = ApplicationContexts.DocumentImport(lifecycle, application, setup, lifecycle.CurrentProjectImportId);
        if (shown is null || shown == lifecycle.CurrentProjectImportId)
        {
            if (renamed) updates?.NotifyMutation();
            return false;
        }
        lifecycle.CurrentProjectImportId = shown;
        repository.RefreshSessionArtifacts();
        updates?.NotifyMutation();
        repository.NotifyArtifactsChanged();
        return true;
    }

    /// <summary>Works on another logical application: shows its primary documents. No upload, analysis or binding change.</summary>
    public bool UseApplication(string applicationId, SourceSetupView? setup)
    {
        var lifecycle = repository.SddLifecycle;
        if (ApplicationContexts.Find(lifecycle, applicationId) is null) return false;
        var newest = ApplicationContexts.Imports(lifecycle, applicationId).LastOrDefault()?.ImportId;
        if (ApplicationContexts.DocumentImport(lifecycle, applicationId, setup, newest) is not { } shown) return false;
        UseAsCurrent(shown);
        lifecycle.CurrentApplicationId = applicationId;
        return true;
    }

    public const int MaxGeneratedDocumentBytes = 512 * 1024;

    /// <summary>Generated artifacts whose text is kept: Markdown and the structured text formats the Explorer reads (OpenAPI YAML/JSON, GraphQL SDL).</summary>
    public static bool CapturableGenerated(string path) => DocumentationDrift.IsMarkdown(path)
        || System.IO.Path.GetExtension(path).ToLowerInvariant() is ".yaml" or ".yml" or ".json" or ".graphql" or ".graphqls" or ".gql";

    /// <summary>
    /// The import's Generated Documentation Set, derived from the same import (no separate autodoc import): references to the generated
    /// documents the import's source snapshot identified, linked to the import and the snapshot. Markdown text the import carried is kept once
    /// per fingerprint so later imports can be compared with it; the snapshot keeps fingerprints only. Without a snapshot the set is
    /// NotEvaluated; with one that holds no generated documents it is NotPresent — never an earlier import's set.
    /// </summary>
    private void RecordGeneratedSet(string importId, ProjectImportSourceResult? source, IReadOnlyList<ProjectImportDocument>? documents)
    {
        var lifecycle = repository.SddLifecycle;
        var setId = DocumentationDrift.SetIdFor(importId);
        var set = lifecycle.GeneratedDocumentationSets.FirstOrDefault(s => s.SetId == setId);
        if (set is null) lifecycle.GeneratedDocumentationSets.Add(set = new SddGeneratedDocumentationSet { SetId = setId, ProjectImportId = importId });
        set.SourceSnapshotId = source?.SnapshotId;
        set.State = source?.SnapshotId is null || source.GeneratedDocuments is null ? "NotEvaluated" : source.GeneratedDocuments.Count == 0 ? "NotPresent" : "Present";
        var previous = set.Artifacts.ToDictionary(a => a.RelativePath, StringComparer.Ordinal);
        set.Artifacts = [.. (source?.GeneratedDocuments ?? []).Select(d =>
        {
            var text = documents?.FirstOrDefault(p => string.Equals(p.RelativePath, d.RelativePath, StringComparison.Ordinal))?.Content;
            var captured = text is not null && CapturableGenerated(d.RelativePath) && System.Text.Encoding.UTF8.GetByteCount(text) <= MaxGeneratedDocumentBytes;
            if (captured) lifecycle.GeneratedDocumentContents[d.Fingerprint] = text!;
            return new SddGeneratedDocumentArtifact
            {
                ModuleId = d.ModuleId, ModuleRoot = d.ModuleRoot, RelativePath = d.RelativePath, Kind = d.Kind.ToString(), Fingerprint = d.Fingerprint, Generator = d.Generator,
                ContentCaptured = captured || previous.TryGetValue(d.RelativePath, out var known) && known.Fingerprint == d.Fingerprint && known.ContentCaptured,
            };
        })];
    }

    /// <summary>Appends the record's current import facts to its immutable history, unless the newest entry already describes the same snapshot
    /// (a retry that completes a pending source part, or the same snapshot reused). Earlier entries are never changed.</summary>
    public static void AppendHistory(SddProjectImportRecord record, string? contentFingerprint)
    {
        var last = record.History.LastOrDefault();
        if (last is not null && last.SourceSnapshotId == record.SourceSnapshotId && last.SourceSnapshotId is not null) return;
        if (last is not null && last.SourceSnapshotId is null && last.ImportedAt == record.ImportedAt && record.SourceSnapshotId is null) return;
        record.History.Add(new SddProjectImportEvent
        {
            ImportedAt = record.ImportedAt, ArchiveFileName = record.ArchiveFileName, ArchiveSha256 = record.ArchiveSha256, ContentFingerprint = contentFingerprint,
            SourceState = record.SourceState, SourceSnapshotId = record.SourceSnapshotId, SourceAnalyzedAt = record.SourceAnalyzedAt,
        });
    }

    private static void ApplySource(SddProjectImportRecord record, ProjectImportSourceResult? source, bool sourceDetected, Guid? stagingId, DateTimeOffset? stagedUntil)
    {
        record.SourceState = (source?.State ?? (sourceDetected ? ProjectImportSourceState.NotCreated : ProjectImportSourceState.NotDetected)).ToString();
        record.SourceSnapshotId = source?.SnapshotId;
        record.SourceAnalyzedAt = source?.AnalyzedAt;
        record.SourceMessage = source?.SnapshotId is null ? source?.Message : null;
        // Only a recoverable source part keeps a reference to its staged archive; a settled import has nothing to retry.
        var retryable = source is { CanRetry: true, SnapshotId: null };
        record.SourceStagingId = retryable ? stagingId : null;
        record.SourceStagedUntil = retryable ? stagedUntil : null;
    }
}
