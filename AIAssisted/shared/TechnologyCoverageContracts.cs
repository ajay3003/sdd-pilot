using System.Text.Json.Serialization;
using BirkNext.Applicability;

namespace BirkNext.Technology;

// ── Honest technology support ───────────────────────────────────────────────────────────────────────────────────────────
// One registry says, per technology and per dimension, how much BirkNext can actually do. A technology a project uses but BirkNext cannot
// analyze is a tool limitation (Unsupported), never a project-quality problem. Providers carry stable ids so results, docs and UI name the
// same thing. Levels describe what the code does today, not what a label suggests.

/// <summary>How well BirkNext supports one dimension of a technology. Planned is not support: it is shown as unsupported today.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SupportLevel { Full, Partial, Planned, Unsupported, NotApplicable }

/// <summary>What BirkNext can do with a technology. Configuration = can be described in the catalog; SourceAnalysis = semantics read from
/// source; Contract = formal contract parsed; RuntimeObservation = read-only runtime evidence; ActiveTest = BirkNext sends/probes; TestPlan = test design.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SupportDimension { Configuration, SourceAnalysis, Contract, RuntimeObservation, ActiveTest, TestPlan, ResultImport }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TechnologyArea { Language, Framework, Integration, Database, Dependency, Pipeline, Cloud, Contract, Testing }

/// <summary>Support of one technology across every dimension, with the providers that deliver it and what they do not do.</summary>
public sealed record TechnologySupportDescriptor(string TechnologyId, string DisplayName, TechnologyArea Area,
    SupportLevel Configuration, SupportLevel SourceAnalysis, SupportLevel Contract, SupportLevel RuntimeObservation, SupportLevel ActiveTest, SupportLevel TestPlan,
    List<string> ProviderIds, string Limitations, List<Capability>? Provides = null, SupportLevel ResultImport = SupportLevel.NotApplicable)
{
    public SupportLevel Level(SupportDimension dimension) => dimension switch
    {
        SupportDimension.Configuration => Configuration,
        SupportDimension.SourceAnalysis => SourceAnalysis,
        SupportDimension.Contract => Contract,
        SupportDimension.RuntimeObservation => RuntimeObservation,
        SupportDimension.ActiveTest => ActiveTest,
        SupportDimension.ResultImport => ResultImport,
        _ => TestPlan,
    };

    [JsonIgnore] public IEnumerable<(SupportDimension Dimension, SupportLevel Level)> Dimensions =>
        Enum.GetValues<SupportDimension>().Select(d => (d, Level(d)));

    /// <summary>Full when every applicable dimension is Full; Unsupported when none is Full or Partial; otherwise Partial.</summary>
    [JsonIgnore] public SupportLevel Overall
    {
        get
        {
            var applicable = Dimensions.Where(d => d.Level != SupportLevel.NotApplicable).Select(d => d.Level).ToList();
            if (applicable.Count == 0) return SupportLevel.NotApplicable;
            if (applicable.All(l => l == SupportLevel.Full)) return SupportLevel.Full;
            return applicable.Any(l => l is SupportLevel.Full or SupportLevel.Partial) ? SupportLevel.Partial : SupportLevel.Unsupported;
        }
    }
}

/// <summary>One analyzer/provider with a stable id (e.g. <c>source.architecture.dotnet</c>). Maturity is what it does today.</summary>
public sealed record AnalysisProviderDescriptor(string ProviderId, string DisplayName, TechnologyArea Area, SupportLevel Maturity, List<string> TechnologyIds, string Description);

/// <summary>The single technology-support registry. Pure data; the backend, the coverage page, the evaluator and the tests read the same table.</summary>
public static class TechnologySupportRegistry
{
    private const SupportLevel F = SupportLevel.Full, P = SupportLevel.Partial, U = SupportLevel.Unsupported, N = SupportLevel.NotApplicable, L = SupportLevel.Planned;

    public static IReadOnlyList<AnalysisProviderDescriptor> Providers { get; } =
    [
        new("source.architecture.dotnet", "C# / .NET source architecture", TechnologyArea.Language, F, ["lang.csharp", "framework.aspnetcore", "framework.blazor-wasm"],
            "Components, project references, HTTP clients, messaging, datastores and interfaces from .csproj and C# syntax (Roslyn). Other languages are not analyzed."),
        new("source.database.efcore", "EF Core / migrations", TechnologyArea.Database, F, ["db.sqlserver", "db.postgresql"],
            "DbContext, entities, keys and relationships from EF Core models and migrations."),
        new("source.data-model.shared", "Shared data model evidence", TechnologyArea.Database, P, ["db.sqlserver", "db.postgresql"],
            "Scoped entities/tables with mapping confidence (explicit ToTable/[Table] vs convention; names never confirm), separate nullability layers, declared migrations (never applied), potential migration gaps, candidate contract-field lineage and engine-level correlation with declared database resources. No live database or row data."),
        new("source.database.sql-ddl", "SQL DDL", TechnologyArea.Database, P, ["db.sqlserver", "db.postgresql", "db.oracle", "db.mysql"],
            "Basic CREATE/ALTER TABLE and CREATE INDEX; dialect extensions, PL/SQL, T-SQL procedures and dynamic SQL are not assessed."),
        new("source.observability.dotnet", "C# observability", TechnologyArea.Language, P, ["lang.csharp"],
            "Correlation, logging and telemetry configuration from C# and appsettings."),
        new("source.iac.terraform", "Terraform", TechnologyArea.Cloud, F, ["iac.terraform", "cloud.azure", "cloud.aws", "cloud.gcp"],
            "Static HCL structure: resources, modules, variables, tfvars, outputs, providers, required_version, lock files, backends and remote state. No init, plan, state or provider calls."),
        new("source.iac.scripts", "Infrastructure scripts", TechnologyArea.Cloud, P, ["iac.scripts.python", "iac.scripts.shell", "iac.scripts.powershell"],
            "Static reading of infrastructure automation scripts: purpose, source checks, commands, inputs, outputs and pipeline/hook use. Script execution: not performed — scripts are never run, so checks are implemented, not executed or passed."),
        new("source.iac.bicep-arm", "Bicep / ARM", TechnologyArea.Cloud, P, ["cloud.azure"], "Declarations by pattern; expressions not evaluated."),
        new("source.iac.kubernetes", "Kubernetes / Helm", TechnologyArea.Cloud, P, ["cloud.kubernetes"], "Manifests via a YAML subset reader; Helm templates not rendered."),
        new("contract.openapi", "OpenAPI", TechnologyArea.Contract, F, ["contract.openapi", "integration.rest"],
            "Detection and parsing: OpenAPI 3 JSON fully; YAML/Swagger 2 partially. Operations, parameters, request/response schemas, content types, info.version (document version) and declared security normalized as shared contract evidence; comparison supported; no test generation; runtime behaviour is separate evidence (API Quality Review)."),
        new("contract.graphql", "GraphQL SDL", TechnologyArea.Contract, F, ["contract.graphql", "integration.graphql"], "Static schema: Hot Chocolate parser; types, fields, arguments, operations and directives. Runtime introspection is a separate capability."),
        new("contract.graphql-introspection", "GraphQL introspection (runtime)", TechnologyArea.Contract, P, ["contract.graphql"],
            "Separate runtime capability in API Quality Review: the schema a running endpoint served when introspection was allowed. Not source evidence; unavailable introspection is not a missing schema."),
        new("contract.jsonschema", "JSON Schema", TechnologyArea.Contract, P, ["contract.jsonschema"],
            "Detection supported; parsing partial: top-level properties, required, types and enums. $ref, oneOf/anyOf/allOf and nested definitions are not resolved. Comparison of the parsed properties; no test generation."),
        new("contract.xsd-package", "XSD package (shared engine)", TechnologyArea.Contract, F, ["contract.xsd"],
            "Compiled package: import/include resolution within the package (never fetched), QName-resolved effective structure, facets, cycles and unresolved references; one comparison engine shared by Schema Studio and Impact Analysis; schema-derived test generation in Schema Studio. XML instance validation is test evidence, not contract verification."),
        new("contract.asyncapi", "AsyncAPI", TechnologyArea.Contract, P, ["contract.asyncapi"], "Channels and operations; payload schemas not resolved."),
        new("security.classification.shared", "Security Classification (shared capability: M01, Skolenærvær consumers)", TechnologyArea.Integration, P, ["integration.graphql", "integration.eventhub"],
            "Classification model and propagation from source (CDC/guard), authorization protection in source, and bounded runtime authorization observations (unauthorized denial / authorized graded access on tested surfaces only) from one review; consumers add domain rules. Identities are controlled Test Data references, never generated; runtime results under another test context are not current; source/runtime disagreement needs review."),
        new("journey.readiness.shared", "Test-pack journey readiness (shared evidence composition)", TechnologyArea.Integration, P, ["integration.eventhub", "integration.servicebus", "integration.rest"],
            "Per journey: integration, contracts, source bindings, infrastructure (declared ≠ deployed), environment, Test Data, test evidence, execution, verification and optional delivery — each read from its shared evidence owner and never collapsed into one score. Executed ≠ verified; ambiguous runs stay unresolved; provider conflicts need review."),
        new("testdata.candidates.shared", "Shared Test Data candidates and lifecycle", TechnologyArea.Contract, P, ["contract.xsd", "contract.openapi", "contract.jsonschema"],
            "Structural candidates (valid case + per-required-field negative cases with expected rejections) from stored contract and data model evidence of one chosen snapshot; identity fields stay controlled references and are never generated. Candidates are never approved automatically; a schema change marks linked assets for review without modifying them."),
        new("contract.xsd", "XML Schema", TechnologyArea.Contract, P, ["contract.xsd"], "Per file in Source Analysis: elements, occurrences, facets, named types, imports/includes as file presence, code references. Referenced types are not expanded here; the compiled package view is the XSD package provider."),
        new("contract.protobuf", "Protobuf", TechnologyArea.Contract, P, ["contract.protobuf", "integration.grpc"], "Messages, fields and services by pattern."),
        new("pipeline.azuredevops", "Azure Pipelines", TechnologyArea.Pipeline, F, ["pipeline.azuredevops"],
            "Triggers, stages, jobs, dependsOn, conditions (as written), templates, artifacts; optional Azure DevOps metadata (read-only)."),
        new("pipeline.github-actions", "GitHub Actions", TechnologyArea.Pipeline, P, ["pipeline.github-actions"], "Triggers, jobs, environments and run commands by pattern; reusable workflows not expanded."),
        new("pipeline.gitlab", "GitLab CI", TechnologyArea.Pipeline, P, ["pipeline.gitlab"], "Stages, jobs, environments and scripts by pattern; includes not resolved."),
        new("pipeline.jenkins", "Jenkins", TechnologyArea.Pipeline, P, ["pipeline.jenkins"], "Declarative stage names and sh/bat commands by pattern; Groovy not evaluated."),
        new("pipeline.delivery-derivation", "Delivery derivation (shared delivery evidence)", TechnologyArea.Pipeline, F, ["pipeline.azuredevops"],
            "Local template composition, deployment dependency paths, test gating only from dependsOn/conditions/explicit gates, artifact promotion vs rebuild, post-deploy validation and environment labels (mapped to Target Environments only by confirmation). Declared, never executed."),
        new("pipeline.azuredevops-metadata", "Azure DevOps metadata (optional)", TechnologyArea.Pipeline, P, ["pipeline.azuredevops"],
            "Optional read-only definitions, environments and configured checks. Run history, stage results, published artifacts and deployment outcomes are not read; source-only review works without it."),
        new("dependency.nuget", "NuGet", TechnologyArea.Dependency, F, ["dependency.nuget"],
            "From source: csproj PackageReference, Central Package Management (Directory.Packages.props, VersionOverride), Directory.Build.props, SDK and tools. packages.lock.json as an imported resolved inventory (transitive). nuget.org freshness and OSV advisories only when online enrichment is available."),
        new("source.dependency.renovate", "Renovate policy", TechnologyArea.Dependency, P, ["dependency.nuget", "dependency.docker", "dependency.npm"],
            "Policy evaluated offline (an explicit subset of Renovate semantics; presets are not expanded) with synthetic policy simulation. Renovate is never executed; runs and PRs only with Azure DevOps access."),
        new("source.dependency.internal-packages", "Internal package relationships", TechnologyArea.Dependency, F, ["dependency.nuget"],
            "Producer PackageId/version → consuming projects across stored snapshots; version differences are reported as such, never as incompatibility."),
        new("source.dependency.deployed-blazor", "Deployed Blazor inventory", TechnologyArea.Dependency, P, ["dependency.nuget"],
            "Capture methods: classic boot manifest, modern Blazor runtime metadata, asset manifest, Browser Companion evidence. Partial when only loaded resources are visible; a failed method is not 'no deployment evidence'."),
        new("dependency.docker", "Container images", TechnologyArea.Dependency, P, ["dependency.docker"], "Base images and tags from Dockerfiles, Compose and pipelines; no registry freshness."),
        new("dependency.sbom", "SBOM import (CycloneDX / SPDX)", TechnologyArea.Dependency, P, ["dependency.sbom", "dependency.maven", "dependency.npm", "dependency.pip"],
            "Ecosystem-neutral inventory and OSV advisories by PURL; registry freshness only for NuGet."),
        new("runtime.eventhub.azure", "Azure Event Hubs runtime (opt-in)", TechnologyArea.Integration, P, ["integration.eventhub"],
            "ARM metadata, metrics, consumer groups, Blob checkpoints, App Insights; active send test in DEV/QA only. Off by default."),
        new("runtime.servicebus.azure", "Azure Service Bus runtime (opt-in)", TechnologyArea.Integration, P, ["integration.servicebus"], "ARM metadata (GET only). Off by default."),
        new("runtime.http", "HTTP API runtime (API Quality Review)", TechnologyArea.Integration, F, ["integration.rest", "integration.graphql"],
            "REST and GraphQL requests against a configured target with gateway authentication."),
        new("quality.api-safe-request", "API evidence from safe requests (shared quality evidence)", TechnologyArea.Integration, F, ["integration.rest", "integration.graphql"],
            "One safe GET/HEAD/OPTIONS response emits API (status, contract fit), security (headers, CORS) and performance (single-request timing) evidence — no repeated request. Timing is passive, not load."),
        new("quality.browser-companion", "Browser Companion DOM / performance evidence", TechnologyArea.Framework, P, ["framework.browser-frontend"],
            "Live-page DOM, axe and navigation timings from the person's own browser; satisfies accessibility checks without Playwright when compatible. One page, one session."),
        new("quality.lighthouse", "Lighthouse (lab execution provider)", TechnologyArea.Framework, P, ["framework.browser-frontend"],
            "Lab metrics under Lighthouse emulation (needs Chromium/CDP and Node); lab values are not field Core Web Vitals."),
        new("quality.load-test", "Load tests (k6, Performance Test Review)", TechnologyArea.Integration, F, ["integration.rest"],
            "Scenario load metrics with thresholds kept separate from measurements and verdicts."),
        new("quality.declared-security", "Declared security (Security Configuration Review)", TechnologyArea.Integration, P, ["integration.rest"],
            "Security controls declared in source/configuration — declared, not observed; observed headers come from the reviews' runtime evidence."),
        new("runtime.browser", "Browser runtime (Frontend Quality Review)", TechnologyArea.Framework, F, ["framework.browser-frontend"],
            "Any browser-rendered frontend, independent of its framework: accessibility, performance, security headers."),
        new("cloud.azure", "Azure environment (read-only ARM)", TechnologyArea.Cloud, P, ["cloud.azure"], "Read-only Azure Resource Manager inventory of configured subscriptions."),
        new("test.discovery.dotnet.xunit", "xUnit source test discovery (.NET)", TechnologyArea.Testing, P, ["test.xunit"],
            "Test projects from project metadata; [Fact]/[Theory], traits and explicit requirement references from C# syntax. Discovery only, never a result."),
        new("test.execution.trx", "TRX test result import", TechnologyArea.Testing, F, ["test.trx"],
            "Manual import of .trx files (VSTest logger or Microsoft.Testing.Platform). Framework-independent parsing; source correlation only where a discovery provider exists."),
        new("test.canonical-identity", "Canonical test identity (shared Test Evidence)", TechnologyArea.Testing, P, ["test.xunit"],
            "One identity (repository + project + fully-qualified name) shared by Test Coverage, Source Analysis, pipeline delivery evidence, traceability and Impact Analysis. Executions match by identity, then by name; unmatched results are kept as execution-only. Requirement links keep their confidence (explicit vs candidate)."),
        new("test.pipeline-definition", "Pipeline test definitions", TechnologyArea.Testing, P, ["test.xunit", "test.nunit", "test.mstest"],
            "Test steps in pipelines linked to discovered test projects (configured in CI, gating from the delivery derivation). Never an execution."),
    ];

    public static IReadOnlyList<TechnologySupportDescriptor> Technologies { get; } =
    [
        // Languages: only C# has semantic analysis. Everything else is detected (file inventory) and reported Unsupported — no fake support.
        new("lang.csharp", "C#", TechnologyArea.Language, N, F, N, N, N, N, ["source.architecture.dotnet", "source.observability.dotnet"], "Roslyn syntax only; no compilation or semantic model.", [Capability.SourceCode]),
        new("lang.fsharp", "F#", TechnologyArea.Language, N, U, N, N, N, N, [], "Not analyzed."),
        new("lang.vbnet", "VB.NET", TechnologyArea.Language, N, U, N, N, N, N, [], "Not analyzed."),
        new("lang.java", "Java", TechnologyArea.Language, N, U, N, N, N, N, [], "Detected only. No Java/Spring architecture, database or observability analysis."),
        new("lang.kotlin", "Kotlin", TechnologyArea.Language, N, U, N, N, N, N, [], "Detected only."),
        new("lang.typescript", "TypeScript", TechnologyArea.Language, N, U, N, N, N, N, [], "Source not analyzed; a browser frontend built with it is reviewed at runtime by Frontend Quality Review."),
        new("lang.javascript", "JavaScript", TechnologyArea.Language, N, U, N, N, N, N, [], "JavaScript source is detected but not analyzed by Source Analysis. Frontend runtime review is framework-independent and can still apply."),
        new("lang.python", "Python", TechnologyArea.Language, N, U, N, N, N, N, [], "Python source is detected but not analyzed: Source Analysis has no Python analyzer."),
        new("lang.go", "Go", TechnologyArea.Language, N, U, N, N, N, N, [], "Detected only."),
        new("lang.ruby", "Ruby", TechnologyArea.Language, N, U, N, N, N, N, [], "Detected only."),
        new("lang.php", "PHP", TechnologyArea.Language, N, U, N, N, N, N, [], "Detected only."),
        new("lang.sql", "SQL", TechnologyArea.Language, N, P, N, N, N, N, ["source.database.sql-ddl"], "Basic DDL only."),
        new("lang.plsql", "PL/SQL", TechnologyArea.Language, N, U, N, N, N, N, [], "Packages, procedures and triggers are not analyzed."),

        // Frameworks.
        new("framework.aspnetcore", "ASP.NET Core", TechnologyArea.Framework, N, F, N, N, N, N, ["source.architecture.dotnet"], "Identified from project structure; analyzed through the C# source architecture (syntax-based, no compilation).", [Capability.BackendApplication]),
        new("framework.dotnet-framework", ".NET Framework (classic csproj)", TechnologyArea.Framework, N, P, N, N, N, N, ["source.architecture.dotnet"],
            "C# syntax is read; web.config/app.config, packages.config and WCF/ASMX service semantics are not.", [Capability.BackendApplication]),
        new("framework.blazor-wasm", "Blazor WebAssembly", TechnologyArea.Framework, N, F, N, F, N, N, ["source.architecture.dotnet", "runtime.browser"],
            "Source architecture is analyzed from C#; browser runtime reviews (including WebAssembly security and performance) run through browser evidence against a configured target.", [Capability.FrontendApplication]),
        new("framework.browser-frontend", "Browser frontend (any framework)", TechnologyArea.Framework, N, N, N, F, P, P, ["runtime.browser"],
            "React/Angular/Vue source is not analyzed. Runtime browser review is framework-independent and needs a configured target.", [Capability.FrontendApplication]),
        new("framework.spring", "Spring / Spring Boot", TechnologyArea.Framework, N, U, N, N, N, N, [], "Detected from Maven/Gradle files only; no Spring architecture analysis.", [Capability.BackendApplication]),
        new("framework.airflow", "Apache Airflow", TechnologyArea.Framework, N, U, N, N, N, N, [], "Detected only; DAGs are not analyzed."),

        // Integrations: configuration ≠ runtime ≠ active test. Only Event Hubs has an active test; Kafka/RabbitMQ/SOAP are catalog-only.
        new("integration.eventhub", "Azure Event Hubs", TechnologyArea.Integration, F, P, N, P, P, P, ["runtime.eventhub.azure", "journey.readiness.shared", "security.classification.shared"],
            "Runtime evidence is opt-in and read-only (Azure is off by default); the active send test runs in DEV/QA only. Source configuration is analyzed.", [Capability.EventStreaming]),
        new("integration.servicebus", "Azure Service Bus", TechnologyArea.Integration, F, P, N, P, U, P, ["runtime.servicebus.azure", "journey.readiness.shared"],
            "No active send/receive validation. Source configuration is analyzed and runtime evidence is read-only ARM metadata (GET only).", [Capability.Messaging]),
        new("integration.kafka", "Apache Kafka", TechnologyArea.Integration, P, P, U, U, U, U, [],
            "Catalog entry (type Other) and C# Confluent.Kafka correlation/Kafka Connect detection only. No broker, topic, consumer-lag or schema-registry evidence; no active test.",
            [Capability.EventStreaming]),
        new("integration.rabbitmq", "RabbitMQ", TechnologyArea.Integration, P, U, U, U, U, U, [], "Catalog entry only.", [Capability.Messaging]),
        new("integration.activemq", "ActiveMQ / JMS", TechnologyArea.Integration, P, U, U, U, U, U, [], "Catalog entry only.", [Capability.Messaging]),
        new("integration.rest", "REST / HTTP API", TechnologyArea.Integration, F, P, F, F, P, P, ["contract.openapi", "runtime.http", "journey.readiness.shared"],
            "Active tests are read-only requests and source analysis is partial. Runtime is reviewed through API Quality Review against a configured target.", [Capability.RestApi]),
        new("integration.graphql", "GraphQL API", TechnologyArea.Integration, F, P, F, F, P, P, ["contract.graphql", "runtime.http", "security.classification.shared"],
            "Active tests are read-only queries and source analysis is partial. Runtime is reviewed through API Quality Review against a configured target.", [Capability.GraphQlApi]),
        new("integration.soap", "SOAP / WSDL", TechnologyArea.Integration, P, U, U, U, U, U, [],
            "No WSDL analyzer and no SOAP runtime client; XSD files are parsed as XML Schema only.", [Capability.SoapApi]),
        new("integration.grpc", "gRPC", TechnologyArea.Integration, P, U, P, U, U, U, ["contract.protobuf"], ".proto contracts by pattern only.", [Capability.GrpcApi]),
        new("integration.file", "File / SFTP", TechnologyArea.Integration, P, U, U, U, U, U, [], "Catalog entry only.", [Capability.FileIntegration]),
        new("integration.s3", "Amazon S3", TechnologyArea.Integration, P, U, U, U, U, U, [], "Catalog entry only.", [Capability.FileIntegration]),
        new("integration.database", "Database integration", TechnologyArea.Integration, P, U, U, U, U, U, [], "Catalog entry only; schema comes from Source Analysis.", [Capability.RelationalDatabase]),
        new("integration.other", "Other integration", TechnologyArea.Integration, P, U, U, U, U, U, [], "Catalog entry only."),
        new("integration.scim", "SCIM provisioning", TechnologyArea.Integration, F, P, P, P, U, P, [], "GET-only runtime checks.", [Capability.Authentication]),

        // Databases.
        new("db.sqlserver", "SQL Server", TechnologyArea.Database, N, F, N, N, N, N, ["source.database.efcore", "source.database.sql-ddl", "source.data-model.shared"], "Schema from EF Core and basic DDL; no live database connection.", [Capability.RelationalDatabase]),
        new("db.postgresql", "PostgreSQL", TechnologyArea.Database, N, F, N, N, N, N, ["source.database.efcore", "source.database.sql-ddl", "source.data-model.shared"], "Schema from EF Core and basic DDL; no live database connection.", [Capability.RelationalDatabase]),
        new("db.oracle", "Oracle", TechnologyArea.Database, N, P, N, N, N, N, ["source.database.sql-ddl"],
            "Only basic CREATE TABLE/INDEX DDL is read; PL/SQL, packages, sequences/triggers semantics and Oracle-specific types are not assessed.", [Capability.RelationalDatabase]),
        new("db.mysql", "MySQL / MariaDB", TechnologyArea.Database, N, P, N, N, N, N, ["source.database.sql-ddl"], "Basic DDL only.", [Capability.RelationalDatabase]),
        new("db.mongodb", "MongoDB", TechnologyArea.Database, N, U, N, N, N, N, [], "Detected only.", [Capability.DocumentDatabase]),
        new("db.cosmosdb", "Azure Cosmos DB", TechnologyArea.Database, N, U, N, N, N, N, [], "Detected only.", [Capability.DocumentDatabase]),

        // Dependency ecosystems: NuGet is the only ecosystem with native manifest reading; others go through an SBOM import.
        new("dependency.nuget", "NuGet", TechnologyArea.Dependency, N, F, N, N, N, N, ["dependency.nuget", "source.dependency.internal-packages", "source.dependency.renovate", "source.dependency.deployed-blazor"], "", [Capability.PackageInventory]),
        new("dependency.docker", "Container images", TechnologyArea.Dependency, N, P, N, N, N, N, ["dependency.docker", "source.dependency.renovate"], "No registry freshness or remote registry verification. Image references and base-image configuration are analyzed.", [Capability.Containerized]),
        new("dependency.maven", "Maven / Gradle", TechnologyArea.Dependency, N, U, N, N, N, N, ["dependency.sbom"],
            "pom.xml/build.gradle are not read. Import a CycloneDX/SPDX SBOM for an ecosystem-neutral inventory and OSV advisories."),
        new("dependency.npm", "npm / Yarn / pnpm", TechnologyArea.Dependency, N, U, N, N, N, N, ["dependency.sbom"], "package.json is read only for Renovate configuration. Import an SBOM."),
        new("dependency.pip", "pip / Poetry", TechnologyArea.Dependency, N, U, N, N, N, N, ["dependency.sbom"], "requirements.txt/pyproject.toml are not read. Import an SBOM."),
        new("dependency.sbom", "SBOM (CycloneDX / SPDX)", TechnologyArea.Dependency, N, P, N, N, N, N, ["dependency.sbom"], "Registry freshness only for NuGet packages.", [Capability.PackageInventory]),

        // Pipelines.
        new("pipeline.azuredevops", "Azure Pipelines", TechnologyArea.Pipeline, N, F, N, P, N, N, ["pipeline.azuredevops", "pipeline.delivery-derivation", "pipeline.azuredevops-metadata"], "Run history needs optional read-only Azure DevOps access. Pipeline definitions are analyzed from source.", [Capability.Pipeline]),
        new("pipeline.github-actions", "GitHub Actions", TechnologyArea.Pipeline, N, P, N, U, N, N, ["pipeline.github-actions"], "Pattern-based; no run history.", [Capability.Pipeline]),
        new("pipeline.gitlab", "GitLab CI", TechnologyArea.Pipeline, N, P, N, U, N, N, ["pipeline.gitlab"], "Pattern-based; includes not resolved; no run history.", [Capability.Pipeline]),
        new("pipeline.jenkins", "Jenkins", TechnologyArea.Pipeline, N, P, N, U, N, N, ["pipeline.jenkins"], "Pattern-based; Groovy not evaluated; no run history.", [Capability.Pipeline]),

        // Cloud.
        new("iac.terraform", "Terraform", TechnologyArea.Cloud, N, F, N, N, N, N, ["source.iac.terraform"],
            "Static HCL structure only: no plan, state, provider call or expression evaluation; external modules are not fetched.", [Capability.InfrastructureAsCode]),
        new("iac.scripts.python", "Infrastructure Python scripts", TechnologyArea.Cloud, N, F, N, N, N, N, ["source.iac.scripts"],
            "Static tokenizer analysis of scripts that work on infrastructure source; eval/exec make it partial. Never executed or imported.", [Capability.InfrastructureAsCode]),
        new("iac.scripts.shell", "Shell infrastructure scripts", TechnologyArea.Cloud, N, F, N, N, N, N, ["source.iac.scripts"],
            "Static command analysis (heredoc Python included); eval and computed commands make it partial. Never executed or sourced.", [Capability.InfrastructureAsCode]),
        new("iac.scripts.powershell", "PowerShell infrastructure scripts", TechnologyArea.Cloud, N, P, N, N, N, N, ["source.iac.scripts"],
            "Line-based cmdlet, file and exit analysis; Invoke-Expression makes it partial. Never executed.", [Capability.InfrastructureAsCode]),
        new("cloud.azure", "Microsoft Azure", TechnologyArea.Cloud, N, F, N, P, N, N, ["source.iac.terraform", "source.iac.bicep-arm", "cloud.azure"], "Runtime is a read-only ARM inventory with no resource changes. Infrastructure as Code is analyzed separately.", [Capability.CloudHosted]),
        new("cloud.aws", "Amazon Web Services", TechnologyArea.Cloud, N, P, N, U, N, N, ["source.iac.terraform"],
            "Terraform resources are inventoried generically; CloudFormation/CDK are detected only; no AWS runtime access.", [Capability.CloudHosted]),
        new("cloud.gcp", "Google Cloud", TechnologyArea.Cloud, N, P, N, U, N, N, ["source.iac.terraform"], "Terraform inventory only; no GCP runtime access.", [Capability.CloudHosted]),
        new("cloud.kubernetes", "Kubernetes", TechnologyArea.Cloud, N, P, N, U, N, N, ["source.iac.kubernetes"], "Manifests only; no cluster access.", [Capability.Kubernetes]),

        // Contracts.
        new("contract.openapi", "OpenAPI", TechnologyArea.Contract, N, N, F, N, N, N, ["contract.openapi", "testdata.candidates.shared"], "Swagger/OpenAPI 2 and some YAML constructs are read partially; OpenAPI 3 is supported."),
        new("contract.graphql", "GraphQL SDL", TechnologyArea.Contract, N, N, F, N, N, N, ["contract.graphql", "contract.graphql-introspection"], "Schema and operations are parsed as contracts; runtime GraphQL behavior is reviewed separately in API Quality Review."),
        new("contract.asyncapi", "AsyncAPI", TechnologyArea.Contract, N, N, P, N, N, N, ["contract.asyncapi"], "Payload schemas not resolved."),
        new("contract.jsonschema", "JSON Schema", TechnologyArea.Contract, N, N, P, N, N, N, ["contract.jsonschema", "testdata.candidates.shared"], "Top-level properties, required, types and enums; $ref and composition keywords are not resolved."),
        new("contract.xsd", "XML Schema (XSD)", TechnologyArea.Contract, N, N, P, N, N, N, ["contract.xsd", "contract.xsd-package", "testdata.candidates.shared"], "Runtime message delivery and producer/consumer compatibility are not verified. Schema Studio provides structural validation, import/include resolution within the package, structure/type/constraint inspection, local XML validation and schema-derived tests."),
        new("contract.wsdl", "WSDL", TechnologyArea.Contract, N, N, U, N, N, N, [], "No WSDL analyzer."),
        new("contract.protobuf", "Protobuf", TechnologyArea.Contract, N, N, P, N, N, N, ["contract.protobuf"], "Pattern-based."),
        new("contract.avro", "Avro", TechnologyArea.Contract, N, N, U, N, N, N, [], "Not parsed."),

        // Testing: source test discovery (SourceAnalysis) and execution-result import (ResultImport) are separate dimensions.
        new("test.xunit", "xUnit", TechnologyArea.Testing, N, P, N, N, N, N, ["test.discovery.dotnet.xunit", "test.canonical-identity", "test.pipeline-definition"],
            "Syntax-only: custom FactAttribute subclasses, inherited tests and MemberData rows are not resolved. Results come from TRX import.", null, U),
        new("test.nunit", "NUnit", TechnologyArea.Testing, N, U, N, N, N, N, [], "Detected only: no source test discovery. Results import from TRX without source correlation.", null, U),
        new("test.mstest", "MSTest", TechnologyArea.Testing, N, U, N, N, N, N, [], "Detected only: no source test discovery. Results import from TRX without source correlation.", null, U),
        new("test.trx", "TRX test results", TechnologyArea.Testing, N, N, N, N, N, N, ["test.execution.trx"],
            "Manual .trx import. No automatic Azure DevOps retrieval; raw TRX and code coverage are not imported.", null, F),
        new("test.junit", "JUnit XML results", TechnologyArea.Testing, N, N, N, N, N, N, [], "No JUnit provider.", null, U),
        new("test.playwright", "Playwright", TechnologyArea.Testing, N, U, N, N, N, N, [], "Detected only: no Playwright source discovery or result provider.", null, U),
    ];

    private static readonly Dictionary<string, TechnologySupportDescriptor> ById = Technologies.ToDictionary(t => t.TechnologyId, StringComparer.Ordinal);
    private static readonly Dictionary<string, AnalysisProviderDescriptor> ProvidersById = Providers.ToDictionary(p => p.ProviderId, StringComparer.Ordinal);

    public static TechnologySupportDescriptor? Find(string technologyId) => ById.GetValueOrDefault(technologyId);
    public static AnalysisProviderDescriptor? FindProvider(string providerId) => ProvidersById.GetValueOrDefault(providerId);
    public static IEnumerable<TechnologySupportDescriptor> Matrix(TechnologyArea area) => Technologies.Where(t => t.Area == area);

    /// <summary>Planned counts as Unsupported today: a roadmap item is not a capability.</summary>
    public static bool IsSupported(SupportLevel level) => level is SupportLevel.Full or SupportLevel.Partial;

    public static string Label(SupportLevel level) => level switch
    {
        SupportLevel.Full => "Supported",
        SupportLevel.Partial => "Partial",
        SupportLevel.Planned => "Planned (not supported yet)",
        SupportLevel.Unsupported => "Not supported",
        _ => "Not applicable",
    };

    public static string Label(SupportDimension dimension) => dimension switch
    {
        SupportDimension.SourceAnalysis => "Source analysis",
        SupportDimension.RuntimeObservation => "Runtime observation",
        SupportDimension.ActiveTest => "Active test",
        SupportDimension.TestPlan => "Test plan",
        SupportDimension.ResultImport => "Result import",
        _ => dimension.ToString(),
    };
}

// ── Detected technologies of one source snapshot ───────────────────────────────────────────────────────────────────────

/// <summary>A technology seen in a source snapshot, with bounded path evidence (redacted names, never content).</summary>
public sealed record DetectedTechnology(string TechnologyId, string DisplayName, TechnologyArea Area, DetectionConfidence Confidence, int Files, List<string> Evidence);

/// <summary>What the snapshot contains and how much of it BirkNext analyzed. Analysis coverage, never quality.</summary>
public sealed record SourceTechnologyCoverage
{
    public int Version { get; init; } = 1;
    public int TotalFiles { get; init; }
    /// <summary>Files whose language/format BirkNext reads semantically (C#, project files, configuration, IaC, contracts, pipelines).</summary>
    public int AnalyzedFiles { get; init; }
    /// <summary>Source files in a language BirkNext detects but does not analyze.</summary>
    public int UnsupportedSourceFiles { get; init; }
    public List<DetectedTechnology> Technologies { get; init; } = [];
    public List<CapabilityEvidence> Capabilities { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
}

// ── Review catalog and applicability evaluation ────────────────────────────────────────────────────────────────────────

/// <summary>One review/area BirkNext offers, and what makes it applicable.</summary>
public sealed record ReviewDescriptor(string ReviewId, string DisplayName, string Route, List<Capability> Requires, string Purpose, string? DomainExtensionId = null);

/// <summary>Everything the evaluator needs to know about the selected project. Source facts come from the latest Source Analysis snapshot;
/// targets and workspace artifacts come from the UI; domain extensions are explicit opt-ins (never inferred from a hostname).</summary>
public sealed record ProjectApplicabilityInput
{
    public bool HasSourceSnapshot { get; init; }
    public List<DetectedTechnology> Technologies { get; init; } = [];
    public List<CapabilityEvidence> Capabilities { get; init; } = [];
    public bool HasBrowserTarget { get; init; }
    public bool HasApiTarget { get; init; }
    /// <summary>Integration kinds configured in the catalog (as technology ids, e.g. integration.eventhub).</summary>
    public List<string> ConfiguredIntegrations { get; init; } = [];
    public bool HasRequirements { get; init; }
    public bool HasDocumentation { get; init; }
    public bool HasSbom { get; init; }
    public List<string> DomainExtensions { get; init; } = [];
    /// <summary>The latest snapshot's CI/CD evidence is older than Pipeline Review needs (or absent because the snapshot predates evidence
    /// domains), so pipelines cannot be judged until the source is analyzed again. Computed by the backend; false when unknown.</summary>
    public bool CiCdEvidenceOutdated { get; init; }
    public int? CiCdEvidenceVersion { get; init; }

    public bool Has(Capability c) => Capabilities.Any(e => e.Capability == c);
    public bool Detected(string technologyId) => Technologies.Any(t => t.TechnologyId == technologyId);
}

public static class DomainExtensionIds
{
    /// <summary>M2LB child security classification (BarnRegistreringId, BirkId, Kode 6/7). Active only after the M2LB template is explicitly applied.</summary>
    public const string M2lbChildSecurityClassification = "m2lb.child-security-classification";
}

public static class ReviewCatalog
{
    public static IReadOnlyList<ReviewDescriptor> All { get; } =
    [
        new("source-analysis", "Source Analysis", "source-analysis", [Capability.SourceCode], "Architecture, database, observability and evidence domains from an uploaded source archive."),
        new("quality-review", "Document Quality Review", "quality/document", [Capability.Requirements], "Quality, governance and readiness of project documentation and SDD artifacts."),
        new("frontend-quality-review", "Frontend Quality Review", "frontend-quality-review", [Capability.FrontendApplication, Capability.BrowserTarget], "Accessibility, performance and security of a browser frontend."),
        new("api-quality-review", "API Quality Review", "api-quality-review", [Capability.ApiTarget], "REST and GraphQL contract, security and performance against a configured target."),
        new("integration-quality-review", "Integration Quality Review", "integration-quality-review", [Capability.IntegrationCatalog], "Configuration, contracts and runtime evidence of configured integrations."),
        new("performance-test-review", "Performance Test Review", "performance-test-review", [Capability.ApiTarget], "Controlled HTTP/API load tests with explicit latency, throughput and error expectations."),
        new("dependency-review", "Dependency Review", "dependency-review", [Capability.PackageInventory], "Package freshness and advisories."),
        new("code-risk-review", "Code Risk Review", "code-risk-review", [Capability.SourceCode], "Deterministic implementation risks, evidence gaps and drift in source code and changes."),
        new("pipeline-review", "Pipeline Review", "pipeline-review", [Capability.Pipeline], "Build and deployment pipeline structure."),
        new("azure-environment", "Azure Environment", "azure-environment", [Capability.CloudHosted], "Read-only Azure Resource Manager inventory."),
        new("critical-e2e-regression", "UI Test Automation", "ui-test-automation", [Capability.BrowserTarget], "Critical user journeys in a browser."),
        // 2026-12-11: the M01 page is gone; the id stays (applicability of the M2LB extension), the link opens the Kode 6/7 API testplan in API Quality Review.
        new("security-classification-review", "M01 – Gradert tilgang (Kode 6/7)", "api-quality-review?view=testplaner&plan=m2lb-kode67-api-ende-til-ende", [Capability.DomainExtension],
            "M01 / M2LB graded access (Kode 6 / Kode 7): the Kode 6/7 API testplan's cases, each run as a case handler from Test Data. Not a generic security review.", DomainExtensionIds.M2lbChildSecurityClassification),
    ];

    public static ReviewDescriptor? Find(string reviewId) => All.FirstOrDefault(r => r.ReviewId == reviewId);
}

/// <summary>Pure applicability rules. Never returns a failure: a review that cannot run is a coverage state, not a quality result.</summary>
public static class ApplicabilityEvaluator
{
    public static IReadOnlyDictionary<string, ReviewApplicability> EvaluateAll(ProjectApplicabilityInput input) =>
        ReviewCatalog.All.ToDictionary(r => r.ReviewId, r => Evaluate(r.ReviewId, input), StringComparer.Ordinal);

    public static ReviewApplicability Evaluate(string reviewId, ProjectApplicabilityInput input)
    {
        var review = ReviewCatalog.Find(reviewId) ?? throw new ArgumentException($"Unknown review '{reviewId}'.", nameof(reviewId));
        return reviewId switch
        {
            "source-analysis" => SourceAnalysis(review, input),
            "quality-review" => input.HasRequirements
                ? Result(review, ApplicabilityStatus.Applicable, "Requirements are loaded for the selected project.", input)
                : Result(review, ApplicabilityStatus.NotEnoughEvidence, "No requirements are loaded; there is nothing to assess yet.", input, "Select a project with specification documents."),
            "frontend-quality-review" => Frontend(review, input),
            "critical-e2e-regression" => input.HasBrowserTarget
                ? Result(review, ApplicabilityStatus.Applicable, "A browser target is configured.", input)
                : NeedsTargetOrNotApplicable(review, input, Capability.FrontendApplication, "Configure a target application URL."),
            "api-quality-review" => Api(review, input),
            "performance-test-review" => Performance(review, input),
            "integration-quality-review" => Integration(review, input),
            "dependency-review" => Dependency(review, input),
            // A baseline is optional: the current-state review runs on one snapshot; change-risk rules wait for a baseline.
            "code-risk-review" => input.HasSourceSnapshot
                ? Result(review, ApplicabilityStatus.Applicable, "Source evidence is ready. Run the current-state review now; select a baseline later for change-risk analysis.", input)
                : Result(review, ApplicabilityStatus.NotEnoughEvidence, "Source evidence required: no source archive has been analyzed.", input, "Open Source Analysis."),
            "pipeline-review" => Pipeline(review, input),
            "azure-environment" => Azure(review, input),
            "security-classification-review" => input.DomainExtensions.Contains(DomainExtensionIds.M2lbChildSecurityClassification)
                ? Result(review, ApplicabilityStatus.Applicable, "The M2LB child security classification extension is enabled for this environment.", input)
                : Result(review, ApplicabilityStatus.NotApplicable,
                    "Domain-specific extension for M2LB child classification (Kode 6/7, BirkId). It is not enabled for this project and is not a generic security review.", input,
                    "Apply the M2LB integration template only if this is an M2LB environment."),
            _ => Result(review, ApplicabilityStatus.NotEnoughEvidence, "No applicability rule.", input),
        };
    }

    private static ReviewApplicability SourceAnalysis(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        if (!input.HasSourceSnapshot)
            return Result(review, ApplicabilityStatus.NotEnoughEvidence, "No source archive has been analyzed.", input, "Upload a source archive in Source Analysis.");
        var languages = input.Technologies.Where(t => t.Area == TechnologyArea.Language).ToList();
        var supported = languages.Where(t => TechnologySupportRegistry.Find(t.TechnologyId) is { } d && TechnologySupportRegistry.IsSupported(d.SourceAnalysis)).ToList();
        var unsupported = languages.Except(supported).ToList();
        if (input.Technologies.Count == 0)
            return Result(review, ApplicabilityStatus.Unsupported, "No technology BirkNext recognises was found in the archive; nothing could be analyzed (a tool limitation, not a project finding).", input);
        if (languages.Count == 0)
            return Result(review, ApplicabilityStatus.PartiallyApplicable, "No programming language BirkNext recognises was found; configuration, IaC, contracts and pipelines are still read.", input);
        if (supported.Count == 0)
            return Result(review, ApplicabilityStatus.Unsupported,
                $"Source language semantics are not supported for {Names(unsupported)}. Configuration, IaC, contracts and pipelines in the archive are still read.", input);
        if (unsupported.Count > 0)
            return Result(review, ApplicabilityStatus.PartiallyApplicable, $"{Names(supported)} analyzed; {Names(unsupported)} detected but not analyzed.", input);
        return Result(review, ApplicabilityStatus.Applicable, $"{Names(supported)} source analyzed.", input);
    }

    private static ReviewApplicability Frontend(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        if (input.HasBrowserTarget)
            return Result(review, ApplicabilityStatus.Applicable, "A browser target is configured; the runtime review is framework-independent.", input);
        return NeedsTargetOrNotApplicable(review, input, Capability.FrontendApplication, "Configure a target application URL.");
    }

    private static ReviewApplicability NeedsTargetOrNotApplicable(ReviewDescriptor review, ProjectApplicabilityInput input, Capability indicator, string action)
    {
        if (input.Has(indicator))
            return Result(review, ApplicabilityStatus.NeedsConfiguration, "The source shows a browser frontend, but no target URL is configured.", input, action);
        if (input.HasSourceSnapshot)
            return Result(review, ApplicabilityStatus.NotApplicable, "No browser frontend was detected in the analyzed source and no target is configured.", input, action);
        return Result(review, ApplicabilityStatus.NeedsConfiguration, "No target URL is configured.", input, action);
    }

    private static ReviewApplicability Api(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        var http = input.Has(Capability.RestApi) || input.Has(Capability.GraphQlApi);
        var other = input.Has(Capability.SoapApi) || input.Has(Capability.GrpcApi);
        if (input.HasApiTarget)
            return other && !http
                ? Result(review, ApplicabilityStatus.PartiallyApplicable, "A target is configured, but the detected API style (SOAP/gRPC) is not supported; only HTTP checks apply.", input)
                : Result(review, ApplicabilityStatus.Applicable, "An API target is configured.", input);
        if (other && !http)
            return Result(review, ApplicabilityStatus.Unsupported, "The source exposes SOAP or gRPC services; API Quality Review supports REST and GraphQL only.", input);
        if (http) return Result(review, ApplicabilityStatus.NeedsConfiguration, "The source exposes an HTTP API, but no API target is configured.", input, "Configure a target and discover endpoints.");
        if (input.HasSourceSnapshot && !input.Has(Capability.BackendApplication))
            return Result(review, ApplicabilityStatus.NotApplicable, "No API was detected in the analyzed source and no target is configured.", input);
        return Result(review, ApplicabilityStatus.NeedsConfiguration, "No API target is configured.", input, "Configure a target and discover endpoints.");
    }

    /// <summary>HTTP/API load tests need an HTTP target; SOAP/gRPC-only services are not supported by the HTTP providers.</summary>
    private static ReviewApplicability Performance(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        var http = input.Has(Capability.RestApi) || input.Has(Capability.GraphQlApi);
        var other = input.Has(Capability.SoapApi) || input.Has(Capability.GrpcApi);
        if (input.HasApiTarget)
            return other && !http
                ? Result(review, ApplicabilityStatus.PartiallyApplicable, "A target is configured, but the detected API style (SOAP/gRPC) is not supported by the HTTP load-test providers.", input)
                : Result(review, ApplicabilityStatus.Applicable, "An HTTP target is configured; define a scenario, workload and thresholds.", input);
        if (http) return Result(review, ApplicabilityStatus.NeedsConfiguration, "The source exposes an HTTP API, but no target is configured.", input, "Configure a target application URL.");
        if (input.HasSourceSnapshot && !input.Has(Capability.BackendApplication) && !input.Has(Capability.FrontendApplication))
            return Result(review, ApplicabilityStatus.NotApplicable, "No HTTP/API target was detected in the analyzed source and no target is configured.", input);
        return Result(review, ApplicabilityStatus.NeedsConfiguration, "No HTTP target is configured.", input, "Configure a target application URL.");
    }

    private static ReviewApplicability Integration(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        if (input.ConfiguredIntegrations.Count > 0)
        {
            var deep = input.ConfiguredIntegrations.Where(id => TechnologySupportRegistry.Find(id) is { } d && TechnologySupportRegistry.IsSupported(d.RuntimeObservation)).Distinct().ToList();
            var shallow = input.ConfiguredIntegrations.Except(deep).Distinct().ToList();
            if (deep.Count == 0)
                return Result(review, ApplicabilityStatus.PartiallyApplicable,
                    $"Configured integrations ({Names(shallow)}) are assessed for configuration only; BirkNext has no runtime provider for them.", input);
            return shallow.Count == 0
                ? Result(review, ApplicabilityStatus.Applicable, "Configured integrations have configuration and runtime evidence providers.", input)
                : Result(review, ApplicabilityStatus.PartiallyApplicable, $"Runtime evidence for {Names(deep)}; configuration only for {Names(shallow)}.", input);
        }
        if (input.Has(Capability.Messaging) || input.Has(Capability.EventStreaming) || input.Has(Capability.FileIntegration))
            return Result(review, ApplicabilityStatus.NeedsConfiguration, "The source shows integrations, but none is configured.", input, "Add integrations in Integrations.");
        return input.HasSourceSnapshot
            ? Result(review, ApplicabilityStatus.NotApplicable, "No integrations are configured or detected in the analyzed source.", input, "Add integrations in Integrations if the project has them.")
            : Result(review, ApplicabilityStatus.NeedsConfiguration, "No integrations are configured.", input, "Add integrations in Integrations.");
    }

    private static ReviewApplicability Dependency(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        if (input.HasSbom) return Result(review, ApplicabilityStatus.Applicable, "An SBOM provides an ecosystem-neutral package inventory.", input);
        if (!input.HasSourceSnapshot)
            return Result(review, ApplicabilityStatus.NotEnoughEvidence, "No source archive or SBOM is available.", input, "Upload source in Source Analysis or import an SBOM.");
        var ecosystems = input.Technologies.Where(t => t.Area == TechnologyArea.Dependency).ToList();
        var native = ecosystems.Where(t => TechnologySupportRegistry.Find(t.TechnologyId) is { } d && TechnologySupportRegistry.IsSupported(d.SourceAnalysis)).ToList();
        var unsupported = ecosystems.Except(native).ToList();
        if (ecosystems.Count == 0) return Result(review, ApplicabilityStatus.NotApplicable, "No package manifests were found in the analyzed source.", input);
        if (native.Count == 0)
            return Result(review, ApplicabilityStatus.Unsupported, $"Manifests for {Names(unsupported)} are not read natively.", input, "Import a CycloneDX or SPDX SBOM.");
        return unsupported.Count == 0
            ? Result(review, ApplicabilityStatus.Applicable, $"{Names(native)} manifests are read.", input)
            : Result(review, ApplicabilityStatus.PartiallyApplicable, $"{Names(native)} read; {Names(unsupported)} not read natively.", input, "Import an SBOM to cover the rest.");
    }

    private static ReviewApplicability Pipeline(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        if (!input.HasSourceSnapshot)
            return Result(review, ApplicabilityStatus.NotEnoughEvidence, "No source archive has been analyzed.", input, "Upload source that contains pipeline definitions.");
        // Outdated evidence is not "no pipelines": the snapshot was read by an older CI/CD analyzer, so pipelines cannot be judged yet.
        if (input.CiCdEvidenceOutdated)
            return Result(review, ApplicabilityStatus.NeedsRefresh,
                input.CiCdEvidenceVersion is { } v
                    ? $"The latest snapshot has CI/CD evidence v{v}; Pipeline Review needs v{BirkNext.PipelineReview.PipelineReviewText.RequiredCiCdVersion}."
                    : "The latest snapshot was analyzed before CI/CD evidence existed.", input, "Analyze the source again in Source Analysis.");
        var pipelines = input.Technologies.Where(t => t.Area == TechnologyArea.Pipeline).ToList();
        if (pipelines.Count == 0)
            return Result(review, ApplicabilityStatus.NotApplicable, "No pipeline definitions were found in the analyzed source (they may live in another repository).", input);
        var full = pipelines.Where(t => TechnologySupportRegistry.Find(t.TechnologyId)?.SourceAnalysis == SupportLevel.Full).ToList();
        return full.Count == pipelines.Count
            ? Result(review, ApplicabilityStatus.Applicable, $"{Names(full)} definitions are analyzed.", input)
            : Result(review, ApplicabilityStatus.PartiallyApplicable, $"{Names(pipelines.Except(full))} definitions are read by pattern only.", input);
    }

    private static ReviewApplicability Azure(ReviewDescriptor review, ProjectApplicabilityInput input)
    {
        if (input.Detected("cloud.azure") || input.ConfiguredIntegrations.Any(i => i is "integration.eventhub" or "integration.servicebus"))
            return Result(review, ApplicabilityStatus.Applicable, "Azure evidence was found.", input);
        var other = input.Technologies.Where(t => t.TechnologyId is "cloud.aws" or "cloud.gcp").ToList();
        if (other.Count > 0)
            return Result(review, ApplicabilityStatus.Unsupported, $"The project uses {Names(other)}; BirkNext has runtime environment analysis for Azure only.", input);
        return input.HasSourceSnapshot
            ? Result(review, ApplicabilityStatus.NotApplicable, "No Azure evidence was found in the analyzed source.", input)
            : Result(review, ApplicabilityStatus.NotEnoughEvidence, "No source archive has been analyzed.", input);
    }

    private static string Names(IEnumerable<DetectedTechnology> technologies) => string.Join(", ", technologies.Select(t => t.DisplayName).Distinct());
    private static string Names(IEnumerable<string> technologyIds) =>
        string.Join(", ", technologyIds.Select(id => TechnologySupportRegistry.Find(id)?.DisplayName ?? id).Distinct());

    private static ReviewApplicability Result(ReviewDescriptor review, ApplicabilityStatus status, string reason, ProjectApplicabilityInput input, string? action = null)
    {
        var available = review.Requires.Where(c => Available(c, input)).ToList();
        return new ReviewApplicability
        {
            Status = status, Reason = reason, Action = action, RequiredCapabilities = [.. review.Requires], AvailableCapabilities = available,
            MissingCapabilities = review.Requires.Except(available).ToList(),
            Evidence = input.Capabilities.Where(c => review.Requires.Contains(c.Capability)).Select(c => c.Basis).Distinct().Take(5).ToList(),
        };
    }

    private static bool Available(Capability c, ProjectApplicabilityInput input) => c switch
    {
        Capability.SourceCode => input.HasSourceSnapshot,
        Capability.BrowserTarget => input.HasBrowserTarget,
        Capability.ApiTarget => input.HasApiTarget,
        Capability.Requirements => input.HasRequirements,
        Capability.Documentation => input.HasDocumentation,
        Capability.IntegrationCatalog => input.ConfiguredIntegrations.Count > 0,
        Capability.PackageInventory => input.HasSbom || input.Has(c),
        Capability.DomainExtension => input.DomainExtensions.Count > 0,
        _ => input.Has(c),
    };
}

/// <summary>Maps a configured catalog entry onto a registry technology. Kafka, RabbitMQ, ActiveMQ and SOAP are catalogued as Other/HttpApi
/// today, so their names decide — the catalog type alone would claim REST runtime support for a SOAP service.</summary>
public static class IntegrationTechnology
{
    public static string Map(BirkNext.Integrations.IntegrationKind kind, params string?[] names)
    {
        var text = string.Join(" ", names.Where(n => !string.IsNullOrWhiteSpace(n)));
        bool Has(string s) => text.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("kafka")) return "integration.kafka";
        if (Has("rabbit")) return "integration.rabbitmq";
        if (Has("activemq") || Has("jms")) return "integration.activemq";
        if (Has("soap") || Has("wsdl")) return "integration.soap";
        if (Has("grpc")) return "integration.grpc";
        if (Has("graphql")) return "integration.graphql";
        return kind switch
        {
            BirkNext.Integrations.IntegrationKind.EventHub => "integration.eventhub",
            BirkNext.Integrations.IntegrationKind.ServiceBus => "integration.servicebus",
            BirkNext.Integrations.IntegrationKind.HttpApi => "integration.rest",
            BirkNext.Integrations.IntegrationKind.Database => "integration.database",
            BirkNext.Integrations.IntegrationKind.File => Has("s3") ? "integration.s3" : "integration.file",
            BirkNext.Integrations.IntegrationKind.IdentityProvisioning => "integration.scim",
            _ => "integration.other",
        };
    }
}

// ── Project coverage (backend → coverage page) ─────────────────────────────────────────────────────────────────────────

/// <summary>Source-derived and catalog-derived facts for one environment; the UI adds targets and workspace artifacts and evaluates applicability.</summary>
public sealed record ProjectTechnologyCoverage
{
    public string EnvironmentId { get; init; } = "";
    public Guid? SourceSnapshotId { get; init; }
    public string? SourceArchive { get; init; }
    public DateTimeOffset? AnalyzedAt { get; init; }
    /// <summary>Null when no snapshot exists or the snapshot predates technology inventory (re-analyze to see it).</summary>
    public SourceTechnologyCoverage? Source { get; init; }
    public List<string> ConfiguredIntegrations { get; init; } = [];
    public List<string> DomainExtensions { get; init; } = [];
    public List<string> Notices { get; init; } = [];
    /// <summary>CI/CD evidence version of the latest snapshot (null when it has no CI/CD evidence domain).</summary>
    public int? CiCdEvidenceVersion { get; init; }
    /// <summary>True when the latest snapshot's CI/CD evidence is older than Pipeline Review needs (see <see cref="ProjectApplicabilityInput.CiCdEvidenceOutdated"/>).</summary>
    public bool CiCdEvidenceOutdated { get; init; }
    /// <summary>The snapshot's analysis outcome over the areas it contains (the shared <see cref="BirkNext.Integrations.SourceSetupOutcome.Overall"/> rule
    /// the Snapshot Registry uses) — a stored snapshot is not an analyzed one. Null from older backends.</summary>
    public BirkNext.Snapshots.SnapshotProcessingStatus? SourceOutcome { get; init; }
    /// <summary>The snapshot's per-area outcomes (application code, architecture, evidence domains).</summary>
    public List<BirkNext.Integrations.SourceSetupArea> SourceAreas { get; init; } = [];
}
