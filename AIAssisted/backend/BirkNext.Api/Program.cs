using BirkNext.Api.Services.ManagedEdge;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Controllers;
using BirkNext.Api.Data;
using BirkNext.Api.Data.Migrations;
using BirkNext.Api.Configuration;
using BirkNext.Api.GraphQL;
using BirkNext.Api.Filters;
using BirkNext.Api.Middleware;
using BirkNext.Api.Services;
using BirkNext.Api.Services.ImplementationTraceability;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.QualityReview;
using BirkNext.Api.Services.Analysis;
using BirkNext.Api.Services.Library;
using BirkNext.Api.Services.Review;
using BirkNext.Api.Services.WasmPerformance;
using BirkNext.Api.Services.WasmSecurity;
using BirkNext.Api.Services.FrontendBrowserRuntime;
using BirkNext.Api.Services.FrontendAccessibility;
using BirkNext.Api.Services.FrontendLighthouse;
using BirkNext.Api.Services.FrontendPassiveSecurity;
using BirkNext.Api.Services.FrontendQualityEngines;
using BirkNext.Api.Services.FrontendQualityEngines.Readiness;
using BirkNext.Api.Services.TargetEnvironmentDetection;
using BirkNext.Api.Services.AuthenticatedReview;
using BirkNext.Api.Services.ContractAnalysis;
using HotChocolate.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Net;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
// Microsoft sign-in settings saved from System Settings (non-secret, BirkNext's own file in App_Data; see AdminService.SignInSettingsFile).
builder.Configuration.AddJsonFile(BirkNext.Api.Services.AppDataLocation.Override is null ? BirkNext.Api.Services.AdminService.SignInSettingsFile
    : BirkNext.Api.Services.AppDataLocation.SignInSettingsPath(builder.Environment.ContentRootPath), optional: true, reloadOnChange: true);

// 2026-12-11 (System Settings → Logging): the log levels change while BirkNext runs (default + one per area) and the last entries are kept in
// memory for the Live log. Both exist before the host is built, because Serilog is configured then.
var liveLogLevels = new BirkNext.Api.Services.LiveLogging.LogLevelControl();
var liveLogBuffer = new BirkNext.Api.Services.LiveLogging.LogRingBuffer();
builder.Services.AddSingleton(liveLogLevels);
builder.Services.AddSingleton(liveLogBuffer);
// 2026-12-11 (user: «Logging should be saved in database … retention period»): every entry is also queued and written to the database in batches
// (schema app_log) by LogDatabaseWriter, which also deletes entries older than the retention period.
var liveLogQueue = new BirkNext.Api.Services.LiveLogging.LogWriteQueue();
liveLogBuffer.Persist = liveLogQueue;
builder.Services.AddSingleton(liveLogQueue);
builder.Services.AddSingleton<BirkNext.Api.Services.LiveLogging.LogDatabaseWriter>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<BirkNext.Api.Services.LiveLogging.LogDatabaseWriter>());

builder.Host.UseSerilog((ctx, lc) =>
{
    var logPath = ctx.Configuration["LoggingSettings:LogPath"] ?? "./logs";
    var levelStr = ctx.Configuration["LoggingSettings:MinimumLevel"] ?? "Information";

    var level = Enum.TryParse<LogEventLevel>(levelStr, ignoreCase: true, out var parsedLevel)
        ? parsedLevel
        : LogEventLevel.Information;

    var absoluteLogPath = System.IO.Path.IsPathRooted(logPath)
        ? logPath
        : System.IO.Path.GetFullPath(System.IO.Path.Combine(ctx.HostingEnvironment.ContentRootPath, logPath));

    Directory.CreateDirectory(absoluteLogPath);

    liveLogLevels.Default.MinimumLevel = level;
    liveLogLevels.Configure(lc)
      // Altinn testing: request URIs of the Altinn client carry instance/party ids, and the ID-porten TEST callback's query can carry an
      // authorization code — neither is ever written to a log.
      .MinimumLevel.Override("System.Net.Http.HttpClient." + BirkNext.Api.Services.AltinnTesting.AltinnTestingRequestGuard.ClientName, LogEventLevel.Warning)
      .Filter.ByExcluding(e => e.Properties.TryGetValue("RequestPath", out var path)
          && path.ToString().Contains(BirkNext.Api.Services.AltinnTesting.AltinnTestingPolicy.CallbackPath, StringComparison.Ordinal)
          && (e.Properties.ContainsKey("QueryString") || e.Properties.ContainsKey("Path")))
      .Enrich.FromLogContext()
      .WriteTo.Console(new JsonFormatter())
      .WriteTo.Sink(liveLogBuffer)
      .WriteTo.File(
          path: System.IO.Path.Combine(absoluteLogPath, "backend-serilog-.log"),
          rollingInterval: RollingInterval.Day,
          outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} {Level:u3}] {Message:lj}{NewLine}{Exception}",
          retainedFileCountLimit: 31,
          shared: true);
});

// The runtime profile is explicit configuration set by the launcher (DeveloperContainer for a source checkout when unset); an unknown value stops
// startup here rather than letting a guess pick a database or a k6 runner.
var runtimeProfile = BirkNext.Api.Services.SystemInfo.RuntimeEnvironmentService.Resolve(builder.Configuration).Profile;

var frontendOrigin = builder.Configuration["FRONTEND_ORIGIN"] ?? "http://localhost:5173";

builder.Services.AddCors(options =>
    options.AddPolicy("Frontend", policy => policy
        .WithOrigins(frontendOrigin)
        .AllowAnyHeader()
        .AllowAnyMethod()
        // Conditional reads (discover/last): the client keeps the parsed result and revalidates it by its ETag.
        .WithExposedHeaders("ETag")
        // The local-session cookie travels with the frontend's requests (one exact origin; never a wildcard with credentials).
        .AllowCredentials()));

// The only supported mode listens on loopback only: a configured URL beyond loopback (ASPNETCORE_URLS, launch settings, Kestrel endpoints) stops
// startup. HTTP_PORTS/HTTPS_PORTS bind every interface and apply only when no URL is configured. There is no opt-out: BirkNext has no
// project-level authorization (audit 2026-11-15 SEC-01), so a shared or network deployment must not start until one exists.
{
    var urlSources = new[] { builder.Configuration["urls"] }
        .Concat(builder.Configuration.GetSection("Kestrel:Endpoints").GetChildren().Select(e => e["Url"])).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
    if (urlSources.Count == 0)
        urlSources.AddRange(BirkNext.Api.Services.LocalSecurity.LoopbackBinding.PortOnlyUrls(builder.Configuration["http_ports"], builder.Configuration["https_ports"]));
    var configuredUrls = string.Join(';', urlSources);
    var widened = BirkNext.Api.Services.LocalSecurity.LoopbackBinding.Violations(configuredUrls);
    if (widened.Count > 0)
        throw new InvalidOperationException(
            $"BirkNext listens on localhost only, but it was configured to listen on {string.Join(", ", widened)}. Use http://localhost:<port>. " +
            "BirkNext serves one person on this computer: it has no project-level authorization, so a shared or network deployment would let every " +
            $"signed-in caller read and change every project ({BirkNext.Api.Services.LocalSecurity.LoopbackBinding.AllowSetting} no longer enables one).");
}
builder.Services.AddSingleton<BirkNext.Api.Services.LocalSecurity.LocalSessionService>();

builder.Services.AddControllers();

// Active Event execution and integration configuration writes are capabilities. An Entra-issued API bearer token can carry them; missing
// authority/audience leaves the scheme unable to validate callers. Without an identity provider the only grants come from Local Tester Mode
// (BirkNext:LocalTesterMode, LocalTrustedExecution): the connected local tester on a loopback-only instance, in any hosting environment — never a
// trusted identity header. No forwarded-headers middleware is registered: the connection's remote address is always the socket peer.
// Inbound claim mapping is off, so Entra's "scp" and "roles" claims are evaluated under their own names.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.Authority = builder.Configuration["Authentication:Entra:Authority"];
    options.Audience = builder.Configuration["Authentication:Entra:Audience"];
    options.RequireHttpsMetadata = true;
    options.MapInboundClaims = false;
})
    // The local-session cookie (identity only — it carries no permission claim, so named policies are unaffected).
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, BirkNext.Api.Services.LocalSecurity.LocalSessionAuthenticationHandler>(
        BirkNext.Api.Services.LocalSecurity.LocalSessionAuthenticationHandler.SchemeName, null);
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.LocalTrustedExecution>();
builder.Services.AddSingleton<IAuthorizationHandler, BirkNext.Api.Services.ActiveEventTesting.ActiveEventPermissionHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, BirkNext.Api.Services.ActiveEventTesting.IntegrationConfigurationWriteHandler>();
builder.Services.AddAuthorization(options =>
{
    // The permission handler enforces both valid execution contexts (authenticated principal with the permission, or local trusted
    // execution), so the policy has no separate authenticated-user requirement. Anonymous requests outside local trust still fail.
    options.AddPolicy(BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.ActiveEventExecutePolicy, policy =>
        policy.AddRequirements(new BirkNext.Api.Services.ActiveEventTesting.ActiveEventPermissionRequirement()));
    options.AddPolicy(BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy, policy =>
        policy.AddRequirements(new BirkNext.Api.Services.ActiveEventTesting.IntegrationConfigurationWriteRequirement()));
    options.AddPolicy(BirkNext.Api.Services.WorkspaceTransfer.WorkspaceTransferPermissions.Policy, policy =>
        policy.AddRequirements(new BirkNext.Api.Services.WorkspaceTransfer.WorkspaceTransferRequirement()));
    options.AddPolicy(BirkNext.Api.Services.LocalSecurity.SystemConfigurationPermissions.Policy, policy =>
        policy.AddRequirements(new BirkNext.Api.Services.LocalSecurity.SystemConfigurationWriteRequirement()));
});
builder.Services.AddSingleton<IAuthorizationHandler, BirkNext.Api.Services.LocalSecurity.SystemConfigurationWriteHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, BirkNext.Api.Services.WorkspaceTransfer.WorkspaceTransferHandler>();

var databaseConnectionString = DatabaseConnection.GetConnectionString(builder.Configuration);
DatabaseConnection.EnsureAllowed(databaseConnectionString); // test hosts only: never the person's real database

// Backup & Transfer — full backup / isolated restore (PostgreSQL-native dump + managed files, always encrypted). Docs: docs/operations/birknext-backup-recovery.md.
builder.Services.AddSingleton(sp => builder.Configuration.GetSection("Backup:PostgresTools").Get<BirkNext.Api.Services.WorkspaceTransfer.PostgresToolOptions>() ?? new());
builder.Services.AddSingleton<BirkNext.Api.Services.WorkspaceTransfer.PostgresTools>();
builder.Services.AddSingleton<BirkNext.Api.Services.WorkspaceTransfer.ManagedFileStores>();
builder.Services.AddSingleton(sp =>
{
    var options = builder.Configuration.GetSection("Backup").Get<BirkNext.Api.Services.WorkspaceTransfer.FullBackupOptions>() ?? new();
    var environment = sp.GetRequiredService<IWebHostEnvironment>();
    var directory = options.Directory is { Length: > 0 } d ? d : System.IO.Path.Combine(BirkNext.Api.Services.AppDataLocation.Root(environment), "backups");
    var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();
    return new BirkNext.Api.Services.WorkspaceTransfer.FullBackupService(databaseConnectionString, sp.GetRequiredService<BirkNext.Api.Services.WorkspaceTransfer.PostgresTools>(),
        sp.GetRequiredService<BirkNext.Api.Services.WorkspaceTransfer.ManagedFileStores>(), options, directory,
        () => BirkNext.Api.Services.WorkspaceTransfer.CodeMigrations.Read(scopeFactory), sp.GetRequiredService<ILogger<BirkNext.Api.Services.WorkspaceTransfer.FullBackupService>>(),
        profile: BirkNext.Api.Services.SystemInfo.RuntimeEnvironmentService.Resolve(builder.Configuration).Profile);
});
// Portable workspace packages (project / integration / diagnostic): server-side dependency closures, two-phase import. Docs: docs/architecture/birknext-workspace-package-format.md.
builder.Services.AddSingleton(sp => builder.Configuration.GetSection("WorkspaceTransfer").Get<BirkNext.Api.Services.WorkspaceTransfer.WorkspacePackageOptions>() ?? new());
builder.Services.AddScoped(sp =>
{
    var options = sp.GetRequiredService<BirkNext.Api.Services.WorkspaceTransfer.WorkspacePackageOptions>();
    var environment = sp.GetRequiredService<IWebHostEnvironment>();
    var directory = options.Directory is { Length: > 0 } d ? d : System.IO.Path.Combine(BirkNext.Api.Services.AppDataLocation.Root(environment), "transfer");
    return new BirkNext.Api.Services.WorkspaceTransfer.WorkspacePackageService(sp.GetRequiredService<AppDbContext>(),
        sp.GetRequiredService<BirkNext.Api.Services.CriticalE2E.ICriticalE2EStore>(), sp.GetRequiredService<BirkNext.Api.Services.TestData.TestDataRegistryStore>(),
        sp.GetRequiredService<BirkNext.Api.Services.TestData.AuthoredTestDataStore>(), sp.GetRequiredService<BirkNext.Api.Services.ExternalIntegrations.EnvironmentSetupService>(),
        sp.GetServices<BirkNext.Api.Services.IntegrationJourneys.IIntegrationJourneyPack>(), options, directory,
        sp.GetRequiredService<ILogger<BirkNext.Api.Services.WorkspaceTransfer.WorkspacePackageService>>());
});

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(databaseConnectionString));
// Delivery Reporting: its own context, schema (delivery_reporting) and migration history on the same database. Its services never use
// AppDbContext, so reports are built from Delivery Reporting snapshots only.
builder.Services.AddDbContext<BirkNext.Api.Data.DeliveryReporting.DeliveryReportingDbContext>(options =>
    BirkNext.Api.Data.DeliveryReporting.DeliveryReportingDbContext.Configure(options, databaseConnectionString));
// Canonical interpretation: its own context and schema (canonical_interpretation) on the same database; reads Source Analysis / Delivery
// snapshots through narrow readers and never writes to another domain's tables.
builder.Services.AddDbContext<BirkNext.Api.Data.CanonicalInterpretation.CanonicalInterpretationDbContext>(options =>
    BirkNext.Api.Data.CanonicalInterpretation.CanonicalInterpretationDbContext.Configure(options, databaseConnectionString));
builder.Services.AddScoped<BirkNext.Api.Services.CanonicalInterpretation.ICanonicalSourceReader, BirkNext.Api.Services.CanonicalInterpretation.IqrCanonicalSourceReader>();
builder.Services.AddScoped<BirkNext.Api.Services.CanonicalInterpretation.ICanonicalWorkItemReader, BirkNext.Api.Services.CanonicalInterpretation.DeliveryCanonicalWorkItemReader>();
builder.Services.AddScoped<BirkNext.Api.Services.CanonicalInterpretation.ICanonicalGuideReader, BirkNext.Api.Services.SystemUnderstanding.SystemGuideCanonicalReader>();
builder.Services.AddScoped<BirkNext.Api.Services.CanonicalInterpretation.CanonicalInterpretationService>();
builder.Services.AddScoped<BirkNext.Api.Services.CanonicalInterpretation.CanonicalInterpretationDataReset>();
builder.Services.AddScoped<BirkNext.Api.Services.CanonicalInterpretation.CanonicalAliasSource>();
// Shared Scope Registry: its own schema (scope_registry); project-scoped scopes with immutable revisions of typed member references.
builder.Services.AddDbContext<BirkNext.Api.Data.ScopeRegistry.ScopeRegistryDbContext>(options =>
    BirkNext.Api.Data.ScopeRegistry.ScopeRegistryDbContext.Configure(options, databaseConnectionString));
// 2026-12-11: BirkNext's own stored log (schema app_log; System Settings → Logging). Its EF Core logging is off (no log of the log writes).
builder.Services.AddDbContext<BirkNext.Api.Data.ApplicationLog.ApplicationLogDbContext>(options =>
    BirkNext.Api.Data.ApplicationLog.ApplicationLogDbContext.Configure(options, databaseConnectionString));
builder.Services.AddScoped<BirkNext.Api.Services.ScopeRegistry.ScopeMemberCatalogService>();
builder.Services.AddScoped<BirkNext.Api.Services.ScopeRegistry.IScopeMemberResolver>(sp => sp.GetRequiredService<BirkNext.Api.Services.ScopeRegistry.ScopeMemberCatalogService>());
builder.Services.AddScoped<BirkNext.Api.Services.ScopeRegistry.SystemsOverviewService>();
builder.Services.AddScoped<BirkNext.Api.Services.ScopeRegistry.ScopeRegistryService>();
// Task Alignment runs: their own schema (task_alignment); immutable completed runs per project and Tasks document, never document bodies.
builder.Services.AddDbContext<BirkNext.Api.Data.TaskAlignment.TaskAlignmentDbContext>(options =>
    BirkNext.Api.Data.TaskAlignment.TaskAlignmentDbContext.Configure(options, databaseConnectionString));
builder.Services.AddScoped<BirkNext.Api.Services.TaskAlignment.TaskAlignmentRunService>();
// Shared Snapshot Registry: its own schema (snapshot_registry); metadata synced from each owner store by adapters, payloads never copied.
builder.Services.AddDbContext<BirkNext.Api.Data.SnapshotRegistry.SnapshotRegistryDbContext>(options =>
    BirkNext.Api.Data.SnapshotRegistry.SnapshotRegistryDbContext.Configure(options, databaseConnectionString));
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.ISnapshotSource, BirkNext.Api.Services.Snapshots.SourceAnalysisSnapshotSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.ISnapshotSource, BirkNext.Api.Services.Snapshots.DeliverySnapshotSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.ISnapshotSource, BirkNext.Api.Services.Snapshots.InterpretationSnapshotSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.ISnapshotSource, BirkNext.Api.Services.Snapshots.ReleaseReadinessSnapshotSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.ISnapshotSource, BirkNext.Api.Services.Snapshots.ReviewRunSnapshotSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.ISnapshotSource, BirkNext.Api.Services.Snapshots.ExecutionSnapshotSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.SnapshotRegistryService>();
builder.Services.AddSingleton<BirkNext.Api.Services.DeliveryReporting.DeliveryImportStagingStore>();
builder.Services.AddScoped<BirkNext.Api.Services.DeliveryReporting.DeliverySnapshotStore>();
builder.Services.AddScoped<BirkNext.Api.Services.DeliveryReporting.DeliveryReportingImportService>();
// Delivery Reporting → Azure DevOps (read-only). The PAT is stored encrypted (Data Protection) under App_Data, never in configuration or delivery_reporting.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsConnectionStore(
    System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name is "testhost" or "ReSharperTestRunner"
        ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "birknext-test-azure-devops", Guid.NewGuid().ToString("N"))
        : BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsConnectionStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddHttpClient(BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsGitClient.ClientName, client => client.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddScoped(sp => new BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsGitClient(sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsConnectionStore>(),
    BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsGitClient.DevelopmentBaseUri(builder.Environment, builder.Configuration,
        () => sp.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.LocalTrustedExecution>().ModeActive)));
builder.Services.AddScoped<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.DeliveryAzureDevOpsImportService>();
// Azure DevOps Test Plans (2026-11-25): the SAME stored connection and client plumbing; writes only on an explicit confirmed request.
builder.Services.AddScoped<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsTestPlansClient>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsTestPlanSettingsStore(
    sp.GetRequiredService<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsConnectionStore>().DirectoryPath));
// 2026-12-15: the project's source-control/work-item connection (provider-neutral; Azure DevOps first) — the one place features get the
// organization, project, default repository and token. «Work items and code» defaults live beside the connections.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.SourceControl.SourceControlDefaultsStore(
    sp.GetRequiredService<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsConnectionStore>().DirectoryPath));
builder.Services.AddScoped<BirkNext.Api.Services.SourceControl.ISourceControlConnections>(sp => new BirkNext.Api.Services.SourceControl.AzureDevOpsSourceControlConnections(
    sp.GetRequiredService<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsConnectionStore>(),
    sp.GetRequiredService<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsTestPlanSettingsStore>(),
    sp.GetRequiredService<BirkNext.Api.Services.SourceControl.SourceControlDefaultsStore>(),
    BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsGitClient.DevelopmentBaseUri(builder.Environment, builder.Configuration,
        () => sp.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.LocalTrustedExecution>().ModeActive),
    sp.GetRequiredService<BirkNext.Api.Services.SourceControl.GitHub.GitHubConnectionStore>()));
// 2026-12-15: GitHub, the second provider (read-only). Git Credential Manager first (no token stored); a fallback PAT is stored encrypted under
// App_Data/github. Delivery Reporting import, Change Traceability (commits ↔ pull requests ↔ issues, AB#) and Actions run history.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.SourceControl.GitHub.GitHubConnectionStore(
    System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name is "testhost" or "ReSharperTestRunner"
        ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "birknext-test-github", Guid.NewGuid().ToString("N"))
        : BirkNext.Api.Services.SourceControl.GitHub.GitHubConnectionStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton<BirkNext.Api.Services.SourceControl.GitHub.IGitCredentialFill>(sp =>
    new BirkNext.Api.Services.SourceControl.GitHub.GitCredentialManagerFill(sp.GetService<ILogger<BirkNext.Api.Services.SourceControl.GitHub.GitCredentialManagerFill>>()));
builder.Services.AddScoped<BirkNext.Api.Services.SourceControl.GitHub.GitHubTokenSource>();
builder.Services.AddHttpClient(BirkNext.Api.Services.SourceControl.GitHub.GitHubApiClient.ClientName, client => client.Timeout = TimeSpan.FromSeconds(60));
builder.Services.AddScoped(sp => new BirkNext.Api.Services.SourceControl.GitHub.GitHubApiClient(sp.GetRequiredService<IHttpClientFactory>(),
    sp.GetRequiredService<BirkNext.Api.Services.SourceControl.GitHub.GitHubTokenSource>(),
    BirkNext.Api.Services.SourceControl.GitHub.GitHubApiClient.DevelopmentBaseUri(builder.Environment, builder.Configuration,
        () => sp.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.LocalTrustedExecution>().ModeActive)));
builder.Services.AddScoped<BirkNext.Api.Services.SourceControl.GitHub.GitHubSourceControlConnections>();
builder.Services.AddScoped<BirkNext.Api.Services.SourceControl.GitHub.GitHubTraceabilityService>();
builder.Services.AddScoped<BirkNext.Api.Services.SourceControl.GitHub.GitHubActionsRunsService>();
builder.Services.AddScoped<BirkNext.Api.Services.SourceControl.GitHub.DeliveryGitHubImportService>();
// Delivery "Filter by scope": resolves shared Scope Registry membership in-process (approved revisions only) at freeze/report generation time.
builder.Services.AddScoped(sp => new BirkNext.Api.Services.DeliveryReporting.DeliveryScopeFilterService(sp.GetService<BirkNext.Api.Services.ScopeRegistry.ScopeRegistryService>()));
builder.Services.AddScoped<BirkNext.Api.Services.DeliveryReporting.WeeklyReportService>();
// Functional Quality Scope: projection over Delivery snapshots + canonical relations + declared domain-profile flows (stores references only).
builder.Services.AddScoped(sp => new BirkNext.Api.Services.DeliveryReporting.FunctionalQualityScopeService(
    sp.GetRequiredService<BirkNext.Api.Data.DeliveryReporting.DeliveryReportingDbContext>(), TimeProvider.System,
    sp.GetServices<BirkNext.Api.Services.IntegrationTopology.ITopologyProfile>(),
    sp.GetService<BirkNext.Api.Data.CanonicalInterpretation.CanonicalInterpretationDbContext>(),
    sp.GetService<BirkNext.Api.Services.TestData.TestDataCatalog>(),
    sp.GetService<BirkNext.Api.Services.DeliveryReporting.DeliveryScopeFilterService>()));
builder.Services.AddScoped(sp => new BirkNext.Api.Services.DeliveryReporting.DeliveryScopeService(
    sp.GetService<BirkNext.Api.Services.CanonicalInterpretation.CanonicalInterpretationService>(),
    sp.GetService<BirkNext.Api.Services.DeliveryReporting.FunctionalQualityScopeService>()));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AdminService>();
builder.Services.AddScoped<BirkNext.Api.Services.LocalDataReset.ILocalDatabaseReset>(sp => sp.GetRequiredService<AdminService>());
builder.Services.AddSingleton<BirkNext.Api.Services.LocalDataReset.LocalDataResetState>();
builder.Services.AddScoped<BirkNext.Api.Services.LocalDataReset.LocalDataResetCoordinator>();
builder.Services.AddScoped<BirkNext.Api.Services.DeliveryReporting.DeliveryReportingDataReset>();
builder.Services.AddScoped<BirkNext.Api.Services.LocalDataReset.DataResetService>();
builder.Services.AddScoped<ISystemSettingsStatusEngine, SystemSettingsStatusEngine>();
builder.Services.AddScoped<IGeneralPageService, GeneralPageService>();
builder.Services.AddScoped<IConfigurationHealthPageService, ConfigurationHealthPageService>();
builder.Services.AddScoped<IEnvironmentDiagnosticsPageService, EnvironmentDiagnosticsPageService>();
builder.Services.AddScoped<IRuntimeDiagnosticsPageService, RuntimeDiagnosticsPageService>();
builder.Services.AddScoped<IReviewContextValidationPageService, ReviewContextValidationPageService>();
builder.Services.AddScoped<IDocumentationHealthPageService, DocumentationHealthPageService>();
builder.Services.AddScoped<IPlatformPageService, PlatformPageService>();
builder.Services.AddScoped<IFeatureVisibilityPageService, FeatureVisibilityPageService>();
builder.Services.AddScoped<ITargetEnvironmentsPageService, TargetEnvironmentsPageService>();
builder.Services.AddScoped<IAIPageService, AIPageService>();
builder.Services.AddScoped<IMaintenancePageService, MaintenancePageService>();
builder.Services.AddScoped<ISystemDiagnosticsPageService, SystemDiagnosticsPageService>();
// ── Quality Review Page Model Builders ─────────────────────────────────────
builder.Services.AddScoped<IQualityReviewPageModelBuilder_QualityReview, QualityReviewPageModelBuilder>();
builder.Services.AddScoped<IQualityReviewPageModelBuilder_ApiQuality, ApiQualityReviewPageModelBuilder>();
builder.Services.AddScoped<IQualityReviewPageModelBuilder_FrontendQuality, FrontendQualityReviewPageModelBuilder>();
builder.Services.AddScoped<IQualityReviewPageModelBuilder_IntegrationQuality, IntegrationQualityReviewPageModelBuilder>();
builder.Services.AddScoped<IQualityReviewPageModelService, QualityReviewPageModelService>();
// ── Analysis Page Model Builders ─────────────────────────────────────────────
builder.Services.AddScoped<ISpecDriftPageModelBuilder, SpecDriftPageModelBuilder>();
builder.Services.AddScoped<IImpactAnalysisPageModelBuilder, ImpactAnalysisPageModelBuilder>();
builder.Services.AddScoped<IRequirementsTraceabilityPageModelBuilder, RequirementsTraceabilityPageModelBuilder>();
builder.Services.AddScoped<IImplementationReviewPageModelBuilder, ImplementationReviewPageModelBuilder>();
builder.Services.AddScoped<IImplementationTraceabilityPageModelBuilder, ImplementationTraceabilityPageModelBuilder>();
builder.Services.AddScoped<IAnalysisPageModelService, AnalysisPageModelService>();
// ── Library Page Model Builders ──────────────────────────────────────────
builder.Services.AddScoped<ISampleProjectCatalogService, SampleProjectCatalogService>();
builder.Services.AddScoped<IQAArtifactLibraryPageModelBuilder, QAArtifactLibraryPageModelBuilder>();
builder.Services.AddScoped<ISampleProjectsPageModelBuilder, SampleProjectsPageModelBuilder>();
builder.Services.AddScoped<ILibraryPageModelService, LibraryPageModelService>();
// ── Review Page Model Builders ───────────────────────────────────────────
builder.Services.AddScoped<IDashboardPageModelBuilder, DashboardPageModelBuilder>();
builder.Services.AddScoped<IConstitutionExplorerPageModelBuilder, ConstitutionExplorerPageModelBuilder>();
builder.Services.AddScoped<IDataModelExplorerPageModelBuilder, DataModelExplorerPageModelBuilder>();
builder.Services.AddScoped<IPlanExplorerPageModelBuilder, PlanExplorerPageModelBuilder>();
builder.Services.AddScoped<ITaskExplorerPageModelBuilder, TaskExplorerPageModelBuilder>();
builder.Services.AddScoped<ReviewPageModelService>();
builder.Services.AddScoped<IMigrationIntegrityValidator, MigrationIntegrityValidator>();
builder.Services.AddScoped<IEnvironmentDiagnosticsService, EnvironmentDiagnosticsService>();
builder.Services.AddScoped<IConfigurationHealthService, ConfigurationHealthService>();
builder.Services.AddScoped<IWorkspacePersistenceService, WorkspacePersistenceService>();
builder.Services.AddScoped<IAutoSaveService, AutoSaveService>();
builder.Services.AddScoped<IWorkspaceArtifactStatusService, WorkspaceArtifactStatusService>();
builder.Services.AddScoped<IRecommendedWorkflowService, RecommendedWorkflowService>();
builder.Services.AddScoped<ScenarioService>();
builder.Services.AddScoped<ReviewedCandidateService>();
builder.Services.AddScoped<CandidateLinkService>();
builder.Services.AddScoped<QaDeltaReviewService>();
builder.Services.AddScoped<ProjectDocumentService>();
builder.Services.AddScoped<TraceLinkService>();
builder.Services.AddScoped<TraceabilitySuggestionService>();
builder.Services.AddScoped<ImpactAnalysisService>();
builder.Services.AddScoped<SourceChangeImpactService>();
builder.Services.AddScoped<ImpactAnalysisRunService>();
builder.Services.AddScoped<BirkNext.Api.Services.Snapshots.SnapshotReferenceIndex>();
builder.Services.AddScoped<BirkNext.Api.Services.ProjectActivity.ProjectActivityService>();
// Endpoint Discovery history: runs + observed operations per Target Environment and host (persisted; never traffic content).
builder.Services.AddScoped<BirkNext.Api.Services.LocalHttpsProxy.EndpointObservationHistoryService>();
builder.Services.AddSingleton<BirkNext.Api.Services.LocalHttpsProxy.IEndpointObservationRecorder, BirkNext.Api.Services.LocalHttpsProxy.EndpointObservationRecorder>();
builder.Services.AddScoped<AIChangeAuditService>();
builder.Services.AddScoped<SpecDriftDetectionService>();
builder.Services.AddScoped<CodeTraceabilityService>();
builder.Services.AddScoped<AIQaAuditorService>();
// ── Azure DevOps Implementation Traceability ────────────────────────────────
// 2026-12-15: one connection for every feature. Change Traceability, Pipeline Review, Dependency Review and Story closure read the organization and
// token from System Settings › Azure DevOps › Connection (the encrypted store) and the project from «Work items and code» or the Test Plans default
// destination (ISourceControlConnections). The old appsettings section «AzureDevOps» (and ADO_PAT) is imported once at startup and not read after
// that — except AzureDevOps:DemoEvidence, the explicit developer demo switch for Change Traceability.
builder.Services.AddHttpClient<AzureDevOpsImplementationEvidenceProvider>();
{
    var demoEvidence = builder.Configuration.GetValue<bool>("AzureDevOps:DemoEvidence");
    builder.Services.AddScoped<IImplementationEvidenceProvider>(sp =>
        sp.GetRequiredService<BirkNext.Api.Services.SourceControl.ISourceControlConnections>().Resolve().Configured
            ? sp.GetRequiredService<AzureDevOpsImplementationEvidenceProvider>()
            // Developer demo evidence only on an explicit flag: it must never look like the project's own change provenance.
            : demoEvidence ? new MockImplementationEvidenceProvider() : new NotConfiguredImplementationEvidenceProvider());
}

// Connection tester is always registered — checks the shared connection at runtime.
builder.Services.AddHttpClient<AzureDevOpsConnectionTester>();

// Blazor WASM Security Review
builder.Services.AddHttpClient<IBlazorWasmSecurityReviewService, BlazorWasmSecurityReviewService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-WasmSecurityScanner/1.0");
});

// Blazor WASM Performance Review — asset discovery + startup analysis
builder.Services.AddHttpClient<IWasmAssetDiscoveryService, WasmAssetDiscoveryService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-WasmPerfScanner/1.0");
});
builder.Services.AddSingleton<IWasmStartupAnalysisService, WasmStartupAnalysisService>();
builder.Services.AddSingleton<IWasmCachingAnalysisService, WasmCachingAnalysisService>();
builder.Services.AddHttpClient<IWasmApiAnalysisService, WasmApiAnalysisService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-WasmPerfScanner/1.0");
});
builder.Services.AddSingleton<IWasmPerformanceReadinessService, WasmPerformanceReadinessService>();

// Frontend Browser Runtime Review — Chromium-based runtime analysis (disabled by default)
builder.Services.Configure<FrontendBrowserRuntimeOptions>(
    builder.Configuration.GetSection(FrontendBrowserRuntimeOptions.SectionName));
builder.Services.PostConfigure<FrontendBrowserRuntimeOptions>(options =>
    options.Enabled = FrontendQualityEngineEnablement.Resolve(
        builder.Configuration, FrontendQualityEngineId.BrowserRuntime, options.Enabled));
builder.Services.AddScoped<BrowserTargetValidator>(provider =>
{
    var config = provider.GetRequiredService<IConfiguration>();
    // Allow loopback only if explicitly configured (Development environment by default)
    var allowLoopback = config.GetValue<bool>("TargetDetection:AllowLoopback", false);
    return new BrowserTargetValidator(allowLoopback);
});
builder.Services.AddScoped<BrowserResourceClassifier>();
builder.Services.AddScoped<BrowserEvidenceSanitizer>();
builder.Services.AddScoped<BrowserRuntimeFindingClassifier>();
builder.Services.AddScoped<IFrontendBrowserRuntimeReviewService, FrontendBrowserRuntimeReviewService>();
// Unattended browser login (Target Environments → Authentication → Unattended authentication): separate from every attended flow; its credential is encrypted in its
// own App_Data folder (BrowserAuthentication:StorageDirectory overrides it). Nothing here runs unless a consumer explicitly asks.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginStore(
    sp.GetRequiredService<IConfiguration>()["BrowserAuthentication:StorageDirectory"] is { Length: > 0 } dir ? dir
        : BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton<BirkNext.Api.Services.BrowserAuthentication.IUnattendedLoginBrowserLauncher, BirkNext.Api.Services.BrowserAuthentication.PlaywrightUnattendedLoginBrowserLauncher>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginRunner(
    sp.GetRequiredService<BirkNext.Api.Services.BrowserAuthentication.IUnattendedLoginBrowserLauncher>(),
    sp.GetRequiredService<ILogger<BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginRunner>>(),
    entraHosts: BirkNext.Api.Services.BrowserAuthentication.EntraIdLoginFlow.DevelopmentHosts(builder.Environment, builder.Configuration),
    diagnosticsDirectory: System.IO.Path.Combine(sp.GetRequiredService<IConfiguration>()["BrowserAuthentication:StorageDirectory"] is { Length: > 0 } diagDir ? diagDir
        : BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>()), "unattended-login-diagnostics")));
builder.Services.AddScoped<BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginService>();
// Known gaps 2026-12-14: the sign-in engine's browser-session part (FQR's unattended browser session goes through it).
builder.Services.AddScoped<BirkNext.Api.Services.SignIn.RuntimeBrowserSessions>(sp => new(sp.GetRequiredService<BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginService>()));
// 2026-12-10: the API sign-in the application sends after the unattended login (AQR cases, Contract Testing); memory only.
builder.Services.AddSingleton<BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider>();
builder.Services.AddSingleton<BirkNext.Api.Services.SignIn.IUnattendedApiTokens>(sp => sp.GetRequiredService<BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider>());
builder.Services.AddScoped<BirkNext.Api.Services.RuntimeAuthentication.RuntimeAuthenticationResolver>();

// Interactive authenticated review is local-workstation-only and disabled by default.
builder.Services.Configure<AuthenticatedReviewOptions>(
    builder.Configuration.GetSection(AuthenticatedReviewOptions.SectionName));
// Without an explicit Enabled/Runtime the local-workstation runtime follows Local Tester Mode (same capability in every local hosting).
builder.Services.AddOptions<AuthenticatedReviewOptions>().PostConfigure<BirkNext.Api.Services.ActiveEventTesting.LocalTrustedExecution, IConfiguration>(
    (options, local, configuration) =>
    {
        var section = configuration.GetSection(AuthenticatedReviewOptions.SectionName);
        options.RuntimeConfigured = section["Enabled"] is not null || section["Runtime"] is not null;
        options.LocalTesterModeActive = () => local.ModeActive;
    });
builder.Services.Configure<ManagedEdgeOptions>(builder.Configuration.GetSection("ManagedEdge"));
builder.Services.AddSingleton<IManagedEdgeConnector, ManagedEdgeConnector>();
builder.Services.AddSingleton<ManagedEdgeCdpService>();
builder.Services.AddSingleton<IManagedEdgeCdpService>(sp => sp.GetRequiredService<ManagedEdgeCdpService>());
builder.Services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<ManagedEdgeCdpService>());
builder.Services.AddScoped<ManagedEdgeLocalCallerFilter>();
builder.Services.AddSingleton<IEdgeInstallationLocator, WindowsEdgeInstallationLocator>();
builder.Services.AddSingleton<IEdgePolicyReader, WindowsEdgePolicyReader>();
builder.Services.AddSingleton<IManagedEdgeLauncher, ProcessManagedEdgeLauncher>();
builder.Services.AddSingleton<IManagedEdgePreflightService, ManagedEdgePreflightService>();
builder.Services.Configure<BirkNext.Api.Services.HeadlessAuthDiagnostic.HeadlessDiagnosticOptions>(builder.Configuration.GetSection("HeadlessAuthDiagnostic"));
builder.Services.AddSingleton<BirkNext.Api.Services.HeadlessAuthDiagnostic.BrowserAutomationEvidenceStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.HeadlessAuthDiagnostic.IHeadlessBrowserFactory, BirkNext.Api.Services.HeadlessAuthDiagnostic.PlaywrightHeadlessBrowserFactory>();
builder.Services.AddSingleton<BirkNext.Api.Services.HeadlessAuthDiagnostic.IHeadlessDiagnosticService, BirkNext.Api.Services.HeadlessAuthDiagnostic.HeadlessDiagnosticService>();

// Browser Automation Diagnostic: Playwright launches its OWN Microsoft Edge against a dedicated BirkNext profile and
// reports whether automation control survives the configured target. It never signs in, never touches the normal Edge
// profile and never changes a browser or system setting — it observes behaviour so IT has something concrete to read.
builder.Services.AddSingleton<BirkNext.Api.Services.BrowserAutomationDiagnostic.IDiagnosticBrowserFactory,
    BirkNext.Api.Services.BrowserAutomationDiagnostic.PlaywrightDiagnosticBrowserFactory>();
builder.Services.AddSingleton<BirkNext.Api.Services.BrowserAutomationDiagnostic.IBrowserAutomationDiagnosticService>(sp =>
    new BirkNext.Api.Services.BrowserAutomationDiagnostic.BrowserAutomationDiagnosticService(
        sp.GetRequiredService<BirkNext.Api.Services.BrowserAutomationDiagnostic.IDiagnosticBrowserFactory>(),
        sp.GetRequiredService<IEdgeInstallationLocator>(),
        sp.GetRequiredService<ILogger<BirkNext.Api.Services.BrowserAutomationDiagnostic.BrowserAutomationDiagnosticService>>(),
        isLocalWorkstation: () => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthenticatedReviewOptions>>().Value.IsLocalWorkstation,
        // The pre-authentication application marker comes from the same per-Target-Environment verification
        // contract the authentication diagnostic reads, so a target is identified by one configuration, not two.
        applicationMarker: request => BirkNext.Api.Services.HeadlessAuthDiagnostic.HeadlessVerificationContract.ApplicationMarkerFor(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BirkNext.Api.Services.HeadlessAuthDiagnostic.HeadlessDiagnosticOptions>>().Value,
            request.TargetEnvironmentId, request.TargetUrl),
        policyReader: sp.GetRequiredService<IEdgePolicyReader>()));
// It reports whether automation survives in HEADED and HEADLESS Edge separately, because headless is what unattended
// CI would use and "it worked when I watched it" is not an answer for CI.

// DEV-only loopback HTTPS inspection proxy: explicit opt-in per Target Environment, LocalWorkstation runtime only, credential memory-only.
builder.Services.Configure<LocalHttpsProxyOptions>(builder.Configuration.GetSection(LocalHttpsProxyOptions.SectionName));
builder.Services.AddSingleton<IProxyCertificateStore>(_ => OperatingSystem.IsWindows() ? new WindowsUserCertificateStore() : new EphemeralCertificateStore { TrustManagementSupported = false });
builder.Services.AddSingleton<IProxyCertificateAuthority, ProxyCertificateAuthority>();
builder.Services.AddSingleton<TransientAuthenticatedApiContextStore>();
builder.Services.AddSingleton<ITransientAuthenticatedApiContextStore>(sp => sp.GetRequiredService<TransientAuthenticatedApiContextStore>());
builder.Services.AddSingleton<IUpstreamConnector>(sp => new DirectUpstreamConnector(sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<LocalHttpsProxyOptions>>().Value.UpstreamProxy));
builder.Services.AddSingleton<LocalHttpsProxyService>();
builder.Services.AddSingleton<DedicatedCompanionProvisioner>();
builder.Services.AddSingleton<IProxyEdgeLauncher, ProxyEdgeLauncher>();
// Runtime evidence about the one Edge process the proxy launched: its own arguments and the owner of each proxy connection.
builder.Services.AddSingleton<IOwnedEdgeProcessInspector, WindowsOwnedEdgeProcessInspector>();
builder.Services.AddSingleton<ILocalHttpsProxyService>(sp => sp.GetRequiredService<LocalHttpsProxyService>());
builder.Services.AddSingleton<ILocalHttpsProxySessionAccess>(sp => sp.GetRequiredService<LocalHttpsProxyService>());
builder.Services.AddSingleton<ILocalHttpsProxyStatusQuery>(sp => sp.GetRequiredService<LocalHttpsProxyService>());
builder.Services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<LocalHttpsProxyService>());
builder.Services.AddSingleton<IAuthenticatedApiExecutionService, AuthenticatedApiExecutionService>();
// 2026-12-06: API cases from testplans, run from API Quality Review on captured real calls (read-only resend through the backend).
builder.Services.AddSingleton<BirkNext.Api.Services.LocalHttpsProxy.ApiCaseRunStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.LocalHttpsProxy.SavedCallStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.LocalHttpsProxy.ApiCaseRunService>();
// 2026-12-10: API cases sent from the case itself (no captured call); their request/response kept in memory only.
builder.Services.AddSingleton<BirkNext.Api.Services.ApiQuality.ApiCaseExchangeStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.ApiQuality.ApiCaseDirectRunService>();
// 2026-12-11 (Kode 6/7 → API Quality Review): a case run's Passed/Failed is written back to its testplan case.
builder.Services.AddSingleton<BirkNext.Api.Services.ApiQuality.IApiCaseResultRecorder, BirkNext.Api.Services.ApiQuality.ApiCaseResultRecorder>();
builder.Services.AddSingleton<IAuthenticatedReviewGateway, AuthenticatedReviewGateway>();
builder.Services.AddSingleton<BirkNext.Api.Services.FrontendQualityEngines.IFrontendAuthenticatedApiSurfaceService, BirkNext.Api.Services.FrontendQualityEngines.FrontendAuthenticatedApiSurfaceService>();
builder.Services.AddSingleton(TimeProvider.System);
// BirkNext Browser Companion: loopback-only pairing + safe page evidence from the user's normal managed Edge (no CDP, no Playwright, no token).
builder.Services.AddSingleton<BirkNext.Api.Services.BrowserCompanion.BrowserCompanionEvidenceSanitizer>(sp => new BirkNext.Api.Services.BrowserCompanion.BrowserCompanionEvidenceSanitizer(new BrowserEvidenceSanitizer()));
builder.Services.AddSingleton<BirkNext.Api.Services.BrowserCompanion.BrowserCompanionService>();
builder.Services.AddSingleton<BirkNext.Api.Services.BrowserCompanion.IBrowserCompanionService>(sp => sp.GetRequiredService<BirkNext.Api.Services.BrowserCompanion.BrowserCompanionService>());
builder.Services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<BirkNext.Api.Services.BrowserCompanion.BrowserCompanionService>());
// 2026-12-13: Sign-in per API → «Open in dedicated browser»: the API's page (and its search) in the dedicated browser, through the companion.
builder.Services.AddSingleton<BirkNext.Api.Services.LocalHttpsProxy.ApiSignInOpener>();
// 2026-12-14: which page signs in to which API, from the imported source (no guessed pages).
builder.Services.AddSingleton<BirkNext.Api.Services.SignIn.ApiSignInSourcePageProvider>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.LocalHttpsProxy.ApiSignInKnownApis(
    sp.GetService<BirkNext.Api.Services.ExecutionEvidence.ApiAreaStore>(), sp.GetService<BirkNext.Api.Services.LocalHttpsProxy.SavedCallStore>()));

// UI Test Automation (formerly UI Test Automation; browser-only since 2026-12-04 — API end-to-end checks belong in Integration Testing).
// One runner, one step executor: the Browser Companion.
builder.Services.AddSingleton<BirkNext.Api.Services.CriticalE2E.ICriticalE2EStore, BirkNext.Api.Services.CriticalE2E.CriticalE2EStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.CriticalE2E.ICriticalE2EStepExecutor, BirkNext.Api.Services.CriticalE2E.CompanionBrowserStepExecutor>();
builder.Services.AddSingleton<BirkNext.Api.Services.CriticalE2E.CriticalE2ERunner>();
// Test plan → automation links (stored on the automation side; test plans are never changed).
builder.Services.AddSingleton<BirkNext.Api.Services.CriticalE2E.Automation.IAutomationLinkStore, BirkNext.Api.Services.CriticalE2E.Automation.AutomationLinkStore>();
builder.Services.AddScoped<BirkNext.Api.Services.CriticalE2E.Automation.UiTestAutomationService>();
// 2026-12-04: journey recording (one active recording per environment, in memory; saved recordings in App_Data/critical-e2e/observed-journeys).
builder.Services.AddSingleton<BirkNext.Api.Services.CriticalE2E.Automation.ObservedJourneyRecorder>();
builder.Services.AddSingleton<BirkNext.Api.Services.CriticalE2E.ICriticalE2EService, BirkNext.Api.Services.CriticalE2E.CriticalE2EService>();
// Suggested E2E tests: review state (decisions, verification evidence, approval links) only; suggestions are regenerated from Source Analysis.
builder.Services.AddSingleton<BirkNext.Api.Services.CriticalE2E.Suggestions.ICriticalE2ESuggestionStore, BirkNext.Api.Services.CriticalE2E.Suggestions.CriticalE2ESuggestionStore>();
builder.Services.AddScoped<BirkNext.Api.Services.CriticalE2E.Suggestions.CriticalE2ESuggestionService>();
builder.Services.AddScoped<BirkNext.Api.Controllers.BrowserCompanionExtensionCallerFilter>();
builder.Services.AddSingleton<IAuthenticatedBrowserHost, PlaywrightAuthenticatedBrowserHost>();
builder.Services.AddSingleton<AuthenticationOriginPolicy>();
builder.Services.AddSingleton<AuthenticatedBrowserSessionManager>();
builder.Services.AddSingleton<IAuthenticatedBrowserSessionManager>(sp => sp.GetRequiredService<AuthenticatedBrowserSessionManager>());
builder.Services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<AuthenticatedBrowserSessionManager>());

// Target Environment Detection — for configuration discovery
builder.Services.Configure<TargetDetectionOptions>(
    builder.Configuration.GetSection("TargetDetection"));
builder.Services.AddScoped<RequireTargetDetectionHttpsFilter>();
builder.Services.AddScoped<DevelopmentOnlyControllerFilter>();
builder.Services.AddScoped<ITargetHostResolver, DnsTargetHostResolver>();
builder.Services.AddScoped<IClientFrameworkDetector, ClientFrameworkDetector>();
// Rate limiter removed (API complexity) - replaced with controller-level input validation
// and per-minute request monitoring via logging.
// SECURITY: Disable automatic redirect following to prevent TOCTOU gap.
// Manual redirect handling in TargetEnvironmentDetectionService validates each redirect before following.
builder.Services.AddHttpClient<ITargetEnvironmentDetectionService, TargetEnvironmentDetectionService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-TargetDetection/1.0");
})
.ConfigurePrimaryHttpMessageHandler((_) => new SocketsHttpHandler
{
    // Disable automatic redirect following to prevent TOCTOU gap.
    // This prevents TOCTOU (Time-of-check Time-of-use) vulnerability where redirect destination
    // is followed before BrowserTargetValidator checks it.
    // Manual redirect handling in TargetEnvironmentDetectionService validates each redirect before following.
    // See: CheckTargetWithRedirectAsync in TargetEnvironmentDetectionService
    AllowAutoRedirect = false,
    UseProxy = false  // Also disable proxy for security
});
builder.Services.Configure<FrontendAccessibilityOptions>(
    builder.Configuration.GetSection(FrontendAccessibilityOptions.SectionName));
builder.Services.PostConfigure<FrontendAccessibilityOptions>(options =>
    options.Enabled = FrontendQualityEngineEnablement.Resolve(
        builder.Configuration, FrontendQualityEngineId.Accessibility, options.Enabled));
builder.Services.AddScoped<AccessibilityEvidenceSanitizer>();
builder.Services.AddScoped<AccessibilityNormalizer>();
builder.Services.AddScoped<IFrontendAccessibilityReviewService, FrontendAccessibilityReviewService>();
builder.Services.Configure<FrontendLighthouseOptions>(
    builder.Configuration.GetSection(FrontendLighthouseOptions.SectionName));
builder.Services.PostConfigure<FrontendLighthouseOptions>(options =>
    options.Enabled = FrontendQualityEngineEnablement.Resolve(
        builder.Configuration, FrontendQualityEngineId.Lighthouse, options.Enabled));
builder.Services.AddScoped<LighthouseEvidenceSanitizer>();
builder.Services.AddScoped<IFrontendLighthouseReviewService, FrontendLighthouseReviewService>();
builder.Services.AddScoped<PassiveSecurityEvidenceSanitizer>();
builder.Services.AddScoped<PassiveSecurityTargetAuthorizer>();
builder.Services.AddSingleton<IZapProcessRunner, ZapProcessRunner>();
builder.Services.AddScoped<IFrontendZapPassiveReviewService, FrontendZapPassiveReviewService>();

// Frontend Quality Engine Capability Model (Phase 1 backend foundation)
builder.Services.Configure<FrontendQualityCapabilitiesPolicy>(
    builder.Configuration.GetSection(FrontendQualityCapabilitiesPolicy.SectionName));
builder.Services.Configure<FrontendQualityEnginePreferences>(
    builder.Configuration.GetSection(FrontendQualityEnginePreferences.SectionName));
builder.Services.AddScoped<FrontendQualityEngineLegacyConfigInterpreter>();
builder.Services.AddScoped<BrowserRuntimeReadinessProvider>();
builder.Services.AddScoped<AccessibilityReadinessProvider>();
builder.Services.AddScoped<LighthouseReadinessProvider>();
builder.Services.AddSingleton<BirkNext.Api.Services.FrontendQualityEngines.Readiness.EngineReadinessReuse>();
builder.Services.AddScoped<PassiveSecurityReadinessProvider>();
builder.Services.AddScoped<IFrontendQualityEngineReadinessProvider>(sp => sp.GetRequiredService<BrowserRuntimeReadinessProvider>());
builder.Services.AddScoped<IFrontendQualityEngineReadinessProvider>(sp => sp.GetRequiredService<AccessibilityReadinessProvider>());
builder.Services.AddScoped<IFrontendQualityEngineReadinessProvider>(sp => sp.GetRequiredService<LighthouseReadinessProvider>());
builder.Services.AddScoped<IFrontendQualityEngineReadinessProvider>(sp => sp.GetRequiredService<PassiveSecurityReadinessProvider>());
builder.Services.AddScoped<IFrontendQualityEngineReadinessAggregator, FrontendQualityEngineReadinessAggregator>();
builder.Services.AddScoped<IFrontendQualityEngineStatusService, FrontendQualityEngineStatusService>();

// API Quality Review
builder.Services.AddHttpClient<IApiQualityReviewService, ApiQualityReviewService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-ApiQualityScanner/1.0");
});
// API Quality Review v2 engine (public client: no cookies, no automatic decompression so compression evidence stays visible, no redirects into other hosts)
builder.Services.AddScoped<BirkNext.Api.Services.ApiQuality.IGraphQlSchemaArtifactStore, BirkNext.Api.Services.ApiQuality.GraphQlSchemaArtifactService>();
builder.Services.Configure<BirkNext.Api.Services.ApiQuality.ApiActiveTestingOptions>(builder.Configuration.GetSection(BirkNext.Api.Services.ApiQuality.ApiActiveTestingOptions.SectionName));
builder.Services.AddSingleton<BirkNext.Api.Services.ApiQuality.IApiEnvironmentSafetyPolicy, BirkNext.Api.Services.ApiQuality.ApiEnvironmentSafetyPolicy>();
// Runtime security checks that cross the read-only boundary (authorization scenarios, body fuzzing) need a server-registered trusted target.
builder.Services.Configure<BirkNext.Api.Services.ApiQuality.Security.SecurityTestingOptions>(builder.Configuration.GetSection(BirkNext.Api.Services.ApiQuality.Security.SecurityTestingOptions.SectionName));
builder.Services.AddSingleton<BirkNext.Api.Services.ApiQuality.Security.ITrustedSecurityTargetRegistry, BirkNext.Api.Services.ApiQuality.Security.TrustedSecurityTargetRegistry>();
builder.Services.AddHttpClient<BirkNext.Api.Services.ApiQuality.Security.IAuthorizationScenarioService, BirkNext.Api.Services.ApiQuality.Security.AuthorizationScenarioService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-ApiReview-Authorization/1.0");
    client.DefaultRequestHeaders.TryAddWithoutValidation(BirkNext.LocalHttpsProxy.NetworkEvidencePolicy.ProvenanceHeader, "BirkNextDiagnostic");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
builder.Services.AddSingleton<BirkNext.Api.Services.ApiQuality.Fuzzing.ApiFuzzingRunCoordinator>();
// System Settings → Data Quality (2026-11-27): read-only audits; runs and reports live in a bounded diagnostics store, never in the business domain.
builder.Services.AddSingleton<BirkNext.Api.Services.DataQuality.DataQualityRunStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.DataQuality.DataQualityRunCoordinator>();
builder.Services.AddScoped<BirkNext.Api.Services.DataQuality.DataQualitySnapshotReader>();
builder.Services.AddScoped(sp => new BirkNext.Api.Services.DataQuality.DataQualityEngine(
    sp.GetRequiredService<BirkNext.Api.Services.DataQuality.DataQualitySnapshotReader>(),
    (project, ct) => sp.GetRequiredService<BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService>().OverviewAsync(project, ct),
    // OpenSpec catalogs are reconciled by the OpenSpec route's own reference rules (2026-11-27); Spec Kit catalogs run as before.
    async (project, ct) => await sp.GetRequiredService<BirkNext.Api.Services.Specifications.OpenSpec.OpenSpecStatusService>().ReconcileAsync(project, ct)));
// Safe fuzzing: same public-client shape as the review engine (no cookies, no redirects, bodies decoded by ResponseBodyReader).
builder.Services.AddHttpClient<BirkNext.Api.Services.ApiQuality.Fuzzing.IApiFuzzingService, BirkNext.Api.Services.ApiQuality.Fuzzing.ApiFuzzingService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-ApiReview-SafeFuzzing/1.0");
    client.DefaultRequestHeaders.TryAddWithoutValidation(BirkNext.LocalHttpsProxy.NetworkEvidencePolicy.ProvenanceHeader, "BirkNextDiagnostic");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
builder.Services.AddHttpClient<IApiReviewEngine, ApiReviewEngine>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-ApiReview/2.0");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(5) });

// The one contract-URL fetch (OpenAPI / GraphQL schema documents): anonymous GET under ContractSourcePolicy, re-validated on every redirect hop
// and at connect time after DNS resolution (CI-DEF-3).
builder.Services.AddHttpClient<BirkNext.Api.Services.ContractAnalysis.IContractSourceFetcher, BirkNext.Api.Services.ContractAnalysis.ContractSourceFetcher>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-ContractFetch/1.0");
    client.DefaultRequestHeaders.TryAddWithoutValidation(BirkNext.LocalHttpsProxy.NetworkEvidencePolicy.ProvenanceHeader, "BirkNextDiagnostic");
}).ConfigurePrimaryHttpMessageHandler(BirkNext.Api.Services.ContractAnalysis.ContractSourcePolicy.CreateHandler);

// Contract Analysis (Phase 3-4)
builder.Services.AddHttpClient<IOpenApiSourceFetcher, OpenApiSourceFetcher>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-ContractAnalysis/1.0");
}).ConfigurePrimaryHttpMessageHandler(BirkNext.Api.Services.ContractAnalysis.ContractSourcePolicy.CreateHandler);
builder.Services.AddScoped<IOpenApiExtractor, OpenApiExtractor>();

// Contract Analysis - GraphQL (Phase 4)
builder.Services.AddHttpClient<IGraphQlSourceFetcher, GraphQlSourceFetcher>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-ContractAnalysis-GraphQL/1.0");
}).ConfigurePrimaryHttpMessageHandler(BirkNext.Api.Services.ContractAnalysis.ContractSourcePolicy.CreateHandler);
builder.Services.AddScoped<IGraphQlExtractor, GraphQlExtractor>();

builder.Services.AddScoped<IContractComparer, ContractComparer>();

// Integration catalog (Target Environment → Integration Catalog) and Integration Quality Review over it. Read-only evidence ports:
// a DNS/TCP/TLS namespace probe; no runtime or contract adapter exists in this build, so those domains report Not assessed.
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.IIntegrationCatalogService, BirkNext.Api.Services.Integrations.IntegrationCatalogService>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.IIntegrationMessageFlowStore, BirkNext.Api.Services.Integrations.IntegrationMessageFlowStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.IIntegrationNamespaceProbe, BirkNext.Api.Services.Integrations.TlsNamespaceProbe>();
// Runtime evidence adapters are read-only and off unless IntegrationReview:Azure:Enabled is true (instance identity; no secrets in config/UI).
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.IIntegrationAzureCredential, BirkNext.Api.Services.Integrations.IntegrationAzureCredential>();
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.IEventHubMetadataSource, BirkNext.Api.Services.Integrations.AzureEventHubMetadataSource>();
builder.Services.AddHttpClient<BirkNext.Api.Services.Integrations.IEventHubConsumerGroupSource, BirkNext.Api.Services.Integrations.ArmConsumerGroupSource>(client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.ICheckpointEvidenceSource, BirkNext.Api.Services.Integrations.BlobCheckpointEvidenceSource>();
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.ITelemetryEvidenceSource, BirkNext.Api.Services.Integrations.LogAnalyticsTelemetrySource>();
// Event Hub namespace + hub list (Azure Resource Manager GETs) and namespace metrics (Azure Monitor): same Azure gate and identity, never the data plane.
builder.Services.AddHttpClient<BirkNext.Api.Services.Integrations.EventHub.IEventHubNamespaceSource, BirkNext.Api.Services.Integrations.EventHub.ArmEventHubNamespaceSource>(client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.EventHub.IEventHubMetricsSource, BirkNext.Api.Services.Integrations.EventHub.AzureMonitorEventHubMetricsSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.IIntegrationContractStore, BirkNext.Api.Services.Integrations.IntegrationContractStore>();
builder.Services.AddHttpClient<BirkNext.Api.Services.Integrations.IntegrationReviewEngine>(client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.IIntegrationReviewService, BirkNext.Api.Services.Integrations.IntegrationReviewService>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.IIntegrationReviewEvidenceSources, BirkNext.Api.Services.Integrations.IntegrationReviewEvidenceSources>();
// Identity projections of immutable stored snapshots: one process-wide cache so identity reads stop re-reading every evidence document.
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.SourceEvidence.SourceIdentityCache>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.SourceEvidence.IqrSourceStore>();
// The shared source context: one snapshot per logical source for every module (analysis baseline or explicit fallback); never combines alternatives.
builder.Services.AddScoped<BirkNext.Api.Services.SourceAnalysis.SourceBaselineService>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.SourceEvidence.IIntegrationEvidenceBindingStore, BirkNext.Api.Services.Integrations.SourceEvidence.IntegrationEvidenceBindingStore>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.ContractRelationshipReviewService>();
builder.Services.AddScoped<BirkNext.Api.Services.SetupProfiles.SetupProfileService>();
builder.Services.AddScoped<BirkNext.Api.Services.SetupProfiles.PerformanceSetupProfileService>();
// Project Import: one archive feeds the artifact repository (frontend) and Source Analysis. Stages are bounded, per-upload ids, and durable
// across restarts in ProjectImport:StagingDirectory (default: a BirkNext folder under the system temp directory).
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.ProjectImport.ProjectImportStagingStore(null,
    sp.GetRequiredService<IConfiguration>()["ProjectImport:StagingDirectory"] is { Length: > 0 } dir ? dir : BirkNext.Api.Services.ProjectImport.ProjectImportStagingStore.DefaultDirectory,
    sp.GetRequiredService<ILogger<BirkNext.Api.Services.ProjectImport.ProjectImportStagingStore>>()));
builder.Services.AddScoped<BirkNext.Api.Services.ProjectImport.ProjectImportService>();
builder.Services.AddSingleton<BirkNext.Api.Services.ProjectImport.ProjectCompatibilityDiagnosticService>();
builder.Services.AddSingleton<BirkNext.Api.Services.MarkdownDiagnosticsService>();
// Generated Documentation Health: reads generated-documentation evidence stored on Source Analysis snapshots (no archive access).
builder.Services.AddScoped<BirkNext.Api.Services.SourceAnalysis.GeneratedDocumentation.GeneratedDocumentationDiagnosticService>();
// Test evidence: execution-result providers (TRX first) and stateless preview/correlation against Source Analysis test discovery.
builder.Services.AddSingleton(sp => BirkNext.Api.Services.TestEvidence.TestEvidenceOptions.From(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<BirkNext.Api.Services.TestEvidence.ITestExecutionEvidenceProvider, BirkNext.Api.Services.TestEvidence.TrxTestExecutionEvidenceProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestEvidence.TestExecutionImportService>();
// Performance Test Review: generic definitions/runs/baselines; k6 is the first provider (external executable, generated script, no user scripts).
builder.Services.AddSingleton(sp => BirkNext.Api.Services.PerformanceTests.PerformanceTestOptions.From(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.IProcessRunner, BirkNext.Api.Services.PerformanceTests.SystemProcessRunner>();
// The runner is explicit configuration (PerformanceTests:Runner), never inferred from what is installed: the Tester Package sets Native, development keeps Podman.
if (BirkNext.Api.Services.PerformanceTests.PerformanceTestOptions.From(builder.Configuration).UsesNativeRunner)
    builder.Services.AddSingleton<BirkNext.Api.Services.ContainerRuntime.IContainerExecutionRuntime, BirkNext.Api.Services.ContainerRuntime.NativeProcessExecutionRuntime>();
else
    builder.Services.AddSingleton<BirkNext.Api.Services.ContainerRuntime.IContainerExecutionRuntime, BirkNext.Api.Services.ContainerRuntime.PodmanContainerExecutionRuntime>();
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.IPerformanceTestProvider, BirkNext.Api.Services.PerformanceTests.K6PerformanceTestProvider>();
// Machine-local Container TLS trust (metadata only). A test host never reads or writes the user's real local file.
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.PerformanceLocalExecutionStore>(sp => new(sp.GetRequiredService<BirkNext.Api.Services.PerformanceTests.PerformanceTestOptions>(), sp.GetRequiredService<IConfiguration>(),
    System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name is "testhost" or "ReSharperTestRunner" && sp.GetRequiredService<IConfiguration>()["PerformanceTests:LocalExecution:StateDirectory"] is null
        ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "birknext-test-local-execution", Guid.NewGuid().ToString("N")) : null));
// AIA CA Issuers fetcher for the automatic missing-intermediate repair: no redirects followed automatically, no cookies/credentials, size/time limited.
builder.Services.AddHttpClient<BirkNext.Api.Services.PerformanceTests.IAiaCertificateFetcher, BirkNext.Api.Services.PerformanceTests.HttpAiaCertificateFetcher>()
    .ConfigurePrimaryHttpMessageHandler(BirkNext.Api.Services.PerformanceTests.HttpAiaCertificateFetcher.Handler);
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.PerformanceTestProviderRegistry>(sp => new BirkNext.Api.Services.PerformanceTests.PerformanceTestProviderRegistry(
    sp.GetServices<BirkNext.Api.Services.PerformanceTests.IPerformanceTestProvider>(), sp.GetService<BirkNext.Api.Services.PerformanceTests.PerformanceTestOptions>(),
    // V11: the singleton gets an on-demand fetcher, never the typed HttpClient itself (a captured typed client kept every test host alive).
    sp.GetService<BirkNext.Api.Services.PerformanceTests.PerformanceLocalExecutionStore>(), new BirkNext.Api.Services.PerformanceTests.OnDemandAiaCertificateFetcher(sp)));
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.PerformanceTestReadinessService>();
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.PerformanceReadinessCheckService>();
builder.Services.AddScoped<BirkNext.Api.Services.PerformanceTests.PerformanceScenarioSources>();
// Validation requests: no redirects followed (a Location header stays extractable), standard TLS validation, decompression for previews.
builder.Services.AddHttpClient(BirkNext.Api.Services.PerformanceTests.PerformanceTrialService.ClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All });
builder.Services.AddScoped<BirkNext.Api.Services.PerformanceTests.PerformanceTrialService>();
// Execution Evidence: the shared run → call → attempt record. The capture handler is the last handler before the socket handler, so it
// records exactly what is sent and received (redacted before storage). No redirects, no cookies, standard TLS; decompressed bodies captured;
// wire transmissions counted per attempt (the stack resends body-less requests on early connection close).
builder.Services.AddTransient<BirkNext.Api.Services.ExecutionEvidence.EvidenceCaptureHandler>();
builder.Services.AddHttpClient(BirkNext.Api.Services.ExecutionEvidence.ExecutionRunService.ClientName)
    .ConfigurePrimaryHttpMessageHandler(BirkNext.Api.Services.ExecutionEvidence.ExecutionRunService.CreatePrimaryHandler)
    .AddHttpMessageHandler<BirkNext.Api.Services.ExecutionEvidence.EvidenceCaptureHandler>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionEvidence.ExecutionEvidenceStore>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.SystemInfo.RuntimeEnvironmentService(sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IServiceScopeFactory>(),
    sp.GetService<BirkNext.Api.Services.PerformanceTests.PerformanceTestProviderRegistry>()));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.SystemInfo.BuildInfoService(sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<IConfiguration>(), sp.GetService<BirkNext.Api.Services.BrowserCompanion.BrowserCompanionService>()));
builder.Services.AddScoped(sp => new BirkNext.Api.Services.ExecutionEvidence.ExecutionManifestService(sp.GetRequiredService<BirkNext.Api.Data.AppDbContext>(), sp.GetService<BirkNext.Api.Services.TestData.AuthoredTestDataStore>()));
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionEvidence.ExecutionEvidenceManagement>();
// Test Execution & Evidence: read-only providers over the existing evidence owners (no second store, no execution).
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.ExecutionEvidenceExplorerProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.IExplorerProvider>(sp => sp.GetRequiredService<BirkNext.Api.Services.ExecutionExplorer.ExecutionEvidenceExplorerProvider>());
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.IExplorerProvider, BirkNext.Api.Services.ExecutionExplorer.JourneyExplorerProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.IExplorerProvider, BirkNext.Api.Services.ExecutionExplorer.BrowserE2EExplorerProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.IExplorerProvider, BirkNext.Api.Services.ExecutionExplorer.PerformanceExplorerProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.IExplorerProvider, BirkNext.Api.Services.ExecutionExplorer.ParquetExplorerProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.IExplorerProvider, BirkNext.Api.Services.ExecutionExplorer.SecurityReviewExplorerProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionExplorer.ExecutionExplorerService>();
// Imported, sanitized message evidence (Service Bus peek exports, Wolverine envelope exports): files only, never a connection.
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.Messaging.MessageObservationService>();
// Parquet data explorer: temporary read-only sessions of uploaded files + durable evidence without row values.
builder.Services.AddScoped<BirkNext.Api.Services.Parquet.ParquetInspectionService>();
builder.Services.AddScoped<BirkNext.Api.Services.Parquet.Quality.ParquetQualityService>(sp => new BirkNext.Api.Services.Parquet.Quality.ParquetQualityService(
    sp.GetRequiredService<BirkNext.Api.Data.AppDbContext>(), sp.GetRequiredService<BirkNext.Api.Services.Parquet.ParquetInspectionService>(),
    sp.GetRequiredService<BirkNext.Api.Services.ExecutionEvidence.ExecutionEvidenceStore>(), sp.GetService<BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider>(),
    sp.GetService<BirkNext.Api.Services.TestData.TestDataCatalog>()));
// Read-only Blob Storage explorer: stores configured per environment under "BlobStorage" (none by default); synthetic local stores in Development only.
builder.Services.Configure<BirkNext.Api.Services.BlobStorage.BlobStorageOptions>(builder.Configuration.GetSection(BirkNext.Api.Services.BlobStorage.BlobStorageOptions.Section));
builder.Services.AddScoped<BirkNext.Api.Services.BlobStorage.BlobExplorerService>();
// Implementation-gap detection: SDD tasks/gates/decisions × source snapshot × recorded executions; evaluated at Project Import, reviewable.
builder.Services.AddScoped<BirkNext.Api.Services.ImplementationGaps.ImplementationGapService>();
// Integration suites: draft-only orchestration over Contract Registry/Testing, Test Data, the journey pack, topology and Security Classification.
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationSuites.Composite.CompositeContextService>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationSuites.IntegrationSuiteService>();
// Authentication of execution runs: the attended Local HTTPS proxy credential or the environment's unattended API service credential (encrypted
// at rest with Data Protection; tokens memory-only). The token client fetches only configured token endpoints, under the contract-source policy.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.ExecutionEvidence.ApiServiceCredentialStore(
    BirkNext.Api.Services.ExecutionEvidence.ApiServiceCredentialStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
// 2026-12-11: the API areas of each Target Environment (sign-in kind, supported or not), next to the API credentials.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.ExecutionEvidence.ApiAreaStore(
    BirkNext.Api.Services.ExecutionEvidence.ApiServiceCredentialStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddHttpClient(BirkNext.Api.Services.ExecutionEvidence.ExecutionCredentialResolver.TokenClientName, client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(BirkNext.Api.Services.ContractAnalysis.ContractSourcePolicy.CreateHandler);
builder.Services.AddSingleton<BirkNext.Api.Services.ExecutionEvidence.ExecutionCredentialResolver>();
// 2026-12-14 (user: «Build common engine»): THE sign-in engine every tool asks for an API credential (Attended / Unattended / Service credential / None).
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(sp.GetRequiredService<BirkNext.Api.Services.ExecutionEvidence.ExecutionCredentialResolver>(),
    sp.GetService<BirkNext.Api.Services.ExecutionEvidence.ApiServiceCredentialStore>(), sp.GetService<BirkNext.Api.Services.LocalHttpsProxy.TransientAuthenticatedApiContextStore>(),
    sp.GetService<BirkNext.Api.Services.SignIn.IUnattendedApiTokens>(), sp.GetService<BirkNext.Api.Services.ApiQuality.IApiEnvironmentSafetyPolicy>()));
builder.Services.AddSingleton<BirkNext.Api.Services.ExecutionEvidence.ExecutionRunService>();
builder.Services.AddHostedService<BirkNext.Api.Services.ExecutionEvidence.ExecutionEvidenceRecoveryService>();
// Contract-Driven Testing: the contract registry (immutable versions) and contract tests, which run through ExecutionRunService above.
builder.Services.AddScoped<BirkNext.Api.Services.ContractTesting.ContractRegistryService>();
builder.Services.AddScoped<BirkNext.Api.Services.ContractTesting.ContractTestService>();
// Automatic contract test data: typed synthetic values from the stored contract, validated, kept in Test Data, approved/pinned only when certain.
builder.Services.AddScoped<BirkNext.Api.Services.ContractTesting.ContractTestDataService>();
// Bulk import from Source Analysis: orchestrates the registry import, test generation and test data above (no logic of its own).
builder.Services.AddScoped<BirkNext.Api.Services.ContractTesting.ContractBulkImportService>();
// Bulk environment/authentication binding for many contracts of one project (preview → approve → apply; nothing sent).
builder.Services.AddScoped<BirkNext.Api.Services.ContractTesting.ContractBulkBindingService>();
// Project-wide contract coverage: an aggregation of the per-contract coverage (no second evidence store).
builder.Services.AddScoped<BirkNext.Api.Services.ContractTesting.ContractProjectCoverageService>();
// Evidence-backed chain suggestions (accepted as Draft chains; never run automatically).
builder.Services.AddScoped<BirkNext.Api.Services.ContractTesting.ContractChainSuggestionService>();
builder.Services.AddScoped<BirkNext.Api.Services.ExecutionEvidence.IExecutionContractValidator, BirkNext.Api.Services.ContractTesting.ContractCallValidator>();
builder.Services.AddScoped<BirkNext.Api.Services.ApiQuality.IStoredContractSource, BirkNext.Api.Services.ContractTesting.StoredContractSource>();
// Resource Stability: provider-based observation of approved components (Podman container stats; .NET runtime counters of BirkNext's own process).
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.Resources.IResourceObservationProvider, BirkNext.Api.Services.PerformanceTests.Resources.PodmanResourceObservationProvider>();
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.Resources.IResourceObservationProvider, BirkNext.Api.Services.PerformanceTests.Resources.DotNetRuntimeSelfObservationProvider>();
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.Resources.ResourceObservationRegistry>();
builder.Services.AddSingleton<BirkNext.Api.Services.PerformanceTests.PerformanceTestExecutionService>();
builder.Services.AddSingleton<IHostedService, BirkNext.Api.Services.PerformanceTests.Resources.PerformanceTestShutdownService>();
builder.Services.AddScoped<BirkNext.Api.Services.PerformanceTests.PerformanceTestStore>();
// Shared read-only access to Source Analysis snapshots for every source-aware review (Source Analysis owns ingestion; reviews own meaning).
builder.Services.AddScoped<BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider>(sp => BirkNext.Api.Services.SourceAnalysis.ReviewSourceEvidenceProvider.FromConfiguration(
    sp.GetRequiredService<BirkNext.Api.Services.Integrations.SourceEvidence.IqrSourceStore>(), sp.GetRequiredService<IConfiguration>()));
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.SourceDiscovery.SourceIntegrationService>();
// Azure Environment Analysis: the person's own interactive sign-in (dedicated Edge profile / device code; MFA and PIM are theirs), token in
// memory only, read-only Azure Resource Manager GETs + predefined Resource Graph queries. Off unless AzureEnvironment:Enabled and a ClientId.
builder.Services.Configure<BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions>(builder.Configuration.GetSection(BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions.SectionName));
// Microsoft sign-in setup saved in System Settings applies while BirkNext runs (no restart): IOptions reads the reloaded section on every access.
builder.Services.AddSingleton<Microsoft.Extensions.Options.IOptions<BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentOptions>, BirkNext.Api.Services.AzureEnvironment.LiveAzureEnvironmentOptions>();
builder.Services.AddSingleton<BirkNext.Api.Services.AzureEnvironment.IAzureTokenBroker, BirkNext.Api.Services.AzureEnvironment.MsalAzureTokenBroker>();
builder.Services.AddSingleton<BirkNext.Api.Services.AzureEnvironment.IAzureSignInBrowser, BirkNext.Api.Services.AzureEnvironment.DedicatedEdgeSignInBrowser>();
builder.Services.AddSingleton<BirkNext.Api.Services.AzureEnvironment.IAzureSignInService, BirkNext.Api.Services.AzureEnvironment.AzureSignInService>();
builder.Services.AddHttpClient<BirkNext.Api.Services.AzureEnvironment.IAzureManagementClient, BirkNext.Api.Services.AzureEnvironment.HttpAzureManagementClient>(client => client.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddScoped<BirkNext.Api.Services.AzureEnvironment.IAzureEnvironmentCollector, BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentCollector>();
builder.Services.AddScoped<BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentSnapshotStore>();
// Git Sources, Git-only (2026-11-19): the person's Git and its credential helper (Git Credential Manager / SSH) connect and authenticate;
// BirkNext keeps no credential and needs no Entra app registration. Remote operations only on explicit actions; never a push.
var gitSettingsDirectory = builder.Configuration["GitSources:SettingsDirectory"] is { Length: > 0 } gitDir ? gitDir : null;
builder.Services.AddSingleton(new BirkNext.Api.Services.GitSources.GitSourceSettingsStore(gitSettingsDirectory));
builder.Services.AddSingleton<BirkNext.Api.Services.GitSources.IGitCli>(sp => new BirkNext.Api.Services.GitSources.GitCli(
    sp.GetService<ILogger<BirkNext.Api.Services.GitSources.GitCli>>(), gitSettingsDirectory is null ? null : System.IO.Path.Combine(gitSettingsDirectory, "git"),
    builder.Configuration["GitSources:GitExecutable"] is { Length: > 0 } gitExe ? gitExe : null));
builder.Services.AddSingleton<BirkNext.Api.Services.GitSources.GitSourcesService>();
// 2026-12-15: the Git Sources link Headless E2E writes tests to (role «Test automation»; recorded only, never cloned or fetched by Git Sources).
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.GitSources.GitTestAutomationLinks(
    sp.GetRequiredService<BirkNext.Api.Services.GitSources.GitSourceSettingsStore>(), sp.GetService<TimeProvider>()));
builder.Services.AddSingleton<BirkNext.Api.Services.GitSources.IGitImportRecorder>(sp => sp.GetRequiredService<BirkNext.Api.Services.GitSources.GitSourcesService>());
builder.Services.AddScoped<BirkNext.Api.Services.AzureEnvironment.IAzureEnvironmentEvidenceProvider>(sp => BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentEvidenceProvider.FromConfiguration(
    sp.GetRequiredService<BirkNext.Api.Services.AzureEnvironment.AzureEnvironmentSnapshotStore>(), sp.GetRequiredService<IConfiguration>()));
// Pipeline Review: delivery-flow interpretation over Source Analysis CI/CD evidence (no YAML parsing here); optional read-only Azure DevOps metadata.
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<BirkNext.Api.Services.PipelineReview.IPipelineMetadataSource, BirkNext.Api.Services.PipelineReview.AzureDevOpsPipelineMetadataSource>(client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddScoped<BirkNext.Api.Services.PipelineReview.IPipelineReviewService, BirkNext.Api.Services.PipelineReview.PipelineReviewService>();
// 2026-12-14: Gateway Review — routes from the stored snapshot, tester-started safe checks (no redirects followed: a 3xx is evidence), runs kept in App_Data.
builder.Services.AddHttpClient(BirkNext.Api.Services.GatewayReview.GatewayReviewService.HttpClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.GatewayReview.GatewayCheckRunStore(
    BirkNext.Api.Services.GatewayReview.GatewayCheckRunStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddScoped<BirkNext.Api.Services.GatewayReview.IGatewayReviewService>(sp => new BirkNext.Api.Services.GatewayReview.GatewayReviewService(
    sp.GetRequiredService<BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider>(), sp.GetRequiredService<BirkNext.Api.Services.GatewayReview.GatewayCheckRunStore>(),
    sp.GetRequiredService<IHttpClientFactory>(), sp.GetService<BirkNext.Api.Services.ExecutionEvidence.ApiAreaStore>(),
    sp.GetService<BirkNext.Api.Services.SignIn.RuntimeSignInEngine>(), sp.GetService<BirkNext.Api.Services.LocalHttpsProxy.TransientAuthenticatedApiContextStore>()));
builder.Services.AddScoped<BirkNext.Api.Services.PipelineReview.DeliveryEvidenceService>();
// 2026-12-14 Resilience overview: one adapter per layer. Messaging comes from Messaging Review (the same review builder and cache entry);
// Gateway is a stub («Not reviewed yet») until Gateway Review is wired: replace the stub registration with the real source then.
builder.Services.AddSingleton<BirkNext.Resilience.IResilienceFactSource, BirkNext.Resilience.HttpResilienceFactSource>();
// 2026-12-14: the Gateway layer comes from Gateway Review (routes, timeouts and health checks from source; the stub is gone).
builder.Services.AddSingleton<BirkNext.Resilience.IResilienceFactSource>(sp =>
    new BirkNext.Api.Services.Resilience.GatewayResilienceFactSource(sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()));
builder.Services.AddSingleton<BirkNext.Resilience.IResilienceFactSource>(sp =>
    new BirkNext.Api.Services.Resilience.MessagingResilienceFactSource(sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()));
// Known gaps 2026-12-14: the Infrastructure layer (health probes, platform timeouts) from Infrastructure Review.
builder.Services.AddSingleton<BirkNext.Resilience.IResilienceFactSource, BirkNext.Api.Services.Resilience.InfrastructureResilienceFactSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Resilience.IResilienceReviewService, BirkNext.Api.Services.Resilience.ResilienceReviewService>();
// 2026-12-14 Story closure check (Change Traceability › Story closure check): read-only Azure DevOps (work item, pull requests, builds after the merge)
// through the shared connection (System Settings › Azure DevOps › Connection, ISourceControlConnections); Pipeline Review and Dependency Review facts through their
// extension points (IClosurePipelineTestFacts, IClosureDependencyFacts, IClosureMessagingFacts, IClosureGatewayFacts) — replace those registrations to add newer facts.
builder.Services.AddHttpClient(BirkNext.Api.Services.StoryClosure.AzureDevOpsStoryClosureSource.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddScoped<BirkNext.Api.Services.StoryClosure.IStoryClosureAdoSource, BirkNext.Api.Services.StoryClosure.AzureDevOpsStoryClosureSource>();
builder.Services.AddScoped<BirkNext.Api.Services.StoryClosure.IClosurePipelineTestFacts, BirkNext.Api.Services.StoryClosure.PipelineReviewClosureTestFacts>();
builder.Services.AddScoped<BirkNext.Api.Services.StoryClosure.IClosureDependencyFacts, BirkNext.Api.Services.StoryClosure.DependencyReviewClosureFacts>();
// Messaging Review's closure hook: «Run Meldinger røyktest in QA» when a story changes a handler, WolverineFx or the Wolverine wrapper library.
builder.Services.AddScoped<BirkNext.Api.Services.StoryClosure.IClosureMessagingFacts, BirkNext.Api.Services.StoryClosure.MessagingReviewClosureFacts>();
// Gateway Review's closure hook (2026-12-14): «Run Proxy røyktest in QA» when a story changes the gateway or a package it uses.
builder.Services.AddScoped<BirkNext.Api.Services.StoryClosure.IClosureGatewayFacts, BirkNext.Api.Services.StoryClosure.GatewayReviewClosureFacts>();
// Infrastructure Review's closure hook (2026-12-14): «Run Infrastruktur røyktest i QA in QA» when a story changes Terraform or other infrastructure files.
builder.Services.AddScoped<BirkNext.Api.Services.StoryClosure.IClosureInfrastructureFacts, BirkNext.Api.Services.StoryClosure.InfrastructureReviewClosureFacts>();
// Infrastructure Review (2026-12-14): Terraform from Source Analysis snapshots vs the Target Environments the page sends; no network.
builder.Services.AddScoped<BirkNext.Api.Services.InfrastructureReview.IInfrastructureReviewService>(sp => new BirkNext.Api.Services.InfrastructureReview.InfrastructureReviewService(
    sp.GetRequiredService<BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider>()));
// Headless E2E (2026-12-14): generator + Git writing with the machine's own git/GCM (no credential in BirkNext), TRX import from a file; no network
// to M2LB, Entra or Azure DevOps' API. The working clone and state live in App_Data/headless-e2e.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore(
    BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton<BirkNext.Api.Services.HeadlessE2E.IHeadlessE2eGit>(sp => new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eGit(
    sp.GetRequiredService<BirkNext.Api.Services.GitSources.IGitCli>().Detect().Path, sp.GetRequiredService<BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore>().HooksFolder));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eRepositoryWriter(sp.GetRequiredService<BirkNext.Api.Services.HeadlessE2E.IHeadlessE2eGit>(),
    sp.GetRequiredService<BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore>(), sp.GetService<TimeProvider>() ?? TimeProvider.System));
builder.Services.AddScoped<BirkNext.Api.Services.HeadlessE2E.ITestflowCaseSource, BirkNext.Api.Services.HeadlessE2E.TestplanTestflowCaseSource>();
builder.Services.AddScoped(sp => new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eService(
    sp.GetRequiredService<BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore>(), sp.GetRequiredService<BirkNext.Api.Services.HeadlessE2E.HeadlessE2eRepositoryWriter>(),
    sp.GetRequiredService<BirkNext.Api.Services.TestData.AuthoredTestDataStore>(),
    () => sp.GetRequiredService<BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginService>().View().TestIdentity,
    () => BirkNext.Api.Services.HeadlessE2E.HeadlessE2eGitInstallation.Of(sp.GetRequiredService<BirkNext.Api.Services.GitSources.IGitCli>().Detect()),
    sp.GetService<TimeProvider>() ?? TimeProvider.System, sp.GetService<BirkNext.Api.Services.LocalHttpsProxy.SavedCallStore>(),
    () => BirkNext.Api.Services.HeadlessE2E.HeadlessE2eAltinnFacts.Of(sp.GetRequiredService<BirkNext.Api.Services.AltinnTesting.AltinnTestingOptions>()),
    // Phase 3: the newest Source Analysis snapshot that holds a GraphQL schema or OpenAPI (the imported M2LB source).
    async ct => (await sp.GetRequiredService<BirkNext.Api.Services.Integrations.SourceEvidence.IqrSourceStore>().ListSourceAnalysisAsync(20, ct))
        .FirstOrDefault(s => s.EvidenceDomains?.Contracts.Contracts.Any(c => c.Type is BirkNext.SourceDomains.SourceContractType.GraphQlSchema or BirkNext.SourceDomains.SourceContractType.OpenApi) == true),
    new BirkNext.Api.Services.HeadlessE2E.HeadlessE2eDotnetCompiler(System.IO.Path.Combine(sp.GetRequiredService<BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore>().Folder, "compile")),
    // 2026-12-15: the repository and target branch come from the Git Sources link with the role «Test automation» (moved there once).
    sp.GetRequiredService<BirkNext.Api.Services.GitSources.GitTestAutomationLinks>()));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.StoryClosure.StoryClosureDecisionStore(
    BirkNext.Api.Services.StoryClosure.StoryClosureDecisionStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddScoped<BirkNext.Api.Services.StoryClosure.StoryClosureService>();
// Messaging Review (2026-12-14): asynchronous messaging from Source Analysis snapshots; stand-in checks in-process only (never QA or a real broker).
builder.Services.AddScoped<BirkNext.Api.Services.MessagingReview.IMessagingReviewService>(sp => new BirkNext.Api.Services.MessagingReview.MessagingReviewService(
    sp.GetRequiredService<BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider>(), sp.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(), sp.GetService<TimeProvider>()));
// Code Risk Review (formerly AI-Generated Code Review): deterministic rules over Source Analysis snapshots (shared source-evidence provider; no upload, no model).
builder.Services.AddScoped<BirkNext.Api.Services.SourceAnalysis.SourceRepositoryAssociationService>();
builder.Services.AddScoped<BirkNext.Api.Services.AiCodeReview.IAiCodeReviewService, BirkNext.Api.Services.AiCodeReview.AiCodeReviewService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestCoverage.ITestCoverageReviewService, BirkNext.Api.Services.TestCoverage.TestCoverageReviewService>();
builder.Services.AddScoped<BirkNext.Api.Services.ManualReview.ManualReviewDecisionStore>();
// Active Event Testing: one generic lifecycle and runner for every scenario provider; the only Event Hub SEND path. Off unless
// ActiveEventTesting:Enabled; backend-owned trusted DEV/QA environments (TargetEnvironments:Trusted) and enrolled destinations only;
// instance identity only. Providers are compiled extensions registered here; they cannot weaken any core check.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.ActiveEventTesting.ActiveEventPolicy(BirkNext.Api.Services.ActiveEventTesting.ActiveEventOptions.From(sp.GetRequiredService<IConfiguration>())));
// 2026-12-06: configured trust first, then Local Tester trust (loopback-only Local Tester Mode, switch in System Settings, Local/DEV by default).
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.LocalTesterTrust>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.ITrustedExecutionEnvironmentRegistry>(sp =>
    new BirkNext.Api.Services.ActiveEventTesting.CompositeTrustedExecutionEnvironmentRegistry(
        BirkNext.Api.Services.ActiveEventTesting.TrustedExecutionEnvironmentRegistry.From(sp.GetRequiredService<IConfiguration>()),
        sp.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.LocalTesterTrust>()));
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.IEventHubTestProducerFactory, BirkNext.Api.Services.ActiveEventTesting.AzureEventHubTestProducerFactory>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.IEventHubTestSender, BirkNext.Api.Services.ActiveEventTesting.AzureEventHubTestSender>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.IActiveEventTransportProvider, BirkNext.Api.Services.ActiveEventTesting.EventHubActiveEventTransportProvider>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.IActiveEventTransportRegistry, BirkNext.Api.Services.ActiveEventTesting.ActiveEventTransportRegistry>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.IActiveEventContinuityProvider, BirkNext.Api.Services.ActiveEventTesting.Observation.EventHubCheckpointContinuityProvider>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.IActiveEventConsumerActivityProvider, BirkNext.Api.Services.ActiveEventTesting.Observation.TelemetryConsumerActivityProvider>();
// No IActiveEventDownstreamVerifier is registered: no domain has a trustworthy read contract yet, so downstream results stay Not verified.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.ActiveEventTesting.ActiveEventExecutionRunner(
    sp.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.IActiveEventTransportRegistry>(),
    sp.GetServices<BirkNext.Api.Services.ActiveEventTesting.IActiveEventConsumerActivityProvider>(),
    sp.GetServices<BirkNext.Api.Services.ActiveEventTesting.IActiveEventContinuityProvider>(),
    sp.GetServices<BirkNext.Api.Services.ActiveEventTesting.IActiveEventDownstreamVerifier>(),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.ActiveEventPolicy>().Options.MaxEventsPerRun));
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.IActiveEventSyntheticIdentityReservation, BirkNext.Api.Services.ActiveEventTesting.SyntheticIdentityReservation>();
builder.Services.AddScoped<BirkNext.Api.Services.ActiveEventTesting.IActiveEventScenarioProvider, BirkNext.Api.Services.ActiveEventTesting.Providers.M2lbPerson.M2lbPersonScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ActiveEventTesting.IActiveEventScenarioProvider, BirkNext.Api.Services.ActiveEventTesting.Providers.SkoleNaervaer.SkoleNaervaerScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.ActiveEventTesting.IActiveEventScenarioRegistry, BirkNext.Api.Services.ActiveEventTesting.ActiveEventScenarioRegistry>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.ActiveEventRunStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveEventTesting.ActiveEventRunCoordinator>();
builder.Services.AddScoped<BirkNext.Api.Services.ActiveEventTesting.IActiveEventLifecycleService, BirkNext.Api.Services.ActiveEventTesting.ActiveEventLifecycleService>();
// Integration journeys: generic multi-boundary journeys (runner, readiness, history) with compiled domain packs. Packs reuse the IQR catalog,
// trusted environments, Source Analysis and Active Event readiness; no step executor or observer is registered yet, so no journey can run.
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationJourneys.IIntegrationJourneyPack, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerJourneyPack>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerDefaultSetup>();
// 2026-12-09 (user: «We should have shared seed engine»): every kind of seeded content behind one engine (api/seeds) with the same rule and actions.
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.TestplanSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.TestDataSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.ProjectSourcesSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.ClassificationSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.IntegrationCatalogSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.SkoleNaervaerSetupSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.TestplanTemplateSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.SystemGuideSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.UnattendedLoginSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.ApiAreaSeedSource>();
// 2026-12-11: System Settings → Logging — saved log levels (App_Data/logging) and their seed (Information; Debug for the unattended login).
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.LiveLogging.LoggingSettingsStore(
    BirkNext.Api.Services.LiveLogging.LoggingSettingsStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.LoggingSeedSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.ISeedSource, BirkNext.Api.Services.Seeding.HeadlessE2eFlowSeedSource>(sp =>
    new BirkNext.Api.Services.Seeding.HeadlessE2eFlowSeedSource(sp.GetRequiredService<BirkNext.Api.Services.HeadlessE2E.HeadlessE2eStore>(), sp.GetService<TimeProvider>()));
builder.Services.AddScoped<BirkNext.Api.Services.Seeding.SeedEngine>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerDryRunner>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerLocalPeriodLock(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("skolenaervaer-local-period-lock"), sp.GetRequiredService<IHostEnvironment>()));
// System Understanding: curated, versioned guides of a system under test (one generic service; each guide is a catalog entry with its seed).
builder.Services.AddSingleton(new BirkNext.Api.Services.SystemUnderstanding.SystemGuideCatalogEntry("skolenaervaer", "SystemGuide.skolenaervaer.guide.json", BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerJourneyPack.Id));
builder.Services.AddScoped<BirkNext.Api.Services.SystemUnderstanding.SystemGuideService>();
builder.Services.AddScoped<BirkNext.Api.Services.SystemUnderstanding.SystemGuideGenerationService>();
builder.Services.AddHostedService<BirkNext.Api.Services.SystemUnderstanding.SystemGuideGenerationWorker>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService>();
// User story grouping and US → FR review decisions (2026-11-24): user-owned metadata beside the plans, never source facts.
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.StoryGroupingService>();
// Translation of test-case text (System Settings → Translation; default the embedded offline translator packaged with BirkNext, English →
// Norwegian bokmål, CPU only, no internet). The translator is resolved from the current settings on every request: a change applies without a
// restart. The offline engine owns its helper process and stops it when BirkNext stops (disposed with the container).
builder.Services.AddSingleton<BirkNext.Api.Services.TestPlanning.OfflineTranslation.OfflineTranslationEngine>();
// Loads the offline translator in the background after start, so the first translation does not wait for it (ManualTesting:Translation:WarmUpOffline).
builder.Services.AddHostedService<BirkNext.Api.Services.TestPlanning.OfflineTranslation.OfflineTranslationWarmup>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.TranslationSettingsStore(
    BirkNext.Api.Services.TestPlanning.TranslationSettingsStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>()), sp.GetRequiredService<IConfiguration>(),
    // The tester package (native runners, no Podman) cannot run LibreTranslate: its default is the packaged offline translator.
    canManageLibreTranslate: !BirkNext.Api.Services.PerformanceTests.PerformanceTestOptions.From(sp.GetRequiredService<IConfiguration>()).UsesNativeRunner));
builder.Services.AddSingleton<BirkNext.Api.Services.TestPlanning.TestCaseTranslatorResolver>();
// System Settings → Manuell testing → Testoversikt: which dashboard parts are shown (installation-wide, App_Data; never touches test data).
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.UserStoryStatusService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.UserStoryStatusHistory>();
builder.Services.AddScoped<BirkNext.Api.Services.FindingDecisions.FindingDecisionStore>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.TestPlanTemplateStore(
    BirkNext.Api.Services.TestPlanning.ManualTestingDashboardSettingsStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
// 2026-12-06: success criteria and document sections of each project's latest import, which testplans follow for changes (App_Data).
// 2026-12-06: Change Review — the document versions a reader accepted as reviewed.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.ChangeReviewStore(
    BirkNext.Api.Services.TestPlanning.ChangeReviewStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
// 2026-12-06: the DPIA and risk documents of each project's latest import (DPIA explorer).
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.GraphQlExposureSourceStore(
    BirkNext.Api.Services.TestPlanning.GraphQlExposureSourceStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.DpiaSourceStore(
    BirkNext.Api.Services.TestPlanning.DpiaSourceStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.SourcePassageStore(
    BirkNext.Api.Services.TestPlanning.SourcePassageStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.ScenarioClassificationStore(
    BirkNext.Api.Services.TestPlanning.ScenarioClassificationStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>()),
    builder.Configuration.GetValue("ManualTesting:Classification:DefaultEnabled", true)));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.ManualTestingDashboardSettingsStore(
    BirkNext.Api.Services.TestPlanning.ManualTestingDashboardSettingsStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
// 2026-12-04: System Settings → Maintenance is off by default (Feature Visibility), confirmed with MAINTENANCE, and switches itself off.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.LocalDataReset.MaintenanceAccess(sp.GetRequiredService<IConfiguration>(),
    sp.GetRequiredService<IHostEnvironment>(), BirkNext.Api.Services.LocalDataReset.MaintenanceAccess.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
// 2026-12-04: the shared folder protected test plans are written to on save (System Settings → Test Planning; default I:\Direktoratet\LU\M2LB).
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestPlanning.ProtectedPlanSharing(
    BirkNext.Api.Services.TestPlanning.ProtectedPlanSharing.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>()),
    sp.GetRequiredService<IConfiguration>()[BirkNext.Api.Services.TestPlanning.ProtectedPlanSharing.DefaultFolderSetting]));
// 2026-12-09: Project Sources — each project's sources and the folder of their ZIP files (seeded M2LB: I:\Direktoratet\LU\M2LB\Test-packages); read only.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.ProjectSources.ProjectSourcesStore(
    BirkNext.Api.Services.ProjectSources.ProjectSourcesStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton<BirkNext.Api.Services.TestPlanning.LibreTranslateServiceManager>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.IScenarioReviewSource>(sp => sp.GetRequiredService<BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService>());
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.RequirementCoverageService>();
// Project-scoped test scenario discovery for Test Plan Suggestions: one provider per registered analyzer (specification, guide, UI source, contracts,
// integration journeys, existing tests); the last result per project is kept in memory so navigation never re-runs the analyzers.
builder.Services.AddSingleton<BirkNext.Api.Services.TestPlanning.ScenarioDiscoveryCache>();
// The cache's durable copy: the last discovery per project survives an API restart (read back on demand, never re-run).
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ScenarioDiscoveryStore>();
// Manual test execution: Azure DevOps Test Plans is the default; «Testgjennomføring i BirkNext» is optional (2026-11-25, ManualExecution:BirkNextEnabled,
// default false). The service is always registered so recorded history stays readable; the controller refuses to record while it is off.
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ManualTestRunService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.PlanAttachmentService>();
// V4 round 9: authoritative environment → application → source version bindings; execution writes are validated against them.
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.TestEnvironmentBindingService>();
// Plan & prepare → Export to Azure DevOps: offline XLSX/CSV import files from saved test cases (no Azure DevOps connection).
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.AdoTestPlanExportService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.AdoTestPlanSettingsService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.AdoTestPlanTransferService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.AdoTestResultsService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.SpecificationScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.TestSpecificationScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.SystemGuideScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.UiSourceScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.ApiContractScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.IntegrationJourneyScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.ExistingTestScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ITestScenarioCandidateProvider, BirkNext.Api.Services.TestPlanning.DeveloperIntegrationTestScenarioProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.ScenarioSourceBasisResolver>();
builder.Services.AddScoped<BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryService>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationJourneys.IIntegrationJourneyPackRegistry, BirkNext.Api.Services.IntegrationJourneys.IntegrationJourneyPackRegistry>();
// Project-declared Integration Journeys (name + ordered component chain; design metadata only): Test Coverage association candidates, Scope Registry Journey members.
// Project-declared Integration Journeys: their own schema (integration_journeys); append-only revisions per project. The earlier JSON file is
// imported once per start (idempotent, read only — never changed or deleted); the report is kept in memory.
builder.Services.AddDbContext<BirkNext.Api.Data.IntegrationJourneys.IntegrationJourneysDbContext>(options =>
    BirkNext.Api.Data.IntegrationJourneys.IntegrationJourneysDbContext.Configure(options, databaseConnectionString));
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationJourneys.DeclaredIntegrationJourneyStore>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationJourneys.JourneyRequirementLinkStore>();
builder.Services.AddScoped<BirkNext.Api.Services.TechnicalHistory.TechnicalHistoryService>();
builder.Services.AddScoped<BirkNext.Api.Services.Specifications.SpecificationCatalogService>();
// Specification format routing (2026-11-27): one authoritative per-application format (default Spec Kit) and one router; OpenSpec is a separate route.
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.Specifications.SpecificationFormatSettingsStore(
    BirkNext.Api.Services.Specifications.SpecificationFormatSettingsStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.Specifications.OpenSpec.OpenSpecSourceModelStore(
    BirkNext.Api.Services.Specifications.OpenSpec.OpenSpecSourceModelStore.DefaultDirectory(sp.GetRequiredService<IHostEnvironment>())));
builder.Services.AddScoped<BirkNext.Api.Services.Specifications.OpenSpecProcessingRoute>();
builder.Services.AddScoped<BirkNext.Api.Services.Specifications.SpecificationProcessingRouter>();
builder.Services.AddScoped<BirkNext.Api.Services.Specifications.OpenSpec.OpenSpecStatusService>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationJourneys.DeclaredIntegrationJourneyLegacyImport>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.DeclaredIntegrationJourneyMigrationReports>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.IntegrationJourneys.IntegrationJourneyRunner(
    sp.GetServices<BirkNext.Api.Services.IntegrationJourneys.IJourneyStepExecutor>(), sp.GetServices<BirkNext.Api.Services.IntegrationJourneys.IJourneyStepObserver>(), TimeProvider.System));
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.IntegrationJourneyRunStore>();
// Integration Topology: one canonical view of components, interfaces and connections, merged from Target Environment, Source Analysis, the
// integration catalog, Altinn metadata, explicit OpenAPI discovery and supplied runtime observations. Rebuilt on every read; nothing stored.
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProfile, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerTopologyProfile>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.ProfileTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.CanonicalAliasTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.TargetEnvironmentTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.SourceArchitectureTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.AltinnTesting.AltinnTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.IntegrationCatalogTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.OpenApiTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.CrossSourceTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.ITopologyProvider, BirkNext.Api.Services.IntegrationTopology.ObservationTopologyProvider>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationTopology.IntegrationTopologyService>();
builder.Services.AddHttpClient(BirkNext.Api.Services.IntegrationTopology.OpenApiTopologyProvider.ClientName, client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

// Test Data: a general typed catalog (values, payloads, files, entity references, expected results, data sets) fed by providers. Sensitive
// values stay in the backend; consumers resolve role requirements against it (selection only, never generation).
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataProvider>(sp => new BirkNext.Api.Services.TestData.ConfiguredTestDataProvider(
    sp.GetRequiredService<IConfiguration>().GetSection(BirkNext.Api.Services.TestData.TestDataOptions.Section).Get<BirkNext.Api.Services.TestData.TestDataOptions>()
        ?? new BirkNext.Api.Services.TestData.TestDataOptions(), sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath));
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataProvider, BirkNext.Api.Services.AltinnTesting.AltinnTestDataProvider>();
// Canonical payload fixtures (a Test Pack's declared baseline XML) are kept by Test Data itself, outside workspaces and the database.
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.CanonicalFixtureStore>();
// Schema Studio fixtures explicitly registered for reuse, read from the saved-XML workspace artifacts (read-only, per call); canonical fixtures from
// the canonical store (one still found only in a workspace artifact is adopted into it, deterministically, once).
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataProvider>(sp =>
{
    IReadOnlyList<string> Workspace()
    {
        using var scope = sp.GetRequiredService<IServiceScopeFactory>().CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().SavedWorkspaceArtifacts.AsNoTracking()
            .Where(artifact => artifact.ArtifactType == BirkNext.Api.Models.ArtifactType.SchemaStudioGeneratedXml).Select(artifact => artifact.Content).ToList();
    }
    var canonical = sp.GetRequiredService<BirkNext.Api.Services.TestData.CanonicalFixtureStore>();
    var fixtures = sp.GetServices<BirkNext.Api.Services.TestData.ITestDataCanonicalFixtures>().SelectMany(f => f.Fixtures).ToList();
    return new BirkNext.Api.Services.TestData.SchemaStudioTestDataProvider(Workspace, () =>
    {
        canonical.Adopt(Workspace(), fixtures);
        return canonical.Document();
    });
});
// Test Data registry: registered asset metadata, lifecycle decisions, consumer requirements and usage references (workstation-local JSON, no values).
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.TestDataRegistryStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataProvider>(sp => new BirkNext.Api.Services.TestData.RegisteredTestDataProvider(sp.GetRequiredService<BirkNext.Api.Services.TestData.TestDataRegistryStore>()));
// Added data (Test Data → Add data): typed synthetic resources with append-only versions (authored.json next to the registry), one more provider
// of the same catalog — approval, deprecation, matching and Delete/Reset go through the existing Test Data paths.
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.AuthoredTestDataStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataProvider>(sp => new BirkNext.Api.Services.TestData.AuthoredTestDataProvider(sp.GetRequiredService<BirkNext.Api.Services.TestData.AuthoredTestDataStore>()));
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.AuthoredTestDataSeeds>();
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataAssetEditor>(sp => new BirkNext.Api.Services.TestData.AuthoredTestDataEditor(sp.GetRequiredService<BirkNext.Api.Services.TestData.AuthoredTestDataStore>(),
    sp.GetRequiredService<BirkNext.Api.Services.TestData.AuthoredTestDataSeeds>()));
builder.Services.AddScoped(sp => new BirkNext.Api.Services.TestData.TestDataResourceService(sp.GetRequiredService<BirkNext.Api.Services.TestData.AuthoredTestDataStore>(),
    sp.GetRequiredService<BirkNext.Api.Services.TestData.TestDataCatalog>(), sp.GetService<BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider>()));
// Canonical fixtures Test Packs declare (protected by stable asset id once they resolve to exactly one registered fixture).
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataCanonicalFixtures, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerCanonicalFixtures>();
// Consumers that declare the Test Data they consume: their requirements and deterministic bindings are persisted (usage by stable asset id).
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataConsumerDeclarations, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerTestDataConsumers>();
// Immutable TestDataAssetIds (identities.json): assigned once, alias history kept, legacy alias-derived ids still resolve.
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.TestDataIdentityStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.TestDataSchemaAssociationStore>();
// Performance / Critical E2E references: alias-only references are migrated to stable ids once (never guessed for reused aliases).
builder.Services.AddScoped<BirkNext.Api.Services.TestDataConsumers.TestDataConsumerReferenceMigration>();
builder.Services.AddHostedService<BirkNext.Api.Services.TestDataConsumers.TestDataConsumerReferenceMigrationHostedService>();
// Contract identity: legacy contracts get their Source Analysis project (or a review state); never merged or deleted.
builder.Services.AddHostedService<BirkNext.Api.Services.ContractTesting.ContractIdentityBackfillHostedService>();
builder.Services.AddSingleton(sp => new BirkNext.Api.Services.TestData.TestDataCatalog(sp.GetServices<BirkNext.Api.Services.TestData.ITestDataProvider>(), null,
    sp.GetRequiredService<BirkNext.Api.Services.TestData.TestDataRegistryStore>(), sp.GetServices<BirkNext.Api.Services.TestData.ITestDataCanonicalFixtures>(),
    sp.GetRequiredService<BirkNext.Api.Services.TestData.TestDataIdentityStore>()));
builder.Services.AddScoped<BirkNext.Api.Services.TestData.TestDataCatalogService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestData.SourceAnalysisTestDataSchemaSource>();
// Schema evidence: stored Source Analysis snapshots first (verified), then explicit server-side associations (explicit reference).
builder.Services.AddScoped<BirkNext.Api.Services.TestData.ITestDataSchemaSource, BirkNext.Api.Services.TestData.CompositeTestDataSchemaSource>();
builder.Services.AddScoped<BirkNext.Api.Services.TestData.TestDataSchemaValidationService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestData.TestDataCandidateService>();
builder.Services.AddScoped<BirkNext.Api.Services.TestData.TestDataLifecycleService>();
builder.Services.AddSingleton<BirkNext.Api.Services.TestData.ITestDataAssetEditor, BirkNext.Api.Services.AltinnTesting.AltinnTestDataEditor>();
builder.Services.AddScoped<BirkNext.Api.Services.TestData.ITestDataReferenceSource, BirkNext.Api.Services.PerformanceTests.PerformanceTestDataReferences>();
builder.Services.AddScoped<BirkNext.Api.Services.TestData.ITestDataReferenceSource, BirkNext.Api.Services.CriticalE2E.CriticalE2ETestDataReferences>();
builder.Services.AddScoped<BirkNext.Api.Services.TestData.ITestDataReferenceSource, BirkNext.Api.Services.ExternalIntegrations.ConnectedSystemTestDataReferences>();
builder.Services.AddScoped<BirkNext.Api.Services.ExternalIntegrations.ConnectedSystemTestDataService>();
builder.Services.AddScoped<BirkNext.Api.Services.ExternalIntegrations.ConnectedSystemTestDataBindingReader>();

// Altinn app testing (Skolenærvær Rapportmottak): TT02 App API steps executed by the shared journey runner after the tester's own
// ID-porten TEST sign-in. One named client, request guard on every call, no redirects; tokens in process memory only.
// Test Data's built-in Skolenærvær default reporter and child are added once here (fill-if-absent; configuration and session entries win).
// A tester's edits of those protected defaults (Test Data → Edit) are applied on top; Maintenance reset preserves them.
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.ProtectedTestDataDefaultsStore>();
builder.Services.AddSingleton(sp => sp.GetRequiredService<BirkNext.Api.Services.AltinnTesting.ProtectedTestDataDefaultsStore>().Overlay(
    BirkNext.Api.Services.AltinnTesting.SkoleNaervaerTestIdentityDefaults.Apply(
    sp.GetRequiredService<IConfiguration>().GetSection(BirkNext.Api.Services.AltinnTesting.AltinnTestingOptions.Section)
    .Get<BirkNext.Api.Services.AltinnTesting.AltinnTestingOptions>() ?? new BirkNext.Api.Services.AltinnTesting.AltinnTestingOptions())));
// Target Environment → Connected Systems → Altinn: saved non-secret settings (database + in-memory cache for the policy) and session-only values (memory).
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.AltinnEnvironmentSettingsCache>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.AltinnSessionStore>();
builder.Services.AddScoped<BirkNext.Api.Services.AltinnTesting.AltinnEnvironmentSettingsStore>();
// 2026-12-11: one owner for the Altinn values (Connected Systems → Altinn); copies older message-flow values into empty fields at startup.
builder.Services.AddScoped<BirkNext.Api.Services.AltinnTesting.AltinnSettingsOwnerMigration>();
builder.Services.AddScoped<BirkNext.Api.Services.AltinnTesting.AltinnEnvironmentService>();
// Target Environment → Connected Systems: provider handlers (Altinn dedicated, every other provider generic), the generic setup package
// pipeline (export → preflight → apply) and the Setup Library.
builder.Services.AddScoped<BirkNext.Api.Services.ExternalIntegrations.IExternalProviderHandler, BirkNext.Api.Services.ExternalIntegrations.AltinnProviderHandler>();
builder.Services.AddScoped<BirkNext.Api.Services.ExternalIntegrations.ExternalIntegrationService>();
builder.Services.AddScoped<BirkNext.Api.Services.ExternalIntegrations.EnvironmentSetupService>();
builder.Services.AddScoped<BirkNext.Api.Services.ExternalIntegrations.SetupLibraryService>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.AltinnTestingPolicy>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.AltinnTestSessionCache>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.IAltinnTestTokens>(sp => sp.GetRequiredService<BirkNext.Api.Services.AltinnTesting.AltinnTestSessionCache>());
builder.Services.AddTransient<BirkNext.Api.Services.AltinnTesting.AltinnTestingRequestGuard>();
builder.Services.AddHttpClient(BirkNext.Api.Services.AltinnTesting.AltinnTestingRequestGuard.ClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
    .AddHttpMessageHandler<BirkNext.Api.Services.AltinnTesting.AltinnTestingRequestGuard>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.AltinnAppApiClient>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.IAltinnFormBinding, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerAltinnForm>();
builder.Services.AddScoped<BirkNext.Api.Services.AltinnTesting.AltinnAppContractService>();
builder.Services.AddScoped<BirkNext.Api.Services.AltinnTesting.IdPortenTestSignIn>();
// Reporter authentication for Altinn runs: unattended synthetic TestID reporters (ID-porten TEST headless login, the default) and the
// tester's interactive TestID sign-in (fallback). One authenticator; the executor and the Storage observer consume a token, never a browser.
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.IAltinnTestAuthenticationProvider, BirkNext.Api.Services.AltinnTesting.InteractiveIdPortenTestAuthentication>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.IAltinnTestAuthenticationProvider, BirkNext.Api.Services.AltinnTesting.UnattendedIdPortenTestAuthentication>();
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.AltinnTestAuthenticator>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.IJourneyStepExecutor, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerAltinnExecutor>();
// Read-only Altinn instance evidence: Altinn Storage GET (no side effect), observed — never executed — by the shared journey runner.
builder.Services.AddSingleton<BirkNext.Api.Services.AltinnTesting.AltinnStorageInstanceReader>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.IJourneyStepObserver, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerAltinnInstanceObserver>();
// Message verification (read-only): one observer over BirkNext's run history and approved MM / Skoletjenesten telemetry.
// 2026-12-12: Log Analytics unless BirkNext:LocalMessageTelemetryFile names a file AND Local Tester Mode is active; then a labelled local stand-in
// (synthetic events for the isolated workflow stack, never presented as Azure telemetry).
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.LogAnalyticsSkoleNaervaerMessageTelemetry>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.ISkoleNaervaerMessageTelemetry>(sp =>
    new BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SelectingSkoleNaervaerMessageTelemetry(
        sp.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.LocalTrustedExecution>(), sp.GetRequiredService<IConfiguration>(),
        sp.GetRequiredService<BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.LogAnalyticsSkoleNaervaerMessageTelemetry>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerMessageEvidence>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.IJourneyStepObserver, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerMessageVerificationObserver>();
builder.Services.AddSingleton<BirkNext.Api.Services.IntegrationJourneys.IntegrationJourneyRunGate>();
builder.Services.AddScoped<BirkNext.Api.Services.IntegrationJourneys.IIntegrationJourneyService, BirkNext.Api.Services.IntegrationJourneys.IntegrationJourneyService>();
// Legacy (read-only): history of runs recorded by the retired Active CDC runner.
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveCdcTests.ActiveCdcRunStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.ActiveCdcTests.LegacyActiveCdcHistory>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.IntegrationMappingEvidenceService>();
// Application messaging (Wolverine) evidence: syntax-only analysis of uploaded source + read-only handler telemetry (Azure-gated).
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.ApplicationMessaging.IApplicationMessagingStore, BirkNext.Api.Services.Integrations.ApplicationMessaging.ApplicationMessagingStore>();
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.ApplicationMessaging.IApplicationMessagingTelemetrySource, BirkNext.Api.Services.Integrations.ApplicationMessaging.LogAnalyticsApplicationMessagingSource>();
// Service Bus transport evidence: read-only Azure Resource Manager GETs (Azure-gated); never the data plane.
builder.Services.AddHttpClient<BirkNext.Api.Services.Integrations.ServiceBus.IServiceBusMetadataSource, BirkNext.Api.Services.Integrations.ServiceBus.ArmServiceBusMetadataSource>(client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
// Azure Monitor metrics of the namespace: read-only, same instance-level Azure gate and credential as the Resource Manager metadata.
builder.Services.AddSingleton<BirkNext.Api.Services.Integrations.ServiceBus.IServiceBusMetricsSource, BirkNext.Api.Services.Integrations.ServiceBus.AzureMonitorServiceBusMetricsSource>();
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.ServiceBus.ServiceBusEvidenceService>();
// SCIM identity provisioning evidence: source analysis + safe GET-only runtime checks (never a user write, list or publish; no redirects followed).
builder.Services.AddHttpClient<BirkNext.Api.Services.Integrations.Scim.IScimRuntimeProbe, BirkNext.Api.Services.Integrations.Scim.HttpScimRuntimeProbe>(client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<BirkNext.Api.Services.Integrations.Scim.IScimEvidenceService, BirkNext.Api.Services.Integrations.Scim.ScimEvidenceService>();
// Security Classification / Gradert tilgang review: source analysis + fixed safe GraphQL queries for configured synthetic test children only.
builder.Services.AddHttpClient<BirkNext.Api.Services.SecurityClassification.IClassificationLiveProbe, BirkNext.Api.Services.SecurityClassification.GraphQlClassificationProbe>(client => client.Timeout = TimeSpan.FromSeconds(15))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
// The temporary security test context lives in process memory only (lost on restart, never in the database).
builder.Services.AddSingleton<BirkNext.Api.Services.SecurityClassification.ClassificationTestContextStore>();
builder.Services.AddScoped<BirkNext.Api.Services.SecurityClassification.IClassificationReviewService>(sp => new BirkNext.Api.Services.SecurityClassification.ClassificationReviewService(
    sp.GetRequiredService<BirkNext.Api.Data.AppDbContext>(), sp.GetRequiredService<BirkNext.Api.Services.SecurityClassification.IClassificationLiveProbe>(),
    sp.GetRequiredService<BirkNext.Api.Services.SecurityClassification.ClassificationTestContextStore>(), sp.GetRequiredService<ILogger<BirkNext.Api.Services.SecurityClassification.ClassificationReviewService>>(),
    sp.GetService<IHttpContextAccessor>()?.HttpContext?.User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "local",
    sp.GetRequiredService<BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider>()));
// Security Classification as a shared capability: consumers (M01, Skolenærvær …) read one assessment of the same stored evidence.
builder.Services.AddSingleton<BirkNext.Api.Services.SecurityClassification.ISecurityClassificationConsumer, BirkNext.Api.Services.SecurityClassification.M01SecurityClassificationConsumer>();
builder.Services.AddSingleton<BirkNext.Api.Services.SecurityClassification.ISecurityClassificationConsumer, BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerSecurityConsumer>();
builder.Services.AddScoped<BirkNext.Api.Services.SecurityClassification.SecurityClassificationConsumerService>();
// Dependency / supply-chain review (Renovate policy): offline, read-only analysis of Source Analysis snapshots, inventories and SBOMs.
builder.Services.AddScoped<BirkNext.Api.Services.DependencyReview.IDependencyReviewService, BirkNext.Api.Services.DependencyReview.DependencyReviewService>();
builder.Services.AddScoped<BirkNext.Api.Services.DependencyReview.IDependencyReviewSourceScopeService, BirkNext.Api.Services.DependencyReview.DependencyReviewSourceScopeService>();
// Dependency health over stored inventories (no source upload): nuget.org registry metadata (GET only) and OSV advisories, bounded and cached;
// Renovate runtime from the existing Azure DevOps options (GET only, Not configured otherwise); deployed Blazor boot-manifest evidence.
builder.Services.Configure<BirkNext.Api.Services.DependencyReview.DependencyHealthOptions>(builder.Configuration.GetSection(BirkNext.Api.Services.DependencyReview.DependencyHealthOptions.SectionName));
builder.Services.AddSingleton<BirkNext.Api.Services.DependencyReview.DependencyEvidenceCache>();
builder.Services.AddHttpClient<BirkNext.Api.Services.DependencyReview.PackageInfoService>(client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient<BirkNext.Api.Services.DependencyReview.IPackageRegistryProvider, BirkNext.Api.Services.DependencyReview.NuGetRegistryProvider>(client => client.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All, MaxConnectionsPerServer = 8 });
builder.Services.AddHttpClient<BirkNext.Api.Services.DependencyReview.IAdvisoryProvider, BirkNext.Api.Services.DependencyReview.OsvAdvisoryProvider>(client => client.Timeout = TimeSpan.FromSeconds(60))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All, MaxConnectionsPerServer = 4 });
builder.Services.AddHttpClient<BirkNext.Api.Services.DependencyReview.IDependencyAutomationSource, BirkNext.Api.Services.DependencyReview.AzureDevOpsRenovateAutomationSource>(client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<BirkNext.Api.Services.DependencyReview.IDeployedDependencySource, BirkNext.Api.Services.DependencyReview.BlazorDeploymentEvidenceSource>(client => client.Timeout = TimeSpan.FromSeconds(20))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All });
builder.Services.AddScoped<BirkNext.Api.Services.DependencyReview.IDependencyHealthService, BirkNext.Api.Services.DependencyReview.DependencyHealthService>();
builder.Services.AddScoped<BirkNext.Api.Services.DependencyReview.DependencyEvidenceProviderRegistry>();
builder.Services.AddScoped<BirkNext.Api.Services.SchemaEvidence.ContractEvidenceService>();

// Contract Analysis - Messaging/EventHub (Phase 5)
builder.Services.AddScoped<IAssemblyMetadataInspector, AssemblyMetadataInspector>();

builder.Services.AddHttpClient("Anthropic", client =>
{
    client.DefaultRequestHeaders.Add("x-api-key", builder.Configuration["Anthropic:ApiKey"] ?? string.Empty);
    client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services
    .AddGraphQLServer()
    .AddQueryType<Query>()
    .AddMutationType<Mutation>()
    .AddType<ScenarioObjectType>()
    .AddType<CreateScenarioResultType>()
    .AddType<DeleteScenarioPayloadObjectType>()
    .AddType<ReviewedCandidateObjectType>()
    .AddType<CandidateLinkObjectType>()
    .AddType<QaDeltaReviewObjectType>()
    .AddType<TraceLinkObjectType>()
    .AddType<TraceLinkWithTestObjectType>()
    .AddType<TraceabilityMatrixRowObjectType>()
    .AddType<CoverageSummaryObjectType>()
    .AddType<ImpactedTestObjectType>()
    .AddType<RegressionItemObjectType>()
    .AddType<RequirementImpactSummaryObjectType>()
    .AddType<RequirementImpactObjectType>()
    .AddType<RequirementRiskItemObjectType>()
    .AddType<ImpactSummaryObjectType>()
    .AddType<AuditAffectedRequirementObjectType>()
    .AddType<AuditAffectedTestObjectType>()
    .AddType<ChangeAuditReportObjectType>()
    .AddType<DriftRequirementObjectType>()
    .AddType<DriftFindingObjectType>()
    .AddType<SpecDriftReportObjectType>()
    .AddType<CodeFileObjectType>()
    .AddType<CodeLinkObjectType>()
    .AddType<CodeLinkWithScenarioObjectType>()
    .AddType<CodeImpactObjectType>()
    .AddType<CodeSummaryObjectType>()
    .AddType<QaScoreDeductionObjectType>()
    .AddType<QaAuditReportObjectType>()
    .AddType<TraceabilitySuggestionObjectType>()
    .AddType<TraceabilitySuggestionItemObjectType>()
    .AddType<SuggestionGenerationResultObjectType>()
    .AddDiagnosticEventListener<OperationDiagnosticEventListener>()
    .ConfigureSchema(b => b.ModifyOptions(o => o.UseXmlDocumentation = true));

var app = builder.Build();
// The saved log levels are in force from the start (the seed is applied once, never over saved levels).
try
{
    new BirkNext.Api.Services.Seeding.LoggingSeedSource(app.Services.GetRequiredService<BirkNext.Api.Services.LiveLogging.LoggingSettingsStore>(), liveLogLevels).Ensure();
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    app.Logger.LogWarning("Log levels: the saved levels could not be read; the default applies. {Reason}", ex.Message);
}
// 2026-12-06: built-in Test Data seeds that were never added are added now; edits and deletions are kept. 2026-12-09: only seeds without an
// application — an application's seeds (Kode 6/7, US 52881 for M2LB) are added when its import is recognised, with its testplans.
try { app.Services.GetRequiredService<BirkNext.Api.Services.TestData.AuthoredTestDataSeeds>().EnsureSeeded(); }
catch (Exception ex) { app.Logger.LogWarning(ex, "Built-in Test Data seeds were not added."); }
// 2026-12-15: the old appsettings Azure DevOps settings (AzureDevOps:OrganizationUrl + ADO_PAT or AzureDevOps:Pat) become a stored connection once,
// when none exists for that organization (idempotent; the token is never logged). Never in test hosts: they must not reach a real Azure DevOps.
if (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name is not ("testhost" or "ReSharperTestRunner"))
{
    try
    {
        BirkNext.Api.Services.SourceControl.LegacyAzureDevOpsSettingsImport.Run(app.Configuration, Environment.GetEnvironmentVariable("ADO_PAT"),
            app.Services.GetRequiredService<BirkNext.Api.Services.DeliveryReporting.AzureDevOps.AzureDevOpsConnectionStore>(),
            app.Services.GetRequiredService<BirkNext.Api.Services.SourceControl.SourceControlDefaultsStore>(),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("BirkNext.AzureDevOps"));
    }
    catch (Exception ex) { app.Logger.LogWarning("The old Azure DevOps settings were not imported: {Error}.", ex.GetType().Name); }
}

// Local Tester Mode applies only while every listener is loopback: once Kestrel has bound its addresses, any other address (0.0.0.0, a host
// name, a LAN IP) switches every local grant off for this run. Logged once, so a misconfigured listener is visible in the backend log.
app.Lifetime.ApplicationStarted.Register(() =>
{
    var local = app.Services.GetRequiredService<BirkNext.Api.Services.ActiveEventTesting.LocalTrustedExecution>();
    var addresses = app.Services.GetService<Microsoft.AspNetCore.Hosting.Server.IServer>()?.Features
        .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses ?? [];
    local.ObserveListeners(addresses);
    // Dedicated Edge's Companion and its proxy bypass follow the port Kestrel actually bound (the tester package does not use 5000).
    BirkNext.Api.Services.LocalHttpsProxy.BirkNextBackendAddress.Observe(addresses);
    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("BirkNext.LocalTesterMode");
    if (local.ModeActive) logger.LogInformation("{Mode} Listening on {Addresses}.", local.ModeDescription, string.Join(", ", addresses));
    else logger.LogWarning("{Mode} Listening on {Addresses}.", local.ModeDescription, string.Join(", ", addresses));
    // After the listener check: the local-workstation runtime (browser, HTTPS inspection proxy, certificate trust) follows it.
    var review = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<AuthenticatedReviewOptions>>().Value;
    logger.LogInformation("Authenticated review runtime: {Runtime} ({Source}).", review.EffectiveRuntime,
        review.RuntimeConfigured ? "AuthenticatedReview configuration" : "Local Tester Mode");
});
{
    // The running build, once at startup (no secrets: version, channel, run id and commit only).
    var build = BirkNext.Api.Services.SystemInfo.BuildInfoService.Current;
    app.Logger.LogInformation("BirkNext {InformationalVersion} (channel {Channel}, run {BuildId}, provenance {Provenance})",
        build.InformationalVersion, build.Channel, build.BuildId ?? "none", build.Provenance);
}


try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    // One process migrates at a time (parallel test hosts and multiple instances share the database).
    if (db.Database.IsRelational())
    {
        // TesterNative never runs an older BirkNext against a database a newer BirkNext migrated (no automatic downgrade). Developers switch
        // branches routinely, so DeveloperContainer only logs it.
        foreach (var (name, context) in new (string, Microsoft.EntityFrameworkCore.DbContext)[] { ("Application", db),
                     ("Delivery reporting", scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.DeliveryReporting.DeliveryReportingDbContext>()),
                     ("Canonical interpretation", scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.CanonicalInterpretation.CanonicalInterpretationDbContext>()),
                     ("Snapshot registry", scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.SnapshotRegistry.SnapshotRegistryDbContext>()),
                     ("Scope registry", scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.ScopeRegistry.ScopeRegistryDbContext>()),
                     ("Task alignment", scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.TaskAlignment.TaskAlignmentDbContext>()),
                     ("Integration journeys", scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.IntegrationJourneys.IntegrationJourneysDbContext>()) })
        {
            var schema = await BirkNext.Api.Services.SystemInfo.BuildInfoService.SchemaAsync(name, context, CancellationToken.None);
            if (schema.Status != BirkNext.BuildInfo.SchemaCompatibility.AheadOfBuild) continue;
            if (runtimeProfile == BirkNext.BuildInfo.RuntimeProfile.TesterNative)
                throw new InvalidOperationException($"The database requires a newer BirkNext ({name}: {schema.Note}) Start the newer BirkNext version, or restore the backup taken before the upgrade.");
            app.Logger.LogWarning("Database schema of {Context} is ahead of this build: {Note}", name, schema.Note);
        }
        await DatabaseMigrationLock.MigrateAsync(db);
        // Skipped with the main context when a test host swaps it for a non-relational provider (no database to migrate).
        await DatabaseMigrationLock.MigrateAsync(scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.DeliveryReporting.DeliveryReportingDbContext>());
        await DatabaseMigrationLock.MigrateAsync(scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.CanonicalInterpretation.CanonicalInterpretationDbContext>());
        await DatabaseMigrationLock.MigrateAsync(scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.SnapshotRegistry.SnapshotRegistryDbContext>());
        await DatabaseMigrationLock.MigrateAsync(scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.ScopeRegistry.ScopeRegistryDbContext>());
        await DatabaseMigrationLock.MigrateAsync(scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.TaskAlignment.TaskAlignmentDbContext>());
        await DatabaseMigrationLock.MigrateAsync(scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.IntegrationJourneys.IntegrationJourneysDbContext>());
        await DatabaseMigrationLock.MigrateAsync(scope.ServiceProvider.GetRequiredService<BirkNext.Api.Data.ApplicationLog.ApplicationLogDbContext>());
        // Declared Integration Journeys: idempotent import of the earlier JSON file (read only; conflicts reported, never overwritten). Never fails startup.
        await scope.ServiceProvider.GetRequiredService<BirkNext.Api.Services.IntegrationJourneys.DeclaredIntegrationJourneyLegacyImport>().ImportAtStartupAsync(
            BirkNext.Api.Services.IntegrationJourneys.DeclaredIntegrationJourneyLegacyImport.DefaultPath(app.Environment), DateTimeOffset.UtcNow);
    }
    // Saved Target Environment Altinn settings are read synchronously by the execution policy: load them once at startup.
    await scope.ServiceProvider.GetRequiredService<BirkNext.Api.Services.AltinnTesting.AltinnEnvironmentSettingsStore>().WarmAsync();
    // 2026-12-11: Altinn values saved by older builds in the message-flow test configuration move to Connected Systems → Altinn (empty fields only).
    try { await scope.ServiceProvider.GetRequiredService<BirkNext.Api.Services.AltinnTesting.AltinnSettingsOwnerMigration>().RunAsync(); }
    catch (Exception ex) when (ex is not OutOfMemoryException) { app.Logger.LogWarning(ex, "The Altinn settings owner migration did not run; the older values stay readable."); }
}
catch (PostgresException ex) when (ex.SqlState == "28P01")
{
    throw new InvalidOperationException(
        DatabaseConnection.AuthFailureMessage(databaseConnectionString),
        ex);
}

app.UseStaticFiles();

app.UseCors("Frontend");
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseAuthentication();
// Central protection for /api and /graphql: loopback Host, an authenticated caller, CSRF checks for state changes, extension origins confined.
app.UseMiddleware<BirkNext.Api.Services.LocalSecurity.LocalRequestGuardMiddleware>();
app.UseAuthorization();
app.MapControllers();

app.MapGraphQL()
   .WithOptions(new GraphQLServerOptions
   {
       Tool = { Enable = app.Environment.IsDevelopment() }
   });

app.MapFallbackToFile("index.html");

app.Run();

public partial class Program { }
