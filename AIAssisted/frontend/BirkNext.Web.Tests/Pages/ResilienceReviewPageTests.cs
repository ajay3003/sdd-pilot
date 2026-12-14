using BirkNext.Resilience;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14 (Resilience overview, Verktøy → Resilience): the page over three layers' facts — the table per service, the paths with their
/// worst-case wait, findings, readiness never greener than the details, kit components only, and the Feature Visibility switch (a hidden page
/// shows nothing but why; the sidebar row goes away).
/// </summary>
public sealed class ResilienceReviewPageTests : BunitContext
{
    private static readonly Guid SnapshotId = Guid.Parse("7e500000-0000-0000-0000-000000000001");
    private readonly Mock<IResilienceReviewApiService> _api = new();
    private readonly FeatureVisibilityService _features = new();
    private ResilienceReviewSources _sources = new(true, [new(SnapshotId, "shop.zip", DateTimeOffset.Parse("2026-12-14T09:00:00Z"), "shop", true)], SnapshotId);
    private ResilienceReviewResult _result = Result();

    private static readonly ResilienceBackoff NoWait = new(ResilienceBackoffKind.Constant, TimeSpan.Zero);

    private static ResilienceFact Http(string service, string dependency, int? retries, double? attempt, string environment = "QA", bool post = false) => new()
    {
        Layer = ResilienceLayer.Http,
        Service = service,
        Dependency = dependency,
        DependencyService = dependency,
        Mechanism = $"HttpClient «{dependency}Api»",
        Environment = environment,
        Retries = retries,
        AttemptTimeout = attempt is { } a ? TimeSpan.FromSeconds(a) : null,
        Backoff = NoWait,
        Methods = post ? ["POST"] : [],
        Evidence = [new($"{service}/Program.cs", 12, "AddHttpClient")],
    };

    private static ResilienceReviewResult Result(params ResilienceFact[] extra) => new(SnapshotId, "shop.zip", DateTimeOffset.Parse("2026-12-14T09:00:00Z"),
        ["OrderService", "PaymentService", "BankService"],
        [
            new GatewayResilienceFactSourceStub().Read(null),
            new(ResilienceLayer.Http, ResilienceSourceState.Reviewed, null,
                [Http("OrderService", "PaymentService", 2, 3, post: true), Http("PaymentService", "BankService", 2, 2), Http("OrderService", "PaymentService", 1, 5, "Development"), .. extra],
                Environments: ["QA", "Development"]),
            new MessagingResilienceFactSourceStub().Read(null),
        ]);

    public ResilienceReviewPageTests()
    {
        _api.Setup(a => a.SourcesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (_sources, (string?)null));
        _api.Setup(a => a.ReviewAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => (_result, (string?)null));
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(_features);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<ResilienceReview> Page() => Render<ResilienceReview>();

    [Fact]
    public void The_table_has_a_row_per_call_with_the_columns_and_a_plain_sentence()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));

        page.FindAll("thead th").Select(th => (th.QuerySelector(".ui-tooltip-trigger")?.TextContent ?? th.TextContent).Trim()).Should().Equal("Dependency", "Timeout", "Retries", "Circuit breaker", "Fallback / dead-letter", "Layer", "Evidence");
        page.FindAll("[data-testid=rs-service]").Select(s => s.GetAttribute("data-service")).Should().Contain(["OrderService", "PaymentService"]);
        var row = page.Find("[data-testid=rs-service][data-service=OrderService] [data-testid=rs-dependency]");
        row.GetAttribute("data-dependency").Should().Be("PaymentService");
        row.QuerySelector("[data-testid=rs-retries]")!.TextContent.Should().Contain("2");
        row.QuerySelector("[data-testid=rs-breaker]")!.TextContent.Should().Contain(ResilienceText.NotConfigured);
        row.QuerySelector("[data-testid=rs-sentence]")!.TextContent.Should().Contain("PaymentService");
        page.FindAll("td[data-label]").Should().NotBeEmpty("the stacked table shows each column's name above its value on a narrow screen");
        page.Find("table.ui-table").ClassList.Should().Contain("ui-table-stacked");
        page.FindAll("[data-testid=rs-dependency]").Should().HaveCount(2, "only the QA values are shown; QA is first");
    }

    [Fact]
    public void Switching_the_environment_rebuilds_the_table_without_another_read()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        page.Find("select[data-testid=rs-environment]").Change("Development");
        page.FindAll("[data-testid=rs-dependency]").Should().ContainSingle().Which.QuerySelector("[data-testid=rs-retries]")!.TextContent.Should().Contain("1");
        _api.Verify(a => a.ReviewAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void The_paths_show_the_chain_and_the_worst_case_or_what_is_unknown()
    {
        _result = Result(Http("BankService", "LedgerService", null, null) with { Gaps = [new(ResilienceAspect.AttemptTimeout, ResilienceText.StandardDefaults)] });
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        page.Find("[data-testid=rs-tab-paths]").Click();

        var chains = page.FindAll("[data-testid=rs-chain]");
        chains.Should().NotBeEmpty();
        chains.Should().Contain(c => c.GetAttribute("data-computed") == "false" && c.TextContent.Contains("Can't compute"));
        page.FindAll("[data-ui-component=StageChain], .ui-stage-chain").Should().NotBeEmpty("the path is the kit StageChain");
        page.Find("[data-testid=rs-paths-assumed]").TextContent.Should().Contain("Gateway Review");
    }

    [Fact]
    public void The_findings_list_stacked_retries_and_the_retried_POST()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        page.Find("[data-testid=rs-tab-findings]").Click();
        var kinds = page.FindAll("[data-testid=rs-finding]").Select(f => f.GetAttribute("data-kind")).ToList();
        kinds.Should().Contain([nameof(ResilienceFindingKind.RetryAmplification), nameof(ResilienceFindingKind.RetryOnPost), nameof(ResilienceFindingKind.TimeoutOrder)]);
    }

    [Fact]
    public void Readiness_has_limits_while_gateway_and_messaging_are_not_reviewed_and_their_links_say_why()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        page.Find("[data-testid=rs-readiness]").TextContent.Should().Contain("Ready with limits").And.Contain("not reviewed");
        page.Find("[data-testid=rs-readiness]").TextContent.Should().NotContain("Ready: every layer");
        var links = page.FindAll("[data-testid=rs-layer-link][data-available=false]");
        links.Should().HaveCount(2);
        links.Should().OnlyContain(l => l.HasAttribute("disabled") || l.GetAttribute("aria-disabled") == "true");
        page.FindAll("[data-testid=rs-layer-why]").Should().HaveCount(2).And.OnlyContain(w => w.TextContent.Contains("not available"));
        page.Find("[data-testid=rs-layer][data-layer=Gateway]").TextContent.Should().Contain("Not reviewed yet: Gateway Review not available.");
        page.Find("[data-testid=rs-layer][data-layer=Messaging]").TextContent.Should().Contain("Not reviewed yet: Messaging Review not available.");
    }

    [Fact]
    public void Without_a_snapshot_it_asks_for_source_and_is_not_ready()
    {
        _sources = new(true, [], null);
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-no-source]").TextContent.Should().Contain("No source snapshot yet"));
        page.Find("[data-testid=rs-readiness]").TextContent.Should().Contain("Not ready");
        _api.Verify(a => a.ReviewAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void A_snapshot_analysed_before_resilience_was_read_asks_to_analyse_again()
    {
        _result = Result() with { Layers = [new GatewayResilienceFactSourceStub().Read(null), new HttpResilienceFactSource().Read(new()), new MessagingResilienceFactSourceStub().Read(null)] };
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-not-analysed]").TextContent.Should().Contain("Analyse the source again"));
        page.Find("[data-testid=rs-readiness]").TextContent.Should().Contain("Not ready");
    }

    [Fact]
    public void Turned_off_in_Feature_Visibility_the_page_shows_only_why_and_reads_nothing()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { ResilienceReview = false });
        var page = Page();
        page.Find("[data-testid=rs-hidden]").TextContent.Should().Contain("Resilience is turned off").And.Contain("Feature Visibility");
        page.Find("[data-testid=rs-open-feature-visibility]").GetAttribute("href").Should().Contain("feature-visibility");
        page.FindAll("[data-testid=rs-table], [data-testid=rs-readiness]").Should().BeEmpty();
        _api.Verify(a => a.SourcesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void The_sidebar_row_follows_the_switch()
    {
        var item = NavigationCatalog.Sections.SelectMany(s => s.Items).Single(i => i.Route == NavigationCatalog.ResilienceRoute);
        item.Label.Should().Be("Resilience");
        item.Visible(_features).Should().BeTrue("on by default, like the other Verktøy tools");
        _features.ApplyLocalFlags(new FeatureVisibilityDto { ResilienceReview = false });
        item.Visible(_features).Should().BeFalse();
        WorkspaceViews.ToolRoutes.Should().Contain(NavigationCatalog.ResilienceRoute);
    }

    [Fact]
    public void The_page_uses_kit_components_only_and_explains_the_terms()
    {
        var text = File.ReadAllText(Path.Combine(BirkNext.Web.Tests.UiTemplate.UiTemplatePaths.Web, "Pages", "ResilienceReview.razor"));
        text.Should().NotContainAny("<button", "<table", "<select", "<input", "style=\"");
        text.Should().Contain("<Table ").And.Contain("<Pagination ").And.Contain("<StageChain ").And.Contain("<CheckRow ").And.Contain("<StatusSummary ").And.Contain("<SearchInput ");
        ResiliencePresentation.CircuitBreakerTip.Should().Contain("stops calling");
        ResiliencePresentation.BackoffTip.Should().Contain("wait between");
        ResiliencePresentation.HedgingTip.Should().Contain("parallel");
        ResiliencePresentation.FallbackTip.Should().Contain("Dead-letter");
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        page.FindAll("thead .ui-tooltip").Should().HaveCount(6, "every column but the first explains its term");
    }
}
