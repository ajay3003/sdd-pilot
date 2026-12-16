using System.Text.Json;
using BirkNext.PipelineReview;
using BirkNext.SourceArchitecture;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.TestInfrastructure;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Pipeline Review for a test lead (generic Contoso.Shop fixture): compact evidence header where "Review ready" coexists with Partial source
/// coverage, one source-evidence banner, a release path that says "No source relationship detected" (never "no promotion"), plain-language
/// triggers, validation by environment, tests that exist vs gate, a single approval notice, rollback "not detected in source", and grouped
/// source-definition changes. Nothing claims runtime execution.
/// </summary>
public sealed class PipelineReviewTestLeadTests : BunitContext
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static PipelineReviewResult Shop() => JsonSerializer.Deserialize<PipelineReviewResult>(
        File.ReadAllText(Path.GetFullPath(Path.Combine(TestPaths.SourceDirectory, "Pages", "Fixtures", "pipeline-review-shop.json"))), Json)!;

    private static readonly Guid SnapshotId = Guid.Parse("5a0b0000-0000-0000-0000-000000000001");
    private static readonly Guid OtherId = Guid.Parse("5a0b0000-0000-0000-0000-000000000003");
    private readonly Mock<IPipelineReviewApiService> _api = new();
    private PipelineReviewResult _review = Shop();

    public PipelineReviewTestLeadTests()
    {
        var sources = new PipelineReviewSourceList(true, [new(SnapshotId, "shop.zip", "abc", DateTimeOffset.Parse("2026-10-02T10:00:00Z"), 2, 4, 4, "shop", "Partial"),
            new(OtherId, "billing.zip", "def", DateTimeOffset.Parse("2026-10-01T10:00:00Z"), 2, 4, 4, "billing")], SnapshotId);
        _api.Setup(a => a.SourcesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(sources);
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => (_review, (string?)null));
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new FrontendAnalysisContext { ActiveProfile = new FrontendAnalysisProfile { Id = "shop-dev", Name = "Shop DEV" } });
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(context.Object);
        Services.AddSingleton(Mock.Of<IReportExportService>());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<BirkNext.Web.Pages.PipelineReview> Page(string? tab = null)
    {
        var page = Render<BirkNext.Web.Pages.PipelineReview>();
        if (tab is not null) page.Find($"[data-testid=pr-tabs] [data-key={tab}]").Click();
        return page;
    }

    [Fact]
    public void EvidenceHeader_IsCompact_AndReviewReadyIsNotPipelineHealth()
    {
        _review = Shop() with { UnresolvedTemplates = [], Findings = [.. PipelineReviewScoring.QualityFindings(Shop().Findings)] };
        var page = Page();

        page.Find("[data-testid=pr-readiness-pill]").GetAttribute("data-state")
            .Should().Be(page.Find("[data-testid=pr-readiness-card]").GetAttribute("data-state"), "the shared pill and card use the same review readiness");
        page.Find("[data-testid=pr-coverage]").GetAttribute("data-partial").Should().Be("false", "visible pipelines are assessed even though the source domain status is Partial");
        page.Find("[data-testid=pr-advanced]").TextContent.Should().Contain("do not prove that a run or deployment succeeded");
        page.Find("[data-testid=pr-technical]").HasAttribute("open").Should().BeFalse();
        page.FindAll("[data-testid=pr-source-card], [data-testid=pr-enrichment]").Should().BeEmpty("the three large setup cards are gone");
        page.FindAll("[data-testid=pr-boundary]").Should().ContainSingle("one evidence-scope banner, not repeated warnings");
    }

    [Fact]
    public void ReleasePath_SaysNoSourceRelationshipDetected_NeverNoPromotion()
    {
        var page = Page();

        var path = page.Find("[data-testid=pr-release-path]").TextContent;
        page.FindAll("[data-testid=pr-release-step]").Select(s => s.QuerySelector("strong")!.TextContent).Should().Contain(["DEV deployment", "QA deployment"]);
        path.Should().Contain("gated by tests").And.Contain("post-deployment validation");
        if (_review.Progression.Count == 0) path.Should().Contain("No source relationship detected");
        path.Should().NotContainAny("No promotion exists", "no promotion exists");
        page.Find("[data-testid=pr-path-note]").TextContent.Should().Contain("does not prove that promotion never happens outside source");
    }

    [Fact]
    public void TriggersReadInPlainLanguage_NeverABareNone()
    {
        var page = Page();
        var assessed = PipelineReviewFindings.WithoutProduction(_review);
        var runnable = assessed.Pipelines.Where(p => !p.IsTemplate).ToList();

        page.FindAll("[data-testid=pr-trigger-row]").Should().HaveCount(runnable.Count, "production pipelines are filtered from the review");
        page.Find("[data-testid=pr-triggers]").TextContent.Should().NotMatchRegex(@"(?i)\bnone\b(?! )|trigger:\s*none|pr:\s*none");

        var reading = PipelineReviewGrouping.ReadTriggers(new ReviewedPipeline
        {
            Triggers = [new PipelineTriggerSummary("none", "trigger: none", [], [], [], null), new PipelineTriggerSummary("none", "pr: none", [], [], [], null)], ManualOnly = true,
        });
        reading.Starts.Should().StartWith("No push trigger");
        reading.PullRequest.Should().Be("None");
        var many = PipelineReviewGrouping.ReadTriggers(new ReviewedPipeline
        {
            Triggers = [new PipelineTriggerSummary("push", "trigger", ["main"], [.. Enumerable.Range(1, 12).Select(i => $"src/Area{i}/**")], [], null)],
        });
        (many.Starts, many.PathScope).Should().Be(("Push to main", "12 paths"));
    }

    [Fact]
    public void TestsHeader_SeparatesDefinedGatingAndRuntime_AndOpensOnTheReviewWorthySubset()
    {
        var page = Page("tests");
        var gates = _review.Tests.Select(t => PipelineReviewGrouping.Gate(t, _review)).ToList();

        var header = System.Text.RegularExpressions.Regex.Replace(page.Find("[data-testid=pr-tests-header]").TextContent, @"\s+", "");
        header.Should().Contain($"Definedinpipelinesource{_review.Tests.Count}").And.Contain($"Gateadeployment{gates.Count(g => g == TestGateSummary.GatesDeployment)}")
            .And.Contain("Runtimeexecution/resultsNotassessedfromsource");
        page.Find("[data-testid=pr-gating-help]").HasAttribute("open").Should().BeFalse();
        var reviewWorthy = gates.Count(g => g is TestGateSummary.MayNotBlock or TestGateSummary.Conditional or TestGateSummary.NotAssessable);
        if (reviewWorthy > 0)
        {
            page.Find("[data-testid=pr-test-gate]").GetAttribute("value").Should().Be("review");
            page.FindAll("[data-testid=pr-test-row]").Should().HaveCount(reviewWorthy);
            page.Find("[data-testid=pr-test-gate]").Change("");
            page.FindAll("[data-testid=pr-test-row]").Should().HaveCount(_review.Tests.Count, "All stays available");
        }
    }

    [Fact]
    public void Environments_StateTheApprovalLimitationOnce_AndRollbackIsNotDetectedInSource()
    {
        var page = Page("environments");

        page.FindAll("[data-testid=pr-approval-notice]").Should().ContainSingle();
        page.Find("[data-testid=pr-environments]").TextContent.Should().NotContain("Runtime metadata required").And.NotContain("Not assessable from source");
        page.FindAll("[data-testid=pr-deployment]").Should().OnlyContain(d => !d.QuerySelector("tr")!.TextContent.Contains("No rollback"), "the row says what source shows, never that rollback is absent");
        if (_review.Progression.Count == 0) page.Find("[data-testid=pr-no-progression]").TextContent.Should().Contain("does not prove promotion does not occur outside source");
    }

    [Fact]
    public void Changes_ExplainPurpose_AndWarnWhenComparingAnotherSource()
    {
        var page = Page("changes");

        page.Find("[data-testid=pr-changes-purpose]").TextContent.Should().Contain("compares two immutable Source Analysis snapshots").And.Contain("does not compare runtime execution outcomes");
        page.Find("[data-testid=pr-compare-previous]").Change(OtherId.ToString());
        page.Find("[data-testid=pr-compare-unrelated]").TextContent.Should().Contain("different source").And.Contain("billing");
        PipelineReviewGrouping.ChangeGroup(PipelineChangeKind.PathFilterChanged).Should().Be("Triggers");
        PipelineReviewGrouping.ChangeAction(PipelineChangeKind.TestRemoved).Should().Be("Removed");
    }

    [Fact]
    public void Findings_ReadAsSourceBasedObservations_GroupedBySeverity()
    {
        var page = Page("gaps");

        page.Find("[data-testid=pr-tabs] [data-key=gaps]").TextContent.Should().Be("Findings");
        page.Find("[data-testid=pr-boundary]").TextContent.Should().Contain("does not prove that a pipeline ran");
        var groups = page.FindAll("[data-testid=pr-severity-group]");
        groups.Should().NotBeEmpty("ReviewPage groups finding cards by severity");
        groups.Select(g => Array.IndexOf(new[] { "Critical", "High", "Medium", "Low", "Info" }, g.GetAttribute("data-severity")))
            .Should().BeInAscendingOrder();
        groups.Should().OnlyContain(g => g.QuerySelectorAll("[data-testid=pr-finding]").Length > 0);
    }

    [Fact]
    public void Flow_OpensOnePipelineAtATime()
    {
        var page = Page("flow");
        var pipelines = page.FindAll("[data-testid=pr-flow-pipeline]");
        pipelines.Should().OnlyContain(p => !p.HasAttribute("open"), "compact summary rows first");
        pipelines.Count.Should().BeGreaterThan(1, "the fixture has several runnable pipelines");
        var ids = pipelines.Select(p => p.GetAttribute("data-pipeline")!).ToList();
        var browser = new DetailsToggleBrowser<BirkNext.Web.Pages.PipelineReview>(page, "[data-testid=pr-flow-pipeline]", "data-pipeline");

        browser.Click(ids[0]).Should().Be(0, "opening the first pipeline needs no further render");
        page.FindAll("[data-testid=pr-flow-pipeline][open]").Select(p => p.GetAttribute("data-pipeline")).Should().Equal(ids[0]);

        browser.Click(ids[1]).Should().BeLessThanOrEqualTo(1, "closing the previous pipeline is one echo, and that echo changes nothing");
        page.FindAll("[data-testid=pr-flow-pipeline][open]").Select(p => p.GetAttribute("data-pipeline")).Should().Equal(ids[1]);
        browser.Dom.Where(d => d.Value).Select(d => d.Key).Should().Equal(ids[1]);
    }

    /// <summary>The flicker (2026-12-13, «Pipeline Review › Flow › aspire-validation»): the browser fires toggle for the pipeline a render closes;
    /// the page used to read it as «open that one» and the two pipelines took turns for ever. After the click the page renders a bounded number of
    /// times and then not at all.</summary>
    [Fact]
    public void Flow_SwitchingPipelines_SettlesAndStopsRendering()
    {
        var page = Page("flow");
        var ids = page.FindAll("[data-testid=pr-flow-pipeline]").Select(p => p.GetAttribute("data-pipeline")!).ToList();
        var browser = new DetailsToggleBrowser<BirkNext.Web.Pages.PipelineReview>(page, "[data-testid=pr-flow-pipeline]", "data-pipeline");

        foreach (var (from, to) in new[] { (ids[0], ids[1]), (ids[1], ids[^1]), (ids[^1], ids[0]) })
        {
            if (!browser.Dom.GetValueOrDefault(from)) browser.Click(from);
            browser.Click(to).Should().BeLessThan(2, $"switching {from} → {to} settles");
            browser.Events.Should().BeLessThanOrEqualTo(2, "the click and at most one echo for the closed pipeline");

            var settled = page.RenderCount;
            browser.Settle().Should().Be(0);
            page.RenderCount.Should().Be(settled, "nothing renders once the flow is open");
            page.FindAll("[data-testid=pr-flow-pipeline][open]").Select(p => p.GetAttribute("data-pipeline")).Should().Equal(to);
        }
    }

    [Fact]
    public void Flow_ReturningToTheTab_KeepsTheOpenPipelineWithoutFlicker()
    {
        var page = Page("flow");
        var ids = page.FindAll("[data-testid=pr-flow-pipeline]").Select(p => p.GetAttribute("data-pipeline")!).ToList();
        new DetailsToggleBrowser<BirkNext.Web.Pages.PipelineReview>(page, "[data-testid=pr-flow-pipeline]", "data-pipeline").Click(ids[1]);

        page.Find("[data-testid=pr-tabs] [data-key=overview]").Click();
        page.Find("[data-testid=pr-tabs] [data-key=flow]").Click();
        // The pipeline is created open again: the browser fires toggle for it, which used to read as «close it» and start the loop.
        var browser = new DetailsToggleBrowser<BirkNext.Web.Pages.PipelineReview>(page, "[data-testid=pr-flow-pipeline]", "data-pipeline");
        browser.Settle().Should().BeLessThanOrEqualTo(1);
        browser.Events.Should().BeLessThanOrEqualTo(1, "one toggle for the pipeline created open, and it changes nothing");
        var settled = page.RenderCount;
        browser.Settle().Should().Be(0);
        page.RenderCount.Should().Be(settled);
        page.FindAll("[data-testid=pr-flow-pipeline][open]").Select(p => p.GetAttribute("data-pipeline")).Should().Equal(ids[1]);

        page.Find("[data-testid=pr-flow-search]").Input(ids[1][..Math.Min(3, ids[1].Length)]);
        browser.Settle().Should().BeLessThanOrEqualTo(1, "filtering re-uses keyed rows; no echo loop");
        browser.Settle().Should().Be(0);
    }

    [Fact]
    public void TechnicalDetails_ListPipelineFilesOnDemand()
    {
        var page = Page();

        page.Find("[data-testid=pr-tech-file-count]").TextContent.Should().Be(PipelineReviewFindings.WithoutProduction(_review).Pipelines.Count.ToString());
        page.Find("[data-testid=pr-tech-files]").HasAttribute("open").Should().BeFalse("29 file paths are not dumped by default");
        var assessed = PipelineReviewFindings.WithoutProduction(_review);
        page.FindAll("[data-testid=pr-tech-pipeline]").Should().HaveCount(assessed.Pipelines.Count);
        page.Find("[data-testid=pr-tech-file-search]").Input(_review.Pipelines[0].Name);
        page.FindAll("[data-testid=pr-tech-pipeline]").Count.Should().BeLessThanOrEqualTo(assessed.Pipelines.Count);
    }
}
