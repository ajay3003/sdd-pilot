using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.GatewayReview;
using BirkNext.Integrations;
using BirkNext.RuntimeAuthentication;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.SignIn;

/// <summary>
/// 2026-12-14 (known gaps: «Known AQR targets from Gateway routes and OpenAPI servers»): two more places BirkNext knows an API from, besides the API
/// areas, saved calls, earlier sessions and source pages. Pure — reads stored evidence only, sends nothing.
/// <list type="bullet">
/// <item>Gateway Review routes: the routes of the gateway environment that matches the Target Environment (else the gateway's Default routes), on the
/// Target Environment's own host. A catch-all route is not an API. Production and unknown gateway environments are never read (Gateway Review's rule).</item>
/// <item>OpenAPI <c>servers</c>: the server URLs an imported OpenAPI document declares, as Source Analysis classified them by their own description.
/// Only a server whose role matches the Target Environment (Local/Development → local, QA/Test → test) is offered; production, unclassified and
/// production-marked hosts are hidden. The host is the document's own — never invented.</item>
/// </list>
/// Each target names its origin. A Target Environment of an unknown type (or production) gets none.
/// </summary>
public static class KnownApiTargetSources
{
    public const string GatewayOrigin = "Gateway Review", OpenApiOrigin = "an OpenAPI document's servers";

    /// <summary>The Gateway Review routes of the environment as targets on <paramref name="target"/>'s host.</summary>
    public static IReadOnlyList<KnownApiTarget> FromGatewayRoutes(GatewayReviewResult review, Uri target, string? environmentType)
    {
        if (review is not { State: GatewayReviewStates.Reviewed } || !KnownEnvironment(environmentType)) return [];
        var visible = review.Environments.Where(GatewayEnvironments.Visible).ToList();
        var environment = GatewayEnvironments.Match(visible, environmentType)
            ?? visible.FirstOrDefault(e => GatewayEnvironments.Classify(e) == GatewayEnvironmentKind.Default);
        if (environment is null) return [];
        var origin = new Uri(target.GetLeftPart(UriPartial.Authority) + "/");
        return [.. review.Routes
            .Where(r => r.Environment == environment && !r.CatchAll && GatewayPaths.Prefix(r.Path) is { Length: > 1 })
            .Select(r =>
            {
                var prefix = GatewayPaths.Prefix(r.Path).TrimEnd('/');
                var where = r.Evidence.FirstOrDefault() is { } e ? $", {e.Text}" : "";
                return new KnownApiTarget(r.ApiAreaName is { Length: > 0 } area ? area : BirkNext.Api.Services.LocalHttpsProxy.ApiSignInOverview.Name(prefix),
                    new Uri(origin, prefix.TrimStart('/')).ToString(), $"{GatewayOrigin} (route {r.RouteId} in {environment}{where})");
            })
            .DistinctBy(t => t.Url, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The OpenAPI servers of the snapshot whose role matches the Target Environment.</summary>
    public static IReadOnlyList<KnownApiTarget> FromOpenApiServers(IqrSourceSnapshot? snapshot, string? environmentType)
    {
        if (snapshot?.EvidenceDomains?.ConfigurationValues?.Values is not { Count: > 0 } values || RoleOf(environmentType) is not { } role) return [];
        return [.. values
            .Where(v => v.EvidenceKind == SourceConfigurationEvidenceKind.OpenApi && v.Environment == role
                        && v.SemanticKey == SourceConfigurationKeys.Server(role) && !v.Sensitive && !v.SecretReference)
            .Select(v => (Value: v, Url: Uri.TryCreate(v.Value, UriKind.Absolute, out var u) && u.Scheme is "https" or "http" && u.UserInfo.Length == 0 ? u : null))
            .Where(x => x.Url is not null && (x.Url.IsLoopback || !ActiveEventPolicy.LooksLikeProduction(x.Url.Host)))
            .Select(x => new KnownApiTarget(x.Value.LogicalSource is { Length: > 0 } title ? title : BirkNext.Api.Services.LocalHttpsProxy.ApiSignInOverview.Name(x.Url!.AbsolutePath is "/" ? x.Url.Host : x.Url.AbsolutePath),
                x.Url!.GetLeftPart(UriPartial.Path).TrimEnd('/'), $"{OpenApiOrigin} ({x.Value.Artifact} {x.Value.Location}: {x.Value.Basis})"))
            .DistinctBy(t => t.Url, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Local and Development read local servers; QA and Test read test servers; anything else (Production, RC, Custom, blank) reads none.</summary>
    public static SourceEnvironmentRole? RoleOf(string? environmentType) => (environmentType ?? "").Trim().ToLowerInvariant() switch
    {
        "local" or "development" => SourceEnvironmentRole.Local,
        "qa" or "test" => SourceEnvironmentRole.Test,
        _ => null,
    };

    private static bool KnownEnvironment(string? environmentType) => RoleOf(environmentType) is not null;
}
