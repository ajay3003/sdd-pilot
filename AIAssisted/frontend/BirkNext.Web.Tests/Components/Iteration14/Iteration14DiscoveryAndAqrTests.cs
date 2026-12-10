using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static BirkNext.Web.Tests.Components.Iteration14.Iteration14Fixture;

namespace BirkNext.Web.Tests.Components.Iteration14;

/// <summary>
/// The whole Iteration 14 session (mocked M2LB traffic) as a tester meets it: Endpoint Discovery's flow and «API calls» view, and API Quality
/// Review's «Seen in real use» judging the same calls.
/// </summary>
public sealed class Iteration14DiscoveryAndAqrTests : BunitContext
{
    private readonly Iteration14ProxyApi _api = new(AllCalls());

    public Iteration14DiscoveryAndAqrTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IEndpointDiscoveryService, EndpointDiscoveryService>();
        Services.AddSingleton<ILocalHttpsProxyApiService>(_api);
    }

    private IRenderedComponent<EndpointDiscoveryTab> Discovery(LocalHttpsProxyStatus status, string initialView = "calls") =>
        Render<EndpointDiscoveryTab>(p => p.Add(x => x.Profile, new FrontendAnalysisProfile { Id = Profile, Name = "M2LB DEV", TargetUrl = WebOrigin + "/" })
            .Add(x => x.ProxyStatus, status).Add(x => x.InitialView, initialView).Add(x => x.AqrReviewHref, "/api-quality-review#seen-in-real-use"));

    [Fact]
    public void Api_calls_open_first_and_list_every_REST_and_GraphQL_call_once()
    {
        var cut = Discovery(Status(_api.Calls));
        Assert.Equal("true", cut.Find("[data-testid='discovery-nav-calls']").GetAttribute("aria-selected"));
        var rows = cut.FindAll("[data-testid='discovery-call']");
        Assert.Equal(5, rows.Count);   // SearchBarn, GetBarnProfile, GjeldendeTiltak, GET and POST admin
        Assert.Equal(3, rows.Count(r => r.GetAttribute("data-kind") == "graphql"));
        Assert.Contains(cut.FindAll("[data-testid='discovery-call-operation']"), o => o.TextContent == "SearchBarn");
        Assert.Contains(cut.FindAll("[data-testid='discovery-call-path']"), p => p.TextContent == AdminUsers);
        Assert.Contains("3", cut.Find("[data-testid='discovery-calls-kind-graphql']").TextContent);
        Assert.Contains("2", cut.Find("[data-testid='discovery-calls-kind-rest']").TextContent);
    }

    [Fact]
    public void Filters_and_search_narrow_the_calls()
    {
        var cut = Discovery(Status(_api.Calls));
        cut.Find("[data-testid='discovery-calls-kind-rest']").Click();
        Assert.All(cut.FindAll("[data-testid='discovery-call']"), r => Assert.Equal("rest", r.GetAttribute("data-kind")));
        cut.Find("[data-testid='discovery-calls-kind-all']").Click();
        cut.Find("[data-testid='discovery-calls-search']").Input("tiltak");
        Assert.Single(cut.FindAll("[data-testid='discovery-call']"));
        cut.Find("[data-testid='discovery-calls-search']").Input("no such call");
        Assert.Single(cut.FindAll("[data-testid='discovery-calls-none-match']"));
    }

    [Fact]
    public void Opening_a_call_shows_its_request_and_response_in_place()
    {
        var cut = Discovery(Status(_api.Calls));
        var search = cut.FindAll("[data-testid='discovery-call']").Single(r => r.TextContent.Contains("SearchBarn", StringComparison.Ordinal));
        search.QuerySelector("[data-testid='discovery-call-open']")!.Click();
        Assert.Single(cut.FindAll("[data-testid='call-inspector']"));
        Assert.Contains("criteria", cut.Find("[data-testid='ci-both-request']").TextContent);
        Assert.Contains("searchBarn", cut.Find("[data-testid='ci-both-response']").TextContent);
        Assert.Single(cut.FindAll("[data-testid='discovery-call-aqr']"));
    }

    [Fact]
    public void The_flow_says_what_is_done_and_points_to_API_Quality_Review()
    {
        var cut = Discovery(Status(_api.Calls));
        var steps = cut.FindAll("[data-testid='discovery-flow-step']");
        Assert.Equal(["proxy", "use", "inspect", "judge"], steps.Select(s => s.GetAttribute("data-step")));
        Assert.Equal("done", steps[0].GetAttribute("data-state"));
        Assert.Equal("done", steps[1].GetAttribute("data-state"));
        Assert.Contains("5 REST/GraphQL calls captured", steps[1].TextContent);
        Assert.Equal("/api-quality-review#seen-in-real-use", cut.Find("[data-testid='discovery-flow-aqr']").GetAttribute("href"));
    }

    [Fact]
    public void Before_the_proxy_runs_the_flow_starts_at_step_one_and_the_calls_view_says_what_to_do()
    {
        var cut = Render<EndpointDiscoveryTab>(p => p.Add(x => x.Profile, new FrontendAnalysisProfile { Id = "fresh", Name = "M2LB DEV", TargetUrl = WebOrigin + "/" })
            .Add(x => x.ProxyStatus, new LocalHttpsProxyStatus()).Add(x => x.InitialView, "calls").Add(x => x.OnOpenAuthentication, () => { }));
        var first = cut.FindAll("[data-testid='discovery-flow-step']")[0];
        Assert.Equal("step", first.GetAttribute("aria-current"));
        Assert.Contains("Open Authentication", first.TextContent);
        Assert.Contains("Start the Local HTTPS proxy", cut.Find("[data-testid='discovery-calls-empty']").TextContent);
    }

    [Fact]
    public void Every_view_is_a_visible_tab_and_the_arrow_keys_reach_all_four()
    {
        var cut = Discovery(Status(_api.Calls));
        Assert.Equal(["API calls", "Overview", "Pages", "Shared / background"], cut.FindAll("[role='tab'][data-testid^='discovery-nav-']").Select(t => t.TextContent.Trim()));
        cut.Find("[data-testid='discovery-nav-calls']").KeyDown("ArrowLeft");
        Assert.Equal("true", cut.Find("[data-testid='discovery-nav-shared']").GetAttribute("aria-selected"));
        cut.Find("[data-testid='discovery-nav-shared']").KeyDown("ArrowRight");
        Assert.Equal("true", cut.Find("[data-testid='discovery-nav-calls']").GetAttribute("aria-selected"));
    }

    [Fact]
    public void Without_an_initial_view_the_tab_still_opens_on_the_overview()
    {
        var cut = Render<EndpointDiscoveryTab>(p => p.Add(x => x.Profile, new FrontendAnalysisProfile { Id = Profile, Name = "M2LB DEV", TargetUrl = WebOrigin + "/" })
            .Add(x => x.ProxyStatus, Status(_api.Calls)));
        Assert.Equal("true", cut.Find("[data-testid='discovery-nav-overview']").GetAttribute("aria-selected"));
    }

    // ── API Quality Review: Seen in real use ─────────────────────────────────

    private IRenderedComponent<SeenInRealUsePanel> Seen() => Render<SeenInRealUsePanel>(p => p.Add(x => x.ProfileId, Profile).Add(x => x.DiscoveryHref, "/target-environments#discovery"));

    [Fact]
    public void I14_12_the_firewall_block_is_a_high_reachability_finding()
    {
        var cut = Seen();
        var blocked = cut.FindAll("[data-testid='siru-finding']").Single(f => f.GetAttribute("data-category") == SeenInRealUse.Reachability);
        Assert.Equal("High", blocked.GetAttribute("data-severity"));
        Assert.Contains("Blocked by firewall (Web application firewall)", blocked.TextContent);
        Assert.Contains("Support ID 1874550932", blocked.TextContent);
    }

    [Fact]
    public void A_finding_repeated_on_many_endpoints_is_one_card_listing_them()
    {
        var cut = Seen();
        var headers = cut.FindAll("[data-testid='siru-finding']").Where(f => f.TextContent.Contains("Security headers missing", StringComparison.Ordinal)).ToList();
        var card = Assert.Single(headers);
        Assert.True(int.Parse(card.GetAttribute("data-endpoints")!) >= 3);
        Assert.Contains("endpoints", card.QuerySelector("[data-testid='siru-finding-endpoints']")!.TextContent);
        Assert.Equal(int.Parse(card.GetAttribute("data-endpoints")!), card.QuerySelectorAll("[data-testid='siru-finding-endpoint-list'] li").Length);
        // 2026-12-07: the endpoint and each missing header read as separate words («…/accessesX-Content-Type-Options missingStrict-…» before).
        foreach (var li in card.QuerySelectorAll("[data-testid='siru-finding-endpoint-list'] li"))
        {
            var endpoint = li.QuerySelector(".siru-endpoint")!.TextContent;
            var codes = li.QuerySelectorAll("code").Select(c => c.TextContent).ToList();
            Assert.NotEmpty(codes);
            Assert.Equal($"{endpoint} — {string.Join(", ", codes)}", li.TextContent);
        }
    }

    [Fact]
    public void Resent_calls_are_not_counted()
    {
        _api.Calls.Add(Admin("resent-1", 50, "A", resent: true));
        var cut = Seen();
        Assert.StartsWith($"{_api.Calls.Count - 1}calls", cut.Find("[data-testid='siru-kpis']").TextContent.Trim());
        Assert.Contains("Not counted: 1 call you or BirkNext resent", cut.Markup);
    }

    [Fact]
    public void Personal_data_in_the_search_answers_is_reported_from_the_real_calls()
    {
        var cut = Seen();
        Assert.Contains(cut.FindAll("[data-testid='siru-finding']"), f => f.GetAttribute("data-category") == SeenInRealUse.PersonalData);
        Assert.All(cut.FindAll("[data-testid='siru-finding']"), f => Assert.Contains("Seen in real use", f.TextContent));
    }
}
