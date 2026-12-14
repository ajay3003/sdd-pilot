using BirkNext.Api.Services.SignIn;
using BirkNext.GatewayReview;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.SignIn;

/// <summary>
/// Known gaps 2026-12-14: Gateway Review routes and OpenAPI <c>servers</c> as known AQR targets. Origin named, hosts never invented (a route is on
/// the Target Environment's own host, a server is the document's own URL), production and unknown environments never offered. Generic «Acme» data.
/// </summary>
public sealed class KnownApiTargetSourcesTests
{
    private static readonly Uri Qa = new("https://app.qa.acme.test/start");

    private static GatewayRoute Route(string id, string env, string path, string? area = null) => new()
    {
        RouteId = id, Environment = env, Path = path, ApiAreaName = area, Evidence = [new GatewayEvidence("Gateway/appsettings.json", 12, "route")],
    };

    private static GatewayReviewResult Review(params GatewayRoute[] routes) => new()
    {
        State = GatewayReviewStates.Reviewed, Environments = [.. routes.Select(r => r.Environment).Distinct()], Routes = routes,
    };

    [Fact]
    public void Gateway_routes_of_the_matching_environment_are_targets_on_the_environments_own_host_with_their_origin()
    {
        var review = Review(Route("person", "QA", "/api/person/{**rest}", "Person"), Route("orders", "Default", "/api/orders/{**rest}"),
            Route("fallback", "QA", "/{**catch-all}"));

        var targets = KnownApiTargetSources.FromGatewayRoutes(review, Qa, "QA");

        targets.Should().ContainSingle();
        targets[0].Name.Should().Be("Person");
        targets[0].Url.Should().Be("https://app.qa.acme.test/api/person");
        targets[0].Origin.Should().Contain("Gateway Review").And.Contain("route person in QA").And.Contain("Gateway/appsettings.json:12");
    }

    [Fact]
    public void Without_a_matching_gateway_environment_the_default_routes_are_used()
    {
        var targets = KnownApiTargetSources.FromGatewayRoutes(Review(Route("orders", "Default", "/api/orders/{**rest}"), Route("dev", "Development", "/api/dev/{**r}")), Qa, "QA");

        targets.Select(t => t.Url).Should().Equal("https://app.qa.acme.test/api/orders");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Custom")]
    [InlineData("RC")]
    [InlineData(null)]
    public void A_production_or_unknown_target_environment_gets_no_gateway_routes(string? type) =>
        KnownApiTargetSources.FromGatewayRoutes(Review(Route("orders", "Default", "/api/orders/{**rest}")), Qa, type).Should().BeEmpty();

    [Fact]
    public void Production_gateway_routes_are_never_offered()
    {
        var review = Review(Route("prod", "Production", "/api/person/{**rest}"));

        KnownApiTargetSources.FromGatewayRoutes(review, Qa, "QA").Should().BeEmpty();
    }

    [Fact]
    public void A_gateway_that_was_not_reviewed_offers_nothing() =>
        KnownApiTargetSources.FromGatewayRoutes(new GatewayReviewResult { State = GatewayReviewStates.NoGateway }, Qa, "QA").Should().BeEmpty();

    private static SourceConfigurationValue Server(SourceEnvironmentRole role, string url, int index) => new()
    {
        SemanticKey = SourceConfigurationKeys.Server(role), Value = url, Environment = role, EvidenceKind = SourceConfigurationEvidenceKind.OpenApi,
        Artifact = "Api/openapi.json", Location = $"servers[{index}]", Basis = "server description \"x\"", LogicalSource = "Acme Members API",
    };

    private static IqrSourceSnapshot Snapshot(params SourceConfigurationValue[] values) => new()
    {
        EvidenceDomains = new SourceEvidenceDomainsSnapshot { ConfigurationValues = new SourceConfigurationValuesEvidence { Values = [.. values] } },
    };

    [Fact]
    public void OpenApi_servers_matching_the_environment_role_are_offered_with_their_own_host_and_origin()
    {
        var snapshot = Snapshot(Server(SourceEnvironmentRole.Test, "https://members.test.acme.test/api", 0),
            Server(SourceEnvironmentRole.Local, "http://localhost:5100/api", 1),
            Server(SourceEnvironmentRole.Production, "https://members.acme.test/api", 2),
            Server(SourceEnvironmentRole.Unclassified, "https://members.other.acme.test/api", 3));

        var qa = KnownApiTargetSources.FromOpenApiServers(snapshot, "QA");
        qa.Should().ContainSingle();
        qa[0].Url.Should().Be("https://members.test.acme.test/api");
        qa[0].Name.Should().Be("Acme Members API");
        qa[0].Origin.Should().Contain("OpenAPI").And.Contain("Api/openapi.json servers[0]");

        KnownApiTargetSources.FromOpenApiServers(snapshot, "Development").Select(t => t.Url).Should().Equal("http://localhost:5100/api");
        KnownApiTargetSources.FromOpenApiServers(snapshot, "Production").Should().BeEmpty();
        KnownApiTargetSources.FromOpenApiServers(snapshot, "Custom").Should().BeEmpty();
    }

    [Fact]
    public void A_test_server_on_a_production_marked_host_is_hidden()
    {
        var snapshot = Snapshot(Server(SourceEnvironmentRole.Test, "https://members-prod.acme.test/api", 0));

        KnownApiTargetSources.FromOpenApiServers(snapshot, "Test").Should().BeEmpty();
    }

    [Fact]
    public void A_snapshot_without_configuration_values_offers_nothing() =>
        KnownApiTargetSources.FromOpenApiServers(new IqrSourceSnapshot(), "QA").Should().BeEmpty();
}
