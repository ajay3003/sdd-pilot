namespace BirkNext.Api.Models.Admin;

public class SystemSettingsResponse
{
    public ApplicationInfo Application { get; set; } = new();
    public FrontendInfo Frontend { get; set; } = new();
    public BackendInfo Backend { get; set; } = new();
    public DatabaseInfo Database { get; set; } = new();
    public RuntimeInfo Runtime { get; set; } = new();
    public LoggingInfo Logging { get; set; } = new();
    public MaintenanceInfo Maintenance { get; set; } = new();
    public FeatureVisibilityInfo FeatureVisibility { get; set; } = new();
    public AzureDevOpsInfo AzureDevOps { get; set; } = new();
    public MicrosoftSignInInfo MicrosoftSignIn { get; set; } = new();
}

/// <summary>
/// Microsoft sign-in (section <c>AzureEnvironment</c>) used by Git Sources and Azure Environment Analysis: the saved values and whether the running
/// backend still uses different ones (the sign-in client is built at startup, so a saved change applies after a restart). No secret exists here:
/// the client id is a public client's Application (client) ID.
/// </summary>
public class MicrosoftSignInInfo
{
    public bool Enabled { get; set; }
    public string ClientId { get; set; } = "";
    public string TenantId { get; set; } = "";
    public bool AllowDeviceCode { get; set; } = true;
    public bool RestartRequired { get; set; }
}

public class AzureDevOpsInfo
{
    public bool Enabled { get; set; }
    public string OrganizationUrl { get; set; } = "";
    public string Project { get; set; } = "";
    public string RepositoryId { get; set; } = "";
    public string DefaultBranch { get; set; } = "main";
    public bool PatConfigured { get; set; }
    public string PatSource { get; set; } = "Missing"; // "EnvironmentVariable" | "Configuration" | "Missing"
    public bool ActivelyUsed { get; set; }             // true = ADO provider selected at startup
}

public class AzureDevOpsConnectionTestResult
{
    public bool OverallSuccess { get; set; }
    public string? ErrorMessage { get; set; }
    public List<AzureDevOpsCheckResult> Checks { get; set; } = [];
}

public class AzureDevOpsCheckResult
{
    public string Name { get; set; } = "";
    public bool Success { get; set; }
    public string? Detail { get; set; }
}

public class ApplicationInfo
{
    public string ApplicationName { get; set; } = "";
    public string Environment { get; set; } = "";
    public string Version { get; set; } = "";
    public string? BuildNumber { get; set; }
    public string? CommitSha { get; set; }
    public string PackageMode { get; set; } = "";
}

public class FrontendInfo
{
    public string FrontendBaseUrl { get; set; } = "";
    public string ApiBaseUrl { get; set; } = "";
    public string GraphQlEndpoint { get; set; } = "";
    public string EnvironmentName { get; set; } = "";
    public bool StaticHostingMode { get; set; }
}

public class BackendInfo
{
    public string BackendBaseUrl { get; set; } = "";
    public string AspNetCoreEnvironment { get; set; } = "";
    public string ListeningUrls { get; set; } = "";
    public string CorsAllowedOrigins { get; set; } = "";
}

public class DatabaseInfo
{
    public string Mode { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; }
    public string DatabaseName { get; set; } = "";
    public string Username { get; set; } = "";
    public string Provider { get; set; } = "";
    public string MigrationStatus { get; set; } = "";
    public string ComposeProjectName { get; set; } = "";
    public string ExpectedVolumeName { get; set; } = "";
}

public class RuntimeInfo
{
    public string ComposeProjectName { get; set; } = "";
    public string ExpectedDatabaseVolume { get; set; } = "";
    public string PackageMode { get; set; } = "";
    public string? LocalPackageRoot { get; set; }
    public bool RunningFromPublishedArtifact { get; set; }
}

public class LogFileEntry
{
    public string Label { get; set; } = "";
    public string Path { get; set; } = "";
    public bool Exists { get; set; }
}

public class LoggingInfo
{
    public string Provider { get; set; } = "";
    public string MinimumLevel { get; set; } = "";
    public List<string> Sinks { get; set; } = [];
    public string LogPath { get; set; } = "";
    public string ResolvedLogsFolder { get; set; } = "";
    public string SeqUrl { get; set; } = "";
    public bool StructuredLogging { get; set; }
    public List<LogFileEntry> LogFiles { get; set; } = [];
}

public class MaintenanceInfo
{
    public bool ResetAllowed { get; set; }
    public string DatabaseMode { get; set; } = "";
    public string ResetNotAllowedReason { get; set; } = "";
}

public class FeatureVisibilityInfo
{
    public bool RecommendedWorkflow { get; set; } = true;
    public bool UserGuide { get; set; } = true;
    public bool Dashboard { get; set; } = true;
    public bool SpecificationExplorer { get; set; } = true;
    public bool QaArtifactLibrary { get; set; } = true;
    public bool SampleProjects { get; set; } = true;
    public bool LegacyTraceabilityNavigationEnabled { get; set; } = false;
    public bool TraceabilityCoverage { get; set; } = true;
    public bool TraceabilitySuggestions { get; set; } = true;
    public bool CodeTraceability { get; set; } = true;
    public bool SpecComparison { get; set; } = true;
    public bool SpecificationDeltas { get; set; } = true;
    public bool TaskDeltas { get; set; } = true;
    public bool ImpactAnalysis { get; set; } = true;
    public bool SpecDrift { get; set; } = true;
    public bool ImplementationReview { get; set; } = true;
    public bool ImplementationTraceability { get; set; } = false;
    /// <summary>2026-12-14: Change Traceability › Story closure check (on by default).</summary>
    public bool StoryClosureCheck { get; set; } = true;
    public bool SourceAnalysis { get; set; } = true;
    public bool AzureEnvironmentAnalysis { get; set; } = true;
    public bool GeneratedDocumentationHealth { get; set; } = true;
    public bool GeneratedDocumentationExplorer { get; set; } = true;
    public bool ConstitutionExplorer { get; set; } = true;
    public bool DpiaExplorer { get; set; } = true;
    public bool ChangeReview { get; set; } = true;
    public bool DataModelExplorer    { get; set; } = true;
    public bool PlanExplorer { get; set; } = true;
    public bool ArtifactTraceability { get; set; } = true;
    public bool FrontendQualityReview { get; set; } = true;
    /// <summary>2026-12-14: Verktøy → Gateway Review (reverse proxy / API gateway); on by default like the other tools.</summary>
    public bool GatewayReview { get; set; } = true;
    /// <summary>2026-12-14: Verktøy → Infrastructure Review (Terraform vs Target Environments); on by default like the other tools.</summary>
    public bool InfrastructureReview { get; set; } = true;
    /// <summary>2026-12-14: Headless E2E (menu section next to Manuell/Teknisk testing); on by default.</summary>
    public bool HeadlessE2E { get; set; } = true;
    public bool ApiQualityReview { get; set; } = true;
    public bool IntegrationQualityReview { get; set; } = true;
    /// <summary>2026-12-14: Verktøy → Resilience; on by default.</summary>
    public bool ResilienceReview { get; set; } = true;
    /// <summary>2026-12-14: Verktøy → Messaging Review; on by default.</summary>
    public bool MessagingReview { get; set; } = true;
    public bool CriticalE2ERegression { get; set; } = true;
    public bool BlazorWasmSecurityReview { get; set; } = true;
    public bool BlazorWasmPerformanceReview { get; set; } = true;
    public bool TaskExplorer { get; set; } = true;
    public bool QualityReview { get; set; } = true;
    public bool AiChangeReview { get; set; } = false;
    public bool EnableExtractionReview { get; set; } = false;
    public bool EnableArchitectureView { get; set; } = false;
    public bool AdminSystemSettings { get; set; } = true;
    /// <summary>2026-12-11: System Settings → Logging (log levels, live log, unattended login trace); on by default, in every workspace.</summary>
    public bool Logging { get; set; } = true;
    /// <summary>2026-12-04: System Settings → Maintenance is usable now (off by default; it switches itself off after a time and after a reset).</summary>
    public bool Maintenance { get; set; }
    /// <summary>When Maintenance switches itself off (null = not on, or no time limit).</summary>
    public DateTimeOffset? MaintenanceOpenUntil { get; set; }
    /// <summary>Why Maintenance is on or off, in plain words.</summary>
    public string? MaintenanceReason { get; set; }
}

public class ResetDatabaseRequest
{
    public string Confirmation { get; set; } = "";
}

public class ResetDatabaseResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public int DeletedRows { get; set; }
    public DateTimeOffset? ResetAtUtc { get; set; }
    public List<string> PreservedDomains { get; set; } = [];
    /// <summary>"Completed", "CompletedWithWarnings", "Blocked", "Refused" or "Failed".</summary>
    public string Status { get; set; } = "";
    public Guid? ResetId { get; set; }
    public int ResetEpoch { get; set; }
    public bool DatabaseCleared { get; set; }
    public bool BackendStateCleared { get; set; }
    public List<string> ClearedDomains { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}

// ── Editable Settings ──────────────────────────────────────────────────────

public class EditableSettingsResponse
{
    public EditableFeatureVisibilitySection FeatureVisibility { get; set; } = new();
    public EditableLoggingSection Logging { get; set; } = new();
    public EditableAdminSection Admin { get; set; } = new();
    public EditableFrontendQualityEnginesSection FrontendQualityEngines { get; set; } = new();
    /// <summary>«Manuell testgjennomføring» (2026-11-25): whether testers can execute in BirkNext (Azure DevOps Test Plans is the default).</summary>
    public EditableManualExecutionSection ManualExecution { get; set; } = new();
}

public class EditableManualExecutionSection
{
    public bool BirkNextEnabled { get; set; }
}

public class EditableFeatureVisibilitySection
{
    public List<FeatureVisibilityEntry> Platform { get; set; } = [];
    public List<FeatureVisibilityEntry> Core { get; set; } = [];
    public List<FeatureVisibilityEntry> Advanced { get; set; } = [];
}

public class FeatureVisibilityEntry
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Value { get; set; }
    public bool Locked { get; set; }
}

public class EditableLoggingSection
{
    public string MinimumLevel { get; set; } = "Information";
    public string SeqUrl { get; set; } = "";
}

public class EditableAdminSection
{
    public bool ShowDiagnostics { get; set; } = true;
}

public class EditableFrontendQualityEnginesSection
{
    public bool BrowserRuntimeEnabled { get; set; }
    public bool AccessibilityEnabled { get; set; }
    public bool LighthouseEnabled { get; set; }
    public bool PassiveSecurityEnabled { get; set; }
}

// ── Save Settings ──────────────────────────────────────────────────────────

public class SaveSettingsRequest
{
    public Dictionary<string, bool>? FeatureVisibility { get; set; }
    public SaveLoggingSettings? Logging { get; set; }
    public SaveAdminSettings? Admin { get; set; }
    public SaveFrontendQualityEngineSettings? FrontendQualityEngines { get; set; }
    public SaveMicrosoftSignInSettings? MicrosoftSignIn { get; set; }
    public SaveManualExecutionSettings? ManualExecution { get; set; }
    /// <summary>2026-12-04: the word MAINTENANCE, required to switch Maintenance on.</summary>
    public string? MaintenanceConfirmation { get; set; }
}

public class SaveManualExecutionSettings
{
    public bool? BirkNextEnabled { get; set; }
}

public class SaveMicrosoftSignInSettings
{
    public bool? Enabled { get; set; }
    public string? ClientId { get; set; }
    public string? TenantId { get; set; }
    public bool? AllowDeviceCode { get; set; }
}

public class SaveLoggingSettings
{
    public string? MinimumLevel { get; set; }
    public string? SeqUrl { get; set; }
}

public class SaveAdminSettings
{
    public bool? ShowDiagnostics { get; set; }
}

public class SaveFrontendQualityEngineSettings
{
    public bool? BrowserRuntimeEnabled { get; set; }
    public bool? AccessibilityEnabled { get; set; }
    public bool? LighthouseEnabled { get; set; }
    public bool? PassiveSecurityEnabled { get; set; }
}

public class SaveSettingsResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public List<string> Errors { get; set; } = [];
}
