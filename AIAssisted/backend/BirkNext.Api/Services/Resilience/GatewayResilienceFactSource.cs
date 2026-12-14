using System.Globalization;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.GatewayReview;
using BirkNext.GatewayReview;
using BirkNext.Integrations;
using BirkNext.Resilience;
using Microsoft.Extensions.Caching.Memory;

namespace BirkNext.Api.Services.Resilience;

/// <summary>
/// 2026-12-14: the Gateway layer of the Resilience overview, from Gateway Review. It builds the snapshot's gateway review with the same builder
/// as <see cref="GatewayReviewService"/> (cached per snapshot) and maps its routes to <see cref="ResilienceFact"/>s: one per environment, cluster
/// and timeout setting (routes to the same cluster with the same timeouts are one fact), the service the cluster's destination belongs to, the
/// route's request timeout (or the code's default request timeout) as the total, the cluster's ActivityTimeout per try (YARP's 100 s default
/// when the source sets none), no retries (YARP does not retry), 504 on a timeout, the health check as a note, file:line evidence. Declared in
/// source only; nothing is called. Production is never shown: the analyzer leaves production overlays out, and a fact or address that may
/// belong to production is left out here too.
/// </summary>
public sealed partial class GatewayResilienceFactSource(IMemoryCache? cache = null) : IResilienceFactSource
{
    public const string NoSnapshot = "No Source Analysis snapshot is selected.";
    public const string NothingFound = "No reverse proxy or API gateway was found in this source.";
    public const string NoRoutes = "The gateway's routes are not in its configuration (routes built in code are not read).";
    public const string NoRetries = "YARP does not retry a forwarded request; no retry is configured here.";
    public const string DefaultActivity = "YARP's default activity timeout (100 s): the cluster sets no HttpRequest:ActivityTimeout.";
    public static readonly TimeSpan YarpActivityDefault = TimeSpan.FromSeconds(100);

    public ResilienceLayer Layer => ResilienceLayer.Gateway;

    /// <summary>The link to Gateway Review. The page turns it off when Gateway Review is hidden in Feature Visibility.</summary>
    public static ResilienceToolLink Tool => new("Gateway Review", "gateway-review", true);

    public ResilienceFactSet Read(IqrSourceSnapshot? snapshot)
    {
        if (snapshot is null) return new(Layer, ResilienceSourceState.NotAnalysed, NoSnapshot, [], Tool);
        return FromReview(Review(snapshot), snapshot.HttpResilienceEvidence?.Services ?? []);
    }

    private GatewayReviewResult Review(IqrSourceSnapshot snapshot)
    {
        if (cache is null) return GatewayReviewBuilder.Build(snapshot, null, []);
        var key = $"gateway-resilience:{snapshot.Id}:{snapshot.AnalyzedAt.UtcTicks}";
        if (cache.TryGetValue(key, out GatewayReviewResult? cached) && cached is not null) return cached;
        var result = GatewayReviewBuilder.Build(snapshot, null, []);
        cache.Set(key, result, TimeSpan.FromMinutes(30));
        return result;
    }

    /// <summary>One gateway review as the Gateway layer: its state, and every route mapped (grouped per cluster and timeouts), production left out.</summary>
    /// <param name="services">The services of the source (the HTTP layer's), to name the service each cluster sends to.</param>
    public static ResilienceFactSet FromReview(GatewayReviewResult review, IReadOnlyList<string> services)
    {
        switch (review.State)
        {
            case GatewayReviewStates.NoSource: return new(ResilienceLayer.Gateway, ResilienceSourceState.NotAnalysed, review.StateReason, [], Tool);
            case GatewayReviewStates.NoGateway: return new(ResilienceLayer.Gateway, ResilienceSourceState.NothingFound, NothingFound, [], Tool);
            case GatewayReviewStates.NotReviewed:
                return new(ResilienceLayer.Gateway, ResilienceSourceState.NotAvailable, review.StateReason ?? $"{review.Gateway?.DisplayName}: detected, not reviewed.", [], Tool);
        }
        var gateway = review.Gateway!;
        var self = GatewayService(gateway, services);
        // A gateway configured only in its base file is the same in every environment the overview shows.
        var onlyDefault = review.Environments.Count == 1 && review.Environments[0] == "Default";
        var facts = new List<ResilienceFact>();
        var hidden = 0;
        foreach (var group in review.Routes.GroupBy(r => (r.Environment, Cluster: r.ClusterId ?? r.RouteId, r.RouteTimeout, r.TimeoutPolicy, r.ActivityTimeout)))
        {
            var routes = group.OrderBy(r => r.RouteId, StringComparer.Ordinal).ToList();
            var fact = Map(routes, self, services, review.Code, onlyDefault ? "*" : group.Key.Environment);
            if (!ResilienceProduction.Shown(fact)) { hidden++; continue; }
            facts.Add(ResilienceProduction.WithoutProductionAddress(fact));
        }
        if (facts.Count == 0)
            return new(ResilienceLayer.Gateway, ResilienceSourceState.NotAvailable, $"{gateway.DisplayName}: {NoRoutes}", [], Tool,
                Limitations: [NoRoutes]);
        List<string> limitations = ["Routes built in code are not read.", "Retries are not YARP configuration; a resilience handler added in code is not read."];
        return new(ResilienceLayer.Gateway, ResilienceSourceState.Reviewed, null, facts, Tool,
            onlyDefault ? null : [.. review.Environments], review.HiddenEnvironments + hidden, limitations);
    }

    /// <summary>The gateway's own service name as the HTTP layer names services (its top-level folder or project), else its display name.</summary>
    public static string GatewayService(GatewayDetection gateway, IReadOnlyList<string> services)
    {
        var dir = (gateway.Project ?? "").Replace('\\', '/').Trim('/');
        var top = dir.Contains('/') ? dir[..dir.IndexOf('/')] : dir;
        if (top.Length > 0 && services.FirstOrDefault(s => s.Equals(top, StringComparison.OrdinalIgnoreCase)) is { } byFolder) return byFolder;
        var project = dir.Length > 0 ? dir[(dir.LastIndexOf('/') + 1)..] : "";
        if (project.Length > 0 && HttpResilienceSourceAnalyzer.ProjectService(project) is { Length: > 0 } byProject) return byProject;
        return gateway.Name;
    }

    /// <summary>Routes of one environment that forward to one cluster with the same timeouts, as one Gateway-layer fact.</summary>
    public static ResilienceFact Map(IReadOnlyList<GatewayRoute> routes, string self, IReadOnlyList<string> services, GatewayCodeFacts code, string environment)
    {
        var first = routes[0];
        var cluster = first.ClusterId ?? first.RouteId;
        var address = first.Destinations.FirstOrDefault()?.Address;
        var target = TargetService(first, services, self);
        var gaps = new List<ResilienceGap>();
        var notes = new List<string> { NoRetries };

        TimeSpan? total = null;
        if (first.RouteTimeout is { } rt)
        {
            if (Duration(rt) is { } t) total = t;
            else gaps.Add(new(ResilienceAspect.TotalTimeout, $"route Timeout «{rt}» is not a duration BirkNext can read"));
        }
        else if (first.TimeoutPolicy is { } policy)
            gaps.Add(new(ResilienceAspect.TotalTimeout, $"timeout policy «{policy}»: its value is set in code"));
        else if (code.DefaultTimeout is { } dt)
        {
            if (CodeDuration(dt) is { } t) { total = t; notes.Add($"The gateway's default request timeout ({dt}) applies: the route sets none."); }
            else gaps.Add(new(ResilienceAspect.TotalTimeout, $"default request timeout «{dt}»: set in code, not a fixed duration"));
        }

        TimeSpan? attempt;
        if (first.ActivityTimeout is { } at)
        {
            attempt = Duration(at);
            if (attempt is null) gaps.Add(new(ResilienceAspect.AttemptTimeout, $"ActivityTimeout «{at}» is not a duration BirkNext can read"));
        }
        else { attempt = YarpActivityDefault; notes.Add(DefaultActivity); }

        if (first.Health is { } h)
            notes.Add(h.Active
                ? $"Active health check{(h.Path is { } p ? $" on {p}" : "")}: a destination that fails it gets no traffic until it passes again."
                : "Passive health check: a destination that keeps failing is taken out for a while.");
        if (first.Destinations.Count > 1) notes.Add($"{first.Destinations.Count} destinations{(first.LoadBalancing is { } lb ? $", load balancing {lb}" : "")}.");

        var paths = routes.Select(r => r.Path).Where(p => p is { Length: > 0 }).Distinct().ToList();
        var evidence = routes.SelectMany(r => r.Evidence.Where(e => e.Fact.StartsWith("Route ", StringComparison.Ordinal) || e.Fact.StartsWith("Timeout", StringComparison.Ordinal)
                || e.Fact.StartsWith("ActivityTimeout", StringComparison.Ordinal) || e.Fact.StartsWith("Active health", StringComparison.Ordinal)))
            .Concat(first.Destinations.Select(d => d.Evidence))
            .Select(e => new ResilienceEvidence(e.File, e.Line, e.Fact)).Distinct().ToList();

        return new ResilienceFact
        {
            Layer = ResilienceLayer.Gateway,
            Service = self,
            Dependency = target ?? cluster,
            DependencyService = target,
            Mechanism = routes.Count == 1
                ? $"route {first.RouteId}{(first.Path is { } path ? $" ({path})" : "")} › cluster {cluster}"
                : $"routes {string.Join(", ", routes.Select(r => r.RouteId))} › cluster {cluster}",
            Environment = environment,
            Address = address,
            AttemptTimeout = attempt,
            TotalTimeout = total,
            Retries = 0,
            TimeoutStatus = 504,
            Methods = [.. routes.SelectMany(r => r.Methods).Distinct(StringComparer.OrdinalIgnoreCase)],
            Gaps = gaps,
            Notes = paths.Count > 1 ? [.. notes, $"Paths: {string.Join(", ", paths)}."] : notes,
            Evidence = evidence,
        };
    }

    /// <summary>The service of the source a cluster sends to: by cluster, route or API-area service name, then the destination's host.</summary>
    public static string? TargetService(GatewayRoute route, IReadOnlyList<string> services, string self)
    {
        var address = route.Destinations.FirstOrDefault()?.Address;
        foreach (var name in new[] { route.Service, route.ClusterId, route.RouteId }.Where(n => n is { Length: > 0 }).Select(n => n!))
            foreach (var form in new[] { name, name.EndsWith('s') ? name[..^1] : name }.Distinct())
                if (HttpResilienceSourceAnalyzer.MapService(form, null, null, services, self) is { } mapped) return mapped;
        return address is null ? null : HttpResilienceSourceAnalyzer.MapService("", null, address, services, self);
    }

    /// <summary>A YARP configuration duration («00:00:30», «1.00:00:00»); null when it is not one.</summary>
    public static TimeSpan? Duration(string? text) =>
        text is not null && TimeSpan.TryParse(text.Trim(), CultureInfo.InvariantCulture, out var t) && t > TimeSpan.Zero ? t : null;

    /// <summary>A duration written in code: TimeSpan.FromSeconds(30), FromMilliseconds, FromMinutes; null for anything else.</summary>
    public static TimeSpan? CodeDuration(string? text)
    {
        if (text is null || CodePattern().Match(text) is not { Success: true } m) return null;
        var value = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return m.Groups[1].Value switch
        {
            "Milliseconds" => TimeSpan.FromMilliseconds(value),
            "Seconds" => TimeSpan.FromSeconds(value),
            "Minutes" => TimeSpan.FromMinutes(value),
            _ => TimeSpan.FromHours(value),
        };
    }

    [GeneratedRegex(@"TimeSpan\.From(Milliseconds|Seconds|Minutes|Hours)\(\s*(\d+(?:\.\d+)?)\s*\)")]
    private static partial Regex CodePattern();
}
