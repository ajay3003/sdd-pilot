using BirkNext.Applicability;
using BirkNext.Technology;
using BirkNext.Web.Layout;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Layout;

/// <summary>
/// Sidebar as a compact navigation surface: [icon] [label] [status] rows, collapsible sections that never hide the current
/// page, statuses from the shared applicability evaluation (no hard-coded M2LB or Azure), and refresh on project changes.
/// </summary>
public sealed class NavMenuLayoutTests : BunitContext
{
    private sealed class MutableCoverageApi : ITechnologyCoverageApiService
    {
        public ProjectTechnologyCoverage? Coverage { get; set; }
        public Task<ProjectTechnologyCoverage?> GetAsync(string environmentId, CancellationToken ct = default) => Task.FromResult(Coverage);
    }

    private readonly MutableCoverageApi _api = new();
    private readonly Mock<ICurrentWorkspaceProjection> _workspace = new() { CallBase = true };
    private CurrentWorkspaceSnapshot _snapshot = CurrentWorkspaceSnapshot.None();
    private FrontendAnalysisProfile? _profile = new() { Id = "env", Name = "Env" };

    public NavMenuLayoutTests()
    {
        Services.AddSingleton<FeatureVisibilityService>();
        // The full catalog layout: the All Modules workspace (no longer the default — Manual Testing is).
        Services.AddSingleton(AllModulesWorkspace.State());
    }

    private void RegisterApplicability()
    {
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(() => new FrontendAnalysisContext { ActiveProfile = _profile });
        Services.AddSingleton(context.Object);
        _workspace.Setup(w => w.GetAsync()).ReturnsAsync(() => _snapshot);
        Services.AddSingleton(_workspace.Object);
        Services.AddSingleton<ITechnologyCoverageApiService>(_api);
        Services.AddSingleton(Mock.Of<IFrontendAnalysisSettingsService>());
        Services.AddScoped<ProjectApplicabilityState>();
    }

    private static ProjectTechnologyCoverage Snapshot(List<DetectedTechnology>? technologies = null, List<string>? extensions = null) => new()
    {
        EnvironmentId = "env", SourceSnapshotId = Guid.NewGuid(), SourceArchive = "src.zip",
        Source = new SourceTechnologyCoverage { Technologies = technologies ?? [], Capabilities = [] },
        DomainExtensions = extensions ?? [],
    };

    private static DetectedTechnology Tech(string id, string name, TechnologyArea area) =>
        new(id, name, area, BirkNext.Applicability.DetectionConfidence.Confirmed, 1, ["file"]);

    private static string? Status(IRenderedComponent<NavMenu> cut, string reviewId) =>
        cut.FindAll($"[data-testid=nav-applicability-{reviewId}]").SingleOrDefault()?.TextContent;

    [Fact]
    public void Rows_AreIconLabelStatus_InThatOrder_WithFullLabelAsTitle()
    {
        RegisterApplicability();
        var cut = Render<NavMenu>();
        cut.WaitForAssertion(() => Status(cut, "quality-review").Should().Be("No evidence"));

        var link = cut.Find("a[href='integration-quality-review']");
        link.Children.Select(c => c.ClassName?.Split(' ')[0]).Should().StartWith(["nav-icon", "nav-label", "nav-applicability"]);
        link.QuerySelector(".nav-label")!.TextContent.Should().Be("Integration Quality Review");
        link.GetAttribute("title").Should().Be("Integration Quality Review");
        cut.Find("a[href='task-alignment']").GetAttribute("title").Should().Be("Task Alignment Review: tasks checked against the Specification and Success Criteria; no source code is read");
        cut.FindAll("a[href='implementation-traceability']").Should().BeEmpty("Change Traceability is off unless explicitly enabled");
    }

    [Fact]
    public void Status_IsSpokenInFullWords_AndTheShortBadgeIsHiddenFromScreenReaders()
    {
        RegisterApplicability();
        _api.Coverage = Snapshot();
        var cut = Render<NavMenu>();
        cut.WaitForAssertion(() => Status(cut, "dependency-review").Should().Be("N/A"));

        var link = cut.Find("a[href='dependency-review']");
        link.QuerySelector(".nav-applicability")!.GetAttribute("aria-hidden").Should().Be("true");
        link.QuerySelector(".visually-hidden")!.TextContent.Should().Be(", Not applicable");
        link.QuerySelector(".nav-applicability")!.GetAttribute("title").Should().StartWith("Not applicable to this project.");
    }

    [Fact]
    public void NeutralStates_StayDistinct()
    {
        RegisterApplicability();
        _api.Coverage = Snapshot(
        [
            Tech("lang.java", "Java", TechnologyArea.Language),
            Tech("dependency.maven", "Maven / Gradle", TechnologyArea.Dependency),
            Tech("pipeline.github-actions", "GitHub Actions", TechnologyArea.Pipeline),
            Tech("cloud.aws", "Amazon Web Services", TechnologyArea.Cloud),
        ]);
        var cut = Render<NavMenu>();
        cut.WaitForAssertion(() => Status(cut, "azure-environment").Should().Be("Unavailable", "product availability outranks applicability"));

        Status(cut, "quality-review").Should().Be("No evidence");
        Status(cut, "pipeline-review").Should().Be("Partial");
        Status(cut, "frontend-quality-review").Should().Be("N/A");
        Status(cut, "api-quality-review").Should().Be("N/A", "an analyzed snapshot without an API");
        cut.Find("[data-testid=nav-applicability-quality-review]").GetAttribute("data-kind").Should().Be("NoEvidence");
        cut.Find("[data-testid=nav-applicability-frontend-quality-review]").GetAttribute("data-kind").Should().Be("NotApplicable");
        cut.Find("[data-testid=nav-applicability-azure-environment]").GetAttribute("title").Should().Contain("not currently available for normal use");
    }

    [Fact]
    public void SecurityClassification_ShowsExtension_OnlyWhenTheExtensionIsExplicitlyEnabled()
    {
        RegisterApplicability();
        _api.Coverage = Snapshot();
        var cut = Render<NavMenu>();
        cut.WaitForAssertion(() => Status(cut, "security-classification-review").Should().Be("N/A"));
        cut.Find("a[href='security-classification-review']").TextContent.Should().NotContain("M2LB").And.NotContain("Extension");

        _api.Coverage = Snapshot(extensions: [DomainExtensionIds.M2lbChildSecurityClassification]);
        _workspace.Raise(w => w.Changed += null);

        cut.WaitForAssertion(() => Status(cut, "security-classification-review").Should().Be("Extension"));
        var badge = cut.Find("[data-testid=nav-applicability-security-classification-review]");
        badge.GetAttribute("title").Should().StartWith("Provided by a project-specific extension enabled for this project.");
        cut.Find("a[href='security-classification-review'] .nav-label").TextContent.Should().Be("M01 – Gradert tilgang (Kode 6/7)");
        cut.Find("a[href='security-classification-review'] .nav-label").ClassList.Should().Contain("nav-label-wrap", "the canonical name wraps instead of being cut off");
    }

    [Fact]
    public void EnvironmentAnalysis_NamesAzure_OnlyWhenAzureEvidenceExists()
    {
        RegisterApplicability();
        _api.Coverage = Snapshot([Tech("cloud.azure", "Microsoft Azure", TechnologyArea.Cloud)]);
        var cut = Render<NavMenu>();

        cut.WaitForAssertion(() => Status(cut, "azure-environment").Should().Be("Unavailable", "an unavailable feature never reads as a provider overlay"));
        cut.Find("a[href='azure-environment'] .nav-label").TextContent.Should().Be("Environment Analysis");
        cut.Find("a[href='azure-environment'] .visually-hidden").TextContent.Should().Be(", Feature unavailable");

        _api.Coverage = Snapshot([Tech("lang.java", "Java", TechnologyArea.Language)]);
        _workspace.Raise(w => w.Changed += null);
        cut.WaitForAssertion(() => Status(cut, "azure-environment").Should().Be("Unavailable"));
    }

    [Fact]
    public void EmptyWorkspace_IsNavigable_WithTruthfulNeutralStatuses()
    {
        _profile = null;
        RegisterApplicability();
        var cut = Render<NavMenu>();

        cut.WaitForAssertion(() => Status(cut, "quality-review").Should().Be("No evidence"));
        Status(cut, "security-classification-review").Should().Be("N/A");
        Status(cut, "azure-environment").Should().Be("Unavailable");
        Status(cut, "api-quality-review").Should().Be("Setup");
        cut.Find("[data-testid=nav-applicability-api-quality-review]").GetAttribute("data-kind").Should().Be("Setup");
        cut.FindAll(".nav-status-extension, .nav-status-provider").Should().BeEmpty();
        cut.FindAll("a[href='admin/system-settings']").Should().ContainSingle();
    }

    [Fact]
    public void DocumentOnlyProject_ShowsNeutralStates_AndNoBadgeForAnApplicableReview()
    {
        _snapshot = BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Docs", "docs", "Docs", WorkspaceArtifactType.Specification, WorkspaceArtifactType.Plan);
        RegisterApplicability();
        var cut = Render<NavMenu>();

        cut.WaitForAssertion(() => Status(cut, "dependency-review").Should().Be("No evidence"));
        Status(cut, "quality-review").Should().BeNull("an applicable review needs no badge");
        cut.FindAll(".nav-applicability").Select(b => b.GetAttribute("data-kind"))
            .Should().OnlyContain(k => k == "NoEvidence" || k == "Setup" || k == "NotApplicable" || k == "Unavailable");
    }

    [Fact]
    public void SectionHeadings_AreButtonsThatCollapseTheirGroup()
    {
        var cut = Render<NavMenu>();
        var quality = cut.Find("[data-testid=nav-section-quality-testing]");

        quality.TagName.Should().Be("BUTTON");
        quality.GetAttribute("aria-controls").Should().Be("nav-section-quality-testing");
        quality.GetAttribute("aria-expanded").Should().Be("false", "a group that is neither the view's first nor holds the current page starts closed");
        cut.Find("#nav-section-quality-testing").HasAttribute("hidden").Should().BeTrue();
        var sourceBefore = cut.Find("#nav-section-source-review").HasAttribute("hidden");

        quality.Click();

        cut.Find("[data-testid=nav-section-quality-testing]").GetAttribute("aria-expanded").Should().Be("true");
        cut.Find("#nav-section-quality-testing").HasAttribute("hidden").Should().BeFalse();
        cut.Find("#nav-section-source-review").HasAttribute("hidden").Should().Be(sourceBefore, "other sections are unaffected");

        cut.Find("[data-testid=nav-section-quality-testing]").Click();
        cut.Find("#nav-section-quality-testing").HasAttribute("hidden").Should().BeTrue();
    }

    [Fact]
    public void CollapseState_SurvivesARemount_ForTheSession()
    {
        var first = Render<NavMenu>();
        var before = first.Find("[data-testid=nav-section-source-review]").GetAttribute("aria-expanded");
        first.Find("[data-testid=nav-section-source-review]").Click();
        first.Dispose();

        var second = Render<NavMenu>();
        second.Find("[data-testid=nav-section-source-review]").GetAttribute("aria-expanded").Should().Be(before == "true" ? "false" : "true", "the person's choice is remembered");
    }

    [Fact]
    public void NavigatingIntoACollapsedSection_ExpandsIt_AndMarksTheRowActive()
    {
        var cut = Render<NavMenu>();
        cut.Find("#nav-section-quality-testing").HasAttribute("hidden").Should().BeTrue("closed by default");

        Services.GetRequiredService<NavigationManager>().NavigateTo("test-data");

        cut.WaitForAssertion(() => cut.Find("#nav-section-quality-testing").HasAttribute("hidden").Should().BeFalse());
        cut.Find("[data-testid=nav-section-quality-testing]").GetAttribute("aria-expanded").Should().Be("true");
        cut.Find("a[href='test-data']").ClassList.Should().Contain("active");
        cut.FindAll("a.active").Should().ContainSingle();
    }

    [Fact]
    public void CurrentSection_IsExpandedOnFirstRender_EvenIfPreviouslyCollapsed()
    {
        Services.GetRequiredService<NavigationSectionState>().Toggle("admin");
        Services.GetRequiredService<NavigationManager>().NavigateTo("admin/system-settings");

        var cut = Render<NavMenu>();

        cut.Find("#nav-section-admin").HasAttribute("hidden").Should().BeFalse();
    }

    [Fact]
    public void FeatureVisibility_StillDecidesWhichRowsExist_IndependentOfCollapse()
    {
        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto { CriticalE2ERegression = false });
        var cut = Render<NavMenu>();

        cut.FindAll("a[href='ui-test-automation']").Should().BeEmpty();
        cut.FindAll("a[href='dependency-review']").Should().ContainSingle("unsupported/N/A reviews stay visible");
    }

    [Fact]
    public void SectionToggle_DoesNotCloseTheMobileMenu()
    {
        var cut = Render<NavMenu>();
        cut.Find("[data-testid=nav-section-quality-testing]").Click();
        cut.Find(".nav-scrollable").ClassList.Should().NotContain("collapse");
    }

    [Fact]
    public void Catalog_ResolvesSections_ForPrefixAndExactRoutes()
    {
        NavigationCatalog.SectionFor("dashboard/details")!.Id.Should().Be("getting-started");
        NavigationCatalog.SectionFor("ui-test-automation")!.Id.Should().Be("quality-testing");
        NavigationCatalog.SectionFor("admin/system-settings")!.Id.Should().Be("admin", "the Target Environments deep link never claims the System Settings page");
        NavigationCatalog.SectionFor("plan-explorer/extra").Should().BeNull("exact-match rows do not claim sub-paths");
        NavigationCatalog.Sections.SelectMany(s => s.Items).Select(i => i.Route).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Sections_FollowTheDeliveryConversation_WorkspaceFirst_HelpLast()
    {
        var cut = Render<NavMenu>();

        cut.FindAll("button.nav-section").Select(b => b.GetAttribute("data-testid")!["nav-section-".Length..]).Should().Equal(
            "getting-started", "delivery-reporting", "document-review", "traceability", "source-review", "manual-testing-workspace", "technical-testing-workspace", "tools", "quality-testing", "extensions", "admin");
        cut.FindAll("button.nav-section").Select(b => b.TextContent.Trim()).Should().Equal(
            "Workspace", "Delivery Management", "Specifications & Planning", "Traceability & Impact", "Source & Architecture", "Manual Testing", "Technical Testing", "Verktøy", "Quality & Testing", "Prosjektutvidelser", "Help & Settings");
    }

    [Theory]
    [InlineData("getting-started", new[] { "dashboard", "all-modules", "system-understanding", "project-import", "sources", "demo-projects", NavigationCatalog.TargetEnvironmentsRoute })]
    [InlineData("delivery-reporting", new[] { NavigationCatalog.DeliverySnapshotsRoute, NavigationCatalog.DeliveryOverviewRoute, "delivery-reporting" })]
    [InlineData("document-review", new[] { "specification-explorer", "constitution-explorer", "dpia-explorer", "change-review", "data-model-explorer", "plan-explorer", "task-explorer", "quality/document", "task-alignment", "documentation-drift" })]
    [InlineData("traceability", new[] { "artifact-traceability", "correlation-review", "snapshots" })] // Impact Analysis is optional and off by default
    [InlineData("source-review", new[] { "source-analysis", "schema-studio", "generated-documentation-explorer", "generated-documentation-health", "technology-coverage", "azure-environment" })]
    // The Manual Testing workspace: home, then its three stages in the tester's order (Plan & prepare is Test Plan Suggestions, moved here).
    [InlineData("manual-testing-workspace", new[] { "manual-testing", "manual-testing/discover", "manual-testing/plan" })]
    // The Technical Testing workspace (2026-12-06): home, then Finn og forstå, Planlegg og klargjør and Testplaner, as in Manual Testing.
    [InlineData("technical-testing-workspace", new[] { "technical-testing", "technical-testing/discover", "technical-testing/plan", "technical-testing/plans" })]
    [InlineData("quality-testing", new[] { "test-coverage-review", "code-risk-review", "test-data", "integration-suites", "execution-results", "parquet-viewer", "integration-topology", "integration-journeys", "ui-test-automation" })]
    // 2026-12-11: Verktøy (the tools a technical tester runs) — Performance Test Review, with its automated testplans.
    [InlineData("tools", new[] { "api-quality-review", "api-quality-review/contracts", "integration-quality-review", "frontend-quality-review", "performance-test-review", "pipeline-review", "dependency-review" })]
    [InlineData("extensions", new[] { "security-classification-review", "extensions/skolenaervaer" })]
    [InlineData("admin", new[] { "user-guide", "admin/system-settings", "logging", "workspace-transfer" })]
    public void Rows_AreOrderedFromPrerequisiteToConsumer(string section, string[] routes)
    {
        var cut = Render<NavMenu>();

        cut.FindAll($"#nav-section-{section} a.nav-link").Select(a => a.GetAttribute("href")).Should().Equal(routes);
    }

    [Fact]
    public void TraceabilitySection_ListsRequirementsThenChangeTraceability_WhenChangeTraceabilityIsEnabled()
    {
        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto { ImplementationTraceability = true, ImpactAnalysis = true });
        var cut = Render<NavMenu>();
        cut.Find("a[href='implementation-traceability']").GetAttribute("title").Should().StartWith("Change Traceability: Azure DevOps work items");

        cut.FindAll("#nav-section-traceability a.nav-link").Select(a => a.GetAttribute("href")).Should()
            .Equal("artifact-traceability", "implementation-traceability", "impact-analysis", "correlation-review", "snapshots");
    }

    [Fact]
    public void EveryRowAppearsOnce_AndSourceAnalysisIsOnlyAnInput()
    {
        var routes = NavigationCatalog.Sections.SelectMany(s => s.Items).Select(i => i.Route).ToList();

        routes.Should().OnlyHaveUniqueItems();
        NavigationCatalog.Sections.Where(s => s.Items.Any(i => i.Route == "source-analysis")).Select(s => s.Id).Should().Equal("source-review");
        NavigationCatalog.Sections.Where(s => s.Items.Any(i => i.Route == "schema-studio")).Select(s => s.Id).Should().Equal("source-review");
        NavigationCatalog.Sections.Where(s => s.Items.Any(i => i.Route == "security-classification-review")).Select(s => s.Id).Should().Equal("extensions");
        NavigationCatalog.Sections.Select(s => s.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void TargetEnvironments_IsADeepLinkIntoSystemSettings_NotASecondPage()
    {
        var cut = Render<NavMenu>();

        var link = cut.Find("#nav-section-getting-started a[href='admin/system-settings?section=target-environments']");
        link.QuerySelector(".nav-label")!.TextContent.Should().Be("Target Environments");
        link.GetAttribute("title").Should().Contain("opens System Settings");
        cut.FindAll("#nav-section-admin a[href='admin/system-settings']").Should().ContainSingle("System Settings stays under Help & Settings");
        DocumentationCatalog.NormalizeRoute(NavigationCatalog.TargetEnvironmentsRoute).Should().Be("/admin/system-settings");
    }

    [Fact]
    public void Groups_HaveMeaningfulAccessibleNames()
    {
        var cut = Render<NavMenu>();

        cut.Find("#nav-section-getting-started").GetAttribute("role").Should().Be("group");
        cut.Find("#nav-section-getting-started").GetAttribute("aria-label").Should().Be("Workspace navigation group");
        cut.Find("#nav-section-delivery-reporting").GetAttribute("aria-label").Should().Be("Delivery Management navigation group");
    }

    [Fact]
    public void SecurityClassification_KeepsItsExtensionApplicability_InTheExtensionsGroup()
    {
        RegisterApplicability();
        _api.Coverage = Snapshot(extensions: [DomainExtensionIds.M2lbChildSecurityClassification]);
        var cut = Render<NavMenu>();

        cut.WaitForAssertion(() => cut.Find("#nav-section-extensions [data-testid=nav-applicability-security-classification-review]").TextContent.Should().Be("Extension"));
    }

    [Fact]
    public void ASectionWithoutVisibleRows_IsNotShown()
    {
        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto
        {
            SpecificationExplorer = false, ConstitutionExplorer = false, DpiaExplorer = false, ChangeReview = false, DataModelExplorer = false, PlanExplorer = false, TaskExplorer = false,
        });
        var cut = Render<NavMenu>();

        cut.FindAll("#nav-section-document-review a.nav-link").Select(a => a.GetAttribute("href")).Should()
            .Equal("quality/document", "task-alignment", "documentation-drift");
        cut.FindAll("[data-testid=nav-section-source-review]").Should().ContainSingle("Technology Coverage is always visible");
    }

    private static IReadOnlyList<string> CurrentRows(IRenderedComponent<NavMenu> cut) =>
        cut.FindAll("a.nav-link.active").Select(a => a.GetAttribute("href")!).ToList();

    [Fact]
    public void TargetEnvironmentsShortcut_IsCurrentOnlyWhileItsSettingsSectionIsActive()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=target-environments");
        var cut = Render<NavMenu>();

        CurrentRows(cut).Should().Equal([NavigationCatalog.TargetEnvironmentsRoute], "the shortcut, not System Settings as well");
        cut.Find($"a[href='{NavigationCatalog.TargetEnvironmentsRoute}']").GetAttribute("aria-current").Should().Be("page");
        cut.Find("#nav-section-getting-started").HasAttribute("hidden").Should().BeFalse();

        navigation.NavigateTo("admin/system-settings?section=performance-test-engines");

        cut.WaitForAssertion(() => CurrentRows(cut).Should().Equal("admin/system-settings"));
        cut.Find($"a[href='{NavigationCatalog.TargetEnvironmentsRoute}']").HasAttribute("aria-current").Should().BeFalse();
        cut.FindAll("[aria-current=page]").Should().ContainSingle();
    }

    [Theory]
    [InlineData("admin/system-settings", "admin/system-settings")]
    [InlineData("admin/system-settings?section=maintenance", "admin/system-settings")]
    [InlineData("admin/system-settings?section=target-environments&tab=auth", NavigationCatalog.TargetEnvironmentsRoute)]
    [InlineData("dashboard/details", "dashboard")]
    [InlineData("plan-explorer", "plan-explorer")]
    [InlineData("generated-documentation-health", "generated-documentation-health")]
    [InlineData("test-data", "test-data")]
    [InlineData("code-risk-review", "code-risk-review")]
    [InlineData("integration-quality-review", "integration-quality-review")]
    [InlineData("extensions/skolenaervaer", "extensions/skolenaervaer")]
    [InlineData("admin/system-settings?section=target-environments&tab=integrations", NavigationCatalog.TargetEnvironmentsRoute)]
    [InlineData("admin/system-settings?section=target-environments&tab=external", NavigationCatalog.TargetEnvironmentsRoute)]
    public void ExactlyOneRowIsCurrent_ForEachLocation(string location, string expected)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(location);
        var cut = Render<NavMenu>();

        CurrentRows(cut).Should().Equal(expected);
    }

    // ── Audited ownership and sequence (prerequisites before consumers; relative facts, not pixel positions) ─────────────────

    private static List<string> RoutesOf(string sectionId) => NavigationCatalog.Sections.Single(s => s.Id == sectionId).Items.Select(i => i.Route).ToList();

    [Fact]
    public void QualityTesting_PlansAndPreparesBeforeTargetBoundRuns_AndEndsWithCriticalE2E()
    {
        var routes = RoutesOf("quality-testing");
        bool TargetBound(string route) => NavigationCatalog.Sections.SelectMany(s => s.Items).Single(i => i.Route == route).ReviewId is { } id
            && ReviewCatalog.Find(id)?.Requires.Any(c => c is Capability.BrowserTarget or Capability.ApiTarget) == true;
        var firstTargetBound = routes.FindIndex(TargetBound);

        firstTargetBound.Should().BeGreaterThan(0);
        routes.IndexOf("test-coverage-review").Should().BeLessThan(firstTargetBound, "test inventory and gaps are source-only planning");
        routes.IndexOf("code-risk-review").Should().BeLessThan(firstTargetBound, "code risk triage reads only the source snapshot");
        routes.IndexOf("test-data").Should().BeLessThan(firstTargetBound, "Test Data is a prerequisite of the runs that need test identities/assets")
            .And.BeLessThan(routes.IndexOf("ui-test-automation"));
        // 2026-12-11: IQR moved to «Verktøy» with the other tools (in the Technical Testing order); Topology stays here as its prerequisite.
        routes.Should().NotContain("integration-quality-review");
        RoutesOf("tools").Should().Equal(WorkspaceViews.ToolRoutes, "All Modules lists the tools in the Technical Testing sidebar's order");
        routes.Last().Should().Be("ui-test-automation");
    }

    [Fact]
    public void SourceSnapshotConsumers_AreUnderSourceReview_AndDocumentOnlyComparisonsStayInDocumentReview()
    {
        NavigationCatalog.SectionFor(NavigationCatalog.GeneratedDocumentationHealthRoute)!.Id.Should().Be("source-review");
        NavigationCatalog.SectionFor(NavigationCatalog.GeneratedDocumentationExplorerRoute)!.Id.Should().Be("source-review");
        NavigationCatalog.SectionFor("documentation-drift")!.Id.Should().Be("document-review", "it compares documents only and never reads source");
        NavigationCatalog.SectionFor("artifact-traceability")!.Id.Should().Be("traceability");
        NavigationCatalog.SectionFor("code-risk-review")!.Id.Should().Be("quality-testing");
        NavigationCatalog.SectionFor("test-data")!.Id.Should().Be("quality-testing");
        RoutesOf("source-review").First().Should().Be("source-analysis", "the snapshot owner precedes its consumers");
    }

    [Fact]
    public void TargetEnvironmentTabs_StayNested_AndExtensionsComeAfterGenericCapabilities()
    {
        var all = NavigationCatalog.Sections.SelectMany(s => s.Items).Select(i => i.Route).ToList();
        all.Where(r => r.Contains("tab=", StringComparison.OrdinalIgnoreCase)).Should().BeEmpty("Connected Systems, Setup Library and Integration Catalog are tabs of Target Environments");
        RoutesOf("getting-started").Should().Contain(NavigationCatalog.TargetEnvironmentsRoute);
        RoutesOf("extensions").Should().Equal("security-classification-review", "extensions/skolenaervaer");
        var ids = NavigationCatalog.Sections.Select(s => s.Id).ToList();
        ids.IndexOf("extensions").Should().BeGreaterThan(ids.IndexOf("quality-testing")).And.BeLessThan(ids.IndexOf("admin"));
    }

    [Fact]
    public void EveryPageRow_RoutesToARoutablePage()
    {
        var templates = typeof(NavMenu).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>())
            .Select(r => r.Template.Trim('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var item in NavigationCatalog.Sections.SelectMany(s => s.Items))
            templates.Should().Contain(NavigationCatalog.Split(item.Route).Path, $"{item.Label} must open a page");
    }
}
