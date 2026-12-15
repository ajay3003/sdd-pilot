using BirkNext.GatewayReview;
using BirkNext.SourceDomains;
using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14: Gateway Review (Verktøy). 2026-12-15: on the kit ReviewPage — a generic title with the gateway as evidence, the diagram from the
/// routes, findings as cards (G-WAF High included), routes as cards with the source folded, a text budget; Checks keeps Run disabled with the reason without a test environment (production never) and shows results; Testplans lists
/// «Proxy røyktest». One readiness pill and card that agree; the card above Run; kit components only; hidden in Feature Visibility = a notice.
/// </summary>
public sealed class GatewayReviewPageTests : BunitContext
{
    private static readonly Guid SnapshotId = Guid.Parse("6a0b0000-0000-0000-0000-000000000001");
    private readonly Mock<IGatewayReviewApiService> _api = new();
    private readonly FeatureVisibilityService _features = new();
    private FrontendAnalysisProfile? _profile = new() { Id = "qa", Name = "Shop QA", EnvironmentType = FrontendEnvironmentType.QA, ExpectedApiGateway = "https://gw.qa.example.test" };
    private GatewayReviewResult _review = Review();
    private GatewayCheckRun? _latest;

    private static GatewayEvidence Ev(int line, string fact) => new("src/Shop.Proxy/appsettings.json", line, fact);

    private static GatewayReviewResult Review()
    {
        var gateway = new GatewayDetection(GatewayKind.Yarp, "Shop Proxy", true, "src/Shop.Proxy", [new("src/Shop.Proxy/Program.cs", 10, "AddReverseProxy() (YARP)")]);
        GatewayRoute R(string id, string path, string? policy, string address) => new()
        {
            RouteId = id, Environment = "Qa", Path = path, AuthorizationPolicy = policy, ClusterId = id, ApiAreaName = id == "orders" ? "Orders API" : null,
            Destinations = [new GatewayDestination("d1", address, Ev(30, $"Destination {address}"))], Timeout = "00:00:30",
            Evidence = [Ev(5, $"Route {id}"), Ev(7, $"AuthorizationPolicy {policy}"), Ev(8, $"Match.Path {path}")],
        };
        var routes = new List<GatewayRoute> { R("orders", "/api/orders/{**rest}", "orders", "https://orders.example.test/"), R("people", "/api/people/{**rest}", null, "http://people.internal.example.test/") };
        var code = new GatewayCodeFacts { FallbackRequiresSignIn = false, CorrelationHeader = "X-Correlation-ID", CorrelationReturned = true, Packages = ["Shop.Common"] };
        return new GatewayReviewResult
        {
            State = GatewayReviewStates.Reviewed, Gateway = gateway, Environments = ["Development", "Qa"], HiddenEnvironments = 1, Routes = routes,
            Findings = GatewayFindingRules.For(routes, code), Code = code, SnapshotId = SnapshotId, ArchiveName = "shop.zip", AnalyzedAt = DateTimeOffset.Parse("2026-12-14T08:00:00Z"),
            PreviousSnapshotId = Guid.NewGuid(), PreviousAnalyzedAt = DateTimeOffset.Parse("2026-12-13T08:00:00Z"),
            Changes = [new(GatewayChangeKind.PolicyChanged, "Qa", "people", "people", "none", true, "people: policy people changed to none (looser)")],
        };
    }

    private static GatewayCheckRun Run() => new("run-1", "qa", "Shop QA", "https://gw.qa.example.test", "Qa", DateTimeOffset.Parse("2026-12-14T09:00:00Z"), null,
    [
        new(new GatewayCheck("orders:anonymous", GatewayCheckKind.Anonymous, "orders", "GET", "/api/orders", "none", "401 or 403"), GatewayCheckOutcome.Passed, "401: a call without sign-in is refused.",
            [new("GET", "https://gw.qa.example.test/api/orders", new Dictionary<string, string> { ["X-BirkNext-Client"] = "gateway-review" }, 401, new Dictionary<string, string> { ["X-Correlation-ID"] = "gw-1" }, "", 12, null)]),
        new(new GatewayCheck("people:signed-in", GatewayCheckKind.SignedIn, "people", "GET", "/api/people", "area", "Reaches the service"), GatewayCheckOutcome.Failed, "502: the gateway could not reach the service.", []),
    ], "Shop Proxy (YARP)", SnapshotId);

    public GatewayReviewPageTests()
    {
        _api.Setup(a => a.SourcesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new GatewayReviewSources(true, [new(SnapshotId, "shop.zip", DateTimeOffset.Parse("2026-12-14T08:00:00Z"), "shop", true)], SnapshotId));
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => (_review, (string?)null));
        _api.Setup(a => a.LatestAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _latest);
        _api.Setup(a => a.RunAsync(It.IsAny<GatewayCheckRunRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => (Run(), (string?)null));
        _api.Setup(a => a.TestplansAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (new GatewayCheckedView([new(Guid.NewGuid(), "Proxy røyktest", "gateway-review-smoke-shop", false, "Technical",
                [new GatewayCheckedCaseView("c1", "GW-01", "Innlogging kreves", "P1", ["Sign-in required (anonymous refused)"], TestExecutionMethod.Automated)])], null, "Proxy røyktest"), (string?)null));
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(() => new FrontendAnalysisContext { ActiveProfile = _profile });
        _features.ApplyLocalFlags(new FeatureVisibilityDto());
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(context.Object);
        Services.AddSingleton(_features);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<BirkNext.Web.Pages.GatewayReview> Page(string? view = null)
    {
        if (view is not null) Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo($"/gateway-review?view={view}");
        var cut = Render<BirkNext.Web.Pages.GatewayReview>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=gw-page]").GetAttribute("aria-busy").Should().Be("false"), TimeSpan.FromSeconds(5));
        return cut;
    }

    [Fact]
    public void The_title_is_generic_the_gateway_is_evidence_and_the_pill_and_card_agree()
    {
        var cut = Page();
        cut.Find("h1").TextContent.Trim().Should().Be("Gateway Review", "project and product names are evidence badges, never title words (ui-rules.md rule 5)");
        cut.Find("[data-testid=gw-evidence]").TextContent.Should().Contain("YARP").And.Contain("Shop Proxy");
        cut.Find("[data-testid=gw-lead]").TextContent.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.Should().BeLessThanOrEqualTo(15);
        ToolReadinessAssert.PillAndCardAgree(cut, "gw-readiness-pill", "gw-readiness-card");
        ToolReadinessAssert.State(cut, "gw-readiness-card").Should().NotBe("Ready", "findings that need attention make it Ready with limits — never greener than the details");
        cut.FindAll("[data-testid=gw-readiness-card]").Should().HaveCount(1, "readiness shows once, never per tab");
    }

    [Fact]
    public void Findings_are_kit_cards_merged_across_environments_with_the_source_folded()
    {
        var cut = Page();
        var findings = cut.FindAll("[data-testid=gw-finding]");
        findings.Select(f => f.GetAttribute("data-finding")).Should().Contain(id => id!.StartsWith(GatewayFindingRules.NoPolicy)).And.Contain(id => id!.StartsWith(GatewayFindingRules.HttpDestination));
        findings.Where(f => f.GetAttribute("data-severity") == "Medium").Should().NotBeEmpty("«needs attention» is Medium: a limit, never «Not ready»");
        cut.FindAll("[data-testid=gw-finding-environment]").Select(e => e.TextContent.Trim()).Should().Contain("QA").And.NotContain("Qa", "QA is written in upper case");
        cut.Find("[data-testid=gw-summary]").GetAttribute("data-state").Should().Be("ReadyWithLimits", "Medium findings are limits; only High or Critical block");
        foreach (var finding in findings)
            finding.QuerySelector(".ui-review-finding > .ui-card-body > .ui-review-fix")?.TextContent.Should().NotContain("appsettings", "file names are only in «Where this comes from»");
    }

    [Fact]
    public void Routes_are_cards_with_badges_the_source_folded_and_production_hidden()
    {
        var cut = Page();
        cut.FindAll("[data-testid=gw-route]").Select(r => r.GetAttribute("data-route")).Should().Equal("orders", "people");
        var orders = cut.Find("[data-testid=gw-route][data-route=orders]");
        orders.QuerySelector("[data-testid=gw-route-badges]")!.TextContent.Should().Contain("Sign-in: orders").And.Contain("Timeout: 30 s").And.Contain("Retries: none");
        orders.QuerySelector("[data-testid=gw-route-service]")!.TextContent.Should().Contain("Orders API");
        orders.QuerySelector("[data-testid=gw-route-source] .ui-source-ref").Should().NotBeNull("the file and line are folded under «Where this comes from»");
        orders.QuerySelector(".ui-card-header")!.TextContent.Should().NotContain("appsettings", "never inline next to a value");
        cut.Find("[data-testid=gw-route][data-route=people] [data-testid=gw-route-finding]").TextContent.Should().NotBeNullOrWhiteSpace();
        cut.Find("[data-testid=gw-change]").TextContent.Should().Contain("looser");
        cut.Find("[data-testid=gw-hidden-envs]").TextContent.Should().Contain("1 environment not shown");
        cut.Find("[data-testid=gw-env]").TextContent.Should().Contain("Environment filter: QA").And.NotContain("Qa").And.NotContain("Production");
        cut.FindAll("[data-testid=gw-route]").Should().NotContain(r => r.TextContent.Contains("prod", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_diagram_is_built_from_the_analysed_routes_and_a_new_route_adds_a_node()
    {
        var cut = Page();
        var nodes = cut.FindAll("[data-testid=gw-diagram-node]").Select(n => n.GetAttribute("data-node")).ToList();
        nodes.Should().Contain([GatewayReviewFindings.FrontendNode, GatewayReviewFindings.GatewayNode, "route:orders", "route:people", "cluster:orders", "service:Orders API"]);
        cut.Find($"[data-testid=gw-diagram-node][data-node={GatewayReviewFindings.GatewayNode}]").GetAttribute("aria-label").Should().StartWith("API gateway (YARP)");

        var more = _review with { Routes = [.. _review.Routes, _review.Routes[0] with { RouteId = "billing", Path = "/api/billing/{**rest}", ClusterId = "billing" }] };
        var (withMore, edges) = GatewayReviewFindings.WhatWasReviewed(more, "Qa");
        withMore.Select(n => n.Id).Should().Contain("route:billing").And.HaveCount(nodes.Count + 2, "a route adds its node and its cluster");
        edges.Should().Contain(e => e.From == GatewayReviewFindings.GatewayNode && e.To == "route:billing");
    }

    [Fact]
    public void G_RV2_no_findings_while_the_firewall_could_not_be_read_is_ready_with_limits()
    {
        _review = _review with { Findings = [], Firewall = PublicRouteFirewallResult.LimitOnly(PublicRouteFirewall.NoInfrastructure) };
        var cut = Page();
        cut.FindAll("[data-testid=gw-finding]").Should().BeEmpty();
        cut.Find("[data-testid=gw-coverage]").GetAttribute("data-partial").Should().Be("true");
        cut.Find("[data-testid=gw-summary]").GetAttribute("data-state").Should().Be("ReadyWithLimits", "no findings with partial coverage is never green");
        cut.Find("[data-testid=gw-not-checked]").TextContent.Should().Contain("Firewall of public routes");
    }

    [Fact]
    public void A_public_route_without_its_own_firewall_policy_is_a_High_finding_and_the_summary_is_not_ready()
    {
        var finding = new PublicRouteFirewallFinding("G-WAF:scim", "scim_adapter", PublicRouteFirewall.AppIngress, ["/scim/v2/*"], PublicRouteFirewallCase.PolicyRemoved, "scim",
            [new("App with external ingress: scim_adapter", "terraform/layers/04-apps/ca_scim_adapter.tf", 18), new("Firewall policy scim is removed and destroyed", "terraform/layers/01b-network-hub-link/removed_waf_policy_scim.tf", 4)], ["QA", "DEV"]);
        _review = _review with { Firewall = new(PublicRouteFirewallStates.Checked, [finding], 1, 1, null) };
        var cut = Page();
        var card = cut.Find("[data-testid=gw-finding][data-finding='G-WAF:scim']");
        card.GetAttribute("data-severity").Should().Be("High");
        card.TextContent.Should().Contain("Public route without its own firewall rules");
        card.QuerySelector("[data-testid=gw-finding-evidence]")!.TextContent.Should().Contain("removed");
        cut.Find("[data-testid=gw-summary]").GetAttribute("data-state").Should().Be("NotReady", "a High finding blocks the result");
    }

    [Fact]
    public void The_default_view_stays_within_its_text_budget()
    {
        // 2026-12-15 (user: «Too much text»): the visible words of the default view (Routes) may not grow back. Tooltips and folded parts count
        // too, as bUnit renders them; the budget is the count when the redesign landed plus a small margin.
        var cut = Page();
        var words = cut.Find("[data-testid=gw-page]").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        words.Should().BeLessThanOrEqualTo(TextBudget, "long explanations live in the user guide behind «Slik gjør du»");
        cut.FindAll("[data-testid=gw-page] p").Where(p => p.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > 25)
            .Should().BeEmpty("no explanatory paragraphs");
    }

    private const int TextBudget = 450;

    [Fact]
    public void Checks_without_an_environment_keep_Run_disabled_with_the_reason()
    {
        _profile = null;
        var cut = Page(GatewayReviewPresentation.ChecksView);
        var run = cut.Find("[data-testid=gw-run]");
        run.HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=gw-run-why]").TextContent.Should().Contain(GatewayRunSafety.NoEnvironment);
    }

    [Fact]
    public void Checks_never_run_against_production()
    {
        _profile = new FrontendAnalysisProfile { Id = "prod", Name = "Shop", EnvironmentType = FrontendEnvironmentType.Production, ExpectedApiGateway = "https://gw.example.test" };
        var cut = Page(GatewayReviewPresentation.ChecksView);
        cut.Find("[data-testid=gw-run]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=gw-run-why]").TextContent.Should().Contain("Production is never called");
    }

    [Fact]
    public void Running_shows_results_below_the_setup_and_the_call_in_the_inspector()
    {
        var cut = Page(GatewayReviewPresentation.ChecksView);
        ToolReadinessAssert.CardIsAbove(cut, "gw-readiness-card", "data-testid=\"gw-run\"");
        cut.Find("button[data-testid=gw-run]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=gw-result]").Should().HaveCount(2));
        cut.Markup.IndexOf("data-testid=\"gw-setup\"", StringComparison.Ordinal).Should().BeLessThan(cut.Markup.IndexOf("data-testid=\"gw-results\"", StringComparison.Ordinal), "setup above, results below");
        cut.Find("[data-testid=gw-result][data-kind=SignedIn]").GetAttribute("data-outcome").Should().Be("Failed");
        cut.Find("[data-testid=gw-count-failed]").TextContent.Should().Contain("1 failed");
        cut.Find("[data-testid=gw-result][data-kind=Anonymous] [data-testid=gw-result-calls]").Click();
        cut.Find("[data-testid=gw-call]").TextContent.Should().Contain("/api/orders");
    }

    [Fact]
    public void Frontend_uses_only_the_gateway_is_not_checked_without_a_capture_and_links_to_FQR()
    {
        var cut = Page(GatewayReviewPresentation.ChecksView);
        cut.Find("[data-testid=gw-frontend-row]").GetAttribute("data-verdict").Should().Be(nameof(GatewayFrontendVerdict.NotChecked));
        cut.Find("[data-testid=gw-open-fqr]").GetAttribute("href").Should().Be(GatewayReviewPresentation.FqrHref);
    }

    [Fact]
    public void Testplans_list_the_smoke_plan_and_Record_says_why_it_is_disabled()
    {
        var cut = Page(GatewayReviewPresentation.TestplansView);
        cut.WaitForAssertion(() => cut.Find("[data-testid=gwt-plan]").TextContent.Should().Contain("Proxy røyktest"));
        cut.Find("[data-testid=gwt-case]").TextContent.Should().Contain("GW-01");
        cut.Find("[data-testid=gwt-record]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=gwt-record-why]").TextContent.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void A_snapshot_from_before_Gateway_Review_says_analyse_again_and_is_not_ready()
    {
        _review = new GatewayReviewResult { State = GatewayReviewStates.NoSource, StateReason = "This snapshot was analysed before Gateway Review existed.", SnapshotId = SnapshotId, ArchiveName = "shop.zip" };
        var cut = Page();
        cut.Find("[data-testid=gw-state]").GetAttribute("data-state").Should().Be(GatewayReviewStates.NoSource);
        cut.Find("[data-testid=gw-readiness-pill]").GetAttribute("data-state").Should().Be("NotReady", "the empty state replaces the card; the pill says why");
        cut.Find("h1").TextContent.Trim().Should().Be("Gateway Review");
    }

    [Fact]
    public void Hidden_in_Feature_Visibility_shows_only_the_reason_and_the_settings_link()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { GatewayReview = false });
        var cut = Page();
        cut.Find("[data-testid=gw-hidden]").TextContent.Should().Contain("Feature Visibility");
        cut.Find("[data-testid=gw-hidden-settings]").GetAttribute("href").Should().Be(GatewayReviewPresentation.FeatureVisibilityHref);
        cut.FindAll("[data-testid=gw-extras]").Should().BeEmpty("a hidden feature shows nothing else");
        cut.FindAll("[data-testid=gw-readiness-card]").Should().BeEmpty();
        _api.Verify(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never, "nothing is read for a hidden page");
    }

    [Theory]
    [InlineData(GatewayReviewPresentation.RoutesView)]
    [InlineData(GatewayReviewPresentation.ChecksView)]
    [InlineData(GatewayReviewPresentation.TestplansView)]
    public void The_page_uses_kit_components_only(string view)
    {
        {
            var cut = Page(view);
            cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
            cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Contains("ui-btn") || b.ClassList.Any(c => c.StartsWith("ui-")));
            cut.FindAll("table").Should().BeEmpty("routes are kit cards, which wrap on a phone");
            cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
            cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon") || s.ClassList.Contains("ui-diagram-svg"), "icons and the kit Diagram only");
            // The kit Diagram's own edge tooltips («A → B») are the kit's, not the page's.
            var markup = System.Text.RegularExpressions.Regex.Replace(cut.Markup, @"<svg class=""ui-diagram-svg"".*?</svg>", "", System.Text.RegularExpressions.RegexOptions.Singleline);
            markup.EnumerateRunes().Where(r => r.Value is (>= 0x2190 and <= 0x21FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x1F300 and <= 0x1FAFF))
                .Should().BeEmpty("no Unicode arrows, triangles or emoji");
        }
    }
}
