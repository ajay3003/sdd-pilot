using System.Text.Json.Serialization;

namespace BirkNext.InfrastructureReview;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-14 (user: «yes, make Infrastructure Review in Verktøy»): Infrastructure Review — what the project's Terraform says about the
// non-production environments a tester uses (QA, TT02/test, dev), checked against the Target Environments: addresses, health probes,
// HTTPS/TLS/public access, identity and Key Vault access, QA ↔ TT02 drift, secrets written as plain values (key name only), and environments
// that exist on one side only. Read from the shared Source Analysis Infrastructure evidence — Terraform is parsed ONLY there
// (InfrastructureConsumerMigrationTests). Production is never shown: InfrastructureProduction.Hide first, production/unknown Target
// Environments are never compared, an unknown environment is hidden. «Not stated in Terraform» is a limit, never a pass.
// Design: AIAssisted/docs/testing/infrastructure-review-2026-12-14.md. Pure contracts: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The seven checks, in the order the page shows them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InfraCheck { Addresses, Health, Transport, Identity, Drift, Secrets, Environments }

/// <summary>How one finding reads. <see cref="Ok"/> is the only green one, and only when Terraform states it; <see cref="Limit"/> = not stated,
/// computed or not comparable (never a pass); <see cref="Attention"/> = worth fixing before testing; <see cref="Info"/> = for the tester's
/// information (for example «closed to the internet: use VPN»).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InfraOutcome { Ok, Attention, Limit, Info }

/// <summary>One fact's place in the source: a repository-relative file and a 1-based line (0 = the whole file).</summary>
/// <summary>
/// Known gaps 2026-12-14: one resilience-relevant fact Terraform states (or does not state) for one resource. <see cref="Kind"/> «Health»: the
/// probe <see cref="Paths"/> and its <see cref="Interval"/> when stated. «Timeout»: the platform's request <see cref="Timeout"/> when stated.
/// <see cref="State"/>: «Declared», «Not stated» (a limit, never a pass) or «Not read» (analysed before BirkNext read it).
/// </summary>
public sealed record InfraResilienceFact(string Subject, string ResourceType, string Platform, string Kind, IReadOnlyList<string> Environments, string State)
{
    public const string HealthKind = "Health", TimeoutKind = "Timeout", Declared = "Declared", NotStated = "Not stated in Terraform", NotRead = "Not read";
    public IReadOnlyList<string> Paths { get; init; } = [];
    public TimeSpan? Interval { get; init; }
    /// <summary>What the interval means («between probes», «before an unhealthy instance is removed»).</summary>
    public string? IntervalMeaning { get; init; }
    public TimeSpan? Timeout { get; init; }
    /// <summary>The Terraform setting the value comes from («backend_http_settings.request_timeout»), or why none can be.</summary>
    public string? Setting { get; init; }
    public InfraEvidence? Evidence { get; init; }
    /// <summary>The resource's name in each environment (from that environment's variable file), when it differs per environment.</summary>
    public IReadOnlyDictionary<string, string> NamesByEnvironment { get; init; } = new Dictionary<string, string>();

    /// <summary>The resource's name in <paramref name="environment"/>, else <see cref="Subject"/>.</summary>
    public string SubjectIn(string environment) => NamesByEnvironment.TryGetValue(environment, out var n) ? n : Subject;
}

public sealed record InfraEvidence(string File, int Line, string Fact)
{
    public string Text => Line > 0 ? $"{File}:{Line}" : File;
}

/// <summary>A Target Environment as the page sends it (the Target Environments live in the browser). Only id, name, type and the URLs the
/// checks compare; never credentials. Production and unknown types are dropped by the rules, whatever the page sends.</summary>
public sealed record InfraTargetInput(string Id, string Name, string EnvironmentType, string? FrontendUrl = null, string? ApiUrl = null, string? HealthEndpoint = null);

/// <summary>POST api/infrastructure-review: the snapshot (null = the newest with Terraform) and the Target Environments to compare with.</summary>
public sealed record InfraReviewRequest(Guid? SnapshotId, IReadOnlyList<InfraTargetInput>? Targets);

/// <summary>One finding of one check. <see cref="Environments"/> are the labels it applies to («QA», «TT02»), or «Not tied to an environment».
/// <see cref="Configured"/> is a Target Environment value (never a production one); <see cref="Declared"/> what Terraform declares. A secret's
/// value is never here: the evidence holds none, and a secret finding names the key only.</summary>
public sealed record InfraFinding
{
    public string Id { get; init; } = "";
    public InfraCheck Check { get; init; }
    public IReadOnlyList<string> Environments { get; init; } = [];
    public string Subject { get; init; } = "";
    public InfraOutcome Outcome { get; init; }
    /// <summary>The short state shown on the row: «Matches», «Differs», «Missing», «Not stated in Terraform», «Declared» …</summary>
    public string State { get; init; } = "";
    public string Title { get; init; } = "";
    public string Explanation { get; init; } = "";
    public string WhatToDo { get; init; } = "";
    public string? Configured { get; init; }
    public IReadOnlyList<string> Declared { get; init; } = [];
    public IReadOnlyList<InfraEvidence> Evidence { get; init; } = [];

    public bool In(string environment) => Environments.Contains(environment, StringComparer.OrdinalIgnoreCase);
}

/// <summary>One reviewed environment (QA, TT02/test, dev only): how Terraform names it, what it declares, and the Target Environments that are it.</summary>
public sealed record InfraEnvironmentView(string Key, string Label, string Kind, int Order, string Basis, IReadOnlyList<string> Files, int Resources, int Addresses,
    IReadOnlyList<string> Targets, bool InTerraform);

public static class InfraReviewStates
{
    public const string Reviewed = "Reviewed", NoSource = "NoSource", NoTerraform = "NoTerraform", NeedsReanalysis = "NeedsReanalysis";
}

/// <summary>The review of one snapshot. Production is never part of it; <see cref="ProductionHidden"/> and <see cref="HiddenEnvironments"/>
/// only count what was left out.</summary>
public sealed record InfraReviewResult
{
    public string State { get; init; } = InfraReviewStates.NoSource;
    public string? StateReason { get; init; }
    public Guid? SnapshotId { get; init; }
    public string? ArchiveName { get; init; }
    public DateTimeOffset? AnalyzedAt { get; init; }
    public int AnalyzerVersion { get; init; }
    public IReadOnlyList<InfraEnvironmentView> Environments { get; init; } = [];
    public IReadOnlyList<InfraFinding> Findings { get; init; } = [];
    /// <summary>Declarations removed because they may belong to production.</summary>
    public int ProductionHidden { get; init; }
    /// <summary>Environments in Terraform that are not reviewed: production was removed before; these are staging, local and unknown ones.</summary>
    public int HiddenEnvironments { get; init; }
    /// <summary>Target Environments not compared: production, unknown, RC and local ones (never named).</summary>
    public int HiddenTargets { get; init; }
    public IReadOnlyList<string> Limitations { get; init; } = [];
    /// <summary>Known gaps 2026-12-14: what Terraform states about health probes and platform timeouts (Front Door, Application Gateway, API
    /// Management), for the Resilience overview's Infrastructure layer. Production is removed first, like every finding.</summary>
    public IReadOnlyList<InfraResilienceFact> Resilience { get; init; } = [];

    public int Count(InfraOutcome outcome) => Findings.Count(f => f.Outcome == outcome);
}

public sealed record InfraReviewSource(Guid Id, string ArchiveName, DateTimeOffset AnalyzedAt, string? Repository, bool HasTerraform);

public sealed record InfraReviewSources(bool SourceAnalysisEnabled, IReadOnlyList<InfraReviewSource> Snapshots, Guid? DefaultSnapshotId);

/// <summary>One case of the seeded «Infrastruktur røyktest i QA» with the result the testplan holds (latest in the current round).</summary>
public sealed record InfraPlanCaseView(string CaseId, string StableId, string Title, string? Priority)
{
    public BirkNext.TestPlanning.ScenarioExecutionEvent? Recorded { get; init; }
}

public sealed record InfraPlanView(Guid PlanId, string PlanName, string? SeedKey, bool Archived, string? Kind, IReadOnlyList<InfraPlanCaseView> Cases);

/// <summary>GET api/infrastructure-review/testplans: the seeded plan (and any plan whose cases use Infrastructure Review).</summary>
public sealed record InfraTestplansView(IReadOnlyList<InfraPlanView> Plans, string SmokePlanName);

/// <summary>Story closure hook: what a story that changes these paths means for the infrastructure (non-production files only).</summary>
public sealed record InfraStoryImpactResult(bool TouchesInfrastructure, IReadOnlyList<string> Reasons, string? Recommendation);

public sealed record InfraStoryImpactRequest(IReadOnlyList<string>? Paths, Guid? SnapshotId = null);

public static class InfrastructureReviewNames
{
    public const string PageTitle = "Infrastructure Review";
    public const string Route = "/infrastructure-review";
    /// <summary>The seeded smoke testplan (Norwegian, like every testplan).</summary>
    public const string SmokePlanName = "Infrastruktur røyktest i QA";
    public const string SmokePlanKeyPrefix = "infrastructure-review-smoke:";
    public const string NotStated = "Not stated in Terraform";
    public const string NotStatedTooltip = "Terraform does not say. That is a limit, not a pass: the value may be set elsewhere (portal, pipeline, a module BirkNext could not read) or not at all.";
    public const string NotTied = "Not tied to an environment";

    public static string Label(InfraCheck check) => check switch
    {
        InfraCheck.Addresses => "Addresses vs Target Environments",
        InfraCheck.Health => "Health probes",
        InfraCheck.Transport => "HTTPS, TLS and public access",
        InfraCheck.Identity => "Identity and Key Vault access",
        InfraCheck.Drift => "Drift between QA and TT02",
        InfraCheck.Secrets => "Secrets written as plain values",
        _ => "Environments on one side only",
    };

    public static string Tooltip(InfraCheck check) => check switch
    {
        InfraCheck.Addresses => "The QA (and TT02, dev) host names and URLs Terraform declares, compared with the Frontend URL and API base URL of the Target Environment for the same environment.",
        InfraCheck.Health => "The health check path or probe each app declares. Declared is not proof that it answers: the testplan checks that in QA.",
        InfraCheck.Transport => "HTTPS only, the lowest TLS version and whether the resource is open to the internet, where Terraform states them.",
        InfraCheck.Identity => "Managed identities of the apps and who may read secrets in each Key Vault, as far as Terraform declares it. Declared is not effective permission.",
        InfraCheck.Drift => "Settings and resources that differ between QA and TT02 once the environment's own name is left out. Production is never compared.",
        InfraCheck.Secrets => "A password, key or connection string written as a plain value in a variable file or settings file. Only the key name is shown, never the value.",
        _ => "Environments Terraform declares that have no Target Environment, and Target Environments with no environment in Terraform.",
    };
}
