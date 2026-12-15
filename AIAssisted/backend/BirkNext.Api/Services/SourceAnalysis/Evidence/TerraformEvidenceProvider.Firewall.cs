using System.Text.RegularExpressions;
using BirkNext.SourceDomains;
using static BirkNext.Api.Services.SourceAnalysis.Evidence.InfrastructureEvidenceBuilder;

namespace BirkNext.Api.Services.SourceAnalysis.Evidence;

/// <summary>
/// 2026-12-15 (G-WAF «Public route without its own firewall policy»): the firewall facts of a Terraform source, for the shared
/// <see cref="PublicRouteFirewall"/> check that Gateway Review and Infrastructure Review both run. Read structurally like every other fact:
/// WAF policies (azurerm, and azapi bodies) with the request paths they make an exception for, <c>removed {}</c> blocks of WAF policies,
/// Application Gateway path rules and Front Door routes with the policy they name, and Container Apps (resources or module calls) with external
/// ingress. Names, paths and references only; no rule bodies or values are kept.
/// </summary>
internal sealed partial class TerraformEvidenceProvider
{
    private static readonly Regex RequestUriValues = new(
        @"(?is)(?:matchVariable|match_variable|variable_name)\s*[=:]\s*""Request_?Uri""(?:(?!matchVariable|match_variable|variable_name).){0,400}?(?:values|match_values|selector)\s*[=:]\s*(?:\[(?<list>[^\]]*)\]|""(?<one>[^""]*)"")",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex QuotedText = new(@"""([^""]*)""", RegexOptions.Compiled);
    private static readonly Regex ExternalTrue = new(@"(?i)external_enabled\s*=\s*true\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] GatewayTypes = ["azurerm_application_gateway", "azurerm_cdn_frontdoor_profile", "azurerm_frontdoor", "azurerm_api_management"];

    private static InfrastructureFirewallFacts Firewall(Dictionary<string, TfModuleScope> scopes)
    {
        var facts = new InfrastructureFirewallFacts();
        foreach (var scope in scopes.Values.OrderBy(s => s.Directory, StringComparer.Ordinal))
            foreach (var (file, block) in scope.Blocks)
            {
                var safeFile = SourceEvidenceRedaction.Safe(file.Path);
                var environment = FolderEnvironment(file.Path);
                switch (block.Type)
                {
                    case "removed" when block.Attribute("from") is { } from:
                    {
                        var address = from.Expression.Trim();
                        var parts = address.Split('.');
                        if (parts.Length < 2 || !PublicRouteFirewall.IsPolicyType(parts[^2])) break;
                        var destroy = block.Nested("lifecycle").Any(l => l.Attribute("destroy") is { } d && HclReader.Literal(d.Expression) == "true");
                        facts.Removed.Add(new(SourceEvidenceRedaction.Safe(address), parts[^2], SourceEvidenceRedaction.Safe(parts[^1]), destroy, safeFile, block.Line));
                        break;
                    }
                    case "resource" when block.Labels.Count == 2:
                    {
                        var type = block.Labels[0];
                        var name = block.Labels[1];
                        var id = Id(scope.Directory, $"{type}.{name}");
                        var azapiType = type == "azapi_resource" && block.Attribute("type") is { } t ? HclReader.Literal(t.Expression) : null;
                        if (PublicRouteFirewall.IsPolicyType(type) || PublicRouteFirewall.IsPolicyType(azapiType))
                        {
                            var instancing = block.Attribute("count") ?? block.Attribute("for_each");
                            facts.Policies.Add(new(id, azapiType?.Split('@')[0] ?? type, SourceEvidenceRedaction.Safe(name), safeFile, block.Line)
                            {
                                ExceptionPaths = [.. ExceptionPaths(block)], Conditional = instancing is not null && IsConditional(instancing),
                            });
                        }
                        if (GatewayTypes.Contains(type)) facts.Gateways.Add(id);
                        if (type == "azurerm_application_gateway")
                        {
                            var gatewayPolicy = PolicyOf(block) ?? block.Nested("http_listener").Select(PolicyOf).FirstOrDefault(p => p is not null);
                            foreach (var map in block.Nested("url_path_map"))
                                foreach (var rule in map.Nested("path_rule"))
                                    facts.PublicRoutes.Add(new($"{id}/{Label(rule, "name") ?? "path_rule"}", PublicRouteFirewall.GatewayPathRule, Label(rule, "name") ?? name, safeFile, rule.Line)
                                    {
                                        Paths = [.. Strings(rule.Attribute("paths")?.Expression)], PolicyReference = PolicyOf(rule) ?? gatewayPolicy, Environment = environment,
                                    });
                        }
                        if (type == "azurerm_cdn_frontdoor_route")
                        {
                            var securityPolicy = scopes.Values.SelectMany(s => s.Blocks).Any(x => x.Block.Type == "resource" && x.Block.Labels.FirstOrDefault() == "azurerm_cdn_frontdoor_security_policy")
                                ? "Front Door security policy" : null;
                            facts.PublicRoutes.Add(new(id, PublicRouteFirewall.FrontDoorRoute, SourceEvidenceRedaction.Safe(name), safeFile, block.Line)
                            {
                                Paths = [.. Strings(block.Attribute("patterns_to_match")?.Expression)], PolicyReference = securityPolicy, Environment = environment,
                            });
                        }
                        if (type == "azurerm_container_app" && block.Nested("ingress").Any(x => x.Attribute("external_enabled") is { } ext && HclReader.Literal(ext.Expression) == "true"))
                            facts.PublicRoutes.Add(new(id, PublicRouteFirewall.AppIngress, SourceEvidenceRedaction.Safe(name), safeFile, block.Line) { Environment = environment });
                        break;
                    }
                    case "module" when block.Labels.Count == 1:
                    {
                        var ingress = block.Attribute("ingress") is { } i && ExternalTrue.IsMatch(StripComments(i.Expression))
                            || block.Attribute("external_enabled") is { } e && HclReader.Literal(e.Expression) == "true";
                        if (ingress)
                            facts.PublicRoutes.Add(new(Id(scope.Directory, $"module.{block.Labels[0]}"), PublicRouteFirewall.AppIngress, SourceEvidenceRedaction.Safe(block.Labels[0]), safeFile, block.Line)
                            {
                                Environment = environment,
                            });
                        break;
                    }
                }
            }
        return facts;
    }

    private static string? Label(HclBlock block, string attribute) => block.Attribute(attribute) is { } a && HclReader.Literal(a.Expression) is { } v ? SourceEvidenceRedaction.Safe(v) : null;

    /// <summary>The WAF policy a block names (firewall_policy_id), as written: a reference or a literal id.</summary>
    private static string? PolicyOf(HclBlock block) =>
        block.Attribute("firewall_policy_id") is { } a ? SourceEvidenceRedaction.Safe(a.Expression.Trim()) : null;

    private static IEnumerable<string> Strings(string? expression) =>
        expression is null ? [] : QuotedText.Matches(StripComments(expression)).Select(m => SourceEvidenceRedaction.Safe(m.Groups[1].Value)).Where(v => v.Length > 0);

    /// <summary>The request paths a WAF policy skips rules for (exceptions, exclusions and custom allow rules on the request URI), at any depth.</summary>
    private static IEnumerable<string> ExceptionPaths(HclBlock block)
    {
        var text = string.Join("\n", block.AllAttributes().Select(x => $"{x.Key} = {x.Attribute.Expression}"));
        var paths = new List<string>();
        foreach (Match m in RequestUriValues.Matches(StripComments(text)))
        {
            var values = m.Groups["list"].Success ? Strings(m.Groups["list"].Value) : [m.Groups["one"].Value];
            paths.AddRange(values.Select(v => "/" + v.Trim().TrimStart('/')).Where(v => v.Length > 1));
        }
        // «/scim/v2/» and «scim/v2/» are the same prefix written twice.
        return paths.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whole-line comments and trailing «# …» comments (never «//» inside a string such as an https address).</summary>
    private static string StripComments(string expression) => Regex.Replace(Regex.Replace(expression, @"(?m)^\s*(?:#|//).*$", ""), @"(?m)\s#[^""\n]*$", "");
}
