using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BirkNext.InfrastructureReview;

namespace BirkNext.SourceDomains;

// 2026-12-15 (user approved, from the SCIM adapter findings): G-WAF «Public route without its own firewall policy» (severity High). ONE shared
// analyser, used by Gateway Review and Infrastructure Review alike (never written twice). It reads the firewall facts Source Analysis keeps on the
// Infrastructure evidence (InfrastructureEvidence.Firewall) and flags an internet-facing route (a gateway path rule, a Front Door route, or an app
// with external ingress behind a gateway) where
//   (a) no WAF policy is associated with the path or its listener,
//   (b) its own WAF policy is removed (Terraform removed {} with destroy), or
//   (c) it relies on a WAF exception or exclusion for its path.
// Production is removed first (InfrastructureProduction.Hide); only QA/test/dev environments are named. A route whose gateway is not in the
// imported source, missing firewall facts or no infrastructure at all is a Limit, never a pass. Pure: no I/O.

/// <summary>Which of the three cases a G-WAF finding is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PublicRouteFirewallCase { NoPolicy, PolicyRemoved, ReliesOnException }

/// <summary>One fact behind a finding: what it is and where it is declared.</summary>
public sealed record PublicRouteFirewallEvidence(string Text, string File, int Line);

/// <summary>One G-WAF finding: the public route, the case, the policy (or its removal) and the evidence. Always severity High.</summary>
public sealed record PublicRouteFirewallFinding(string Id, string Route, string RouteKind, IReadOnlyList<string> Paths, PublicRouteFirewallCase Case,
    string? Policy, IReadOnlyList<PublicRouteFirewallEvidence> Evidence, IReadOnlyList<string> Environments)
{
    [JsonIgnore] public string Title => PublicRouteFirewall.Title;
    /// <summary>The route as a tester reads it: its path when known, else its name.</summary>
    [JsonIgnore] public string Subject => Paths.Count > 0 ? string.Join(", ", Paths) : Route;
    [JsonIgnore] public string Reason => Case switch
    {
        PublicRouteFirewallCase.PolicyRemoved => "Its own firewall policy is removed.",
        PublicRouteFirewallCase.ReliesOnException => "It relies on a firewall exception for its path.",
        _ => "No firewall policy is associated with it.",
    };
}

/// <summary>The states of the check.</summary>
public static class PublicRouteFirewallStates
{
    /// <summary>Every public route's firewall association could be read.</summary>
    public const string Checked = "Checked";
    /// <summary>Some or all could not be read (no infrastructure, facts not read, gateway not in the source): a limit, never a pass.</summary>
    public const string Limit = "Limit";
    /// <summary>The source declares no internet-facing route.</summary>
    public const string NothingPublic = "NothingPublic";
}

/// <summary>The result: the findings, the public routes seen, and the limit (why some could not be checked), if any.</summary>
public sealed record PublicRouteFirewallResult(string State, IReadOnlyList<PublicRouteFirewallFinding> Findings, int PublicRoutes, int Checked, string? Limit)
{
    public static PublicRouteFirewallResult LimitOnly(string why) => new(PublicRouteFirewallStates.Limit, [], 0, 0, why);
}

public static class PublicRouteFirewall
{
    public const string RuleId = "G-WAF";
    public const string Title = "Public route without its own firewall rules";
    public const string Fix = "Give the route its own WAF policy, or remove the exception";
    public const string Tip = "An internet-facing route should be covered by a web application firewall policy of its own. Removing it, or skipping rules for its path, leaves the route open to attacks the firewall would block.";
    public const string NoInfrastructure = "No infrastructure source is imported, so the firewall of public routes could not be checked.";
    public const string NotRead = "This infrastructure was analysed before firewall policies were read. Import it again to check them.";

    /// <summary>WAF policy resource types (and the azapi resource types of the same policies).</summary>
    public static readonly IReadOnlySet<string> PolicyTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "azurerm_web_application_firewall_policy", "azurerm_cdn_frontdoor_firewall_policy", "azurerm_frontdoor_firewall_policy",
        "aws_wafv2_web_acl", "google_compute_security_policy",
    };

    /// <summary>True for a WAF policy type, also as an azapi type («Microsoft.Network/ApplicationGatewayWebApplicationFirewallPolicies@…»).</summary>
    public static bool IsPolicyType(string? type) => type is { Length: > 0 } t
        && (PolicyTypes.Contains(t) || t.Contains("WebApplicationFirewallPolicies", StringComparison.OrdinalIgnoreCase));

    /// <summary>Name parts too generic to link a route to a policy («ca», «app», «policy», «v2» …).</summary>
    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "ca", "app", "apps", "api", "apis", "adapter", "adp", "waf", "policy", "policies", "firewall", "web", "application", "module", "azurerm", "azapi",
        "resource", "route", "rule", "path", "paths", "main", "this", "default", "service", "svc", "the", "and", "frontend", "backend", "http", "https",
        "rest", "all", "catch",
    };

    /// <summary>The distinctive name parts of a name or path («scim_adapter» → scim; «/scim/v2/» → scim).</summary>
    public static IReadOnlySet<string> Tokens(string? text) =>
        Regex.Split((text ?? "").ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length >= 3 && !Generic.Contains(t) && !Regex.IsMatch(t, @"^v\d+$") && !t.All(char.IsDigit))
            .ToHashSet(StringComparer.Ordinal);

    private static bool Shares(IReadOnlySet<string> a, IReadOnlySet<string> b) => a.Overlaps(b);

    private static bool PathMatches(string routePath, string exceptionPath)
    {
        static string N(string p) => "/" + p.Trim().Trim('*').TrimStart('/');
        var r = N(routePath); var x = N(exceptionPath);
        return r.StartsWith(x, StringComparison.OrdinalIgnoreCase) || x.StartsWith(r.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase) || string.Equals(r, x, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The check over one infrastructure source (production is removed first). Null evidence = no infrastructure imported (a limit).</summary>
    public static PublicRouteFirewallResult Analyze(InfrastructureEvidence? evidence)
    {
        if (evidence is null || evidence.Resources.Count == 0 && evidence.Variables.Count == 0 && evidence.Firewall is null) return PublicRouteFirewallResult.LimitOnly(NoInfrastructure);
        var i = InfrastructureProduction.Hide(evidence);
        if (i.Firewall is not { } f) return PublicRouteFirewallResult.LimitOnly(NotRead);
        if (f.PublicRoutes.Count == 0)
            return new(PublicRouteFirewallStates.NothingPublic, [], 0, 0, null);

        var environments = i.Environments.Select(e => e.Label).Where(InfrastructureReviewRules.Reviewed)
            .OrderBy(InfrastructureReviewRules.Order).Select(InfrastructureReviewRules.Label).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var removedPolicies = f.Removed.Where(r => IsPolicyType(r.ResourceType)).ToList();
        var findings = new List<PublicRouteFirewallFinding>();
        var unknown = 0;
        foreach (var route in f.PublicRoutes)
        {
            var routeTokens = Tokens(route.Name).Concat(route.Paths.SelectMany(Tokens)).ToHashSet(StringComparer.Ordinal);
            // A route of one environment counts only when that environment is reviewed (QA/test/dev); a shared one belongs to all of them.
            if (route.Environment is { Kind: not SourceEnvironmentKind.Default } e && !InfrastructureReviewRules.Reviewed(e)) continue;
            IReadOnlyList<string> envs = route.Environment is { Kind: not SourceEnvironmentKind.Default } own ? [InfrastructureReviewRules.Label(own)] : environments;

            var removed = removedPolicies.Where(r => route.PolicyReference is { } p && p.Contains(r.From, StringComparison.Ordinal) || Shares(routeTokens, Tokens(r.LogicalName))).ToList();
            var exceptions = f.Policies.SelectMany(p => p.ExceptionPaths.Select(x => (Policy: p, Path: x)))
                .Where(x => route.Paths.Any(p => PathMatches(p, x.Path)) || Shares(routeTokens, Tokens(x.Path))).ToList();
            var evidenceList = new List<PublicRouteFirewallEvidence> { new($"{route.Kind}: {route.Name}", route.File, route.Line) };
            foreach (var r in removed) evidenceList.Add(new($"Firewall policy {r.LogicalName} is removed{(r.Destroy ? " and destroyed" : "")}", r.File, r.Line));
            foreach (var x in exceptions) evidenceList.Add(new($"Firewall policy {x.Policy.LogicalName} skips rules for {x.Path}", x.Policy.File, x.Policy.Line));
            var paths = route.Paths.Concat(exceptions.Select(x => "/" + x.Path.Trim().TrimStart('/') + (x.Path.TrimEnd().EndsWith('/') ? "*" : "")))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (paths.Count > 1) paths = [.. paths.GroupBy(p => p.TrimStart('/').TrimEnd('*', '/'), StringComparer.OrdinalIgnoreCase).Select(g => g.First())];

            PublicRouteFirewallCase? found = removed.Count > 0 ? PublicRouteFirewallCase.PolicyRemoved
                : exceptions.Count > 0 ? PublicRouteFirewallCase.ReliesOnException
                : route.PolicyReference is null && route.Kind != AppIngress ? PublicRouteFirewallCase.NoPolicy
                : null;
            if (found is { } c)
            {
                findings.Add(new($"{RuleId}:{route.Id}", route.Name, route.Kind, paths, c,
                    removed.FirstOrDefault()?.LogicalName ?? exceptions.FirstOrDefault().Policy?.LogicalName ?? route.PolicyReference, evidenceList, envs));
                continue;
            }
            // An app behind a gateway that is not declared here: its association cannot be read (a limit, not a pass).
            if (route.Kind == AppIngress && route.PolicyReference is null && f.Gateways.Count == 0) unknown++;
        }
        var total = f.PublicRoutes.Count;
        var limit = unknown == 0 ? null
            : unknown == 1 ? "The gateway in front of 1 public app is not in the imported source, so its firewall policy could not be read."
            : $"The gateway in front of {unknown} public apps is not in the imported source, so their firewall policies could not be read.";
        return new(limit is null ? PublicRouteFirewallStates.Checked : PublicRouteFirewallStates.Limit, findings, total, total - unknown, limit);
    }

    /// <summary>The route kinds Source Analysis reports.</summary>
    public const string GatewayPathRule = "Gateway path rule", FrontDoorRoute = "Front Door route", AppIngress = "App with external ingress";
}
