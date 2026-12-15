using System.Text.Json.Serialization;

namespace BirkNext.Integrations;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceAnalysisStatus { Ready, Partial, Failed }
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceConfidence { Confirmed, StrongSourceEvidence, Partial, NotResolved }
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeveloperTestLayer { Unit, Integration, Component, Architecture, Unknown, Contract }
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceCoverageStatus { DeveloperUnitCovered, DeveloperIntegrationCovered, SourceEvidenceOnly, CrossLayerGap, RuntimeGap, E2EGap, ManualVerification, NotAssessable, DeveloperContractCovered }

/// <summary>Evidence only. No source text, secrets, test bodies or execution results.
/// The security projection may retain allow-listed public expectation candidates.</summary>
public sealed record IqrSourceSnapshot
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string IntegrationId { get; init; } = "";
    public SourceArchive Archive { get; init; } = new("", "", 0);
    public string Commit { get; init; } = "Unknown";
    public string? Branch { get; init; }
    public int AnalyzerVersion { get; init; } = 1;
    public DateTimeOffset AnalyzedAt { get; init; }
    public SourceAnalysisStatus Status { get; init; }
    public List<SourceProject> Projects { get; init; } = [];
    public List<SourceConfigurationEvidence> Configurations { get; init; } = [];
    public List<ImplementationRule> Rules { get; init; } = [];
    public List<DeveloperTestEvidence> Tests { get; init; } = [];
    /// <summary>Source test definitions (projects, [Fact]/[Theory], traits, explicit requirement references) for test-execution correlation. Discovery
    /// only — never an execution result. Null in snapshots analyzed before test discovery existed.</summary>
    public BirkNext.TestEvidence.SourceTestInventory? TestInventory { get; init; }
    public List<SourceCoverage> Coverage { get; init; } = [];
    public List<SourceDataflow> Dataflows { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
    public string DeploymentCorrelation { get; init; } = "Deployment/source correlation not established";
    /// <summary>Multi-stage source path (adapter → ingestion → domain → event → outbox → Service Bus) discovered from the same archive. Null in analyzer v1 snapshots.</summary>
    public IntegrationPathEvidence? IntegrationPath { get; init; }
    public BirkNext.DatabaseArchitecture.DatabaseArchitectureSnapshot? DatabaseArchitecture { get; init; }
    /// <summary>Source-derived architecture of the same archive (null in snapshots analyzed before architecture extraction). Not deployed topology.</summary>
    public BirkNext.SourceArchitecture.ArchitectureSnapshot? Architecture { get; init; }
    /// <summary>Source-derived correlation/tracing, logging quality and telemetry configuration of the same archive (null in snapshots analyzed before it existed). Not runtime telemetry.</summary>
    public BirkNext.SourceObservability.SourceObservabilitySnapshot? Observability { get; init; }
    /// <summary>Reusable source-evidence domains of the same archive — Infrastructure as Code, Configuration, CI/CD, Contracts and their cross-domain
    /// links (null in snapshots analyzed before they existed). Declared/configured/defined in source only; never deployed or runtime state.</summary>
    public BirkNext.SourceDomains.SourceEvidenceDomainsSnapshot? EvidenceDomains { get; init; }
    /// <summary>Repository this snapshot belongs to (null in snapshots analyzed before repository identity was captured). For an import the tester
    /// declared a new version of an existing application, this is that application's identity (basis says so).</summary>
    public BirkNext.SourceEvidence.SourceRepositoryIdentity? Repository { get; init; }
    /// <summary>The archive's own identity when it differs from <see cref="Repository"/> (an explicit import choice), for lineage; null otherwise.</summary>
    public BirkNext.SourceEvidence.SourceRepositoryIdentity? ArchiveRepository { get; init; }
    /// <summary>Dependency-relevant evidence for Dependency Review (null in snapshots analyzed before it was captured).</summary>
    public BirkNext.Dependencies.SourceDependencyEvidence? DependencyEvidence { get; init; }
    /// <summary>Allow-listed security source facts, not approved expectations or runtime verification. Null in historical snapshots.</summary>
    public BirkNext.SecurityExpectations.SecuritySourceEvidence? SecurityExpectationsEvidence { get; init; }
    /// <summary>2026-12-14: the reverse proxy / API gateway (routes, clusters, policies, code facts) for Gateway Review. Null in historical snapshots.</summary>
    public BirkNext.GatewayReview.GatewaySourceEvidence? GatewayEvidence { get; init; }
    /// <summary>Classification-relevant source observations for Security Classification (facts and locations, never a review result). Null in historical snapshots.</summary>
    public ClassificationSnapshotEvidence? SecurityClassificationEvidence { get; init; }
    /// <summary>Application-messaging (Wolverine) observations of this snapshot for Integration Quality Review. Null in historical snapshots.</summary>
    public ApplicationMessagingEvidenceSet? ApplicationMessagingEvidence { get; init; }
    /// <summary>SCIM provisioning source observations of this snapshot for Integration Quality Review. Null in historical snapshots.</summary>
    public ScimSourceEvidence? ScimEvidence { get; init; }
    /// <summary>Messaging Review's source facts (frameworks, routes, handlers, error policies, outbox, send sites; file:line, never source). Null in older snapshots.</summary>
    public BirkNext.MessagingReview.MessagingSourceEvidence? MessagingEvidence { get; init; }
    /// <summary>Source-only signals for source integration discovery (capture-technology markers, orchestration-declared channels). Empty in older snapshots.</summary>
    public List<SourceIntegrationSignal> IntegrationSignals { get; init; } = [];
    /// <summary>Technologies and capabilities the archive contains, including ones BirkNext does not analyze (tool limitations, never findings). Null in older snapshots.</summary>
    public BirkNext.Technology.SourceTechnologyCoverage? TechnologyCoverage { get; init; }
    /// <summary>Normalized source target inventory for deterministic reference validation. Contains paths and fingerprints only, never source content.</summary>
    public SourceTargetIndex? TargetIndex { get; init; }
    /// <summary>Set when Project Import created this snapshot: the import identity and archive fingerprint it shares with the imported document artifacts.
    /// Null for a standalone Source Analysis upload and for older snapshots.</summary>
    public BirkNext.ProjectImport.ProjectImportProvenance? ProjectImport { get; init; }
    /// <summary>Generated documentation of the same archive (autodoc-style folders, workflow provenance, freshness, generated-vs-source drift
    /// candidates). Its own evidence type: never authored documentation, never source evidence. Null in snapshots analyzed before it existed.</summary>
    public BirkNext.GeneratedDocumentation.GeneratedDocumentationSnapshot? GeneratedDocumentation { get; init; }
    /// <summary>The project's own glossary documents (authoritative, proposed, conflicting) and their rows, read from this archive's Markdown.
    /// Project evidence of this snapshot only — never global BirkNext vocabulary. Null in snapshots analyzed before it existed.</summary>
    public BirkNext.Glossary.ProjectGlossarySnapshot? Glossary { get; init; }
    /// <summary>Tests written in the archive's test specification documents (TEST-E-01 …), as typed facts (2026-11-26). Null in snapshots analyzed
    /// before it existed (then «re-analyze to read them»), never an empty guess.</summary>
    public BirkNext.TestPlanning.DocumentedTestSnapshot? DocumentedTests { get; init; }
    /// <summary>2026-12-02: the application's glossary (TerminologyReader), read once at Source Analysis — per application and source version.
    /// Null for a snapshot analysed before it was read (re-analyse the source to read it).</summary>
    public BirkNext.TestPlanning.TerminologySnapshot? Terminology { get; init; }
    /// <summary>Code-risk observations (placeholders, error handling, authorization metadata, duplicates, test assertions) captured once at upload
    /// for the Code Risk Review profile. Facts only; the review decides what they mean. Null in snapshots analyzed before it existed.</summary>
    public BirkNext.AiCodeReview.CodeRiskSourceEvidence? CodeRiskEvidence { get; init; }
    /// <summary>Per-test facts (boundaries, mocks, assertions, targets) the Test Coverage &amp; Overlap Review reads; captured once at upload. Null on
    /// snapshots analyzed before it existed.</summary>
    public BirkNext.TestCoverage.TestBehaviorSourceEvidence? TestBehaviorEvidence { get; init; }
    /// <summary>UI-surface facts (routes, forms, controls, labels, test ids, constraints) from Razor/CSHTML/HTML, captured once at upload for
    /// suggested E2E tests. Facts only — never markup. Null on snapshots analyzed before it existed.</summary>
    public BirkNext.CriticalE2E.SourceUiSurface? UiSurface { get; init; }
    /// <summary>2026-12-14 (Resilience overview): HttpClient retries, timeouts and circuit breakers between services, per visible environment.
    /// Production is never stored. Null on snapshots analysed before it existed.</summary>
    public BirkNext.Resilience.HttpResilienceEvidence? HttpResilienceEvidence { get; init; }
    /// <summary>Readiness endpoint coverage of this source snapshot; source facts only, no source text.</summary>
    public List<BirkNext.Resilience.HealthDependencyEvidence> HealthDependencyEvidence { get; init; } = [];
}

/// <summary>
/// A Source Analysis snapshot as a list or a readiness snapshot carries it: identity, provenance, freshness, status, counts and which evidence
/// it holds. Lists and readiness carry references and summaries, never evidence blobs — a full <see cref="IqrSourceSnapshot"/> is megabytes
/// and is fetched by id only when it is opened (GET api/source-analysis/{id}).
/// </summary>
public sealed record IqrSourceSnapshotSummary
{
    public const int MaxLimitations = 5;
    public Guid Id { get; init; }
    public string IntegrationId { get; init; } = "";
    public SourceArchive Archive { get; init; } = new("", "", 0);
    public string Commit { get; init; } = "Unknown";
    public string? Branch { get; init; }
    public string? Repository { get; init; }
    public int AnalyzerVersion { get; init; } = 1;
    public DateTimeOffset AnalyzedAt { get; init; }
    public SourceAnalysisStatus Status { get; init; }
    public int Projects { get; init; }
    public int Configurations { get; init; }
    public int Rules { get; init; }
    public int Tests { get; init; }
    public int Dataflows { get; init; }
    public bool HasIntegrationPath { get; init; }
    public string DeploymentCorrelation { get; init; } = "";
    public int LimitationCount { get; init; }
    /// <summary>The first <see cref="MaxLimitations"/> limitations; <see cref="LimitationCount"/> says how many there are.</summary>
    public List<string> Limitations { get; init; } = [];
    /// <summary>Repository identity key (same repository across snapshots); null when the snapshot predates repository identity.</summary>
    public string? RepositoryKey { get; init; }
    /// <summary>The Project Import that created the snapshot; null for a source-only upload.</summary>
    public string? ProjectImportId { get; init; }
    // Which evidence the snapshot holds, so a reader picks the snapshot it needs before fetching it.
    public bool HasArchitecture { get; init; }
    public bool HasDatabaseArchitecture { get; init; }
    public int Databases { get; init; }
    public bool HasObservability { get; init; }
    public bool HasEvidenceDomains { get; init; }
    public int InfrastructureResources { get; init; }
    /// <summary>OpenAPI documents among the source contracts (REST contract binding reads these).</summary>
    public int OpenApiContracts { get; init; }
    public bool HasDependencyEvidence { get; init; }
    public bool HasCodeRiskEvidence { get; init; }
    /// <summary>Source test definitions discovered; null when the snapshot predates source test discovery.</summary>
    public int? SourceTestDefinitions { get; init; }

    /// <summary>Registry pointers this snapshot holds (Latest, LatestCompleted, CurrentSelected, CurrentApproved) when listed from the Snapshot
    /// Registry; null from the legacy list path.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? RegistryPointers { get; init; }

    /// <summary>The analysis outcome over the areas the snapshot contains (the shared <see cref="SourceSetupOutcome.Overall"/> rule, the Snapshot
    /// Registry's status). <see cref="Status"/> stays the application-code analyzer's own result. Null from older backends.</summary>
    public BirkNext.Snapshots.SnapshotProcessingStatus? Outcome { get; init; }

    public static IqrSourceSnapshotSummary From(IqrSourceSnapshot s) => new()
    {
        RepositoryKey = s.Repository?.Key, ProjectImportId = s.ProjectImport?.ImportId, HasArchitecture = s.Architecture is not null,
        HasDatabaseArchitecture = s.DatabaseArchitecture is not null, Databases = s.DatabaseArchitecture?.Databases.Count ?? 0, HasObservability = s.Observability is not null, HasEvidenceDomains = s.EvidenceDomains is not null,
        InfrastructureResources = s.EvidenceDomains?.Infrastructure.Resources.Count ?? 0, OpenApiContracts = s.EvidenceDomains?.Contracts.Contracts.Count(c => c.Type == BirkNext.SourceDomains.SourceContractType.OpenApi) ?? 0,
        HasDependencyEvidence = s.DependencyEvidence is not null, HasCodeRiskEvidence = s.CodeRiskEvidence is not null,
        SourceTestDefinitions = s.TestInventory?.Definitions.Count,
        Id = s.Id, IntegrationId = s.IntegrationId, Archive = s.Archive, Commit = s.Commit, Branch = s.Branch, Repository = s.Repository?.DisplayName,
        AnalyzerVersion = s.AnalyzerVersion, AnalyzedAt = s.AnalyzedAt, Status = s.Status, Projects = s.Projects.Count, Configurations = s.Configurations.Count,
        Rules = s.Rules.Count, Tests = s.Tests.Count, Dataflows = s.Dataflows.Count, HasIntegrationPath = s.IntegrationPath is not null,
        DeploymentCorrelation = s.DeploymentCorrelation, LimitationCount = s.Limitations.Count, Limitations = [.. s.Limitations.Take(MaxLimitations)],
    };
}

public sealed record SourceTargetIndex
{
    public Guid SnapshotId { get; init; }
    public string SnapshotFingerprint { get; init; } = "";
    public string ProviderId { get; init; } = "SourceAnalysis.FileInventory";
    public bool FileInventoryComplete { get; init; }
    public List<SourceFileTarget> Files { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
}

public sealed record SourceFileTarget(string RelativePath, string? ContentFingerprint = null);

// ── Multi-stage integration path (analyzer v2) ────────────────────────────────────────────────────────────────────────
// Discovered from source syntax, never hardcoded: stages are the types a path passes through, hops the source mechanisms between
// them, field traces the per-field route with an explicit transformation. Source-defined ≠ configured ≠ observed ≠ processed.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceStageKind { CdcField, AdapterModel, IngestionRequest, IngestionDto, DomainEntity, DomainEvent, EventEnvelope, Outbox, ServiceBus, Other }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FieldTransformation { PassThrough, Renamed, Converted, Derived, Reduced, Booleanized, MetadataOnly, FilteredIntentionally, Dropped, Defaulted, Conditional, NotResolved }

/// <summary>One type a path passes through, with the stage it plays. Field names only — never values.</summary>
public sealed record SourceStage(string Id, SourceStageKind Kind, string TypeName, string Project, List<string> Fields, SourceLocation Location, SourceConfidence Confidence, string Evidence);

/// <summary>A source-defined mechanism between two stages, with its developer-test coverage and what it does not prove.</summary>
public sealed record SourceHop
{
    public string Id { get; init; } = "";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public string Mechanism { get; init; } = "";
    public SourceConfidence Confidence { get; init; }
    public List<SourceLocation> Locations { get; init; } = [];
    public List<string> DeveloperTestIds { get; init; } = [];
    public List<SourceCoverageStatus> Coverage { get; init; } = [];
    /// <summary>"Source-defined", "Source route verified" … never "delivered".</summary>
    public string SourceState { get; init; } = "Source-defined";
    public string RuntimeState { get; init; } = "Not assessed";
    public string Note { get; init; } = "";
}

public sealed record FieldTraceStep(SourceStageKind Stage, string TypeName, string Field, FieldTransformation Transformation, string Detail, SourceLocation? Location,
    List<string>? DeveloperTestIds = null);

/// <summary>What happens to one origin field across the stages. <see cref="Minimization"/> separates intentional reduction from unexpected loss.</summary>
public sealed record FieldTrace
{
    public string Key { get; init; } = "";
    public string OriginField { get; init; } = "";
    public SourceStageKind OriginStage { get; init; }
    public List<FieldTraceStep> Steps { get; init; } = [];
    public string Outcome { get; init; } = "";
    /// <summary>Sensitive by field-name heuristic only (no value is inspected).</summary>
    public bool Sensitive { get; init; }
    /// <summary>"Intentional reduction / metadata projection", "Retained internally; not emitted", "Potential data-minimization issue", "Not resolved", or "Not sensitive".</summary>
    public string Minimization { get; init; } = "Not sensitive";
    public List<string> DeveloperTestIds { get; init; } = [];
    public List<SourceCoverageStatus> Coverage { get; init; } = [];
    public SourceConfidence Confidence { get; init; }
    public string Gap { get; init; } = "";
}

public sealed record EventFieldEvidence(string Name, string Type, string Source, FieldTransformation Transformation, bool SensitiveName);

/// <summary>An implementation event contract (a class in source). Never called a formal schema unless one is supplied.</summary>
public sealed record EventContractEvidence
{
    public string EventType { get; init; } = "";
    public string Project { get; init; } = "";
    public List<EventFieldEvidence> Fields { get; init; } = [];
    public List<string> Topics { get; init; } = [];
    public List<string> Subjects { get; init; } = [];
    public string SessionId { get; init; } = "Not resolved";
    public string Priority { get; init; } = "Not resolved";
    public List<string> CreatedIn { get; init; } = [];
    public string FormalSchema { get; init; } = "Not available";
    public List<string> DeveloperTestIds { get; init; } = [];
    public List<SourceCoverageStatus> Coverage { get; init; } = [];
    public SourceLocation Location { get; init; } = new("", 1);
}

/// <summary>Which fields a service compares before applying an update, and which it assigns without comparing.</summary>
public sealed record ChangeDetectionEvidence
{
    public string Entity { get; init; } = "";
    public string Input { get; init; } = "";
    public List<string> TrackedFields { get; init; } = [];
    public List<string> AssignedOnUpdate { get; init; } = [];
    public List<string> AssignedNotTracked { get; init; } = [];
    public List<string> AuditMetadataNotTracked { get; init; } = [];
    /// <summary>Whether an empty change set short-circuits before the update is applied.</summary>
    public string Gate { get; init; } = "Not resolved";
    public string Emits { get; init; } = "Not resolved";
    public List<SourceLocation> Locations { get; init; } = [];
    public List<string> DeveloperTestIds { get; init; } = [];
}

public sealed record OutboxEvidence
{
    public string EntityType { get; init; } = "";
    public List<string> Fields { get; init; } = [];
    public string Envelope { get; init; } = "Not resolved";
    public List<string> EnvelopeFields { get; init; } = [];
    public string Serialization { get; init; } = "Not resolved";
    public string Transaction { get; init; } = "Not resolved";
    public string MessageId { get; init; } = "Not resolved";
    public string Dispatcher { get; init; } = "Not resolved";
    public string Retry { get; init; } = "Not resolved";
    public string Ordering { get; init; } = "Not resolved";
    public List<SourceLocation> Locations { get; init; } = [];
    public List<string> DeveloperTestIds { get; init; } = [];
    public List<SourceCoverageStatus> Coverage { get; init; } = [];
}

public sealed record ServiceBusSourcePublication(string Entity, List<string> Subjects, string SessionId, string Priority, List<string> EventTypes, SourceLocation Location);

/// <summary>Service Bus as the source defines it. Source-defined ≠ configured ≠ observed in Azure ≠ processed by a subscriber.</summary>
public sealed record ServiceBusSourceTopology
{
    public List<ServiceBusSourcePublication> Publications { get; init; } = [];
    public string Client { get; init; } = "Not resolved";
    public string Authentication { get; init; } = "Not resolved";
    public List<string> ConfigurationKeys { get; init; } = [];
    public string MessageMapping { get; init; } = "Not resolved";
    public List<SourceLocation> Locations { get; init; } = [];
}

/// <summary>A contract boundary between two components: implementation contract, formal schema and developer contract tests stay separate.</summary>
public sealed record ContractBoundaryEvidence
{
    public string Name { get; init; } = "";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public string ImplementationContract { get; init; } = "Not resolved";
    public string FormalSchema { get; init; } = "Not available";
    public string DeveloperContractTests { get; init; } = "Absent";
    public List<string> DeveloperTestIds { get; init; } = [];
    public List<string> Matched { get; init; } = [];
    public List<string> Mismatches { get; init; } = [];
    public SourceConfidence Confidence { get; init; }
}

public sealed record PathGap(SourceCoverageStatus Kind, string Title, string Detail, SourceConfidence Confidence, List<SourceLocation> Locations);

/// <summary>A source-defined behavior (session id, priority, outbox creation, duplicate handling …) with the developer tests that already cover it.
/// Covered at the same layer → reused as evidence, never duplicated. Runtime/E2E gaps stay regardless of developer coverage.</summary>
public sealed record PathRuleEvidence
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Title { get; init; } = "";
    public string Source { get; init; } = "";
    public List<string> DeveloperTestIds { get; init; } = [];
    public List<SourceCoverageStatus> Coverage { get; init; } = [];
    /// <summary>"Covered by developer test — reused as evidence; no duplicate BirkNext test", or what remains.</summary>
    public string BirkNextAction { get; init; } = "";
    public List<SourceLocation> Locations { get; init; } = [];
}

/// <summary>Field names only. No personal value is read, shown or stored.</summary>
public sealed record DataMinimizationSummary
{
    public List<string> SensitiveFieldsEntering { get; init; } = [];
    public List<string> RetainedInternally { get; init; } = [];
    public List<string> EmittedRaw { get; init; } = [];
    public List<string> ReducedMetadata { get; init; } = [];
    public List<string> PotentialExposures { get; init; } = [];
    public List<string> InternalRawCopies { get; init; } = [];
}

public sealed record IntegrationPathEvidence
{
    public List<SourceStage> Stages { get; init; } = [];
    public List<SourceHop> Hops { get; init; } = [];
    public List<FieldTrace> Fields { get; init; } = [];
    public List<EventContractEvidence> Events { get; init; } = [];
    public List<ChangeDetectionEvidence> ChangeDetection { get; init; } = [];
    public OutboxEvidence? Outbox { get; init; }
    public ServiceBusSourceTopology? ServiceBus { get; init; }
    public List<ContractBoundaryEvidence> Boundaries { get; init; } = [];
    public List<PathGap> Gaps { get; init; } = [];
    public List<PathRuleEvidence> Rules { get; init; } = [];
    public DataMinimizationSummary Minimization { get; init; } = new();
    public List<string> Inspected { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
}

public sealed record SourceProject(string Name, string Path, bool IsTest, string Classification, SourceConfidence Confidence);
public sealed record SourceConfigurationEvidence(string File, List<string> Keys, SourceConfidence Confidence);
public sealed record ImplementationRule
{
    public string Id { get; init; } = "";
    public string Project { get; init; } = "";
    public string Symbol { get; init; } = "";
    public string Kind { get; init; } = "";
    public string? Table { get; init; }
    public string Field { get; init; } = "";
    public string? TargetType { get; init; }
    public string Requirement { get; init; } = "Not resolved";
    public string Operation { get; init; } = "Not resolved";
    public string NullBehavior { get; init; } = "Not resolved";
    public string InvalidBehavior { get; init; } = "Not resolved";
    public string Fallback { get; init; } = "Not resolved";
    public string Behavior { get; init; } = "";
    public List<string> RelatedSymbols { get; init; } = [];
    public SourceConfidence Confidence { get; init; }
    public SourceLocation Location { get; init; } = new("", 1);
    public string ConditionFingerprint { get; init; } = "";
    public string AssertionIntent { get; init; } = "Not resolved";
    public bool TestCorrelationResolved { get; init; } = true;
}
public sealed record DeveloperTestEvidence
{
    public string Id { get; init; } = "";
    public string Project { get; init; } = "";
    public string Class { get; init; } = "";
    public string Method { get; init; } = "";
    public string Framework { get; init; } = "";
    public List<string> Categories { get; init; } = [];
    public DeveloperTestLayer Layer { get; init; }
    public SourceConfidence Confidence { get; init; }
    public List<string> ProductionSymbols { get; init; } = [];
    public List<string> Fields { get; init; } = [];
    public string InputCondition { get; init; } = "Not resolved";
    public string AssertionIntent { get; init; } = "Not resolved";
    public SourceLocation Location { get; init; } = new("", 1);
    public string ExecutionResult { get; init; } = "Developer test exists; execution result unavailable";
}
public sealed record SourceCoverage(string RuleId, List<string> DeveloperTestIds, List<SourceCoverageStatus> Statuses, string MatchReason, string Action);
public sealed record SourceDataflow(string Field, List<string> Steps, SourceConfidence Confidence, List<SourceLocation> Locations, string Gap,
    List<string>? DeveloperTestIds = null, string GuardSymbol = "Not resolved");

/// <summary>Explicit selection per integration. Uploading B never replaces A in a recorded run.</summary>
public sealed record IqrSourceSelection(string IntegrationId, Guid SnapshotId);

/// <summary>
/// The canonical source-evidence binding of one configured integration, owned by Integration Quality Review. It pins one immutable Source
/// Analysis snapshot by id and keeps that snapshot's identity (fingerprint, archive, import, analysis time) as it was when bound, so a newer
/// snapshot never silently replaces it. Test packs and providers read this binding; they never select a second snapshot of their own.
/// </summary>
public sealed record IntegrationEvidenceBinding
{
    public string EnvironmentId { get; init; } = "";
    public string IntegrationId { get; init; } = "";
    public Guid SnapshotId { get; init; }
    public string Fingerprint { get; init; } = "";
    public string ArchiveName { get; init; } = "";
    public DateTimeOffset AnalyzedAt { get; init; }
    /// <summary>The Project Import the snapshot was created by, if any (provenance, never re-resolved).</summary>
    public string? ImportId { get; init; }
    public DateTimeOffset BoundAt { get; init; }

    public static IntegrationEvidenceBinding For(string environmentId, string integrationId, IqrSourceSnapshot snapshot, DateTimeOffset boundAt) => new()
    {
        EnvironmentId = environmentId, IntegrationId = integrationId, SnapshotId = snapshot.Id, Fingerprint = snapshot.Archive.Sha256,
        ArchiveName = snapshot.Archive.FileName, AnalyzedAt = snapshot.AnalyzedAt, ImportId = snapshot.ProjectImport?.ImportId, BoundAt = boundAt,
    };

    public IqrSourceSelection Selection => new(IntegrationId, SnapshotId);
}

/// <summary>Request to bind (or, with a null snapshot, unbind) one integration's source evidence.</summary>
/// <summary>The configuration values an integration's bound snapshot declares. No binding: no values.</summary>
public sealed record IntegrationSourceConfiguration(string IntegrationId, IntegrationEvidenceBinding? Binding,
    IReadOnlyList<BirkNext.SourceDomains.SourceConfigurationResolution> Values);

public sealed record IntegrationEvidenceBindingRequest(string IntegrationId, Guid? SnapshotId);
