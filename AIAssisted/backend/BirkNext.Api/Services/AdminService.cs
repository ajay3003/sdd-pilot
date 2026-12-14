using BirkNext.Api.Data;
using BirkNext.Api.Models.Admin;
using BirkNext.Api.Services.FrontendQualityEngines;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BirkNext.Api.Services;

public class AdminService : BirkNext.Api.Services.LocalDataReset.ILocalDatabaseReset
{
    private static readonly SemaphoreSlim ResetGate = new(1, 1);
    // Every table in the EF model is application data and is reset. Target-environment integration catalogs, applied templates (the M2LB
    // domain extension is derived from integration_environment_states) and performance test definitions are project state, not installation
    // configuration. Installation settings live in appsettings files, never in these tables. See docs/local-data-reset.md.
    private static readonly HashSet<string> PreservedConfigurationTables = new(StringComparer.OrdinalIgnoreCase);
    public static IReadOnlyList<string> ResetPreservedDomains => BirkNext.Api.Services.LocalDataReset.LocalDataResetCoordinator.Preserved;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly AppDbContext _db;
    private readonly ILogger<AdminService> _logger;
    private readonly FrontendQualityEngineLegacyConfigInterpreter? _legacyInterpreter;
    /// <summary>The Microsoft sign-in values the running backend was started with (the sign-in client is built once, at startup).</summary>
    private readonly Microsoft.Extensions.Options.IOptions<BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions>? _signInRuntime;

    private static readonly HashSet<string> PlatformFeatureKeys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Dashboard", "UserGuide", "RecommendedWorkflow", "AdminSystemSettings"
        };

    /// <summary>
    /// Keys removed from the configurable catalog because no page or sidebar entry reads them (task 13): QA Artifact Library, WASM Security
    /// Review (page retired), WASM Performance Review (Frontend Quality Review runs those checks), Extraction Review and Architecture View
    /// (modes of a component no page renders). Existing configuration values are ignored and kept; they cannot be saved any more.
    /// </summary>
    internal static readonly IReadOnlySet<string> RetiredFeatureKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "QaArtifactLibrary", "BlazorWasmSecurityReview", "BlazorWasmPerformanceReview", "EnableExtractionReview", "EnableArchitectureView",
          "SpecComparison", "SpecificationDeltas", "TaskDeltas" };

    private static readonly IReadOnlyList<(string Key, string Label)> CoreFeatures =
    [
        ("SpecificationExplorer",      "Specification Explorer"),
        ("ConstitutionExplorer",       "Constitution Explorer"),
        ("DpiaExplorer",               "Privacy Impact Explorer"),
        ("ChangeReview",               "Change Review"),
        ("DataModelExplorer",          "Data Model Explorer"),
        ("PlanExplorer",               "Plan Explorer"),
        ("TaskExplorer",               "Task Explorer"),
        ("SampleProjects",             "Sample Projects"),
        ("TraceabilityCoverage",       "Traceability & Coverage"),
        ("ArtifactTraceability",       "Requirements Traceability"),
        ("QualityReview",              "Document Quality Review"),
        ("FrontendQualityReview",      "Frontend Quality Review"),
        ("ApiQualityReview",           "API Quality Review"),
        ("IntegrationQualityReview",   "Integration Quality Review"),
        // 2026-12-14: Verktøy → Infrastructure Review (Terraform vs Target Environments), on by default like the other tools.
        ("InfrastructureReview",       "Infrastructure Review"),
        // 2026-12-14: Verktøy → Gateway Review, on by default like the other tools.
        ("GatewayReview",              "Gateway Review"),
        // 2026-12-14: Verktøy → Resilience (retries, timeouts and fallbacks per service), on by default.
        ("ResilienceReview",           "Resilience"),
        // 2026-12-14: Verktøy → Messaging Review (asynchronous messaging from source + stand-in checks); on by default.
        ("MessagingReview",            "Messaging Review"),
        // 2026-12-14: Headless E2E (own menu section next to Manuell/Teknisk testing): generated API tests in M2lbE2eTests; on by default.
        ("HeadlessE2E",                "Headless E2E"),
        ("CriticalE2ERegression",      "UI Test Automation"),
        ("ImplementationReview",       "Task Alignment Review"),
        ("ImplementationTraceability", "Change Traceability"),
        ("SourceAnalysis",             "Source Analysis"),
        ("AzureEnvironmentAnalysis",   "Azure Environment Analysis"),
        ("GeneratedDocumentationHealth", "Generated Documentation Health"),
        ("GeneratedDocumentationExplorer", "Generated Documentation Explorer"),
        // 2026-12-14: Change Traceability › Story closure check — on by default (it says «Not verified» without Azure DevOps).
        ("StoryClosureCheck",          "Story Closure Check"),
        // 2026-12-11: System Settings → Logging — on by default (a person may hide it).
        ("Logging",                    "Logging")
    ];

    /// <summary>
    /// Core features that are off unless a configuration explicitly enables them. Change Traceability depends on the optional Azure
    /// DevOps integration and never counts toward workflow, coverage or readiness, so it is not shown by default.
    /// </summary>
    internal static readonly IReadOnlySet<string> CoreFeaturesDisabledByDefault =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ImplementationTraceability" };

    /// <summary>The value a feature key takes when the configuration does not set it.</summary>
    internal static bool CoreDefault(string key) => !CoreFeaturesDisabledByDefault.Contains(key);

    private static readonly IReadOnlyList<(string Key, string Label)> AdvancedFeatures =
    [
        ("LegacyTraceabilityNavigationEnabled", "Legacy Traceability Navigation"),
        ("TraceabilitySuggestions", "Traceability Suggestions"),
        ("CodeTraceability",    "Code Traceability"),
        ("ImpactAnalysis",      "Impact Analysis"),
        ("SpecDrift",           "Documentation Drift"),
        ("AiChangeReview",      "AI Change Review"),
        // 2026-12-04: System Settings → Maintenance (data reset). Off by default; switching it on needs MAINTENANCE and it switches itself off.
        (BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.FeatureKey, "Maintenance (reset local data) — needs the word MAINTENANCE, switches itself off")
    ];

    /// <summary>Advanced features that are on when the configuration does not set them. Documentation Drift is an implemented document
    /// review; every other advanced entry is optional or legacy and stays off until a configuration turns it on.</summary>
    internal static readonly IReadOnlySet<string> AdvancedFeaturesEnabledByDefault =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "SpecDrift" };

    /// <summary>
    /// The one default of every configurable feature key, used by both the sidebar flags (<see cref="BuildFeatureVisibility"/>) and the
    /// System Settings values (<see cref="BuildEditableSettings"/>), so the two can never disagree about a key the configuration omits.
    /// </summary>
    internal static bool FeatureDefault(string key) =>
        PlatformFeatureKeys.Contains(key) ? true
        : AdvancedFeatures.Any(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ? AdvancedFeaturesEnabledByDefault.Contains(key)
        : CoreDefault(key);

    /// <summary>Every key System Settings can save (platform, core, advanced).</summary>
    internal static bool IsKnownFeatureKey(string key) =>
        PlatformFeatureKeys.Contains(key) || CoreFeatures.Any(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
        || AdvancedFeatures.Any(f => f.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] ValidLogLevels =
        ["Verbose", "Debug", "Information", "Warning", "Error", "Fatal"];

    public AdminService(
        IConfiguration config,
        IWebHostEnvironment env,
        AppDbContext db,
        ILogger<AdminService> logger,
        FrontendQualityEngineLegacyConfigInterpreter? legacyInterpreter = null,
        Microsoft.Extensions.Options.IOptions<BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions>? signInRuntime = null,
        BirkNext.Api.Services.LocalDataReset.MaintenanceAccess? maintenance = null)
    {
        _maintenance = maintenance;
        _signInRuntime = signInRuntime;
        _config = config;
        _env = env;
        _db = db;
        _logger = logger;
        _legacyInterpreter = legacyInterpreter;
    }

    /// <summary>Where the backend is running from; the process base directory unless a test points it elsewhere.</summary>
    internal string RuntimeBaseDirectory { get; init; } = AppContext.BaseDirectory;

    public bool IsEnabled => _config.GetValue<bool>("AdminSettings:Enabled", true);

    private readonly BirkNext.Api.Services.LocalDataReset.MaintenanceAccess? _maintenance;

    /// <summary>Maintenance as in force now (the switch and its time window); the configured value when no window service is registered.</summary>
    private bool MaintenanceOn => _maintenance?.Current().On ?? _config.GetSection("FeatureVisibility").GetValue(BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.FeatureKey, false);

    public SystemSettingsResponse BuildSettings()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var version = assembly.GetName().Version?.ToString() ?? "1.0.0.0";
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? version;

        var configuredMode = _config["RuntimeSettings:PackageMode"] ?? "Auto";
        var isSourceBuild = RuntimeSourceDetector.IsSourceBuild(RuntimeBaseDirectory, $"{assembly.GetName().Name}.csproj");
        var packageMode = ResolvePackageMode(configuredMode, isSourceBuild);

        var frontendOrigin = _config["FRONTEND_ORIGIN"] ?? "http://localhost:5173";
        var composeProjectName = _config["RuntimeSettings:ComposeProjectName"] ?? "birknext-studio-local";
        var expectedVolume = _config["RuntimeSettings:ExpectedDatabaseVolume"] ?? "birknext-studio-local_postgres_data";
        var dbMode = _config["DatabaseSettings:Mode"] ?? "Unknown";
        var dbProvider = _config["DatabaseSettings:Provider"] ?? "PostgreSQL";
        var dbHost = _config["DatabaseSettings:Host"] ?? "localhost";
        var dbPort = _config.GetValue<int>("DatabaseSettings:Port", 5432);
        var dbName = _config["DatabaseSettings:DatabaseName"] ?? "birknext";

        var connStr = _config.GetConnectionString("Default") ?? "";
        var dbUsername = ParseConnectionStringParam(connStr, "Username")
            ?? _config["POSTGRES_USER"]
            ?? "birknext";

        var migrationStatus = ResolveMigrationStatus();

        var listeningUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS") ?? "http://localhost:5000";
        var primaryUrl = listeningUrls.Split(';')[0];
        var aspNetEnv = _env.EnvironmentName;

        var loggingProvider = _config["LoggingSettings:Provider"] ?? "Serilog";
        var loggingMinLevel = _config["LoggingSettings:MinimumLevel"] ?? "Information";
        var logPath = _config["LoggingSettings:LogPath"] ?? "./logs";
        var seqUrl = _config["LoggingSettings:SeqUrl"] ?? "";
        var structuredLogging = _config.GetValue<bool>("LoggingSettings:StructuredLogging", true);
        var sinks = ResolveSinks(logPath, seqUrl);

        var absoluteLogPath = System.IO.Path.IsPathRooted(logPath)
            ? logPath
            : System.IO.Path.GetFullPath(System.IO.Path.Combine(_env.ContentRootPath, logPath));
        var logFiles = BuildLogFileEntries(absoluteLogPath);

        var resetPolicyEnabled = _config.GetValue<bool>("AdminSettings:AllowLocalDatabaseReset", true);
        var isSafeLocalMode = IsSafeLocalResetEnvironment(dbMode);
        var resetAllowed = resetPolicyEnabled && isSafeLocalMode;
        var resetNotAllowedReason = ResolveResetNotAllowedReason(resetPolicyEnabled, isSafeLocalMode);
        var maintenanceDbMode = dbMode.Equals("Local", StringComparison.OrdinalIgnoreCase) && !IsLoopbackDatabaseHost()
            ? "Unverified"
            : dbMode;

        var featureVisibility = BuildFeatureVisibility();

        return new SystemSettingsResponse
        {
            Application = new ApplicationInfo
            {
                ApplicationName = _config["RuntimeSettings:ApplicationName"] ?? "BirkNext",
                Environment = aspNetEnv,
                Version = informationalVersion,
                // From the compiled build identity (BuildInfoService), never configuration: only actual values, otherwise left empty.
                BuildNumber = BirkNext.Api.Services.SystemInfo.BuildInfoService.Current.BuildNumber ?? BirkNext.Api.Services.SystemInfo.BuildInfoService.Current.BuildId,
                CommitSha = BirkNext.Api.Services.SystemInfo.BuildInfoService.Current.SourceCommit,
                PackageMode = packageMode
            },
            Frontend = new FrontendInfo
            {
                FrontendBaseUrl = frontendOrigin,
                ApiBaseUrl = primaryUrl,
                GraphQlEndpoint = $"{primaryUrl}/graphql",
                EnvironmentName = aspNetEnv,
                StaticHostingMode = true
            },
            Backend = new BackendInfo
            {
                BackendBaseUrl = primaryUrl,
                AspNetCoreEnvironment = aspNetEnv,
                ListeningUrls = listeningUrls,
                CorsAllowedOrigins = frontendOrigin
            },
            Database = new DatabaseInfo
            {
                Mode = dbMode,
                Host = dbHost,
                Port = dbPort,
                DatabaseName = dbName,
                Username = dbUsername,
                Provider = dbProvider,
                MigrationStatus = migrationStatus,
                ComposeProjectName = composeProjectName,
                ExpectedVolumeName = expectedVolume
            },
            Runtime = new RuntimeInfo
            {
                ComposeProjectName = composeProjectName,
                ExpectedDatabaseVolume = expectedVolume,
                PackageMode = packageMode,
                RunningFromPublishedArtifact = !isSourceBuild
            },
            Logging = new LoggingInfo
            {
                Provider = loggingProvider,
                MinimumLevel = loggingMinLevel,
                Sinks = sinks,
                LogPath = logPath,
                ResolvedLogsFolder = absoluteLogPath,
                SeqUrl = seqUrl,
                StructuredLogging = structuredLogging,
                LogFiles = logFiles
            },
            Maintenance = new MaintenanceInfo
            {
                ResetAllowed = resetAllowed,
                DatabaseMode = maintenanceDbMode,
                ResetNotAllowedReason = resetNotAllowedReason
            },
            FeatureVisibility = featureVisibility,
            AzureDevOps = BuildAzureDevOpsInfo(),
            MicrosoftSignIn = BuildMicrosoftSignInInfo()
        };
    }

    internal MicrosoftSignInInfo BuildMicrosoftSignInInfo()
    {
        var saved = new BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions();
        _config.GetSection(BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions.SectionName).Bind(saved);
        // What the running services use now (the live options follow the reloaded file; a restart is needed only if they do not).
        var running = _signInRuntime?.Value ?? saved;
        return new MicrosoftSignInInfo
        {
            Enabled = saved.Enabled,
            ClientId = saved.ClientId?.Trim() ?? "",
            TenantId = saved.TenantId?.Trim() ?? "",
            AllowDeviceCode = saved.AllowDeviceCode,
            RestartRequired = saved.Enabled != running.Enabled || saved.AllowDeviceCode != running.AllowDeviceCode
                || !string.Equals(saved.ClientId?.Trim() ?? "", running.ClientId?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(saved.Tenant, running.Tenant, StringComparison.OrdinalIgnoreCase)
        };
    }

    private AzureDevOpsInfo BuildAzureDevOpsInfo()
    {
        var enabled  = _config.GetValue<bool>("AzureDevOps:Enabled");
        var orgUrl   = _config["AzureDevOps:OrganizationUrl"] ?? "";
        var project  = _config["AzureDevOps:Project"] ?? "";
        var repoId   = _config["AzureDevOps:RepositoryId"] ?? "";
        var branch   = _config["AzureDevOps:DefaultBranch"] ?? "main";

        // Check PAT source — never expose the value
        var configPat = _config["AzureDevOps:Pat"] ?? "";
        var envPat    = Environment.GetEnvironmentVariable("ADO_PAT") ?? "";

        var patConfigured = !string.IsNullOrWhiteSpace(configPat) || !string.IsNullOrWhiteSpace(envPat);
        var patSource = !string.IsNullOrWhiteSpace(envPat)    ? "EnvironmentVariable"
                      : !string.IsNullOrWhiteSpace(configPat) ? "Configuration"
                      : "Missing";

        return new AzureDevOpsInfo
        {
            Enabled       = enabled,
            OrganizationUrl = orgUrl,
            Project       = project,
            RepositoryId  = repoId,
            DefaultBranch = branch,
            PatConfigured = patConfigured,
            PatSource     = patSource,
            ActivelyUsed  = enabled && patConfigured,
        };
    }

    public FeatureVisibilityInfo BuildFeatureVisibility()
    {
        var s = _config.GetSection("FeatureVisibility");
        return new FeatureVisibilityInfo
        {
            RecommendedWorkflow  = s.GetValue("RecommendedWorkflow",  true),
            UserGuide            = s.GetValue("UserGuide",            true),
            Dashboard            = s.GetValue("Dashboard",            true),
            SpecificationExplorer = s.GetValue("SpecificationExplorer", true),
            QaArtifactLibrary    = s.GetValue("QaArtifactLibrary",    true),
            SampleProjects       = s.GetValue("SampleProjects",       true),
            LegacyTraceabilityNavigationEnabled = s.GetValue("LegacyTraceabilityNavigationEnabled", FeatureDefault("LegacyTraceabilityNavigationEnabled")),
            TraceabilityCoverage = s.GetValue("TraceabilityCoverage", true),
            TraceabilitySuggestions = s.GetValue("TraceabilitySuggestions", FeatureDefault("TraceabilitySuggestions")),
            CodeTraceability     = s.GetValue("CodeTraceability",     FeatureDefault("CodeTraceability")),
            SpecComparison       = s.GetValue("SpecComparison",       true),
            SpecificationDeltas  = s.GetValue("SpecificationDeltas",  true),
            TaskDeltas           = s.GetValue("TaskDeltas",           true),
            ImpactAnalysis       = s.GetValue("ImpactAnalysis",       FeatureDefault("ImpactAnalysis")),
            SpecDrift            = s.GetValue("SpecDrift",            FeatureDefault("SpecDrift")),
            ImplementationReview        = s.GetValue("ImplementationReview",        true),
            // Optional Azure DevOps provenance: off unless explicitly enabled (an explicit true or false always wins).
            ImplementationTraceability  = s.GetValue("ImplementationTraceability",  CoreDefault("ImplementationTraceability")),
            // 2026-12-14: a configuration without the key shows the Story closure check (enabled).
            StoryClosureCheck           = s.GetValue("StoryClosureCheck",           CoreDefault("StoryClosureCheck")),
            // Missing key (older configuration) resolves to enabled, like every Core feature.
            SourceAnalysis              = s.GetValue("SourceAnalysis",              true),
            AzureEnvironmentAnalysis    = s.GetValue("AzureEnvironmentAnalysis",    true),
            // Project analysis of the imported project's generated documentation; a configuration without the key shows it (enabled).
            GeneratedDocumentationHealth = s.GetValue("GeneratedDocumentationHealth", true),
            // Structured browsing of generated documentation; a configuration without the key shows it (enabled).
            GeneratedDocumentationExplorer = s.GetValue("GeneratedDocumentationExplorer", true),
            ConstitutionExplorer        = s.GetValue("ConstitutionExplorer",        true),
            DpiaExplorer                = s.GetValue("DpiaExplorer",                true),
            ChangeReview                = s.GetValue("ChangeReview",                true),
            DataModelExplorer           = s.GetValue("DataModelExplorer",           true),
            PlanExplorer                = s.GetValue("PlanExplorer",                true),
            ArtifactTraceability        = s.GetValue("ArtifactTraceability",        true),
            FrontendQualityReview       = s.GetValue("FrontendQualityReview",       true),
            ApiQualityReview            = s.GetValue("ApiQualityReview",            true),
            IntegrationQualityReview    = s.GetValue("IntegrationQualityReview",    true),
            GatewayReview               = s.GetValue("GatewayReview",               true),
            InfrastructureReview        = s.GetValue("InfrastructureReview",        true),
            ResilienceReview            = s.GetValue("ResilienceReview",            true),
            MessagingReview             = s.GetValue("MessagingReview",             true),
            HeadlessE2E                 = s.GetValue("HeadlessE2E",                 true),
            BlazorWasmSecurityReview    = s.GetValue("BlazorWasmSecurityReview",    true),
            BlazorWasmPerformanceReview = s.GetValue("BlazorWasmPerformanceReview", true),
            TaskExplorer                = s.GetValue("TaskExplorer",                true),
            QualityReview               = s.GetValue("QualityReview",               true),
            AiChangeReview       = s.GetValue("AiChangeReview",       FeatureDefault("AiChangeReview")),
            EnableExtractionReview = s.GetValue("EnableExtractionReview", false),
            EnableArchitectureView = s.GetValue("EnableArchitectureView", false),
            AdminSystemSettings  = s.GetValue("AdminSystemSettings",  true),
            Logging              = s.GetValue("Logging",              true),
            Maintenance = MaintenanceOn,
            MaintenanceOpenUntil = _maintenance?.Current() is { On: true } open ? open.OpenUntil : null,
            MaintenanceReason = _maintenance?.Current().Reason,
        };
    }

    public EditableSettingsResponse BuildEditableSettings()
    {
        var fv = _config.GetSection("FeatureVisibility");

        var platform = new List<FeatureVisibilityEntry>
        {
            new() { Key = "Dashboard",             Label = "Dashboard",             Value = true, Locked = true },
            new() { Key = "UserGuide",             Label = "User Guide",            Value = true, Locked = true },
            new() { Key = "RecommendedWorkflow",   Label = "Recommended Workflow",  Value = true, Locked = true },
            new() { Key = "AdminSystemSettings",   Label = "System Settings",       Value = true, Locked = true }
        };

        var core = CoreFeatures.Select(f => new FeatureVisibilityEntry
        {
            Key = f.Key, Label = f.Label,
            Value = fv.GetValue(f.Key, CoreDefault(f.Key)), Locked = false
        }).ToList();

        var advanced = AdvancedFeatures.Select(f => new FeatureVisibilityEntry
        {
            Key = f.Key, Label = f.Label,
            // Maintenance shows what is in force (it switches itself off), not only what the configuration says.
            Value = f.Key == BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.FeatureKey ? MaintenanceOn : fv.GetValue(f.Key, FeatureDefault(f.Key)), Locked = false
        }).ToList();

        return new EditableSettingsResponse
        {
            FeatureVisibility = new EditableFeatureVisibilitySection
            {
                Platform = platform,
                Core = core,
                Advanced = advanced
            },
            Logging = new EditableLoggingSection
            {
                MinimumLevel = _config["LoggingSettings:MinimumLevel"] ?? "Information",
                SeqUrl = _config["LoggingSettings:SeqUrl"] ?? ""
            },
            Admin = new EditableAdminSection
            {
                ShowDiagnostics = _config.GetValue("AdminSettings:ShowDiagnostics", true)
            },
            FrontendQualityEngines = BuildEditableFrontendQualityEngines(),
            ManualExecution = new EditableManualExecutionSection { BirkNextEnabled = BirkNext.TestPlanning.ManualExecutionSettings.Enabled(_config[BirkNext.TestPlanning.ManualExecutionSettings.Key]) },
        };
    }

    private EditableFrontendQualityEnginesSection BuildEditableFrontendQualityEngines()
    {
        if (_legacyInterpreter == null)
        {
            return new EditableFrontendQualityEnginesSection();
        }

        return new EditableFrontendQualityEnginesSection
        {
            BrowserRuntimeEnabled = _legacyInterpreter.ResolveLayer1And2(FrontendQualityEngineId.BrowserRuntime).Enabled,
            AccessibilityEnabled = _legacyInterpreter.ResolveLayer1And2(FrontendQualityEngineId.Accessibility).Enabled,
            LighthouseEnabled = _legacyInterpreter.ResolveLayer1And2(FrontendQualityEngineId.Lighthouse).Enabled,
            PassiveSecurityEnabled = _legacyInterpreter.ResolveLayer1And2(FrontendQualityEngineId.PassiveSecurity).Enabled,
        };
    }

    public sealed record FeatureChange(string Key, bool Before, bool After);

    private async Task AppendConfigurationAuditAsync(string? actor, IReadOnlyList<FeatureChange> features, SaveSettingsRequest request)
    {
        var sections = new List<string>();
        if (request.Logging is not null) sections.Add("Logging");
        if (request.Admin?.ShowDiagnostics.HasValue == true) sections.Add("Admin");
        if (request.FrontendQualityEngines is not null) sections.Add("FrontendQualityEngines");
        if (request.ManualExecution?.BirkNextEnabled is not null) sections.Add("ManualExecution");
        if (request.MicrosoftSignIn is not null) sections.Add("MicrosoftSignIn");
        var record = new JsonObject
        {
            ["at"] = DateTimeOffset.UtcNow.ToString("O"),
            ["actor"] = actor ?? "not attributed",
            ["featureVisibility"] = new JsonArray(features.Select(c => (JsonNode)new JsonObject { ["key"] = c.Key, ["before"] = c.Before, ["after"] = c.After }).ToArray()),
            ["otherSections"] = new JsonArray(sections.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
        };
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ConfigurationAuditPath)!);
            await File.AppendAllTextAsync(ConfigurationAuditPath, record.ToJsonString() + Environment.NewLine);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "The configuration change was saved but its audit record could not be written to {Path}", ConfigurationAuditPath); }
    }

    /// <summary>The most recent configuration audit records, newest first.</summary>
    public IReadOnlyList<JsonNode> ReadConfigurationAudit(int take = 20)
    {
        if (!File.Exists(ConfigurationAuditPath)) return [];
        return File.ReadLines(ConfigurationAuditPath).Reverse().Take(take)
            .Select(line => { try { return JsonNode.Parse(line); } catch { return null; } }).OfType<JsonNode>().ToList();
    }

    public (bool Valid, string Error) ValidateSettingsUpdate(SaveSettingsRequest request)
    {
        if (request.FeatureVisibility != null)
        {
            foreach (var (key, value) in request.FeatureVisibility)
            {
                if (RetiredFeatureKeys.Contains(key))
                    return (false, $"'{key}' was retired from the configurable features because no page reads it; its value can no longer be changed.");
                if (!IsKnownFeatureKey(key))
                    return (false, $"Unknown feature key '{key}'. Only the feature keys listed in System Settings can be saved.");
                if (PlatformFeatureKeys.Contains(key) && !value)
                    return (false, $"Platform features cannot be disabled. '{key}' is a platform feature and must always remain enabled.");
                // 2026-12-04: switching Maintenance on is a deliberate step (the word MAINTENANCE), never a stray click.
                if (key == BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.FeatureKey && value && !MaintenanceOn
                    && !string.Equals(request.MaintenanceConfirmation?.Trim(), BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.ConfirmationWord, StringComparison.Ordinal))
                    return (false, $"Type {BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.ConfirmationWord} to turn Maintenance on. Maintenance can reset local data (plans, Test Data, project data).");
            }
        }

        if (request.Logging?.MinimumLevel is not null &&
            !ValidLogLevels.Contains(request.Logging.MinimumLevel, StringComparer.OrdinalIgnoreCase))
        {
            return (false, $"Invalid log level '{request.Logging.MinimumLevel}'. Valid levels: {string.Join(", ", ValidLogLevels)}.");
        }

        if (request.MicrosoftSignIn is { } signIn)
        {
            if (!BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions.IsValidClientId(signIn.ClientId))
                return (false, "The client id must be the app registration's Application (client) ID, a GUID such as 00000000-0000-0000-0000-000000000000.");
            if (!BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions.IsSupportedSignInTenant(signIn.TenantId))
                return (false, "The tenant must be \"organizations\" (any work account) or a specific Directory (tenant) ID or verified domain.");
            var clientId = signIn.ClientId ?? _config[$"{BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions.SectionName}:ClientId"];
            if (signIn.Enabled == true && string.IsNullOrWhiteSpace(clientId))
                return (false, "Microsoft sign-in needs the app registration's Application (client) ID before it can be turned on.");
        }

        return (true, "");
    }

    /// <summary>
    /// Microsoft sign-in (Git Sources, Azure Environment Analysis) settings saved from System Settings: BirkNext's own non-secret file in the
    /// installation's writable App_Data folder, loaded after appsettings.Local.json with reload on change (Program.cs). The installation's
    /// appsettings.Local.json is never written for these settings.
    /// </summary>
    public const string SignInSettingsFile = "App_Data/microsoft-sign-in.json";

    /// <summary>Append-only record of configuration changes (feature switches before → after, other sections changed, actor), one JSON object per line.</summary>
    public string ConfigurationAuditPath => System.IO.Path.Combine(AppDataLocation.Root(_env), "audit", "configuration-changes.jsonl");

    /// <param name="actor">Who changed it, as far as the backend can tell: <c>authenticated-user:&lt;hash&gt;</c> or <c>local-session:loopback</c>.
    /// Null is recorded as "not attributed" — an identity is never invented.</param>
    public async Task<(bool Success, string Message)> SaveSettingsAsync(SaveSettingsRequest request, string? actor = null)
    {
        var (valid, error) = ValidateSettingsUpdate(request);
        if (!valid) return (false, error);

        if (request.MicrosoftSignIn is { } signInOnly && request.FeatureVisibility is not { Count: > 0 } && request.Logging is null
            && request.Admin?.ShowDiagnostics.HasValue != true && request.FrontendQualityEngines is null && request.ManualExecution?.BirkNextEnabled is null)
        {
            var result = await SaveMicrosoftSignInAsync(signInOnly);
            if (result.Success) await AppendConfigurationAuditAsync(actor, [], request);
            return result;
        }

        var path = System.IO.Path.Combine(_env.ContentRootPath, "appsettings.Local.json");
        var featureChanges = new List<FeatureChange>();

        JsonObject root;
        try
        {
            root = File.Exists(path)
                ? JsonNode.Parse(await File.ReadAllTextAsync(path))?.AsObject() ?? new JsonObject()
                : new JsonObject();
        }
        catch
        {
            root = new JsonObject();
        }

        if (request.FeatureVisibility is { Count: > 0 })
        {
            var fvNode = root.TryGetPropertyValue("FeatureVisibility", out var existing)
                && existing is JsonObject obj ? obj : new JsonObject();
            foreach (var (key, value) in request.FeatureVisibility)
            {
                if (PlatformFeatureKeys.Contains(key)) continue;
                var before = key == BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.FeatureKey ? MaintenanceOn : _config.GetSection("FeatureVisibility").GetValue(key, FeatureDefault(key));
                // Maintenance opens its time window when switched on and closes it when switched off (recorded in the change log below).
                if (key == BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.FeatureKey && before != value)
                {
                    if (value) _maintenance?.Open(actor); else _maintenance?.Close("switched off in System Settings");
                }
                if (before != value) featureChanges.Add(new(key, before, value));
                fvNode[key] = JsonValue.Create(value);
            }
            if (featureChanges.Count > 0)
                _logger.LogInformation("Feature visibility changed by {Actor}: {Changes}", actor ?? "not attributed",
                    string.Join("; ", featureChanges.Select(c => $"{c.Key}: {(c.Before ? "on" : "off")} -> {(c.After ? "on" : "off")}")));
            root["FeatureVisibility"] = fvNode;
        }

        if (request.Logging != null)
        {
            var lsNode = root.TryGetPropertyValue("LoggingSettings", out var lsExisting)
                && lsExisting is JsonObject lsObj ? lsObj : new JsonObject();
            if (request.Logging.MinimumLevel is not null)
                lsNode["MinimumLevel"] = JsonValue.Create(request.Logging.MinimumLevel);
            if (request.Logging.SeqUrl is not null)
                lsNode["SeqUrl"] = JsonValue.Create(request.Logging.SeqUrl);
            root["LoggingSettings"] = lsNode;
        }

        if (request.Admin?.ShowDiagnostics.HasValue == true)
        {
            var adminNode = root.TryGetPropertyValue("AdminSettings", out var adminExisting)
                && adminExisting is JsonObject adminObj ? adminObj : new JsonObject();
            adminNode["ShowDiagnostics"] = JsonValue.Create(request.Admin.ShowDiagnostics!.Value);
            root["AdminSettings"] = adminNode;
        }

        if (request.FrontendQualityEngines != null)
        {
            var fqeNode = root.TryGetPropertyValue("FrontendQualityEnginePreferences", out var fqeExisting)
                && fqeExisting is JsonObject fqeObj ? fqeObj : new JsonObject();
            if (request.FrontendQualityEngines.BrowserRuntimeEnabled.HasValue)
                fqeNode["BrowserRuntimeEnabled"] = JsonValue.Create(request.FrontendQualityEngines.BrowserRuntimeEnabled!.Value);
            if (request.FrontendQualityEngines.AccessibilityEnabled.HasValue)
                fqeNode["AccessibilityEnabled"] = JsonValue.Create(request.FrontendQualityEngines.AccessibilityEnabled!.Value);
            if (request.FrontendQualityEngines.LighthouseEnabled.HasValue)
                fqeNode["LighthouseEnabled"] = JsonValue.Create(request.FrontendQualityEngines.LighthouseEnabled!.Value);
            if (request.FrontendQualityEngines.PassiveSecurityEnabled.HasValue)
                fqeNode["PassiveSecurityEnabled"] = JsonValue.Create(request.FrontendQualityEngines.PassiveSecurityEnabled!.Value);
            root["FrontendQualityEnginePreferences"] = fqeNode;
        }

        if (request.ManualExecution?.BirkNextEnabled is { } executionOn)
        {
            // Applies immediately (configuration reload below): «Start test» appears or disappears; recorded runs stay readable either way.
            var meNode = root.TryGetPropertyValue("ManualExecution", out var meExisting) && meExisting is JsonObject meObj ? meObj : new JsonObject();
            meNode["BirkNextEnabled"] = JsonValue.Create(executionOn);
            root["ManualExecution"] = meNode;
            _logger.LogInformation("Manual execution in BirkNext set to {State} by {Actor}", executionOn ? "on" : "off", actor ?? "not attributed");
        }

        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(path, json);

        try { ((IConfigurationRoot)_config).Reload(); }
        catch (Exception ex) { _logger.LogWarning(ex, "IConfiguration reload after settings save encountered an issue"); }

        _logger.LogInformation("Local settings saved to {Path}", path);
        await AppendConfigurationAuditAsync(actor, featureChanges, request);
        if (request.MicrosoftSignIn is { } signIn) return await SaveMicrosoftSignInAsync(signIn);
        return (true, "Settings saved. Feature visibility changes apply immediately. Logging changes require a backend restart.");
    }

    /// <summary>Public client values only (no secret exists for this sign-in), merged into <see cref="SignInSettingsFile"/>; other keys kept.</summary>
    private async Task<(bool Success, string Message)> SaveMicrosoftSignInAsync(SaveMicrosoftSignInSettings signIn)
    {
        var path = BirkNext.Api.Services.AppDataLocation.SignInSettingsPath(_env.ContentRootPath);
        var section = BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions.SectionName;
        JsonObject root;
        try { root = File.Exists(path) ? JsonNode.Parse(await File.ReadAllTextAsync(path))?.AsObject() ?? new JsonObject() : new JsonObject(); }
        catch (JsonException) { root = new JsonObject(); }
        var azNode = root.TryGetPropertyValue(section, out var azExisting) && azExisting is JsonObject azObj ? azObj : new JsonObject();
        if (signIn.Enabled.HasValue) azNode["Enabled"] = JsonValue.Create(signIn.Enabled.Value);
        if (signIn.ClientId is not null) azNode["ClientId"] = JsonValue.Create(signIn.ClientId.Trim());
        if (signIn.TenantId is not null) azNode["TenantId"] = JsonValue.Create(signIn.TenantId.Trim());
        if (signIn.AllowDeviceCode.HasValue) azNode["AllowDeviceCode"] = JsonValue.Create(signIn.AllowDeviceCode.Value);
        root[section] = azNode;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            await File.WriteAllTextAsync(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Microsoft sign-in settings could not be saved ({ExceptionType}).", ex.GetType().Name);
            return (false, "The Microsoft sign-in settings could not be saved: this installation's App_Data folder is not writable.");
        }
        try { ((IConfigurationRoot)_config).Reload(); }
        catch (Exception ex) { _logger.LogWarning(ex, "IConfiguration reload after settings save encountered an issue"); }
        _logger.LogInformation("Microsoft sign-in settings saved to {Path}", SignInSettingsFile);
        return (true, BuildMicrosoftSignInInfo().RestartRequired
            ? "Microsoft sign-in settings saved. Restart BirkNext to apply them."
            : "Microsoft sign-in settings saved and applied. No restart is needed.");
    }

    public Task<(bool Success, string Message, int DeletedRows, DateTimeOffset? ResetAtUtc)> ResetLocalDatabaseAsync() => ResetLocalDatabaseAsync([]);

    /// <summary>The local database reset, keeping the tables of <paramref name="keepEntityTypes"/> ("Reset project data, keep settings").</summary>
    public async Task<(bool Success, string Message, int DeletedRows, DateTimeOffset? ResetAtUtc)> ResetLocalDatabaseAsync(IReadOnlyCollection<Type> keepEntityTypes)
    {
        var dbMode = _config["DatabaseSettings:Mode"] ?? "Unknown";
        if (!_config.GetValue<bool>("AdminSettings:AllowLocalDatabaseReset", true))
            return (false, "Reset is disabled by local administrator policy.", 0, null);
        if (!IsSafeLocalResetEnvironment(dbMode))
            return (false, LocalDatabaseOnly, 0, null);

        if (!await ResetGate.WaitAsync(0))
            return (false, "A local database reset is already in progress.", 0, null);

        _logger.LogWarning("Local database reset initiated by admin action");

        try
        {
            await using var transaction = await _db.Database.BeginTransactionAsync();
            var kept = keepEntityTypes.Select(type => _db.Model.FindEntityType(type)?.GetTableName()).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var tables = _db.Model.GetRelationalModel().Tables
                .Where(t => !PreservedConfigurationTables.Contains(t.Name) && !kept.Contains(t.Name))
                .ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
            // A kept settings table must not depend on a table that is emptied (the DELETE would fail half way): refuse before deleting anything.
            if (_db.Model.GetRelationalModel().Tables.Where(t => kept.Contains(t.Name))
                    .SelectMany(t => t.ForeignKeyConstraints.Select(fk => (t.Name, Principal: fk.PrincipalTable.Name)))
                    .FirstOrDefault(x => tables.ContainsKey(x.Principal)) is { Name: not null } dependency)
                return (false, $"Reset refused: the kept settings table {dependency.Name} depends on {dependency.Principal}, which would be emptied. Nothing was deleted.", 0, null);

            // Refuse to remove records while a tracked CDC or performance operation is active.
            var activeCdc = await _db.ActiveCdcRuns.AnyAsync(r => r.Status.ToLower() == "running")
                || await _db.ActiveEventRuns.AnyAsync(r => r.Status.ToLower() == "running");
            var activePerformance = await _db.PerformanceTestRuns.AnyAsync(r =>
                r.State.ToLower() == "queued" || r.State.ToLower() == "preparing"
                || r.State.ToLower() == "running" || r.State.ToLower() == "cancelling");
            if (activeCdc || activePerformance)
                return (false, "Reset is blocked while a CDC or performance test is running.", 0, null);

            // The reset deletes from every table of this build's model. A database whose schema is behind the build (a pending migration, or a
            // build whose model has a table its migrations never created) would fail half way through; refuse before anything is deleted.
            if (await SchemaMismatchAsync() is { } mismatch)
            {
                _logger.LogWarning("Local database reset refused: {Mismatch}", mismatch);
                return (false, $"Reset blocked: the database schema does not match this BirkNext build ({mismatch}). Nothing was deleted. "
                    + "Restart BirkNext so it applies its database migrations (or rebuild it if the build is newer than its migrations), then reset again.", 0, null);
            }

            var orderedTables = OrderTablesForDelete(tables);
            var sql = _db.GetService<ISqlGenerationHelper>();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var connection = _db.Database.GetDbConnection();
            foreach (var table in orderedTables)
            {
                var tableName = sql.DelimitIdentifier(table.Name, table.Schema);
                await using var command = connection.CreateCommand();
                command.Transaction = transaction.GetDbTransaction();
                command.CommandText = $"DELETE FROM {tableName}";
                counts[table.Name] = await command.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
            _logger.LogWarning("Local database reset completed. Cleared {TableCount} data tables; preserved installation configuration tables.", counts.Count);
            var deleted = counts.Values.Sum();
            return (true, $"Local database reset completed. {deleted} data records were removed. Installation and provider configuration, database schema, and migration history were preserved.", deleted, DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            // The transaction was not committed, so it is rolled back: nothing was deleted. The reference ties the message to the server log.
            var reference = Guid.NewGuid().ToString("N")[..8];
            _logger.LogError(ex, "Local database reset failed (reference {Reference}); the transaction was rolled back", reference);
            var what = ex is System.Data.Common.DbException or DbUpdateException ? "the database operation could not be completed" : "an unexpected error occurred";
            return (false, $"Reset failed: {what}. Nothing was deleted (the change was rolled back). Reference: {reference} (server log).", 0, null);
        }
        finally
        {
            ResetGate.Release();
        }
    }

    /// <summary>
    /// Why this build's model and the database disagree, or null when they match: pending migrations, or model tables that do not exist in
    /// the database (PostgreSQL). Non-relational providers (tests) have no schema to compare.
    /// </summary>
    private async Task<string?> SchemaMismatchAsync()
    {
        if (!_db.Database.IsRelational()) return null;
        var pending = (await _db.Database.GetPendingMigrationsAsync()).ToList();
        if (pending.Count > 0) return $"{pending.Count} pending migration(s), e.g. {pending[0]}";
        if (_db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) != true) return null;
        var existing = new HashSet<string>(StringComparer.Ordinal);
        var connection = _db.Database.GetDbConnection();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = "SELECT table_schema || '.' || table_name FROM information_schema.tables WHERE table_schema = ANY(current_schemas(false))";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) existing.Add(reader.GetString(0));
        }
        var defaultSchema = _db.Model.GetDefaultSchema() ?? "public";
        var missing = _db.Model.GetRelationalModel().Tables.Where(t => !PreservedConfigurationTables.Contains(t.Name))
            .Where(t => !existing.Contains($"{t.Schema ?? defaultSchema}.{t.Name}")).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        return missing.Count == 0 ? null : $"{missing.Count} table(s) missing in the database: {string.Join(", ", missing.Take(5))}{(missing.Count > 5 ? ", …" : "")}";
    }

    /// <summary>
    /// The reset guard every scope uses: the local administrator policy and a Local database on this computer (loopback host); null when a reset
    /// may run. Deliberately not tied to the backend environment: the Windows Tester Package runs its backend as Production on its own local
    /// database, and testers must be able to reset that data. A shared or remote database is never reset.
    /// </summary>
    public string? ResetRefusal()
    {
        if (!_config.GetValue<bool>("AdminSettings:AllowLocalDatabaseReset", true)) return "Reset is disabled by local administrator policy.";
        return IsSafeLocalResetEnvironment(_config["DatabaseSettings:Mode"] ?? "Unknown") ? null : LocalDatabaseOnly;
    }

    private const string LocalDatabaseOnly = "Reset is available only for a Local database on this computer (a loopback database host).";

    /// <summary>A Local database mode on a loopback host, in any backend environment (see <see cref="ResetRefusal"/>).</summary>
    private bool IsSafeLocalResetEnvironment(string databaseMode) =>
        databaseMode.Equals("Local", StringComparison.OrdinalIgnoreCase) && IsLoopbackDatabaseHost();

    private bool IsLoopbackDatabaseHost()
    {
        var connection = _config.GetConnectionString("Default") ?? "";
        var host = ParseConnectionStringParam(connection, "Host") ?? _config["DatabaseSettings:Host"];
        return host is not null && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || host.Equals("::1", StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<ITable> OrderTablesForDelete(IReadOnlyDictionary<string, ITable> tables)
    {
        var result = new List<ITable>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(ITable table)
        {
            if (!visited.Add(table.Name)) return;
            foreach (var fk in table.ForeignKeyConstraints)
                if (tables.TryGetValue(fk.PrincipalTable.Name, out var parent)) Visit(parent);
            result.Add(table);
        }
        foreach (var table in tables.Values) Visit(table);
        result.Reverse();
        return result;
    }

    /// <summary>
    /// The configured package mode names the package; Auto derives it from how the backend is running. Whether it is
    /// running from a published artifact is always read from the runtime layout, never from the configured name.
    /// </summary>
    private static string ResolvePackageMode(string configured, bool isSourceBuild) =>
        configured.Equals("Auto", StringComparison.OrdinalIgnoreCase)
            ? isSourceBuild ? "Source" : "Tester Package"
            : configured;

    private string ResolveMigrationStatus()
    {
        try
        {
            var pending = _db.Database.GetPendingMigrations().ToList();
            return pending.Count == 0 ? "Up to date" : $"{pending.Count} pending";
        }
        catch
        {
            return "Unknown";
        }
    }

    private static List<string> ResolveSinks(string logPath, string seqUrl)
    {
        var sinks = new List<string> { "Console" };
        if (!string.IsNullOrWhiteSpace(logPath))
            sinks.Add("File");
        if (!string.IsNullOrWhiteSpace(seqUrl))
            sinks.Add("Seq");
        return sinks;
    }

    private static List<LogFileEntry> BuildLogFileEntries(string absoluteLogPath)
    {
        LogFileEntry Entry(string label, string fileName)
        {
            var fullPath = System.IO.Path.Combine(absoluteLogPath, fileName);
            return new LogFileEntry { Label = label, Path = fullPath, Exists = File.Exists(fullPath) };
        }

        var files = new List<LogFileEntry>
        {
            Entry("Launcher Log",    "launcher.log"),
            Entry("Backend Stdout",  "backend.out.log"),
            Entry("Backend Stderr",  "backend.err.log"),
            Entry("Frontend Stdout", "frontend.out.log"),
            Entry("Frontend Stderr", "frontend.err.log"),
        };

        var latestSerilog = Directory.Exists(absoluteLogPath)
            ? Directory.GetFiles(absoluteLogPath, "backend-serilog-*.log")
                .OrderByDescending(f => f)
                .FirstOrDefault()
            : null;

        files.Add(new LogFileEntry
        {
            Label = "Backend Serilog",
            Path = latestSerilog ?? System.IO.Path.Combine(absoluteLogPath, "backend-serilog-<date>.log"),
            Exists = latestSerilog is not null
        });

        return files;
    }

    private string ResolveResetNotAllowedReason(bool resetPolicyEnabled, bool isSafeLocalMode)
    {
        if (!resetPolicyEnabled)
            return "Reset is disabled in AdminSettings.";
        if (!isSafeLocalMode)
            return LocalDatabaseOnly;
        return "";
    }

    private static string? ParseConnectionStringParam(string connStr, string paramName)
    {
        if (string.IsNullOrWhiteSpace(connStr)) return null;
        foreach (var part in connStr.Split(';'))
        {
            var idx = part.IndexOf('=');
            if (idx < 1) continue;
            var key = part[..idx].Trim();
            var val = part[(idx + 1)..].Trim();
            if (key.Equals(paramName, StringComparison.OrdinalIgnoreCase))
                return val;
        }
        return null;
    }
}
