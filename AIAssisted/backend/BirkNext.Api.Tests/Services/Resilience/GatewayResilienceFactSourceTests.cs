using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.GatewayReview;
using BirkNext.Api.Services.Resilience;
using BirkNext.Api.Tests.Services.GatewayReview;
using BirkNext.GatewayReview;
using BirkNext.Integrations;
using BirkNext.Resilience;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace BirkNext.Api.Tests.Services.Resilience;

/// <summary>
/// 2026-12-14: the Gateway layer of the Resilience overview comes from Gateway Review. Routes to one cluster with the same timeouts are one fact
/// per environment; the route's Timeout (or the code's default request timeout) is the total, the cluster's ActivityTimeout the per-try bound
/// (YARP's 100 s default when the source sets none), no retries, 504, the health check as a note, file:line evidence; production never shown.
/// With the gateway read, the overview's paths start at the routes and the whole wait is computed when every hop is known.
/// </summary>
public sealed class GatewayResilienceFactSourceTests
{
    private static readonly string[] Services = ["OrderService", "PeopleService", "Proxy"];

    private static IqrSourceSnapshot Snapshot(GatewaySourceEvidence? gateway) => new()
    {
        Id = Guid.NewGuid(), Archive = new SourceArchive("shop.zip", new string('a', 64), 10, "shop.zip"), AnalyzedAt = DateTimeOffset.UtcNow,
        GatewayEvidence = gateway, HttpResilienceEvidence = new HttpResilienceEvidence { Services = Services },
    };

    private static ResilienceFactSet Standard() => new GatewayResilienceFactSource().Read(Snapshot(GatewaySourceAnalyzerTests.Analyze(
        ("src/Shop.Proxy/appsettings.json", GatewaySourceAnalyzerTests.Base), ("src/Shop.Proxy/appsettings.Qa.json", GatewaySourceAnalyzerTests.Qa),
        ("src/Shop.Proxy/appsettings.Production.json", GatewaySourceAnalyzerTests.Production))));

    [Fact]
    public void Routes_become_one_fact_per_environment_and_cluster_with_the_services_they_reach()
    {
        var set = Standard();
        set.State.Should().Be(ResilienceSourceState.Reviewed);
        set.Tool!.Route.Should().Be("gateway-review");
        set.Environments.Should().Equal("Qa");
        set.ProductionHidden.Should().BeGreaterThan(0, "the production overlay is counted, never shown");
        set.Facts.Should().OnlyContain(f => f.Layer == ResilienceLayer.Gateway && f.Service == "Proxy" && f.Environment == "Qa");

        var orders = set.Facts.Single(f => f.DependencyService == "OrderService");
        orders.Mechanism.Should().Be("routes health, orders › cluster orders", "the health route and the orders route share the cluster and its timeouts");
        orders.TotalTimeout.Should().Be(TimeSpan.FromSeconds(30), "the code's default request timeout applies to routes without their own");
        orders.AttemptTimeout.Should().Be(GatewayResilienceFactSource.YarpActivityDefault);
        orders.Retries.Should().Be(0);
        orders.TimeoutStatus.Should().Be(504);
        orders.Notes.Should().Contain(GatewayResilienceFactSource.NoRetries).And.Contain(GatewayResilienceFactSource.DefaultActivity)
            .And.Contain(n => n.StartsWith("Active health check on /health/ready", StringComparison.Ordinal));
        orders.Evidence.Should().Contain(e => e.File == "src/Shop.Proxy/appsettings.json" && e.Line > 0);

        var people = set.Facts.Single(f => f.DependencyService == "PeopleService");
        people.Address.Should().Be("http://people-qa.internal.example.test/", "Qa's overlay wins");
        set.Facts.Should().NotContain(f => f.Mechanism.Contains("prod", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Route_and_activity_timeouts_are_read_and_a_named_policy_is_a_gap()
    {
        GatewayRoute Route(string id, string? timeout = null, string? policy = null, string? activity = null) => new()
        {
            RouteId = id, Environment = "Qa", Path = $"/api/{id}/{{**rest}}", ClusterId = id, RouteTimeout = timeout, TimeoutPolicy = policy, ActivityTimeout = activity,
            Destinations = [new("d1", $"https://{id}.example.test/", new("appsettings.json", 9, "Destination"))],
            Evidence = [new("appsettings.json", 3, $"Route {id}")],
        };
        var timed = GatewayResilienceFactSource.Map([Route("orders", "00:00:15", activity: "00:00:05")], "Proxy", Services, new(), "Qa");
        timed.TotalTimeout.Should().Be(TimeSpan.FromSeconds(15));
        timed.AttemptTimeout.Should().Be(TimeSpan.FromSeconds(5));
        timed.Notes.Should().NotContain(GatewayResilienceFactSource.DefaultActivity);
        timed.Mechanism.Should().Be("route orders (/api/orders/{**rest}) › cluster orders");

        var named = GatewayResilienceFactSource.Map([Route("orders", policy: "slow")], "Proxy", Services, new() { DefaultTimeout = "TimeSpan.FromSeconds(30)" }, "Qa");
        named.TotalTimeout.Should().BeNull("a named policy's value is in code");
        named.GapReason(ResilienceAspect.TotalTimeout).Should().Contain("timeout policy «slow»");

        var unknown = GatewayResilienceFactSource.Map([Route("orders")], "Proxy", Services, new() { DefaultTimeout = "options.Timeout" }, "Qa");
        unknown.GapReason(ResilienceAspect.TotalTimeout).Should().Contain("not a fixed duration");

        GatewayResilienceFactSource.CodeDuration("TimeSpan.FromMilliseconds(1500)").Should().Be(TimeSpan.FromMilliseconds(1500));
        GatewayResilienceFactSource.CodeDuration("TimeSpan.FromSeconds(cfg.Seconds)").Should().BeNull();
        GatewayResilienceFactSource.Duration("00:01:00").Should().Be(TimeSpan.FromMinutes(1));
        GatewayResilienceFactSource.Duration("soon").Should().BeNull();
    }

    [Fact]
    public void States_say_why_there_are_no_gateway_facts()
    {
        var source = new GatewayResilienceFactSource();
        source.Read(null).Note.Should().Be(GatewayResilienceFactSource.NoSnapshot);
        source.Read(Snapshot(null)).State.Should().Be(ResilienceSourceState.NotAnalysed, "analysed before Gateway Review");
        source.Read(Snapshot(new GatewaySourceEvidence(1, null, [], [], [], 0, new GatewayCodeFacts(), []))).State.Should().Be(ResilienceSourceState.NothingFound);

        var noRoutes = source.Read(Snapshot(GatewaySourceAnalyzerTests.Analyze()));
        noRoutes.State.Should().Be(ResilienceSourceState.NotAvailable, "a gateway whose routes are built in code is not read, so paths stay assumed");
        noRoutes.Note.Should().EndWith(GatewayResilienceFactSource.NoRoutes);
    }

    [Fact]
    public void A_base_only_gateway_applies_in_every_environment_and_the_cache_is_used()
    {
        var snapshot = Snapshot(GatewaySourceAnalyzerTests.Analyze(("src/Shop.Proxy/appsettings.json", GatewaySourceAnalyzerTests.Base)));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var set = new GatewayResilienceFactSource(cache).Read(snapshot);
        set.Facts.Should().OnlyContain(f => f.Environment == "*");
        set.Environments.Should().BeNull("the gateway adds no environment of its own");
        new GatewayResilienceFactSource(cache).Read(snapshot).Facts.Should().HaveCount(set.Facts.Count);
    }

    [Fact]
    public void The_resilience_journey_computes_whole_paths_through_the_proxy()
    {
        var root = JourneyFolder();
        var all = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => new SourceFile(Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f))).ToList();
        var code = all.Where(f => !f.Path.EndsWith(".json", StringComparison.Ordinal)).ToList();
        var config = all.Where(f => f.Path.EndsWith(".json", StringComparison.Ordinal)).ToList();
        var http = HttpResilienceSourceAnalyzer.Analyze(code, config)!;
        var snapshot = new IqrSourceSnapshot
        {
            Id = Guid.NewGuid(), Archive = new SourceArchive("shop.zip", new string('b', 64), 10, "shop.zip"), AnalyzedAt = DateTimeOffset.UtcNow,
            HttpResilienceEvidence = http, GatewayEvidence = BirkNext.Api.Services.GatewayReview.GatewaySourceAnalyzer.Analyze(code, config, [], []),
        };
        var gateway = new GatewayResilienceFactSource().Read(snapshot);
        gateway.State.Should().Be(ResilienceSourceState.Reviewed);
        gateway.Facts.Select(f => f.DependencyService).Should().BeEquivalentTo(["OrderService", "StockService"]);
        gateway.Facts.Should().OnlyContain(f => f.Service == "Proxy" && f.Environment == "*");

        var overview = ResilienceOverviewBuilder.Build([gateway, new HttpResilienceFactSource().Read(snapshot), new MessagingResilienceFactSource().Read(null)], services: http.Services);
        overview.Chains.Should().NotBeEmpty().And.OnlyContain(c => !c.Assumed && c.Steps[1].Name == "Proxy");
        var orders = overview.Chains.Where(c => c.Title.Contains("OrderService", StringComparison.Ordinal)).ToList();
        orders.Should().NotBeEmpty().And.OnlyContain(c => c.WorstCase.Known && c.WorstCase.Value <= TimeSpan.FromSeconds(30), "the orders route's 30 s timeout bounds the wait");
        overview.Chains.Where(c => c.Title.Contains("StockService", StringComparison.Ordinal)).Should().NotBeEmpty().And.OnlyContain(c => c.WorstCase.Known);
    }

    private static string JourneyFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "journey-data", "resilience-overview", "source"))) return Path.Combine(dir.FullName, "journey-data", "resilience-overview", "source");
        throw new DirectoryNotFoundException("journey-data/resilience-overview/source not found.");
    }
}
