using System.Text.Json;
using BirkNext.Api.Controllers;
using BirkNext.Api.Services.SourceAnalysis.Evidence;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using FluentAssertions;
using static BirkNext.Api.Tests.Services.SourceAnalysis.Evidence.SourceEvidenceFixtures;

namespace BirkNext.Api.Tests.Services.SourceAnalysis.Evidence;

/// <summary>
/// 2026-12-14 (Infrastructure overhaul, analyzer v5): addresses a tester needs — declared host names and URLs, or the expression they are
/// computed from (never a made-up URL), per-environment addresses from tfvars (QA, TT02), IP restriction rule counts (never the addresses),
/// environments named by terraform.workspace — and «Don't show production infrastructure»: the one shared rule removes production from what
/// the API sends. Synthetic Terraform only («shop», example.test); no project or real environment is named or contacted.
/// </summary>
public sealed class InfrastructureAddressEvidenceTests
{
    private const string Variables = """
        variable "environment" {
          type    = string
          default = "dev"
        }
        """;

    private const string Main = """
        resource "azurerm_resource_group" "main" {
          name     = "rg-shop-${var.environment}"
          location = "norwayeast"
        }

        resource "azurerm_linux_web_app" "web" {
          name                          = "app-shop-${var.environment}"
          resource_group_name           = azurerm_resource_group.main.name
          public_network_access_enabled = false
          identity {
            type = "SystemAssigned"
          }
          site_config {
            ip_restriction {
              name       = "office"
              ip_address = "203.0.113.10/32"
              action     = "Allow"
            }
            ip_restriction {
              name       = "vpn"
              ip_address = "198.51.100.0/24"
              action     = "Allow"
            }
          }
        }

        resource "azurerm_app_service_custom_hostname_binding" "web" {
          hostname         = "shop-${var.environment}.example.test"
          app_service_name = azurerm_linux_web_app.web.name
        }

        resource "azurerm_cdn_frontdoor_endpoint" "edge" {
          name = "fde-shop"
        }

        resource "azurerm_cdn_frontdoor_custom_domain" "edge" {
          name      = "cd-shop"
          host_name = azurerm_cdn_frontdoor_endpoint.edge.host_name
        }

        resource "azurerm_key_vault" "kv" {
          name = "kv-shop-${var.environment}"
        }

        resource "azurerm_key_vault_secret" "db" {
          name         = "db-password"
          value        = "SECRET_SENTINEL_keyvault"
          key_vault_id = azurerm_key_vault.kv.id
        }

        resource "azurerm_servicebus_namespace" "bus" {
          name = "sb-shop-${var.environment}"
        }

        resource "azurerm_role_assignment" "sender" {
          scope                = azurerm_servicebus_namespace.bus.id
          role_definition_name = "Azure Service Bus Data Sender"
          principal_id         = azurerm_linux_web_app.web.identity[0].principal_id
        }

        resource "azurerm_log_analytics_workspace" "shared" {
          name = "log-shop-shared"
        }

        resource "azurerm_storage_account" "ambiguous" {
          name = "stshopnonprod"
        }

        locals {
          alerting = terraform.workspace == "tt02"
        }
        """;

    // A layer only production uses (folder name) and its own Key Vault.
    private const string ProductionLayer = """
        resource "azurerm_key_vault" "edge" {
          name = "kv-shop-edge"
        }
        """;

    private static (string, string)[] Files() =>
    [
        ("infra/variables.tf", Variables),
        ("infra/main.tf", Main),
        ("infra/qa.tfvars", "environment = \"qa\"\n"),
        ("infra/tt02.tfvars", "environment = \"tt02\"\n"),
        ("infra/prod.tfvars", "environment = \"prod\"\n"),
        ("infra/prod/edge.tf", ProductionLayer),
    ];

    private static readonly Lazy<InfrastructureEvidence> Stored = new(() => Analyze(Files()).Infrastructure);
    private static InfrastructureEvidence I => Stored.Value;
    private static InfrastructureResource R(string type) => I.Resources.Single(r => r.ResourceType == type && !r.File.Contains("/prod/", StringComparison.Ordinal));

    [Fact]
    public void Addresses_are_declared_or_computed_never_made_up()
    {
        I.AnalyzerVersion.Should().Be(InfrastructureAutomationText.PlatformTimeoutAnalyzerVersion, "the current analyzer (v7 reads platform timeouts, known gaps 2026-12-14)");
        // A literal-resolvable address (defaults) is declared; an address another resource computes keeps its expression.
        R("azurerm_app_service_custom_hostname_binding").Settings.Should().Contain(s => s.Key == "hostname" && s.Area == "Address" && s.Value == "shop-dev.example.test" && s.Resolved);
        var computed = R("azurerm_cdn_frontdoor_custom_domain").Settings.Single(s => s.Key == "host_name");
        computed.Area.Should().Be("Address");
        computed.Resolved.Should().BeFalse();
        computed.Value.Should().Be("computed: azurerm_cdn_frontdoor_endpoint.edge.host_name");
        I.Resources.SelectMany(r => r.Settings).Should().NotContain(s => s.Key == "ip_address" || s.Value.Contains("203.0.113"), "IP restriction addresses are never stored");
    }

    [Fact]
    public void Each_environment_gets_its_own_names_and_addresses_from_its_tfvars()
    {
        var binding = R("azurerm_app_service_custom_hostname_binding");
        binding.EnvironmentSettings.Should().Contain(s => s.Environment.Kind == SourceEnvironmentKind.QA && s.Key == "hostname" && s.Value == "shop-qa.example.test" && s.Basis == "tfvars infra/qa.tfvars");
        binding.EnvironmentSettings.Should().Contain(s => s.Environment.Kind == SourceEnvironmentKind.Test && s.Environment.Raw == "tt02" && s.Value == "shop-tt02.example.test");
        R("azurerm_key_vault").EnvironmentNames.Should().Contain(n => n.Environment.Kind == SourceEnvironmentKind.QA && n.Name == "kv-shop-qa");
        SourceEnvironments.Normalize("TT02").Kind.Should().Be(SourceEnvironmentKind.Test, "Altinn's numbered test environments are test environments");
    }

    [Fact]
    public void Ip_restrictions_are_counted_and_workspace_environments_detected()
    {
        R("azurerm_linux_web_app").Settings.Should().Contain(s => s.Key == "ip_restriction.rules" && s.Value == "2" && s.Area == "Networking");
        I.Environments.Should().Contain(e => e.Label.Raw == "tt02" && e.Files.Contains("infra/main.tf"));
    }

    [Fact]
    public void Production_never_leaves_the_api()
    {
        // The stored analysis is complete (production is in it)…
        JsonSerializer.Serialize(I).Should().Contain("shop-prod.example.test").And.Contain("kv-shop-edge");

        // …and the response of the snapshot endpoint has none of it.
        var sent = IqrSourceEvidenceController.WithoutProduction(new IqrSourceSnapshot { EvidenceDomains = Analyze(Files()) });
        var infrastructure = sent.EvidenceDomains!.Infrastructure;
        var json = JsonSerializer.Serialize(sent);
        var leaks = new[] { "app-shop-prod", "shop-prod.example.test", "kv-shop-prod", "sb-shop-prod", "rg-shop-prod", "kv-shop-edge", "prod.tfvars", "infra/prod/", "stshopnonprod" }
            .Where(json.Contains).Select(p => $"{p}: …{json[Math.Max(0, json.IndexOf(p, StringComparison.Ordinal) - 160)..Math.Min(json.Length, json.IndexOf(p, StringComparison.Ordinal) + 40)]}…").ToList();
        leaks.Should().BeEmpty();
        json.Should().NotContain(Sentinel);
        infrastructure.ProductionFiltered.Should().BeTrue();
        infrastructure.ProductionHidden.Should().Be(2, "the production layer's Key Vault and the ambiguous «nonprod» storage account");
        infrastructure.Environments.Should().NotContain(e => e.Label.Kind == SourceEnvironmentKind.Production);
        infrastructure.Variables.SelectMany(v => v.Values).Should().NotContain(v => v.Environment.Kind == SourceEnvironmentKind.Production);

        // QA, TT02 and what is not tied to an environment (without a production marker) stay.
        infrastructure.Resources.Single(r => r.ResourceType == "azurerm_app_service_custom_hostname_binding").EnvironmentSettings.Select(s => s.Value)
            .Should().BeEquivalentTo(["shop-qa.example.test", "shop-tt02.example.test"]);
        infrastructure.Resources.Should().Contain(r => r.DeclaredName == "log-shop-shared");
        infrastructure.Resources.Should().Contain(r => r.ResourceType == "azurerm_key_vault_secret" && r.DeclaredName == "db-password");
        InfrastructureProduction.Hide(infrastructure).Should().BeSameAs(infrastructure, "the rule is applied once and is idempotent");
    }

    [Theory]
    [InlineData("app-shop-prod", true)]
    [InlineData("kv-prd-01", true)]
    [InlineData("Live", true)]
    [InlineData("prod01", true)]
    [InlineData("appprod", true)]
    [InlineData("stshopnonprod", true)]
    [InlineData("product-catalog", true)]
    [InlineData("app-shop-qa", false)]
    [InlineData("shop-tt02.example.test", false)]
    [InlineData("preprod", false)]
    [InlineData("reproduce-check", false)]
    public void Production_markers_include_ambiguous_names(string text, bool marked) =>
        InfrastructureProduction.Marked(text).Should().Be(marked);
}
