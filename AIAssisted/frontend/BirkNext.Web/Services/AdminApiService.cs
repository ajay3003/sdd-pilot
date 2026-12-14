using System.Net.Http.Json;
using System.Text.Json.Serialization;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SystemSettingsStatus
{
    Pass,
    Warning,
    Fail,
    Unavailable,
    /// <summary>
    /// A neutral lifecycle fact — not loaded, not evaluated, not run, not configured. Shown, counted apart, and never a
    /// reason for an overall Warning. Frontend-only: the backend never sends it.
    /// </summary>
    Info
}

public class AdminApiService
{
    private readonly HttpClient _client;

    public AdminApiService(HttpClient client)
    {
        _client = client;
    }

    public virtual async Task<SystemSettingsDto?> GetSystemSettingsAsync()
    {
        try
        {
            return await _client.GetFromJsonAsync<SystemSettingsDto>("api/admin/system-settings");
        }
        catch
        {
            return null;
        }
    }

    public async Task<BirkNext.ProjectImport.ProjectCompatibilityRun?> RunProjectCompatibilityDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _client.PostAsync("api/system-diagnostics/project-compatibility/run", content: null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BirkNext.ProjectImport.ProjectCompatibilityRun>(cancellationToken);
    }

    public async Task<BirkNext.MarkdownDiagnostics.ContentIntegrityRun?> RunContentIntegrityDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _client.PostAsync("api/system-diagnostics/markdown/content-integrity/run", null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BirkNext.MarkdownDiagnostics.ContentIntegrityRun>(cancellationToken);
    }

    /// <summary>2026-12-14: the same run, plus the current project's Explorer documents (sent to the local API, read in memory, never stored).</summary>
    public async Task<BirkNext.MarkdownDiagnostics.ContentIntegrityRun?> RunContentIntegrityWithCurrentProjectAsync(
        IReadOnlyList<BirkNext.MarkdownDiagnostics.ExplorerCoverageSourceDocument> documents, CancellationToken cancellationToken = default)
    {
        using var response = await _client.PostAsJsonAsync("api/system-diagnostics/markdown/content-integrity/run-current-project",
            new BirkNext.MarkdownDiagnostics.ContentIntegrityRequest(documents), cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BirkNext.MarkdownDiagnostics.ContentIntegrityRun>(cancellationToken);
    }

    public async Task<BirkNext.MarkdownDiagnostics.ExplorerCoverageRun?> RunExplorerCoverageDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _client.PostAsync("api/system-diagnostics/markdown/explorer-coverage/run", null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BirkNext.MarkdownDiagnostics.ExplorerCoverageRun>(cancellationToken);
    }

    /// <summary>2026-12-14: the same run, plus the current project's Explorer documents (sent to the local API, analysed in memory, never stored).</summary>
    public async Task<BirkNext.MarkdownDiagnostics.ExplorerCoverageRun?> RunExplorerCoverageWithCurrentProjectAsync(
        IReadOnlyList<BirkNext.MarkdownDiagnostics.ExplorerCoverageSourceDocument> documents, CancellationToken cancellationToken = default)
    {
        using var response = await _client.PostAsJsonAsync("api/system-diagnostics/markdown/explorer-coverage/run-current-project",
            new BirkNext.MarkdownDiagnostics.ExplorerCoverageRequest(documents), cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BirkNext.MarkdownDiagnostics.ExplorerCoverageRun>(cancellationToken);
    }

    public async Task<FeatureVisibilityDto?> GetFeatureVisibilityAsync()
    {
        try
        {
            return await _client.GetFromJsonAsync<FeatureVisibilityDto>("api/admin/feature-visibility");
        }
        catch
        {
            return null;
        }
    }

    public async Task<EditableSettingsDto?> GetEditableSettingsAsync()
    {
        try
        {
            return await _client.GetFromJsonAsync<EditableSettingsDto>("api/admin/editable-settings");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Whether this session may change configuration (SystemConfiguration.Write), and why. Null when the backend does not say
    /// (older backend or unreachable): the page then leaves editing to the backend, which enforces the permission on save either way.</summary>
    public virtual async Task<ConfigurationAccessDto?> GetConfigurationAccessAsync()
    {
        try { return await _client.GetFromJsonAsync<ConfigurationAccessDto>("api/admin/configuration-access"); }
        catch { return null; }
    }

    public virtual async Task<(bool Success, string Message)> SaveSettingsAsync(SaveSettingsRequest request)
    {
        try
        {
            var response = await _client.PostAsJsonAsync("api/admin/system-settings", request);
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                return (false, "Changing configuration is not permitted for this session (SystemConfiguration.Write). Nothing was saved.");
            var result = await response.Content.ReadFromJsonAsync<SaveSettingsResponse>();
            return (result?.Success == true, result?.Message ?? (response.IsSuccessStatusCode ? "Saved." : "Save failed."));
        }
        catch (Exception ex)
        {
            return (false, $"Request failed: {ex.Message}");
        }
    }

    /// <summary>What a reset scope removes and preserves (with cheap counts), shown before anything is deleted. Null when unreachable.</summary>
    public virtual async Task<BirkNext.Maintenance.DataResetPlan?> GetDataResetPlanAsync(BirkNext.Maintenance.DataResetMode mode)
    {
        try { return await _client.GetFromJsonAsync<BirkNext.Maintenance.DataResetPlan>($"api/admin/data-reset/plan?mode={mode}"); }
        catch { return null; }
    }

    /// <summary>Runs one confirmed reset scope. Refused (400), blocked (409) and failed (500) resets come back with their status, never as success.</summary>
    public virtual Task<BirkNext.Maintenance.DataResetResult> ResetDataAsync(BirkNext.Maintenance.DataResetMode mode, string confirmation) =>
        ResetDataAsync(new BirkNext.Maintenance.DataResetRequest(mode, confirmation));

    /// <summary>The same, with the full request (Reset everything that also removes manual test plans carries the reviewed plan count).</summary>
    public virtual async Task<BirkNext.Maintenance.DataResetResult> ResetDataAsync(BirkNext.Maintenance.DataResetRequest request)
    {
        var mode = request.Mode;
        HttpResponseMessage response;
        try { response = await _client.PostAsJsonAsync("api/admin/data-reset", request); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new() { Mode = mode, Status = "Failed", Message = "Reset failed: the BirkNext backend could not be reached. Nothing is reported as reset; check that the backend is running and try again." };
        }
        using (response)
        {
            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                return new() { Mode = mode, Status = "Refused", Message = "Reset blocked: insufficient permissions. Nothing was changed. Sign in with an account that may administer this installation." };
            try
            {
                if (await response.Content.ReadFromJsonAsync<BirkNext.Maintenance.DataResetResult>() is { } result) return result;
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException) { } // not a reset result (e.g. a proxy error page)
            return new() { Mode = mode, Status = "Failed", Message = $"Reset failed (HTTP {(int)response.StatusCode}): the backend did not return a reset result. Nothing is reported as reset." };
        }
    }

    /// <summary>Local data reset with the structured backend result (epoch, warnings, cleared/preserved domains). Null when unreachable.</summary>
    public async Task<ResetResponseDto?> ResetLocalDataAsync()
    {
        try
        {
            var response = await _client.PostAsJsonAsync("api/admin/reset-local-database", new { confirmation = "RESET" });
            return await response.Content.ReadFromJsonAsync<ResetResponseDto>() ?? new ResetResponseDto { Message = "Reset failed." };
        }
        catch (Exception ex)
        {
            return new ResetResponseDto { Success = false, Message = $"Request failed: {ex.Message}" };
        }
    }

    public async Task<(bool Success, string Message)> ResetLocalDatabaseAsync()
    {
        try
        {
            var response = await _client.PostAsJsonAsync(
                "api/admin/reset-local-database",
                new { confirmation = "RESET" });

            var result = await response.Content.ReadFromJsonAsync<ResetResponseDto>();
            return (result?.Success == true, result?.Message ?? (response.IsSuccessStatusCode ? "Done." : "Reset failed."));
        }
        catch (Exception ex)
        {
            return (false, $"Request failed: {ex.Message}");
        }
    }

    public async Task<EnvironmentDiagnosticsReportDto?> GetEnvironmentDiagnosticsAsync()
    {
        try
        {
            var response = await _client.PostAsJsonAsync("api/admin/environment-diagnostics", new { });
            return await response.Content.ReadFromJsonAsync<EnvironmentDiagnosticsReportDto>();
        }
        catch (Exception ex)
        {
            // Log the exception so it's captured in application logs
            Console.Error.WriteLine($"[ERROR] Environment diagnostics failed: {ex.GetType().Name}: {ex.Message}");
            if (ex.InnerException != null)
                Console.Error.WriteLine($"[ERROR] Inner exception: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");
            Console.Error.WriteLine($"[ERROR] Stack trace: {ex.StackTrace}");
            return null;
        }
    }

    public async Task<(EnvironmentDiagnosticsReportDto? Report, string? ErrorMessage, string? ErrorStack)> GetEnvironmentDiagnosticsWithErrorDetailsAsync()
    {
        try
        {
            var response = await _client.PostAsJsonAsync("api/admin/environment-diagnostics", new { });
            var report = await response.Content.ReadFromJsonAsync<EnvironmentDiagnosticsReportDto>();
            return (report, null, null);
        }
        catch (Exception ex)
        {
            var message = $"{ex.GetType().Name}: {ex.Message}";
            if (ex.InnerException != null)
                message += $"\n\nInner Exception: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}";

            var stackTrace = ex.StackTrace ?? "No stack trace available";

            return (null, message, stackTrace);
        }
    }

    public async Task<ConfigurationHealthReport?> GetConfigurationHealthAsync()
    {
        try
        {
            return await _client.GetFromJsonAsync<ConfigurationHealthReport>("api/admin/configuration-health");
        }
        catch
        {
            return null;
        }
    }

    public async Task<FrontendQualityEngineStatusReportDto?> GetFrontendQualityEngineStatusAsync(ReviewAuthenticationModeDto authMode)
    {
        try
        {
            var response = await _client.PostAsJsonAsync("api/frontend-quality-engines/status", new { authMode });
            return await response.Content.ReadFromJsonAsync<FrontendQualityEngineStatusReportDto>();
        }
        catch
        {
            return null;
        }
    }
}

public class SystemSettingsDto
{
    [JsonPropertyName("application")]      public ApplicationDto      Application      { get; set; } = new();
    [JsonPropertyName("frontend")]         public FrontendDto         Frontend         { get; set; } = new();
    [JsonPropertyName("backend")]          public BackendDto          Backend          { get; set; } = new();
    [JsonPropertyName("database")]         public DatabaseDto         Database         { get; set; } = new();
    [JsonPropertyName("runtime")]          public RuntimeDto          Runtime          { get; set; } = new();
    [JsonPropertyName("logging")]          public LoggingDto          Logging          { get; set; } = new();
    [JsonPropertyName("maintenance")]      public MaintenanceDto      Maintenance      { get; set; } = new();
    [JsonPropertyName("featureVisibility")] public FeatureVisibilityDto FeatureVisibility { get; set; } = new();
    [JsonPropertyName("azureDevOps")]      public AzureDevOpsInfoDto  AzureDevOps      { get; set; } = new();
    [JsonPropertyName("microsoftSignIn")]  public MicrosoftSignInInfoDto MicrosoftSignIn { get; set; } = new();
}

/// <summary>Saved Microsoft sign-in settings (Git Sources, Azure Environment Analysis) and whether the running backend still uses older ones.</summary>
public class MicrosoftSignInInfoDto
{
    [JsonPropertyName("enabled")]         public bool   Enabled         { get; set; }
    [JsonPropertyName("clientId")]        public string ClientId        { get; set; } = "";
    [JsonPropertyName("tenantId")]        public string TenantId        { get; set; } = "";
    [JsonPropertyName("allowDeviceCode")] public bool   AllowDeviceCode { get; set; } = true;
    [JsonPropertyName("restartRequired")] public bool   RestartRequired { get; set; }
}

public class AzureDevOpsInfoDto
{
    [JsonPropertyName("enabled")]         public bool   Enabled         { get; set; }
    [JsonPropertyName("organizationUrl")] public string OrganizationUrl { get; set; } = "";
    [JsonPropertyName("project")]         public string Project         { get; set; } = "";
    [JsonPropertyName("repositoryId")]    public string RepositoryId    { get; set; } = "";
    [JsonPropertyName("defaultBranch")]   public string DefaultBranch   { get; set; } = "main";
    [JsonPropertyName("patConfigured")]   public bool   PatConfigured   { get; set; }
    [JsonPropertyName("patSource")]       public string PatSource       { get; set; } = "Missing";
    [JsonPropertyName("activelyUsed")]    public bool   ActivelyUsed    { get; set; }
}

public class AzureDevOpsConnectionTestResultDto
{
    [JsonPropertyName("overallSuccess")] public bool                          OverallSuccess { get; set; }
    [JsonPropertyName("errorMessage")]   public string?                       ErrorMessage   { get; set; }
    [JsonPropertyName("checks")]         public List<AzureDevOpsCheckDto>     Checks         { get; set; } = [];
}

public class AzureDevOpsCheckDto
{
    [JsonPropertyName("name")]    public string  Name    { get; set; } = "";
    [JsonPropertyName("success")] public bool    Success { get; set; }
    [JsonPropertyName("detail")]  public string? Detail  { get; set; }
}

public class ApplicationDto
{
    [JsonPropertyName("applicationName")] public string ApplicationName { get; set; } = "";
    [JsonPropertyName("environment")] public string Environment { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("buildNumber")] public string? BuildNumber { get; set; }
    [JsonPropertyName("commitSha")] public string? CommitSha { get; set; }
    [JsonPropertyName("packageMode")] public string PackageMode { get; set; } = "";
}

public class FrontendDto
{
    [JsonPropertyName("frontendBaseUrl")] public string FrontendBaseUrl { get; set; } = "";
    [JsonPropertyName("apiBaseUrl")] public string ApiBaseUrl { get; set; } = "";
    [JsonPropertyName("graphQlEndpoint")] public string GraphQlEndpoint { get; set; } = "";
    [JsonPropertyName("environmentName")] public string EnvironmentName { get; set; } = "";
    [JsonPropertyName("staticHostingMode")] public bool StaticHostingMode { get; set; }
}

public class BackendDto
{
    [JsonPropertyName("backendBaseUrl")] public string BackendBaseUrl { get; set; } = "";
    [JsonPropertyName("aspNetCoreEnvironment")] public string AspNetCoreEnvironment { get; set; } = "";
    [JsonPropertyName("listeningUrls")] public string ListeningUrls { get; set; } = "";
    [JsonPropertyName("corsAllowedOrigins")] public string CorsAllowedOrigins { get; set; } = "";
}

public class DatabaseDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "";
    [JsonPropertyName("host")] public string Host { get; set; } = "";
    [JsonPropertyName("port")] public int Port { get; set; }
    [JsonPropertyName("databaseName")] public string DatabaseName { get; set; } = "";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";
    [JsonPropertyName("migrationStatus")] public string MigrationStatus { get; set; } = "";
    [JsonPropertyName("composeProjectName")] public string ComposeProjectName { get; set; } = "";
    [JsonPropertyName("expectedVolumeName")] public string ExpectedVolumeName { get; set; } = "";
}

public class RuntimeDto
{
    [JsonPropertyName("composeProjectName")] public string ComposeProjectName { get; set; } = "";
    [JsonPropertyName("expectedDatabaseVolume")] public string ExpectedDatabaseVolume { get; set; } = "";
    [JsonPropertyName("packageMode")] public string PackageMode { get; set; } = "";
    [JsonPropertyName("localPackageRoot")] public string? LocalPackageRoot { get; set; }
    [JsonPropertyName("runningFromPublishedArtifact")] public bool RunningFromPublishedArtifact { get; set; }
}

public class LogFileEntryDto
{
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("exists")] public bool Exists { get; set; }
}

public class LoggingDto
{
    [JsonPropertyName("provider")] public string Provider { get; set; } = "";
    [JsonPropertyName("minimumLevel")] public string MinimumLevel { get; set; } = "";
    [JsonPropertyName("sinks")] public List<string> Sinks { get; set; } = [];
    [JsonPropertyName("logPath")] public string LogPath { get; set; } = "";
    [JsonPropertyName("resolvedLogsFolder")] public string ResolvedLogsFolder { get; set; } = "";
    [JsonPropertyName("seqUrl")] public string SeqUrl { get; set; } = "";
    [JsonPropertyName("structuredLogging")] public bool StructuredLogging { get; set; }
    [JsonPropertyName("logFiles")] public List<LogFileEntryDto> LogFiles { get; set; } = [];
}

public class MaintenanceDto
{
    [JsonPropertyName("resetAllowed")] public bool ResetAllowed { get; set; }
    [JsonPropertyName("databaseMode")] public string DatabaseMode { get; set; } = "";
    [JsonPropertyName("resetNotAllowedReason")] public string ResetNotAllowedReason { get; set; } = "";
}

public class ResetResponseDto
{
    [JsonPropertyName("success")] public bool Success { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("resetEpoch")] public int ResetEpoch { get; set; }
    [JsonPropertyName("databaseCleared")] public bool DatabaseCleared { get; set; }
    [JsonPropertyName("backendStateCleared")] public bool BackendStateCleared { get; set; }
    [JsonPropertyName("clearedDomains")] public List<string> ClearedDomains { get; set; } = [];
    [JsonPropertyName("preservedDomains")] public List<string> PreservedDomains { get; set; } = [];
    [JsonPropertyName("warnings")] public List<string> Warnings { get; set; } = [];
}

public class EditableSettingsDto
{
    [JsonPropertyName("featureVisibility")] public EditableFeatureVisibilityDto FeatureVisibility { get; set; } = new();
    [JsonPropertyName("logging")]           public EditableLoggingDto           Logging           { get; set; } = new();
    [JsonPropertyName("admin")]             public EditableAdminDto             Admin             { get; set; } = new();
    [JsonPropertyName("frontendQualityEngines")] public EditableFrontendQualityEnginesDto? FrontendQualityEngines { get; set; }
    [JsonPropertyName("manualExecution")] public EditableManualExecutionDto? ManualExecution { get; set; }
}

public class EditableManualExecutionDto
{
    [JsonPropertyName("birkNextEnabled")] public bool BirkNextEnabled { get; set; }
}

public class EditableFeatureVisibilityDto
{
    [JsonPropertyName("platform")] public List<FeatureEntryDto> Platform { get; set; } = [];
    [JsonPropertyName("core")]     public List<FeatureEntryDto> Core     { get; set; } = [];
    [JsonPropertyName("advanced")] public List<FeatureEntryDto> Advanced { get; set; } = [];
}

public class FeatureEntryDto
{
    [JsonPropertyName("key")]    public string Key    { get; set; } = "";
    [JsonPropertyName("label")]  public string Label  { get; set; } = "";
    [JsonPropertyName("value")]  public bool   Value  { get; set; }
    [JsonPropertyName("locked")] public bool   Locked { get; set; }
}

public class EditableLoggingDto
{
    [JsonPropertyName("minimumLevel")] public string MinimumLevel { get; set; } = "Information";
    [JsonPropertyName("seqUrl")]       public string SeqUrl       { get; set; } = "";
}

public class EditableAdminDto
{
    [JsonPropertyName("showDiagnostics")] public bool ShowDiagnostics { get; set; } = true;
}

public class EditableFrontendQualityEnginesDto
{
    [JsonPropertyName("browserRuntimeEnabled")] public bool BrowserRuntimeEnabled { get; set; }
    [JsonPropertyName("accessibilityEnabled")] public bool AccessibilityEnabled { get; set; }
    [JsonPropertyName("lighthouseEnabled")] public bool LighthouseEnabled { get; set; }
    [JsonPropertyName("passiveSecurityEnabled")] public bool PassiveSecurityEnabled { get; set; }
}

public class SaveSettingsRequest
{
    [JsonPropertyName("featureVisibility")] public Dictionary<string, bool>? FeatureVisibility { get; set; }
    [JsonPropertyName("logging")]           public SaveLoggingRequest?        Logging           { get; set; }
    [JsonPropertyName("admin")]             public SaveAdminRequest?          Admin             { get; set; }
    [JsonPropertyName("frontendQualityEngines")] public SaveFrontendQualityEngineRequest? FrontendQualityEngines { get; set; }
    [JsonPropertyName("microsoftSignIn")] public SaveMicrosoftSignInRequest? MicrosoftSignIn { get; set; }
    [JsonPropertyName("manualExecution")] public SaveManualExecutionRequest? ManualExecution { get; set; }
    /// <summary>2026-12-04: the word MAINTENANCE, required to switch Maintenance on.</summary>
    [JsonPropertyName("maintenanceConfirmation")] public string? MaintenanceConfirmation { get; set; }
}

public class SaveManualExecutionRequest
{
    [JsonPropertyName("birkNextEnabled")] public bool? BirkNextEnabled { get; set; }
}

public class SaveMicrosoftSignInRequest
{
    [JsonPropertyName("enabled")]         public bool?   Enabled         { get; set; }
    [JsonPropertyName("clientId")]        public string? ClientId        { get; set; }
    [JsonPropertyName("tenantId")]        public string? TenantId        { get; set; }
    [JsonPropertyName("allowDeviceCode")] public bool?   AllowDeviceCode { get; set; }
}

public class SaveLoggingRequest
{
    [JsonPropertyName("minimumLevel")] public string? MinimumLevel { get; set; }
    [JsonPropertyName("seqUrl")]       public string? SeqUrl       { get; set; }
}

public class SaveAdminRequest
{
    [JsonPropertyName("showDiagnostics")] public bool? ShowDiagnostics { get; set; }
}

public class SaveFrontendQualityEngineRequest
{
    [JsonPropertyName("browserRuntimeEnabled")] public bool? BrowserRuntimeEnabled { get; set; }
    [JsonPropertyName("accessibilityEnabled")] public bool? AccessibilityEnabled { get; set; }
    [JsonPropertyName("lighthouseEnabled")] public bool? LighthouseEnabled { get; set; }
    [JsonPropertyName("passiveSecurityEnabled")] public bool? PassiveSecurityEnabled { get; set; }
}

public class SaveSettingsResponse
{
    [JsonPropertyName("success")] public bool   Success { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class ConfigurationAccessDto
{
    [JsonPropertyName("allowed")] public bool Allowed { get; set; }
    [JsonPropertyName("reason")]  public string Reason { get; set; } = "";
}

public class FeatureVisibilityDto
{
    // Used only when the backend does not answer: the same defaults as the backend's AdminService.FeatureDefault (optional and legacy entries off).
    [JsonPropertyName("recommendedWorkflow")]  public bool RecommendedWorkflow  { get; set; } = true;
    [JsonPropertyName("userGuide")]            public bool UserGuide            { get; set; } = true;
    [JsonPropertyName("dashboard")]            public bool Dashboard            { get; set; } = true;
    [JsonPropertyName("specificationExplorer")] public bool SpecificationExplorer { get; set; } = true;
    [JsonPropertyName("qaArtifactLibrary")]    public bool QaArtifactLibrary    { get; set; } = true;
    [JsonPropertyName("sampleProjects")]       public bool SampleProjects       { get; set; } = true;
    [JsonPropertyName("legacyTraceabilityNavigationEnabled")] public bool LegacyTraceabilityNavigationEnabled { get; set; } = false;
    [JsonPropertyName("traceabilityCoverage")]    public bool TraceabilityCoverage    { get; set; } = true;
    [JsonPropertyName("traceabilitySuggestions")] public bool TraceabilitySuggestions { get; set; } = false;
    [JsonPropertyName("codeTraceability")]        public bool CodeTraceability        { get; set; } = false;
    [JsonPropertyName("specComparison")]       public bool SpecComparison       { get; set; } = false;
    [JsonPropertyName("specificationDeltas")]  public bool SpecificationDeltas  { get; set; } = false;
    [JsonPropertyName("taskDeltas")]           public bool TaskDeltas           { get; set; } = false;
    [JsonPropertyName("impactAnalysis")]       public bool ImpactAnalysis       { get; set; } = false;
    [JsonPropertyName("specDrift")]            public bool SpecDrift            { get; set; } = true;
    [JsonPropertyName("implementationReview")]       public bool ImplementationReview       { get; set; } = true;
    // Optional Azure DevOps provenance: off unless explicitly enabled.
    [JsonPropertyName("implementationTraceability")] public bool ImplementationTraceability { get; set; } = false;
    // 2026-12-14: Change Traceability › Story closure check — on by default.
    [JsonPropertyName("storyClosureCheck")] public bool StoryClosureCheck { get; set; } = true;
    [JsonPropertyName("sourceAnalysis")] public bool SourceAnalysis { get; set; } = true;
    [JsonPropertyName("azureEnvironmentAnalysis")] public bool AzureEnvironmentAnalysis { get; set; } = true;
    [JsonPropertyName("generatedDocumentationHealth")] public bool GeneratedDocumentationHealth { get; set; } = true;
    [JsonPropertyName("generatedDocumentationExplorer")] public bool GeneratedDocumentationExplorer { get; set; } = true;
    [JsonPropertyName("frontendQualityReview")]            public bool FrontendQualityReview           { get; set; } = true;
    [JsonPropertyName("apiQualityReview")]                 public bool ApiQualityReview                 { get; set; } = true;
    [JsonPropertyName("integrationQualityReview")]         public bool IntegrationQualityReview         { get; set; } = true;
    [JsonPropertyName("gatewayReview")]                    public bool GatewayReview                    { get; set; } = true;
    [JsonPropertyName("infrastructureReview")]             public bool InfrastructureReview             { get; set; } = true;
    [JsonPropertyName("headlessE2E")]                      public bool HeadlessE2E                      { get; set; } = true;
    [JsonPropertyName("resilienceReview")]                 public bool ResilienceReview                 { get; set; } = true;
    [JsonPropertyName("messagingReview")]                  public bool MessagingReview                  { get; set; } = true;
    [JsonPropertyName("criticalE2ERegression")]            public bool CriticalE2ERegression            { get; set; } = true;
    [JsonPropertyName("blazorWasmSecurityReview")]        public bool BlazorWasmSecurityReview        { get; set; } = true;
    [JsonPropertyName("blazorWasmPerformanceReview")]     public bool BlazorWasmPerformanceReview     { get; set; } = true;
    [JsonPropertyName("taskExplorer")]         public bool TaskExplorer         { get; set; } = true;
    [JsonPropertyName("aiChangeReview")]       public bool AiChangeReview       { get; set; } = false;
    [JsonPropertyName("enableExtractionReview")] public bool EnableExtractionReview { get; set; } = false;
    [JsonPropertyName("enableArchitectureView")] public bool EnableArchitectureView { get; set; } = false;
    [JsonPropertyName("constitutionExplorer")]  public bool ConstitutionExplorer  { get; set; } = true;
    [JsonPropertyName("dpiaExplorer")]          public bool DpiaExplorer          { get; set; } = true;
    [JsonPropertyName("changeReview")]          public bool ChangeReview          { get; set; } = true;
    [JsonPropertyName("dataModelExplorer")]     public bool DataModelExplorer     { get; set; } = true;
    [JsonPropertyName("planExplorer")]              public bool PlanExplorer             { get; set; } = true;
    [JsonPropertyName("artifactTraceability")]        public bool ArtifactTraceability       { get; set; } = true;
    [JsonPropertyName("adminSystemSettings")]         public bool AdminSystemSettings        { get; set; } = true;
    [JsonPropertyName("logging")]                     public bool Logging                    { get; set; } = true;
    /// <summary>2026-12-04: System Settings → Maintenance is usable now (off by default; switches itself off after a time and after a reset).</summary>
    [JsonPropertyName("maintenance")]                 public bool Maintenance                { get; set; }
    [JsonPropertyName("maintenanceOpenUntil")]        public DateTimeOffset? MaintenanceOpenUntil { get; set; }
    [JsonPropertyName("maintenanceReason")]           public string? MaintenanceReason       { get; set; }
    [JsonPropertyName("qualityReview")]               public bool QualityReview              { get; set; } = true;
}

public class EnvironmentDiagnosticsReportDto
{
    [JsonPropertyName("generatedAt")] public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("environment")] public string Environment { get; set; } = "";
    [JsonPropertyName("overallStatus")] public SystemSettingsStatus OverallStatus { get; set; } = SystemSettingsStatus.Pass;
    [JsonPropertyName("summary")] public StatusSummaryDto? Summary { get; set; }
    [JsonPropertyName("sections")] public List<SettingsSectionDto> Sections { get; set; } = [];
}

public class SettingsSectionDto
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("status")] public SystemSettingsStatus Status { get; set; } = SystemSettingsStatus.Pass;
    [JsonPropertyName("items")] public List<SettingsItemDto> Items { get; set; } = [];
    [JsonPropertyName("isRequired")] public bool IsRequired { get; set; }
}

public class SettingsItemDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("status")] public SystemSettingsStatus Status { get; set; } = SystemSettingsStatus.Pass;
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("recommendation")] public string? Recommendation { get; set; }
    [JsonPropertyName("isRequired")] public bool IsRequired { get; set; }
    /// <summary>2026-12-13 (Diagnostics overhaul, frontend only): what kind of fact an <see cref="SystemSettingsStatus.Info"/> row is — not
    /// evaluated (the default, as the backend means it), not run in this session, or simply empty («None selected», «0»).</summary>
    [JsonIgnore] public DiagnosticInfoKind InfoKind { get; set; }
    /// <summary>Frontend only: the technical name (class or service) shown in monospace under the plain <see cref="Name"/>.</summary>
    [JsonIgnore] public string? TechnicalId { get; set; }
}

/// <summary>What an Info row says: Not evaluated, Not run, or Info (an empty state, not a check).</summary>
public enum DiagnosticInfoKind { NotEvaluated, NotRun, Empty }

public class StatusSummaryDto
{
    [JsonPropertyName("passCount")] public int PassCount { get; set; }
    [JsonPropertyName("warningCount")] public int WarningCount { get; set; }
    [JsonPropertyName("failCount")] public int FailCount { get; set; }
    [JsonPropertyName("unavailableCount")] public int UnavailableCount { get; set; }
    /// <summary>Neutral rows (not loaded / not evaluated / not run). Not checks, so not in <see cref="TotalCount"/>.</summary>
    [JsonPropertyName("infoCount")] public int InfoCount { get; set; }
    [JsonPropertyName("overallStatus")] public SystemSettingsStatus OverallStatus { get; set; } = SystemSettingsStatus.Unavailable;

    public int TotalCount => PassCount + WarningCount + FailCount + UnavailableCount;
}

public class ConfigurationHealthReport
{
    [JsonPropertyName("overallStatus")] public SystemSettingsStatus OverallStatus { get; set; } = SystemSettingsStatus.Pass;
    [JsonPropertyName("passCount")] public int PassCount { get; set; }
    [JsonPropertyName("warningCount")] public int WarningCount { get; set; }
    [JsonPropertyName("failCount")] public int FailCount { get; set; }
    [JsonPropertyName("unavailableCount")] public int UnavailableCount { get; set; }
    [JsonPropertyName("requiredChecks")] public List<ConfigurationHealthCheck> RequiredChecks { get; set; } = [];
    [JsonPropertyName("optionalChecks")] public List<ConfigurationHealthCheck> OptionalChecks { get; set; } = [];
}

public class ConfigurationHealthCheck
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("status")] public SystemSettingsStatus Status { get; set; } = SystemSettingsStatus.Pass;
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("details")] public string Details { get; set; } = "";
    [JsonPropertyName("isRequired")] public bool IsRequired { get; set; }
}
