using System.Net;
using System.Text;
using BirkNext.Web.Pages.Admin;
using BirkNext.Web.Services;
using Bunit;
using Microsoft.AspNetCore.Components;
using FluentAssertions;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

public partial class SystemSettingsEnvironmentDiagnosticsTests : BunitContext
{
    private readonly AdminApiHandler _handler = new();

    public SystemSettingsEnvironmentDiagnosticsTests()
    {
        JSInterop.Setup<string?>("birkNextStorage.getItem", _ => true).SetResult(null);
        var httpClient = new HttpClient(_handler)
        {
            BaseAddress = new Uri("http://localhost:5000/")
        };

        Services.AddSingleton(new AdminApiService(httpClient));
        Services.AddSingleton(httpClient);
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
        Services.AddSingleton<WorkspaceArtifactRepository>();
        Services.AddSingleton<IWorkspaceArtifactRepository>(sp => sp.GetRequiredService<WorkspaceArtifactRepository>());
        Services.AddSingleton<IWorkspaceSessionService>(sp => sp.GetRequiredService<WorkspaceArtifactRepository>());
        Services.AddSingleton<IWorkspaceStateManager, WorkspaceStateManager>();
        Services.AddSingleton<IWorkspaceArtifactStatusService, WorkspaceArtifactStatusService>();
        Services.AddSingleton<IDashboardSnapshotService, DashboardSnapshotService>();
        Services.AddScoped<RuntimeReviewSessionService>();
        Services.AddScoped<QualityReviewSessionService>();
        Services.AddScoped<ApplicationRuntimeResetService>();
        Services.AddScoped<IExtractionSessionService, ExtractionSessionService>();
        Services.AddSingleton<IFrontendAnalysisSettingsService, FrontendAnalysisSettingsService>();
        // The Frontend Testing Capabilities pane hosts the browser automation diagnostic card.
        Services.AddSingleton(Moq.Mock.Of<IBrowserAutomationDiagnosticApiService>());
        Services.AddSingleton<ITargetEnvironmentDetectionApiService, TargetEnvironmentDetectionApiService>();
    }

    [Fact]
    public void InitialPageState_ShowsNotRunAndNoFail()
    {
        var cut = RenderEnvironmentDiagnostics();

        // 2026-12-13 (Diagnostics overhaul): the kit StatusSummary says «Not run yet» (was the «Overall Status: Not Run» pill).
        cut.Find("[data-testid=diag-headline]").TextContent.Should().Be("Not run yet");
        cut.Markup.Should().Contain("Diagnostics have not been executed yet.");
        cut.Markup.Should().NotContain(">Fail<");
    }

    [Fact]
    public void DiagnosticsExecutedSuccessfully_RendersStatusSummaryAndSections()
    {
        _handler.EnvironmentDiagnosticsJson = SuccessfulDiagnosticsJson;
        var cut = RenderEnvironmentDiagnostics();

        ClickRunDiagnostics(cut);

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Diagnostics completed"));
        cut.Markup.Should().Contain("6 checks executed");
        cut.Markup.Should().Contain("4 passed");
        cut.Markup.Should().Contain("1 warnings");
        cut.Markup.Should().Contain("0 failed");
        cut.Markup.Should().Contain("1 unavailable");
        cut.Markup.Should().Contain("Environment");
        cut.Markup.Should().Contain("Database");
        cut.Markup.Should().Contain("Backend / API");
        cut.Markup.Should().Contain("Workspace");
        cut.Markup.Should().Contain("ReviewContext");
        cut.Markup.Should().Contain("Export / Reports");
        cut.Markup.Should().Contain("Hosting Environment");
        cut.Markup.Should().Contain("Database Reachable");
        cut.Markup.Should().Contain("Backend Reachable");
        cut.Markup.Should().Contain("Workspace Persistence Tables");
        cut.Markup.Should().Contain("ReviewContext Available");
    }

    [Fact]
    public void ZeroChecks_RendersUnavailableAndNeverFail()
    {
        _handler.EnvironmentDiagnosticsJson = ZeroChecksDiagnosticsJson;
        var cut = RenderEnvironmentDiagnostics();

        ClickRunDiagnostics(cut);

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("0 checks executed"));
        cut.Markup.Should().Contain("Unavailable");
        cut.Markup.Should().Contain("No diagnostics returned for this section.");
        cut.Markup.Should().NotContain(">Fail<");
        // 2026-12-13 (Diagnostics overhaul): no checks is neither a pass nor a failure — not a green «completed» alert, not a red headline.
        cut.Find("[data-testid=diag-message]").GetAttribute("data-severity").Should().Be("Info");
        cut.Find("[data-testid=diag-summary]").GetAttribute("data-status").Should().NotBe("Passed").And.NotBe("Failed");
    }

    [Fact]
    public void ProjectCompatibilityRunsFromSystemSettingsAndShowsScenarioStates()
    {
        _handler.ProjectCompatibilityJson = """
            {"runId":"00000000-0000-0000-0000-000000000001","startedAt":"2026-10-08T12:00:00Z","completedAt":"2026-10-08T12:00:01Z","overallStatus":0,"scenarios":[{"name":"Renamed Markdown documents","status":0,"expectedBehavior":"Roles remain discoverable.","observedBehavior":"Role and fingerprint set unchanged.","durationMilliseconds":2}]}
            """;
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => FindButton(cut, "Project Compatibility").Should().NotBeNull());
        FindButton(cut, "Project Compatibility")!.Click();
        cut.Markup.Should().Contain("isolated in-memory archives");
        cut.Markup.Should().Contain("does not change the current workspace");
        FindButton(cut, "Run compatibility diagnostics")!.Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Renamed Markdown documents"));
        cut.Markup.Should().Contain("Role and fingerprint set unchanged.");
        cut.Markup.Should().Contain("Pass");
    }

    [Fact]
    public void MarkdownDiagnostics_AreSeparateSystemSettingsEntriesAndExplainTheirScopes()
    {
        var cut = Render<SystemSettings>();
        FindButton(cut, "Content Integrity")!.Click();
        // 2026-12-14 (Content Integrity overhaul): the kit «Run check» button; the scope (changes nothing) is in the intro.
        cut.Find("[data-testid=cint-run]").TextContent.Should().Contain("Run check");
        cut.Find("[data-testid=cint-intro]").TextContent.Should().Contain("changes nothing in your workspace");
        FindButton(cut, "Explorer Text Coverage")!.Click();
        // 2026-12-14 (Explorer Text Coverage overhaul): the kit «Run check» button; the scope (changes nothing) is in the intro and the
        // meaning of Missing (a defect) is in «How to read this page».
        cut.Find("[data-testid=etc-run]").TextContent.Should().Contain("Run check");
        cut.Find("[data-testid=etc-intro]").TextContent.Should().Contain("changes nothing in your workspace");
        cut.Find("[data-testid=etc-how-to-read]").TextContent.Should().Contain("Supported text with no place in the Explorer. This is a defect");
        DocumentationCatalog.SettingsGroups.Single(g => g.Label == DocumentationCatalog.DiagnosticsGroup).Items.Select(i => i.Label)
            .Should().ContainInOrder("Project Compatibility", "Content Integrity", "Explorer Text Coverage");
    }

    [Fact]
    public void ContentIntegrity_RendersRawCanonicalAndParserEvidence()
    {
        _handler.ContentIntegrityJson = """
            {"runId":"00000000-0000-0000-0000-000000000001","startedAt":"2026-10-08T12:00:00Z","completedAt":"2026-10-08T12:00:01Z","overallStatus":0,"documents":[{"displayName":"generated.md","artifactRole":"Plan","safeRelativePath":"docs/generated.md","archiveBytes":120,"archiveChars":120,"archiveLines":6,"archiveSha256":"abcdef1234567890","archiveCanonicalSha256":"abcdef1234567890","storedBytes":120,"storedChars":120,"storedLines":6,"storedSha256":"abcdef1234567890","storedCanonicalSha256":"abcdef1234567890","exactMatch":true,"canonicalMatch":true,"rawImportStatus":"Exact","parserReachedEof":true,"parserConsumedChars":120,"parserConsumedLines":6,"lastProcessedLine":6,"lastProcessedHeading":"Rollback","parserWarnings":[],"startMarkerPreserved":true,"middleMarkerPreserved":true,"endMarkerPreserved":true,"potentialTruncation":false,"status":0}]}
            """;
        var cut = Render<SystemSettings>();
        FindButton(cut, "Content Integrity")!.Click();
        cut.Find("[data-testid=cint-run]").Click();

        // 2026-12-14 (Content Integrity overhaul): the same evidence in plain words — the headline from the counts, the file's label, its
        // five stages, and the raw import status, reader line and markers in its collapsed technical details.
        cut.WaitForAssertion(() => cut.Find("[data-testid=cint-headline]").TextContent.Should().Be("1 Markdown file checked · nothing changed or cut off"));
        cut.Find("[data-testid=cint-count-failed]").TextContent.Trim().Should().Be("0 changed or cut off");
        cut.Find("details[data-testid=cint-group]").TriggerEvent("ondetailstoggle", new BirkNext.Ui.DetailsToggleEventArgs { Open = true });
        cut.Find("[data-testid=cint-filter]").Change(BirkNext.Web.Services.ContentIntegrityPresentation.FilterAll);
        var row = cut.Find("[data-testid=cint-file]");
        row.QuerySelector(".cint-file-name")!.TextContent.Should().Be("generated.md");
        row.QuerySelector("[data-testid=cint-file-label]")!.TextContent.Trim().Should().Be("Unchanged");
        row.QuerySelectorAll("li.ui-stage").Select(s => s.GetAttribute("data-state")).Should().Equal("Done", "Done", "Done", "Done", "NotApplicable");
        var tech = row.QuerySelector("details.cint-file-tech")!.TextContent;
        tech.Should().Contain("Exact").And.Contain("last line 6").And.Contain("start kept");
    }

    [Fact]
    public void ExplorerCoverage_RendersMissingRangesAndCanFilterSourceBlocks()
    {
        _handler.ExplorerCoverageJson = """
            {"runId":"00000000-0000-0000-0000-000000000001","startedAt":"2026-10-08T12:00:00Z","completedAt":"2026-10-08T12:00:01Z","overallStatus":3,"documents":[{"artifactRole":"Plan","displayName":"delivery-plan.md","sourceBlockCount":2,"representedDirectlyCount":1,"representedStructurallyCount":0,"intentionallyIgnoredCount":0,"unsupportedCount":0,"missingCount":1,"status":3,"blocks":[{"blockId":"Plan:0:a","startLine":4,"endLine":4,"blockType":"Text","sourceFingerprint":"a","preview":"Rollback procedure","classification":4,"destination":null,"reason":"No model or source-note destination exists.","ruleId":null},{"blockId":"Plan:1:b","startLine":5,"endLine":5,"blockType":"Text","sourceFingerprint":"b","preview":"Operations note","classification":0,"destination":"Explorer source notes (full source text)","reason":"Source note","ruleId":null}]}]}
            """;
        var cut = Render<SystemSettings>();
        FindButton(cut, "Explorer Text Coverage")!.Click();
        FindButton(cut, "Run check")!.Click();

        // 2026-12-14 (Explorer Text Coverage overhaul): the failing file opens by itself and its missing line is listed by the default
        // «Needs attention» filter, with its line range, a plain label and the reason in its technical details; «Shown» lists the other block.
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Rollback procedure"));
        cut.Find("[data-testid=etc-headline]").TextContent.Should().StartWith("1 block missing in 1 file");
        cut.Find("[data-testid=etc-group]").GetAttribute("data-status").Should().Be("Failed");
        cut.Markup.Should().Contain("Lines");
        var missing = cut.Find("[data-testid=etc-block]");
        missing.QuerySelector(".etc-lines")!.TextContent.Should().Be("4");
        missing.QuerySelector("[data-testid=etc-block-label]")!.TextContent.Should().Contain("Missing (no place in the Explorer)");
        cut.Markup.Should().Contain("No model or source-note destination exists.");
        cut.Markup.Should().NotContain("Operations note", "a shown block does not need attention");
        cut.Find("[data-testid=coverage-classification-filter]").Change("shown");
        cut.Markup.Should().Contain("Operations note");
        cut.Markup.Should().NotContain("Rollback procedure");
    }

    [Fact]
    public void TimestampFormatting_UsesFormattedLocalTimestamp()
    {
        var timestamp = new DateTime(2026, 7, 3, 12, 34, 56, DateTimeKind.Utc);

        SystemSettings.FormatEnvironmentDiagnosticsTimestamp(timestamp)
            .Should().Be(timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
    }

    [Fact]
    public void SummaryRendering_UsesStatusSummaryCounts()
    {
        var report = new EnvironmentDiagnosticsReportDto
        {
            Summary = new StatusSummaryDto
            {
                PassCount = 13,
                WarningCount = 2,
                FailCount = 0,
                UnavailableCount = 0
            }
        };

        SystemSettings.BuildEnvironmentDiagnosticsSummary(report)
            .Should().Be("Diagnostics completed: 15 checks executed - 13 passed, 2 warnings, 0 failed, 0 unavailable.");
    }

    [Fact]
    public void SummaryRendering_ListsNotEvaluatedRowsApartFromExecutedChecks()
    {
        var report = new EnvironmentDiagnosticsReportDto
        {
            Summary = new StatusSummaryDto
            {
                PassCount = 20,
                WarningCount = 1,
                FailCount = 0,
                UnavailableCount = 0,
                InfoCount = 4
            }
        };

        SystemSettings.BuildEnvironmentDiagnosticsSummary(report)
            .Should().Be("Diagnostics completed: 21 checks executed - 20 passed, 1 warnings, 0 failed, 0 unavailable. 4 not evaluated by the backend.");
    }

    [Fact]
    public void BackendNotEvaluatedRows_RenderNeutral_NotUnavailable()
    {
        _handler.EnvironmentDiagnosticsJson = NotEvaluatedDiagnosticsJson;
        var cut = RenderEnvironmentDiagnostics();

        ClickRunDiagnostics(cut);

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Diagnostics completed"));
        cut.Markup.Should().Contain("2 checks executed - 2 passed, 0 warnings, 0 failed, 0 unavailable. 3 not evaluated by the backend.");
        cut.Find("[data-testid=diag-info-count]").TextContent.Should().Contain("3");
        cut.Markup.Should().Contain("Active Workspace Loaded");
        cut.Markup.Should().Contain("Current Workspace Saved/Unsaved");
        var rowBadges = cut.FindAll("[data-testid=diag-row] .ui-check-row-status").Select(badge => badge.TextContent.Trim()).ToList();
        rowBadges.Count(badge => badge == "Not evaluated").Should().Be(3);
        rowBadges.Should().NotContain("Info").And.NotContain("Unavailable");
    }

    [Fact]
    public void HtmlExport_LabelsNotEvaluatedRowsAsNotEvaluated()
    {
        var report = System.Text.Json.JsonSerializer.Deserialize<EnvironmentDiagnosticsReportDto>(NotEvaluatedDiagnosticsJson)!;

        var html = SystemSettings.BuildEnvironmentDiagnosticsHtml(report);

        html.Should().Contain(">Not evaluated</span>");
        html.Should().NotContain(">Unavailable</span>");
    }

    [Fact]
    public void EmptySectionHandling_RendersEmptySectionMessage()
    {
        _handler.EnvironmentDiagnosticsJson = ZeroChecksDiagnosticsJson;
        var cut = RenderEnvironmentDiagnostics();

        ClickRunDiagnostics(cut);

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Environment"));
        cut.Markup.Should().Contain("No diagnostics returned for this section.");
    }

    [Fact]
    public void SystemDiagnostics_RendersSharedSectionsAndSummary()
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() =>
            cut.FindAll("button").Any(button => button.TextContent.Contains("System Diagnostics"))
                .Should().BeTrue());

        cut.FindAll("button")
            .First(button => button.TextContent.Contains("System Diagnostics"))
            .Click();

        cut.Markup.Should().Contain("System Diagnostics");
        cut.Find("[data-testid=diag-total-count]").TextContent.Should().EndWith("checks run");
        cut.Markup.Should().Contain("Application");
        cut.Markup.Should().Contain("Frontend");
        cut.Markup.Should().Contain("Backend");
        cut.Markup.Should().Contain("Database");
        cut.Markup.Should().Contain("Logging");
        cut.Markup.Should().Contain("Container / Runtime");
        cut.Markup.Should().Contain("Project Documents");
    }

    [Fact]
    public void HostEnvironmentAndActiveReviewTarget_RenderAsDistinctConcepts()
    {
        JSInterop.Setup<string?>("birkNextStorage.getItem", _ => true).SetResult("""
        {
          "activeProfileId": "qa",
          "profiles": [{
            "id": "qa", "name": "QA", "environmentType": "QA",
            "targetUrl": "https://application-qa.example.test"
          }]
        }
        """);

        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Host environment"));
        cut.Markup.Should().Contain("Development");

        FindButton(cut, "Target Environments")!.Click();

        // New UI: Active card shows active target (QA), distinct from host environment (Development)
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("fa-active-card"));
        cut.Markup.Should().Contain("QA");
    }

    [Theory]
    [InlineData("General", false)]
    [InlineData("Configuration Health", false)]
    [InlineData("Feature Visibility", true)]
    [InlineData("Azure DevOps (Change Traceability)", false)]
    [InlineData("Target Environments", false)]
    [InlineData("Frontend Testing Capabilities", true)]
    [InlineData("AI", false)]
    [InlineData("Environment Diagnostics", false)]
    [InlineData("System Diagnostics", false)]
    [InlineData("Documentation Health", false)]
    [InlineData("ReviewContext Validation", false)]
    [InlineData("Runtime Diagnostics", false)]
    [InlineData("Maintenance", false)]
    public void ParentEditButton_FollowsSelectedPaneCapability(string pane, bool expected)
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, pane).Should().NotBeNull());
        FindButton(cut, pane)!.Click();

        cut.FindAll("button").Any(button => button.TextContent.Contains("Edit Settings"))
            .Should().Be(expected);
    }

    [Theory]
    [InlineData("Feature Visibility", 0)]
    [InlineData("Frontend Testing Capabilities", 4)]
    public void ParentEdit_StaysOnPaneAndActivatesExpectedControls(string pane, int fqeToggleCount)
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, pane).Should().NotBeNull());
        FindButton(cut, pane)!.Click();
        FindButton(cut, "Edit Settings")!.Click();

        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain(pane);
        FindButton(cut, "Save Settings").Should().NotBeNull();
        FindButton(cut, "Cancel").Should().NotBeNull();
        cut.FindAll(".fqe-card input[type=checkbox], .dev-diag-section input[type=checkbox]")
            .Should().HaveCount(fqeToggleCount);
    }

    [Fact]
    public void TargetEnvironments_UsesChildOwnedEditorOnly()
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, "Target Environments").Should().NotBeNull());
        FindButton(cut, "Target Environments")!.Click();

        FindButton(cut, "Edit Settings").Should().BeNull();
        FindButton(cut, "Edit Environment").Should().NotBeNull();
        FindButton(cut, "Edit Environment")!.Click();
        cut.WaitForAssertion(() => FindButton(cut, "Save changes").Should().NotBeNull());
    }

    [Fact]
    public void FqeSave_SendsOnlyChangedLayer2Preference()
    {
        var cut = EnterFqeEditMode();
        cut.FindAll(".frontend-quality-engine-settings input[type=checkbox]")[1].Change(true);
        FindButton(cut, "Save Settings")!.Click();

        cut.WaitForAssertion(() => _handler.LastSaveBody.Should().NotBeNull());
        _handler.LastSaveBody.Should().Contain("\"frontendQualityEngines\"");
        _handler.LastSaveBody.Should().Contain("\"accessibilityEnabled\":true");
        _handler.LastSaveBody.Should().NotContain("Allowed");
        _handler.LastSaveBody.Should().NotContain("Readiness");
        _handler.LastSaveBody.Should().NotContain("AuthMode");
        _handler.LastSaveBody.Should().NotContain("Available");
    }

    [Fact]
    public void FqeCancel_DiscardsDraftAndReentryUsesPersistedValue()
    {
        var cut = EnterFqeEditMode();
        cut.FindAll(".frontend-quality-engine-settings input[type=checkbox]")[1].Change(true);
        FindButton(cut, "Cancel")!.Click();
        FindButton(cut, "Edit Settings")!.Click();

        cut.FindAll(".frontend-quality-engine-settings input[type=checkbox]")[1]
            .HasAttribute("checked").Should().BeFalse();
        _handler.LastSaveBody.Should().BeNull();
    }

    [Fact]
    public void AiPlaceholder_IsCompactReadOnlyAndNavigatesToFeatureVisibility()
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, "AI").Should().NotBeNull());
        FindButton(cut, "AI")!.Click();

        cut.Markup.Should().Contain("AI settings are not available yet");
        cut.Markup.Should().Contain("currently managed through backend configuration");
        FindButton(cut, "Open Feature Visibility").Should().NotBeNull();
        FindButton(cut, "Edit Settings").Should().BeNull();
        FindButton(cut, "Save Settings").Should().BeNull();
        FindButton(cut, "Cancel").Should().BeNull();
        cut.FindAll(".ss-placeholder input, .ss-placeholder select, .ss-placeholder textarea").Should().BeEmpty();
        cut.Markup.Should().NotContain("â€");
        cut.Markup.Should().NotContain("ðŸ");

        FindButton(cut, "Open Feature Visibility")!.Click();

        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Feature Visibility");
        cut.FindAll(".fvp-title, .settings-card-title").Should().Contain(e => e.TextContent == "Feature Visibility", "the section heading is Feature Visibility");
    }

    private IRenderedComponent<SystemSettings> EnterFqeEditMode()
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, "Frontend Testing Capabilities").Should().NotBeNull());
        FindButton(cut, "Frontend Testing Capabilities")!.Click();
        FindButton(cut, "Edit Settings")!.Click();
        cut.FindAll(".frontend-quality-engine-settings input[type=checkbox]").Should().HaveCount(4);
        return cut;
    }

    private static AngleSharp.Dom.IElement? FindButton(IRenderedComponent<SystemSettings> cut, string text) =>
        cut.FindAll("button").FirstOrDefault(button => button.TextContent.Contains(text));

    private IRenderedComponent<SystemSettings> RenderEnvironmentDiagnostics()
    {
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() =>
            cut.FindAll("button").Any(button => button.TextContent.Contains("Environment Diagnostics"))
                .Should().BeTrue());

        cut.FindAll("button")
            .First(button => button.TextContent.Contains("Environment Diagnostics"))
            .Click();

        return cut;
    }

    private static void ClickRunDiagnostics(IRenderedComponent<SystemSettings> cut)
    {
        cut.FindAll("button")
            .First(button => button.TextContent.Contains("Run Diagnostics"))
            .Click();
    }

    private sealed class TestHostEnvironment : IWebAssemblyHostEnvironment
    {
        public string Environment { get; set; } = "Development";
        public string BaseAddress { get; set; } = "http://localhost:5173/";
    }

    private sealed class AdminApiHandler : HttpMessageHandler
    {
        public string EnvironmentDiagnosticsJson { get; set; } = SuccessfulDiagnosticsJson;
        public string ProjectCompatibilityJson { get; set; } = "{}";
        public string ContentIntegrityJson { get; set; } = "{}";
        public string ExplorerCoverageJson { get; set; } = "{}";
        public string EditableJson { get; set; } = EditableSettingsJson;
        /// <summary>The system settings answer (2026-12-04: Maintenance on, as the panes below assume; a test can switch it off).</summary>
        public string SettingsJson { get; set; } = SystemSettingsJson;
        public string? LastSaveBody { get; private set; }
        /// <summary>Configuration Health's answer, and every path asked (2026-12-06: the overview Refresh reads it again).</summary>
        public string ConfigurationHealthJson { get; set; } = "[]";
        public List<string> Paths { get; } = [];
        public string ConfigurationAccessJson { get; set; } = """{ "allowed": true, "reason": "Local system configuration: loopback-only Development backend." }""";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            lock (Paths) Paths.Add(path);
            if (path == "/api/admin/system-settings" && request.Method == HttpMethod.Post)
            {
                LastSaveBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"success\":true,\"message\":\"Saved.\"}", Encoding.UTF8, "application/json")
                };
            }

            var json = path switch
            {
                "/api/admin/system-settings" => SettingsJson,
                "/api/admin/editable-settings" => EditableJson,
                "/api/admin/configuration-access" => ConfigurationAccessJson,
                "/api/admin/configuration-health" => ConfigurationHealthJson,
                "/api/frontend-quality-engines/status" => FrontendQualityStatusJson,
                "/api/admin/environment-diagnostics" => EnvironmentDiagnosticsJson,
                "/api/system-diagnostics/project-compatibility/run" => ProjectCompatibilityJson,
                "/api/system-diagnostics/markdown/content-integrity/run" => ContentIntegrityJson,
                "/api/system-diagnostics/markdown/explorer-coverage/run" => ExplorerCoverageJson,
                _ => "[]"
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    private const string SystemSettingsJson = """
        {
          "application": { "applicationName": "BirkNext", "environment": "Development", "version": "1.0.0", "packageMode": "Local" },
          "frontend": { "frontendBaseUrl": "http://localhost:5173", "apiBaseUrl": "http://localhost:5000", "graphQlEndpoint": "http://localhost:5000/graphql", "environmentName": "Development", "staticHostingMode": true },
          "backend": { "backendBaseUrl": "http://localhost:5000", "aspNetCoreEnvironment": "Development", "listeningUrls": "http://localhost:5000", "corsAllowedOrigins": "http://localhost:5173" },
          "database": { "mode": "Local", "host": "localhost", "port": 5432, "databaseName": "test", "username": "test", "provider": "Postgres", "migrationStatus": "Up to date" },
          "runtime": { "composeProjectName": "birknext", "expectedDatabaseVolume": "birknext_pgdata", "packageMode": "Local", "runningFromPublishedArtifact": false },
          "logging": { "provider": "Console", "minimumLevel": "Information" },
          "maintenance": { "resetAllowed": true, "databaseMode": "Local", "resetNotAllowedReason": "" },
          "featureVisibility": { "adminSystemSettings": true, "maintenance": true, "maintenanceReason": "Maintenance is on until 11:00, or until a reset." },
          "azureDevOps": { "enabled": false, "patConfigured": false }
        }
        """;

    private const string EditableSettingsJson = """
        {
          "featureVisibility": {
            "platform": [{ "key": "AdminSystemSettings", "label": "System Settings", "value": true, "locked": true }],
            "core": [],
            "advanced": []
          },
          "logging": { "minimumLevel": "Information", "seqUrl": "" },
          "admin": { "showDiagnostics": true },
          "frontendQualityEngines": {
            "browserRuntimeEnabled": true,
            "accessibilityEnabled": false,
            "lighthouseEnabled": true,
            "passiveSecurityEnabled": false
          }
        }
        """;

    private const string FrontendQualityStatusJson = """
        {
          "checkedAtUtc": "2026-07-03T12:34:56Z",
          "engines": [
            { "engineId": 0, "displayName": "Browser Runtime", "layer1Allowed": true, "layer2Enabled": true, "layer3Readiness": { "engineId": 0, "isAvailable": true, "checkedAtUtc": "2026-07-03T12:34:56Z" }, "authModeSupported": true, "available": true, "reasons": [0] },
            { "engineId": 1, "displayName": "Accessibility", "layer1Allowed": true, "layer2Enabled": false, "layer3Readiness": { "engineId": 1, "isAvailable": false, "statusReason": "disabled", "checkedAtUtc": "2026-07-03T12:34:56Z" }, "authModeSupported": true, "available": false, "reasons": [2] },
            { "engineId": 2, "displayName": "Lighthouse", "layer1Allowed": true, "layer2Enabled": true, "layer3Readiness": { "engineId": 2, "isAvailable": true, "checkedAtUtc": "2026-07-03T12:34:56Z" }, "authModeSupported": false, "available": true, "reasons": [0] },
            { "engineId": 3, "displayName": "Passive Web Security", "layer1Allowed": false, "layer2Enabled": false, "layer3Readiness": { "engineId": 3, "isAvailable": false, "statusReason": "disabled", "checkedAtUtc": "2026-07-03T12:34:56Z" }, "authModeSupported": false, "available": false, "reasons": [1,2] }
          ]
        }
        """;

    private const string SuccessfulDiagnosticsJson = """
        {
          "generatedAt": "2026-07-03T12:34:56Z",
          "environment": "Development",
          "overallStatus": "Warning",
          "summary": { "passCount": 4, "warningCount": 1, "failCount": 0, "unavailableCount": 1, "overallStatus": "Warning" },
          "sections": [
            { "title": "Environment", "description": "Environment checks", "status": "Pass", "items": [{ "name": "Hosting Environment", "value": "Development", "status": "Pass", "description": "Development", "recommendation": "", "isRequired": true }], "isRequired": true },
            { "title": "Database", "description": "Database checks", "status": "Pass", "items": [{ "name": "Database Reachable", "value": "Connected successfully", "status": "Pass", "description": "Connected successfully", "recommendation": "", "isRequired": true }], "isRequired": true },
            { "title": "Backend / API", "description": "Backend checks", "status": "Pass", "items": [{ "name": "Backend Reachable", "value": "http://localhost:5000", "status": "Pass", "description": "http://localhost:5000", "recommendation": "", "isRequired": true }], "isRequired": true },
            { "title": "Workspace", "description": "Workspace checks", "status": "Warning", "items": [{ "name": "Workspace Persistence Tables", "value": "Missing optional data", "status": "Warning", "description": "Missing optional data", "recommendation": "Review workspace storage", "isRequired": false }], "isRequired": false },
            { "title": "ReviewContext", "description": "ReviewContext checks", "status": "Unavailable", "items": [{ "name": "ReviewContext Available", "value": "Active browser state unavailable", "status": "Unavailable", "description": "Active browser state unavailable", "recommendation": "", "isRequired": false }], "isRequired": false },
            { "title": "Export / Reports", "description": "Export checks", "status": "Pass", "items": [{ "name": "JSON Export", "value": "Available", "status": "Pass", "description": "Available", "recommendation": "", "isRequired": false }], "isRequired": false }
          ]
        }
        """;

    private const string NotEvaluatedDiagnosticsJson = """
        {
          "generatedAt": "2026-07-03T12:34:56Z",
          "environment": "Development",
          "overallStatus": "Pass",
          "summary": { "passCount": 2, "warningCount": 0, "failCount": 0, "unavailableCount": 0, "infoCount": 3, "overallStatus": "Pass" },
          "sections": [
            { "title": "Database", "description": "Database checks", "status": "Pass", "items": [{ "name": "Required Tables Exist", "value": "All required core tables verified", "status": "Pass", "description": "All required core tables verified", "recommendation": "", "isRequired": false }], "isRequired": false },
            { "title": "Workspace", "description": "Workspace checks", "status": "Pass", "items": [
              { "name": "Active Workspace Loaded", "value": "Not evaluated by backend diagnostics", "status": "Info", "description": "Not evaluated by backend diagnostics", "recommendation": "", "isRequired": false },
              { "name": "Workspace Persistence Tables", "value": "public.saved_workspaces and public.saved_workspace_artifacts exist", "status": "Pass", "description": "exist", "recommendation": "", "isRequired": false },
              { "name": "Current Workspace Saved/Unsaved", "value": "Not evaluated by backend diagnostics", "status": "Info", "description": "Not evaluated by backend diagnostics", "recommendation": "", "isRequired": false }
            ], "isRequired": false },
            { "title": "ReviewContext", "description": "ReviewContext checks", "status": "Info", "items": [{ "name": "ReviewContext Available", "value": "Not evaluated by backend diagnostics", "status": "Info", "description": "Not evaluated by backend diagnostics", "recommendation": "", "isRequired": false }], "isRequired": false }
          ]
        }
        """;

    private const string ZeroChecksDiagnosticsJson = """
        {
          "generatedAt": "2026-07-03T12:34:56Z",
          "environment": "Development",
          "overallStatus": "Unavailable",
          "summary": { "passCount": 0, "warningCount": 0, "failCount": 0, "unavailableCount": 0, "overallStatus": "Unavailable" },
          "sections": [
            { "title": "Environment", "description": "Environment checks", "status": "Unavailable", "items": [], "isRequired": true },
            { "title": "Database", "description": "Database checks", "status": "Unavailable", "items": [], "isRequired": true },
            { "title": "Backend / API", "description": "Backend checks", "status": "Unavailable", "items": [], "isRequired": true },
            { "title": "Workspace", "description": "Workspace checks", "status": "Unavailable", "items": [], "isRequired": false },
            { "title": "ReviewContext", "description": "ReviewContext checks", "status": "Unavailable", "items": [], "isRequired": false },
            { "title": "Export / Reports", "description": "Export checks", "status": "Unavailable", "items": [], "isRequired": false }
          ]
        }
        """;

    [Fact]
    public void SectionChoice_IsUrlState_SoDeepLinksAndBackForwardAgree()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => FindButton(cut, "Performance Test Engines").Should().NotBeNull());

        FindButton(cut, "Performance Test Engines")!.Click();

        navigation.Uri.Should().EndWith("admin/system-settings?section=performance-test-engines");
        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Performance Test Engines");

        // Back to the Target Environments deep link (what Back, or the sidebar shortcut, does).
        navigation.NavigateTo("admin/system-settings?section=target-environments");

        cut.WaitForAssertion(() => cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Target Environments"));
    }

    [Fact]
    public void The_header_never_says_all_clear_while_git_sources_lists_missing_prerequisites_and_counts_failed_checks_as_issues()
    {
        var git = new Moq.Mock<IGitSourcesApiService>();
        git.Setup(g => g.StatusAsync(Moq.It.IsAny<CancellationToken>())).ReturnsAsync((new BirkNext.GitSources.GitConnectionStatus
        {
            State = BirkNext.GitSources.GitConnectionState.NotConfigured,
            Diagnostics = [new("enabled", "Azure environment", BirkNext.GitSources.GitCheckState.Missing, "Disabled."),
                new("client-id", "App registration", BirkNext.GitSources.GitCheckState.Missing, "Not set.")],
        }, (string?)null));
        Services.AddSingleton(git.Object);
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-config-health]").GetAttribute("data-state").Should().NotBe("clear"));
        cut.Find("[data-testid=ss-config-health]").TextContent.Should().Contain("Git Sources not set up", "missing prerequisites stay visible next to other issues").And.NotContain("All clear");
    }
}
