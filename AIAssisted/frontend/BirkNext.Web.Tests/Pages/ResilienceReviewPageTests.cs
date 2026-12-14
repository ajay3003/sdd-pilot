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

    private static readonly ResilienceToolLink MessagingTool = new("Messaging Review", "messaging-review", true);

    /// <summary>The Messaging layer as the backend's MessagingResilienceFactSource gives it (read; no messaging in this source unless facts are given).</summary>
    private static ResilienceFactSet Messaging(params ResilienceFact[] facts) => facts.Length == 0
        ? new(ResilienceLayer.Messaging, ResilienceSourceState.NothingFound, "No messaging framework was found in this source.", [], MessagingTool)
        : new(ResilienceLayer.Messaging, ResilienceSourceState.Reviewed, null, facts, MessagingTool);

    private static ResilienceFact Queue(string service, string queue, int retries) => new()
    {
        Layer = ResilienceLayer.Messaging,
        Service = service,
        Dependency = queue,
        Mechanism = $"Wolverine listener on queue «{queue}»",
        Environment = "*",
        Retries = retries,
        Backoff = new(ResilienceBackoffKind.Explicit, null, Delays: [TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1)]),
        DeadLetter = "the dead-letter queue",
        Evidence = [new($"{service}/Program.cs", 14, "OnException")],
    };

    private static ResilienceReviewResult Result(params ResilienceFact[] extra) => new(SnapshotId, "shop.zip", DateTimeOffset.Parse("2026-12-14T09:00:00Z"),
        ["OrderService", "PaymentService", "BankService"],
        [
            new GatewayResilienceFactSourceStub().Read(null),
            new(ResilienceLayer.Http, ResilienceSourceState.Reviewed, null,
                [Http("OrderService", "PaymentService", 2, 3, post: true), Http("PaymentService", "BankService", 2, 2), Http("OrderService", "PaymentService", 1, 5, "Development"), .. extra],
                Environments: ["QA", "Development"]),
            Messaging(),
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
    public void Readiness_has_limits_while_the_gateway_is_not_reviewed_and_its_link_says_why()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        page.Find("[data-testid=rs-readiness]").TextContent.Should().Contain("Ready with limits").And.Contain("Gateway layer not reviewed");
        page.Find("[data-testid=rs-readiness]").TextContent.Should().NotContain("Ready: every layer").And.NotContain("Messaging layer not reviewed");
        var links = page.FindAll("[data-testid=rs-layer-link][data-available=false]");
        links.Should().ContainSingle();
        links.Should().OnlyContain(l => l.HasAttribute("disabled") || l.GetAttribute("aria-disabled") == "true");
        page.FindAll("[data-testid=rs-layer-why]").Should().ContainSingle().Which.TextContent.Should().Contain("not available");
        page.Find("[data-testid=rs-layer][data-layer=Gateway]").TextContent.Should().Contain("Not reviewed yet: Gateway Review not available.");
        var messaging = page.Find("[data-testid=rs-layer][data-layer=Messaging]");
        messaging.TextContent.Should().NotContainEquivalentOf("not reviewed").And.Contain("No messaging framework was found");
        messaging.QuerySelector("[data-testid=rs-layer-link]")!.GetAttribute("href").Should().EndWith("messaging-review");
        messaging.QuerySelector("[data-testid=rs-layer-link]")!.HasAttribute("data-available").Should().BeFalse("Messaging Review is visible, so its link works");
    }

    [Fact]
    public void Messaging_facts_are_rows_with_a_sentence_and_the_layer_counts_as_read()
    {
        _result = Result() with { Layers = [.. Result().Layers.Where(l => l.Layer != ResilienceLayer.Messaging), Messaging(Queue("OrderService", "payments", 2))] };
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));

        var row = page.Find("[data-testid=rs-service][data-service=OrderService] [data-testid=rs-dependency][data-layer=Messaging]");
        row.GetAttribute("data-dependency").Should().Be("payments");
        row.QuerySelector("[data-testid=rs-retries]")!.TextContent.Should().Contain("2×");
        row.QuerySelector("[data-testid=rs-sentence]")!.TextContent.Should().Contain("dead-letter queue").And.Contain("Nobody waits for a message");
        page.Find("[data-testid=rs-layer][data-layer=Messaging]").GetAttribute("data-state").Should().Be("Reviewed");
        page.Find("[data-testid=rs-readiness]").TextContent.Should().Contain("Ready with limits").And.NotContain("Messaging layer");
    }

    [Fact]
    public void With_Messaging_Review_hidden_its_link_is_off_and_says_why()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { MessagingReview = false });
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        var messaging = page.Find("[data-testid=rs-layer][data-layer=Messaging]");
        var link = messaging.QuerySelector("[data-testid=rs-layer-link]")!;
        link.GetAttribute("data-available").Should().Be("false");
        (link.HasAttribute("disabled") || link.GetAttribute("aria-disabled") == "true").Should().BeTrue();
        messaging.QuerySelector("[data-testid=rs-layer-why]")!.TextContent.Should().Be(ResiliencePresentation.MessagingReviewHidden);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Gateway_Review_link_works_only_while_Gateway_Review_is_visible(bool visible)
    {
        // 2026-12-14: the gateway layer comes from Gateway Review (GatewayResilienceFactSource); its link follows Feature Visibility.
        var gateway = new ResilienceFactSet(ResilienceLayer.Gateway, ResilienceSourceState.Reviewed, null, [], new("Gateway Review", "gateway-review", true));
        _result = Result() with { Layers = [gateway, .. Result().Layers.Where(l => l.Layer != ResilienceLayer.Gateway)] };
        _features.ApplyLocalFlags(new FeatureVisibilityDto { GatewayReview = visible });
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));
        var layer = page.Find("[data-testid=rs-layer][data-layer=Gateway]");
        var link = layer.QuerySelector("[data-testid=rs-layer-link]")!;
        if (visible)
        {
            link.HasAttribute("data-available").Should().BeFalse("Gateway Review is visible, so its link works");
            link.GetAttribute("href").Should().Be("gateway-review");
        }
        else
        {
            link.GetAttribute("data-available").Should().Be("false");
            layer.QuerySelector("[data-testid=rs-layer-why]")!.TextContent.Should().Be(ResiliencePresentation.GatewayReviewHidden);
        }
    }

    /// <summary>Known gaps 2026-12-14: the fourth layer, Infrastructure, from Infrastructure Review: its row, its link (Feature Visibility), its
    /// facts in the table and the platform timeouts above the paths; «not stated in Terraform» keeps the page from Ready.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Infrastructure_layer_shows_probes_and_platform_timeouts_and_not_stated_is_a_limit(bool visible)
    {
        var infrastructure = new ResilienceFactSet(ResilienceLayer.Infrastructure, ResilienceSourceState.Reviewed, null,
        [
            new() { Layer = ResilienceLayer.Infrastructure, Service = "agw-shop-qa", Dependency = "its backends", Mechanism = "Application Gateway request timeout",
                Environment = "QA", TotalTimeout = TimeSpan.FromSeconds(45), Evidence = [new("infra/main.tf", 21, "backend_http_settings.request_timeout = 45")] },
            new() { Layer = ResilienceLayer.Infrastructure, Service = "app-shop-api-qa", Dependency = "health probe", Mechanism = "App Service health probe",
                Environment = "QA", Gaps = [new(ResilienceAspect.HealthProbe, "not stated in Terraform")], Evidence = [new("infra/main.tf", 14, "azurerm_linux_web_app")] },
        ], new("Infrastructure Review", "infrastructure-review", true), ["QA"]);
        _result = Result() with { Layers = [.. Result().Layers, infrastructure] };
        _features.ApplyLocalFlags(new FeatureVisibilityDto { InfrastructureReview = visible, GatewayReview = true });
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-page]").GetAttribute("data-state").Should().Be("ready"));

        var layer = page.Find("[data-testid=rs-layer][data-layer=Infrastructure]");
        layer.TextContent.Should().Contain("Read: 2 probes and platform timeouts in QA (1 not stated in Terraform)");
        var link = layer.QuerySelector("[data-testid=rs-layer-link]")!;
        if (visible) link.GetAttribute("href").Should().Be("infrastructure-review");
        else layer.QuerySelector("[data-testid=rs-layer-why]")!.TextContent.Should().Be(ResiliencePresentation.InfrastructureReviewHidden);

        page.Find("[data-testid=rs-readiness]").TextContent.Should().Contain("Ready with limits").And.Contain("Not stated in Terraform");
        page.Find("[data-testid=rs-tab-paths]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=rs-paths-platform]").TextContent.Should().Contain("Application Gateway agw-shop-qa: 45 s"));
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
        _result = Result() with { Layers = [new GatewayResilienceFactSourceStub().Read(null), new HttpResilienceFactSource().Read(new()),
            new(ResilienceLayer.Messaging, ResilienceSourceState.NotAnalysed, "This snapshot was analysed before Messaging Review existed.", [], MessagingTool)] };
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
