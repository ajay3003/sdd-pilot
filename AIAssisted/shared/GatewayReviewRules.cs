using BirkNext.TestPlanning;

namespace BirkNext.GatewayReview;

// 2026-12-14: Gateway Review's rules — environments (production hidden), paths, findings, changes, the checks generated per route and their
// expected statuses, latency, the frontend-host analysis, the testplan verdicts and the story closure hook. Pure: no I/O, compiled by the backend
// and the frontend. Design: AIAssisted/docs/testing/gateway-review-2026-12-14.md.

public static class GatewayNames
{
    public static string Product(GatewayKind kind) => kind switch
    {
        GatewayKind.Yarp => "YARP",
        GatewayKind.AzureApiManagement => "Azure API Management",
        _ => "nginx",
    };

    /// <summary>«Proxy røyktest» for a reverse proxy (YARP, nginx); «Gateway røyktest» for an API gateway (API Management).</summary>
    public static string SmokePlanName(GatewayKind kind) => kind == GatewayKind.AzureApiManagement ? "Gateway røyktest" : "Proxy røyktest";

    /// <summary>The seed key of the smoke testplan, per project.</summary>
    public const string SmokePlanSeedKey = "gateway-review-smoke";

    /// <summary>The page title. 2026-12-15 (ui-rules.md rule 5): always the generic «Gateway Review»; the detected gateway (its name and product,
    /// e.g. YARP) is evidence beside the title, never a title word.</summary>
    public static string PageTitle(GatewayDetection? gateway) => "Gateway Review";
}

/// <summary>Which environments are shown and called. Production and an unknown name are never shown or called (the user's standing rule).</summary>
public static class GatewayEnvironments
{
    public static GatewayEnvironmentKind Classify(string? name)
    {
        var n = (name ?? "").Trim().ToLowerInvariant().Replace("_", "-");
        if (n is "" or "default" or "base") return GatewayEnvironmentKind.Default;
        if (n.Contains("prod") || n is "prd" or "live" or "p") return GatewayEnvironmentKind.Production;
        if (n is "local" or "localhost" or "docker" or "local-dev" or "standin" or "stand-in" || n.StartsWith("local")) return GatewayEnvironmentKind.Local;
        if (n is "development" or "dev" or "develop" or "utvikling" || n.StartsWith("dev")) return GatewayEnvironmentKind.Dev;
        if (n is "qa" or "q" || n.StartsWith("qa")) return GatewayEnvironmentKind.QA;
        if (n is "test" or "tt02" or "tt" or "at22" or "at23" or "at24" || n.StartsWith("test") || n.StartsWith("tt0")) return GatewayEnvironmentKind.Test;
        return GatewayEnvironmentKind.Unknown;
    }

    /// <summary>Shown and callable: everything but production and unknown.</summary>
    public static bool Visible(string? name) => Classify(name) is not (GatewayEnvironmentKind.Production or GatewayEnvironmentKind.Unknown);

    /// <summary>Display order: Default, Local, Dev, Test, QA.</summary>
    public static int Order(string? name) => (int)Classify(name);

    /// <summary>The routes' environment that matches a Target Environment's name («QA» → «QA»); null = none matches (the caller picks Default).</summary>
    public static string? Match(IEnumerable<string> routeEnvironments, string? targetName)
    {
        var kind = Classify(targetName);
        if (kind is GatewayEnvironmentKind.Production or GatewayEnvironmentKind.Unknown) return null;
        return routeEnvironments.FirstOrDefault(e => string.Equals(e, targetName, StringComparison.OrdinalIgnoreCase))
            ?? routeEnvironments.FirstOrDefault(e => Classify(e) == kind && kind != GatewayEnvironmentKind.Default);
    }
}

public static class GatewayPaths
{
    /// <summary>The literal part before the first «{»: «/api/person/» of «/api/person/{**rest}»; «/» when the path starts with a parameter.</summary>
    public static string Prefix(string? path)
    {
        var p = string.IsNullOrWhiteSpace(path) ? "/" : path.Trim();
        if (!p.StartsWith('/')) p = "/" + p;
        var brace = p.IndexOf('{');
        return brace < 0 ? p : p[..brace];
    }

    /// <summary>A route that takes every path at the root («{**catch-all}», «/{**rest}», «/{*any}»).</summary>
    public static bool IsCatchAll(string? path)
    {
        var p = (path ?? "").Trim().TrimStart('/');
        return p.StartsWith("{**", StringComparison.Ordinal) || p.StartsWith("{*", StringComparison.Ordinal);
    }

    /// <summary>A path the route matches, for a safe probe: the prefix, with a trailing slash removed unless it is the root.</summary>
    public static string ProbePath(GatewayRoute route)
    {
        var prefix = route.Prefix;
        return prefix.Length > 1 ? prefix.TrimEnd('/') : prefix;
    }

    /// <summary>Whether route <paramref name="a"/> (earlier in order) takes every path <paramref name="b"/> matches: b's prefix starts with a's and a
    /// ends in a catch-all, or they are the same path. Methods and hosts must overlap too.</summary>
    public static bool Shadows(GatewayRoute a, GatewayRoute b)
    {
        if (a.RouteId == b.RouteId) return false;
        if (!Overlap(a.Methods, b.Methods) || !Overlap(a.Hosts, b.Hosts)) return false;
        var pa = (a.Path ?? "/").Trim();
        var pb = (b.Path ?? "/").Trim();
        if (string.Equals(pa.TrimEnd('/'), pb.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return true;
        if (!pa.Contains("{**", StringComparison.Ordinal) && !pa.Contains("{*", StringComparison.Ordinal)) return false;
        return b.Prefix.StartsWith(a.Prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Overlap(IReadOnlyList<string> x, IReadOnlyList<string> y) =>
        x.Count == 0 || y.Count == 0 || x.Intersect(y, StringComparer.OrdinalIgnoreCase).Any();
}

/// <summary>The findings: honest observations, Attention only when clearly worth a look. Ids are stable (rule:environment:route).</summary>
public static class GatewayFindingRules
{
    public const string NoPolicy = "no-policy", HttpDestination = "http-destination", CatchAll = "catch-all", NoTimeout = "no-timeout",
        NoHealthCheck = "no-health-check", CorsAnyWithCredentials = "cors-any-credentials", CorrelationNotForwarded = "correlation-not-forwarded",
        Shadowed = "shadowed";

    public static IReadOnlyList<GatewayFinding> For(IReadOnlyList<GatewayRoute> routes, GatewayCodeFacts code)
    {
        var findings = new List<GatewayFinding>();
        GatewayFinding F(string rule, GatewayFindingSeverity s, GatewayRoute? r, string env, string title, string detail, IEnumerable<GatewayEvidence> ev) =>
            new($"{rule}:{env}:{r?.RouteId ?? "*"}", rule, s, env, r?.RouteId, title, detail, [.. ev]);

        foreach (var envRoutes in routes.GroupBy(r => r.Environment))
        {
            var env = envRoutes.Key;
            var local = GatewayEnvironments.Classify(env) == GatewayEnvironmentKind.Local;
            foreach (var r in envRoutes)
            {
                if (r.AuthorizationPolicy is null && !code.FallbackRequiresSignIn)
                    findings.Add(F(NoPolicy, GatewayFindingSeverity.Attention, r, env, $"{r.RouteId} has no authorization policy",
                        "The route sets no AuthorizationPolicy and is not marked «anonymous», and no fallback policy requires sign-in: anyone may reach the service through the gateway unless the service checks sign-in itself.",
                        r.Evidence.Take(1)));
                else if (r.AuthorizationPolicy is null)
                    findings.Add(F(NoPolicy, GatewayFindingSeverity.Info, r, env, $"{r.RouteId} relies on the fallback policy",
                        "The route sets no AuthorizationPolicy; the gateway's fallback policy requires sign-in, so it is protected — but not by its own policy.", r.Evidence.Take(1)));
                foreach (var d in r.Destinations.Where(d => d.Http && !local && !IsLoopback(d.Host)))
                    findings.Add(F(HttpDestination, GatewayFindingSeverity.Attention, r, env, $"{r.RouteId} sends calls over http",
                        $"Destination {d.Name} is {d.Address}: inside the network the call and its token travel unencrypted. Fine only when the network itself is trusted.", [d.Evidence]));
                if (r.CatchAll)
                    findings.Add(F(CatchAll, r.ExplicitlyAnonymous || r.AuthorizationPolicy is null ? GatewayFindingSeverity.Attention : GatewayFindingSeverity.Info, r, env,
                        $"{r.RouteId} is a catch-all route", $"«{r.Path}» takes every path no other route takes, so an unknown path is forwarded to {r.ClusterId ?? "its cluster"} instead of getting 404 from the gateway.",
                        r.Evidence.Take(1)));
                if (r.Timeout is null && code.DefaultTimeout is null)
                    findings.Add(F(NoTimeout, GatewayFindingSeverity.Info, r, env, $"{r.RouteId} has no timeout",
                        "No route Timeout / TimeoutPolicy and no cluster ActivityTimeout: YARP's default (100 s) applies, so a hanging service holds the caller that long.", r.Evidence.Take(1)));
                if (r.ClusterId is not null && r.Health is not { Active: true } && r.Health is not { Passive: true })
                    findings.Add(F(NoHealthCheck, GatewayFindingSeverity.Info, r, env, $"Cluster {r.ClusterId} has no health check",
                        "Neither active nor passive health checks: the gateway keeps sending calls to a destination that is down.", r.Evidence.Take(1)));
            }

            // Overlap: an earlier route (lower Order, else earlier in the file) that takes every path of a later one.
            var ordered = envRoutes.OrderBy(r => r.Order ?? 0).ToList();
            for (var i = 0; i < ordered.Count; i++)
                for (var j = i + 1; j < ordered.Count; j++)
                    if (GatewayPaths.Shadows(ordered[i], ordered[j]) && !ordered[j].CatchAll)
                        findings.Add(F(Shadowed, GatewayFindingSeverity.Attention, ordered[j], env, $"{ordered[j].RouteId} overlaps {ordered[i].RouteId}",
                            $"«{ordered[i].Path}» (order {ordered[i].Order ?? 0}) matches every call «{ordered[j].Path}» matches; YARP picks the most specific path, then the lowest Order — check that the intended route answers.",
                            [.. ordered[i].Evidence.Take(1), .. ordered[j].Evidence.Take(1)]));
        }

        foreach (var cors in code.CorsPolicies.Where(c => c.AnyOrigin && c.AllowCredentials))
            findings.Add(new($"{CorsAnyWithCredentials}:*:{cors.Name}", CorsAnyWithCredentials, GatewayFindingSeverity.Attention, "", null, $"CORS policy {cors.Name} allows any origin with credentials",
                "Any web site may call the gateway with the user's cookies or sign-in. Browsers refuse «*» with credentials, so it is either broken or reflects every origin — both worth a look.", [cors.Evidence]));

        if (code.CorrelationHeader is { } header && !code.CorrelationForwarded && !routes.Any(r => r.Transforms.Any(t => t.Kind == GatewayTransformKind.Correlation)))
            findings.Add(new($"{CorrelationNotForwarded}:*:*", CorrelationNotForwarded, GatewayFindingSeverity.Attention, "", null, $"{header} is not forwarded",
                $"The gateway reads {header}, but no transform or middleware sends it on to the services: a call cannot be followed from the gateway into a service's logs.",
                [.. code.Evidence.Where(e => e.Fact.Contains(header, StringComparison.OrdinalIgnoreCase)).Take(1)]));
        else if (code.CorrelationHeader is null && !routes.Any(r => r.Transforms.Any(t => t.Kind == GatewayTransformKind.Correlation)) && routes.Count > 0)
            findings.Add(new($"{CorrelationNotForwarded}:*:*", CorrelationNotForwarded, GatewayFindingSeverity.Info, "", null, "No correlation id found",
                "Neither the routes nor the code name a correlation or trace id header. W3C traceparent may still be forwarded by default (YARP passes request headers on).", []));
        return findings;
    }

    private static bool IsLoopback(string? host) => host is "localhost" or "127.0.0.1" or "::1" or "[::1]" || (host?.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ?? false)
        || (host?.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase) ?? false);
}

/// <summary>Changes since the previous import: routes added or removed, a changed policy (looser = attention), a changed destination or path.</summary>
public static class GatewayChanges
{
    public static IReadOnlyList<GatewayChange> Compare(IReadOnlyList<GatewayRoute> previous, IReadOnlyList<GatewayRoute> current)
    {
        var changes = new List<GatewayChange>();
        var before = previous.ToDictionary(Key, StringComparer.OrdinalIgnoreCase);
        var after = current.ToDictionary(Key, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, r) in after)
        {
            if (!before.TryGetValue(key, out var old))
            {
                var open = r.AuthorizationPolicy is null || r.ExplicitlyAnonymous;
                changes.Add(new(GatewayChangeKind.Added, r.Environment, r.RouteId, null, r.Path, open,
                    $"Route {r.RouteId} added ({r.Path}){(open ? $" — {PolicyText(r.AuthorizationPolicy)}" : "")}"));
                continue;
            }
            if (!string.Equals(old.AuthorizationPolicy, r.AuthorizationPolicy, StringComparison.OrdinalIgnoreCase))
            {
                var looser = Strength(r.AuthorizationPolicy) < Strength(old.AuthorizationPolicy);
                changes.Add(new(GatewayChangeKind.PolicyChanged, r.Environment, r.RouteId, PolicyText(old.AuthorizationPolicy), PolicyText(r.AuthorizationPolicy), looser,
                    $"{r.RouteId}: policy {PolicyText(old.AuthorizationPolicy)} changed to {PolicyText(r.AuthorizationPolicy)}{(looser ? " (looser)" : "")}"));
            }
            var d0 = string.Join(", ", old.Destinations.Select(d => d.Address).Order(StringComparer.OrdinalIgnoreCase));
            var d1 = string.Join(", ", r.Destinations.Select(d => d.Address).Order(StringComparer.OrdinalIgnoreCase));
            if (!string.Equals(d0, d1, StringComparison.OrdinalIgnoreCase))
                changes.Add(new(GatewayChangeKind.DestinationChanged, r.Environment, r.RouteId, d0, d1, false, $"{r.RouteId}: destination {Or(d0)} changed to {Or(d1)}"));
            if (!string.Equals(old.Path, r.Path, StringComparison.OrdinalIgnoreCase))
                changes.Add(new(GatewayChangeKind.PathChanged, r.Environment, r.RouteId, old.Path, r.Path, false, $"{r.RouteId}: path {old.Path} changed to {r.Path}"));
        }
        foreach (var (key, old) in before)
            if (!after.ContainsKey(key))
                changes.Add(new(GatewayChangeKind.Removed, old.Environment, old.RouteId, old.Path, null, false, $"Route {old.RouteId} removed ({old.Path})"));
        return [.. changes.OrderByDescending(c => c.Attention).ThenBy(c => GatewayEnvironments.Order(c.Environment)).ThenBy(c => c.RouteId, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>How strict a policy is: anonymous 0, none 1 (the fallback decides), default 2, a named policy 3.</summary>
    public static int Strength(string? policy) => policy switch
    {
        null => 1,
        { } p when p.Equals("anonymous", StringComparison.OrdinalIgnoreCase) => 0,
        { } p when p.Equals("default", StringComparison.OrdinalIgnoreCase) => 2,
        _ => 3,
    };

    public static string PolicyText(string? policy) => policy ?? "none";
    private static string Or(string s) => s.Length == 0 ? "none" : s;
    private static string Key(GatewayRoute r) => $"{r.Environment}|{r.RouteId}";
}

/// <summary>The live checks of one environment's routes: what each sends and expects. Only GET (and OPTIONS for CORS); never a change.</summary>
public static class GatewayCheckPlanner
{
    public const string UnknownPathProbe = "/birknext-gateway-review-unknown-path";

    /// <param name="local">The Target Environment is local (a stand-in): the robustness check runs only there, never against QA.</param>
    /// <param name="signInAvailable">Some sign-in is set up (the tester's or an API credential); without it the signed-in checks are not generated.</param>
    public static IReadOnlyList<GatewayCheck> For(IReadOnlyList<GatewayRoute> routes, GatewayCodeFacts code, bool local, bool signInAvailable = true)
    {
        var checks = new List<GatewayCheck>();
        foreach (var r in routes.OrderBy(r => r.Order ?? 0).ThenBy(r => r.RouteId, StringComparer.OrdinalIgnoreCase))
        {
            if (!SafeRoute(r)) continue;
            var path = GatewayPaths.ProbePath(r);
            checks.Add(new($"{r.RouteId}:anonymous", GatewayCheckKind.Anonymous, r.RouteId, "GET", path, "none",
                r.ExplicitlyAnonymous ? "2xx or 3xx (the route is anonymous on purpose)" : "401 or 403 (sign-in required)", r.ApiArea));
            if (r.ExplicitlyAnonymous) { checks.Add(Latency(r, path, "none")); if (local) checks.Add(Robust(r, path, "none")); continue; }
            if (!signInAvailable) continue;
            checks.Add(new($"{r.RouteId}:signed-in", GatewayCheckKind.SignedIn, r.RouteId, "GET", path, "area", "Reaches the service: not 401, 404, 502, 503 or 504 from the gateway", r.ApiArea));
            // Access control: an area that only answers an application with an app role must refuse the tester's own sign-in (403).
            if (r.AreaRole is { Length: > 0 } && string.Equals(r.AreaSignIn, "ClientCredentials", StringComparison.OrdinalIgnoreCase))
                checks.Add(new($"{r.RouteId}:access-control", GatewayCheckKind.AccessControl, r.RouteId, "GET", path, "own", $"403 (your own sign-in lacks the app role {r.AreaRole})", r.ApiArea));
            if (code.CorrelationHeader is { } header || r.Transforms.Any(t => t.Kind == GatewayTransformKind.Correlation))
                checks.Add(new($"{r.RouteId}:correlation", GatewayCheckKind.Correlation, r.RouteId, "GET", path, "area",
                    code.CorrelationReplacesCaller ? $"{CorrelationHeaderOf(r, code)} is returned (the gateway's own id)" : $"{CorrelationHeaderOf(r, code)} is returned with the value sent", r.ApiArea));
            checks.Add(Latency(r, path, "area"));
            if (local) checks.Add(Robust(r, path, "area"));
        }
        if (routes.Count > 0)
        {
            var catchAll = routes.Any(r => r.CatchAll);
            checks.Add(new("gateway:unknown-path", GatewayCheckKind.UnknownPath, null, "GET", UnknownPathProbe, "none",
                catchAll ? "Answered by the catch-all route (not 5xx)" : "404 from the gateway (not forwarded)"));
        }
        if (code.SecurityHeaders.Count > 0 && routes.FirstOrDefault(r => SafeRoute(r)) is { } first)
            checks.Add(new("gateway:security-headers", GatewayCheckKind.SecurityHeaders, first.RouteId, "GET", GatewayPaths.ProbePath(first), first.ExplicitlyAnonymous || !signInAvailable ? "none" : "area",
                $"Headers present: {string.Join(", ", code.SecurityHeaders)}", first.ApiArea));
        return checks;
    }

    /// <summary>A route the checks may call: it allows GET (no methods = all), and is not a host-only route we cannot reach.</summary>
    public static bool SafeRoute(GatewayRoute r) => r.Methods.Count == 0 || r.Methods.Any(m => m.Equals("GET", StringComparison.OrdinalIgnoreCase) || m.Equals("HEAD", StringComparison.OrdinalIgnoreCase));

    public static string CorrelationHeaderOf(GatewayRoute r, GatewayCodeFacts code) =>
        code.CorrelationHeader ?? r.Transforms.Where(t => t.Kind == GatewayTransformKind.Correlation).Select(t => HeaderName(t.Text)).FirstOrDefault(h => h is not null) ?? "X-Correlation-ID";

    private static string? HeaderName(string text)
    {
        foreach (var part in text.Split([' ', '=', ':', ',', '«', '»', '"'], StringSplitOptions.RemoveEmptyEntries))
            if (part.Contains("correlation", StringComparison.OrdinalIgnoreCase) || part.Contains("request-id", StringComparison.OrdinalIgnoreCase) || part.Equals("traceparent", StringComparison.OrdinalIgnoreCase))
                return part;
        return null;
    }

    private static GatewayCheck Latency(GatewayRoute r, string path, string signIn) =>
        new($"{r.RouteId}:latency", GatewayCheckKind.Latency, r.RouteId, "GET", path, signIn, "p95 under the threshold you set", r.ApiArea);

    private static GatewayCheck Robust(GatewayRoute r, string path, string signIn) =>
        new($"{r.RouteId}:robustness", GatewayCheckKind.Robustness, r.RouteId, "GET", path, signIn, "When the service is down: 502, 503 or 504, fast (no hang)", r.ApiArea);

    /// <summary>Only these methods are ever sent by Gateway Review.</summary>
    public static bool SafeMethod(string method) => method.ToUpperInvariant() is "GET" or "HEAD" or "OPTIONS";
}

/// <summary>The expected-status rules: what an answer means for each check.</summary>
public static class GatewayExpectations
{
    /// <summary>A hang: no answer within this many ms counts as a hang for the robustness check.</summary>
    public const int HangMs = 10_000;

    public static (GatewayCheckOutcome Outcome, string Summary) Judge(GatewayCheckKind kind, bool anonymousRoute, int? status, double ms, string? error = null, bool catchAll = false)
    {
        if (status is null)
            return kind == GatewayCheckKind.Robustness
                ? (GatewayCheckOutcome.Failed, $"No answer after {ObservedLatencyText(ms)}: the gateway hung instead of answering 502/503/504{(error is { Length: > 0 } ? $" ({error})" : "")}.")
                : (GatewayCheckOutcome.Failed, $"No answer: {error ?? "the call failed"}.");
        var s = status.Value;
        return kind switch
        {
            GatewayCheckKind.Anonymous when anonymousRoute => s is >= 200 and < 400 ? (GatewayCheckOutcome.Passed, $"{s}: the anonymous route answers without sign-in.")
                : s is 401 or 403 ? (GatewayCheckOutcome.Failed, $"{s}: the route is marked anonymous, but the gateway asks for sign-in.")
                : (GatewayCheckOutcome.Warning, $"{s}: the anonymous route did not answer 2xx/3xx."),
            GatewayCheckKind.Anonymous => s is 401 or 403 ? (GatewayCheckOutcome.Passed, $"{s}: a call without sign-in is refused.")
                : s is >= 200 and < 400 ? (GatewayCheckOutcome.Failed, $"{s}: a call without sign-in got through.")
                : s is 404 ? (GatewayCheckOutcome.Warning, "404: not refused for missing sign-in, but nothing was found either — the route may not match this path.")
                : (GatewayCheckOutcome.Warning, $"{s}: neither refused (401/403) nor answered."),
            GatewayCheckKind.SignedIn => s switch
            {
                401 => (GatewayCheckOutcome.Failed, "401: the sign-in was refused."),
                403 => (GatewayCheckOutcome.Warning, "403: signed in, but refused — the sign-in may lack a role for this area."),
                404 => (GatewayCheckOutcome.Warning, "404: either no route matched or the service has nothing at this path. Give the testplan case a real path to tell them apart."),
                502 or 503 or 504 => (GatewayCheckOutcome.Failed, $"{s}: the gateway could not reach the service."),
                >= 500 => (GatewayCheckOutcome.Warning, $"{s}: the call reached the service, which failed."),
                _ => (GatewayCheckOutcome.Passed, $"{s}: the call reached the service."),
            },
            GatewayCheckKind.AccessControl => s is 403 ? (GatewayCheckOutcome.Passed, "403: your own sign-in is refused, as the app role requires.")
                : s is 401 ? (GatewayCheckOutcome.Warning, "401: refused before the role was checked (your sign-in was not accepted).")
                : s is >= 200 and < 300 ? (GatewayCheckOutcome.Failed, $"{s}: your own sign-in got through although the area needs an app role.")
                : (GatewayCheckOutcome.Warning, $"{s}: not the 403 the app role should give."),
            GatewayCheckKind.UnknownPath when catchAll => s is >= 500 ? (GatewayCheckOutcome.Warning, $"{s}: the catch-all route failed on an unknown path.")
                : (GatewayCheckOutcome.Passed, $"{s}: the catch-all route answered."),
            GatewayCheckKind.UnknownPath => s is 404 ? (GatewayCheckOutcome.Passed, "404: an unknown path is not forwarded.")
                : s is 401 or 403 ? (GatewayCheckOutcome.Passed, $"{s}: an unknown path is refused before anything is forwarded.")
                : (GatewayCheckOutcome.Failed, $"{s}: an unknown path got an answer other than 404 — it may be forwarded."),
            GatewayCheckKind.Robustness => s is 502 or 503 or 504
                ? ms <= HangMs ? (GatewayCheckOutcome.Passed, $"{s} in {ObservedLatencyText(ms)}: the gateway answers fast when the service is down.")
                    : (GatewayCheckOutcome.Warning, $"{s}, but only after {ObservedLatencyText(ms)}: slow for a service that is down.")
                : (GatewayCheckOutcome.NotRun, $"{s}: the service answered, so robustness was not exercised (it needs a service that is down)."),
            _ => (GatewayCheckOutcome.NotRun, $"{s}."),
        };
    }

    /// <summary>Correlation: the header must come back with the value sent.</summary>
    /// <param name="replacesCaller">The source says the gateway replaces the caller's id with its own (anti-spoofing): any id back is a pass.</param>
    public static (GatewayCheckOutcome Outcome, string Summary) Correlation(string header, string sent, string? returned, bool forwardedOnly, bool replacesCaller = false)
    {
        if (string.Equals(returned, sent, StringComparison.Ordinal))
            return replacesCaller ? (GatewayCheckOutcome.Warning, $"{header} came back with the caller's value ({sent}), although the source says the gateway replaces it with its own id.")
                : (GatewayCheckOutcome.Passed, $"{header} came back with the value sent ({sent}).");
        if (returned is { Length: > 0 })
            return replacesCaller ? (GatewayCheckOutcome.Passed, $"{header} came back as the gateway's own id ({returned}); the caller's value is replaced on purpose.")
                : (GatewayCheckOutcome.Warning, $"{header} came back with another value ({returned}): the gateway made a new id instead of keeping the caller's.");
        return forwardedOnly
            ? (GatewayCheckOutcome.Warning, $"{header} is forwarded to the service by the source but not returned: look for {sent} in the service's logs to confirm.")
            : (GatewayCheckOutcome.Failed, $"{header} was not returned.");
    }

    /// <summary>Security headers: each configured header must be on the answer.</summary>
    public static (GatewayCheckOutcome Outcome, string Summary) SecurityHeaders(IReadOnlyList<string> expected, IReadOnlyDictionary<string, string> headers)
    {
        var missing = expected.Where(h => !headers.Keys.Any(k => k.Equals(h, StringComparison.OrdinalIgnoreCase))).ToList();
        return missing.Count == 0 ? (GatewayCheckOutcome.Passed, $"All {expected.Count} configured headers are present.")
            : (GatewayCheckOutcome.Failed, $"Missing: {string.Join(", ", missing)}.");
    }

    /// <summary>Latency: p50 / p95 of the calls; Passed / Failed only against a threshold the tester set (no invented default).</summary>
    public static (GatewayCheckOutcome Outcome, string Summary, double? P50, double? P95) Latency(IEnumerable<double> durations, int? p95ThresholdMs)
    {
        var stats = BirkNext.LocalHttpsProxy.ObservedLatency.Of(durations);
        if (stats is not { } s) return (GatewayCheckOutcome.NotRun, "No call answered: nothing to measure.", null, null);
        var text = BirkNext.LocalHttpsProxy.ObservedLatency.Text(s.P50, s.P95, s.Count);
        if (p95ThresholdMs is not { } limit) return (GatewayCheckOutcome.NotRun, $"{text}. No threshold set: set a p95 threshold to judge it.", s.P50, s.P95);
        return s.P95 <= limit ? (GatewayCheckOutcome.Passed, $"{text} — within {limit} ms.", s.P50, s.P95)
            : (GatewayCheckOutcome.Failed, $"{text} — over {limit} ms.", s.P50, s.P95);
    }

    private static string ObservedLatencyText(double ms) => BirkNext.LocalHttpsProxy.ObservedLatency.Ms(ms);
}

/// <summary>«Frontend uses only the Gateway»: from the hosts the frontend called in the latest capture.</summary>
public static class GatewayFrontendHosts
{
    /// <param name="calls">The captured request URLs.</param>
    /// <param name="gatewayHost">The gateway's host in this environment (the Target Environment's API host).</param>
    /// <param name="frontendHost">The page's own host (static files).</param>
    /// <param name="backendHosts">The cluster destinations' hosts: a call straight to one of them bypasses the gateway.</param>
    public static GatewayFrontendReport Analyze(IEnumerable<string>? calls, string? gatewayHost, string? frontendHost, IEnumerable<string?> backendHosts, DateTimeOffset? capturedAt)
    {
        var urls = (calls ?? []).Select(u => Uri.TryCreate(u, UriKind.Absolute, out var x) ? x : null).OfType<Uri>().ToList();
        if (urls.Count == 0)
            return new(GatewayFrontendVerdict.NotChecked, "Not checked: run Frontend Quality Review first, so the frontend's calls are captured.", [], capturedAt);
        if (string.IsNullOrWhiteSpace(gatewayHost))
            return new(GatewayFrontendVerdict.NotChecked, "Not checked: the gateway's host in this environment is not known.", [], capturedAt);
        var backends = backendHosts.OfType<string>().Where(h => h.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hosts = urls.GroupBy(u => u.Host, StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var api = g.Count(IsApiCall);
            var role = g.Key.Equals(gatewayHost, StringComparison.OrdinalIgnoreCase) ? GatewayHostRole.Gateway
                : backends.Contains(g.Key) ? GatewayHostRole.Backend
                : frontendHost is { Length: > 0 } && g.Key.Equals(frontendHost, StringComparison.OrdinalIgnoreCase) ? GatewayHostRole.Frontend
                : api > 0 && SameSite(g.Key, gatewayHost) ? GatewayHostRole.Backend
                : GatewayHostRole.ThirdParty;
            return new GatewayFrontendHost(g.Key, role, g.Count(), api, g.First().GetLeftPart(UriPartial.Path));
        }).OrderBy(h => h.Role).ThenByDescending(h => h.Calls).ToList();
        var direct = hosts.Where(h => h.Role == GatewayHostRole.Backend).ToList();
        // The frontend's own host may serve /api through the gateway when they share a host; an API call to the frontend host that is not the
        // gateway is a direct call too.
        var frontendApi = hosts.Where(h => h.Role == GatewayHostRole.Frontend && h.ApiCalls > 0 && !string.Equals(h.Host, gatewayHost, StringComparison.OrdinalIgnoreCase)).ToList();
        if (direct.Count > 0)
            return new(GatewayFrontendVerdict.Attention, $"The frontend calls {string.Join(", ", direct.Select(d => d.Host))} directly, past the gateway.", hosts, capturedAt);
        if (frontendApi.Count > 0)
            return new(GatewayFrontendVerdict.Attention, $"API calls go to {string.Join(", ", frontendApi.Select(d => d.Host))}, not the gateway host {gatewayHost}.", hosts, capturedAt);
        var viaGateway = hosts.Where(h => h.Role == GatewayHostRole.Gateway).Sum(h => h.ApiCalls);
        return viaGateway == 0
            ? new(GatewayFrontendVerdict.NotChecked, $"The capture has no API call to the gateway host {gatewayHost}: capture a page that loads data.", hosts, capturedAt)
            : new(GatewayFrontendVerdict.Passed, $"All {viaGateway} API calls go through the gateway ({gatewayHost}).", hosts, capturedAt);
    }

    public static bool IsApiCall(Uri u) =>
        u.AbsolutePath.Contains("/api/", StringComparison.OrdinalIgnoreCase) || u.AbsolutePath.EndsWith("/api", StringComparison.OrdinalIgnoreCase)
        || u.AbsolutePath.Contains("graphql", StringComparison.OrdinalIgnoreCase);

    /// <summary>Two hosts of the same site (the last two labels match): an API host beside the gateway is the project's own backend, not a third party.</summary>
    private static bool SameSite(string a, string b)
    {
        static string Site(string h) { var p = h.Split('.'); return p.Length >= 2 ? $"{p[^2]}.{p[^1]}" : h; }
        return !string.Equals(a, b, StringComparison.OrdinalIgnoreCase) && string.Equals(Site(a), Site(b), StringComparison.OrdinalIgnoreCase) && !IsIp(a);
    }

    private static bool IsIp(string h) => System.Net.IPAddress.TryParse(h, out _);
}

/// <summary>
/// The smoke testplan's cases and how a check run answers them. A case names its checks in «Sjekk i Gateway Review» (tech.gateway-review-checks):
/// «anonymous; unknown-path» … Passed when every named check that ran passed; Failed when one failed; otherwise not recorded.
/// </summary>
public static class GatewayCaseChecks
{
    public const string Key = "gateway-review-checks";
    public const string By = "Gateway Review";
    /// <summary>Evidence marker of a run: one result per case and run.</summary>
    public const string RunMarker = "gateway-review-run:";

    public sealed record CheckName(GatewayCheckKind Kind, string Id, string Label, IReadOnlyList<string> Aliases);

    public static readonly IReadOnlyList<CheckName> Known =
    [
        new(GatewayCheckKind.Anonymous, "anonymous", "Sign-in required (anonymous refused)", ["anonym", "anonymous refused", "innlogging kreves", "sign-in required"]),
        new(GatewayCheckKind.AccessControl, "access-control", "Access control (role without access refused)", ["tilgangskontroll", "access control", "rolle"]),
        new(GatewayCheckKind.SignedIn, "routing", "Routing (each area reaches its service)", ["signed-in", "ruting", "routing"]),
        new(GatewayCheckKind.UnknownPath, "unknown-path", "Unknown path gives 404", ["ukjent sti", "unknown path", "404"]),
        new(GatewayCheckKind.Latency, "latency", "Latency p95 under threshold", ["ytelse", "performance", "p95", "latency"]),
        new(GatewayCheckKind.Robustness, "robustness", "Robustness (service down gives 502/503/504 fast)", ["robusthet", "robustness"]),
        new(GatewayCheckKind.Correlation, "correlation", "Correlation id returned / forwarded", ["korrelasjon", "correlation", "sporbarhet", "traceability"]),
        new(GatewayCheckKind.SecurityHeaders, "security-headers", "Security headers present", ["sikkerhetshoder", "security headers"]),
    ];

    public static IReadOnlyList<CheckName> Parse(string? value) =>
        [.. (value ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => Known.FirstOrDefault(k => k.Id.Equals(p, StringComparison.OrdinalIgnoreCase) || k.Label.Equals(p, StringComparison.OrdinalIgnoreCase)
                || k.Aliases.Contains(p, StringComparer.OrdinalIgnoreCase)))
            .OfType<CheckName>().Distinct()];

    public static IReadOnlyList<CheckName> ChecksOf(TestCaseEdits edits) => Parse(TechnicalCaseTemplates.Value(edits, Key));

    public static bool IsGatewayChecked(TestCaseEdits edits) => ChecksOf(edits).Count > 0;

    /// <summary>A case's verdict from one run: Passed when every named check that ran passed (and at least one ran); Failed when one failed;
    /// PartlyChecked when some named checks did not run or only warned; NotChecked when none ran.</summary>
    public static ReviewCaseVerdict Judge(IReadOnlyList<CheckName> names, GatewayCheckRun run)
    {
        var lines = new List<ReviewCaseLine>();
        var kinds = names.Select(n => n.Kind).ToHashSet();
        var results = run.Results.Where(r => kinds.Contains(r.Check.Kind)).ToList();
        foreach (var r in results)
            lines.Add(new(r.Check.RouteId ?? "gateway", Label(r.Check.Kind), r.Outcome.ToString(), r.Summary));
        var ran = results.Where(r => r.Outcome != GatewayCheckOutcome.NotRun).ToList();
        var missing = names.Where(n => !ran.Any(r => r.Check.Kind == n.Kind)).Select(n => n.Label).ToList();
        if (ran.Count == 0)
            return new(ReviewCaseVerdictKind.NotChecked, $"Ikke sjekket i {run.EnvironmentName}: {string.Join(", ", names.Select(n => n.Label))} ble ikke kjørt.", lines);
        var failed = ran.Where(r => r.Outcome == GatewayCheckOutcome.Failed).ToList();
        if (failed.Count > 0)
            return new(ReviewCaseVerdictKind.Failed, $"Feilet i {run.EnvironmentName}: {failed.Count} av {ran.Count} sjekker feilet ({string.Join("; ", failed.Take(3).Select(f => $"{f.Check.RouteId ?? "gateway"}: {f.Summary}"))}).", lines);
        var warned = ran.Count(r => r.Outcome == GatewayCheckOutcome.Warning);
        if (warned > 0 || missing.Count > 0)
            return new(ReviewCaseVerdictKind.PartlyChecked, $"Delvis sjekket i {run.EnvironmentName}: {warned} advarsler{(missing.Count > 0 ? $"; ikke kjørt: {string.Join(", ", missing)}" : "")}.", lines);
        return new(ReviewCaseVerdictKind.Passed, $"Bestått i {run.EnvironmentName}: alle {ran.Count} sjekker holdt.", lines);
    }

    public static string Label(GatewayCheckKind kind) => Known.First(k => k.Kind == kind).Label;
}

/// <summary>The story closure hook: does a story touch the gateway (its paths or packages), and what should be run.</summary>
public static class GatewayStoryImpact
{
    /// <param name="changedPaths">Source paths the story changes (repository-relative).</param>
    /// <param name="changedPackages">Packages or projects the story changes («M2LB.Common»).</param>
    public static GatewayStoryImpactResult For(GatewayContractFacts? facts, IEnumerable<string>? changedPaths, IEnumerable<string>? changedPackages)
    {
        if (facts is null) return new(false, [], null);
        var reasons = new List<string>();
        foreach (var p in changedPaths ?? [])
        {
            var path = p.Replace('\\', '/').TrimStart('/');
            if (facts.Paths.FirstOrDefault(g => path.StartsWith(g.Replace('\\', '/').TrimStart('/').TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)
                    || path.Equals(g.Replace('\\', '/').TrimStart('/'), StringComparison.OrdinalIgnoreCase)) is { } hit)
                reasons.Add($"changes {path} in {facts.GatewayName} ({hit})");
        }
        foreach (var pkg in changedPackages ?? [])
            if (facts.Packages.Contains(pkg, StringComparer.OrdinalIgnoreCase))
                reasons.Add($"changes {pkg}, which {facts.GatewayName} uses");
        if (reasons.Count == 0) return new(false, [], null);
        var latest = facts.LatestCheck is { } l ? $" Latest check: {l.Verdict} in {l.Environment} ({l.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC)." : " No check has run yet.";
        return new(true, reasons.Distinct().ToList(), $"Run {facts.SmokePlanName} in QA (Gateway Review › Checks) before closing the story.{latest}");
    }
}

/// <summary>
/// Whether a check run may start (fail closed): a Target Environment must be chosen, its type must be Local, Development, Test or QA (production,
/// RC, custom and unknown are refused), neither its name nor the gateway host may look like production, and the address must be HTTPS — plain
/// HTTP only to a loopback stand-in of a Local environment. The page disables Run with the same reason; the server refuses regardless.
/// </summary>
public static class GatewayRunSafety
{
    public const string NoEnvironment = "No Target Environment is selected. Choose one in the header (never production).";

    public static string? Refusal(string? environmentId, string? environmentName, string? environmentType, string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(environmentId)) return NoEnvironment;
        var kind = GatewayEnvironments.Classify(environmentType);
        if (kind is GatewayEnvironmentKind.Production) return "Production is never called by Gateway Review. Choose a test environment.";
        if (kind is GatewayEnvironmentKind.Unknown or GatewayEnvironmentKind.Default)
            return $"The environment type «{environmentType}» is not a known test environment, so it counts as production and is not called. Use Local, Development, Test or QA.";
        if (GatewayEnvironments.Classify(environmentName) == GatewayEnvironmentKind.Production || LooksLikeProduction(environmentName))
            return $"«{environmentName}» looks like production, so it is never called.";
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return "The Target Environment has no gateway address (REST base URL or target URL).";
        if (LooksLikeProduction(uri.Host)) return $"The gateway host {uri.Host} looks like production, so it is never called.";
        if (uri.Scheme == "http" && !(uri.IsLoopback && kind == GatewayEnvironmentKind.Local))
            return "The gateway address is plain HTTP: checks are sent over HTTPS only (HTTP only to a local stand-in of a Local environment).";
        return null;
    }

    /// <summary>A name or host with a «prod» / «prd» / «production» / «live» part.</summary>
    public static bool LooksLikeProduction(string? value) =>
        (value ?? "").ToLowerInvariant().Split(['-', '.', '_', '/', ':', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Any(p => p is "prd" or "live" or "production" || p.StartsWith("prod", StringComparison.Ordinal));
}

/// <summary>The smoke testplan Gateway Review seeds for a project with a reviewed gateway: «Proxy røyktest» (reverse proxy) or «Gateway røyktest»
/// (API gateway). Norwegian (Manual / Technical Testing language). Each case names its checks in «Sjekk i Gateway Review».</summary>
public static class GatewaySmokePlan
{
    public sealed record Case(string Id, string Title, string Priority, string Area, string Checks, TestExecutionMethod Execution, string Purpose, string Step, string Expected);

    public static IReadOnlyList<Case> Cases(string gateway) =>
    [
        new("GW-01", "Innlogging kreves: kall uten pålogging avvises", "Kritisk", "Autentisering", "anonymous", TestExecutionMethod.Automated,
            $"Hver rute i {gateway} som ikke er åpen med vilje, skal avvise et kall uten pålogging.",
            "Gateway Review › Checks: kjør sjekkene mot QA. Se «Sign-in required (anonymous refused)» for hver rute.",
            "Alle ruter uten «anonymous» svarer 401 eller 403 uten pålogging; åpne ruter svarer 2xx/3xx."),
        new("GW-02", "Tilgangskontroll: en rolle uten tilgang avvises", "Kritisk", "Tilgangskontroll", "access-control", TestExecutionMethod.Automated,
            "API-områder som krever en app-rolle, skal avvise en pålogging uten den rollen.",
            "Gateway Review › Checks: se «Access control» for API-områdene med app-rolle (din egen pålogging har ikke rollen).",
            "Kallet med din egen pålogging får 403 der området krever en app-rolle."),
        new("GW-03", "Ruting: hvert API-område når tjenesten sin", "Kritisk", "Ruting", "routing", TestExecutionMethod.Automated,
            $"Hver rute i {gateway} skal sende et pålogget kall videre til riktig tjeneste.",
            "Gateway Review › Checks: se «Routing» for hver rute (et trygt GET-kall med påloggingen for området).",
            "Ingen rute svarer 401, 404, 502, 503 eller 504 fra gatewayen."),
        new("GW-04", "Ukjent sti gir 404 og sendes ikke videre", "Kritisk", "Ruting", "unknown-path", TestExecutionMethod.Automated,
            "En sti ingen rute kjenner, skal stoppes i gatewayen.",
            "Gateway Review › Checks: se «Unknown path gives 404».",
            "Gatewayen svarer 404 (eller 401/403) på en ukjent sti."),
        new("GW-05", "Ytelse: p95 per rute er under terskelen", "Høy", "Ytelse", "latency", TestExecutionMethod.Automated,
            "Gatewayen skal ikke gjøre kallene merkbart tregere.",
            "Gateway Review › Checks: sett p95-terskelen (ms) som teamet har avtalt, og kjør sjekkene. BirkNext foreslår ingen terskel.",
            "p95 for hver rute er under terskelen testeren satte."),
        new("GW-06", "Robusthet: en tjeneste som er nede gir 502/503/504 raskt", "Høy", "Robusthet", "robustness", TestExecutionMethod.Manual,
            "Når en tjeneste bak gatewayen er nede, skal gatewayen svare raskt med en feil i stedet for å henge. Kjøres automatisk bare mot en lokal stand-in; i QA er dette et manuelt tilfelle avtalt med teamet (QA skal aldri brytes).",
            "Avtal med teamet et tidspunkt der én tjeneste i QA er stoppet (eller bruk en lokal stand-in), og kall en rute til den tjenesten.",
            "Gatewayen svarer 502, 503 eller 504 innen få sekunder; den henger ikke."),
        new("GW-07", "Logging og sporbarhet: korrelasjons-ID følger kallet", "Høy", "Logging og sporbarhet", "correlation", TestExecutionMethod.Automated,
            "Et kall skal kunne følges fra gatewayen inn i tjenestens logger.",
            "Gateway Review › Checks: se «Correlation id returned / forwarded». Slå opp ID-en i loggene til tjenesten.",
            "Korrelasjons-ID-en kommer tilbake i svaret og finnes i tjenestens logg."),
        new("GW-08", "Sikkerhetshoder er satt der kilden setter dem", "Høy", "Autentisering", "security-headers", TestExecutionMethod.Automated,
            "Svarhodene som koden til gatewayen setter, skal finnes i svaret.",
            "Gateway Review › Checks: se «Security headers present».",
            "Alle sikkerhetshodene kilden konfigurerer, finnes i svaret."),
    ];
}
