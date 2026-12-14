using System.Net;
using System.Net.Sockets;
using System.Text;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// 2026-12-14: a local stand-in reverse proxy for Gateway Review (http://localhost:&lt;free port&gt;; nothing external). It answers like the YARP
/// gateway in <see cref="GatewayJourneyData"/>:
/// <list type="bullet">
/// <item>/api/orders/… and /api/people/… without the API key: 401</item>
/// <item>/api/orders/… with <c>X-Api-Key: <see cref="Key"/></c>: 200</item>
/// <item>/api/people/… with the key: 502 — its backend is down (fast, no hang)</item>
/// <item>/health: 200 without sign-in (the anonymous route)</item>
/// <item>anything else: 404 (not forwarded)</item>
/// </list>
/// Every answer echoes <c>X-Correlation-ID</c> and carries <c>X-Content-Type-Options: nosniff</c>. Only GET/HEAD/OPTIONS are counted as safe;
/// <see cref="Unsafe"/> counts anything else, so a test proves Gateway Review never sends one.
/// </summary>
public sealed class GatewayStandIn : IAsyncDisposable
{
    public const string Key = "pw-gateway-stand-in-key";
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private int _calls, _unsafe;

    public string Url { get; }
    public int Calls => _calls;
    public int Unsafe => _unsafe;

    public GatewayStandIn()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Url = $"http://localhost:{port}";
        _listener.Prefixes.Add(Url + "/");
    }

    public void Start()
    {
        _listener.Start();
        _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception) when (_stop.IsCancellationRequested) { return; }
                catch (HttpListenerException) { return; }
                _ = Task.Run(() => Handle(context));
            }
        });
    }

    private void Handle(HttpListenerContext c)
    {
        Interlocked.Increment(ref _calls);
        if (c.Request.HttpMethod is not ("GET" or "HEAD" or "OPTIONS")) Interlocked.Increment(ref _unsafe);
        var path = c.Request.Url!.AbsolutePath;
        var signedIn = c.Request.Headers["X-Api-Key"] == Key;
        var status = path switch
        {
            "/health" => 200,
            _ when path.StartsWith("/api/orders", StringComparison.Ordinal) || path.StartsWith("/api/people", StringComparison.Ordinal) =>
                !signedIn ? 401 : path.StartsWith("/api/people", StringComparison.Ordinal) ? 502 : 200,
            _ => 404,
        };
        var r = c.Response;
        r.StatusCode = status;
        r.Headers["X-Content-Type-Options"] = "nosniff";
        if (c.Request.Headers["X-Correlation-ID"] is { Length: > 0 } correlation) r.Headers["X-Correlation-ID"] = correlation;
        var body = Encoding.UTF8.GetBytes(status == 200 ? "{\"ok\":true}" : $"{{\"status\":{status}}}");
        r.ContentType = "application/json";
        r.ContentLength64 = body.Length;
        try { r.OutputStream.Write(body); r.Close(); } catch (HttpListenerException) { } catch (ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { _listener.Stop(); _listener.Close(); } catch (ObjectDisposedException) { }
        if (_loop is not null) try { await _loop; } catch (Exception) { }
    }
}

/// <summary>
/// 2026-12-14: the synthetic project the Gateway Review journey imports — a small shop with a YARP proxy («Shop.Proxy»), written here, not cut
/// from M2LB (journey-data/gateway-review/README.md; <c>build-gateway-zip.ps1</c> writes the same files for a manual run). Environments: Local
/// (the stand-in), Qa and Production; Production adds a route «prod-only» that must never be shown.
/// </summary>
public static class GatewayJourneyData
{
    public const string ProductionOnlyRoute = "prod-only";

    public static Dictionary<string, string> Files(string project) => new()
    {
        [$"{project}/{project}.slnx"] = "<Solution><Project Path=\"Shop.Proxy/Shop.Proxy.csproj\" /><Project Path=\"Shop.Orders/Shop.Orders.csproj\" /></Solution>",
        [$"{project}/Shop.Proxy/Shop.Proxy.csproj"] = """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
              <ItemGroup><PackageReference Include="Yarp.ReverseProxy" Version="2.3.0" /><ProjectReference Include="..\Shop.Common\Shop.Common.csproj" /></ItemGroup>
            </Project>
            """,
        [$"{project}/Shop.Proxy/Program.cs"] = """
            var builder = WebApplication.CreateBuilder(args);
            builder.Services.AddAuthorization(o =>
            {
                o.AddPolicy("orders", p => p.RequireAuthenticatedUser());
                o.AddPolicy("people", p => p.RequireAuthenticatedUser());
            });
            builder.Services.AddReverseProxy()
                .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
                .AddTransforms(ctx => ctx.AddRequestTransform(t => { t.ProxyRequest.Headers.TryAddWithoutValidation("X-Correlation-ID", t.HttpContext.Request.Headers["X-Correlation-ID"].ToString()); return ValueTask.CompletedTask; }));
            var app = builder.Build();
            app.Use(async (ctx, next) =>
            {
                ctx.Response.Headers["X-Correlation-ID"] = ctx.Request.Headers["X-Correlation-ID"].ToString();
                ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
                await next();
            });
            app.MapReverseProxy();
            app.Run();
            """,
        [$"{project}/Shop.Proxy/appsettings.json"] = """
            {
              "ReverseProxy": {
                "Routes": {
                  "orders": { "ClusterId": "orders", "AuthorizationPolicy": "orders", "Match": { "Path": "/api/orders/{**rest}" } },
                  "people": { "ClusterId": "people", "AuthorizationPolicy": "people", "Match": { "Path": "/api/people/{**rest}" } },
                  "health": { "ClusterId": "orders", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/health" } }
                },
                "Clusters": {
                  "orders": { "Destinations": { "d1": { "Address": "https://orders.shop.example.test/" } },
                              "HealthCheck": { "Active": { "Enabled": true, "Path": "/health/ready" } } },
                  "people": { "Destinations": { "d1": { "Address": "https://people.shop.example.test/" } } }
                }
              }
            }
            """,
        [$"{project}/Shop.Proxy/appsettings.Local.json"] = """
            { "ReverseProxy": { "Clusters": {
                "orders": { "Destinations": { "d1": { "Address": "http://localhost:5301/" } } },
                "people": { "Destinations": { "d1": { "Address": "http://localhost:5302/" } } } } } }
            """,
        [$"{project}/Shop.Proxy/appsettings.Qa.json"] = """
            { "ReverseProxy": { "Clusters": { "people": { "Destinations": { "d1": { "Address": "http://people-qa.shop.example.test/" } } } } } }
            """,
        [$"{project}/Shop.Proxy/appsettings.Production.json"] = $$"""
            { "ReverseProxy": { "Routes": { "{{ProductionOnlyRoute}}": { "ClusterId": "orders", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/api/prod-only/{**rest}" } } } } }
            """,
        [$"{project}/Shop.Orders/Shop.Orders.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>",
        [$"{project}/Shop.Orders/Program.cs"] = "var app = WebApplication.Create(args); app.MapGet(\"/api/orders/{id}\", (string id) => id); app.Run();",
        [$"{project}/Shop.Proxy/specs/001-proxy/spec.md"] = """
            # Feature Specification: Proxy

            ## User Scenarios & Testing

            ### User Story 1 - Route the shop's APIs (Priority: P1)

            **Acceptance Scenarios**:

            1. **Given** a signed-in user, **When** the frontend calls /api/orders, **Then** the proxy forwards the call to the order service.

            ## Requirements

            - **FR-001**: The proxy MUST require sign-in for every API route.
            """,
    };
}
