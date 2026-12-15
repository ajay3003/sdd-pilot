using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BirkNext.Api.Services.Integrations.SourceEvidence;

public sealed class InvalidSourceSelectionException(string message) : Exception(message);

/// <summary>
/// The database refused a source snapshot. <see cref="Reason"/> is a safe, user-facing explanation of the database error class (never values
/// from the archive); <see cref="SqlState"/>, table and column name the failing operation for the log.
/// </summary>
public sealed class SourceSnapshotPersistenceException(string reason, string? sqlState = null, string? table = null, string? column = null) : Exception(reason)
{
    public SourceSnapshotPersistenceException() : this(Classify(null).Reason) { }
    public string Reason { get; } = reason;
    public string? SqlState { get; } = sqlState;
    public string? Table { get; } = table;
    public string? Column { get; } = column;

    /// <summary>A safe explanation per PostgreSQL error class. Undefined table/column means the schema is behind the application.</summary>
    public static (string Reason, string? SqlState, string? Table, string? Column) Classify(Exception? error)
    {
        var pg = error as PostgresException ?? error?.InnerException as PostgresException;
        var reason = pg?.SqlState switch
        {
            PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.UndefinedTable =>
                "The database schema is out of date: a table or column the snapshot needs is missing. Restart the BirkNext API so it applies its pending migrations, then retry.",
            PostgresErrorCodes.UntranslatableCharacter or PostgresErrorCodes.CharacterNotInRepertoire =>
                "The snapshot contains characters the database cannot store.",
            PostgresErrorCodes.DiskFull => "The database is out of disk space.",
            PostgresErrorCodes.QueryCanceled => "The database cancelled the save because it took too long.",
            PostgresErrorCodes.StringDataRightTruncation => "A snapshot value is longer than the database column allows.",
            PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation => "The snapshot conflicts with data already stored.",
            _ => "The database refused the snapshot.",
        };
        return (reason, pg?.SqlState, pg?.TableName, pg?.ColumnName ?? UndefinedName(pg));
    }

    // PostgreSQL reports an undefined column only in its message ("column \"x\" of relation \"y\" does not exist"): a schema name, never a value.
    private static string? UndefinedName(PostgresException? pg) =>
        pg?.SqlState is PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.UndefinedTable
            ? System.Text.RegularExpressions.Regex.Match(pg.MessageText, "\"([A-Za-z0-9_]{1,63})\"").Groups[1].Value is { Length: > 0 } name ? name : null
            : null;
}

public sealed class IqrSourceStore(AppDbContext db, ILogger<IqrSourceStore>? logger = null, SourceIdentityCache? identities = null)
{
    /// <summary>False when a test host swapped the store for a non-relational provider: then the shared Snapshot Registry (a relational schema in the
    /// configured database) does not describe this store's payloads and must not be read or written for it.</summary>
    public bool IsRelational => db.Database.IsRelational();

    /// <summary>The owner id of snapshots ingested by Source Analysis (the one source-upload entry point). Other owner ids are snapshots an
    /// earlier version uploaded per integration in Integration Quality Review: kept and readable, never offered for new review scopes.</summary>
    public const string SourceAnalysisOwner = "source-analysis";
    /// <summary>The stored environment of a Source Analysis snapshot: none. Rows from earlier versions keep the target id they were stored with,
    /// which no longer scopes anything.</summary>
    public const string NoEnvironment = "";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The workspace's Source Analysis snapshots, newest first (deterministic: id breaks ties). Source evidence is not runtime evidence:
    /// a Target Environment never scopes, owns or selects a source snapshot, so selecting, switching or deleting a target changes neither
    /// the history nor which snapshot is newest. Snapshots stored by earlier versions with a target's id are listed the same way.
    /// </summary>
    public async Task<IReadOnlyList<IqrSourceSnapshot>> ListSourceAnalysisAsync(int take = 100, CancellationToken ct = default)
    {
        var records = await db.IqrSourceSnapshots.AsNoTracking().Where(r => r.IntegrationId == SourceAnalysisOwner)
            .OrderByDescending(r => r.AnalyzedAt).ThenByDescending(r => r.Id).Take(take).ToListAsync(ct);
        return records.Select(r => JsonSerializer.Deserialize<IqrSourceSnapshot>(r.EvidenceJson, Json)!).ToList();
    }

    /// <summary>The identity of each snapshot <see cref="ListSourceAnalysisAsync"/> lists (same filter, order and limit), without reading any
    /// evidence: what a result computed from the snapshots is keyed on (stored snapshots are immutable — see <see cref="SourceIdentityCache"/>).</summary>
    public async Task<IReadOnlyList<(Guid Id, DateTimeOffset AnalyzedAt)>> ListSourceAnalysisHeadsAsync(int take = 100, CancellationToken ct = default) =>
        (await db.IqrSourceSnapshots.AsNoTracking().Where(r => r.IntegrationId == SourceAnalysisOwner)
            .OrderByDescending(r => r.AnalyzedAt).ThenByDescending(r => r.Id).Take(take).Select(r => new { r.Id, r.AnalyzedAt }).ToListAsync(ct))
        .Select(r => (r.Id, r.AnalyzedAt)).ToList();

    /// <summary>The members <see cref="ListSourceAnalysisIdentitiesAsync"/> materializes: identity, provenance and what recognises a snapshot as a
    /// logical source (projects, architecture components, evidence domains). Everything else stays unread.</summary>
    public static readonly IReadOnlySet<string> IdentityMembers = new HashSet<string>(StringComparer.Ordinal)
    {
        "id", "integrationId", "archive", "commit", "branch", "analyzerVersion", "analyzedAt", "status", "projects", "architecture", "evidenceDomains",
        "repository", "archiveRepository", "projectImport", "deploymentCorrelation", "limitations",
    };

    private static readonly JsonSerializerOptions IdentityJson = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    if (info.Type != typeof(IqrSourceSnapshot)) return;
                    for (var i = info.Properties.Count - 1; i >= 0; i--)
                        if (!IdentityMembers.Contains(info.Properties[i].Name)) info.Properties.RemoveAt(i);
                },
            },
        },
    };

    /// <summary>
    /// The same snapshots as <see cref="ListSourceAnalysisAsync"/>, read for identity and source recognition only (<see cref="IdentityMembers"/>): test
    /// inventories, database architecture, behaviour evidence and the other large sections are skipped, not materialized (about a sixth of the
    /// evidence on the real M2LB workspace). For the source context and System Understanding's source roles; never for a consumer of evidence.
    /// Which rows exist is read on every call. With a <see cref="SourceIdentityCache"/> (the application registers one) only snapshots not seen
    /// before are read in full: stored snapshots are immutable, so their identity projection never changes.
    /// </summary>
    public async Task<IReadOnlyList<IqrSourceSnapshot>> ListSourceAnalysisIdentitiesAsync(int take = 100, CancellationToken ct = default)
    {
        var listed = db.IqrSourceSnapshots.AsNoTracking().Where(r => r.IntegrationId == SourceAnalysisOwner)
            .OrderByDescending(r => r.AnalyzedAt).ThenByDescending(r => r.Id).Take(take);
        if (identities is null)
            return (await listed.ToListAsync(ct)).Select(r => JsonSerializer.Deserialize<IqrSourceSnapshot>(r.EvidenceJson, IdentityJson)!).ToList();

        var heads = await listed.Select(r => new { r.Id, r.AnalyzedAt }).ToListAsync(ct);
        var found = new Dictionary<Guid, IqrSourceSnapshot>(heads.Count);
        foreach (var head in heads)
            if (identities.TryGet(head.Id, head.AnalyzedAt, out var cached)) found[head.Id] = cached;
        var missing = heads.Where(h => !found.ContainsKey(h.Id)).Select(h => h.Id).ToList();
        if (missing.Count > 0)
        {
            var rows = await db.IqrSourceSnapshots.AsNoTracking().Where(r => missing.Contains(r.Id))
                .Select(r => new { r.Id, r.AnalyzedAt, r.EvidenceJson }).ToListAsync(ct);
            foreach (var row in rows)
            {
                var snapshot = JsonSerializer.Deserialize<IqrSourceSnapshot>(row.EvidenceJson, IdentityJson)!;
                // The cache is bounded by the size of what it holds: the projection's own JSON, not the full evidence document.
                identities.Add(row.Id, row.AnalyzedAt, snapshot, JsonSerializer.SerializeToUtf8Bytes(snapshot, Json).LongLength);
                found[row.Id] = snapshot;
            }
        }
        // Fewer rows than asked for = every stored row: entries of deleted snapshots (Local Data Reset, restore) leave the cache.
        if (heads.Count < take) identities.Retain(heads.Select(h => h.Id).ToHashSet());
        // A row deleted between the two reads is simply not listed.
        return [.. heads.Where(h => found.ContainsKey(h.Id)).Select(h => found[h.Id])];
    }

    /// <summary>Lists only Source Analysis snapshot metadata needed by Schema Studio; never returns the large evidence document.</summary>
    public async Task<(IReadOnlyList<SourceSchemaSnapshotIndexItem> Items, bool IsTruncated)> ListSchemaSnapshotIndexAsync(
        int take = 500, CancellationToken ct = default)
    {
        var limit = Math.Clamp(take, 1, 500);
        var rows = await (from snapshot in db.IqrSourceSnapshots.AsNoTracking()
                          where snapshot.IntegrationId == SourceAnalysisOwner
                          join artifact in db.SourceSchemaArtifacts.AsNoTracking()
                              on snapshot.Id equals artifact.SnapshotId into artifacts
                          from artifact in artifacts.DefaultIfEmpty()
                          orderby snapshot.AnalyzedAt descending, snapshot.Id descending
                          select new
                          {
                              snapshot.Id,
                              snapshot.AnalyzedAt,
                              ArchiveName = artifact == null ? null : artifact.SourceArchiveName,
                              ProjectImportId = artifact == null ? null : artifact.ProjectImportId,
                              Fingerprint = artifact == null ? null : artifact.SnapshotFingerprint,
                              IsComplete = artifact != null && artifact.IsComplete,
                              OmittedFiles = artifact == null ? 0 : artifact.OmittedFiles,
                          }).Take(limit + 1).ToListAsync(ct);
        var items = rows.Take(limit).Select(row => new SourceSchemaSnapshotIndexItem(row.Id, row.ArchiveName,
            row.Fingerprint, row.AnalyzedAt, row.ArchiveName is not null, row.IsComplete, row.OmittedFiles, row.ProjectImportId)).ToArray();
        return (items, rows.Count > limit);
    }

    /// <summary>Exactly this Source Analysis snapshot, or null. Whatever target was active when it was created does not matter.</summary>
    public async Task<IqrSourceSnapshot?> FindSourceAnalysisAsync(Guid id, CancellationToken ct = default)
    {
        var record = await db.IqrSourceSnapshots.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.IntegrationId == SourceAnalysisOwner, ct);
        return record is null ? null : JsonSerializer.Deserialize<IqrSourceSnapshot>(record.EvidenceJson, Json);
    }

    /// <summary>Returns only the XSD package captured for this exact immutable source snapshot.</summary>
    public Task<SourceSchemaArtifactRecord?> FindSchemaArtifactAsync(Guid snapshotId, CancellationToken ct = default) =>
        db.SourceSchemaArtifacts.AsNoTracking().FirstOrDefaultAsync(x => x.SnapshotId == snapshotId, ct);
    /// <summary>Every snapshot available with this environment: the workspace's Source Analysis snapshots (whatever target, if any, was active
    /// when they were created) plus the legacy per-integration snapshots an earlier version stored for this environment. Newest first.</summary>
    /// <summary>Only the legacy per-integration snapshots an earlier version stored for this environment (not Source Analysis snapshots).</summary>
    public async Task<IReadOnlyList<IqrSourceSnapshot>> ListLegacyAsync(string environmentId, CancellationToken ct = default)
    {
        var records = await db.IqrSourceSnapshots.AsNoTracking().Where(r => r.IntegrationId != SourceAnalysisOwner && r.EnvironmentId == environmentId)
            .OrderByDescending(r => r.AnalyzedAt).Take(50).ToListAsync(ct);
        return records.Select(r => JsonSerializer.Deserialize<IqrSourceSnapshot>(r.EvidenceJson, Json)!).ToList();
    }

    public async Task<IReadOnlyList<IqrSourceSnapshot>> ListAsync(string environmentId, CancellationToken ct = default)
    {
        var records = await db.IqrSourceSnapshots.AsNoTracking().Where(r => r.IntegrationId == SourceAnalysisOwner || r.EnvironmentId == environmentId)
            .OrderByDescending(r => r.AnalyzedAt).Take(50).ToListAsync(ct);
        return records.Select(r => JsonSerializer.Deserialize<IqrSourceSnapshot>(r.EvidenceJson, Json)!).ToList();
    }
    public async Task<IqrSourceSnapshot?> GetAsync(string environmentId, string integrationId, Guid id, CancellationToken ct = default)
    {
        var record = await db.IqrSourceSnapshots.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.IntegrationId == integrationId
            && (integrationId == SourceAnalysisOwner || r.EnvironmentId == environmentId), ct);
        return record is null ? null : JsonSerializer.Deserialize<IqrSourceSnapshot>(record.EvidenceJson, Json);
    }
    internal static BirkNext.TestEvidence.SourceTestInventory DiscoverTests(IqrSourceSnapshot snapshot, string repository, IqrSourceArchiveReader.Workspace workspace, CancellationToken ct)
    {
        try { return BirkNext.Api.Services.TestEvidence.DotNetXunitTestDiscoveryProvider.Discover(snapshot.Id, snapshot.Archive.Sha256, repository, workspace, ct); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException or IndexOutOfRangeException)
        {
            return new BirkNext.TestEvidence.SourceTestInventory
            {
                SnapshotId = snapshot.Id, SnapshotFingerprint = snapshot.Archive.Sha256, RepositoryName = repository, Status = BirkNext.TestEvidence.SourceTestDiscoveryStatus.Partial,
                Limitations = [$"Source test discovery stopped on an unsupported pattern ({ex.GetType().Name}); no test definitions were recorded."],
            };
        }
    }

    public async Task<(IqrSourceSnapshot? Snapshot, string? Error)> AnalyzeAsync(string environmentId, string integrationId, string name, byte[] bytes, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(environmentId) || string.IsNullOrWhiteSpace(integrationId)) return (null, "Environment and integration identity are required.");
        var result = IqrSourceArchiveReader.ReadDetailed(name, bytes, ct);
        if (!result.IsValid) return (null, result.Failure?.Message);
        return (await AnalyzeValidatedAsync(environmentId, integrationId, name, bytes, result.Workspace!, ct), null);
    }

    /// <summary>How many progress stages <see cref="AnalyzeValidatedAsync"/> reports (one per ReportProgressAsync call, «Saving source snapshot»
    /// included). Adding or removing a stage changes this number; the streamed-commit test checks every stage number against it.</summary>
    internal const int AnalysisStageCount = 20;

    /// <summary>Analyzes a validated workspace into a new immutable snapshot. Project Import passes its provenance (import identity and archive
    /// fingerprint shared with the imported artifacts); a standalone upload passes none. A Source Analysis snapshot needs no Target Environment
    /// and is stored without one (<see cref="NoEnvironment"/>); only the legacy per-integration snapshots keep the environment they were uploaded for.</summary>
    internal async Task<IqrSourceSnapshot> AnalyzeValidatedAsync(string? environmentId, string integrationId, string name, byte[] bytes,
        IqrSourceArchiveReader.Workspace workspace, CancellationToken ct = default, BirkNext.ProjectImport.ProjectImportProvenance? projectImport = null,
        Func<BirkNext.ProjectImport.ProjectImportCommitEvent, Task>? reportProgress = null, BirkNext.SourceEvidence.SourceRepositoryIdentity? declaredApplication = null)
    {
        ct.ThrowIfCancellationRequested();
        environmentId = integrationId == SourceAnalysisOwner ? NoEnvironment : environmentId ?? NoEnvironment;
        var reportedStage = 0;
        await ReportProgressAsync("Analyzing source structure", "Parsing project and source files into Source Analysis evidence.");
        var snapshot = IqrSourceAnalyzer.Analyze(integrationId, workspace, DateTimeOffset.UtcNow, ct);
        await ReportProgressAsync("Analyzing database architecture", "Inspecting source database and persistence evidence.");
        snapshot = snapshot with { DatabaseArchitecture = await DatabaseArchitecture.DatabaseArchitectureAnalyzer.AnalyzeAsync(snapshot.Id, workspace, snapshot.AnalyzedAt, ct) };
        // Source architecture (components, dependencies, messaging, datastores): its own model; datastores only link to the Database analysis above.
        await ReportProgressAsync("Analyzing source architecture", "Building component, dependency, messaging and datastore evidence.");
        snapshot = snapshot with { Architecture = SourceArchitecture.SourceArchitectureAnalyzer.Analyze(snapshot.Id, workspace, snapshot.AnalyzedAt, snapshot.DatabaseArchitecture, ct,
            out var architectureInput, out var architectureResults) };
        // Observability (correlation/tracing, logging quality, telemetry configuration): analysed once here over the same workspace and Architecture model.
        await ReportProgressAsync("Analyzing observability evidence", "Inspecting source logging, tracing and telemetry configuration.");
        snapshot = snapshot with { Observability = SourceAnalysis.Observability.ObservabilitySourceAnalyzer.Analyze(snapshot.Id, workspace, architectureInput, snapshot.Architecture, snapshot.AnalyzedAt, ct) };
        // Reusable source-evidence domains (Infrastructure as Code, Configuration, CI/CD, Contracts, cross-domain links): analysed once here over the
        // same workspace, Architecture input and models — consumers read them from the snapshot, never by rescanning the archive.
        await ReportProgressAsync("Analyzing source evidence domains", "Reviewing infrastructure, configuration, pipeline and contract evidence.");
        snapshot = snapshot with { EvidenceDomains = SourceAnalysis.Evidence.SourceEvidenceAnalyzer.Analyze(snapshot.Id, workspace, architectureInput, snapshot.AnalyzedAt, snapshot.Architecture,
            snapshot.DatabaseArchitecture, snapshot.Observability, snapshot.IntegrationPath, ct, out var configuration) };
        // Source security configuration evidence reads identity/endpoint candidates from normalized Configuration (raw public identifiers in memory only).
        await ReportProgressAsync("Analyzing security expectations", "Deriving source-based identity and endpoint expectations.");
        snapshot = snapshot with { SecurityExpectationsEvidence = SecurityExpectations.SecurityExpectationSourceAnalyzer.Analyze(snapshot, architectureInput,
            architectureResults.SelectMany(r => r.Facts).ToList(), workspace.Limitations, ct, configuration) };
        // 2026-12-14 (Gateway Review): the reverse proxy's routes, clusters and code facts, read while the archive is in memory (it is never stored).
        snapshot = snapshot with { GatewayEvidence = GatewayReview.GatewaySourceAnalyzer.Analyze(workspace) };
        // Source integration discovery signals (capture-technology markers, orchestration-declared channels): identifiers only, read from the same workspace.
        await ReportProgressAsync("Detecting integration signals", "Reading integration markers from the validated source inventory.");
        snapshot = snapshot with { IntegrationSignals = SourceDiscovery.SourceIntegrationSignalExtractor.Extract(workspace, snapshot.Architecture) };
        // Technology inventory: every technology the archive shows, with the capabilities it implies — unsupported ones are reported, not dropped.
        await ReportProgressAsync("Calculating technology coverage", "Matching detected technologies to supported analysis capabilities.");
        snapshot = snapshot with { TechnologyCoverage = SourceAnalysis.Technology.TechnologyInventory.Detect(workspace, snapshot.Architecture, snapshot.EvidenceDomains) };
        // Source Analysis owns this snapshot-scoped path inventory. Paths are exhaustive for non-ignored
        // archive entries; content fingerprints are included only for files already read by this analysis.
        await ReportProgressAsync("Indexing source files", "Building the snapshot-scoped path inventory and fingerprints.");
        var indexedFiles = workspace.AllPaths?.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(path => new SourceFileTarget(path.Replace('\\', '/'), FingerprintFile(workspace, path))).ToList() ?? [];
        snapshot = snapshot with { TargetIndex = new SourceTargetIndex
        {
            SnapshotId = snapshot.Id, SnapshotFingerprint = snapshot.Archive.Sha256,
            FileInventoryComplete = workspace.AllPaths is not null,
            Files = indexedFiles,
            Limitations = workspace.AllPaths is null ? ["Source archive reader did not retain a complete path inventory."] : []
        }};
        // Repository identity and the dependency evidence Dependency Review consumes (manifests, redacted Renovate configs, automation summaries):
        // captured once here so Dependency Review never needs the archive again. Source Analysis supplies evidence; it does not review dependencies.
        await ReportProgressAsync("Analyzing dependency evidence", "Extracting repository identity and dependency manifests from the uploaded archive.");
        var archiveIdentity = DependencyReview.SourceDependencyEvidenceExtractor.Identity(name, bytes);
        // An application identity the tester declared at import ("Ny versjon av …" / a new application whose name is taken) replaces the archive's
        // own identity for every module; the archive's identity is kept beside it for lineage. Never inferred.
        var repository = declaredApplication ?? archiveIdentity;
        snapshot = snapshot with { Repository = repository, ArchiveRepository = declaredApplication is null || declaredApplication.Key == archiveIdentity.Key ? null : archiveIdentity, DependencyEvidence = new DependencyReview.SourceSnapshotDependencyProvider().Extract(repository.DisplayName, bytes, name).Evidence };
        // Source test definitions (test projects, [Fact]/[Theory], traits, explicit requirement references): discovery only, consumed when execution
        // results are imported. A failure here never fails the snapshot; it is reported as a limitation of an empty inventory.
        await ReportProgressAsync("Discovering test definitions", "Finding test projects and declared test cases in source.");
        snapshot = snapshot with { TestInventory = DiscoverTests(snapshot, repository.DisplayName, workspace, ct) };
        // Code-risk observations for the Code Risk Review profile (placeholders, error handling, authorization metadata, duplicates,
        // test assertions): syntax facts captured once here; the review reads them from the snapshot and never rescans the archive.
        await ReportProgressAsync("Analyzing code-risk evidence", "Extracting source-level code-risk signals.");
        snapshot = snapshot with { CodeRiskEvidence = AnalyzeCodeRisk(snapshot, workspace, ct) };
        // Per-test facts for the Test Coverage & Overlap Review (boundary signals, assertions, targets): read once here, never by rescanning the archive.
        await ReportProgressAsync("Analyzing test behavior", "Extracting test assertions and boundary signals.");
        snapshot = snapshot with { TestBehaviorEvidence = AnalyzeTestBehavior(snapshot, workspace, ct) };
        // 2026-12-14 (Resilience overview): HttpClient retries, timeouts and circuit breakers between services, read while the archive is in memory.
        await ReportProgressAsync("Analyzing HTTP resilience", "Reading retries, timeouts and circuit breakers of the HttpClient registrations.");
        snapshot = snapshot with { HttpResilienceEvidence = Resilience.HttpResilienceSourceAnalyzer.Analyze(workspace) };
        // R-HDEP (2026-12-15): compare ready endpoints with dependencies registered by the host project; store locations and facts only.
        snapshot = snapshot with { HealthDependencyEvidence = Resilience.HealthDependencySourceAnalyzer.Analyze(workspace).ToList() };
        // UI-surface facts for suggested E2E tests: read once here from the in-memory UI source; the markup is never stored.
        await ReportProgressAsync("Analyzing UI source", "Extracting routes, forms and controls from Razor/HTML files.");
        try { snapshot = snapshot with { UiSurface = BirkNext.Api.Services.CriticalE2E.Suggestions.SourceUiExtractor.Extract(workspace.UiFiles, workspace.Files, workspace.UiFilesSkipped) }; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { snapshot = snapshot with { UiSurface = new BirkNext.CriticalE2E.SourceUiSurface { Limitations = [$"UI source could not be analysed ({ex.GetType().Name})."] } }; }
        // Classification-relevant observations Security Classification consumes (facts with file:line, read by its own analyzer): captured once
        // here so Security Classification never needs the archive. Source Analysis neither shows nor judges them.
        await ReportProgressAsync("Analyzing security classification evidence", "Extracting source references used by Security Classification.");
        snapshot = snapshot with { SecurityClassificationEvidence = SecurityClassification.ClassificationSourceAnalyzer.ExtractArchive(name, bytes) };
        // Integration Quality Review's application-messaging and SCIM observations of this snapshot, read by their own analyzers.
        await ReportProgressAsync("Extracting integration evidence", "Capturing messaging and SCIM source evidence.");
        snapshot = snapshot with
        {
            ApplicationMessagingEvidence = ApplicationMessaging.ApplicationMessagingStore.ExtractSnapshotEvidence(environmentId, name, bytes),
            ScimEvidence = Scim.ScimEvidenceService.ExtractSnapshotEvidence(environmentId, name, bytes),
            // Messaging Review (2026-12-14): frameworks, routes, handlers, error policies and outbox, with file:line — read once here.
            MessagingEvidence = global::BirkNext.Api.Services.MessagingReview.MessagingSourceAnalyzer.Extract(name, bytes),
        };
        // A Git Sources import knows its exact revision: the commit SHA and branch come from the provider, never guessed from the archive.
        snapshot = projectImport?.Git is { } git
            ? snapshot with { ProjectImport = projectImport, Commit = git.CommitSha, Branch = git.Branch }
            : snapshot with { ProjectImport = projectImport };
        // Generated documentation (its own evidence type): detection, provenance, module-scoped freshness and generated-vs-source comparisons over
        // the same workspace and the models above. A failure never fails the snapshot; it is recorded as a limitation.
        await ReportProgressAsync("Analyzing generated documentation", "Comparing generated documentation evidence with the source snapshot.");
        snapshot = snapshot with { GeneratedDocumentation = AnalyzeGeneratedDocumentation(snapshot, workspace, architectureInput, architectureResults.SelectMany(r => r.Facts).ToList(), ct) };
        // The project's own glossary (if any) from the Markdown already read: project evidence of this snapshot, never global vocabulary.
        await ReportProgressAsync("Analyzing project glossary", "Detecting the project's own glossary and terminology proposals.");
        snapshot = snapshot with { Glossary = AnalyzeGlossary(snapshot, workspace) };
        // Documented tests (2026-11-26): the tests of the archive's test specification documents, typed (the documents are never stored).
        // 2026-12-02: the application's glossary documents (docs/glossary.md in M2LB), read with the same documents — stored with the snapshot.
        try { snapshot = snapshot with { Terminology = BirkNext.TestPlanning.TerminologyReader.Read([.. (workspace.DocumentationCandidates ?? []).Select(d => (d.Path, d.Content))]) }; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { snapshot = snapshot with { Terminology = new BirkNext.TestPlanning.TerminologySnapshot { Limitations = [$"The glossary could not be read ({ex.GetType().Name})."] } }; }
        try { snapshot = snapshot with { DocumentedTests = BirkNext.TestPlanning.DocumentedTestReader.Read([.. (workspace.DocumentationCandidates ?? []).Select(d => (d.Path, d.Content))]) }; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        { snapshot = snapshot with { DocumentedTests = new BirkNext.TestPlanning.DocumentedTestSnapshot { Limitations = [$"Documented tests could not be read ({ex.GetType().Name})."] } }; }
        // Insert only. Identical archive hashes still create distinct evidence versions when analyzed again.
        await ReportProgressAsync("Saving source snapshot", "Persisting one immutable Source Analysis snapshot.");
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord { Id = snapshot.Id, EnvironmentId = environmentId, IntegrationId = integrationId,
            AnalyzedAt = snapshot.AnalyzedAt, EvidenceJson = JsonSerializer.Serialize(snapshot, Json) });
        if (integrationId == SourceAnalysisOwner)
        {
            const int maxSchemaFiles = 100;
            const long maxSchemaBytes = 20L * 1024 * 1024;
            var xsdFiles = (workspace.EvidenceFiles ?? []).Where(f => f.Path.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Path, StringComparer.Ordinal).ToArray();
            var selected = new List<object>();
            long storedBytes = 0;
            foreach (var file in xsdFiles)
            {
                var bytesCount = Encoding.UTF8.GetByteCount(file.Content);
                if (selected.Count >= maxSchemaFiles || bytesCount > IqrSourceArchiveReader.MaxFileBytes || storedBytes + bytesCount > maxSchemaBytes) continue;
                selected.Add(new { path = file.Path.Replace('\\', '/'), text = file.Content,
                    fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Content))).ToLowerInvariant() });
                storedBytes += bytesCount;
            }
            db.SourceSchemaArtifacts.Add(new SourceSchemaArtifactRecord
            {
                SnapshotId = snapshot.Id,
                SnapshotFingerprint = snapshot.Archive.Sha256,
                SourceArchiveName = snapshot.Archive.FileName,
                ProjectImportId = snapshot.ProjectImport?.ImportId,
                CapturedAt = snapshot.AnalyzedAt,
                IsComplete = selected.Count == xsdFiles.Length,
                OmittedFiles = xsdFiles.Length - selected.Count,
                PackageJson = JsonSerializer.Serialize(selected, Json),
            });
            // The OpenAPI / GraphQL schema documents the contract analyzer found, so a contract imported into the Contract Registry from this
            // snapshot is validated (and its test data generated) against its full schema, not only structurally. Bounded like the XSDs.
            const int maxContractFiles = 100;
            const long maxContractBytes = 20L * 1024 * 1024;
            var contractPaths = (snapshot.EvidenceDomains?.Contracts?.Contracts ?? [])
                .Where(c => c.Type is SourceContractType.OpenApi or SourceContractType.GraphQlSchema).Select(c => c.File.Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            long contractBytes = 0;
            var contractCount = 0;
            foreach (var file in (workspace.EvidenceFiles ?? []).Concat(workspace.ConfigurationFiles ?? []).Where(f => contractPaths.Contains(f.Path.Replace('\\', '/'))).OrderBy(f => f.Path, StringComparer.Ordinal))
            {
                var bytesCount = Encoding.UTF8.GetByteCount(file.Content);
                if (contractCount >= maxContractFiles || bytesCount > IqrSourceArchiveReader.MaxFileBytes || contractBytes + bytesCount > maxContractBytes) continue;
                db.SourceContractDocuments.Add(new SourceContractDocumentRecord
                {
                    Id = Guid.NewGuid(), SnapshotId = snapshot.Id, Path = file.Path.Replace('\\', '/'), Text = file.Content, CapturedAt = snapshot.AnalyzedAt,
                    Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Content))).ToLowerInvariant(),
                });
                contractBytes += bytesCount;
                contractCount++;
            }
            // Parquet dataset contracts (Markdown with a Parquet column table) and the documents that state renames of their versions, retained as
            // contract documents so Parquet Quality Review validates against this snapshot's exact text. Bounded like the other documents.
            const int maxDatasetDocuments = 40;
            const long maxDatasetBytes = 4L * 1024 * 1024;
            var markdown = (workspace.DocumentationCandidates ?? []).Concat(workspace.DocumentFiles ?? [])
                .Where(f => f.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).DistinctBy(f => f.Path.Replace('\\', '/')).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
            var datasetDocuments = markdown.Where(f => BirkNext.Api.Services.Parquet.Quality.DatasetContractParser.LooksLikeDatasetContract(f.Content)).Take(maxDatasetDocuments / 2).ToList();
            var versions = datasetDocuments.SelectMany(d => BirkNext.Api.Services.Parquet.Quality.DatasetContractParser.Parse(d.Path, d.Content, "").Select(c => c.Version)).Where(v => v.Length > 0).Distinct().ToList();
            var relatedDocuments = markdown.Where(f => !datasetDocuments.Contains(f) && versions.Any(v => BirkNext.Api.Services.Parquet.Quality.DatasetContractParser.MentionsVersionChange(f.Content, v))).Take(maxDatasetDocuments / 2);
            long datasetBytes = 0;
            foreach (var file in datasetDocuments.Concat(relatedDocuments))
            {
                var bytesCount = Encoding.UTF8.GetByteCount(file.Content);
                if (bytesCount > IqrSourceArchiveReader.MaxFileBytes || datasetBytes + bytesCount > maxDatasetBytes || contractPaths.Contains(file.Path.Replace('\\', '/'))) continue;
                db.SourceContractDocuments.Add(new SourceContractDocumentRecord
                {
                    Id = Guid.NewGuid(), SnapshotId = snapshot.Id, Path = file.Path.Replace('\\', '/'), Text = file.Content, CapturedAt = snapshot.AnalyzedAt,
                    Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Content))).ToLowerInvariant(),
                });
                datasetBytes += bytesCount;
            }
        }
        try { await db.SaveChangesAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // Never swallowed silently: the error class, SQL state and the schema object are logged (no archive content, no values).
            var (reason, sqlState, table, column) = SourceSnapshotPersistenceException.Classify(ex);
            logger?.LogError("Source snapshot save failed. Exception {ExceptionType}; inner {InnerType}; SQL state {SqlState}; table {Table}; column {Column}; snapshot {SnapshotId}",
                ex.GetType().Name, ex.InnerException?.GetType().Name, sqlState ?? "-", table ?? "-", column ?? "-", snapshot.Id);
            db.ChangeTracker.Clear();
            throw new SourceSnapshotPersistenceException(reason, sqlState, table, column);
        }
        return snapshot;

        Task ReportProgressAsync(string stage, string detail) => reportProgress is null ? Task.CompletedTask : reportProgress(new BirkNext.ProjectImport.ProjectImportCommitEvent
        {
            Kind = BirkNext.ProjectImport.ProjectImportCommitEventKind.Progress, StageNumber = ++reportedStage,
            StageCount = AnalysisStageCount, Stage = stage, Detail = detail,
        });
    }

    internal static BirkNext.TestCoverage.TestBehaviorSourceEvidence AnalyzeTestBehavior(IqrSourceSnapshot snapshot, IqrSourceArchiveReader.Workspace workspace, CancellationToken ct)
    {
        try { return SourceAnalysis.TestBehavior.TestBehaviorSourceAnalyzer.Analyze(snapshot.Id, snapshot.TestInventory, workspace.Files, workspace.AllPaths ?? workspace.Files.Select(f => f.Path).ToList(), ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new BirkNext.TestCoverage.TestBehaviorSourceEvidence
            {
                SnapshotId = snapshot.Id, AnalyzerVersion = SourceAnalysis.TestBehavior.TestBehaviorSourceAnalyzer.Version,
                Limitations = [$"Test analysis stopped on an unsupported pattern ({ex.GetType().Name}); no per-test facts were recorded."],
            };
        }
    }

    internal static BirkNext.AiCodeReview.CodeRiskSourceEvidence AnalyzeCodeRisk(IqrSourceSnapshot snapshot, IqrSourceArchiveReader.Workspace workspace, CancellationToken ct)
    {
        try
        {
            var testDirectories = (snapshot.TestInventory?.Projects ?? []).Select(p => p.Path.Replace('\\', '/'))
                .Select(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? (p.LastIndexOf('/') is var i and >= 0 ? p[..i] : "") : p).ToList();
            return SourceAnalysis.CodeRisk.CodeRiskSourceAnalyzer.Analyze(snapshot.Id, workspace.Files, workspace.AllPaths ?? workspace.Files.Select(f => f.Path).ToList(), testDirectories, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new BirkNext.AiCodeReview.CodeRiskSourceEvidence
            {
                SnapshotId = snapshot.Id, AnalyzerVersion = SourceAnalysis.CodeRisk.CodeRiskSourceAnalyzer.Version,
                Limitations = [$"Code-risk analysis stopped on an unsupported pattern ({ex.GetType().Name}); no code-risk observations were recorded."],
            };
        }
    }

    internal static BirkNext.Glossary.ProjectGlossarySnapshot AnalyzeGlossary(IqrSourceSnapshot snapshot, IqrSourceArchiveReader.Workspace workspace)
    {
        var project = System.IO.Path.GetFileNameWithoutExtension(snapshot.ProjectImport?.ArchiveFileName is { Length: > 0 } imported ? imported : snapshot.Archive.FileName);
        try
        {
            return SourceAnalysis.Glossary.ProjectGlossaryAnalyzer.Analyze(snapshot.Id, project, snapshot.AnalyzedAt,
                [.. (workspace.DocumentationCandidates ?? []).Select(d => (d.Path, d.Content))]);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            return new BirkNext.Glossary.ProjectGlossarySnapshot
            {
                SourceSnapshotId = snapshot.Id, ProjectName = project, AnalyzerVersion = SourceAnalysis.Glossary.ProjectGlossaryAnalyzer.Version, AnalyzedAt = snapshot.AnalyzedAt,
                Limitations = [$"Glossary analysis stopped on an unsupported pattern ({ex.GetType().Name}); no glossary evidence was recorded."],
            };
        }
    }

    internal static BirkNext.GeneratedDocumentation.GeneratedDocumentationSnapshot AnalyzeGeneratedDocumentation(IqrSourceSnapshot snapshot, IqrSourceArchiveReader.Workspace workspace,
        SourceArchitecture.ArchitectureInput? input, IReadOnlyList<SourceArchitecture.ArchitectureFact> facts, CancellationToken ct)
    {
        try { return SourceAnalysis.GeneratedDocumentation.GeneratedDocumentationAnalyzer.Analyze(snapshot, workspace, input, facts, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new BirkNext.GeneratedDocumentation.GeneratedDocumentationSnapshot
            {
                SourceSnapshotId = snapshot.Id, SourceFingerprint = snapshot.Archive.Sha256, AnalyzerVersion = SourceAnalysis.GeneratedDocumentation.GeneratedDocumentationAnalyzer.Version,
                AnalyzedAt = snapshot.AnalyzedAt, Limitations = [$"Generated-documentation analysis stopped on an unsupported pattern ({ex.GetType().Name}); no generated-documentation evidence was recorded."],
            };
        }
    }

    private static string? FingerprintFile(IqrSourceArchiveReader.Workspace workspace, string path)
    {
        var file = (workspace.Files ?? []).Concat(workspace.ConfigurationFiles ?? []).Concat(workspace.EvidenceFiles ?? [])
            .FirstOrDefault(x => string.Equals(x.Path.Replace('\\', '/'), path.Replace('\\', '/'), StringComparison.Ordinal));
        return file is null ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Content))).ToLowerInvariant();
    }
}

public sealed record SourceSchemaSnapshotIndexItem(Guid Id, string? ArchiveName, string? Fingerprint,
    DateTimeOffset AnalyzedAt, bool HasSchemaArtifact, bool IsComplete, int OmittedFiles, string? ProjectImportId = null);
