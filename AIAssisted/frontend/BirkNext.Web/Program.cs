using BirkNext.Ui;
using BirkNext.Web;
using BirkNext.Web.Configuration;
using BirkNext.Web.GraphQL;
using BirkNext.Web.Services;
using BirkNext.Web.Services.SchemaStudio;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Authentication.WebAssembly.Msal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// One configured backend address for every BirkNext API client (wwwroot/appsettings.json "BackendUrl"). A feature client
// with its own hard-coded host or port drifts from the rest: its calls fail while other pages work, and the failure
// reads as "backend not reachable". SECURITY: HTTPS, or HTTP only to the loopback backend on this computer (Local Tester Mode, any environment).
var backendUrl = builder.Configuration["BackendUrl"] ?? "https://localhost:5000";
BackendUrlValidator.Validate(backendUrl, builder.HostEnvironment.Environment);
var backendBase = BackendUrlValidator.BaseAddress(backendUrl);

// Active Event execution (ActiveEventExecute) and integration configuration writes (IntegrationConfiguration.Write) are protected by the
// BirkNext API. These values are supplied by deployment configuration; no tenant, client, or API scope is embedded in the application and
// there is no client secret (public SPA client, authorization code flow with PKCE). Without them the app still starts and every review
// works; real execution shows "Authentication not configured" and stays disabled.
var entra = BirkNext.Web.Configuration.EntraClientSettings.From(builder.Configuration);
if (entra.Configured)
{
    builder.Services.AddMsalAuthentication(options =>
    {
        options.ProviderOptions.Authentication.Authority = entra.Authority;
        options.ProviderOptions.Authentication.ClientId = entra.ClientId;
        options.ProviderOptions.Authentication.ValidateAuthority = true;
        if (entra.RedirectUri is { } redirect) options.ProviderOptions.Authentication.RedirectUri = redirect;
        if (entra.PostLogoutRedirectUri is { } postLogout) options.ProviderOptions.Authentication.PostLogoutRedirectUri = postLogout;
        foreach (var scope in entra.ApiScopes) options.ProviderOptions.DefaultAccessTokenScopes.Add(scope);
        options.ProviderOptions.LoginMode = "redirect";
    });
    builder.Services.AddSingleton(new ActiveEventAuthenticationState(true, "Entra is configured for this deployment."));
}
else
{
    // The authentication state still exists (anonymous) so components can cascade it; nothing can request a token.
    builder.Services.AddAuthorizationCore();
    builder.Services.AddBirkNextUi(); // the UI kit's confirm dialog (frontend/BirkNext.Ui)
    builder.Services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, BirkNext.Web.Configuration.AnonymousAuthenticationStateProvider>();
    builder.Services.AddSingleton(ActiveEventAuthenticationState.NotConfigured);
}

builder.Services
    .AddBirkNextClient()
    .ConfigureHttpClient(client =>
        client.BaseAddress = new Uri(backendBase, "graphql"));

builder.Services.AddHttpClient<AdminApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IBuildInfoApiService, BuildInfoApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ISystemUnderstandingApiService, SystemUnderstandingApiService>(client => client.BaseAddress = backendBase);
// One parsed last discovery per project and snapshot for the session, revalidated by ETag (LastDiscoveryCache).
builder.Services.AddSingleton<LastDiscoveryCache>();
// 2026-12-15 (request burst): identical reads under way share one request; nothing is kept after it answered (InFlightReads).
builder.Services.AddSingleton<InFlightReads>();
builder.Services.AddHttpClient<ITestPlanSuggestionsApiService, TestPlanSuggestionsApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IDeveloperTestReviewApiService, DeveloperTestReviewApiService>(client => client.BaseAddress = backendBase);
// Phase 2 / D3: «Prepare test from finding» (one read of the application's plans and prepared links per page, shared by every finding row).
builder.Services.AddScoped<FindingTestPreparation>();
// 2026-12-06: the shared «…» overflow menu keeps one menu open at a time across the page.
builder.Services.AddScoped<OverflowMenuCoordinator>();
// Automatic translation in Planlegg og klargjør: one request per plan revision for the browser session (shared across reopening and tab changes).
builder.Services.AddSingleton<AutoTranslationRegistry>();
// Testgjennomføring i BirkNext (optional, 2026-11-25): records what a tester did in a run; Azure DevOps Test Plans stays the default.
builder.Services.AddHttpClient<IManualTestRunsApiService, ManualTestRunsApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ITranslationSettingsApiService, TranslationSettingsApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IDataQualityApiService, DataQualityApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ITechnicalHistoryApiService, TechnicalHistoryApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ISpecificationCatalogApiService, SpecificationCatalogApiService>(client => client.BaseAddress = backendBase);
// System Settings → Spesifikasjonsformat and the read-only OpenSpec views (2026-11-27).
builder.Services.AddHttpClient<ISpecificationFormatApiService, SpecificationFormatApiService>(client => client.BaseAddress = backendBase);
// Plan & prepare → Export to Azure DevOps: offline XLSX / CSV import files (no Azure DevOps connection).
builder.Services.AddHttpClient<IAdoExportApiService, AdoExportApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IAdoTestPlansApiService, AdoTestPlansApiService>(client => client.BaseAddress = backendBase);
// 2026-12-15: System Settings › Azure DevOps › Connection › «Work items and code» (the one connection every Azure DevOps feature uses).
builder.Services.AddHttpClient<ISourceControlSettingsApiService, SourceControlSettingsApiService>(client => client.BaseAddress = backendBase);
// 2026-12-15: GitHub, the second provider (read-only; shown only when Feature Visibility «GitHub» is on).
builder.Services.AddHttpClient<IGitHubApiService, GitHubApiService>(client => client.BaseAddress = backendBase);

builder.Services.AddSingleton<FeatureVisibilityService>();
builder.Services.AddSingleton<SchemaStudioService>();
builder.Services.AddSingleton<SchemaGenerationProfilesService>();
builder.Services.AddSingleton<SchemaStudioWorkspaceStore>();
builder.Services.AddSingleton<ExplorerViewStateStore>();
builder.Services.AddSingleton<SchemaTestRunHistory>();
builder.Services.AddSingleton<SchemaGeneratedXmlStore>();
builder.Services.AddSingleton<SchemaStudioDraftStore>();
builder.Services.AddSingleton<MarkdownRenderingService>();

// Strawberry Shake registers concrete mutation classes but omits interface mappings.
// Components that @inject these interfaces need explicit registrations in the root container.
builder.Services.AddSingleton<ICreateScenariosMutation>(sp =>
    sp.GetRequiredService<CreateScenariosMutation>());
builder.Services.AddSingleton<ISaveReviewedCandidatesMutation>(sp =>
    sp.GetRequiredService<SaveReviewedCandidatesMutation>());
builder.Services.AddSingleton<ISaveCandidateLinksMutation>(sp =>
    sp.GetRequiredService<SaveCandidateLinksMutation>());
builder.Services.AddSingleton<ISaveQaDeltaReviewMutation>(sp =>
    sp.GetRequiredService<SaveQaDeltaReviewMutation>());
builder.Services.AddSingleton<IDeleteQaDeltaReviewMutation>(sp =>
    sp.GetRequiredService<DeleteQaDeltaReviewMutation>());
builder.Services.AddSingleton<IReorderTestScenariosMutation>(sp =>
    sp.GetRequiredService<ReorderTestScenariosMutation>());
builder.Services.AddSingleton<IGetReviewedCandidatesQuery>(sp =>
    sp.GetRequiredService<GetReviewedCandidatesQuery>());

builder.Services.AddSingleton<IExtractionConfiguration, ExtractionConfiguration>();
builder.Services.Configure<ExtractionRuleConfiguration>(
    builder.Configuration.GetSection("ExtractionRules"));
builder.Services.AddTransient<ExtractionRuleSetCompiler>();
builder.Services.AddSingleton<IExtractionRuleEngine>(sp =>
{
    var compiler = sp.GetRequiredService<ExtractionRuleSetCompiler>();
    var ruleConfig = sp.GetRequiredService<IOptions<ExtractionRuleConfiguration>>().Value;
    var extractConfig = sp.GetRequiredService<IExtractionConfiguration>();
    var compiled = compiler.Compile(ExtractionRuleSet.Default(), ruleConfig);
    return new ExtractionRuleEngine(compiled, extractConfig);
});
builder.Services.AddScoped<IScenarioExtractionService>(sp =>
    new ScenarioExtractionService(
        sp.GetRequiredService<IExtractionConfiguration>(),
        sp.GetRequiredService<IExtractionRuleEngine>(),
        sp.GetRequiredService<ILogger<ScenarioExtractionService>>()));
builder.Services.AddSingleton<ISpecComparisonService, SpecComparisonService>();
builder.Services.AddSingleton<IConstitutionAnalysisService, ConstitutionAnalysisService>();
builder.Services.AddSingleton<IPlanAnalysisService, PlanAnalysisService>();
builder.Services.AddSingleton<IDataModelAnalysisService, DataModelAnalysisService>();
builder.Services.AddSingleton<IArtifactParserService, ArtifactParserService>();
builder.Services.AddSingleton<IArtifactTraceabilityService, ArtifactTraceabilityService>();
builder.Services.AddSingleton<IConstitutionComplianceService, ConstitutionComplianceService>();
builder.Services.AddSingleton<IQAReadinessService, QAReadinessService>();
builder.Services.AddSingleton<IQaAuditorService, QaAuditorService>();
builder.Services.AddSingleton<IDeliveryReadinessAssessmentService, DeliveryReadinessService>();
builder.Services.AddSingleton<IReviewContextValidator, ReviewContextValidator>();
builder.Services.AddSingleton<TaskSpecAlignmentService>();
builder.Services.AddSingleton<IStandardsComplianceService>(_ =>
    new StandardsComplianceService(
        new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) }));
builder.Services.AddSingleton<IQualityReviewService, QualityReviewService>();
builder.Services.AddSingleton<IDashboardMetricsService, DashboardMetricsService>();
builder.Services.AddSingleton<IDashboardSnapshotService, DashboardSnapshotService>();
builder.Services.AddSingleton<IReportExportService, ReportExportService>();
builder.Services.AddSingleton<IFrontendQualityReviewService, FrontendQualityReviewService>();
builder.Services.AddScoped<ISecurityScanner, SecurityScannerAdapter>();
builder.Services.AddScoped<IFrontendQualityTargetAccessResolver, FrontendQualityTargetAccessResolver>();
builder.Services.AddScoped<IFrontendQualityReviewOrchestrator, FrontendQualityReviewOrchestrator>();
builder.Services.AddHttpClient<IQualityReviewPageModelService, QualityReviewPageModelService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IAnalysisPageModelService, AnalysisPageModelService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ILibraryPageModelService, LibraryPageModelService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ReviewPageModelService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddScoped<IExtractionSessionService, ExtractionSessionService>();
builder.Services.AddScoped<IExtractionCandidateMetricsService, ExtractionCandidateMetricsService>();
builder.Services.AddSingleton<WorkspaceArtifactRepository>();
builder.Services.AddSingleton<IWorkspaceArtifactRepository>(sp => sp.GetRequiredService<WorkspaceArtifactRepository>());
builder.Services.AddSingleton<IWorkspaceSessionService>(sp => sp.GetRequiredService<WorkspaceArtifactRepository>());
builder.Services.AddSingleton<IWorkspaceUpdateCoordinator, WorkspaceUpdateCoordinator>();
builder.Services.AddSingleton<IReviewContextProvider, ReviewContextProvider>();
// Document bodies of a workspace restored from its bootstrap manifest, loaded when a page reads documents.
builder.Services.AddSingleton<IWorkspaceDocumentHydration, WorkspaceDocumentHydration>();
builder.Services.AddSingleton<IWorkspaceStateManager, WorkspaceStateManager>();
builder.Services.AddSingleton<IWorkspaceArtifactStatusService, WorkspaceArtifactStatusService>();
builder.Services.AddScoped<IWorkspaceSessionRestoreService, WorkspaceSessionRestoreService>();
builder.Services.AddSingleton<LocalDataResetEpoch>();
// Tells an auto-save aborted by a page unload (interrupted) from a real failure.
builder.Services.AddSingleton<IPageUnloadSignal, JsPageUnloadSignal>();
builder.Services.AddHttpClient<IWorkspacePersistenceApiService, WorkspacePersistenceApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IRecommendedWorkflowApiService, RecommendedWorkflowApiService>(client =>
    client.BaseAddress = backendBase);
// The one current-workspace read model: Dashboard, Recommended Workflow and navigation applicability all read it.
builder.Services.AddScoped<ICurrentWorkspaceProjection, CurrentWorkspaceProjection>();
builder.Services.AddScoped<SourceAnalysisSnapshotState>();
builder.Services.AddScoped<IWorkflowReadinessService, WorkflowReadinessService>();
builder.Services.AddScoped<IWorkspaceAutoSaveService, WorkspaceAutoSaveService>();
builder.Services.AddScoped<ScopeSaveTracker>(); // V4 round 4: pending scope saves outlive a re-created picker
builder.Services.AddScoped<RuntimeReviewSessionService>();
builder.Services.AddScoped<IntegrationMappingEvidenceSession>();
builder.Services.AddScoped<QualityReviewSessionService>();
builder.Services.AddScoped<ApplicationRuntimeResetService>();
builder.Services.AddScoped<TaskAlignmentSessionService>();

builder.Services.AddHttpClient<ImplementationTraceabilityApiService>(client =>
    client.BaseAddress = backendBase);
// 2026-12-14: Change Traceability › Story closure check.
builder.Services.AddHttpClient<IStoryClosureApiService, StoryClosureApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<SourceChangeImpactApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<SourceContextApiService>(client =>
    client.BaseAddress = backendBase);

builder.Services.AddHttpClient<WasmSecurityApiService>(client =>
    client.BaseAddress = backendBase);

builder.Services.AddSingleton<IFrontendAnalysisSettingsService, FrontendAnalysisSettingsService>();
// Every backend client stores a never-saved built-in Target Environment before the first write that attaches configuration to it.
builder.Services.AddTransient<TargetEnvironmentMaterializationHandler>();
// Local session (docs/security/localhost-session-design-2026-11-06.md): every backend request carries the HttpOnly session cookie and the client
// header; requests to other origins (target applications) never do.
builder.Services.AddSingleton(new LocalSessionBackend(backendBase));
builder.Services.AddSingleton<LocalSessionState>();
builder.Services.AddTransient<LocalSessionHandler>();
// Writes are counted so a short reuse of a large read never outlives a save (ApiWriteEpoch).
builder.Services.AddTransient<ApiWriteEpochHandler>();
ApiWriteEpoch.Tracking = true;
builder.Services.ConfigureHttpClientDefaults(http => http.AddHttpMessageHandler<ApiWriteEpochHandler>().AddHttpMessageHandler<TargetEnvironmentMaterializationHandler>().AddHttpMessageHandler<LocalSessionHandler>());
builder.Services.AddHttpClient<LocalSessionApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddSingleton<IEndpointDiscoveryService, EndpointDiscoveryService>();
builder.Services.AddSingleton<IApiReviewHistoryService, ApiReviewHistoryService>();
// The stored contract version each API Quality Review service uses: chosen in Contract Testing, shown read-only in API Quality Review.
builder.Services.AddSingleton<ApiReviewContractChoices>();
// Dependency Review's related-source choice per project (components it references are included by default; a removal is remembered).
builder.Services.AddSingleton<DependencyReviewScopeChoices>();
builder.Services.AddSingleton<ITargetEnvironmentService, TargetEnvironmentService>();
builder.Services.AddSingleton<ITargetEnvironmentHintExtractor, TargetEnvironmentHintExtractor>();
builder.Services.AddSingleton<IIntegrationTargetRegistryService, IntegrationTargetRegistryService>();
builder.Services.AddScoped<IAuthenticatedBrowserSessionService, AuthenticatedBrowserSessionService>();
builder.Services.AddScoped<IFrontendAnalysisContextFactory, FrontendAnalysisContextFactory>();
builder.Services.AddHttpClient<ITargetPreflightService, TargetPreflightService>(client =>
    client.BaseAddress = backendBase);


builder.Services.AddHttpClient<IManagedEdgeCdpApiService, ManagedEdgeCdpApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromSeconds(20);
});
builder.Services.AddScoped<ManagedEdgeRuntime>();
builder.Services.AddHttpClient<ILocalHttpsProxyApiService, LocalHttpsProxyApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddScoped<LocalHttpsProxyRuntime>();
// Persisted Endpoint Discovery history: the canonical runtime evidence reviews read directly (never via Endpoint Discovery being opened).
builder.Services.AddHttpClient<IEndpointObservationHistoryApiService, EndpointObservationHistoryApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromSeconds(20);
});
builder.Services.AddHttpClient<IBrowserCompanionApiService, BrowserCompanionApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<BrowserCompanionRuntime>();
// A Critical E2E run waits for a browser, and the browser waits for a person, so this client is not on the usual
// short review timeout.
builder.Services.AddHttpClient<ICriticalE2EApiService, CriticalE2EApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromMinutes(10);
});
// UI Test Automation ↔ test plans (short reads and writes; never runs a flow).
builder.Services.AddHttpClient<IUiTestAutomationApiService, UiTestAutomationApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IObservedJourneyApiService, ObservedJourneyApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddScoped<IBrowserQualityEvidenceSource, BrowserQualityEvidenceSource>();
builder.Services.AddScoped<IBrowserCompanionAccessibilitySource, BrowserCompanionAccessibilitySource>();
builder.Services.AddScoped<FrontendQualityReviewHistory>();
builder.Services.AddScoped<IPerformanceQualityEvidenceSource, PerformanceQualityEvidenceSource>();
builder.Services.AddHttpClient<ITargetEnvironmentDetectionApiService, TargetEnvironmentDetectionApiService>(client =>
{
    client.BaseAddress = backendBase;
    // Security: Validate SSL certificates in production
    if (!builder.HostEnvironment.IsDevelopment())
    {
        client.DefaultRequestHeaders.Add("User-Agent", "BirkNext-Frontend/1.0");
    }
});

builder.Services.AddHttpClient<IBlazorWasmPerformanceReviewService, BlazorWasmPerformanceReviewService>(client =>
    client.BaseAddress = backendBase);

builder.Services.AddHttpClient<ProjectDocumentApiService>(client =>
    client.BaseAddress = backendBase);

builder.Services.AddHttpClient<SampleProjectsApiService>(client =>
    client.BaseAddress = backendBase);

// Generic Sample Project document discovery (recursive inventory + deterministic role classification), shared by the
// Sample Projects page, the Dashboard and the document resolver the Explorers use.
builder.Services.AddSingleton<BirkNext.Web.Services.SampleProjects.ISampleProjectArtifactDiscovery>(sp =>
    new BirkNext.Web.Services.SampleProjects.SampleProjectArtifactDiscoveryService(sp.GetRequiredService<SampleProjectsApiService>()));
builder.Services.AddSingleton<ISampleProjectDocumentResolver>(sp =>
    new SampleProjectDocumentResolver(
        sp.GetRequiredService<SampleProjectsApiService>(),
        sp.GetRequiredService<IWorkspaceSessionService>(),
        sp.GetRequiredService<BirkNext.Web.Services.SampleProjects.ISampleProjectArtifactDiscovery>()));
// Document explorers read artifacts by role from the current workspace (Sample Project discovery + imported revisions).
builder.Services.AddSingleton<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>(sp =>
    new BirkNext.Web.Services.Explorers.ArtifactExplorerContext(
        sp.GetRequiredService<IWorkspaceSessionService>(),
        sp.GetRequiredService<ISampleProjectDocumentResolver>(),
        sp.GetRequiredService<BirkNext.Web.Services.SampleProjects.ISampleProjectArtifactDiscovery>(),
        sp.GetRequiredService<IWorkspaceUpdateCoordinator>(),
        sp.GetRequiredService<IWorkspaceStateManager>(),
        sp.GetRequiredService<IFrontendAnalysisSettingsService>(),
        sp.GetRequiredService<IWorkspaceDocumentHydration>()));
// Target Environment → Project: the project's evidence bindings (references to imports/snapshots), reused by explorers, workflow and reviews.
builder.Services.AddScoped<BirkNext.Web.Services.ProjectEvidence.IProjectEvidenceService, BirkNext.Web.Services.ProjectEvidence.ProjectEvidenceService>();
builder.Services.AddScoped<BirkNext.Web.Services.ProjectEvidence.PackageCatalogService>();

// Protected security execution (authorization scenarios, fuzzing runs) attaches the BirkNext user token when sign-in is configured.
// Hooks only: wwwroot/appsettings.json "BirkNextAuthentication" stays empty until a deployment provides real values; no client secret.
var securityExecutionAuth = builder.Configuration.GetSection(SecurityExecutionAuthOptions.SectionName).Get<SecurityExecutionAuthOptions>() ?? new SecurityExecutionAuthOptions();
builder.Services.AddSingleton(securityExecutionAuth);
builder.Services.AddSingleton<ISecurityExecutionTokenProvider, UnavailableSecurityExecutionTokenProvider>();
builder.Services.AddTransient<SecurityExecutionBearerHandler>();
builder.Services.AddHttpClient<IApiReviewService, ApiReviewService>(client =>
    client.BaseAddress = backendBase).AddHttpMessageHandler<SecurityExecutionBearerHandler>();

// Integration catalog (Target Environment → Integration Catalog, persisted by the backend) and Integration Quality Review over it. Reads are
// open; writes need IntegrationConfiguration.Write, so a token is attached when one can be obtained silently (never a forced sign-in).
var catalogClient = builder.Services.AddHttpClient<IIntegrationCatalogApiService, IntegrationCatalogApiService>(client =>
    client.BaseAddress = backendBase);
if (entra.Configured)
    catalogClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Project Import: one archive → artifact repository (documents, activated here) + Source Analysis snapshot (created by the backend).
builder.Services.AddHttpClient<BirkNext.Web.Services.ProjectImport.IProjectImportApiService, BirkNext.Web.Services.ProjectImport.ProjectImportApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromMinutes(5); // same budget as the Source Analysis upload: a large project's analysis runs inside the commit
});
// 2026-12-09: the shared seed engine (api/seeds): every seeded set and its «Restore missing» / «Reset to default».
builder.Services.AddHttpClient<BirkNext.Web.Services.ISeedsApiService, BirkNext.Web.Services.SeedsApiService>(client => client.BaseAddress = backendBase);
// 2026-12-11: System Settings → Logging (levels, stored log, unattended login trace).
builder.Services.AddHttpClient<BirkNext.Web.Services.ILoggingApiService, BirkNext.Web.Services.LoggingApiService>(client => client.BaseAddress = backendBase);
// 2026-12-09: Project Sources — the seeded project/components/infrastructure and the ZIP files of their folder (read by the backend).
builder.Services.AddHttpClient<BirkNext.Web.Services.ProjectImport.IProjectSourcesApiService, BirkNext.Web.Services.ProjectImport.ProjectSourcesApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromMinutes(5); // a 50 MB ZIP read from a network drive
});
builder.Services.AddScoped<BirkNext.Web.Services.ProjectImport.ProjectImportActivation>(sp => new BirkNext.Web.Services.ProjectImport.ProjectImportActivation(
    sp.GetRequiredService<WorkspaceArtifactRepository>(), sp.GetRequiredService<IWorkspaceUpdateCoordinator>()));
// One project-selection experience: every workspace's project selector switches through this (the imported-project registry + activation).
builder.Services.AddScoped<BirkNext.Web.Services.ProjectImport.ProjectSelection>();
builder.Services.AddScoped<BirkNext.Web.Services.ProjectImport.UnsavedWorkGuard>();
// 2026-12-15: the header context bar (project + test environment); pages ask it to open its environment menu.
builder.Services.AddScoped<BirkNext.Web.Services.ContextBarRequests>();
// Azure Environment Analysis: sign-in status, read-only analysis into snapshots, declared-vs-observed comparison (the backend only reads Azure).
builder.Services.AddHttpClient<IAzureEnvironmentApiService, AzureEnvironmentApiService>(client =>
    client.BaseAddress = backendBase);
// Pipeline Review: delivery-flow interpretation of Source Analysis CI/CD evidence (GET only).
// Technology & Analysis Coverage: source technology inventory + configured integrations (GET only); applicability is evaluated in the browser.
builder.Services.AddHttpClient<ITechnologyCoverageApiService, TechnologyCoverageApiService>(client =>
    client.BaseAddress = backendBase);
// Remembered "same repository" declarations used by change reviews (revoke only; declaring rides on a confirmed run).
builder.Services.AddHttpClient<ISourceRepositoryAssociationApiService, SourceRepositoryAssociationApiService>(client =>
    client.BaseAddress = backendBase);
// Generated Documentation Health (/generated-documentation-health, project analysis): reads generated-documentation evidence of the current imported project's Source Analysis snapshot.
builder.Services.AddHttpClient<IGeneratedDocumentationApiService, GeneratedDocumentationApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddScoped<ProjectApplicabilityState>();
// 2026-12-01: Prosjektutvidelser — which project extensions apply to the selected project (sidebar rows, area-card links).
builder.Services.AddScoped<ProjectExtensionState>();
// Application-level owner of long-running work (Activity Center) and the Project Import session it runs: independent of page lifetimes.
builder.Services.AddScoped<BirkNext.Web.Services.Operations.BackgroundOperationService>(_ => new BirkNext.Web.Services.Operations.BackgroundOperationService());
builder.Services.AddScoped<BirkNext.Web.Services.ProjectImport.ProjectImportSession>();
// Persistent project activity (Dashboard â†’ Recent activity), scoped by the logical application id; separate from the session operations above.
builder.Services.AddHttpClient<BirkNext.Web.Services.ProjectActivity.IProjectActivityApiService, BirkNext.Web.Services.ProjectActivity.ProjectActivityApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddScoped<BirkNext.Web.Services.ProjectActivity.ProjectActivityRecorder>();
builder.Services.AddScoped<DeliveryReportingSession>(_ => new DeliveryReportingSession());
builder.Services.AddScoped<NavigationSectionState>();
// Route-change progress (MainLayout resolves it after the Router subscribed): pending sidebar row, aria-busy, delayed "Opening page…".
builder.Services.AddScoped(sp =>
{
    var js = sp.GetRequiredService<Microsoft.JSInterop.IJSRuntime>();
    return new NavigationProgress(sp.GetRequiredService<NavigationManager>(), sp.GetService<TimeProvider>(),
        () => Microsoft.JSInterop.JSRuntimeExtensions.InvokeVoidAsync(js, "birknextNav.nextPaint"));
});
// Performance Test Review: definitions, readiness, runs, baselines (backend owns safety and execution).
builder.Services.AddHttpClient<IPerformanceTestApiService, PerformanceTestApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IPipelineReviewApiService, PipelineReviewApiService>(client =>
    client.BaseAddress = backendBase);
// 2026-12-14: Verktøy → Resilience (GET only).
builder.Services.AddHttpClient<IResilienceReviewApiService, ResilienceReviewApiService>(client =>
    client.BaseAddress = backendBase);
// 2026-12-14: Messaging Review (source review, stand-in checks, Meldinger røyktest).
builder.Services.AddHttpClient<IMessagingReviewApiService, MessagingReviewApiService>(client =>
    client.BaseAddress = backendBase);
// 2026-12-14: Gateway Review (routes from source, tester-started safe checks, testplans).
builder.Services.AddHttpClient<IGatewayReviewApiService, GatewayReviewApiService>(client =>
    client.BaseAddress = backendBase);
// 2026-12-14: Infrastructure Review (Terraform read from the source; Target Environments compared; no calls).
builder.Services.AddHttpClient<IInfrastructureReviewApiService, InfrastructureReviewApiService>(client =>
    client.BaseAddress = backendBase);
// 2026-12-14: Headless E2E (generated API tests in M2lbE2eTests; Git writing and TRX import in the backend; no environment is called).
builder.Services.AddHttpClient<IHeadlessE2eApiService, HeadlessE2eApiService>(client =>
    client.BaseAddress = backendBase);
// 2026-12-12: accept / dismiss decisions on Dependency Review and Pipeline Review findings.
builder.Services.AddHttpClient<IFindingDecisionApiService, FindingDecisionApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IAiCodeReviewApiService, AiCodeReviewApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IDeliveryReportingApiService, DeliveryReportingApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IFunctionalQualityScopeApiService, FunctionalQualityScopeApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ICanonicalInterpretationApiService, CanonicalInterpretationApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IScopeRegistryApiService, ScopeRegistryApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IGitSourcesApiService, GitSourcesApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<ISnapshotRegistryApiService, SnapshotRegistryApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IDeliveryAzureDevOpsApiService, DeliveryAzureDevOpsApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IBrowserAuthenticationApiService, BrowserAuthenticationApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IRuntimeAuthenticationApiService, RuntimeAuthenticationApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddScoped<RuntimeAuthenticationChoices>();
builder.Services.AddScoped<ConnectedSystemsDetectionSession>();
builder.Services.AddHttpClient<ITestCoverageApiService, TestCoverageApiService>(client =>
    client.BaseAddress = backendBase);
// IQR → Active tests: one shared client for every scenario provider; every gate is the backend's. With Entra configured, protected calls
// get the access token from the normal authenticated pipeline; readiness metadata stays readable without it.
var activeEventsClient = builder.Services.AddHttpClient<IActiveEventsApiService, ActiveEventsApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    activeEventsClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Test Data catalog, XML fixtures and approvals. Registered (not only resolved on demand): the XML fixture save, the automatic fixture draft after an
// import and Security Classification ask the container for it — unregistered, the save said "Fixtures cannot be saved in this host." and the
// automatic draft never ran.
var testDataClient = builder.Services.AddHttpClient<ITestDataApiService, TestDataApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    testDataClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Execution Results: saved run → call → attempt evidence (read-only; opening a result never executes anything).
var executionEvidenceClient = builder.Services.AddHttpClient<IExecutionEvidenceApiService, ExecutionEvidenceApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    executionEvidenceClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Backup & Transfer: full backup / isolated restore, project and integration packages (every decision is the backend's).
var workspaceTransferClient = builder.Services.AddHttpClient<IWorkspaceTransferApiService, WorkspaceTransferApiService>(client => { client.BaseAddress = backendBase; client.Timeout = TimeSpan.FromMinutes(30); });
if (entra.Configured)
    workspaceTransferClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Test Execution & Evidence: read-only unified projection over the evidence owners.
var executionExplorerClient = builder.Services.AddHttpClient<IExecutionExplorerApiService, ExecutionExplorerApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    executionExplorerClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Message observations: imported, sanitized Service Bus peek / Wolverine envelope exports (read-only; nothing connects to a namespace).
var messageObservationsClient = builder.Services.AddHttpClient<IMessageObservationApiService, MessageObservationApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    messageObservationsClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Blob Storage explorer (read-only): configured stores, listing, bounded previews, expectation checks, observations without content.
var blobStorageClient = builder.Services.AddHttpClient<IBlobStorageApiService, BlobStorageApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    blobStorageClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Implementation gaps: evaluations made at Project Import (SDD tasks/gates/decisions × source snapshot), re-evaluation with recorded executions, review.
var implementationGapClient = builder.Services.AddHttpClient<IImplementationGapApiService, ImplementationGapApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    implementationGapClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Task Alignment runs: completed analyses persisted per project and Tasks document, restored after a reload (Feature Readiness reads them too).
var taskAlignmentRunClient = builder.Services.AddHttpClient<ITaskAlignmentRunApiService, TaskAlignmentRunApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    taskAlignmentRunClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Generated integration suites: draft-only generation over existing owners (contracts, tests, Test Data, journeys, M01 Kode 6/7), authorised runs.
var integrationSuiteClient = builder.Services.AddHttpClient<IIntegrationSuiteApiService, IntegrationSuiteApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    integrationSuiteClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Parquet Data Explorer: temporary read-only sessions of uploaded files, bounded rows, full-scan profile/validation, comparison, evidence.
var parquetClient = builder.Services.AddHttpClient<IParquetApiService, ParquetApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    parquetClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Contract-Driven Testing: contract registry, contract tests and their runs (which go through Execution Evidence on the backend).
var contractTestingClient = builder.Services.AddHttpClient<IContractTestingApiService, ContractTestingApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    contractTestingClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// IQR -> Integration journeys: one shared client for every journey pack; runs/history use the same execution permission and token pipeline.
var journeysClient = builder.Services.AddHttpClient<IIntegrationJourneysApiService, IntegrationJourneysApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    journeysClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// 2026-12-06 Local Tester trust: System Settings switch + registration of the selected Target Environment from a test page.
var localTesterTrustClient = builder.Services.AddHttpClient<ILocalTesterTrustApiService, LocalTesterTrustApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    localTesterTrustClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Altinn app testing (Skolenærvær Rapportmottak): app contract + the tester's ID-porten TEST sign-in; same token pipeline, no token in the browser.
var altinnTestingClient = builder.Services.AddHttpClient<IAltinnTestingApiService, AltinnTestingApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    altinnTestingClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Target Environment → Connected Systems → Altinn: canonical Altinn environment setup (saved non-secret values, detection, session-only secret and identities).
var altinnEnvironmentClient = builder.Services.AddHttpClient<IAltinnEnvironmentApiService, AltinnEnvironmentApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    altinnEnvironmentClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Target Environment → Connected Systems (provider instances), scope-aware setup import/export and the Setup Library.
var externalIntegrationsClient = builder.Services.AddHttpClient<IExternalIntegrationsApiService, ExternalIntegrationsApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    externalIntegrationsClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Execution access: whether this session may execute active tests (permission or the backend's local trusted execution). A hint for the
// UI only; the backend enforces ActiveEventExecute on every execution request.
var executionAccessClient = builder.Services.AddHttpClient<IExecutionAccessApiService, ExecutionAccessApiService>(client => client.BaseAddress = backendBase);
if (entra.Configured)
    executionAccessClient.AddHttpMessageHandler(sp => new OptionalBearerTokenHandler(sp.GetRequiredService<IAccessTokenProvider>(), backendBase, entra.ApiScopes));
// Security Classification / Gradert tilgang review (source + approved test context + safe live queries; tokens per run, never stored).
builder.Services.AddHttpClient<IClassificationReviewApiService, ClassificationReviewApiService>(client =>
    client.BaseAddress = backendBase);
// Manual review decisions (API Quality Review obligations, M01 controls): append-only, with history; never an automated result.
builder.Services.AddHttpClient<IManualReviewApiService, ManualReviewApiService>(client =>
    client.BaseAddress = backendBase);
// Project-declared Integration Journeys (name + ordered component chain): Test Coverage association candidates and Scope Registry Journey members.
builder.Services.AddHttpClient<IDeclaredIntegrationJourneyApiService, DeclaredIntegrationJourneyApiService>(client =>
    client.BaseAddress = backendBase);
// Dependency Review: read-only analysis of uploaded repository archives (synthetic version simulation only) and source-free dependency
// health over stored inventories (registry/advisory lookups for hundreds of packages can take a while, hence the longer timeout).
builder.Services.AddHttpClient<IDependencyReviewApiService, DependencyReviewApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromMinutes(5);
});
builder.Services.AddHttpClient<ISddEvidenceApiService, SddEvidenceApiService>();
builder.Services.AddScoped<SddEvidenceGraphService>();
// Test evidence: TRX result preview and Source Analysis test definitions; imported executions are recorded in the workspace SDD lifecycle.
builder.Services.AddHttpClient<ITestEvidenceApiService, TestEvidenceApiService>(client => client.BaseAddress = backendBase);
builder.Services.AddScoped<SddTestEvidenceNotifier>();
// Trusted GraphQL schema artifacts per (Target Environment, API target) — API Quality Review's fallback schema for compatibility.
builder.Services.AddHttpClient<IGraphQlSchemaArtifactApiService, GraphQlSchemaArtifactApiService>(client =>
    client.BaseAddress = backendBase);

builder.Services.AddHttpClient<IAuthenticatedReviewCapabilitiesService, AuthenticatedReviewCapabilitiesService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IFrontendAuthenticatedApiSurfaceService, FrontendAuthenticatedApiSurfaceService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services.AddHttpClient<IFrontendBrowserRuntimeReviewApiService, FrontendBrowserRuntimeReviewApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IFrontendAccessibilityReviewApiService, FrontendAccessibilityReviewApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IFrontendLighthouseReviewApiService, FrontendLighthouseReviewApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddHttpClient<IFrontendPassiveSecurityApiService, FrontendPassiveSecurityApiService>(client =>
    client.BaseAddress = backendBase);
builder.Services.AddFrontendQualityEngineStatusApi(backendBase);
builder.Services.AddBrowserAutomationDiagnosticApi(backendBase);
builder.Services.AddHttpClient<IHeadlessDiagnosticApiService, HeadlessDiagnosticApiService>(client =>
{
    client.BaseAddress = backendBase;
    client.Timeout = TimeSpan.FromMinutes(2);
});

await builder.Build().RunAsync();
