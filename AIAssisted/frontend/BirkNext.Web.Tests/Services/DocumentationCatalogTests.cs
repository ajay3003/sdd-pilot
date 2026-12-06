using BirkNext.Web.Services;
using Xunit;

namespace BirkNext.Web.Tests.Services;

public sealed class DocumentationCatalogTests
{
    private static DocumentationFeature Feature(string id = "alpha", string label = "Alpha", string route = "/alpha", string anchor = "alpha") =>
        new(id, label, route, anchor, "Analysis");

    [Fact]
    public void Current_navigation_is_documented_and_routes_are_real()
    {
        var findings = DocumentationCatalog.Check(DocumentationCatalog.CurrentNavigation, DocumentationCatalog.Features,
            DocumentationCatalog.DiscoverRoutes(typeof(BirkNext.Web.Pages.UserGuide).Assembly),
            ["overview", "concepts", "getting-started", "source-analysis", "technology-coverage", "environment-analysis", "traceability", "quality-reviews", "pipeline", "testing", "system-settings", "feature-matrix", "workflows", "where", "scenarios", "discovery", "validation", "faq", "glossary", "ecosystem", "optional-capabilities", "feature-details", "about"],
            DocumentationCatalog.SettingsSections, DocumentationCatalog.TargetEnvironmentTabs, DocumentationCatalog.SourceAnalysisDomains,
            DocumentationCatalog.ReadGuideSource(typeof(BirkNext.Web.Pages.UserGuide).Assembly));
        Assert.DoesNotContain(findings, f => f.Severity == "Fail");
    }

    [Fact]
    public void Missing_current_feature_documentation_is_a_failure()
    {
        var findings = Check([Feature()], []);
        Assert.Contains(findings, f => f.Category == "Feature coverage" && f.FeatureId == "alpha" && f.Severity == "Fail");
    }

    [Fact]
    public void Invalid_route_and_missing_anchor_are_reported()
    {
        var findings = Check([Feature()], [Feature()], routes: ["/elsewhere"], anchors: []);
        Assert.Contains(findings, f => f.Category == "Routes");
        Assert.Contains(findings, f => f.Category == "Anchors");
    }

    [Fact]
    public void Stable_feature_id_allows_display_label_rename()
    {
        var findings = Check([Feature(label: "Renamed")], [Feature(label: "Old label")]);
        Assert.DoesNotContain(findings, f => f.Severity == "Fail" && (f.Category is "Feature coverage" or "Route mismatch"));
    }

    [Fact]
    public void Legacy_reference_duplicate_ids_and_orphan_docs_are_detected()
    {
        var findings = Check([Feature(), Feature()], [Feature(), Feature("retired", "Retired", "/retired")], guideText: ["QA Auditor"]);
        Assert.Contains(findings, f => f.Category == "Registry");
        Assert.Contains(findings, f => f.Category == "Orphan documentation");
        Assert.Contains(findings, f => f.Category == "Legacy terminology");
    }

    [Fact]
    public void Missing_settings_target_tab_and_source_domain_are_detected()
    {
        var findings = Check([], [], settingsDocs: [], targetTabDocs: [], sourceDomainDocs: []);
        Assert.Contains(findings, f => f.Category == "System Settings" && f.Message.Contains("General"));
        Assert.Contains(findings, f => f.Category == "Target Environment tabs" && f.Message.Contains("Authentication"));
        Assert.Contains(findings, f => f.Category == "Source Analysis domains" && f.Message.Contains("CI/CD"));
    }

    [Fact]
    public void Guide_source_broken_routes_and_anchors_are_detected()
    {
        var findings = DocumentationCatalog.Check([], [], [], [], [], [], [], ["<a href=\"/missing\">route</a><a href=\"#gone\">anchor</a>"]);
        Assert.Contains(findings, f => f.Category == "Cross-links" && f.Route == "/missing");
        Assert.Contains(findings, f => f.Category == "Anchors" && f.DocumentSection == "gone");
    }

    // ── 2026-12-06 (System Settings leftovers): every routable page is documented; redirect-only addresses are not pages ──────────────────────

    private static readonly System.Reflection.Assembly Web = typeof(BirkNext.Web.Pages.UserGuide).Assembly;

    [Fact]
    public void Every_routable_page_has_a_documentation_entry_and_every_settings_section_is_documented()
    {
        var findings = DocumentationCatalog.Check(DocumentationCatalog.CurrentNavigation, DocumentationCatalog.Features, DocumentationCatalog.DiscoverRoutes(Web), [],
            DocumentationCatalog.DocumentedSettingsSections, DocumentationCatalog.DocumentedTargetEnvironmentTabs, DocumentationCatalog.DocumentedSourceAnalysisDomains,
            null, DocumentationCatalog.DiscoverPages(Web), DocumentationCatalog.InPagePages);
        Assert.Empty(findings.Where(f => f.Severity != "Pass" && f.Category is "Pages" or "System Settings" or "Orphan documentation").Select(f => f.Message));
        Assert.Contains(findings, f => f.Category == "Pages" && f.Severity == "Pass");
    }

    [Theory]
    [InlineData("/technical-testing/integrations")]
    [InlineData("/release-readiness")]
    [InlineData("/manual-testing/execute")]
    [InlineData("/critical-e2e-regression")]
    [InlineData("/getting-started")]
    [InlineData("/technical-testing/assess")]
    [InlineData("/project-scopes")]
    [InlineData("/")]
    public void A_redirect_only_page_is_not_a_page_to_document(string route)
    {
        Assert.DoesNotContain(DocumentationCatalog.DiscoverPages(Web), page => page.Contains(route));
        Assert.Contains(route, DocumentationCatalog.DiscoverRoutes(Web));
        Assert.DoesNotContain(DocumentationCatalog.InPagePages, p => p.Route == route);
    }

    [Fact]
    public void An_undocumented_page_fails_an_alias_route_is_covered_and_an_in_page_entry_must_exist()
    {
        var findings = DocumentationCatalog.Check([Feature()], [Feature()], ["/alpha", "/alpha-old", "/beta"], ["alpha"], pages: [["/alpha", "/alpha-old"], ["/beta"]], pageDocs: []);
        Assert.Contains(findings, f => f.Category == "Pages" && f.Severity == "Fail" && f.Route == "/beta");
        Assert.DoesNotContain(findings, f => f.Category == "Pages" && f.Route == "/alpha"); // a page is documented through any of its routes

        findings = DocumentationCatalog.Check([Feature()], [Feature()], ["/alpha", "/beta"], ["alpha"], pages: [["/alpha"], ["/beta"]],
            pageDocs: [new("/beta", "Beta."), new("/gone", "Gone.")]);
        Assert.DoesNotContain(findings, f => f.Category == "Pages" && f.Route == "/beta" && f.Severity == "Fail");
        Assert.Contains(findings, f => f.Category == "Pages" && f.Route == "/gone" && f.Message.Contains("does not exist"));
    }

    [Fact]
    public void A_documented_page_opened_from_other_pages_is_not_an_orphan()
    {
        var findings = Check([], [Feature("retired", "Retired", "/retired")]);
        Assert.Contains(findings, f => f.Category == "Orphan documentation");
        findings = DocumentationCatalog.Check([], [Feature("retired", "Retired", "/retired")], ["/retired"], ["retired"], pageDocs: [new("/retired", "Opened from another page.")]);
        Assert.DoesNotContain(findings, f => f.Category == "Orphan documentation");
    }

    /// <summary>A page marked redirect-only must really only redirect, and every in-page entry has a real one-line description.</summary>
    [Fact]
    public void Redirect_only_pages_navigate_away_and_in_page_entries_are_described()
    {
        var root = BirkNext.Web.Tests.Pages.SystemSettingsQualityGuardTests.FrontendRoot();
        var marked = Directory.GetFiles(Path.Combine(root, "BirkNext.Web"), "*.razor", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("[BirkNext.Web.Services.RedirectOnlyPage]")).ToList();
        Assert.True(marked.Count >= 10, "the retired addresses are marked");
        foreach (var file in marked)
        {
            var text = File.ReadAllText(file);
            Assert.True(text.Contains("NavigateTo(") && !text.Contains("<PageHeader"), $"{Path.GetFileName(file)} is marked redirect-only but does more than redirect");
        }
        foreach (var page in DocumentationCatalog.InPagePages)
            Assert.True(page.Purpose.Length is > 30 and < 260 && page.Purpose.EndsWith('.'), $"{page.Route} needs a one-line description");
    }

    private static IReadOnlyList<DocumentationFinding> Check(IEnumerable<DocumentationFeature> current,
        IEnumerable<DocumentationFeature> docs, IEnumerable<string>? routes = null, IEnumerable<string>? anchors = null,
        IEnumerable<string>? settingsDocs = null, IEnumerable<string>? targetTabDocs = null,
        IEnumerable<string>? sourceDomainDocs = null, IEnumerable<string>? guideText = null) =>
        DocumentationCatalog.Check(current, docs, routes ?? ["/alpha", "/retired"], anchors ?? ["alpha"],
            settingsDocs ?? DocumentationCatalog.SettingsSections, targetTabDocs ?? DocumentationCatalog.TargetEnvironmentTabs,
            sourceDomainDocs ?? DocumentationCatalog.SourceAnalysisDomains, guideText);
}
