using System.Text.RegularExpressions;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Api.Services.SourceAnalysis.Technology;
using BirkNext.Integrations;
using BirkNext.ProjectImport;
using BirkNext.Technology;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.ProjectImport;

/// <summary>A preview, or the archive rejection (nothing was staged or activated).</summary>
public sealed record ProjectImportPreviewResult(ProjectImportPreview? Preview, SourceArchiveValidationFailure? Failure);

/// <summary>
/// Project Import: one archive, uploaded and validated once, feeds two owners.
/// <list type="bullet">
/// <item>Preview validates the bytes through the one Source Analysis archive reader (<see cref="IqrSourceArchiveReader.ReadDetailed(string, byte[], bool, CancellationToken)"/>)
/// with document capture, stages the bytes and the validated workspace in memory and reports the documents and the source it found.</item>
/// <item>Commit creates the Source Analysis snapshot from that same staged workspace, stamped with the shared import provenance. The documents
/// are activated by the frontend in the Shared Artifact Repository, which it owns.</item>
/// </list>
/// Source Analysis keeps owning snapshot identity, currentness and evidence; this service never stores documents and never merges the two.
/// </summary>
public sealed partial class ProjectImportService(IqrSourceStore store, ProjectImportStagingStore staging, IReviewSourceEvidenceProvider sources, ILogger<ProjectImportService> logger,
    BirkNext.Api.Services.GitSources.IGitImportRecorder? gitImports = null, BirkNext.Api.Services.ImplementationGaps.ImplementationGapService? gaps = null,
    BirkNext.Api.Services.Specifications.SpecificationCatalogService? catalogs = null,
    BirkNext.Api.Services.SystemUnderstanding.SystemGuideService? guides = null, BirkNext.Api.Services.SourceAnalysis.SourceBaselineService? baselines = null,
    BirkNext.Api.Services.Specifications.SpecificationProcessingRouter? specificationRouter = null,
    BirkNext.Api.Services.TestPlanning.SourcePassageStore? passages = null, BirkNext.Api.Services.TestPlanning.DpiaSourceStore? dpia = null,
    BirkNext.Api.Services.TestPlanning.GraphQlExposureSourceStore? graphQlExposure = null)
{
    /// <summary>The import identity: derived from the exact archive bytes, so the same archive always has the same identity.</summary>
    public static string ImportIdFor(string sha256) => "import-" + sha256[..Math.Min(16, sha256.Length)];

    public ProjectImportPreviewResult Preview(string fileName, byte[] bytes, CancellationToken ct = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var validation = IqrSourceArchiveReader.ReadDetailed(fileName, bytes, captureDocuments: true, ct);
        if (!validation.IsValid) return new(null, validation.Failure);
        var validationMs = clock.ElapsedMilliseconds;
        var workspace = validation.Workspace!;
        var source = DetectSource(workspace);
        var sourceMs = clock.ElapsedMilliseconds - validationMs;
        // Document roles: the shared artifact classifier (the browser's own source, compiled here too) over the captured documents. It never
        // picks among several candidates of a role; the user chooses after the import, exactly as with browser classification.
        var discovery = BirkNext.Web.Services.SampleProjects.ArtifactDocumentDiscovery.Classify((workspace.DocumentFiles ?? [])
            .Select(d => new BirkNext.Web.Services.SampleProjects.ArtifactDocumentDiscovery.Candidate(d.Path, Path.GetFileName(d.Path), d.Content)));
        var classificationMs = clock.ElapsedMilliseconds - validationMs - sourceMs;
        var importId = ImportIdFor(workspace.Archive.Sha256);
        var staged = staging.Add(importId, fileName, bytes, workspace, source);
        var stagingMs = clock.ElapsedMilliseconds - validationMs - sourceMs - classificationMs;
        var (projectName, basis) = ProjectName(fileName, workspace);
        var documents = (workspace.DocumentFiles ?? [])
            .OrderBy(d => d.Path, StringComparer.Ordinal)
            .Select(d => new ProjectImportDocument(d.Path, Path.GetFileName(d.Path), System.Text.Encoding.UTF8.GetByteCount(d.Content), d.Content))
            .ToList();
        var skipped = (workspace.SkippedDocuments ?? []).Select(d => new ProjectImportSkippedDocument(d.Path, d.Reason)).ToList();
        var other = Math.Max(0, (workspace.AllPaths?.Count ?? 0) - documents.Count - skipped.Count - workspace.Files.Count
            - (workspace.ConfigurationFiles?.Count ?? 0) - (workspace.EvidenceFiles?.Count ?? 0) - source.UnsupportedSourceFiles);
        logger.LogInformation("Project import staged. Archive size {ArchiveBytes}; entries {EntryCount}; documents {Documents}; source detected {SourceDetected}; "
            + "validation {ValidationMs} ms; source detection {SourceMs} ms; classification {ClassificationMs} ms; staging {StagingMs} ms",
            bytes.Length, workspace.EntryCount, documents.Count, source.Detected, validationMs, sourceMs, classificationMs, stagingMs);
        return new(new ProjectImportPreview
        {
            StagingId = staged.StagingId,
            ImportId = importId,
            Archive = new(workspace.Archive.FileName, workspace.Archive.Sha256, bytes.Length, workspace.EntryCount, workspace.Archive.ContentSha256),
            ProjectName = projectName,
            ProjectNameBasis = basis,
            Documents = documents,
            SkippedDocuments = skipped,
            // Non-Markdown generated-documentation text (bounded by the reader's documentation limits); Markdown documents are already in Documents.
            GeneratedArtifactTexts = [.. (workspace.DocumentationCandidates ?? [])
                .Where(d => !BirkNext.Api.Services.SampleProjects.SampleProjectDocumentInventory.DocumentExtensions.Contains(Path.GetExtension(d.Path))
                    && BirkNext.Api.Services.SourceAnalysis.GeneratedDocumentation.GeneratedDocumentationDetector.IsDocumentFile(d.Path))
                .OrderBy(d => d.Path, StringComparer.Ordinal).Take(500)
                .Select(d => new ProjectImportDocument(d.Path, Path.GetFileName(d.Path), System.Text.Encoding.UTF8.GetByteCount(d.Content), d.Content))],
            Source = source,
            OtherFiles = other,
            StagedAt = staged.StagedAt,
            ExpiresAt = staged.ExpiresAt,
            Discovery = discovery,
            Timings = new(validationMs, sourceMs, classificationMs, stagingMs),
        }, null);
    }

    /// <summary>
    /// Creates (or reuses) the Source Analysis snapshot of a staged archive. Null when the staging expired or is unknown.
    /// A source snapshot needs no Target Environment: source evidence is not runtime evidence, and a target added, switched or deleted later
    /// uses the same snapshot. Once the source part is settled (created, reused, no source or Source Analysis turned off) the archive bytes are
    /// released and only the result is kept until expiry, so a repeated commit returns it; a genuine failure (analysis or save) keeps the bytes
    /// so the source part can be retried without choosing the archive again. Stages survive a backend restart (see ProjectImportStagingStore).
    /// </summary>
    public async Task<ProjectImportCommitResult?> CommitAsync(Guid stagingId, CancellationToken ct = default,
        Func<ProjectImportCommitEvent, Task>? reportProgress = null)
    {
        var staged = staging.Find(stagingId);
        if (staged is null) return null;
        await ReportAsync("Preparing the staged project", "Checking the staged archive and serializing this import.");
        await staged.Gate.WaitAsync(ct);
        try
        {
            // Idempotent: a repeated commit of a settled stage (double click, client retry after a lost response, after a restart) returns the
            // same result and never analyses the archive again.
            if (staged.Committed is { } settledBefore) return settledBefore;
            var provenance = new ProjectImportProvenance
            {
                ImportId = staged.ImportId, ArchiveFileName = staged.Workspace.Archive.FileName, ArchiveSha256 = staged.Workspace.Archive.Sha256,
                ImportedAt = staging.Now, Git = staging.GitRevisionOf(stagingId),
            };
            var declared = staged.Application is { } choice ? await DeclaredIdentityAsync(staged, choice, ct) : null;
            var source = await SourceAsync(staged, provenance, ct, reportProgress, declared);
            var application = await ApplicationOutcomeAsync(staged, source, declared, ct);
            // A Git import is recorded on its repository links (revision → snapshot) once the source part is settled; a ZIP import has no revision.
            if (provenance.Git is { } git && !source.CanRetry) gitImports?.Record(git, source.SnapshotId, provenance.ImportId);
            var settled = !source.CanRetry;
            var gapEvaluationId = settled ? await ImplementationGapsAsync(staged, source, ct) : null;
            var specification = await SpecificationCatalogAsync(staged, source, ct, application?.ApplicationKey);
            CaptureDpia(staged);
            CaptureGraphQlExposure(staged);
            if (settled && source.SnapshotId is { } sourceSnapshotId && guides is not null)
            {
                // System Understanding generation is a durable job (2026-11-23): the snapshot and the captured specification are saved first; the job
                // only records what to generate, so the import stays fast and a failed generation is visible and retryable in System Understanding.
                try
                {
                    var snapshot = await store.FindSourceAnalysisAsync(sourceSnapshotId, ct);
                    if (snapshot is not null) await guides.EnqueueGenerationAsync(snapshot, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    logger.LogError("System Understanding generation could not be scheduled after source import {ImportId}. Exception type {ExceptionType}", staged.ImportId, ex.GetType().Name);
                }
            }
            var result = new ProjectImportCommitResult
            {
                StagingId = stagingId, Provenance = provenance, Source = source, StagedUntil = settled ? null : staged.ExpiresAt, ImplementationGapEvaluationId = gapEvaluationId,
                Application = application, Specification = specification,
            };
            if (settled) staging.MarkCommitted(staged, result);
            return result;
        }
        finally { staged.Gate.Release(); }

        Task ReportAsync(string stage, string detail) => reportProgress is null ? Task.CompletedTask : reportProgress(new ProjectImportCommitEvent
        {
            Kind = ProjectImportCommitEventKind.Progress, Stage = stage, Detail = detail,
        });
    }

    public bool Discard(Guid stagingId) => staging.Remove(stagingId);

    /// <summary>The server-held requirement catalog of this import's specification files, captured while the document text is in memory (the text
    /// itself is not kept: requirement id, file, wording and hashes are). Idempotent per content; never fails the import.</summary>
    /// <summary>
    /// 2026-12-06: the import's DPIA and risk documents (DPIA source JSON, DPIA reviews, ROS/risk analyses), read from the archive while it is in
    /// memory and kept for the DPIA explorer. An import without any keeps an empty list (the explorer then says so). Never fails the import.
    /// </summary>
    /// <summary>2026-12-09 (US 52854 step 3): the GraphQL exposure source check, read while the archive is in memory (it is not kept).</summary>
    private void CaptureGraphQlExposure(StagedProjectImport staged)
    {
        if (graphQlExposure is null || staged.Workspace is not { } workspace) return;
        try
        {
            var result = BirkNext.Api.Services.TestPlanning.GraphQlExposureSourceCheck.Read(staged.ImportId, staged.FileName,
                BirkNext.Api.Services.TestPlanning.DpiaSourceReader.FilesOf(workspace), DateTimeOffset.UtcNow);
            graphQlExposure.Save(BirkNext.Api.Services.Specifications.SpecificationCatalogService.ProjectKeyOf(staged.ImportId), result);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            logger.LogWarning(e, "The GraphQL exposure source check of import {ImportId} could not be kept.", staged.ImportId);
        }
    }

    private void CaptureDpia(StagedProjectImport staged)
    {
        if (dpia is null || staged.Workspace is not { } workspace) return;
        try
        {
            dpia.Save(new BirkNext.TestPlanning.DpiaProjectSources(BirkNext.Api.Services.Specifications.SpecificationCatalogService.ProjectKeyOf(staged.ImportId),
                DateTimeOffset.UtcNow, BirkNext.Api.Services.TestPlanning.DpiaSourceReader.FromWorkspace(workspace)));   // the canonical reader's files: the archive is not opened again
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogWarning(e, "DPIA documents of import {ImportId} could not be kept; the DPIA explorer shows none until the next import.", staged.ImportId);
        }
    }

    private async Task<ProjectImportSpecificationOutcome?> SpecificationCatalogAsync(StagedProjectImport staged, ProjectImportSourceResult source, CancellationToken ct, string? applicationKey = null)
    {
        if (catalogs is null || staged.Workspace.DocumentFiles is not { Count: > 0 } documents) return null;
        // 2026-12-06: the passages testplans follow besides acceptance scenarios — every spec.md's success criteria and the sections of the documents
        // seeded plans name (a DPIA review) — kept while the text is in memory (the text itself is not kept). Never fails the import.
        if (passages is not null)
            try
            {
                var captured = BirkNext.Api.Services.TestPlanning.SourcePassageReader.Capture(documents.Select(d => (d.Path, d.Content)),
                    BirkNext.Api.Services.TestPlanning.SourcePassageReader.TrackedDocuments(BirkNext.Api.Services.TestPlanning.PermanentTestPlans.All));
                passages.Save(new BirkNext.Api.Services.TestPlanning.ProjectPassages(
                    BirkNext.Api.Services.Specifications.SpecificationCatalogService.ProjectKeyOf(staged.ImportId), DateTimeOffset.UtcNow, captured));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                logger.LogWarning(e, "Source passages of import {ImportId} could not be kept; success criteria are «not compared» until the next import.", staged.ImportId);
            }
        try
        {
            if (specificationRouter is null)
            {
                await catalogs.CaptureAsync(staged.ImportId, staged.Workspace.Archive.Sha256, source.SnapshotId,
                    documents.Select(d => new BirkNext.Api.Services.Specifications.SpecificationCatalogService.Document(d.Path, d.Content)), ct);
                return null;
            }
            // The import's format (2026-12-01: chosen at import, else the application's stored format, else detected) decides the route. Spec Kit
            // receives exactly the arguments above.
            var routingKey = applicationKey ?? RoutingApplicationKey(staged);
            var (format, remember) = ResolvedFormat(staged, routingKey);
            var outcome = await specificationRouter.CaptureAsync(new BirkNext.Api.Services.Specifications.SpecificationRouteRequest(
                routingKey, staged.ImportId, staged.Workspace.Archive.Sha256, source.SnapshotId,
                [.. documents.Select(d => new BirkNext.Api.Services.Specifications.SpecificationCatalogService.Document(d.Path, d.Content))],
                [.. (staged.Workspace.ConfigurationFiles ?? []).Select(d => new BirkNext.Api.Services.Specifications.SpecificationCatalogService.Document(d.Path, d.Content))],
                staged.Workspace.AllPaths, format), ct);
            // The format the import was read as becomes the application's format (a detected one only when it was read without a problem).
            string? recorded = null;
            if (remember && format is { } f && routingKey is { Length: > 0 } key && (outcome.Problem is null || staged.Format is not null)
                && specificationRouter.StoredFormat(key) != f)
            {
                RememberFormat(staged, key, f);
                recorded = specificationRouter.StoredFormat(key) == f ? BirkNext.Specifications.SpecificationFormatMarker.Label(f) : null;
            }
            if (outcome.Problem is not null)
                logger.LogWarning("The specification route {Format} captured no catalog for a project import. Code {Code}", outcome.Format, outcome.ProblemCode);
            return new(BirkNext.Specifications.SpecificationFormatMarker.Label(outcome.Format), outcome.Catalog?.Requirements.Count, outcome.ProblemCode, outcome.Problem)
                { FormatRecorded = recorded };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError("The specification catalog could not be captured for a project import. Exception type {ExceptionType}", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>The application an import without a source snapshot belongs to: the tester's «new version of» choice, else the archive's own identity.</summary>
    private static string? RoutingApplicationKey(StagedProjectImport staged)
    {
        if (staged.Application is { Mode: ProjectImportApplicationMode.NewVersion, ApplicationKey: { Length: > 0 } chosen }) return chosen;
        try { return BirkNext.Api.Services.DependencyReview.SourceDependencyEvidenceExtractor.Identity(staged.FileName, staged.Bytes).Key; }
        catch (Exception) { return null; }
    }

    /// <summary>Implementation-gap evaluation of this import's SDD documents against its snapshot, while the document text is still in memory (only the
    /// extracted inputs are stored). Runs only when the archive holds a tasks document; never fails the import.</summary>
    private async Task<Guid?> ImplementationGapsAsync(StagedProjectImport staged, ProjectImportSourceResult source, CancellationToken ct)
    {
        // OpenSpec (2026-12-01, G12): the extractor reads Spec Kit documents by file name, so an OpenSpec change's tasks.md and its delta or archived
        // spec.md were read as Spec Kit features. Documents in an openspec/ tree are left out (and said); Spec Kit documents are evaluated as before.
        var all = staged.Workspace.DocumentFiles ?? [];
        var openSpec = all.Where(d => BirkNext.TestPlanning.ModuleStructure.IsOpenSpecPath(d.Path)).ToList();
        var documents = all.Where(d => !BirkNext.TestPlanning.ModuleStructure.IsOpenSpecPath(d.Path)).ToList();
        if (gaps is null || !documents.Any(d => Path.GetFileName(d.Path).Equals("tasks.md", StringComparison.OrdinalIgnoreCase))) return null;
        try
        {
            var skipped = (staged.Workspace.SkippedDocuments ?? []).Select(s => $"{s.Path} ({s.Reason})").ToList();
            if (openSpec.Count > 0)
                skipped.Add($"{openSpec.Count} OpenSpec-dokument(er) under openspec/ (OpenSpec: ikke vurdert av implementasjonsgap-analysen, som leser Spec Kit-dokumenter)");
            var evaluation = await gaps.EvaluateDocumentsAsync(BirkNext.Api.Services.ImplementationGaps.ImplementationGapService.ImportScope(staged.ImportId), staged.ImportId,
                documents.Select(d => new BirkNext.Api.Services.ImplementationGaps.ImplementationGapExtractor.Document(d.Path, d.Content)),
                skipped, source.SnapshotId, ct);
            return evaluation.Id;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError("Implementation-gap evaluation failed for a project import. Exception type {ExceptionType}", ex.GetType().Name);
            return null;
        }
    }

    private async Task<ProjectImportSourceResult> SourceAsync(StagedProjectImport staged, ProjectImportProvenance provenance, CancellationToken ct,
        Func<ProjectImportCommitEvent, Task>? reportProgress, SourceRepositoryIdentity? declared = null)
    {
        var detection = staged.Source;
        if (!detection.Detected)
            return new ProjectImportSourceResult { State = ProjectImportSourceState.NotDetected, Technologies = detection.Technologies };
        if (!sources.SourceAnalysisEnabled)
            return NotCreated(detection, "SOURCE_ANALYSIS_DISABLED", "Source Analysis is turned off in Feature Visibility, so no source snapshot was created.", canRetry: false);
        // Idempotent re-import: the same archive bytes that are already the workspace's current Source Analysis snapshot are reused, not
        // analysed again. Any other case inserts a new immutable snapshot, which becomes current (history is never rewritten). Whether a
        // Target Environment is selected changes neither the archive identity nor this decision.
        await ReportAsync("Checking for an existing source snapshot", "Looking for this archive's current immutable Source Analysis snapshot.");
        var current = (await store.ListSourceAnalysisAsync(1, ct)).FirstOrDefault();
        // A declared application identity different from the current snapshot's needs its own snapshot (snapshots are immutable).
        if (current?.ProjectImport is { } previous && previous.ImportId == staged.ImportId && current.Archive.Sha256 == staged.Workspace.Archive.Sha256
            && (declared is null || SourceBaselineServiceKey(current) == declared.Key))
            return Snapshot(ProjectImportSourceState.Reused, current);

        try
        {
            var snapshot = await store.AnalyzeValidatedAsync(null, IqrSourceStore.SourceAnalysisOwner, staged.FileName, staged.Bytes, staged.Workspace, ct, provenance, reportProgress, declared);
            return Snapshot(ProjectImportSourceState.Created, snapshot);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (SourceSnapshotPersistenceException failure)
        {
            return Failed(detection, "SOURCE_SNAPSHOT_SAVE_FAILED", $"The source snapshot could not be saved. {failure.Reason}");
        }
        catch (Exception ex)
        {
            logger.LogError("Project import source analysis failed. Code {Code}; archive size {ArchiveBytes}; exception type {ExceptionType}",
                "SOURCE_ANALYSIS_FAILED", staged.Bytes.Length, ex.GetType().Name);
            return Failed(detection, "SOURCE_ANALYSIS_FAILED", "The archive passed validation, but source analysis could not complete. No snapshot was created; retry without choosing the archive again.");
        }

        Task ReportAsync(string stage, string detail) => reportProgress is null ? Task.CompletedTask : reportProgress(new ProjectImportCommitEvent
        {
            Kind = ProjectImportCommitEventKind.Progress, Stage = stage, Detail = detail,
        });
    }

    private static ProjectImportSourceResult Snapshot(ProjectImportSourceState state, IqrSourceSnapshot snapshot) => new()
    {
        State = state, SnapshotId = snapshot.Id, SnapshotStatus = snapshot.Status, AnalyzedAt = snapshot.AnalyzedAt,
        FilesAnalyzed = snapshot.Archive.FilesAnalyzed,
        Technologies = snapshot.TechnologyCoverage is { } coverage ? Technologies(coverage) : [],
        Limitations = snapshot.TechnologyCoverage?.Limitations.Take(10).ToList() ?? [],
        GeneratedDocuments = snapshot.GeneratedDocumentation is { } generated
            ? [.. generated.Documents.Where(d => d.Origin == BirkNext.GeneratedDocumentation.DocumentationOrigin.Generated)
                .Select(d => new ProjectImportGeneratedDocument(d.SafeRelativePath, d.ModuleId, generated.Modules.FirstOrDefault(m => m.ModuleId == d.ModuleId)?.RootPath ?? "",
                    d.DocumentKind, d.ContentFingerprint, d.Provenance.GeneratorName))]
            : null,
    };

    private static ProjectImportSourceResult NotCreated(ProjectImportSourceDetection detection, string code, string message, bool canRetry) => new()
    {
        State = ProjectImportSourceState.NotCreated, Technologies = detection.Technologies, Code = code, Message = message, CanRetry = canRetry,
    };

    private static ProjectImportSourceResult Failed(ProjectImportSourceDetection detection, string code, string message) => new()
    {
        State = ProjectImportSourceState.Failed, Technologies = detection.Technologies, Code = code, Message = message, CanRetry = true,
    };

    /// <summary>
    /// Source = what Source Analysis reads: code and project files, dependency manifests, pipelines, infrastructure as code and contracts
    /// (path inventory and project markers only — the analysis itself runs at commit). JSON/YAML configuration alone, scripts and documents
    /// are not source, so a documents-only archive is "no source", never a failure.
    /// </summary>
    public static ProjectImportSourceDetection DetectSource(IqrSourceArchiveReader.Workspace workspace)
    {
        var coverage = TechnologyInventory.Detect(workspace);
        var sourceAreas = coverage.Technologies.Where(t => t.Area is TechnologyArea.Language or TechnologyArea.Dependency or TechnologyArea.Pipeline or TechnologyArea.Contract).ToList();
        var detected = workspace.Files.Count > 0 || (workspace.EvidenceFiles?.Count ?? 0) > 0 || sourceAreas.Count > 0;
        return new ProjectImportSourceDetection
        {
            Detected = detected,
            SourceFiles = workspace.Files.Count + (workspace.EvidenceFiles?.Count ?? 0) + coverage.UnsupportedSourceFiles,
            UnsupportedSourceFiles = coverage.UnsupportedSourceFiles,
            Technologies = detected ? Technologies(coverage) : [],
            Limitations = detected ? workspace.Limitations.Where(l => l.StartsWith("Not analyzed", StringComparison.Ordinal) || l.StartsWith("Nested", StringComparison.Ordinal)).Take(10).ToList() : [],
        };
    }

    private static List<ProjectImportTechnology> Technologies(SourceTechnologyCoverage coverage) =>
        coverage.Technologies
            .OrderBy(t => t.Area).ThenByDescending(t => t.Files).ThenBy(t => t.TechnologyId, StringComparer.Ordinal)
            .Select(t => new ProjectImportTechnology(t.TechnologyId, t.DisplayName, t.Area.ToString(),
                TechnologySupportRegistry.Find(t.TechnologyId) is { } d && TechnologySupportRegistry.IsSupported(d.SourceAnalysis), t.Files))
            .ToList();

    /// <summary>
    /// The project display name: the archive's single root folder when every entry is under one, else the archive file name without
    /// ".zip" and without a browser duplicate-download suffix such as " (2)". Never a hardcoded project name.
    /// </summary>
    public static (string Name, ProjectNameBasis Basis) ProjectName(string fileName, IqrSourceArchiveReader.Workspace workspace)
    {
        var paths = workspace.AllPaths ?? [];
        var roots = paths.Select(p => p.Split('/')).Where(s => s.Length > 1).Select(s => s[0]).Distinct(StringComparer.Ordinal).Take(2).ToList();
        if (paths.Count > 0 && roots.Count == 1 && paths.All(p => p.Contains('/')))
            return (IqrSourceArchiveReader.SafeLabel(roots[0]), ProjectNameBasis.ArchiveRoot);
        var name = Path.GetFileNameWithoutExtension(Path.GetFileName(fileName.Replace('\\', '/')));
        name = Regex.Replace(name, @"(\s*\(\d+\))+$", "").Trim();
        return (IqrSourceArchiveReader.SafeLabel(name.Length == 0 ? "Imported project" : name), ProjectNameBasis.ArchiveFileName);
    }
}
