using BirkNext.Api.Services.GatewayReview;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.GatewayReview;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.GatewayReview;

/// <summary>
/// 2026-12-14: Gateway Review reads a YARP gateway from source: the project that calls AddReverseProxy(), the ReverseProxy section per
/// environment (base appsettings.json merged with appsettings.{Env}.json), never production, the code facts, and file:line for every fact.
/// Synthetic source shaped like the M2LB Proxy (no M2LB-derived file and no real host).
/// </summary>
public sealed class GatewaySourceAnalyzerTests
{
    internal const string Program = """
        using Microsoft.AspNetCore.Authorization;
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddAuthorization(o =>
        {
            o.AddPolicy("orders", p => p.RequireAuthenticatedUser());
            o.AddPolicy("people", p => p.RequireAuthenticatedUser());
        });
        builder.Services.AddCors(o => o.AddPolicy("open", p => p.AllowAnyOrigin().AllowCredentials()));
        builder.Services.AddRequestTimeouts(o => o.DefaultPolicy = new RequestTimeoutPolicy { Timeout = TimeSpan.FromSeconds(30) });
        builder.Services.AddReverseProxy()
            .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
            .AddTransforms(ctx => ctx.AddRequestTransform(t => { t.ProxyRequest.Headers.Remove("X-Correlation-ID"); t.ProxyRequest.Headers.Add("X-Correlation-ID", t.HttpContext.TraceIdentifier); return ValueTask.CompletedTask; }));
        var app = builder.Build();
        app.Use(async (ctx, next) => { ctx.Response.Headers["X-Content-Type-Options"] = "nosniff"; ctx.Response.Headers["X-Correlation-ID"] = ctx.TraceIdentifier; await next(); });
        app.MapReverseProxy().RequireAuthorization();
        app.Run();
        """;

    internal const string Base = """
        {
          // comments and trailing commas are allowed in appsettings
          "ReverseProxy": {
            "Routes": {
              "orders": {
                "ClusterId": "orders",
                "AuthorizationPolicy": "orders",
                "Match": { "Path": "/api/orders/{**catch-all}", "Methods": [ "GET", "POST" ] },
                "Transforms": [ { "PathPattern": "/{**catch-all}" } ],
              },
              "people": {
                "ClusterId": "people",
                "AuthorizationPolicy": "people",
                "Match": { "Path": "/api/people/{**catch-all}" }
              },
              "health": {
                "ClusterId": "orders",
                "AuthorizationPolicy": "anonymous",
                "Match": { "Path": "/health" }
              }
            },
            "Clusters": {
              "orders": {
                "Destinations": { "d1": { "Address": "https://orders.example.test/" } },
                "HealthCheck": { "Active": { "Enabled": true, "Path": "/health/ready", "Interval": "00:00:30" } }
              },
              "people": {
                "Destinations": { "d1": { "Address": "https://people.example.test/" } }
              }
            }
          }
        }
        """;

    internal const string Qa = """
        {
          "ReverseProxy": {
            "Clusters": {
              "people": { "Destinations": { "d1": { "Address": "http://people-qa.internal.example.test/" } } }
            }
          }
        }
        """;

    internal const string Production = """
        { "ReverseProxy": { "Routes": { "people": { "AuthorizationPolicy": "anonymous" } } } }
        """;

    internal const string Project = """
        <Project Sdk="Microsoft.NET.Sdk.Web">
          <ItemGroup>
            <PackageReference Include="Yarp.ReverseProxy" Version="2.3.0" />
            <ProjectReference Include="..\Shop.Common\Shop.Common.csproj" />
          </ItemGroup>
        </Project>
        """;

    internal static GatewaySourceEvidence Analyze(params (string Path, string Content)[] configuration) =>
        GatewaySourceAnalyzer.Analyze(
            [new("src/Shop.Proxy/Program.cs", Program), new("src/Shop.Proxy/Shop.Proxy.csproj", Project), new("src/Shop.Api/Program.cs", "var app = WebApplication.Create(); app.Run();")],
            [.. configuration.Select(c => new SourceFile(c.Path, c.Content))], [], [])!;

    private static GatewaySourceEvidence Standard() => Analyze(
        ("src/Shop.Proxy/appsettings.json", Base), ("src/Shop.Proxy/appsettings.Qa.json", Qa), ("src/Shop.Proxy/appsettings.Development.json", "{}"),
        ("src/Shop.Proxy/appsettings.Production.json", Production));

    [Fact]
    public void Finds_the_YARP_project_and_names_it()
    {
        var e = Standard();
        e.Gateway.Should().NotBeNull();
        e.Gateway!.Kind.Should().Be(GatewayKind.Yarp);
        e.Gateway.Reviewed.Should().BeTrue();
        e.Gateway.Name.Should().Be("Shop Proxy");
        e.Gateway.DisplayName.Should().Be("Shop Proxy (YARP)");
        GatewayNames.PageTitle(e.Gateway).Should().Be("Gateway Review", "the title is generic; the gateway is evidence (ui-rules.md rule 5)");
        e.Gateway.Project.Should().Be("src/Shop.Proxy");
        e.Gateway.Evidence.Should().ContainSingle(x => x.File == "src/Shop.Proxy/Program.cs" && x.Line == 10);
    }

    [Fact]
    public void Shows_dev_and_QA_merged_with_the_base_and_never_production()
    {
        var e = Standard();
        e.Environments.Should().Equal("Development", "Qa");
        e.HiddenEnvironments.Should().Be(1, "production is counted, not shown");
        e.Routes.Should().NotContain(r => r.Environment.Contains("Prod", StringComparison.OrdinalIgnoreCase));
        e.Routes.Where(r => r.Environment == "Qa").Select(r => r.RouteId).Should().BeEquivalentTo(["orders", "people", "health"]);
        var people = e.Routes.Single(r => r.Environment == "Qa" && r.RouteId == "people");
        people.AuthorizationPolicy.Should().Be("people", "production's «anonymous» never leaks into QA");
        people.Destinations.Single().Address.Should().Be("http://people-qa.internal.example.test/");
        people.Destinations.Single().Evidence.File.Should().Be("src/Shop.Proxy/appsettings.Qa.json");
        e.Routes.Single(r => r.Environment == "Development" && r.RouteId == "people").Destinations.Single().Address.Should().Be("https://people.example.test/");
    }

    [Fact]
    public void Reads_every_route_fact_with_file_and_line()
    {
        var orders = Standard().Routes.Single(r => r.Environment == "Qa" && r.RouteId == "orders");
        orders.Path.Should().Be("/api/orders/{**catch-all}");
        orders.Methods.Should().Equal("GET", "POST");
        orders.ClusterId.Should().Be("orders");
        orders.Health!.Active.Should().BeTrue();
        orders.Health.Path.Should().Be("/health/ready");
        orders.Transforms.Should().ContainSingle(t => t.Kind == GatewayTransformKind.Path);
        orders.Evidence.Should().Contain(x => x.File == "src/Shop.Proxy/appsettings.json" && x.Fact.StartsWith("AuthorizationPolicy orders") && x.Line == 7);
        orders.Evidence.Should().Contain(x => x.Fact.StartsWith("Match.Path") && x.Line == 8);
        orders.Evidence.Should().OnlyContain(x => x.Line > 0);
    }

    [Fact]
    public void Reads_the_code_facts()
    {
        var code = Standard().Code;
        code.FallbackRequiresSignIn.Should().BeTrue("MapReverseProxy().RequireAuthorization()");
        code.Policies.Should().Contain(["orders", "people"]);
        code.CorrelationHeader.Should().Be("X-Correlation-ID");
        code.CorrelationReplacesCaller.Should().BeTrue("the transform sets the gateway's TraceIdentifier");
        code.CorrelationReturned.Should().BeTrue();
        code.DefaultTimeout.Should().NotBeNull();
        code.SecurityHeaders.Should().Contain("X-Content-Type-Options");
        code.CorsPolicies.Should().ContainSingle(c => c.Name == "open" && c.AnyOrigin && c.AllowCredentials);
        code.Packages.Should().Contain(["Yarp.ReverseProxy", "Shop.Common"]);
        code.Evidence.Should().OnlyContain(x => x.File.StartsWith("src/Shop.Proxy/") && x.Line > 0);
    }

    [Fact]
    public void Only_production_overlays_hide_the_base_too()
    {
        var e = Analyze(("src/Shop.Proxy/appsettings.json", Base), ("src/Shop.Proxy/appsettings.Production.json", Production));
        e.Environments.Should().BeEmpty("the base is what production runs when only a production overlay exists");
        e.Routes.Should().BeEmpty();
        e.HiddenEnvironments.Should().Be(1);
    }

    [Fact]
    public void A_base_alone_is_shown_as_Default()
    {
        var e = Analyze(("src/Shop.Proxy/appsettings.json", Base));
        e.Environments.Should().Equal("Default");
        e.Routes.Should().HaveCount(3);
    }

    [Fact]
    public void Without_YARP_there_is_no_gateway_but_API_Management_and_nginx_are_detected_not_reviewed()
    {
        var none = GatewaySourceAnalyzer.Analyze([new("src/Api/Program.cs", "var app = WebApplication.Create(); app.Run();")], [], [], [])!;
        none.Gateway.Should().BeNull();
        none.NotReviewed.Should().BeEmpty();

        var apim = GatewaySourceAnalyzer.Analyze([], [], [new("infra/apim.tf", "resource \"azurerm_api_management\" \"gw\" {\n  name = \"gw\"\n}")], ["infra/apim.tf", "deploy/proxy/nginx.conf"])!;
        apim.Gateway.Should().BeNull();
        apim.NotReviewed.Select(n => n.Kind).Should().BeEquivalentTo([GatewayKind.AzureApiManagement, GatewayKind.Nginx]);
        apim.NotReviewed.Should().OnlyContain(n => !n.Reviewed && n.NotReviewedReason!.StartsWith("Detected, not reviewed"));
    }

    [Fact]
    public void A_broken_file_never_fails_the_import()
    {
        var e = Analyze(("src/Shop.Proxy/appsettings.json", "{ \"ReverseProxy\": { \"Routes\": "), ("src/Shop.Proxy/appsettings.Qa.json", Qa));
        e.Gateway.Should().NotBeNull("the gateway is still detected from code");
    }

    [Fact]
    public void Flatten_tracks_lines_through_comments_and_arrays()
    {
        var values = GatewaySourceAnalyzer.Flatten(Base, "a.json");
        values["ReverseProxy:Routes:orders:Match:Methods:1"].Value.Should().Be("POST");
        values["ReverseProxy:Routes:orders:Match:Methods:1"].Line.Should().Be(8);
        values["ReverseProxy:Clusters:orders:HealthCheck:Active:Enabled"].Value.Should().BeEquivalentTo("true");
    }
}
