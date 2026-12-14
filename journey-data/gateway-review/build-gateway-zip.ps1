<#
.SYNOPSIS
  Builds Shop-gateway.zip: the synthetic shop with a YARP proxy that the Gateway Review journey (GatewayReviewWorkflowTests) imports.

.DESCRIPTION
  Written by hand, not cut from M2LB: no M2LB source and no real host is in it (hosts end in .example.test; the Local overlay points at
  localhost). The files are the same as GatewayJourneyData.Files in
  AIAssisted/frontend/BirkNext.Web.PlaywrightTests/Fixtures/GatewayStandIn.cs, which the test builds in memory — this script lets a tester
  import the same project by hand (Prosjektkilder › ZIP) and point a Local Target Environment at a stand-in.
    - Shop.Proxy: Program.cs (AddReverseProxy().LoadFromConfig("ReverseProxy"), two policies, a correlation transform, X-Content-Type-Options),
      Shop.Proxy.csproj (Yarp.ReverseProxy, a ProjectReference to Shop.Common), appsettings.json with three routes (orders, people, the
      anonymous health route) and two clusters, appsettings.Local.json, appsettings.Qa.json (people over plain http) and
      appsettings.Production.json (a «prod-only» route that Gateway Review must never show).
    - Shop.Orders: a minimal API; a one-story specification under Shop.Proxy/specs/001-proxy.
  -Source is accepted (and ignored) so scripts/run-workflow-tests.ps1 can run every journey builder the same way.

.EXAMPLE
  .\build-gateway-zip.ps1
#>
param(
    [string]$Source,
    [string]$OutDir = $PSScriptRoot,
    [string]$Project = 'Shop'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$files = [ordered]@{
    "$Project/$Project.slnx" = '<Solution><Project Path="Shop.Proxy/Shop.Proxy.csproj" /><Project Path="Shop.Orders/Shop.Orders.csproj" /></Solution>'
    "$Project/Shop.Proxy/Shop.Proxy.csproj" = @'
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageReference Include="Yarp.ReverseProxy" Version="2.3.0" /><ProjectReference Include="..\Shop.Common\Shop.Common.csproj" /></ItemGroup>
</Project>
'@
    "$Project/Shop.Proxy/Program.cs" = @'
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
'@
    "$Project/Shop.Proxy/appsettings.json" = @'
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
'@
    "$Project/Shop.Proxy/appsettings.Local.json" = @'
{ "ReverseProxy": { "Clusters": {
    "orders": { "Destinations": { "d1": { "Address": "http://localhost:5301/" } } },
    "people": { "Destinations": { "d1": { "Address": "http://localhost:5302/" } } } } } }
'@
    "$Project/Shop.Proxy/appsettings.Qa.json" = '{ "ReverseProxy": { "Clusters": { "people": { "Destinations": { "d1": { "Address": "http://people-qa.shop.example.test/" } } } } } }'
    "$Project/Shop.Proxy/appsettings.Production.json" = '{ "ReverseProxy": { "Routes": { "prod-only": { "ClusterId": "orders", "AuthorizationPolicy": "anonymous", "Match": { "Path": "/api/prod-only/{**rest}" } } } } }'
    "$Project/Shop.Orders/Shop.Orders.csproj" = '<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>'
    "$Project/Shop.Orders/Program.cs" = 'var app = WebApplication.Create(args); app.MapGet("/api/orders/{id}", (string id) => id); app.Run();'
    "$Project/Shop.Proxy/specs/001-proxy/spec.md" = @'
# Feature Specification: Proxy

## User Scenarios & Testing

### User Story 1 - Route the shop's APIs (Priority: P1)

**Acceptance Scenarios**:

1. **Given** a signed-in user, **When** the frontend calls /api/orders, **Then** the proxy forwards the call to the order service.

## Requirements

- **FR-001**: The proxy MUST require sign-in for every API route.
'@
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$target = Join-Path $OutDir 'Shop-gateway.zip'
if (Test-Path $target) { Remove-Item $target -Force }
$zip = [System.IO.Compression.ZipFile]::Open($target, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $files.GetEnumerator()) {
        $writer = New-Object System.IO.StreamWriter(($zip.CreateEntry($entry.Key)).Open(), (New-Object System.Text.UTF8Encoding($false)))
        try { $writer.Write(($entry.Value -replace "`r`n", "`n")) } finally { $writer.Dispose() }
    }
}
finally { $zip.Dispose() }
[pscustomobject]@{ File = $target; Entries = $files.Count; Bytes = (Get-Item $target).Length }
