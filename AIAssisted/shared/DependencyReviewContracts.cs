using System.Text.Json.Serialization;

namespace BirkNext.Dependencies;

// Dependency / supply-chain review with Renovate as one evidence source. Static policy (config + declared dependencies) is kept apart from
// repository runtime (whether Renovate actually runs). Simulation uses SYNTHETIC candidate versions to test the policy only: a simulated
// candidate is never "latest", "available" or "published". No dependency file, branch, commit, PR or Renovate run is ever produced.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RenovateCoverage { Configured, Inherited, Partial, Missing, NotAssessed }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DependencyUpdateType { Patch, Minor, Major, Digest, NotAssessable }

/// <summary>What Renovate's policy would do with an update. Deferred by schedule is not blocked; ignored is not up to date.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PolicyResult { Allowed, Blocked, BlockedByVersionConstraint, RequiresApproval, DeferredBySchedule, Ignored, NotProposed, NotAssessable }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DependencyFindingSeverity { NeedsReview, Warning, Info }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReviewCategoryState { Ready, NeedsReview, Partial, Missing, Issue, NotConfigured, NotAssessed }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ManagerState { Enabled, DisabledByConfig, DisabledByDefault, IgnoredByPaths, NoConfig }

public sealed record SourceProvenance(string File, int Line);

public sealed record RenovateConfigFile
{
    public string Repository { get; init; } = "";
    public string Path { get; init; } = "";
    public string Sha256 { get; init; } = "";
    /// <summary>True for the file Renovate would read (first match in Renovate's config file order, or an explicitly supplied override).</summary>
    public bool Used { get; init; }
    public bool SyntaxValid { get; init; }
    public string? SyntaxError { get; init; }
    public string Note { get; init; } = "";
}

public sealed record RenovateRule
{
    public int Index { get; init; }
    public string? Description { get; init; }
    /// <summary>Matcher key → values exactly as configured (e.g. matchFileNames → ["Aspire/**"]).</summary>
    public Dictionary<string, List<string>> Matchers { get; init; } = [];
    /// <summary>Policy settings the rule applies (enabled, automerge, groupName, schedule …); secrets redacted.</summary>
    public Dictionary<string, string> Settings { get; init; } = [];
    public List<string> UnsupportedMatchers { get; init; } = [];
    public List<string> DeprecatedKeys { get; init; } = [];
    public string? GroupName { get; init; }
    public int MatchedDependencies { get; init; }
    public SourceProvenance? Location { get; init; }
    /// <summary>2026-12-08 (gap #2): the built-in preset this rule was expanded from (BirkNext's hand-written subset); null = the repository's own rule.</summary>
    public string? Preset { get; init; }
}

public sealed record DeclaredDependency
{
    public string Repository { get; init; } = "";
    public string Manager { get; init; } = "";
    public string? Datasource { get; init; }
    public string? DepType { get; init; }
    public string PackageName { get; init; } = "";
    /// <summary>The value as declared: an exact version, a range (e.g. [1.0,2.0)), a floating version or a Docker tag.</summary>
    public string? CurrentValue { get; init; }
    public bool IsRange { get; init; }
    public string? Digest { get; init; }
    /// <summary>The file that owns the version (Directory.Packages.props under central package management, not every csproj).</summary>
    public string OwnerFile { get; init; } = "";
    public int Line { get; init; }
    public List<string> ReferencedBy { get; init; } = [];
    /// <summary>Why Renovate would not process this dependency at all (ignoreDeps, ignorePaths, manager not enabled), when it would not.</summary>
    public string? IgnoredBy { get; init; }
}

public sealed record RuleMatch
{
    public int RuleIndex { get; init; }
    public string? Description { get; init; }
    public List<string> MatchedOn { get; init; } = [];
    public Dictionary<string, string> Applied { get; init; } = [];
}

public sealed record EffectivePolicy
{
    public bool Enabled { get; init; } = true;
    public bool? Automerge { get; init; }
    public string? AutomergeType { get; init; }
    public string? GroupName { get; init; }
    public List<string> Schedule { get; init; } = [];
    public string? AllowedVersions { get; init; }
    public string? RangeStrategy { get; init; }
    public bool? DependencyDashboardApproval { get; init; }
    public string? MinimumReleaseAge { get; init; }
    public List<string> Labels { get; init; } = [];
    public bool? IgnoreUnstable { get; init; }
    /// <summary>Setting → which layer set it ("repository config", "rule #7 …"), for "why".</summary>
    public Dictionary<string, string> Sources { get; init; } = [];
}

/// <summary>A policy test with a SYNTHETIC candidate version — the candidate is a test value, never an observed or published version.</summary>
public sealed record PolicySimulation
{
    public string Repository { get; init; } = "";
    public string PackageName { get; init; } = "";
    public string Manager { get; init; } = "";
    public string? Datasource { get; init; }
    public string? OwnerFile { get; init; }
    public string? CurrentValue { get; init; }
    public string? CandidateVersion { get; init; }
    public bool IsSyntheticCandidate { get; init; } = true;
    public string Scenario { get; init; } = "";
    public DependencyUpdateType UpdateType { get; init; }
    public List<RuleMatch> MatchedRules { get; init; } = [];
    public EffectivePolicy Effective { get; init; } = new();
    public PolicyResult Result { get; init; }
    public string Explanation { get; init; } = "";
    /// <summary>Why the result is partial (e.g. an unexpanded preset), never hidden.</summary>
    public List<string> Limitations { get; init; } = [];
}

public sealed record DependencyFinding
{
    public string RuleId { get; init; } = "";
    public DependencyFindingSeverity Severity { get; init; }
    public string Repository { get; init; } = "";
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public int? RuleIndex { get; init; }
    public List<string> Evidence { get; init; } = [];
}

public sealed record ManagerCoverage
{
    public string Manager { get; init; } = "";
    public int Files { get; init; }
    public int Dependencies { get; init; }
    public ManagerState State { get; init; }
    public string Detail { get; init; } = "";
}

public sealed record ReviewCategory(string Name, ReviewCategoryState State, string Detail);

public sealed record RepositoryDependencyReview
{
    public string Repository { get; init; } = "";
    public string ArchiveSha256 { get; init; } = "";
    public RenovateCoverage Coverage { get; init; }
    public string CoverageDetail { get; init; } = "";
    public List<RenovateConfigFile> ConfigFiles { get; init; } = [];
    public string? ConfigHash { get; init; }
    public List<string> Extends { get; init; } = [];
    public List<string> UnresolvedPresets { get; init; } = [];
    /// <summary>2026-12-08 (gap #2): presets expanded offline from BirkNext's hand-written subset. Empty for reviews stored before.</summary>
    public List<string> ExpandedPresets { get; init; } = [];
    /// <summary>2026-12-08: where each NuGet package is used in this source's C# (by its namespace). Null = analysed before this was read.</summary>
    public List<PackageCodeUse>? CodeUse { get; init; }
    public bool ConfigSyntaxValid { get; init; }
    public List<string> ValidationIssues { get; init; } = [];
    public List<string> UnrecognizedKeys { get; init; } = [];
    public List<ManagerCoverage> Managers { get; init; } = [];
    public List<DeclaredDependency> Dependencies { get; init; } = [];
    public List<RenovateRule> Rules { get; init; } = [];
    public List<string> IgnoreDeps { get; init; } = [];
    public List<string> IgnorePaths { get; init; } = [];
    public Dictionary<string, string> RepositorySettings { get; init; } = [];
    public List<PolicySimulation> Simulations { get; init; } = [];
    public List<DependencyFinding> Findings { get; init; } = [];
    public ReviewCategory SecurityUpdatePolicy { get; init; } = new("Security-update policy", ReviewCategoryState.NotAssessed, "");
    public ReviewCategory RuntimeAutomation { get; init; } = new("Runtime automation", ReviewCategoryState.NotAssessed, "");
    public List<string> AutomationEvidence { get; init; } = [];
    /// <summary>Redacted, normalized config the simulations used — so later single-package simulations use the same snapshot.</summary>
    public string? NormalizedConfig { get; init; }
    /// <summary>Manifests of ecosystems BirkNext does not read (Maven, npm, pip …): their dependencies are not in this review — a tool
    /// limitation reported as such, never a project defect. Import an SBOM to review them.</summary>
    public List<string> UnsupportedManifests { get; init; } = [];
    public string? DriftSincePrevious { get; init; }

    // ── 2026-12-14 supply-chain gaps (DependencySupplyChainContracts.cs; facts: DependencySupplyChainFacts). Null = stored before it was read
    //    («not known», never «none»). ──
    /// <summary>Gap 1: packages declared at different exact versions inside this source, by module.</summary>
    public List<InSourceVersionDifference>? InSourceVersionDifferences { get; init; }
    /// <summary>Gap 2: whether indirect packages were read (lock files), and how much of the source they cover.</summary>
    public IndirectPackageCoverage? IndirectCoverage { get; init; }
    /// <summary>Gap 2: the indirect packages the lock files resolved (checked against advisories by the dependency health review).</summary>
    public List<IndirectPackage>? IndirectPackages { get; init; }
    /// <summary>Gap 2: direct references that seem to raise an indirect version (neutral).</summary>
    public List<OverrideReference>? Overrides { get; init; }
    /// <summary>Gap 2: own-family packages that are never looked up publicly, and whether their dependencies are still read.</summary>
    public List<PrivatePackageNote>? PrivatePackages { get; init; }
    /// <summary>Gap 3: warning and NuGet audit settings per project.</summary>
    public List<ProjectBuildSettings>? BuildSettings { get; init; }
    /// <summary>Gap 3: the settings worth saying (suppressed NuGet codes, audit off …), Attention or Info.</summary>
    public List<BuildSettingFinding>? BuildSettingFindings { get; init; }
    /// <summary>Gap 4: vulnerability ignore files and their active exceptions.</summary>
    public VulnerabilityIgnoreReport? IgnoreFiles { get; init; }
}

public sealed record DependencyReviewResult
{
    public Guid RunId { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
    public string Label { get; init; } = "";
    public string EvaluationMechanism { get; init; } = "";
    public List<string> UnsupportedSemantics { get; init; } = [];
    public List<RepositoryDependencyReview> Repositories { get; init; } = [];
    public List<ReviewCategory> Categories { get; init; } = [];
    /// <summary>The exact Source Analysis snapshots reviewed. Null for legacy runs over directly uploaded archives (never back-filled).</summary>
    public ReviewSourceScope? SourceScope { get; init; }
    public List<CrossSourceObservation> CrossSource { get; init; } = [];
    public List<SourceRelationship> SourceRelationships { get; init; } = [];
    /// <summary>2026-12-08: the packages the reviewed sources publish. Empty for runs stored before (never back-filled).</summary>
    public List<ReviewedPublishedPackage> PublishedPackages { get; init; } = [];
    /// <summary>2026-12-08 (gap #6): per reviewed source, its committed lock files and the published packages they resolve. Empty for runs stored
    /// before (never back-filled; shown as «not known»).</summary>
    public List<ReviewedLockUse> LockUses { get; init; } = [];
}

/// <summary>One source's lock-file use of packages another selected source publishes. <see cref="LockFiles"/> null = its snapshot was analysed
/// before lock files were read.</summary>
public sealed record ReviewedLockUse(string Repository, List<string>? LockFiles, List<SourceResolvedPackage> Published);

/// <param name="PrimarySnapshotId">2026-12-08: the primary source snapshot the review read (null for a legacy upload): the page opens on the latest review of
/// the selected project's snapshot.</param>
public sealed record DependencyReviewRunSummary(Guid RunId, DateTimeOffset CompletedAt, string Label, int Repositories, int Findings, Guid? PrimarySnapshotId = null);

public sealed record PolicySimulationRequest
{
    public Guid RunId { get; init; }
    public string Repository { get; init; } = "";
    public string PackageName { get; init; } = "";
    public string Manager { get; init; } = "nuget";
    public string CurrentVersion { get; init; } = "";
    public string CandidateVersion { get; init; } = "";
    public string? File { get; init; }
}

public static class DependencyLabels
{
    public static string Result(PolicyResult result) => result switch
    {
        PolicyResult.BlockedByVersionConstraint => "Blocked by version constraint",
        PolicyResult.RequiresApproval => "Requires approval",
        PolicyResult.DeferredBySchedule => "Deferred by schedule",
        PolicyResult.Ignored => "Ignored by Renovate",
        PolicyResult.NotProposed => "Not proposed",
        PolicyResult.NotAssessable => "Not assessable",
        _ => result.ToString(),
    };

    public static string Category(ReviewCategoryState state) => state switch
    {
        ReviewCategoryState.NeedsReview => "Needs review",
        ReviewCategoryState.NotConfigured => "Not configured",
        ReviewCategoryState.NotAssessed => "Not assessed",
        _ => state.ToString(),
    };

    public static string Severity(DependencyFindingSeverity severity) => severity == DependencyFindingSeverity.NeedsReview ? "Needs review" : severity.ToString();

    public static string Manager(ManagerState state) => state switch
    {
        ManagerState.DisabledByConfig => "Disabled by config",
        ManagerState.DisabledByDefault => "Disabled by Renovate default",
        ManagerState.IgnoredByPaths => "Ignored by ignorePaths",
        ManagerState.NoConfig => "No Renovate config",
        _ => "Enabled",
    };

    /// <summary>The only wording allowed for a simulated version.</summary>
    public const string SyntheticCandidate = "Synthetic candidate";
}

// ── 2026-12-08 package description (local copy of nuget.org) and where a package is used ───────────────────────────────────────

/// <summary>The package author's deprecation note: why (Legacy, CriticalBugs, Other), their message, and the package to use instead (if named).</summary>
public sealed record PackageReplacement(List<string> Reasons, string? Message, string? AlternatePackage, string? AlternateRange);

/// <summary>The local copy of a public package's nuget.org description. Always shown from this copy; refreshed only on request.</summary>
public sealed record PackageInfo
{
    public string PackageId { get; init; } = "";
    public string? LatestVersion { get; init; }
    public string? Title { get; init; }
    public string? Summary { get; init; }
    public string? Description { get; init; }
    public string? ProjectUrl { get; init; }
    public string? Authors { get; init; }
    public List<string> Tags { get; init; } = [];
    public DateTimeOffset FetchedAt { get; init; }
    public string Source { get; init; } = "nuget.org";
    /// <summary>Null = the author has not marked the package as deprecated (which is not proof it is maintained).</summary>
    public PackageReplacement? Replacement { get; init; }
    /// <summary>The license as an SPDX expression (MIT, Apache-2.0 …) when the author gave one; else only <see cref="LicenseUrl"/> (or neither).</summary>
    public string? LicenseExpression { get; init; }
    public string? LicenseUrl { get; init; }
}

public enum PackageInfoState { Stored, NotFetched, Private, NotFound, Unavailable, SwitchedOff }

/// <summary>System Settings → Package descriptions. nuget.org is built in (fixed address, no key). Defaults: fetching on request on, automatic off.</summary>
public sealed record PackageInfoSettings
{
    /// <summary>Off: BirkNext never contacts nuget.org for descriptions; the local copy is still shown.</summary>
    public bool FetchEnabled { get; init; } = true;
    /// <summary>On: when a review opens, missing descriptions and copies older than <see cref="MaxAgeDays"/> are updated in the background.</summary>
    public bool AutoRefresh { get; init; }
    public int MaxAgeDays { get; init; } = 30;

    // ── Advanced ──
    /// <summary>The NuGet registration address (https). Default nuget.org; a company mirror or proxy of nuget.org may be used instead.</summary>
    public string RegistrationAddress { get; init; } = DefaultRegistrationAddress;
    public const string DefaultRegistrationAddress = "https://api.nuget.org/v3/registration5-semver1/";
    /// <summary>Seconds to wait for one answer (3–120).</summary>
    public int TimeoutSeconds { get; init; } = 20;
    /// <summary>Packages asked at the same time (1–8).</summary>
    public int Parallel { get; init; } = 4;
    /// <summary>Most packages one «update all» asks for (10–2000).</summary>
    public int MaxPackagesPerUpdate { get; init; } = 400;
    /// <summary>Extra name patterns never sent (glob, e.g. «Bufdir.*»), besides your own published packages and DependencyReview:PrivatePackagePatterns.</summary>
    /// <summary>2026-12-08 (real-data check: Buf.Meldingsutveksler.* reached nuget.org): the organisation's own name families by default.</summary>
    public List<string> NeverSendPatterns { get; init; } = ["Buf.*", "Bufdir.*"];
    /// <summary>Also treat a package as your own when it shares its first name part with one your sources publish (M2LB.* for M2LB.Common.Logging).</summary>
    public bool ProtectOwnNamePrefix { get; init; } = true;
    /// <summary>Licenses shown as «Free to use» (SPDX ids, case ignored).</summary>
    public List<string> FreeLicenses { get; init; } = ["MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "0BSD", "Unlicense", "MS-PL", "Zlib", "PostgreSQL", "CC0-1.0"];
    /// <summary>Licenses shown as «Conditions apply» (SPDX id prefixes, case ignored).</summary>
    public List<string> ConditionLicenses { get; init; } = ["GPL", "AGPL", "LGPL", "MPL", "EPL", "EUPL", "CDDL", "SSPL", "BUSL", "CC-BY-SA", "OSL"];
    /// <summary>What the ⓘ panel shows.</summary>
    public bool ShowWhereUsed { get; init; } = true;
    public bool ShowLicense { get; init; } = true;
    public bool ShowReplacement { get; init; } = true;
    public bool ShowNewVersion { get; init; } = true;
    public bool ShowAuthorDescription { get; init; } = true;
}

/// <summary>The settings with the local copy's state, for the System Settings card.</summary>
public sealed record PackageInfoOverview(PackageInfoSettings Settings, int Stored, int Replaced, DateTimeOffset? Oldest, DateTimeOffset? Newest, bool CanWrite);

/// <summary>Whether nuget.org answered just now (checked only on request).</summary>
public sealed record PackageInfoConnection(bool Reachable, string Message, int? Milliseconds, DateTimeOffset CheckedAt);

public sealed record PackageInfoResult(string PackageId, PackageInfoState State, string Message, PackageInfo? Info);

public sealed record PackageInfoRefreshRequest(string PackageId, Guid? RunId);

public sealed record PackageInfoRefreshAllResult(int Fetched, int NotSent, int NotFound, int Failed, List<PackageInfoResult> Results);

/// <summary>Where a NuGet package's namespace is used in one project: how many C# files, and how many of them are app startup or web endpoints.</summary>
public sealed record PackageCodeUse(string PackageId, string Project, int Files, int StartupFiles, int EndpointFiles, bool TestProject);
