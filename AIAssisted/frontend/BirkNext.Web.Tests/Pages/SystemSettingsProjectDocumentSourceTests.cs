using System.Net;
using System.Text;
using BirkNext.Web.Models;
using BirkNext.Web.Pages.Admin;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// The current project is three layers that used to be reported as one: the selected project (persisted identity),
/// its documents (a Sample Project resolves them on demand from SampleData, never copying them into the session), and
/// the artifacts imported into this browser session. Validation and Runtime Diagnostics read the layer the reviews read.
/// </summary>
public sealed class SystemSettingsProjectDocumentSourceTests : BunitContext
{
    private readonly WorkspaceArtifactRepository _workspace = new();
    private bool _published;

    public SystemSettingsProjectDocumentSourceTests()
    {
        var httpClient = new HttpClient(new AdminApiHandler(() => _published)) { BaseAddress = new Uri("http://localhost:5000/") };
        Services.AddSingleton(new AdminApiService(httpClient));
        Services.AddSingleton<FeatureVisibilityService>();
        Services.AddSingleton(new ImplementationTraceabilityApiService(httpClient));
        Services.AddSingleton(new ProjectDocumentApiService(httpClient));
        Services.AddSingleton(new WasmSecurityApiService(httpClient));
        Services.AddSingleton<IBlazorWasmPerformanceReviewService>(new BlazorWasmPerformanceReviewService(httpClient));
        Services.AddSingleton<IWebAssemblyHostEnvironment>(new TestHostEnvironment());
        Services.AddSingleton<IConstitutionAnalysisService, ConstitutionAnalysisService>();
        Services.AddSingleton<IPlanAnalysisService, PlanAnalysisService>();
        Services.AddSingleton<IArtifactParserService, ArtifactParserService>();
        Services.AddSingleton<IReviewContextValidator, ReviewContextValidator>();
        Services.AddSingleton(_workspace);
        Services.AddSingleton<IWorkspaceArtifactRepository>(_workspace);
        Services.AddSingleton<IWorkspaceSessionService>(_workspace);
        Services.AddSingleton<IWorkspaceStateManager, WorkspaceStateManager>();
        Services.AddSingleton<IWorkspaceArtifactStatusService, WorkspaceArtifactStatusService>();
        Services.AddSingleton<IDashboardSnapshotService, DashboardSnapshotService>();
        Services.AddSingleton<IFrontendAnalysisSettingsService, FrontendAnalysisSettingsService>();
        Services.AddSingleton(Moq.Mock.Of<IBrowserAutomationDiagnosticApiService>());
        Services.AddScoped<RuntimeReviewSessionService>();
        Services.AddScoped<QualityReviewSessionService>();
        Services.AddScoped<ApplicationRuntimeResetService>();
        Services.AddScoped<IExtractionSessionService, ExtractionSessionService>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static string Sample(string file) => File.ReadAllText(TestDataHelper.ResolveFixturePath("autorisasjon", file));

    private void Resolver(string slug, params string[] files) =>
        Services.AddSingleton<ISampleProjectDocumentResolver>(new FakeResolver(slug, files.ToDictionary(f => f, Sample)));

    private IRenderedComponent<SystemSettings> Open(string menu)
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => cut.FindAll("button").Any(b => b.TextContent.Contains(menu)).Should().BeTrue());
        cut.FindAll("button").First(b => b.TextContent.Contains(menu)).Click();
        return cut;
    }

    private static IRenderedComponent<SystemSettings> RunValidation(IRenderedComponent<SystemSettings> cut)
    {
        cut.FindAll("button").First(b => b.TextContent.Contains("Run Validation")).Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Canonical Metrics"));
        return cut;
    }

    private static string Text(IRenderedComponent<SystemSettings> cut) => string.Concat(cut.Nodes.Select(n => n.TextContent));

    // 2026-12-13 (Diagnostics overhaul): a check is a kit CheckRow — the label sits in its own .ui-check-row-name div, so a match inside a
    // CheckRow is widened to the whole row (label, value and status tag).
    private static string Row(IRenderedComponent<SystemSettings> cut, string label) =>
        cut.FindAll(".diag-item, tr, li, .ss-health-row, div").Where(e => e.Children.Length > 0 && e.TextContent.Contains(label))
            .Select(e => e.Closest(".ui-check-row") ?? e)
            .OrderBy(e => e.TextContent.Length).First().TextContent;

    // The key case: a selected Sample Project with all five documents, nothing imported into the session.
    [Fact]
    public void ASelectedSampleProjectIsValidatedFromItsOwnDocuments_NotTheEmptySession()
    {
        _workspace.CurrentProject = "autorisasjon";
        Resolver("autorisasjon", "constitution.md", "spec.md", "plan.md", "tasks.md", "data-model.md");
        var cut = RunValidation(Open("ReviewContext Validation"));

        cut.WaitForAssertion(() => Text(cut).Should().Contain("Validation complete for Sample project 'autorisasjon'"));
        Text(cut).Should().NotContain("No workspace artifacts are loaded");
        Text(cut).Should().Contain("Sample project 'autorisasjon' (configured catalog, resolved on demand)");
        foreach (var file in new[] { "constitution.md", "spec.md", "plan.md", "tasks.md", "data-model.md" })
            Row(cut, file).Should().Contain("Loaded");
        // Metrics are read from real documents, so they are observations — not "Not evaluated", not zero-as-pass.
        Row(cut, "Requirements With Tests").Should().NotContain("Not evaluated");
        cut.Markup.Should().NotContain("Source document not present for the current project.");
    }

    // Partial project: the missing documents are named as absent from the project, and their metrics not evaluated.
    [Fact]
    public void APartialProjectMarksOnlyItsMissingDocuments()
    {
        _workspace.CurrentProject = "autorisasjon";
        Resolver("autorisasjon", "constitution.md", "plan.md", "tasks.md");
        var cut = RunValidation(Open("ReviewContext Validation"));

        Row(cut, "spec.md").Should().Contain("Not in this project");
        Row(cut, "constitution.md").Should().Contain("Loaded");
        Row(cut, "Requirements Linked to User Stories %").Should().Contain("Not evaluated");
    }

    // No project and nothing imported: nothing is inspected, and nothing reads as a healthy PASS.
    [Fact]
    public void WithNoProjectNothingIsEvaluated()
    {
        var cut = RunValidation(Open("ReviewContext Validation"));

        Text(cut).Should().Contain("No current project is selected and no artifacts are imported, so nothing was evaluated.");
        Row(cut, "Requirements").Should().Contain("Not evaluated");
        Row(cut, "Constitution Loaded").Should().Contain("Not evaluated");
    }

    // Runtime Diagnostics: the selected project and the (empty) session are different rows, and neither is a warning.
    [Fact]
    public void RuntimeDiagnosticsSeparatesTheSelectedProjectFromSessionArtifacts()
    {
        _workspace.CurrentProject = "autorisasjon";
        Resolver("autorisasjon", "constitution.md", "spec.md", "plan.md", "tasks.md", "data-model.md");
        var cut = Open("Runtime Diagnostics");

        cut.WaitForAssertion(() => Text(cut).Should().Contain("Sample project 'autorisasjon' (configured catalog, resolved on demand)"));
        Text(cut).Should().Contain("Selected project").And.Contain("Session artifacts").And.Contain("None imported");
        Text(cut).Should().NotContain("No workspace loaded");
    }

    // Impact Analysis and Documentation Drift query the backend for the selected project; they read no document and no session
    // slot. A sample project with an empty session therefore meets their prerequisite.
    [Fact]
    public void ImpactAnalysisAndSpecDriftFollowTheSelectedProject_NotTheEmptySession()
    {
        _workspace.CurrentProject = "autorisasjon";
        Resolver("autorisasjon", "constitution.md", "spec.md", "plan.md", "tasks.md", "data-model.md");
        var cut = Open("Runtime Diagnostics");

        cut.WaitForAssertion(() => Text(cut).Should().Contain("Reads the backend requirements and trace links for project 'autorisasjon'"));
        Text(cut).Should().NotContain("no workspace is loaded").And.NotContain("spec.md is not loaded");
        AnalysisRow(cut, "Impact Analysis").Should().NotContain("Unavailable");
        AnalysisRow(cut, "Documentation Drift").Should().NotContain("Unavailable");
    }

    // Imported session documents with a selected project: the same project-scoped prerequisite, met.
    [Fact]
    public void AnImportedProjectMeetsTheSamePrerequisite()
    {
        _workspace.CurrentProject = "imported-project";
        _workspace.Set(WorkspaceArtifactKind.Specification, "# Spec");
        var cut = Open("Runtime Diagnostics");

        cut.WaitForAssertion(() => Text(cut).Should().Contain("for project 'imported-project'"));
        AnalysisRow(cut, "Documentation Drift").Should().NotContain("Unavailable");
    }

    // No project: the one missing prerequisite is named, even when session artifacts exist (the pages need a slug).
    [Fact]
    public void WithoutAProjectTheMissingPrerequisiteIsTheProject()
    {
        _workspace.Set(WorkspaceArtifactKind.Specification, "# Spec");
        var cut = Open("Runtime Diagnostics");

        cut.WaitForAssertion(() => AnalysisRow(cut, "Impact Analysis").Should().Contain("No project is selected."));
        AnalysisRow(cut, "Documentation Drift").Should().Contain("No project is selected.");
        Text(cut).Should().NotContain("spec.md is not loaded");
    }

    // A project switch is read at render time, so the rows cannot keep the previous project.
    [Fact]
    public void AProjectSwitchUpdatesTheRows()
    {
        _workspace.CurrentProject = "autorisasjon";
        Resolver("autorisasjon", "spec.md");
        var cut = Open("Runtime Diagnostics");
        cut.WaitForAssertion(() => Text(cut).Should().Contain("for project 'autorisasjon'"));

        _workspace.CurrentProject = "other-project";
        cut.Render();

        cut.WaitForAssertion(() => AnalysisRow(cut, "Impact Analysis").Should().Contain("for project 'other-project'"));
        AnalysisRow(cut, "Documentation Drift").Should().NotContain("autorisasjon");
    }

    private static string AnalysisRow(IRenderedComponent<SystemSettings> cut, string name) =>
        cut.FindAll("tr, .diag-item, li, div").Where(e => e.Children.Length > 0 && e.TextContent.Contains(name) && e.TextContent.Contains("project"))
            .OrderBy(e => e.TextContent.Length).First().TextContent;

    // A local, unpublished run has no build/commit/package-root metadata and an empty legacy document store: facts,
    // not missing capabilities — they are shown as not evaluated and never raise the overall status.
    [Fact]
    public void SystemDiagnosticsTreatsLocalLifecycleGapsAsNeutral()
    {
        var cut = Open("System Diagnostics");
        cut.WaitForAssertion(() => Text(cut).Should().Contain("Stored Project Documents (backend store)"));

        Row(cut, "Build").Should().Contain("Not configured").And.NotContain("Unavailable");
        Row(cut, "Commit").Should().Contain("Not configured").And.NotContain("Unavailable");
        Row(cut, "Package Root").Should().NotContain("Unavailable");
        // 2026-12-13 (Diagnostics overhaul): an empty backend store is an empty fact — «Empty» with the neutral «Info» status (was the
        // «Not loaded / not evaluated» badge) — and it never raises its group.
        var stored = cut.FindAll("[data-testid=diag-group]").Single(g => g.GetAttribute("data-group") == "Stored Project Documents (backend store)");
        stored.GetAttribute("data-status").Should().Be("Info");
        stored.QuerySelectorAll(".ui-check-row").Should().HaveCount(3).And.OnlyContain(r =>
            r.QuerySelector(".ui-check-row-value-text")!.TextContent == "Empty" && r.QuerySelector(".ui-check-row-status")!.TextContent.Trim() == "Info");
    }

    // A published artifact is expected to carry packaging metadata, so its absence there is still a real gap.
    [Fact]
    public void SystemDiagnosticsFlagsMissingMetadataOnAPublishedArtifact()
    {
        _published = true;
        var cut = Open("System Diagnostics");
        cut.WaitForAssertion(() => Text(cut).Should().Contain("Stored Project Documents (backend store)"));

        Row(cut, "Build").Should().Contain("Unavailable");
        Row(cut, "Commit").Should().Contain("Unavailable");
        Row(cut, "Package Root").Should().Contain("Unavailable");
    }

    // Reset Workspace clears imported artifacts only; the persisted project selection survives.
    [Fact]
    public void ResetWorkspaceKeepsTheSelectedProject()
    {
        _workspace.CurrentProject = "autorisasjon";
        _workspace.Set(WorkspaceArtifactKind.Tasks, "# Tasks");
        JSInterop.Setup<bool>("confirm", _ => true).SetResult(true);
        var cut = Open("Runtime Diagnostics");

        // 2026-12-13 (Diagnostics overhaul): sentence case, inside the collapsed «Developer actions» (the details body is in the DOM).
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=runtime-reset-workspace]").Should().ContainSingle());
        cut.Find("[data-testid=runtime-reset-workspace]").TextContent.Trim().Should().Be("Reset workspace");
        cut.Find("[data-testid=runtime-reset-workspace]").Click();

        cut.WaitForAssertion(() => _workspace.Get(WorkspaceArtifactKind.Tasks).Should().BeNull());
        _workspace.CurrentProject.Should().Be("autorisasjon", "the selected project is persisted identity, not session state");
    }

    // 2026-12-13 (Diagnostics overhaul; user screenshot: «Overall Status: Warning» beside «Warnings 0»): the headline comes from the counts.
    [Fact]
    public void RuntimeDiagnosticsHeadlineNeverClaimsAWarningThatIsNotCounted()
    {
        var cut = Open("Runtime Diagnostics");

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=diag-headline]").Should().ContainSingle());
        cut.FindAll("[data-testid=diag-warning-count]").Should().BeEmpty("nothing in an empty session is a warning");
        cut.Find("[data-testid=diag-headline]").TextContent.Should().NotContainEquivalentOf("warning");
        cut.Find("[data-testid=diag-summary]").TextContent.Should().NotContain("Overall Status");
        cut.FindAll(".ss-health-sev").Should().BeEmpty("rows use the kit CheckRow, statuses in sentence case");
        Text(cut).Should().NotContain("NOT EVALUATED").And.NotContain("Runtime Summary");
    }

    // Empty facts read «Info» and «not run» reads «Not run» — neither is «Not evaluated» nor a problem; healthy groups start closed.
    [Fact]
    public void RuntimeDiagnosticsGroupsAndEmptyStates()
    {
        var cut = Open("Runtime Diagnostics");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=diag-group]").Should().NotBeEmpty());

        var groups = cut.FindAll("[data-testid=diag-group]").ToDictionary(g => g.GetAttribute("data-group")!);
        groups.Keys.Should().Contain(["Workspace", "Markdown engine", "Runtime services", "Analysis sessions", "Application"]);
        groups["Runtime services"].HasAttribute("open").Should().BeFalse("all services answered: the group starts closed");
        groups["Runtime services"].QuerySelector(".diag-group-line")!.TextContent.Should().Be("5 passed");
        var selected = cut.FindAll("[data-testid=diag-row]").First(r => r.QuerySelector(".ui-check-row-label")!.TextContent == "Selected project");
        selected.QuerySelector(".ui-check-row-status")!.TextContent.Trim().Should().Be("Info");
        var traceability = cut.FindAll("[data-testid=diag-row]").First(r => r.QuerySelector(".ui-check-row-label")!.TextContent == "Requirements Traceability");
        traceability.QuerySelector(".ui-check-row-status")!.TextContent.Trim().Should().Be("Not run");
        var imported = cut.FindAll("[data-testid=diag-row]").First(r => r.QuerySelector(".ui-check-row-id")?.TextContent == "WorkspaceArtifactRepository");
        imported.QuerySelector(".ui-check-row-label")!.TextContent.Should().Be("Imported files", "a plain label first, the class name under it");
    }

    // Developer actions come after the checks, start closed, and a destructive action does nothing when the confirmation is declined.
    [Fact]
    public void RuntimeDeveloperActionsAreLastCollapsedAndAskFirst()
    {
        _workspace.Set(WorkspaceArtifactKind.Tasks, "# Tasks");
        JSInterop.Setup<bool>("confirm", _ => true).SetResult(false);
        var cut = Open("Runtime Diagnostics");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=runtime-dev-actions]").Should().ContainSingle());

        var actions = cut.Find("[data-testid=runtime-dev-actions]");
        actions.HasAttribute("open").Should().BeFalse("developer actions start collapsed");
        cut.Markup.IndexOf("data-testid=\"runtime-dev-actions\"", StringComparison.Ordinal)
            .Should().BeGreaterThan(cut.Markup.LastIndexOf("data-testid=\"diag-group\"", StringComparison.Ordinal), "the actions come after every group");
        cut.Markup.IndexOf("data-testid=\"runtime-export\"", StringComparison.Ordinal)
            .Should().BeLessThan(cut.Markup.IndexOf("data-testid=\"diag-group\"", StringComparison.Ordinal), "Export sits in the summary, above the checks");
        actions.QuerySelectorAll(".ui-btn").Select(b => b.TextContent.Trim())
            .Should().Equal("Reset workspace", "Clear runtime sessions", "Clear analysis sessions", "Clear caches");
        actions.QuerySelectorAll(".ui-btn").Should().OnlyContain(b => b.ClassList.Contains("ui-btn-secondary") && b.ClassList.Contains("ui-color-danger"),
            "danger outline, not full red");

        cut.Find("[data-testid=runtime-reset-workspace]").Click();

        JSInterop.Invocations.Should().Contain(i => i.Identifier == "confirm");
        _workspace.Get(WorkspaceArtifactKind.Tasks).Should().NotBeNull("declined: nothing is cleared");
        cut.FindAll("[data-testid=diag-message]").Should().BeEmpty();
    }

    private sealed class FakeResolver(string slug, IReadOnlyDictionary<string, string> files) : ISampleProjectDocumentResolver
    {
        private static string File(ExplorerDocumentType type) => type switch
        {
            ExplorerDocumentType.Constitution => "constitution.md",
            ExplorerDocumentType.Specification => "spec.md",
            ExplorerDocumentType.Plan => "plan.md",
            ExplorerDocumentType.Tasks => "tasks.md",
            _ => "data-model.md",
        };

        public Task<SampleProjectDocumentResult> ResolveAsync(string projectSlug, ExplorerDocumentType documentType, CancellationToken cancellationToken = default) =>
            Task.FromResult(projectSlug == slug && files.TryGetValue(File(documentType), out var content)
                ? SampleProjectDocumentResult.Success(projectSlug, documentType, File(documentType), content)
                : SampleProjectDocumentResult.MissingDocument(projectSlug, documentType, File(documentType)));

        public Task<IReadOnlyList<SampleProjectDto>> GetAvailableProjectsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SampleProjectDto>>([new SampleProjectDto(slug, "Autorisasjon", "", "", "", false, [])]);

        public string? GetSelectedProject() => slug;
        public void SetSelectedProject(string? projectSlug) { }
        public void ClearProjectCache(string projectSlug) { }
    }

    private sealed class TestHostEnvironment : IWebAssemblyHostEnvironment
    {
        public string Environment { get; set; } = "Development";
        public string BaseAddress { get; set; } = "http://localhost:5173/";
    }

    private sealed class AdminApiHandler(Func<bool> published) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = (request.RequestUri?.AbsolutePath ?? "") switch
            {
                "/api/admin/system-settings" => """
                    {
                      "application": { "applicationName": "BirkNext", "environment": "Development", "version": "1.0.0", "packageMode": "Local" },
                      "frontend": { "frontendBaseUrl": "http://localhost:5173", "apiBaseUrl": "http://localhost:5000", "graphQlEndpoint": "http://localhost:5000/graphql", "environmentName": "Development", "staticHostingMode": true },
                      "backend": { "backendBaseUrl": "http://localhost:5000", "aspNetCoreEnvironment": "Development", "listeningUrls": "http://localhost:5000", "corsAllowedOrigins": "http://localhost:5173" },
                      "database": { "mode": "Local", "host": "localhost", "port": 5432, "databaseName": "test", "username": "test", "provider": "Postgres", "migrationStatus": "Up to date" },
                      "runtime": { "composeProjectName": "birknext", "expectedDatabaseVolume": "birknext_pgdata", "packageMode": "Local", "runningFromPublishedArtifact": {{PUBLISHED}} },
                      "logging": { "provider": "Console", "minimumLevel": "Information" },
                      "maintenance": { "resetAllowed": true, "databaseMode": "Local", "resetNotAllowedReason": "" },
                      "featureVisibility": { "adminSystemSettings": true },
                      "azureDevOps": { "enabled": false, "patConfigured": false }
                    }
                    """.Replace("{{PUBLISHED}}", published() ? "true" : "false"),
                "/api/admin/editable-settings" => """
                    {
                      "featureVisibility": { "platform": [{ "key": "AdminSystemSettings", "label": "System Settings", "value": true, "locked": true }], "core": [], "advanced": [] },
                      "logging": { "minimumLevel": "Information", "seqUrl": "" },
                      "admin": { "showDiagnostics": true }
                    }
                    """,
                _ => "[]",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
