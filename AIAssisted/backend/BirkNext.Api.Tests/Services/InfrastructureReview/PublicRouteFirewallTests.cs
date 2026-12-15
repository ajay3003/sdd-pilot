using BirkNext.InfrastructureReview;
using BirkNext.SourceDomains;
using FluentAssertions;
using static BirkNext.Api.Tests.Services.SourceAnalysis.Evidence.SourceEvidenceFixtures;

namespace BirkNext.Api.Tests.Services.InfrastructureReview;

/// <summary>
/// 2026-12-15 (G-WAF «Public route without its own firewall policy», severity High): the ONE shared analyser Gateway Review and Infrastructure
/// Review both run, on synthetic Terraform read by Source Analysis. Modelled on the real case (a SCIM adapter with external ingress behind a hub
/// gateway whose own WAF policy is removed, and a WAF exception for /scim/v2/), with «shop» names and qa/dev/prod variable files.
/// Positive: a removed policy. Negative: a path rule with its own policy. Limit: no infrastructure / not read / gateway not in the source.
/// </summary>
public sealed class PublicRouteFirewallTests
{
    private const string HubLink = """
        removed {
          from = azurerm_web_application_firewall_policy.scim

          lifecycle {
            destroy = true
          }
        }

        resource "azapi_resource" "waf_policy" {
          count = var.waf_policy_enabled ? 1 : 0
          type  = "Microsoft.Network/ApplicationGatewayWebApplicationFirewallPolicies@2024-05-01"
          name  = "waf-shop"
          body = {
            properties = {
              managedRules = {
                exceptions = [
                  # SCIM calls come without a User-Agent header.
                  {
                    matchVariable      = "RequestURI"
                    valueMatchOperator = "StartsWith"
                    values             = ["/scim/v2/", "scim/v2/"]
                  }
                ]
              }
            }
          }
        }

        variable "waf_policy_enabled" { default = true }
        """;

    private const string Apps = """
        module "scim_adapter" {
          source  = "./modules/container-app"
          # external_enabled = true: the hub gateway routes /scim/v2/* here.
          ingress = { external_enabled = true }
        }

        module "gateway" {
          source  = "./modules/container-app"
          ingress = { external_enabled = true }
        }

        module "orders_api" {
          source  = "./modules/container-app"
          ingress = { external_enabled = false }
        }
        """;

    private const string Module = """
        variable "ingress" { default = null }
        resource "azurerm_container_app" "this" {
          name = "ca"
        }
        """;

    private static readonly (string, string)[] Shop =
    [
        ("Shop.sln", ""),
        ("terraform/layers/01b-hub-link/main.tf", HubLink),
        ("terraform/layers/04-apps/apps.tf", Apps),
        ("terraform/layers/04-apps/modules/container-app/main.tf", Module),
        ("terraform/environments/qa.tfvars", "waf_policy_enabled = true\n"),
        ("terraform/environments/dev.tfvars", "waf_policy_enabled = true\n"),
        ("terraform/environments/prod.tfvars", "waf_policy_enabled = true\n"),
    ];

    private const string OwnPolicy = """
        resource "azurerm_web_application_firewall_policy" "orders" {
          name = "waf-orders"
        }

        resource "azurerm_application_gateway" "edge" {
          name = "agw-shop"
          url_path_map {
            name = "paths"
            path_rule {
              name               = "orders"
              paths              = ["/api/orders/*"]
              firewall_policy_id = azurerm_web_application_firewall_policy.orders.id
            }
          }
        }
        """;

    private static InfrastructureEvidence Infrastructure(params (string, string)[] files) => Analyze(files).Infrastructure!;

    [Fact]
    public void Source_Analysis_reads_the_removed_policy_the_exception_and_the_public_apps()
    {
        var f = Infrastructure(Shop).Firewall;
        f.Should().NotBeNull("Source Analysis reads the firewall facts of Terraform");
        f!.Removed.Should().ContainSingle(r => r.LogicalName == "scim" && r.Destroy && r.File.EndsWith("01b-hub-link/main.tf"));
        f.Policies.Should().ContainSingle().Which.ExceptionPaths.Should().Equal("/scim/v2/");
        f.PublicRoutes.Select(r => r.Name).Should().BeEquivalentTo(["scim_adapter", "gateway"], "only apps with external ingress are public");
        f.Gateways.Should().BeEmpty("the hub gateway is not in this source");
    }

    [Fact]
    public void Positive_a_route_whose_own_policy_is_removed_is_a_High_finding_with_the_route_and_the_removal_as_evidence()
    {
        var result = PublicRouteFirewall.Analyze(Infrastructure(Shop));
        var finding = result.Findings.Should().ContainSingle().Subject;
        finding.Route.Should().Be("scim_adapter");
        finding.Case.Should().Be(PublicRouteFirewallCase.PolicyRemoved);
        finding.Title.Should().Be("Public route without its own firewall rules");
        finding.Paths.Should().Equal("/scim/v2/*");
        finding.Evidence.Select(e => e.Text).Should().Contain(t => t.Contains("scim_adapter")).And.Contain(t => t.Contains("removed")).And.Contain(t => t.Contains("/scim/v2/"));
        finding.Environments.Should().Equal("QA", "DEV");
        finding.Environments.Should().NotContain(e => e.Contains("prod", StringComparison.OrdinalIgnoreCase), "production is never shown");
        result.State.Should().Be(PublicRouteFirewallStates.Limit, "the gateway in front of the other public app is not in the source: a limit, not a pass");
        result.Limit.Should().Contain("1 public app");
    }

    [Fact]
    public void A_route_that_relies_on_an_exception_only_is_flagged_too()
    {
        var files = Shop.Select(x => x.Item1.EndsWith("01b-hub-link/main.tf") ? (x.Item1, HubLink[(HubLink.IndexOf("resource", StringComparison.Ordinal))..]) : x).ToArray();
        PublicRouteFirewall.Analyze(Infrastructure(files)).Findings.Should().ContainSingle().Which.Case.Should().Be(PublicRouteFirewallCase.ReliesOnException);
    }

    [Fact]
    public void Negative_a_path_rule_with_its_own_policy_is_not_a_finding()
    {
        var result = PublicRouteFirewall.Analyze(Infrastructure(("Shop.sln", ""), ("infra/main.tf", OwnPolicy), ("infra/qa.tfvars", "x = 1\n")));
        result.PublicRoutes.Should().Be(1);
        result.Findings.Should().BeEmpty();
        result.State.Should().Be(PublicRouteFirewallStates.Checked);
        result.Limit.Should().BeNull();
    }

    [Fact]
    public void A_path_rule_without_any_policy_is_a_finding()
    {
        var noPolicy = System.Text.RegularExpressions.Regex.Replace(OwnPolicy, @"(?m)^\s*firewall_policy_id\s*=.*$", "");
        PublicRouteFirewall.Analyze(Infrastructure(("Shop.sln", ""), ("infra/main.tf", noPolicy))).Findings.Should().ContainSingle()
            .Which.Case.Should().Be(PublicRouteFirewallCase.NoPolicy);
    }

    [Fact]
    public void Limit_no_infrastructure_imported_or_facts_not_read_is_never_a_pass()
    {
        var none = PublicRouteFirewall.Analyze(null);
        none.State.Should().Be(PublicRouteFirewallStates.Limit);
        none.Limit.Should().Be(PublicRouteFirewall.NoInfrastructure);
        var old = PublicRouteFirewall.Analyze(Infrastructure(Shop) with { Firewall = null });
        old.State.Should().Be(PublicRouteFirewallStates.Limit);
        old.Limit.Should().Be(PublicRouteFirewall.NotRead);
    }

    [Fact]
    public void Infrastructure_Review_shows_the_same_finding_and_the_limit_under_public_access()
    {
        var review = InfrastructureReviewRules.Build(Infrastructure(Shop), null, []);
        review.Findings.Should().ContainSingle(f => f.Id == "firewall:G-WAF:terraform/layers/04-apps/module.scim_adapter" && f.Check == InfraCheck.Transport && f.Outcome == InfraOutcome.Attention);
        review.Findings.Should().ContainSingle(f => f.Id == "firewall:limit" && f.Outcome == InfraOutcome.Limit);
    }

    [Fact]
    public void Gateway_Review_runs_the_same_analyser_over_the_newest_infrastructure_source()
    {
        var snapshot = new BirkNext.Integrations.IqrSourceSnapshot { EvidenceDomains = Analyze(Shop), AnalyzedAt = DateTimeOffset.UtcNow };
        var firewall = BirkNext.Api.Services.GatewayReview.GatewayReviewService.Firewall([snapshot]);
        firewall.Findings.Should().ContainSingle().Which.Route.Should().Be("scim_adapter");
        BirkNext.Api.Services.GatewayReview.GatewayReviewService.Firewall([]).Limit.Should().Be(PublicRouteFirewall.NoInfrastructure);
    }
}
