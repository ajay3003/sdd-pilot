using System.Text.Json;
using BirkNext.PipelineReview;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Pipeline Review page over the review the backend produces for the generic Contoso.Shop fixture (serialized backend output, so the page is
/// tested against real review semantics): source prerequisite, summary-first overview with the path probe, text-first flow with evidence
/// drilldown, gaps grouped by severity with separate evidence state, the gating matrix (symbol + word), environments, dependencies, changes, export.
/// </summary>
public sealed partial class PipelineReviewPageTests : BunitContext
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string FixturePath(string name) => Path.GetFullPath(Path.Combine(TestPaths.SourceDirectory, "Pages", "Fixtures", name));
    private static PipelineReviewResult Shop() => JsonSerializer.Deserialize<PipelineReviewResult>(File.ReadAllText(FixturePath("pipeline-review-shop.json")), Json)!;
    private static PipelineReviewResult ShopForDecisions()
    {
        var result = Shop();
        static string Qa(string? value) => (value ?? "").Replace("Production", "QA", StringComparison.OrdinalIgnoreCase).Replace("PROD", "QA", StringComparison.OrdinalIgnoreCase);
        var findings = result.Findings.Select(f => f with
        {
            Title = Qa(f.Title),
            Environment = f.Environment is null ? null : "QA",
            Pipelines = [],
            WhyItMatters = Qa(f.WhyItMatters),
            Explanation = Qa(f.Explanation),
            SuggestedAction = Qa(f.SuggestedAction),
            Evidence = [.. f.Evidence.Select(e => e with { File = Qa(e.File), Note = Qa(e.Note) })],
        }).ToList();
        return result with { Findings = findings };
    }    private static PathProbeResult Probe() => JsonSerializer.Deserialize<PathProbeResult>(File.ReadAllText(FixturePath("pipeline-review-shop-probe.json")), Json)!;

    private static readonly Guid SnapshotId = Guid.Parse("5a0b0000-0000-0000-0000-000000000001");
    private static readonly Guid PreviousId = Guid.Parse("5a0b0000-0000-0000-0000-000000000002");
    private readonly Mock<IPipelineReviewApiService> _api = new();
    private readonly Mock<IReportExportService> _export = new();
    private PipelineReviewSourceList _sources = new(true, [new(SnapshotId, "shop.zip", "abc", DateTimeOffset.Parse("2026-10-02T10:00:00Z"), 2, 4, 4, "shop"),
        new(PreviousId, "shop-old.zip", "def", DateTimeOffset.Parse("2026-10-01T10:00:00Z"), 2, 4, 4, "shop")], SnapshotId);

    public PipelineReviewPageTests()
    {
        _api.Setup(a => a.SourcesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _sources);
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((Shop(), (string?)null));
        _api.Setup(a => a.ProbeAsync(It.IsAny<string>(), SnapshotId, "src/Shop.Common/Money.cs", It.IsAny<CancellationToken>())).ReturnsAsync(Probe());
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new FrontendAnalysisContext { ActiveProfile = new FrontendAnalysisProfile { Id = "shop-dev", Name = "Shop DEV" } });
        _export.Setup(e => e.ExportPipelineReview(It.IsAny<PipelineReviewResult>())).Returns("<html></html>");
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(context.Object);
        Services.AddSingleton(_export.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<BirkNext.Web.Pages.PipelineReview> Page() => Render<BirkNext.Web.Pages.PipelineReview>();

    [Fact]
    public void The_default_purpose_fits_the_shared_template_and_high_findings_do_not_disable_a_rerun()
    {
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((ShopForDecisions(), (string?)null));
        var page = Page();
        page.Find("[data-testid=pr-lead]").TextContent.Should().Be("Review pipeline definitions and check how changes reach test environments.");
        ReadinessPage.Words(page.Find("[data-testid=pr-lead]").TextContent).Should().BeLessThanOrEqualTo(15);
        page.Find("[data-testid=pr-summary]").GetAttribute("data-state").Should().Be("NotReady");
        page.Find("[data-testid=pr-readiness-pill]").GetAttribute("data-state").Should().Be("NotReady");
        page.Find("[data-testid=pr-run]").HasAttribute("disabled").Should().BeFalse("findings never disable the review action");
    }

    [Fact]
    public void Without_a_source_snapshot_the_page_asks_for_pipeline_source()
    {
        _sources = new(true, [], null);
        var page = Page();
        page.Find("[data-testid=pr-source-required]").TextContent.Should().Contain("Pipeline source required");
        page.Find("[data-testid=pr-open-source-analysis]").GetAttribute("href").Should().Be("source-analysis");
        _api.Verify(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _sources = new(false, [], null);
        Page().Find("[data-testid=pr-source-disabled]").TextContent.Should().Contain("disabled in Feature Visibility");
    }

    [Fact]
    public void The_overview_is_summary_first_with_needs_attention_counts_and_no_score()
    {
        var page = Page();
        page.Find("[data-testid=pr-counts]").TextContent.Should().Be("5 Medium · 1 Low · 2 not assessable", "production findings are excluded from the visible summary");
        page.Find("[data-testid=pr-pipeline-count]").TextContent.Should().Be("3");
        page.FindAll("[data-testid=pr-delivery-path] li").Select(li => li.TextContent).Should().Equal("pr-validation", "shop-build", "worker-build", "DEV", "QA", "no detected link");
        page.Find("[data-testid=pr-pipeline-path]").HasAttribute("open").Should().BeFalse("the pipeline-level path is secondary to the release path");
        page.Find("[data-testid=pr-top-findings]").TextContent.Should().NotContain("PROD");
        page.Find("[data-testid=pr-gating-summary]").TextContent.Should().Contain("QA").And.Contain("Post-deployment validation0 detected");
        page.Markup.Should().NotContain("%").And.NotContain("Score");
        page.Find("[data-testid=pr-boundary]").TextContent.Should().Contain("Source evidence only").And.Contain("does not prove that a pipeline ran");
    }

    [Fact]
    public void The_path_probe_shows_which_pipelines_a_change_starts_and_what_gates_each_environment()
    {
        var page = Page();
        page.Find("[data-testid=pr-probe-path]").Input("src/Shop.Common/Money.cs");
        page.Find("[data-testid=pr-probe-run]").HasAttribute("disabled").Should().BeFalse("the button enables while typing, before the field loses focus");
        page.Find("[data-testid=pr-probe-run]").Click();
        page.WaitForAssertion(() => page.FindAll("[data-testid=pr-probe-row]").Should().HaveCount(3, "production-only paths are not shown"));
        page.Find("[data-testid=pr-probe-row][data-coverage=Yes]").TextContent.Should().Contain("shop-build").And.Contain("shop-qa: Unit tests");
        page.FindAll("[data-testid=pr-probe-row][data-coverage=No]").Should().Contain(r => r.TextContent.Contains("pr-validation"));
    }

    [Fact]
    public void The_flow_keeps_every_statement_with_confidence_and_evidence_drilldown()
    {
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=flow]").Click();
        var steps = page.FindAll("[data-testid=pr-story-step]");
        steps.Should().HaveCount(PipelineReviewFindings.WithoutProduction(Shop()).Story.Count);
        var integrationStep = steps.Single(s => s.TextContent.Contains("Integration tests run in this pipeline but are not on its path"));
        integrationStep.TextContent.Should().Contain("Confirmed");
        integrationStep.QuerySelectorAll("code").Select(c => c.TextContent).Should().Contain("Deploy QA");
        steps[0].QuerySelector("[data-testid=pr-evidence-toggle]")!.GetAttribute("aria-expanded").Should().Be("false");
        integrationStep.QuerySelector("[data-testid=pr-evidence-toggle]")!.Click();
        var evidence = page.Find("[data-testid=pr-source-evidence]");
        evidence.TextContent.Should().Contain("shop/pipelines/templates/deploy-webapp.yml").And.Contain("DeployQA");
        page.FindAll("[data-testid=pr-map] [role=group]").Should().HaveCount(3, "the production-only pipeline is omitted from the diagram");
        page.FindAll("[data-testid=pr-map] [role=img]").Should().BeEmpty();
    }

    [Fact]
    public void Gaps_are_grouped_by_severity_with_evidence_state_separate()
    {
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((ShopForDecisions(), (string?)null));
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=gaps]").Click();
        var high = page.Find("[data-testid=pr-finding][data-severity=High]");
        high.QuerySelector("[data-testid=pr-finding-severity]")!.TextContent.Should().Be("High");
        high.QuerySelector("[data-testid=pr-finding-fix]").Should().NotBeNull();
        page.Find("[data-testid=pr-severity-group][data-severity=High]").Should().NotBeNull();
        var unresolved = page.FindAll("[data-testid=pr-finding]").First(f => f.TextContent.Contains("No detectable link"));
        unresolved.GetAttribute("data-severity").Should().Be("Medium");
        page.Find("[data-testid=pr-gap-category]").Change("ContractValidationGap");
        page.FindAll("[data-testid=pr-finding]").Should().ContainSingle().Which.TextContent.Should().Contain("A change to contract Shop API");
    }

    [Fact]
    public void A_script_step_is_described_by_the_infrastructure_check_it_runs_and_never_as_passed()
    {
        var review = Shop();
        var pipeline = review.Tests[0];
        review = review with { Tests = [.. review.Tests, pipeline with { Category = ValidationCategory.InfrastructureCheck, Name = "Provider report", Tool = "python script", Targets = ["scripts/check-provider-versions.py"],
            Gates = [], RunsAfter = [], Script = "scripts/check-provider-versions.py", ScriptPurpose = "Version check · Report only (exits 0)", InfrastructureChecks = ["Provider version report"], ScriptGate = "Failure tolerated",
            Evidence = pipeline.Evidence with { Line = 999 } }] };
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((review, (string?)null));
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=tests]").Click();
        page.Find("[data-testid=pr-test-gate]").Change("");
        var row = page.FindAll("[data-testid=pr-test-row]").Single(r => r.TextContent.Contains("Infrastructure checks"));
        row.QuerySelector("[data-testid=pr-test-infra]")!.TextContent.Should().Contain("scripts/check-provider-versions.py").And.Contain("Provider version report")
            .And.Contain("Failure tolerated").And.Contain("not executed by analysis");
        row.TextContent.Should().NotContain("Passed");
    }

    [Fact]
    public void The_tests_view_separates_test_presence_from_gating_in_words_and_symbols()
    {
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=tests]").Click();
        page.Find("[data-testid=pr-test-gate]").Change("");
        var rows = page.FindAll("[data-testid=pr-matrix-row]");
        var integration = rows.Single(r => r.TextContent.StartsWith("Integration tests"));
        integration.QuerySelectorAll("td").Select(td => td.GetAttribute("data-state")).Should().Equal("None", "After", "None");
        integration.TextContent.Should().Contain("Runs after");
        rows.Single(r => r.TextContent.StartsWith("Unit tests")).TextContent.Should().Contain("✓").And.Contain("Gates");
        page.FindAll("[data-testid=pr-test-row]").Should().Contain(r => r.TextContent.Contains("Integration tests") && r.TextContent.Contains("continueOnError") && r.TextContent.Contains("Runs after DEV"));
    }

    [Fact]
    public void Environments_show_reach_validation_artifact_approval_and_rollback_conservatively()
    {
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=environments]").Click();
        var deployments = page.FindAll("[data-testid=pr-deployment]");
        deployments.Select(d => d.TextContent).Should().NotBeEmpty().And.OnlyContain(text => !text.Contains("Production", StringComparison.OrdinalIgnoreCase)
            && !text.Contains("PROD", StringComparison.OrdinalIgnoreCase) && !text.Contains("shop-prod", StringComparison.OrdinalIgnoreCase));
        deployments.Should().Contain(d => d.TextContent.Contains("QA"));
        page.Find("[data-testid=pr-progression]").TextContent.Should().Contain("DEV → QA");
    }

    [Fact]
    public void Dependencies_keep_triggers_artifacts_and_likely_follows_apart_and_show_path_coverage()
    {
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=dependencies]").Click();
        var relationships = page.FindAll("[data-testid=pr-relationship]");
        relationships.Should().Contain(r => r.GetAttribute("data-kind") == "IncludesTemplate" && r.TextContent.Contains("pr-validation") && r.TextContent.Contains("dotnet-tests"));
        relationships.Should().OnlyContain(r => !BirkNext.SourceDomains.InfrastructureProduction.Marked(r.TextContent));
        page.Find("[data-testid=pr-unresolved-templates]").TextContent.Should().Contain("compliance/checks.yml@platform");
        page.FindAll("[data-testid=pr-coverage-row]").Should().Contain(r => r.TextContent.Contains("Shop.Common") && r.TextContent.Contains("pr-validation: Does not start"));
    }

    [Fact]
    public void Changes_compare_two_snapshots_as_source_changes()
    {
        _api.Setup(a => a.CompareAsync("shop-dev", PreviousId, SnapshotId, It.IsAny<CancellationToken>())).ReturnsAsync(new PipelineReviewComparison(PreviousId, SnapshotId,
            [new(PipelineChangeKind.GatingChanged, "shop-build", "Integration tests are no longer on the QA deployment path (`DeployQA`)", "Integration tests removed from the QA dependency path — delivery validation concern.", PipelineFindingSeverity.High)],
            PipelineReviewText.ChangesBoundary));
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=changes]").Click();
        page.Find("[data-testid=pr-changes]").TextContent.Should().Contain("does not compare runtime execution outcomes");
        page.Find("[data-testid=pr-compare]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=pr-change][data-kind=GatingChanged]").TextContent.Should().Contain("High").And.Contain("DeployQA"));
    }

    [Fact]
    public void Export_uses_the_shared_export_engine()
    {
        var page = Page();
        page.Find("[data-testid=pr-export-toggle]").Click();
        page.Find("[data-testid=pr-export-html]").Click();
        _export.Verify(e => e.ExportPipelineReview(It.Is<PipelineReviewResult>(r => r.SourceSnapshotId == SnapshotId)), Times.Once);
        JSInterop.VerifyInvoke("downloadHtmlFile");
    }

    [Fact]
    public void The_shared_export_renders_every_section_without_backticks_or_secrets()
    {
        var html = new ReportExportService().ExportPipelineReview(Shop());
        html.Should().Contain("Delivery flow").And.Contain("Gaps").And.Contain("Tests").And.Contain("Environment progression").And.Contain("Artifact lineage").And.Contain("Evidence and limitations");
        html.Should().NotContain("`").And.NotContain("SECRET_SENTINEL");
    }

    [Fact]
    public void Presentation_never_relies_on_colour_alone()
    {
        foreach (var state in Enum.GetValues<GateState>().Cast<GateState?>().Append(null))
        {
            var (symbol, text) = PipelineReviewPresentation.Cell(state);
            symbol.Should().NotBeNullOrEmpty();
            text.Should().NotBeNullOrEmpty();
        }
        PipelineReviewPresentation.Segments("Stage `Build` runs").Should().Equal(("Stage ", false), ("Build", true), (" runs", false));
    }
}
