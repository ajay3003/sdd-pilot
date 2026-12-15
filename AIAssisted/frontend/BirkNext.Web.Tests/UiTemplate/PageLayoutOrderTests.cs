using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// The 2026-12-13 layout rule (user): on a page with a main action, everything that configures or explains the action comes ABOVE the
/// button; only progress, results, history and findings come after it. Rendered order is tested per page where a render fixture exists
/// (API Quality Review, its Automated testplans, Integration Quality Review, Skolenærvær, Dependency Review, Code Risk Review, the
/// diagnostic card); this guards the markup order of every page fixed in that round, so a later edit cannot move setup below its button
/// again. See docs/testing/page-layout-audit-2026-12-13.md.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class PageLayoutOrderTests
 
    /// <summary>File, then the markers in the order they must appear (setup …, the action, results …).</summary>
    public static TheoryData<string, string[]> Pages => new()
     
          "Pages/ApiQualityReview.razor", ["data-testid=\"aqr-overview\"", "data-testid=\"aqr-target-section\"", "data-testid=\"aqr-domains\"", "data-testid=\"aqr-known-limitations\"", "data-testid=\"aqr-additional-checks\"", "data-testid=\"aqr-details\"", "data-testid=\"aqr-readiness\"", "TestId=\"aqr-readiness-details\"", "data-testid=\"aqr-run-row\"", "data-testid=\"aqr-error\""] },
          "Components/ApiTestPlansPanel.razor", ["data-testid=\"atp-apis\"", "data-testid=\"atp-run-bar\"", "TestId=\"atp-run-all-progress\"", "data-testid=\"atp-why\"", "data-testid=\"atp-cases-wrap\"", "data-testid=\"atp-unreadable\""] },
          "Pages/ContractTesting.razor", ["data-testid=\"ct-signins\"", "@RunOptions()\n            <div class=\"ct-row ct-runbar\" data-testid=\"ct-runbar\">", "data-testid=\"ct-test-table\""] },
          "Pages/IntegrationQualityReview.razor", ["data-testid=\"iqr-readiness\"", "TestId=\"iqr-limitation-details\"", "@ReviewCoverage(readiness, profile)", "@RunBar(readiness, profile, \"iqr-run\")", "TestId=\"iqr-history\""] },
          "Components/SkoleNaervaerPack.razor", ["data-testid=\"snt-default-setup\"", "data-testid=\"snt-real-calls\"", "data-testid=\"snt-run-bar\"", "data-testid=\"snt-quickrun-message\"", "data-testid=\"snt-dry-run\""] },
          "Components/SkoleNaervaerPack.razor", ["@PrerequisiteDetails(view)\n                    <section", "data-testid=\"snt-education-run\""] },
          "Components/SkoleNaervaerPack.razor", ["@RapportmottakDetails(view)\n                        @RapportmottakAction(view)", "TestId=\"snt-rapport-run\""] },
          "Pages/PerformanceTestReview.razor", ["TestId=\"pt-guided-setup\"", "data-testid=\"pt-readiness-cta\""] },
          "Pages/PerformanceTestReview.razor", ["@SetupCard()", "data-testid=\"pt-next-step\""] },
          "Pages/PerformanceTestReview.razor", ["PerformanceTestPlansPanel @ref=\"_plansPanel\"", "data-testid=\"ptp-run-progress\"", "data-testid=\"ptp-run-results\""] },
        // 2026-12-15: Dependency Review renders through the kit ReviewPage (scope → advanced → card → action → results are the template's order);
        // these markers keep the page's own slot content in that order too.
          "Pages/DependencyReview.razor", ["data-testid=\"dr-landing\"", "data-testid=\"dr-modes\"", "data-testid=\"dr-override\"", "data-testid=\"dr-landing-run\"", "data-testid=\"dr-next-action\"", "data-testid=\"dr-status\""] },
          "Pages/ProjectImport.razor", ["data-testid=\"pi-source-only-note\"", "data-testid=\"pi-choose-file\""] },
          "Pages/ProjectImport.razor", ["data-testid=\"pi-app-required\"", "data-testid=\"pi-format-required\"", "data-testid=\"pi-roles-required\"", "data-testid=\"pi-import\""] },
          "Components/GitImportWizard.razor", ["data-testid=\"giw-needs-fetch\"", "OnClick=\"ImportAsync\""] },
          "Pages/SourceManagement.razor", ["data-testid=\"sm-origin-help\"", "TestId=\"sm-check-all\"", "data-testid=\"sm-import\""] },
          "Pages/ManualTestingPlan.razor", ["data-testid=\"mtp-readiness\"", "data-testid=\"mtp-actions\""] },
          "Components/AdoExportWizard.razor", ["data-testid=\"adx-package-note\"", "data-testid=\"adx-howto-details\"", "data-testid=\"adx-boundary\"", "data-testid=\"adx-download-xlsx\"", "data-testid=\"adx-downloaded\""] },
          "Pages/TechnicalTesting.razor", ["data-testid=\"tt-next-why\"", "data-testid=\"tt-next-action\""] },
          "Pages/AiGeneratedCodeReview.razor", ["data-testid=\"aic-readiness\"", "data-testid=\"aic-inputs\"", "data-testid=\"aic-run\""] },
          "Pages/AzureEnvironmentAnalysis.razor", ["data-testid=\"az-boundary\"", "data-testid=\"az-scope\"", "data-testid=\"az-analyze\""] },
          "Pages/CorrelationReview.razor", ["data-testid=\"cr-customize\"", "id=\"cr-source-list\"", "data-testid=\"cr-reset-sources\"", "data-testid=\"cr-interpret-run\""] },
          "Pages/DeliveryReporting.razor", ["@PreviewPanel()", "data-testid=\"dlr-suggestion\"", "data-testid=\"dlr-generate-period\"", "data-testid=\"dlr-generate-run\""] },
          "Pages/SchemaStudio.razor", ["data-testid=\"ss-test-semantics\"", "TestId=\"ss-test-how\"", "data-testid=\"ss-run-scope\"", "data-testid=\"ss-run-tests\""] },
        // 2026-12-13 (Diagnostics overhaul): Runtime Diagnostics also renders its content after the status, so the Maintenance marker is the
        // one that closes its DiagnosticPageRenderer tag («ContentAfterStatus="true">»).
          "Pages/Admin/SystemSettings.razor", ["Sections=\"@MaintenanceDiagnosticSections\"", "ContentAfterStatus=\"true\">", "<DataResetPanel"] },
        // 2026-12-14: Story closure check — setup (work item), then «Check story», then the result.
          "Pages/StoryClosureCheck.razor", ["data-testid=\"scc-setup\"", "data-testid=\"scc-check\"", "data-testid=\"scc-result\""] },
        // 2026-12-14: Headless E2E — repo and problems, then «Generer», then the diff, then approver and «Godkjenn og send», then the result; on Resultater the file picker above the runs.
          "Pages/HeadlessE2e.razor", ["data-testid=\"he-review-setup\"", "data-testid=\"he-generation-problems\"", "data-testid=\"he-prepare\"", "data-testid=\"he-prepare-result\"", "TestId=\"he-approved-by\"", "data-testid=\"he-send\"", "data-testid=\"he-send-result\"", "TestId=\"he-trx\"", "data-testid=\"he-run\""] },
        // Second round (2026-12-13, the rows the first round left open).
          "Pages/ManualTestingDiscover.razor", ["data-testid=\"mtd-expected\"", "data-testid=\"mtd-detail-cases\"", "data-testid=\"mtd-detail-actions\"", "data-testid=\"mtd-detail-secondary\""] },
          "Pages/CorrelationReview.razor", ["@SourcesSection()\n                @OverviewSection()", "<RelationshipReviewIdentityPanel"] },
          "Pages/TestPlanSuggestions.razor", ["SpecificationScopePicker Changed=", "data-testid=\"tps-discover-run\"", "            @DiscoverySummary()\n            @if (_candidates.Count == 0)"] },
          "Pages/ImplementationTraceability.razor", ["<Scope>", "OnClick=\"FetchEvidence\"", "data-testid=\"it-report-actions\"", "data-testid=\"it-export-html\""] },
          "Components/Admin/SpecificationFormatSettingsCard.razor", ["data-testid=\"sfx-formats\"", "data-testid=\"sfx-impact\"", "data-testid=\"sfx-consumers\"", "data-testid=\"sfx-save-bar\"", "data-testid=\"sfx-message\"", "data-testid=\"sfx-quality\""] },
          "Components/Admin/TranslationSettingsCard.razor", ["data-testid=\"trx-settings\"", "data-testid=\"trx-advanced\"", "data-testid=\"trx-footer\"", "TestId=\"trx-test-running\"", "data-testid=\"trx-test-result\""] },
          "Pages/UiTestAutomationPlans.razor", ["data-testid=\"uta-only-suited\"", "data-testid=\"uta-tree\"", "data-testid=\"uta-link-bar\"", "data-testid=\"uta-link\"", "</ActionBar>\n                @if (_status is not null)"] },
          "Pages/ContractTesting.razor", ["data-testid=\"ct-env\"", "data-testid=\"ct-run-options\"", "data-testid=\"ct-base-path\"", "id=\"ct-base-help\""] },
        // Tool readiness (2026-12-13): on every Verktøy page the kit ReadinessCard sits directly above Run (docs/testing/tool-readiness-audit-2026-12-13.md).
          "Pages/ApiQualityReview.razor", ["@* 2026-12-13: the kit readiness card, directly above the run decision", "data-testid=\"aqr-run-row\""] },
          "Pages/FrontendQualityReview.razor", ["<ReviewPage Title=\"Frontend Quality Review\"", "<Scope>", "</GuidedStepList>", "</Scope>", "<Action Context=\"action\">", "<Extras>"] },
          "Pages/IntegrationQualityReview.razor", ["<ReviewPage Title=\"Integration Quality Review\"", "    <Scope>", "    <Action Context=\"action\">", "    <Extras>", "<History>", "</ReviewPage>"] },
          "Pages/PerformanceTestReview.razor", ["@SetupCard()", "@ReadinessSummaryCard()\n        <div class=\"ptc-next", "data-testid=\"pt-next-step\""] },
          "Pages/PipelineReview.razor", ["@ReadinessSummaryCard()\n        <section class=\"prv-evidence\"", "data-testid=\"pr-scope\""] },
          "Pages/DependencyReview.razor", ["<ReviewPage Title=\"Dependency Review\"", "    <Scope>", "    <Advanced>", "    <Action Context=\"action\">", "    <FindingsToolbar>", "    <Extras>", "    <History>", "</ReviewPage>"] },
          "Pages/MessagingReview.razor", ["<ReviewPage Title=\"Messaging Review\"", "    <Scope>", "    <Action Context=\"action\">", "    <Extras>", "</ReviewPage>"] },
    };

    [Theory]
    [MemberData(nameof(Pages))]
    public void Setup_comes_before_the_main_action_and_results_after_it(string file, string[] markers)
     
        var text = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, file)).Replace("\r\n", "\n");
        var positions = markers.Select(m => (Marker: m, At: text.IndexOf(m, StringComparison.Ordinal))).ToList();
        positions.Where(p => p.At < 0).Select(p => p.Marker).Should().BeEmpty($"every marker is in  file} (a lost control fails here)");
        positions.Select(p => p.At).Should().BeInAscendingOrder($"in  file}: setup and explanation above the main action, results after it");
    }

    /// <summary>The duplicates the first round left open: each explanation is said once (audit rows «duplicates»).</summary>
    [Theory]
    [InlineData("Pages/ContractTesting.razor", "<dt>Runs against</dt>", 0)]
    [InlineData("Pages/ContractTesting.razor", "data-testid=\"ct-base-path\"", 1)]
    [InlineData("Components/ManualTesting/AdoTransferPanel.razor", "uten testtilfelle", 1)]
    [InlineData("Components/ManualTesting/AdoTransferPanel.razor", "må eventuelt opprettes", 0)]
    [InlineData("Components/AdoExportWizard.razor", "oppretter ikke", 1)]
    [InlineData("Pages/ImplementationTraceability.razor", "Reanalyse", 0)]
    public void An_explanation_or_control_is_said_once(string file, string text, int times)
     
        var content = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, file));
        var count = 0;
        for (var at = content.IndexOf(text, StringComparison.Ordinal); at >= 0; at = content.IndexOf(text, at + text.Length, StringComparison.Ordinal)) count++;
        count.Should().Be(times, $"« text}» in  file}");
    }

    /// <summary>Tool readiness (2026-12-13): every Verktøy page shows the kit ReadinessPill in its title row (PageHeader's Status slot or the
    /// kit PageTitleRow) and a ReadinessCard sharing one ReadinessAnchor, so a pill click reaches the card.</summary>
    [Theory]
    [InlineData("Pages/ApiQualityReview.razor")]
    [InlineData("Pages/IntegrationQualityReview.razor")]
    [InlineData("Pages/PerformanceTestReview.razor")]
    [InlineData("Pages/PipelineReview.razor")]
    [InlineData("Pages/ResilienceReview.razor")]
    // Dependency Review, Gateway Review, Messaging Review and Infrastructure Review left this list on 2026-12-15: they render through the kit ReviewPage, whose ReadinessPage holds the one pill and the
    // one card (ReviewPageTests G-RV1).
    public void Every_tool_page_has_the_readiness_pill_in_its_title_row_and_the_card(string file)
     
        var text = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, file));
        text.Should().MatchRegex(@"<Status><ReadinessPill [^>]*Anchor=""_readinessAnchor""", $" file} shows the readiness in its title row");
        text.Should().Contain("<ReadinessCard ").And.Contain("Anchor=\"_readinessAnchor\"");
        text.Should().Contain("ReadinessAnchor _readinessAnchor = new()");
    }

    [Fact]
    public void The_tool_routes_are_the_pages_with_readiness()
     
        BirkNext.Web.Services.WorkspaceViews.ToolRoutes.Should().Equal("api-quality-review", "integration-quality-review", "frontend-quality-review",
            "performance-test-review", "pipeline-review", "infrastructure-review", "gateway-review", "resilience-review", "messaging-review", "dependency-review"); // a new Verktøy page gets a row above and in the theory before it
    }

    [Fact]
    public void The_kit_ActionBar_says_why_its_button_is_disabled_beside_it()
     
        var bar = File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "Components", "ActionBar.razor"));
        bar.Should().Contain("DisabledReason").And.Contain("ui-action-bar-why").And.Contain("data-ui-action-bar");
        File.ReadAllText(Path.Combine(UiTemplatePaths.Kit, "Components", "UiGallery.razor")).Should().Contain("data-ui-component=\"ActionBar\"");
    }
}
