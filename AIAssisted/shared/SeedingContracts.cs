namespace BirkNext.Seeding;

/// <summary>
/// 2026-12-09 (user: «We should have shared seed engine»; «We need same logic and rules for ALL»): one contract for everything BirkNext seeds.
/// Every seed source (testplans, Test Data, Project Sources, classification rules, the Integration catalog, the Skolenærvær default setup, testplan
/// templates, schema generation profiles, Target Environment profiles, the system guide) reports its sets in this shape and offers the same two
/// actions: «Restore missing» (adds back what was deleted, never changes an edit) and «Reset to default» (BirkNext's values again for what BirkNext
/// seeded; what a person added is kept). Everything seeded is editable and a delete stays deleted until «Restore missing».
/// </summary>
public static class SeedSources
{
    public const string Testplans = "testplans";
    public const string TestData = "test-data";
    public const string ProjectSources = "project-sources";
    public const string Classification = "classification";
    public const string IntegrationCatalog = "integration-catalog";
    public const string SkoleNaervaerSetup = "skolenaervaer-setup";
    public const string TestplanTemplates = "testplan-templates";
    public const string SchemaProfiles = "schema-profiles";
    public const string TargetEnvironments = "target-environments";
    public const string SystemGuide = "system-guide";
    public const string UnattendedLogin = "unattended-login";
    public const string ApiAreas = "api-areas";
    /// <summary>2026-12-11: System Settings → Logging — log levels and retention, seeded when BirkNext starts.</summary>
    public const string Logging = "logging";
    /// <summary>2026-12-14: Headless E2E › Flyter — the flows BirkNext ships («Barneprofil»), approved as shipped, editable and deletable.</summary>
    public const string HeadlessE2eFlows = "headless-e2e-flows";
}

/// <summary>Where a seed set lives: per project (testplans, rules), per Target Environment (Integration catalog, Skolenærvær) or global.</summary>
public enum SeedScopeKind { Global, Project, Environment }

/// <summary>The project and Target Environment the caller looks at; a set of another scope ignores what it does not need.</summary>
public sealed record SeedScope(string? ProjectKey = null, string? EnvironmentId = null, string? EnvironmentType = null);

/// <summary>
/// One seeded set: <see cref="Trigger"/> says when BirkNext seeds it («Seeded when M2LB is imported»), <see cref="Items"/>/<see cref="Missing"/>/
/// <see cref="Edited"/> what it holds now (null when the source cannot count), <see cref="KeptOnReset"/> what «Reset to default» keeps
/// («Your own cases are kept»), <see cref="Link"/> the page where its content is edited.
/// </summary>
public sealed record SeedSet(string Source, string Key, string Name, string Area, string Trigger, SeedScopeKind Scope, string Link, string KeptOnReset)
{
    public bool Applied { get; init; } = true;
    public int? Items { get; init; }
    public int? Missing { get; init; }
    public int? Edited { get; init; }
    public bool CanRestoreMissing { get; init; } = true;
    public bool CanResetToDefault { get; init; } = true;
    /// <summary>The trigger and what Reset keeps in Norwegian, for the Manual/Technical Testing and Skolenærvær pages (null = use the English text).</summary>
    public string? TriggerNorwegian { get; init; }
    public string? KeptOnResetNorwegian { get; init; }
    /// <summary>Why an action is not offered for this set now (e.g. «Apply the template first»), or null.</summary>
    public string? Note { get; init; }
}

public enum SeedAction { RestoreMissing, ResetToDefault }

/// <summary>The outcome of one action: how many items it added back or reset, and a sentence for the person.</summary>
public sealed record SeedActionResult(string Source, string Key, SeedAction Action, int Count, string Message);
