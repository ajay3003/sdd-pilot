using System.Text.Json.Serialization;
using BirkNext.SourceArchitecture;

namespace BirkNext.SourceDomains;

// ── Source Analysis → reusable source-evidence domains (Infrastructure, Configuration, CI/CD, Contracts, cross-domain links) ──────────
// Source Analysis owns SOURCE EVIDENCE; review features own DOMAIN INTERPRETATION. Every type here is a source-derived fact with provenance
// (snapshot, fingerprint, file, line, key/symbol, technology, analyzer version) — never a review result:
//   resource declared ≠ resource exists · role assignment declared ≠ effective permission · private endpoint declared ≠ connectivity
//   diagnostic setting declared ≠ logs observed · pipeline step defined ≠ step ran or passed · contract in source ≠ runtime compatibility.
// Generic by design: rules key on formats, providers, resource types, key shapes and commands — never on a project or repository name.
// Secret values are never stored: sensitive entries keep their key, kind and location only ("Connection string detected").
// Evidence states reuse the Source Analysis states (Confirmed … Conflict); domain status, finding severity, review status and runtime
// status stay separate axes.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceEvidenceDomain { Infrastructure, Configuration, CiCd, Contracts, CrossDomain }

/// <summary>Analysis completeness of one domain. FailedAnalysis only when the analyzer itself failed; Unsupported ≠ FailedAnalysis;
/// NotDetected ≠ Unsupported (nothing of the domain is in the selected source, which says nothing about the project as a whole).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceDomainStatus { Complete, Partial, NotDetected, Unsupported, FailedAnalysis }

/// <summary>How far an analyzer can read a technology. Heuristic/regex readers are Partial — never labelled Supported.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DomainSupport { Supported, Partial, Unsupported }

/// <summary>A file's role, decided from path AND content (a YAML file may be a pipeline, a Kubernetes manifest, OpenAPI, Helm values or configuration).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceFileRole { SourceCode, InfrastructureAsCode, Configuration, Pipeline, Contract, ProjectMetadata, Documentation, Generated, Test, ToolConfiguration, Unknown,
    /// <summary>A Python, shell or PowerShell script (appended; read statically by the infrastructure script provider, never executed).</summary>
    Script }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceEnvironmentKind { Default, Development, Local, Test, QA, Staging, Production, Custom }

/// <summary>An environment as the source names it: the normalized kind plus the raw label (never assumed equal across formats without evidence).</summary>
public sealed record SourceEnvironmentLabel(SourceEnvironmentKind Kind, string Raw)
{
    public static readonly SourceEnvironmentLabel Default = new(SourceEnvironmentKind.Default, "");
}

/// <summary>Where one piece of evidence sits. A pattern label — never source text or a value.</summary>
public sealed record SourceEvidenceLocation(string File, int Line, string SymbolOrKey, string Technology, string Pattern);

public sealed record SourceDomainDiagnostic(string Kind, string Message, string? File = null, int Line = 0);

/// <summary>Registry metadata of one domain analyzer: what it reads, what it produces and which analyzers it depends on (explicit order).</summary>
public sealed record DomainAnalyzerInfo(SourceEvidenceDomain Domain, string Name, int Version, int Stage, List<string> Technologies, List<SourceEvidenceDomain> DependsOn, List<string> Produces);

public sealed record DomainCapability(SourceEvidenceDomain Domain, string Technology, DomainSupport Support, string Detail);

public sealed record SourceFileRoleSummary(SourceFileRole Role, int Files, List<string> Examples);

/// <summary>The common envelope every domain result carries: snapshot binding, analyzer version, completeness, technologies and limitations.</summary>
public abstract record SourceDomainResult
{
    public SourceEvidenceDomain Domain { get; init; }
    public Guid SourceSnapshotId { get; init; }
    public string SourceFingerprint { get; init; } = "";
    public int AnalyzerVersion { get; init; } = 1;
    public DateTimeOffset ExtractedAt { get; init; }
    public SourceDomainStatus Status { get; init; } = SourceDomainStatus.NotDetected;
    /// <summary>Why the status is what it is (e.g. "No supported Infrastructure as Code files detected in the selected source").</summary>
    public string? StatusReason { get; init; }
    public List<string> Technologies { get; init; } = [];
    public List<SourceDomainDiagnostic> Diagnostics { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
}

// ── Infrastructure as Code ───────────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InfrastructureFormat { Terraform, Bicep, Arm, Kubernetes, Helm }

/// <summary>Provider-neutral category. Azure/AWS/GCP/Kubernetes adapters map resource types onto it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InfrastructureCategory { Compute, Database, Messaging, Storage, Cache, SecretStore, Identity, AccessControl, Networking, Observability, ApiGateway, ContainerRegistry, ResourceContainer, Dns, Configuration, Other }

/// <summary>A source-visible setting of a resource. Value is a safe literal (bool, number, short token) or a state label
/// ("(expression)", "(variable)", "[sensitive]") — never a secret.</summary>
public sealed record InfrastructureSetting(string Key, string Value, string Area, bool Resolved);

public sealed record InfrastructureResource
{
    /// <summary>Stable key: "{module path or root}/{type}.{name}" (Terraform), "{file}#{symbol}" (Bicep), "{file}#{kind}/{name}" (Kubernetes).</summary>
    public string Id { get; init; } = "";
    public InfrastructureFormat Format { get; init; }
    /// <summary>"resource" or "data" (a data source reads existing infrastructure; it declares nothing).</summary>
    public string Kind { get; init; } = "resource";
    public string Provider { get; init; } = "";
    public string ResourceType { get; init; } = "";
    public string LogicalName { get; init; } = "";
    /// <summary>The resource's own name attribute when it is a safe literal; null when computed or unresolved.</summary>
    public string? DeclaredName { get; init; }
    public bool DeclaredNameResolved { get; init; }
    public InfrastructureCategory Category { get; init; } = InfrastructureCategory.Other;
    /// <summary>Provider adapter label, e.g. "Service Bus topic", "S3 bucket", "Deployment".</summary>
    public string CategoryDetail { get; init; } = "";
    public string? ModulePath { get; init; }
    public string File { get; init; } = "";
    public int Line { get; init; }
    public SourceEnvironmentLabel? Environment { get; init; }
    public List<InfrastructureSetting> Settings { get; init; } = [];
    public List<string> TagKeys { get; init; } = [];
    public ArchitectureEvidenceState EvidenceState { get; init; } = ArchitectureEvidenceState.Confirmed;
    /// <summary>Always "Declared in source; existence not verified": declaration is not deployment.</summary>
    public string RuntimeState { get; init; } = SourceDomainText.DeclaredNotVerified;
    /// <summary>The declared name per environment when an environment file (tfvars/parameters) changes the variables the name is built from
    /// (analyzer v2+). Empty when the name does not vary or cannot be resolved per environment.</summary>
    public List<InfrastructureEnvironmentName> EnvironmentNames { get; init; } = [];
    /// <summary>The count/for_each expression as written (analyzer v4+); instances are never expanded or invented.</summary>
    public string? InstanceExpression { get; init; }
    /// <summary>True when count/for_each makes the declaration conditional ("Conditional declaration", not definite existence).</summary>
    public bool Conditional { get; init; }
    /// <summary>Address settings (host name, URL, FQDN, custom domain) per environment when an environment file (tfvars) changes the variables
    /// they are built from (analyzer v5+). Literal values only; anything else stays "computed" on the resource's own setting.</summary>
    public List<InfrastructureEnvironmentSetting> EnvironmentSettings { get; init; } = [];
}

/// <summary>A resource's name in one environment, statically resolved from that environment's variable file. Basis names the file.</summary>
public sealed record InfrastructureEnvironmentName(SourceEnvironmentLabel Environment, string Name, string Basis);

/// <summary>One address setting of a resource in one environment, statically resolved from that environment's variable file (analyzer v5+).
/// Value is a safe literal (a host or URL); Basis names the file. Declared in source — not proof that the address answers.</summary>
public sealed record InfrastructureEnvironmentSetting(SourceEnvironmentLabel Environment, string Key, string Value, string Basis);

/// <summary>A static relationship between declarations (depends_on, attribute reference, module wiring) — never runtime connectivity.</summary>
public sealed record InfrastructureDependency(string FromId, string ToId, string Kind, ArchitectureEvidenceState State, string File, int Line);

public sealed record InfrastructureModule
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Safe source label: a local relative path, or a registry/git address with credentials and query stripped.</summary>
    public string Source { get; init; } = "";
    public bool Local { get; init; }
    public string? ResolvedPath { get; init; }
    public bool Analyzed { get; init; }
    public string? Version { get; init; }
    public List<string> Inputs { get; init; } = [];
    public string File { get; init; } = "";
    public int Line { get; init; }
    public string? Note { get; init; }
    /// <summary>The name the module deploys under when a name input states it (container_app_name, app_name, name …), with every part that
    /// varies per environment or is computed written as '*' (e.g. "ca-orders-*-001"). Null when not stated or not readable (analyzer v3+).</summary>
    public string? DeploymentName { get; init; }
}

/// <summary>An endpoint setting one declaration injects from another's address (analyzer v3+), e.g. a module's environment variable
/// <c>OrdersApi__BaseUrl = "https://${module.orders_api.container_app_fqdn}"</c>: <see cref="Key"/> is the setting in ':' form
/// ("OrdersApi:BaseUrl"), <see cref="ToId"/> the declaration whose address it reads. Static wiring only — never runtime connectivity.</summary>
public sealed record InfrastructureEndpointInjection(string FromId, string Key, string ToId, string Attribute, string File, int Line);

/// <summary>A value a variable gets in one environment file (tfvars, parameters). Literal values only when safe.</summary>
public sealed record InfrastructureVariableValue(SourceEnvironmentLabel Environment, string File, int Line, string State, string? SafeValue);

public sealed record InfrastructureVariable
{
    public string Name { get; init; } = "";
    public string? Type { get; init; }
    public bool Sensitive { get; init; }
    /// <summary>"none", "literal", "redacted", "expression".</summary>
    public string DefaultState { get; init; } = "none";
    public string? SafeDefault { get; init; }
    public string File { get; init; } = "";
    public int Line { get; init; }
    public List<InfrastructureVariableValue> Values { get; init; } = [];
}

public sealed record InfrastructureOutput(string Name, bool Sensitive, List<string> References, string File, int Line);
public sealed record InfrastructureProvider(string Name, string? Source, string? Version, bool HasCredentialSettings, string File, int Line);
/// <summary>State backend metadata: type and setting NAMES only (access keys and SAS tokens are never read out).</summary>
public sealed record InfrastructureBackend(string Type, List<string> SettingNames, string File, int Line);

/// <summary>A role assignment / policy binding as declared. Declared ≠ effective permission.</summary>
public sealed record AccessAssignment
{
    public string ResourceId { get; init; } = "";
    public string? Role { get; init; }
    public string? ScopeReference { get; init; }
    public string? PrincipalReference { get; init; }
    public ArchitectureEvidenceState EvidenceState { get; init; }
    public string RuntimeState { get; init; } = "Effective permission not verified";
}

public sealed record InfrastructureEnvironment(SourceEnvironmentLabel Label, List<string> Files, string Basis);

public sealed record InfrastructureEvidence : SourceDomainResult
{
    public List<InfrastructureFormat> Formats { get; init; } = [];
    public List<InfrastructureProvider> Providers { get; init; } = [];
    public List<InfrastructureModule> Modules { get; init; } = [];
    public List<InfrastructureResource> Resources { get; init; } = [];
    public List<InfrastructureVariable> Variables { get; init; } = [];
    public List<string> Locals { get; init; } = [];
    public List<InfrastructureOutput> Outputs { get; init; } = [];
    public List<InfrastructureDependency> Dependencies { get; init; } = [];
    public List<InfrastructureBackend> Backends { get; init; } = [];
    public List<InfrastructureEnvironment> Environments { get; init; } = [];
    public List<AccessAssignment> AccessAssignments { get; init; } = [];
    /// <summary>Endpoint settings injected from another declaration's address (analyzer v3+; empty on earlier snapshots).</summary>
    public List<InfrastructureEndpointInjection> EndpointInjections { get; init; } = [];
    /// <summary>References that could not be resolved statically (unknown resource, computed address).</summary>
    public List<string> UnresolvedReferences { get; init; } = [];

    // Analyzer v4: the provider family (Terraform, declarative manifests, infrastructure scripts) and what each contributed.
    public List<InfrastructureProviderRun> ProviderRuns { get; init; } = [];
    public List<InfrastructureRequiredVersion> RequiredVersions { get; init; } = [];
    public List<InfrastructureLockedProvider> LockedProviders { get; init; } = [];
    public List<InfrastructureRemoteState> RemoteStates { get; init; } = [];
    public List<InfrastructureExcludedFile> ExcludedFiles { get; init; } = [];
    /// <summary>Infrastructure automation scripts, statically analyzed (never executed).</summary>
    public List<InfrastructureScript> Scripts { get; init; } = [];
    /// <summary>Scripts read but not classified as infrastructure automation (first 50), and how many there were.</summary>
    public List<InfrastructureOtherScript> OtherScripts { get; init; } = [];
    public int OtherScriptCount { get; init; }
    public List<InfrastructureValidationCheck> Checks { get; init; } = [];
    public List<InfrastructureGeneratedArtifact> GeneratedArtifacts { get; init; } = [];
    public List<InfrastructureScriptRelationship> ScriptRelationships { get; init; } = [];
    public List<InfrastructureScriptInvocation> ScriptInvocations { get; init; } = [];
    /// <summary>False on snapshots analyzed before the script provider existed (their scripts were never read — not "none found").</summary>
    [JsonIgnore] public bool AutomationAnalyzed => AnalyzerVersion >= InfrastructureAutomationText.AutomationAnalyzerVersion;

    /// <summary>2026-12-14 (user: «Don't show production infrastructure»): true once <see cref="InfrastructureProduction.Hide"/> removed every
    /// production fact. Set at read time, never stored, so the stored analysis stays complete and nothing is re-analysed.</summary>
    public bool ProductionFiltered { get; init; }
    /// <summary>Declarations removed because they belong, or may belong, to production (set with <see cref="ProductionFiltered"/>).</summary>
    public int ProductionHidden { get; init; }

    /// <summary>2026-12-15 (G-WAF): web application firewall policies, removed policies and internet-facing routes, read by Source Analysis for
    /// the shared <see cref="PublicRouteFirewall"/> check. Null on analyses made before they were read (a limit, never «none found»).</summary>
    public InfrastructureFirewallFacts? Firewall { get; init; }
}

/// <summary>
/// 2026-12-15 (G-WAF «Public route without its own firewall policy»): what the infrastructure source says about web application firewalls.
/// Names and references only: no rule bodies, no values. Production is removed by <see cref="InfrastructureProduction.Hide"/> like every fact.
/// </summary>
public sealed record InfrastructureFirewallFacts
{
    /// <summary>Declared WAF policies (Application Gateway, Front Door, API gateway), with the paths they make an exception or exclusion for.</summary>
    public List<InfrastructureFirewallPolicy> Policies { get; init; } = [];
    /// <summary>WAF policies the source removes on purpose (Terraform <c>removed {}</c>).</summary>
    public List<InfrastructureRemovedDeclaration> Removed { get; init; } = [];
    /// <summary>Internet-facing routes: gateway path rules, Front Door routes, and apps with external ingress.</summary>
    public List<InfrastructurePublicRoute> PublicRoutes { get; init; } = [];
    /// <summary>Ids of the gateways (Application Gateway, Front Door, API Management) declared in this source; none = their routing lives elsewhere.</summary>
    public List<string> Gateways { get; init; } = [];
}

/// <summary>A WAF policy as declared. <see cref="ExceptionPaths"/>: request paths it skips rules for («/scim/v2/»), as written.</summary>
public sealed record InfrastructureFirewallPolicy(string Id, string ResourceType, string LogicalName, string File, int Line)
{
    public List<string> ExceptionPaths { get; init; } = [];
    /// <summary>Declared under count/for_each: it may not exist in every environment.</summary>
    public bool Conditional { get; init; }
}

/// <summary>A declaration the source removes on purpose (<c>removed { from = … }</c>); <see cref="Destroy"/> true = it is destroyed, not only forgotten.</summary>
public sealed record InfrastructureRemovedDeclaration(string From, string ResourceType, string LogicalName, bool Destroy, string File, int Line);

/// <summary>One internet-facing route. <see cref="PolicyReference"/>: the WAF policy the route or its listener names; null = none named.</summary>
/// <param name="Kind">«Gateway path rule», «Front Door route» or «App with external ingress».</param>
public sealed record InfrastructurePublicRoute(string Id, string Kind, string Name, string File, int Line)
{
    public List<string> Paths { get; init; } = [];
    public string? PolicyReference { get; init; }
    public SourceEnvironmentLabel? Environment { get; init; }
}

// ── Configuration ───────────────────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConfigurationCategory { Authentication, Authorization, Api, Database, Messaging, Storage, Observability, Networking, FeatureFlags, Performance, Security, ExternalSystems, RuntimeEnvironment, Unknown }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConfigurationValueKind { Empty, Boolean, Number, Text, Url, Identifier, EntityName, Collection, ConnectionString, Secret, SecretReference, Placeholder, Unknown }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ConfigurationSensitivity { None, Sensitive, SecretReference }

public sealed record ConfigurationFile
{
    public string Path { get; init; } = "";
    /// <summary>"json", "yaml", "properties", "env", "xml".</summary>
    public string Format { get; init; } = "";
    /// <summary>"ASP.NET Core appsettings", "launchSettings", "Docker Compose", "Helm values", "Kubernetes ConfigMap", "Terraform variables" …</summary>
    public string Technology { get; init; } = "";
    public SourceEnvironmentLabel Environment { get; init; } = SourceEnvironmentLabel.Default;
    /// <summary>How the environment was decided ("file-name suffix", "launch profile variable", "none") — a suffix is not a deployed environment.</summary>
    public string EnvironmentBasis { get; init; } = "none";
    public string? Component { get; init; }
    public int Entries { get; init; }
    public bool Parsed { get; init; } = true;
    public string? Note { get; init; }
}

public sealed record ConfigurationEntry
{
    public string Id { get; init; } = "";
    public string Key { get; init; } = "";
    /// <summary>Lower-case, ':'-separated ("__" and "." folded) so the same key matches across formats.</summary>
    public string NormalizedKey { get; init; } = "";
    public ConfigurationCategory Category { get; init; } = ConfigurationCategory.Unknown;
    public ConfigurationValueKind ValueKind { get; init; } = ConfigurationValueKind.Unknown;
    /// <summary>Only for non-sensitive values that are safe to show (booleans, numbers, endpoint scheme+host+path, entity names, public ids).</summary>
    public string? ValuePreviewSafe { get; init; }
    public ConfigurationSensitivity Sensitivity { get; init; }
    public SourceEnvironmentLabel Environment { get; init; } = SourceEnvironmentLabel.Default;
    public string File { get; init; } = "";
    public int Line { get; init; }
    public string Technology { get; init; } = "";
    public string? Component { get; init; }
    public ArchitectureEvidenceState EvidenceState { get; init; } = ArchitectureEvidenceState.Confirmed;
    /// <summary>Normalized identities the value refers to ("host:orders.servicebus.windows.net", "entity:orders") — used for cross-domain links.</summary>
    public List<string> References { get; init; } = [];
}

/// <summary>Same environment, same normalized key, materially different values in two files. Values are never shown; different
/// environments are variants, not conflicts.</summary>
public sealed record ConfigurationConflict(string NormalizedKey, SourceEnvironmentLabel Environment, List<string> Files, string Detail);

public sealed record ConfigurationEvidence : SourceDomainResult
{
    public List<ConfigurationFile> Files { get; init; } = [];
    public List<ConfigurationEntry> Entries { get; init; } = [];
    public List<SourceEnvironmentLabel> Environments { get; init; } = [];
    public List<ConfigurationConflict> Conflicts { get; init; } = [];
    public bool Truncated { get; init; }
}

// ── CI/CD ───────────────────────────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PipelinePlatform { AzurePipelines, GitHubActions, GitLabCi, Jenkins }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PipelineStepKind
{
    Restore, Build, UnitTest, IntegrationTest, FrontendTest, E2ETest, AccessibilityTest, Test, Coverage, StaticAnalysis, DependencyScan, SecurityScan, Sbom,
    ContainerBuild, ContainerPush, Publish, InfrastructureDeploy, InfrastructurePlan, ApplicationDeploy, DatabaseMigration, SecretRetrieval, Template, Other,
    // Analyzer v2: finer validation kinds and delivery mechanics (appended; earlier values keep their meaning).
    SmokeTest, ApiTest, ContractTest, PerformanceTest, HealthCheck, ArtifactDownload, Rollback, ManualApproval,
    // Analyzer v3: a repository script the step runs (python scripts/x.py, bash ./x.sh, Bash@3 filePath …).
    LocalScript,
}

/// <summary>A repository script a pipeline step runs (analyzer v3): its safe relative path, the interpreter, whether the step tolerates its
/// failure (|| echo, || true, continueOnError) and whether the path exists in the snapshot. The script text is never stored here.</summary>
public sealed record PipelineScriptReference(string Path, string Interpreter, bool FailureTolerated, bool ResolvedInSnapshot);

/// <summary>A trigger as written. Path filters show which source changes start the pipeline — not that it ran.</summary>
public sealed record PipelineTrigger
{
    /// <summary>"push", "pull-request", "schedule", "manual", "pipeline-resource", "none".</summary>
    public string Type { get; init; } = "";
    public List<string> BranchesInclude { get; init; } = [];
    public List<string> BranchesExclude { get; init; } = [];
    public List<string> PathsInclude { get; init; } = [];
    public List<string> PathsExclude { get; init; } = [];
    public string? Schedule { get; init; }
    public int Line { get; init; }
    /// <summary>Analyzer v2: for Type "none", which trigger key is switched off ("push" for trigger: none, "pull-request" for pr: none).</summary>
    public string? Disables { get; init; }
}

public sealed record PipelineStage(string Name, string? DisplayName, List<string> DependsOn, bool Deployment, string? Environment, int Line)
{
    /// <summary>False when the stage has no dependsOn key: Azure Pipelines then runs it after the previous stage. "dependsOn: []" is declared and empty (parallel).</summary>
    public bool DependsOnDeclared { get; init; }
    /// <summary>The condition as written (safe expression text), null for the default succeeded().</summary>
    public string? Condition { get; init; }
    /// <summary>Position among the stages of this file (0-based), the order Azure uses for implicit dependencies.</summary>
    public int Order { get; init; }
}

/// <summary>A job as written: its stage, explicit dependencies (jobs in a stage run in parallel unless dependsOn says otherwise), condition and
/// continueOnError. Deployment jobs name an environment. Analyzer v2.</summary>
public sealed record PipelineJob
{
    public string Name { get; init; } = "";
    public string? DisplayName { get; init; }
    public string? Stage { get; init; }
    public List<string> DependsOn { get; init; } = [];
    public bool DependsOnDeclared { get; init; }
    public string? Condition { get; init; }
    public bool Deployment { get; init; }
    public string? Environment { get; init; }
    public string? Strategy { get; init; }
    public bool ContinueOnError { get; init; }
    public int Order { get; init; }
    public int Line { get; init; }
}

/// <summary>An artifact a step consumes: Source "current" (this run), a pipeline-resource alias, or "pipeline:{name}" (a specific pipeline). Analyzer v2.</summary>
public sealed record PipelineArtifactUse(string Artifact, string Source);

/// <summary>A pipeline or repository resource as declared. A pipeline resource with a trigger starts this pipeline when that pipeline completes. Analyzer v2.</summary>
public sealed record PipelineResource
{
    /// <summary>"pipeline" or "repository".</summary>
    public string Kind { get; init; } = "";
    public string Alias { get; init; } = "";
    /// <summary>The CI system's pipeline name (pipeline resources) or repository name (repository resources) as written.</summary>
    public string Source { get; init; } = "";
    public string? Project { get; init; }
    public string? RepositoryType { get; init; }
    public string? Ref { get; init; }
    public bool TriggerDeclared { get; init; }
    public List<string> TriggerBranches { get; init; } = [];
    public int Line { get; init; }
}

/// <summary>Where a template is used: level (stages/jobs/steps/extends/variables), the including stage/job, whether it resolved to a file in the
/// snapshot, the repository alias for "file@alias", and literal parameter values (safe scalars only). Analyzer v2.</summary>
public sealed record PipelineTemplateUse
{
    public string Template { get; init; } = "";
    public string? ResolvedPath { get; init; }
    public string? RepositoryAlias { get; init; }
    public string Level { get; init; } = "";
    public string? Stage { get; init; }
    public string? Job { get; init; }
    public Dictionary<string, string> Parameters { get; init; } = [];
    public int Line { get; init; }
    public int Order { get; init; }
    public bool Resolved => ResolvedPath is not null;
}

public sealed record PipelineStep
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public PipelineStepKind Kind { get; init; }
    /// <summary>The tool/command family detected ("dotnet test", "terraform apply", "AzureCLI@2") — never the script text.</summary>
    public string Tool { get; init; } = "";
    public string? Stage { get; init; }
    public string? Job { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? Environment { get; init; }
    /// <summary>Safe targets the step names (IaC directory, var-file, chart path, test project path).</summary>
    public List<string> Targets { get; init; } = [];
    public int Line { get; init; }
    public string ExecutionState { get; init; } = SourceDomainText.StepNotExecuted;
    /// <summary>Analyzer v2: the step's condition (safe expression text), continueOnError, deployment-strategy phase, artifacts it publishes and consumes.</summary>
    public string? Condition { get; init; }
    public bool ContinueOnError { get; init; }
    public string? StrategyPhase { get; init; }
    public List<string> ArtifactsPublished { get; init; } = [];
    public List<PipelineArtifactUse> ArtifactsConsumed { get; init; } = [];
    /// <summary>Position among the steps of its job (0-based): steps of a job run in order.</summary>
    public int Order { get; init; }
    /// <summary>Analyzer v3: the repository script a LocalScript step runs.</summary>
    public PipelineScriptReference? Script { get; init; }
    /// <summary>Analyzer v5: what a .NET build or test step selects (project, solution, pattern, filter, result format), as written.</summary>
    public PipelineProjectSelection? Selection { get; init; }
    /// <summary>Analyzer v5: a PublishTestResults step (or a test-report action): the format and the result files it publishes.</summary>
    public PipelineTestResultsPublish? ResultsPublish { get; init; }
}

/// <summary>
/// Analyzer v5 (2026-12-14, test-lead audit: «which tests does each pipeline really run?»): what a .NET build or test step selects, as written
/// in the step — never resolved here and never the script text. Pipeline variables and template parameters stay as written («$(solution)»);
/// Pipeline Review substitutes the literal ones it knows and resolves the targets against the snapshot's projects and solutions.
/// </summary>
public sealed record PipelineProjectSelection
{
    /// <summary>«dotnet test», «dotnet build», «DotNetCoreCLI test», «DotNetCoreCLI build», «VSTest».</summary>
    public string Command { get; init; } = "";
    /// <summary>Project, solution, folder or assembly paths and patterns as written («Aspire.Tests/Aspire.Tests.csproj», «**/*Tests.csproj»,
    /// «**\*Tests*.dll»); a leading «!» excludes (VSTest). Empty: the project or solution in the working directory.</summary>
    public List<string> Targets { get; init; } = [];
    /// <summary>The step's working directory as written (may hold «$(variable)»); null = the repository root.</summary>
    public string? WorkingDirectory { get; init; }
    /// <summary>The «--filter» / VSTest «testFiltercriteria» expression (display-safe).</summary>
    public string? Filter { get; init; }
    /// <summary>Result formats the step produces: «trx», «junit», «html» …</summary>
    public List<string> ResultFormats { get; init; } = [];
    /// <summary>What asks for them: «--report-trx», «--logger trx», «VSTest task», «DotNetCoreCLI publishTestResults».</summary>
    public string? ResultsOption { get; init; }
    /// <summary>The task publishes its own results to the run (VSTest; DotNetCoreCLI test unless publishTestResults is false).</summary>
    public bool PublishesResults { get; init; }
    /// <summary>«--no-build»: the step runs what an earlier step built.</summary>
    public bool NoBuild { get; init; }
}

/// <summary>Analyzer v5: a step that publishes test results to the run (PublishTestResults; a GitHub test-report action): the format and file patterns.</summary>
public sealed record PipelineTestResultsPublish(string Format, List<string> Files);

/// <summary>Analyzer v5: an environment variable that test code checks before it runs a test («Assert.SkipUnless(Environment.GetEnvironmentVariable(
/// "M2LB_RUN_E2E") == "1", …)»): the variable, the value it compares with (null when not a literal) and where.</summary>
public sealed record TestOptInSwitch(string Variable, string? Value, string File, int Line);

/// <summary>Analyzer v5: a .NET project of the snapshot as the test-run reading needs it — test or not, why, framework, whether it has the
/// TRX report extension, which runner «dotnet test» uses for it and the opt-in switches in its test code.</summary>
public sealed record DotNetProjectInfo
{
    public string Path { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsTest { get; init; }
    /// <summary>Why it is a test project: «IsTestProject», «Microsoft.NET.Test.Sdk», «xunit.v3», «name ends in .Tests» …</summary>
    public string? TestBasis { get; init; }
    /// <summary>«xUnit v3», «xUnit», «NUnit», «MSTest», «TUnit».</summary>
    public string? Framework { get; init; }
    /// <summary>References Microsoft.Testing.Extensions.TrxReport (in the project or a Directory.Build.props above it), or uses MSTest.Sdk.</summary>
    public bool TrxReport { get; init; }
    /// <summary>«Microsoft.Testing.Platform» or «VSTest» when the files say which runner «dotnet test» uses; null when they do not.</summary>
    public string? Runner { get; init; }
    /// <summary>Where the runner is set: «global.json», «TestingPlatformDotnetTestSupport in the project» …</summary>
    public string? RunnerBasis { get; init; }
    public List<TestOptInSwitch> OptIns { get; init; } = [];
}

/// <summary>Analyzer v5: a solution file (.sln or .slnx) and the project paths it lists, normalized to snapshot paths (a path outside the snapshot is kept as written).</summary>
public sealed record DotNetSolutionInfo(string Path, List<string> Projects);

public sealed record PipelineDefinition
{
    public string Id { get; init; } = "";
    public PipelinePlatform Platform { get; init; }
    public string File { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>True for a template file included by other pipelines (not runnable on its own).</summary>
    public bool IsTemplate { get; init; }
    public List<PipelineTrigger> Triggers { get; init; } = [];
    public List<PipelineStage> Stages { get; init; } = [];
    public List<string> Jobs { get; init; } = [];
    public List<PipelineStep> Steps { get; init; } = [];
    public List<string> Environments { get; init; } = [];
    public List<string> Artifacts { get; init; } = [];
    public List<string> Templates { get; init; } = [];
    /// <summary>Names only: variable groups, secret variables, Key Vault tasks, secrets.X references. Values are never read.</summary>
    public List<string> SecretReferences { get; init; } = [];
    public List<string> VariableNames { get; init; } = [];
    public bool UsesFederatedCredentials { get; init; }
    public bool ApprovalsDeclared { get; init; }
    /// <summary>Analyzer v2: jobs with dependencies/conditions, pipeline and repository resources, and every template use.</summary>
    public List<PipelineJob> JobDetails { get; init; } = [];
    public List<PipelineResource> Resources { get; init; } = [];
    public List<PipelineTemplateUse> TemplateUses { get; init; } = [];
    /// <summary>Template parameter names this file declares (template files).</summary>
    public List<string> Parameters { get; init; } = [];
    /// <summary>Literal (safe) default values of declared template parameters.</summary>
    public Dictionary<string, string> ParameterDefaults { get; init; } = [];
    /// <summary>Analyzer v5: pipeline variables whose value is a plain path or name («solution: Aspire.slnx», «moduleDir: Aspire») — so a step's
    /// «$(solution)» can be resolved. Nothing that looks like a secret or an expression.</summary>
    public Dictionary<string, string> PathVariables { get; init; } = [];
    /// <summary>Analyzer v5: test opt-in variables (<see cref="DotNetProjectInfo.OptIns"/>) this file sets («M2LB_RUN_E2E: 1» under env/variables).</summary>
    public List<string> OptInsSet { get; init; } = [];
}

public sealed record PipelineEvidence : SourceDomainResult
{
    public List<PipelineDefinition> Pipelines { get; init; } = [];
    /// <summary>Dependency-update automation configuration found beside the pipelines (Renovate, Dependabot) — file names only.</summary>
    public List<string> DependencyAutomation { get; init; } = [];
    /// <summary>Analyzer v5: every .NET project of the snapshot (test projects with framework, TRX extension, runner and opt-ins).</summary>
    public List<DotNetProjectInfo> Projects { get; init; } = [];
    /// <summary>Analyzer v5: every .sln/.slnx of the snapshot and the projects it lists.</summary>
    public List<DotNetSolutionInfo> Solutions { get; init; } = [];
}

// ── Contracts / schemas ─────────────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceContractType { OpenApi, GraphQlSchema, GraphQlOperations, AsyncApi, JsonSchema, XmlSchema, Protobuf, MessageContract, GeneratedClient }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContractCompatibilityConcern { PotentiallyBreaking, PotentiallyCompatible, NeedsReview }

public sealed record XmlSchemaRestrictionEvidence(string Facet, string Value);
public sealed record XmlSchemaElementEvidence(string Path, string QualifiedName, string? Type, decimal MinOccurs, string MaxOccurs,
    bool Nillable, string? DefaultValue, string? FixedValue, string? Documentation, List<XmlSchemaRestrictionEvidence> Restrictions,
    string Compositor = "sequence");
public sealed record XmlSchemaAttributeEvidence(string Path, string QualifiedName, string? Type, string Use, string? DefaultValue,
    string? FixedValue, List<XmlSchemaRestrictionEvidence> Restrictions);
public sealed record XmlSchemaTypeEvidence(string QualifiedName, string Kind, string? BaseType, List<XmlSchemaRestrictionEvidence> Restrictions);
public sealed record XmlSchemaDependencyEvidence(string Kind, string? Namespace, string? SchemaLocation, bool ResolvedInSnapshot);
public sealed record XmlSchemaEvidence(string? TargetNamespace, string? ExplicitVersion, string VersionEvidence,
    List<XmlSchemaElementEvidence> Elements, List<XmlSchemaAttributeEvidence> Attributes, List<XmlSchemaTypeEvidence> Types, List<XmlSchemaDependencyEvidence> Dependencies);

/// <summary>A source or project file that names a contract's file literally. Kind: "Validator" (the referencing file also loads/validates a
/// schema), "Code reference", "Test code reference" or "Embedded resource" (a project file packages it). Literal names only — never a guess.</summary>
public sealed record SourceContractCodeReference(string File, int Line, string Kind, string? Component = null);

/// <summary>Reference kinds beyond a literal file name (2026-11-18): an XSD selected by namespace from a schema registry.</summary>
public static class SourceContractReferenceKinds
{
    public const string Validator = "Validator";
    /// <summary>Registered in a schema registry that validating code loads: registered for validation, chosen per message by namespace.</summary>
    public const string RegistryValidator = "Validator (schema registry)";
    /// <summary>Listed in a schema registry file (namespace or file name); declares the schema, says nothing about its use.</summary>
    public const string RegistryEntry = "Schema registry entry";
    public const string TestReference = "Test code reference";

    public static bool IsValidator(string kind) => kind is Validator or RegistryValidator;
}

public sealed record ContractField(string Name, string Type, bool Required);
public sealed record ContractTypeShape(string Name, string Kind, List<ContractField> Fields)
{
    /// <summary>Enum members (GraphQL enum, OpenAPI enum schema). Declared names only.</summary>
    public List<string> Values { get; init; } = [];
}

/// <summary>A declared operation parameter: where it goes (path, query, header, cookie, GraphQL argument), whether it is required and its
/// declared type. A declared example/default/enum value is kept only when it is a short scalar the analyzer's redaction leaves unchanged and the
/// parameter is not credential-like — it can then pre-fill a scenario's runtime value (never Test Data by itself).</summary>
public sealed record ContractParameter(string Name, string In, bool Required, string? Type)
{
    public bool HasExample { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Example { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Default { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Enum { get; init; }
}

/// <summary>"GET /orders/{id}", "query orders", "rpc GetOrder", "publish orders.created". The detail properties are recorded by newer analyzers;
/// older snapshots keep only <see cref="Parameters"/> (names) and are never re-parsed.</summary>
public sealed record ContractOperation(string Name, string Kind, string? Path, List<string> Parameters)
{
    public string? OperationId { get; init; }
    public string? Summary { get; init; }
    public List<string> Tags { get; init; } = [];
    public List<ContractParameter> ParameterDetails { get; init; } = [];
    /// <summary>Request body media types (application/json, application/xml, multipart/form-data …); empty when there is no body.</summary>
    public List<string> RequestContentTypes { get; init; } = [];
    public bool RequestBodyRequired { get; init; }
    /// <summary>The request body schema/type name (OpenAPI component, GraphQL input type), when declared by reference.</summary>
    public string? RequestSchema { get; init; }
    /// <summary>Documented response codes ("200", "404", "default").</summary>
    public List<string> ResponseCodes { get; init; } = [];
    /// <summary>Response code → declared JSON body schema/type name ("Child", "[Child]", "object"), when the response declares one.</summary>
    public Dictionary<string, string> ResponseSchemas { get; init; } = [];
    /// <summary>Security requirement scheme names (bearer, oauth2 …) — names only, never credentials.</summary>
    public List<string> Security { get; init; } = [];
    /// <summary>GraphQL: the field's result type ("Person!", "[Child]").</summary>
    public string? ResultType { get; init; }
    public bool HasExamples { get; init; }
    /// <summary>True when the analyzer recorded the detail properties (absent for older snapshots).</summary>
    public bool Detailed { get; init; }
    /// <summary>OpenAPI <c>deprecated: true</c> / GraphQL <c>@deprecated</c> root field.</summary>
    public bool Deprecated { get; init; }
}

public sealed record SourceContract
{
    public string Id { get; init; } = "";
    public SourceContractType Type { get; init; }
    public string Name { get; init; } = "";
    public string? Version { get; init; }
    public string File { get; init; } = "";
    public int Line { get; init; }
    public string Format { get; init; } = "";
    /// <summary>The component whose project holds the contract, when evidence supports it; never assumed for a shared folder.</summary>
    public string? Producer { get; init; }
    public string? ProducerBasis { get; init; }
    public List<string> ConsumerHints { get; init; } = [];
    /// <summary>Code/project files naming this contract's file (analyzer v2+; empty in older snapshots, which did not record them).</summary>
    public List<SourceContractCodeReference> CodeReferences { get; init; } = [];
    public List<ContractOperation> Operations { get; init; } = [];
    public List<ContractTypeShape> Types { get; init; } = [];
    /// <summary>Declared servers (OpenAPI 3 <c>servers[].url</c> with variable defaults applied; Swagger 2 <c>schemes://host/basePath</c>). Metadata only:
    /// never a runtime host by itself.</summary>
    public List<string> Servers { get; init; } = [];
    public XmlSchemaEvidence? XmlSchema { get; init; }
    public ArchitectureEvidenceState EvidenceState { get; init; } = ArchitectureEvidenceState.Confirmed;
    public DomainSupport ParseSupport { get; init; } = DomainSupport.Supported;
    public List<string> Limitations { get; init; } = [];
    public string RuntimeState { get; init; } = SourceDomainText.ContractNotVerified;
}

public sealed record ContractEvidence : SourceDomainResult
{
    public List<SourceContract> Contracts { get; init; } = [];
    /// <summary>Altinn 3 apps whose source is in the snapshot: application metadata, the form data type, its schema and the process tasks.</summary>
    public List<BirkNext.Integrations.AltinnContractSnapshot> AltinnApps { get; init; } = [];
}

// ── Cross-domain relationships ──────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceEvidenceLinkType
{
    ApplicationUsesInfrastructureResource, ApplicationUsesDatastore, ConfigurationReferencesInfrastructureResource, PipelineDeploysInfrastructure,
    PipelineRunsTests, ContractProducedByComponent, ContractConsumedByComponent, TelemetryConfiguredForComponent,
}

/// <summary>A typed, source-derived relationship between evidence of two domains. Unresolved = no matching declaration found in the
/// selected source (it may be managed elsewhere) — neutral, never "missing".</summary>
public sealed record SourceEvidenceLink
{
    public string Id { get; init; } = "";
    public SourceEvidenceLinkType Type { get; init; }
    public string FromId { get; init; } = "";
    public string FromLabel { get; init; } = "";
    public string? ToId { get; init; }
    public string ToLabel { get; init; } = "";
    public ArchitectureEvidenceState State { get; init; }
    public string Basis { get; init; } = "";
    public bool Resolved => ToId is not null;
}

/// <summary>One environment as several formats name it. Confirmed only when a file explicitly links them (e.g. a pipeline passes the var-file).</summary>
public sealed record SourceEnvironmentMapping
{
    public SourceEnvironmentKind Kind { get; init; }
    public List<string> RawLabels { get; init; } = [];
    public List<string> ConfigurationFiles { get; init; } = [];
    public List<string> InfrastructureFiles { get; init; } = [];
    public List<string> PipelineEnvironments { get; init; } = [];
    public ArchitectureEvidenceState State { get; init; }
    public string Basis { get; init; } = "";
}

/// <summary>One layer of source observability evidence. Runtime telemetry is always its own layer and never assessed here.</summary>
public sealed record SourceObservabilityLayer(string Layer, string State, string Detail, int Items);

public sealed record CrossDomainEvidence : SourceDomainResult
{
    public List<SourceEvidenceLink> Links { get; init; } = [];
    public List<SourceEnvironmentMapping> EnvironmentMappings { get; init; } = [];
    public List<SourceObservabilityLayer> ObservabilityLayers { get; init; } = [];
}

/// <summary>
/// 2026-12-15 (I-ALERT «Alert defined in the repo but not deployed»): the alert and monitoring definitions an app repository describes — KQL
/// queries, alert-rule JSON and workbook JSON under an alerts or monitoring folder. Names and identities only (the service folder, container app
/// names, log categories and role names the queries filter on); never a query body. Production files are never read.
/// </summary>
public sealed record AlertDefinitionFacts
{
    public int ReaderVersion { get; init; } = 1;
    public List<AlertDefinitionFile> Definitions { get; init; } = [];
}

/// <summary>One alert definition file. <see cref="Service"/>: the top folder it belongs to («OrderWorker»); <see cref="Kind"/>: «Query», «Alert rules» or
/// «Workbook»; <see cref="Identities"/>: the names a deployed alert rule would carry (service, container app, log category, role name).</summary>
public sealed record AlertDefinitionFile(string Service, string Kind, string Name, string File, int Line)
{
    public List<string> Identities { get; init; } = [];
}

/// <summary>All reusable source-evidence domains of ONE immutable source snapshot (null on snapshots analyzed before they existed).</summary>
public sealed record SourceEvidenceDomainsSnapshot
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SourceSnapshotId { get; init; }
    public string SourceFingerprint { get; init; } = "";
    public int Version { get; init; } = 1;
    public DateTimeOffset ExtractedAt { get; init; }
    public List<DomainAnalyzerInfo> Analyzers { get; init; } = [];
    public List<DomainCapability> Capabilities { get; init; } = [];
    public List<SourceFileRoleSummary> FileRoles { get; init; } = [];
    public InfrastructureEvidence Infrastructure { get; init; } = new() { Domain = SourceEvidenceDomain.Infrastructure };
    public ConfigurationEvidence Configuration { get; init; } = new() { Domain = SourceEvidenceDomain.Configuration };
    public PipelineEvidence CiCd { get; init; } = new() { Domain = SourceEvidenceDomain.CiCd };
    public ContractEvidence Contracts { get; init; } = new() { Domain = SourceEvidenceDomain.Contracts };
    public CrossDomainEvidence CrossDomain { get; init; } = new() { Domain = SourceEvidenceDomain.CrossDomain };
    /// <summary>Configuration values the artifacts declare under generic semantic keys (null on snapshots analyzed before it existed).</summary>
    public SourceConfigurationValuesEvidence? ConfigurationValues { get; init; }
    /// <summary>2026-12-15 (I-ALERT): alert and monitoring definitions an app repository describes (KQL queries, alert-rule and workbook JSON).
    /// Null on snapshots analysed before they were read (a limit, never «none described»).</summary>
    public AlertDefinitionFacts? AlertDefinitions { get; init; }

    [JsonIgnore] public IEnumerable<SourceDomainResult> Domains => [Infrastructure, Configuration, CiCd, Contracts, CrossDomain];
}

// ── Source evidence change (snapshot A vs B) ────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceEvidenceChangeKind { Added, Removed, Changed }

/// <summary>Contract-specific change classes; only a compatibility rule may call one breaking.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContractChangeClass { None, OperationAdded, OperationRemoved, FieldAddedOptional, FieldAddedRequired, FieldRemoved, TypeChanged, RequirednessChanged, TypeAdded, TypeRemoved,
    CardinalityChanged, RestrictionChanged, NamespaceChanged, ImportChanged, VersionChanged, EnumValueAdded, EnumValueRemoved, OrderChanged,
    ParameterAddedRequired, ParameterAddedOptional, ParameterRemoved, ParameterChanged, RequestBodyChanged, ResponseChanged, SecurityChanged, Deprecated, ServersChanged }

public sealed record SourceEvidenceChange(SourceEvidenceDomain Domain, SourceEvidenceChangeKind Kind, string Area, string Key, string Name, string Detail,
    ContractChangeClass ContractChange = ContractChangeClass.None, ContractCompatibilityConcern? CompatibilityConcern = null);

/// <summary>
/// Compares the evidence domains of two snapshots by stable keys. A difference is a SOURCE change ("Infrastructure source change") —
/// never Terraform/runtime drift, which compares source with deployed state. Nothing of the older snapshot is merged into the newer one.
/// </summary>
public static class SourceEvidenceDiff
{
    public const string Label = "Source evidence change — the two source snapshots differ. This is not runtime or deployment drift.";

    public static List<SourceEvidenceChange> Compare(SourceEvidenceDomainsSnapshot previous, SourceEvidenceDomainsSnapshot current)
    {
        var changes = new List<SourceEvidenceChange>();
        void Diff<T>(SourceEvidenceDomain domain, string area, IEnumerable<T> before, IEnumerable<T> after, Func<T, string> key, Func<T, string> name, Func<T, string> signature)
        {
            var b = before.GroupBy(key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var a = after.GroupBy(key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var (k, item) in a.Where(x => !b.ContainsKey(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal)) changes.Add(new(domain, SourceEvidenceChangeKind.Added, area, k, name(item), signature(item)));
            foreach (var (k, item) in b.Where(x => !a.ContainsKey(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal)) changes.Add(new(domain, SourceEvidenceChangeKind.Removed, area, k, name(item), signature(item)));
            foreach (var (k, item) in a.Where(x => b.ContainsKey(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal))
                if (signature(item) != signature(b[k])) changes.Add(new(domain, SourceEvidenceChangeKind.Changed, area, k, name(item), $"{signature(b[k])} → {signature(item)}"));
        }
        static string Settings(InfrastructureResource r) => string.Join(", ", r.Settings.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}={s.Value}"));
        Diff(SourceEvidenceDomain.Infrastructure, "Resource", previous.Infrastructure.Resources, current.Infrastructure.Resources, r => r.Id, r => r.LogicalName,
            r => $"{r.ResourceType} · {r.DeclaredName ?? "(name not resolved)"} · {Settings(r)}");
        Diff(SourceEvidenceDomain.Infrastructure, "Module", previous.Infrastructure.Modules, current.Infrastructure.Modules, m => m.Id, m => m.Name, m => $"{m.Source} · {m.Version}");
        Diff(SourceEvidenceDomain.Infrastructure, "Remote state", previous.Infrastructure.RemoteStates, current.Infrastructure.RemoteStates, r => r.Id, r => r.Name,
            r => $"{r.SourceLayer ?? "(source layer not resolved)"} · outputs {string.Join(", ", r.ReferencedOutputs.Order(StringComparer.Ordinal))}");
        // Automation is compared only when both snapshots had the script provider; otherwise every script would look "added".
        if (previous.Infrastructure.AutomationAnalyzed && current.Infrastructure.AutomationAnalyzed)
        {
            Diff(SourceEvidenceDomain.Infrastructure, "Validation check", previous.Infrastructure.Checks, current.Infrastructure.Checks, c => c.Id, c => c.Name,
                c => $"{InfrastructureAutomationText.Label(c.Type)} · {InfrastructureAutomationText.Label(c.Enforcement)} · scope {c.Scope} · rules {string.Join(" | ", c.Rules)}");
            Diff(SourceEvidenceDomain.Infrastructure, "Infrastructure script", previous.Infrastructure.Scripts, current.Infrastructure.Scripts, s => s.Id, s => s.Path,
                s => $"{InfrastructureAutomationText.Label(s.PrimaryPurpose)} · commands {string.Join(",", s.Commands.Select(c => c.Subcommand is null ? c.Command : $"{c.Command} {c.Subcommand}").Distinct().Order(StringComparer.Ordinal))} · outputs {string.Join(",", s.Outputs.Select(o => o.Path).Distinct().Order(StringComparer.Ordinal))} · concepts {string.Join(",", s.TerraformConcepts.Order(StringComparer.Ordinal))}");
            Diff(SourceEvidenceDomain.Infrastructure, "Script invocation", previous.Infrastructure.ScriptInvocations, current.Infrastructure.ScriptInvocations, i => $"{i.Source}|{i.Reference}|{i.ScriptId}", i => i.ScriptId,
                i => $"{i.Source} {i.Reference} · {InfrastructureAutomationText.Label(i.Blocking)}");
            Diff(SourceEvidenceDomain.Infrastructure, "Generated artifact", previous.Infrastructure.GeneratedArtifacts, current.Infrastructure.GeneratedArtifacts, a => a.Id, a => a.Name,
                a => $"{a.Kind} · {a.PathTemplate} · by {a.GeneratedBy}");
        }
        Diff(SourceEvidenceDomain.Configuration, "Key", previous.Configuration.Entries, current.Configuration.Entries, e => $"{e.File}|{e.NormalizedKey}", e => e.Key,
            e => $"{e.ValueKind} · {(e.Sensitivity == ConfigurationSensitivity.None ? e.ValuePreviewSafe ?? "(value not shown)" : "(sensitive — value not shown)")}");
        Diff(SourceEvidenceDomain.CiCd, "Pipeline", previous.CiCd.Pipelines, current.CiCd.Pipelines, p => p.Id, p => p.Name,
            p => $"triggers {string.Join("; ", p.Triggers.Select(t => $"{t.Type} {string.Join(",", t.BranchesInclude)} {string.Join(",", t.PathsInclude)}".Trim()))} · steps {string.Join(", ", p.Steps.Select(s => s.Kind).Distinct().Order())}");
        foreach (var contract in current.Contracts.Contracts)
        {
            if (previous.Contracts.Contracts.FirstOrDefault(c => c.Id == contract.Id) is not { } before)
            { changes.Add(new(SourceEvidenceDomain.Contracts, SourceEvidenceChangeKind.Added, "Contract", contract.Id, contract.Name, $"{contract.Type} · {contract.Operations.Count} operation(s)")); continue; }
            changes.AddRange(CompareContract(before, contract));
        }
        foreach (var removed in previous.Contracts.Contracts.Where(p => current.Contracts.Contracts.All(c => c.Id != p.Id)))
            changes.Add(new(SourceEvidenceDomain.Contracts, SourceEvidenceChangeKind.Removed, "Contract", removed.Id, removed.Name, $"{removed.Type} · {removed.Operations.Count} operation(s)"));
        return changes;
    }

    /// <summary>Every change of one contract between two versions (operations, types, fields and — for XML Schemas — namespace, version, elements,
    /// cardinality, facets and dependencies). The single contract comparison used by Source Analysis, Impact Analysis and Schema Studio.</summary>
    public static List<SourceEvidenceChange> CompareContract(SourceContract before, SourceContract after)
    {
        var changes = ContractChanges(before, after);
        if (before.XmlSchema is { } previousXml && after.XmlSchema is { } currentXml) changes.AddRange(XmlSchemaChanges(before, previousXml, after, currentXml));
        return changes;
    }

    /// <summary>Operation, type and field changes of one contract, each with its change class. Compatibility rules are the consumer's.</summary>
    public static List<SourceEvidenceChange> ContractChanges(SourceContract before, SourceContract after)
    {
        var changes = new List<SourceEvidenceChange>();
        void Add(SourceEvidenceChangeKind kind, string area, string key, string detail, ContractChangeClass cls) =>
            changes.Add(new(SourceEvidenceDomain.Contracts, kind, area, $"{after.Id}|{key}", after.Name, detail, cls));
        var ops = before.Operations.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var op in after.Operations.Where(o => !ops.Contains(o.Name))) Add(SourceEvidenceChangeKind.Added, "Operation", op.Name, op.Name, ContractChangeClass.OperationAdded);
        foreach (var op in before.Operations.Where(o => after.Operations.All(a => a.Name != o.Name))) Add(SourceEvidenceChangeKind.Removed, "Operation", op.Name, op.Name, ContractChangeClass.OperationRemoved);
        var types = before.Types.ToDictionary(t => t.Name, StringComparer.Ordinal);
        foreach (var type in after.Types)
        {
            if (!types.TryGetValue(type.Name, out var old)) { Add(SourceEvidenceChangeKind.Added, "Type", type.Name, type.Name, ContractChangeClass.TypeAdded); continue; }
            var fields = old.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            foreach (var field in type.Fields)
            {
                if (!fields.TryGetValue(field.Name, out var was))
                    Add(SourceEvidenceChangeKind.Added, "Field", $"{type.Name}.{field.Name}", $"{type.Name}.{field.Name} ({(field.Required ? "required" : "optional")})",
                        field.Required ? ContractChangeClass.FieldAddedRequired : ContractChangeClass.FieldAddedOptional);
                else if (was.Type != field.Type) Add(SourceEvidenceChangeKind.Changed, "Field", $"{type.Name}.{field.Name}", $"{type.Name}.{field.Name}: {was.Type} → {field.Type}", ContractChangeClass.TypeChanged);
                else if (was.Required != field.Required) Add(SourceEvidenceChangeKind.Changed, "Field", $"{type.Name}.{field.Name}",
                    $"{type.Name}.{field.Name}: {(was.Required ? "required" : "optional")} → {(field.Required ? "required" : "optional")}", ContractChangeClass.RequirednessChanged);
            }
            foreach (var gone in old.Fields.Where(f => type.Fields.All(n => n.Name != f.Name))) Add(SourceEvidenceChangeKind.Removed, "Field", $"{type.Name}.{gone.Name}", $"{type.Name}.{gone.Name}", ContractChangeClass.FieldRemoved);
            foreach (var value in type.Values.Except(old.Values, StringComparer.Ordinal)) Add(SourceEvidenceChangeKind.Added, "Enum value", $"{type.Name}.{value}", $"{type.Name}.{value}", ContractChangeClass.EnumValueAdded);
            foreach (var value in old.Values.Except(type.Values, StringComparer.Ordinal)) Add(SourceEvidenceChangeKind.Removed, "Enum value", $"{type.Name}.{value}", $"{type.Name}.{value}", ContractChangeClass.EnumValueRemoved);
        }
        foreach (var gone in before.Types.Where(t => after.Types.All(a => a.Name != t.Name))) Add(SourceEvidenceChangeKind.Removed, "Type", gone.Name, gone.Name, ContractChangeClass.TypeRemoved);
        return changes;
    }

    /// <summary>
    /// Changes inside operations present in both versions (OpenAPI/GraphQL detail recorded by the analyzer): parameters added, removed or changed
    /// (type, requiredness, location), request body (requiredness, schema, media types) and success responses (codes removed, schema changed).
    /// Operations without recorded detail (older snapshots) are not compared. Complements <see cref="ContractChanges"/>, which it does not change.
    /// </summary>
    public static List<SourceEvidenceChange> OperationDetailChanges(SourceContract before, SourceContract after)
    {
        var changes = new List<SourceEvidenceChange>();
        void Add(SourceEvidenceChangeKind kind, ContractOperation op, string key, string detail, ContractChangeClass cls) =>
            changes.Add(new(SourceEvidenceDomain.Contracts, kind, "Operation detail", $"{after.Id}|{op.Name}|{key}", after.Name, $"{op.Name}: {detail}", cls));
        var previous = before.Operations.GroupBy(o => o.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var op in after.Operations)
        {
            if (!previous.TryGetValue(op.Name, out var was) || !was.Detailed || !op.Detailed) continue;
            var oldParams = was.ParameterDetails.GroupBy(p => (p.In, p.Name)).ToDictionary(g => g.Key, g => g.First());
            var newParams = op.ParameterDetails.GroupBy(p => (p.In, p.Name)).ToDictionary(g => g.Key, g => g.First());
            foreach (var (key, p) in newParams.Where(n => !oldParams.ContainsKey(n.Key)))
                Add(SourceEvidenceChangeKind.Added, op, $"param:{key.In}.{key.Name}", $"{(p.Required ? "required" : "optional")} {p.In} parameter {p.Name} added",
                    p.Required ? ContractChangeClass.ParameterAddedRequired : ContractChangeClass.ParameterAddedOptional);
            foreach (var (key, _) in oldParams.Where(o => !newParams.ContainsKey(o.Key)))
                Add(SourceEvidenceChangeKind.Removed, op, $"param:{key.In}.{key.Name}", $"{key.In} parameter {key.Name} removed", ContractChangeClass.ParameterRemoved);
            foreach (var (key, p) in newParams.Where(n => oldParams.ContainsKey(n.Key)))
            {
                var o = oldParams[key];
                if (o.Type != p.Type) Add(SourceEvidenceChangeKind.Changed, op, $"param:{key.In}.{key.Name}", $"{key.In} parameter {key.Name}: {o.Type ?? "(untyped)"} → {p.Type ?? "(untyped)"}", ContractChangeClass.ParameterChanged);
                if (o.Required != p.Required) Add(SourceEvidenceChangeKind.Changed, op, $"param:{key.In}.{key.Name}:required", $"{key.In} parameter {key.Name}: {(o.Required ? "required" : "optional")} → {(p.Required ? "required" : "optional")}", ContractChangeClass.ParameterChanged);
                if (!(o.Enum ?? []).SequenceEqual(p.Enum ?? [])) Add(SourceEvidenceChangeKind.Changed, op, $"param:{key.In}.{key.Name}:enum", $"{key.In} parameter {key.Name}: allowed values changed", ContractChangeClass.ParameterChanged);
            }
            if (was.RequestBodyRequired != op.RequestBodyRequired)
                Add(SourceEvidenceChangeKind.Changed, op, "body:required", $"request body {(op.RequestBodyRequired ? "became required" : "became optional")}", ContractChangeClass.RequestBodyChanged);
            if (was.RequestSchema != op.RequestSchema)
                Add(SourceEvidenceChangeKind.Changed, op, "body:schema", $"request body schema: {was.RequestSchema ?? "(none)"} → {op.RequestSchema ?? "(none)"}", ContractChangeClass.RequestBodyChanged);
            if (!was.RequestContentTypes.Order(StringComparer.Ordinal).SequenceEqual(op.RequestContentTypes.Order(StringComparer.Ordinal)))
                Add(SourceEvidenceChangeKind.Changed, op, "body:media", $"request media types: {string.Join(", ", was.RequestContentTypes)} → {string.Join(", ", op.RequestContentTypes)}", ContractChangeClass.RequestBodyChanged);
            foreach (var code in was.ResponseCodes.Where(c => c.StartsWith('2') && !op.ResponseCodes.Contains(c)))
                Add(SourceEvidenceChangeKind.Removed, op, $"response:{code}", $"success response {code} removed", ContractChangeClass.ResponseChanged);
            foreach (var (code, schema) in was.ResponseSchemas.Where(r => op.ResponseSchemas.TryGetValue(r.Key, out var now) && now != r.Value))
                Add(SourceEvidenceChangeKind.Changed, op, $"response:{code}:schema", $"response {code} schema: {schema} → {op.ResponseSchemas[code]}", ContractChangeClass.ResponseChanged);
            if (was.ResultType != op.ResultType)
                Add(SourceEvidenceChangeKind.Changed, op, "result", $"result type: {was.ResultType ?? "(none)"} → {op.ResultType ?? "(none)"}", ContractChangeClass.ResponseChanged);
            if (!was.Security.Order(StringComparer.Ordinal).SequenceEqual(op.Security.Order(StringComparer.Ordinal)))
                Add(SourceEvidenceChangeKind.Changed, op, "security", $"security: {(was.Security.Count == 0 ? "none" : string.Join(", ", was.Security))} → {(op.Security.Count == 0 ? "none" : string.Join(", ", op.Security))}", ContractChangeClass.SecurityChanged);
            if (!was.Deprecated && op.Deprecated) Add(SourceEvidenceChangeKind.Changed, op, "deprecated", "deprecated", ContractChangeClass.Deprecated);
        }
        if (!before.Servers.SequenceEqual(after.Servers, StringComparer.Ordinal) && (before.Servers.Count > 0 || after.Servers.Count > 0))
            changes.Add(new(SourceEvidenceDomain.Contracts, SourceEvidenceChangeKind.Changed, "Servers", $"{after.Id}|servers", after.Name,
                $"declared servers: {(before.Servers.Count == 0 ? "none" : string.Join(", ", before.Servers))} → {(after.Servers.Count == 0 ? "none" : string.Join(", ", after.Servers))}", ContractChangeClass.ServersChanged));
        return changes;
    }

    private static List<SourceEvidenceChange> XmlSchemaChanges(SourceContract beforeContract, XmlSchemaEvidence before, SourceContract afterContract, XmlSchemaEvidence after)
    {
        var changes = new List<SourceEvidenceChange>();
        void Add(SourceEvidenceChangeKind kind, string area, string key, string detail, ContractChangeClass changeClass, ContractCompatibilityConcern concern) =>
            changes.Add(new(SourceEvidenceDomain.Contracts, kind, area, $"{afterContract.Id}|{key}", afterContract.Name, detail, changeClass, concern));
        if (before.TargetNamespace != after.TargetNamespace)
            Add(SourceEvidenceChangeKind.Changed, "Namespace", "targetNamespace", $"Target namespace: {before.TargetNamespace ?? "(none)"} → {after.TargetNamespace ?? "(none)"}", ContractChangeClass.NamespaceChanged, ContractCompatibilityConcern.PotentiallyBreaking);
        if (before.ExplicitVersion != after.ExplicitVersion)
            Add(SourceEvidenceChangeKind.Changed, "Version", "version", $"Explicit schema version: {before.ExplicitVersion ?? "(not declared)"} → {after.ExplicitVersion ?? "(not declared)"}", ContractChangeClass.VersionChanged, ContractCompatibilityConcern.NeedsReview);

        var oldTypes = before.Types.GroupBy(t => t.QualifiedName).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var newTypes = after.Types.GroupBy(t => t.QualifiedName).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var type in newTypes.Where(p => !oldTypes.ContainsKey(p.Key)))
            Add(SourceEvidenceChangeKind.Added, "Named type", type.Key, $"Added named XSD type {type.Key}.", ContractChangeClass.TypeAdded, ContractCompatibilityConcern.PotentiallyCompatible);
        foreach (var type in oldTypes.Where(p => !newTypes.ContainsKey(p.Key)))
            Add(SourceEvidenceChangeKind.Removed, "Named type", type.Key, $"Removed named XSD type {type.Key}.", ContractChangeClass.TypeRemoved, ContractCompatibilityConcern.PotentiallyBreaking);
        foreach (var type in newTypes.Where(p => oldTypes.ContainsKey(p.Key)))
        {
            var old = oldTypes[type.Key]; var current = type.Value;
            if (old.Kind != current.Kind || old.BaseType != current.BaseType)
                Add(SourceEvidenceChangeKind.Changed, "Named type", type.Key, $"Named XSD type {type.Key} changed kind or base type.", ContractChangeClass.TypeChanged, ContractCompatibilityConcern.NeedsReview);
            if (old.Restrictions.OrderBy(r => r.Facet).ThenBy(r => r.Value).SequenceEqual(current.Restrictions.OrderBy(r => r.Facet).ThenBy(r => r.Value)) == false)
                Add(SourceEvidenceChangeKind.Changed, "Type restriction", type.Key, $"Simple-type facets changed for {type.Key}.", ContractChangeClass.RestrictionChanged, ContractCompatibilityConcern.NeedsReview);
        }

        static bool Required(XmlSchemaElementEvidence element) => element.MinOccurs > 0 && !element.Compositor.Contains("choice", StringComparison.Ordinal);
        var oldElements = before.Elements.GroupBy(e => e.Path).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var newElements = after.Elements.GroupBy(e => e.Path).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var (key, element) in newElements.Where(p => !oldElements.ContainsKey(p.Key)))
            Add(SourceEvidenceChangeKind.Added, "Element", key, $"Added {(Required(element) ? "declared required" : "optional or choice-bound")} element {element.Path} ({element.QualifiedName}).",
                Required(element) ? ContractChangeClass.FieldAddedRequired : ContractChangeClass.FieldAddedOptional,
                Required(element) ? ContractCompatibilityConcern.PotentiallyBreaking : ContractCompatibilityConcern.PotentiallyCompatible);
        foreach (var (key, element) in oldElements.Where(p => !newElements.ContainsKey(p.Key)))
            Add(SourceEvidenceChangeKind.Removed, "Element", key, $"Removed element {element.Path} ({element.QualifiedName}).", ContractChangeClass.FieldRemoved, ContractCompatibilityConcern.PotentiallyBreaking);
        foreach (var (key, current) in newElements.Where(p => oldElements.ContainsKey(p.Key)))
        {
            var old = oldElements[key];
            if (old.QualifiedName != current.QualifiedName && before.TargetNamespace == after.TargetNamespace)
                Add(SourceEvidenceChangeKind.Changed, "Element namespace", key, $"{current.Path}: {old.QualifiedName} → {current.QualifiedName}.", ContractChangeClass.NamespaceChanged, ContractCompatibilityConcern.NeedsReview);
            if (old.Type != current.Type) Add(SourceEvidenceChangeKind.Changed, "Element type", key, $"{current.Path}: {old.Type ?? "(anonymous)"} → {current.Type ?? "(anonymous)"}.", ContractChangeClass.TypeChanged, ContractCompatibilityConcern.NeedsReview);
            if (old.MinOccurs != current.MinOccurs || old.MaxOccurs != current.MaxOccurs)
            {
                var tightened = current.MinOccurs > old.MinOccurs || (old.MaxOccurs == "unbounded" && current.MaxOccurs != "unbounded") ||
                    (decimal.TryParse(old.MaxOccurs, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var oldMax) &&
                     decimal.TryParse(current.MaxOccurs, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var newMax) && newMax < oldMax);
                Add(SourceEvidenceChangeKind.Changed, "Cardinality", key, $"{current.Path}: [{old.MinOccurs}..{old.MaxOccurs}] → [{current.MinOccurs}..{current.MaxOccurs}].",
                    ContractChangeClass.CardinalityChanged, tightened ? ContractCompatibilityConcern.PotentiallyBreaking : ContractCompatibilityConcern.NeedsReview);
            }
            if (old.Nillable != current.Nillable || old.Restrictions.OrderBy(r => r.Facet).ThenBy(r => r.Value).SequenceEqual(current.Restrictions.OrderBy(r => r.Facet).ThenBy(r => r.Value)) == false)
                Add(SourceEvidenceChangeKind.Changed, "Restriction", key, $"Nullability or simple-type facets changed for {current.Path}.", ContractChangeClass.RestrictionChanged, ContractCompatibilityConcern.NeedsReview);
        }
        var oldDependencies = before.Dependencies.Select(d => $"{d.Kind}|{d.Namespace}|{d.SchemaLocation}|{d.ResolvedInSnapshot}").ToHashSet(StringComparer.Ordinal);
        var newDependencies = after.Dependencies.Select(d => $"{d.Kind}|{d.Namespace}|{d.SchemaLocation}|{d.ResolvedInSnapshot}").ToHashSet(StringComparer.Ordinal);
        if (!oldDependencies.SetEquals(newDependencies))
            Add(SourceEvidenceChangeKind.Changed, "Schema dependency", "imports/includes", "XSD import/include/redefine dependencies changed or resolution presence changed.", ContractChangeClass.ImportChanged, ContractCompatibilityConcern.NeedsReview);
        return changes;
    }
}

public static class SourceDomainText
{
    public const string SourceBoundary = "Source-derived evidence only. Deployed/runtime state is not verified here.";
    public const string DeclaredNotVerified = "Declared in source; existence not verified";
    public const string StepNotExecuted = "Defined in pipeline; execution not assessed";
    public const string ContractNotVerified = "Source contract; runtime compatibility not verified";
    public const string RuntimeNotAssessed = "Not assessed in Source Analysis";

    public static string Label(SourceDomainStatus status) => status switch
    {
        SourceDomainStatus.NotDetected => "Not detected",
        SourceDomainStatus.FailedAnalysis => "Analysis failed",
        _ => status.ToString(),
    };

    public static string Label(SourceEvidenceDomain domain) => domain switch
    {
        SourceEvidenceDomain.CiCd => "CI/CD",
        SourceEvidenceDomain.CrossDomain => "Cross-source relationships",
        _ => domain.ToString(),
    };

    public static string Label(SourceEnvironmentLabel env) => env.Kind == SourceEnvironmentKind.Default ? "Default" : string.IsNullOrEmpty(env.Raw) ? env.Kind.ToString() : env.Raw;

    public static string Label(ArchitectureEvidenceState state) => state == ArchitectureEvidenceState.StronglySupported ? "Strongly supported" : state.ToString();

    public static string Label(InfrastructureCategory category) => category switch
    {
        InfrastructureCategory.SecretStore => "Secret store",
        InfrastructureCategory.AccessControl => "Access control",
        InfrastructureCategory.ApiGateway => "API gateway",
        InfrastructureCategory.ContainerRegistry => "Container registry",
        InfrastructureCategory.ResourceContainer => "Resource container",
        _ => category.ToString(),
    };

    public static string Label(ConfigurationCategory category) => category switch
    {
        ConfigurationCategory.FeatureFlags => "Feature flags",
        ConfigurationCategory.ExternalSystems => "External systems",
        ConfigurationCategory.RuntimeEnvironment => "Runtime environment",
        _ => category.ToString(),
    };

    public static string Label(ConfigurationValueKind kind) => kind switch
    {
        ConfigurationValueKind.ConnectionString => "Connection string detected",
        ConfigurationValueKind.Secret => "Secret value detected (not shown)",
        ConfigurationValueKind.SecretReference => "Secret reference",
        ConfigurationValueKind.EntityName => "Entity name",
        _ => kind.ToString(),
    };

    public static string Label(PipelinePlatform platform) => platform switch
    {
        PipelinePlatform.AzurePipelines => "Azure Pipelines",
        PipelinePlatform.GitHubActions => "GitHub Actions",
        PipelinePlatform.GitLabCi => "GitLab CI",
        _ => platform.ToString(),
    };

    public static string Label(PipelineStepKind kind) => kind switch
    {
        PipelineStepKind.UnitTest => "Unit tests",
        PipelineStepKind.IntegrationTest => "Integration tests",
        PipelineStepKind.FrontendTest => "Frontend tests",
        PipelineStepKind.E2ETest => "E2E tests",
        PipelineStepKind.AccessibilityTest => "Accessibility tests",
        PipelineStepKind.Test => "Tests",
        PipelineStepKind.StaticAnalysis => "Static analysis",
        PipelineStepKind.DependencyScan => "Dependency scan",
        PipelineStepKind.SecurityScan => "Security scan",
        PipelineStepKind.Sbom => "SBOM",
        PipelineStepKind.ContainerBuild => "Container build",
        PipelineStepKind.ContainerPush => "Container push",
        PipelineStepKind.InfrastructureDeploy => "Infrastructure deploy",
        PipelineStepKind.InfrastructurePlan => "Infrastructure plan",
        PipelineStepKind.ApplicationDeploy => "Application deploy",
        PipelineStepKind.DatabaseMigration => "Database migration",
        PipelineStepKind.SecretRetrieval => "Secret retrieval",
        PipelineStepKind.LocalScript => "Repository script",
        _ => kind.ToString(),
    };

    public static string Label(SourceContractType type) => type switch
    {
        SourceContractType.OpenApi => "OpenAPI",
        SourceContractType.GraphQlSchema => "GraphQL schema",
        SourceContractType.GraphQlOperations => "GraphQL operations",
        SourceContractType.AsyncApi => "AsyncAPI",
        SourceContractType.JsonSchema => "JSON Schema",
        SourceContractType.XmlSchema => "XML Schema (XSD)",
        SourceContractType.MessageContract => "Message contract",
        SourceContractType.GeneratedClient => "Generated client",
        _ => type.ToString(),
    };

    public static string Label(SourceEvidenceLinkType type) => type switch
    {
        SourceEvidenceLinkType.ApplicationUsesInfrastructureResource => "Application ↔ Infrastructure",
        SourceEvidenceLinkType.ApplicationUsesDatastore => "Application ↔ Database",
        SourceEvidenceLinkType.ConfigurationReferencesInfrastructureResource => "Configuration ↔ Infrastructure",
        SourceEvidenceLinkType.PipelineDeploysInfrastructure => "Pipeline ↔ Infrastructure",
        SourceEvidenceLinkType.PipelineRunsTests => "Pipeline ↔ Tests",
        SourceEvidenceLinkType.ContractProducedByComponent => "Component ↔ Contract (producer)",
        SourceEvidenceLinkType.ContractConsumedByComponent => "Component ↔ Contract (consumer)",
        _ => "Component ↔ Telemetry",
    };
}
