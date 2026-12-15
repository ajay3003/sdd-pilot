using BirkNext.GatewayReview;
using BirkNext.Reviews;
using BirkNext.SourceDomains;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (the Gateway Review redesign on the kit ReviewPage; model: DependencyReviewFindings): Gateway Review's adapter onto the shared
/// review model. The route findings become ReviewFinding cards («needs attention» = Medium, a limit; «for information» = Info), the shared G-WAF
/// firewall check adds its High findings, the coverage says what could not be read (gateways detected but not reviewed, the firewall limit), the
/// detected gateway is evidence (never a title word), and the «What was reviewed» diagram is built from the same routes the Routes tab shows:
/// Frontend → API gateway → route → cluster → service. The page builds none of this itself.
/// </summary>
public static class GatewayReviewFindings
{
    public const string FrontendNode = "frontend", GatewayNode = "gateway";

    public static string RouteNode(string routeId) => $"route:{routeId}";
    public static string ClusterNode(string clusterId) => $"cluster:{clusterId}";
    public static string ServiceNode(string service) => $"service:{service}";

    /// <summary>Severity (2026-12-15, the user's mapping): «Attention» is worth a look = Medium (a limit, never «Not ready»); «Info» is Info.</summary>
    public static ReviewSeverity Severity(GatewayFindingSeverity severity) => severity == GatewayFindingSeverity.Attention ? ReviewSeverity.Medium : ReviewSeverity.Info;

    /// <summary>The second grouping of the cards, in plain words.</summary>
    public static string Area(string rule) => rule switch
    {
        GatewayFindingRules.NoPolicy => "Sign-in",
        GatewayFindingRules.HttpDestination => "Encryption",
        GatewayFindingRules.CatchAll or GatewayFindingRules.Shadowed => "Routing",
        GatewayFindingRules.NoTimeout or GatewayFindingRules.NoHealthCheck => "Resilience",
        GatewayFindingRules.CorsAnyWithCredentials => "Browser access",
        GatewayFindingRules.CorrelationNotForwarded => "Logging",
        PublicRouteFirewall.RuleId => "Firewall",
        _ => "Routes",
    };

    /// <summary>The one fix per rule.</summary>
    public static string Fix(string rule) => rule switch
    {
        GatewayFindingRules.NoPolicy => "Set a sign-in policy on the route, or mark it anonymous on purpose",
        GatewayFindingRules.HttpDestination => "Send the route to an https address",
        GatewayFindingRules.CatchAll => "Check that unknown paths should reach the service",
        GatewayFindingRules.Shadowed => "Check which route answers the overlapping calls",
        GatewayFindingRules.NoTimeout => "Set a timeout on the route or the cluster",
        GatewayFindingRules.NoHealthCheck => "Add a health check to the cluster",
        GatewayFindingRules.CorsAnyWithCredentials => "List the allowed origins",
        GatewayFindingRules.CorrelationNotForwarded => "Forward the correlation id to the services",
        _ => "Look at the route",
    };

    /// <summary>The findings of every shown environment (the template merges identical ones into one card with environment badges) and the
    /// G-WAF findings of the shared firewall check.</summary>
    public static IReadOnlyList<ReviewFinding> Findings(GatewayReviewResult review)
    {
        var list = review.Findings.Where(f => f.Environment.Length == 0 || GatewayEnvironments.Visible(f.Environment)).Select(f => new ReviewFinding(f.Id, f.Title, Severity(f.Severity), Area(f.Rule))
        {
            Environments = f.Environment.Length == 0 ? [] : [Display(f.Environment)],
            Fix = Fix(f.Rule),
            Tip = f.Detail,
            Nodes = f.RouteId is { } route ? [RouteNode(route)] : [GatewayNode],
            Evidence = [.. f.Evidence.Select(e => new ReviewEvidence(e.Fact, e.File, e.Line))],
        }).ToList();
        if (review.Firewall is { } firewall)
            list.AddRange(firewall.Findings.Select(f => new ReviewFinding(f.Id, f.Title, ReviewSeverity.High, Area(PublicRouteFirewall.RuleId))
            {
                Environments = [.. f.Environments],
                Fix = PublicRouteFirewall.Fix,
                Tip = $"{f.Subject}: {f.Reason} {PublicRouteFirewall.Tip}",
                Nodes = [.. FirewallNodes(review, f)],
                Evidence = [.. f.Evidence.Select(e => new ReviewEvidence(e.Text, e.File, e.Line))],
            }));
        return list;
    }

    /// <summary>The routes a firewall finding concerns: those whose path lies under the public path, else the gateway.</summary>
    private static IEnumerable<string> FirewallNodes(GatewayReviewResult review, PublicRouteFirewallFinding finding)
    {
        var prefixes = finding.Paths.Select(p => "/" + p.Trim('*', ' ').TrimStart('/')).Where(p => p.Length > 1).ToList();
        var routes = review.Routes.Where(r => r.Path is { } path && prefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r.Prefix, StringComparison.OrdinalIgnoreCase) && r.Prefix.Length > 1))
            .Select(r => RouteNode(r.RouteId)).Distinct().ToList();
        return routes.Count > 0 ? routes : [GatewayNode];
    }

    /// <summary>Routes checked of the routes read; what could not be read is «not checked: why».</summary>
    public static ReviewCoverage Coverage(GatewayReviewResult review)
    {
        var notChecked = new List<ReviewNotChecked>();
        foreach (var other in review.NotReviewed)
            notChecked.Add(new($"{other.Product} routes", "Detected, not reviewed: only YARP gateways are read today"));
        if (review.Firewall is { Limit: { Length: > 0 } limit })
            notChecked.Add(new("Firewall of public routes", limit));
        var routes = review.Routes.Select(r => r.RouteId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return new ReviewCoverage(routes, routes) { Unit = routes == 1 ? "route" : "routes", NotChecked = notChecked };
    }

    /// <summary>What was detected: the gateway product and the project's own name for it (evidence badges, never title words).</summary>
    public static IReadOnlyList<string> Evidence(GatewayReviewResult? review) =>
        review?.Gateway is { } g ? [g.Product, g.Name] : [];

    /// <summary>Gateways found that this review cannot read (a limit badge each).</summary>
    public static IReadOnlyList<string> EvidenceLimits(GatewayReviewResult? review) =>
        review is null ? [] : [.. review.NotReviewed.Select(n => n.Product).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>«Reverse proxy (YARP) in shop.zip · 6 routes»: which result this is.</summary>
    public static string? Identity(GatewayReviewResult? review) => review is { Gateway: { } g }
        ? $"Reverse proxy ({g.Product}) in {review.ArchiveName} · {GatewayReviewPresentation.Plural(review.Routes.Select(r => r.RouteId).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "route")}"
        : null;

    /// <summary>An environment as the page writes it: «QA» upper case (never «Qa»), «Base configuration» for the source's defaults.</summary>
    public static string Display(string environment) => GatewayEnvironments.Classify(environment) switch
    {
        GatewayEnvironmentKind.QA when environment.Trim().Length <= 4 => environment.Trim().ToUpperInvariant(),
        GatewayEnvironmentKind.Test when environment.Trim().Length <= 4 => environment.Trim().ToUpperInvariant(),
        GatewayEnvironmentKind.Default => "Base configuration",
        _ => environment.Trim(),
    };

    /// <summary>The «Environment filter» options (kit EnvironmentPicker): only the shown environments; production and unknown never.</summary>
    public static IReadOnlyList<EnvironmentPicker.Option> EnvironmentOptions(GatewayReviewResult review) =>
        [.. review.Environments.Where(GatewayEnvironments.Visible).Select(e => new EnvironmentPicker.Option(e, Display(e), Kind(e), Tip(e)))];

    private static string Kind(string environment) => GatewayEnvironments.Classify(environment) switch
    {
        GatewayEnvironmentKind.Local => "local",
        GatewayEnvironmentKind.Dev => "development",
        GatewayEnvironmentKind.Test => environment.Trim().StartsWith("tt0", StringComparison.OrdinalIgnoreCase) ? "tt02" : "test",
        GatewayEnvironmentKind.QA => "qa",
        GatewayEnvironmentKind.Default => "base",
        _ => "unknown",
    };

    private static string Tip(string environment) => GatewayEnvironments.Classify(environment) == GatewayEnvironmentKind.Default
        ? "The base settings: the source has no file per environment"
        : $"The base settings merged with the {Display(environment)} settings";

    /// <summary>
    /// «What was reviewed», from the routes of the chosen environment: Frontend → API gateway (the product in its tooltip) → each route (grouped
    /// by service, so the column reads service by service) → its cluster → the service (its API area, else the destination host).
    /// </summary>
    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) WhatWasReviewed(GatewayReviewResult review, string? environment)
    {
        var routes = review.Routes.Where(r => r.Environment == environment)
            .OrderBy(r => ServiceOf(r) ?? "~", StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Order ?? 0).ThenBy(r => r.RouteId, StringComparer.OrdinalIgnoreCase).ToList();
        var flagged = review.Findings.Where(f => f.Environment == environment && f.Severity == GatewayFindingSeverity.Attention && f.RouteId is not null)
            .Select(f => f.RouteId!).ToHashSet(StringComparer.Ordinal);
        var nodes = new List<Diagram.DiagramNode>
        {
            new(FrontendNode, "Frontend", "caller", "Calls the APIs through the gateway"),
            new(GatewayNode, "API gateway", review.Gateway?.Product, review.Gateway is { } g ? $"Detected: reverse proxy ({g.Product}), {GatewayReviewPresentation.Plural(routes.Count, "route")}" : null),
        };
        var edges = new List<Diagram.DiagramEdge> { new(FrontendNode, GatewayNode, "every API call") };
        var seen = new HashSet<string>(StringComparer.Ordinal) { FrontendNode, GatewayNode };
        foreach (var r in routes)
        {
            var id = RouteNode(r.RouteId);
            if (!seen.Add(id)) continue;
            nodes.Add(new(id, r.RouteId, "route", RouteTip(r, review.Code), flagged.Contains(r.RouteId) ? UiColor.Warning : null));
            edges.Add(new(GatewayNode, id, r.Path));
            string? last = id;
            if (r.ClusterId is { } cluster)
            {
                var cid = ClusterNode(cluster);
                if (seen.Add(cid)) nodes.Add(new(cid, cluster, "cluster", GatewayReviewPresentation.DestinationsText(r)));
                edges.Add(new(id, cid));
                last = cid;
            }
            if (ServiceOf(r) is { } service)
            {
                var sid = ServiceNode(service);
                if (seen.Add(sid)) nodes.Add(new(sid, service, "service"));
                if (!edges.Any(e => e.From == last && e.To == sid)) edges.Add(new(last!, sid));
            }
        }
        return (nodes, edges);
    }

    private static string? ServiceOf(GatewayRoute r) => r.ApiAreaName ?? r.Destinations.FirstOrDefault()?.Host;

    /// <summary>The route's badges as one line: sign-in, health check, timeout, retries, rate limit.</summary>
    public static string RouteTip(GatewayRoute r, GatewayCodeFacts code) =>
        $"{r.Path ?? "no path"} · Sign-in: {GatewayReviewPresentation.PolicyText(r, code)} · Health check: {(r.Health is { Active: true } or { Passive: true } ? "yes" : "none")}"
        + $" · Timeout: {TimeoutText(r.Timeout ?? code.DefaultTimeout)} · Retries: {r.Retries ?? "none"} · Rate limit: {r.RateLimiterPolicy ?? "none"}";

    /// <summary>«00:00:30» → «30 s»; a policy name stays as written; null → «none».</summary>
    public static string TimeoutText(string? timeout) => timeout is null ? "none"
        : TimeSpan.TryParse(timeout, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t.TotalSeconds < 120 ? $"{t.TotalSeconds:0} s" : $"{t.TotalMinutes:0.#} min"
        : timeout;
}
