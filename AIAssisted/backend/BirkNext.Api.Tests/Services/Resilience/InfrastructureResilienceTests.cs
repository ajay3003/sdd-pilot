using System.Text.Json;
using BirkNext.Api.Services.Resilience;
using BirkNext.InfrastructureReview;
using BirkNext.Resilience;
using BirkNext.SourceDomains;
using FluentAssertions;
using static BirkNext.Api.Tests.Services.SourceAnalysis.Evidence.SourceEvidenceFixtures;

namespace BirkNext.Api.Tests.Services.Resilience;

/// <summary>
/// Known gaps 2026-12-14 (Infrastructure → Resilience): synthetic Terraform («shop», example.test; qa, tt02 and prod variable files) analysed by
/// Source Analysis (analyzer v7), reviewed by Infrastructure Review and shown as the Resilience overview's fourth layer. Health probes with path
/// and interval, platform timeouts when stated, «not stated in Terraform» a limit (never a pass), production never shown.
/// </summary>
public sealed class InfrastructureResilienceTests
{
    private const string Main = """
        variable "environment" {
          type    = string
          default = "dev"
        }

        resource "azurerm_linux_web_app" "web" {
          name = "app-shop-${var.environment}"
          site_config {
            health_check_path                 = "/health"
            health_check_eviction_time_in_min = 5
          }
        }

        resource "azurerm_linux_web_app" "api" {
          name = "app-shop-api-${var.environment}"
          site_config {
            minimum_tls_version = "1.2"
          }
        }

        resource "azurerm_application_gateway" "agw" {
          name = "agw-shop-${var.environment}"
          backend_http_settings {
            name            = "shop"
            request_timeout = 45
          }
          probe {
            name     = "shop"
            path     = "/healthz"
            interval = 30
          }
        }

        resource "azurerm_cdn_frontdoor_profile" "fd" {
          name     = "fd-shop-${var.environment}"
          sku_name = "Standard_AzureFrontDoor"
        }

        resource "azurerm_api_management" "apim" {
          name = "apim-shop-${var.environment}"
        }
        """;

    private static readonly (string, string)[] Files =
    [
        ("Shop.sln", ""),
        ("infra/main.tf", Main),
        ("infra/qa.tfvars", "environment = \"qa\"\n"),
        ("infra/tt02.tfvars", "environment = \"tt02\"\n"),
        ("infra/prod.tfvars", "environment = \"prod\"\n"),
    ];

    private static readonly SourceEvidenceDomainsSnapshot Evidence = Analyze(Files);

    private static InfraReviewResult Review() =>
        InfrastructureReviewRules.Build(InfrastructureProduction.Hide(Evidence)!.Infrastructure, InfrastructureProduction.Hide(Evidence)!.Configuration, []);

    private static ResilienceFactSet Layer() => InfrastructureResilienceFactSource.FromReview(Review(), "shop-infra.zip");

    [Fact]
    public void The_analyzer_stores_platform_timeouts_and_application_gateway_probes()
    {
        var i = Evidence.Infrastructure!;
        i.AnalyzerVersion.Should().Be(InfrastructureAutomationText.PlatformTimeoutAnalyzerVersion);
        var agw = i.Resources.Single(r => r.ResourceType == "azurerm_application_gateway");
        agw.Settings.Should().Contain(s => s.Key == "backend_http_settings.request_timeout" && s.Value == "45" && s.Area == "Timeout");
        agw.Settings.Should().Contain(s => s.Key == "probe.path" && s.Value == "/healthz" && s.Area == "Health");
        agw.Settings.Should().Contain(s => s.Key == "probe.interval" && s.Value == "30" && s.Area == "Health");
    }

    [Fact]
    public void Infrastructure_Review_states_health_probes_and_platform_timeouts_and_what_is_not_stated()
    {
        var facts = Review().Resilience;

        var web = facts.Single(f => f.Kind == InfraResilienceFact.HealthKind && f.ResourceType == "azurerm_linux_web_app" && f.Paths.Count > 0);
        web.State.Should().Be(InfraResilienceFact.Declared);
        web.Paths.Should().Equal("/health");
        web.Interval.Should().Be(TimeSpan.FromMinutes(5));
        web.IntervalMeaning.Should().Be("before an unhealthy instance is removed");
        web.Environments.Should().BeEquivalentTo(["QA", "TT02"]);

        facts.Single(f => f.Kind == InfraResilienceFact.HealthKind && f.ResourceType == "azurerm_linux_web_app" && f.Paths.Count == 0)
            .State.Should().Be(InfraResilienceFact.NotStated, "the API app declares no health check path");

        var agwProbe = facts.Single(f => f.Kind == InfraResilienceFact.HealthKind && f.Platform == "Application Gateway");
        agwProbe.Paths.Should().Equal("/healthz");
        agwProbe.Interval.Should().Be(TimeSpan.FromSeconds(30));
        agwProbe.IntervalMeaning.Should().Be("between probes");

        facts.Single(f => f.Kind == InfraResilienceFact.TimeoutKind && f.Platform == "Application Gateway").Timeout.Should().Be(TimeSpan.FromSeconds(45));
        var frontDoor = facts.Single(f => f.Kind == InfraResilienceFact.TimeoutKind && f.Platform == "Front Door");
        frontDoor.State.Should().Be(InfraResilienceFact.NotStated);
        frontDoor.Timeout.Should().BeNull("a default is never shown as if Terraform stated it");
        facts.Single(f => f.Platform == "API Management").Setting.Should().Contain("policies");
    }

    [Fact]
    public void The_Infrastructure_layer_maps_each_fact_per_environment_and_never_shows_production()
    {
        var set = Layer();

        set.Layer.Should().Be(ResilienceLayer.Infrastructure);
        set.State.Should().Be(ResilienceSourceState.Reviewed);
        set.Tool!.Route.Should().Be("infrastructure-review");
        set.Environments.Should().Equal("QA", "TT02");
        set.Limitations.Should().Contain(l => l.Contains("shop-infra.zip"));
        set.Facts.Should().OnlyContain(f => f.Layer == ResilienceLayer.Infrastructure && (f.Environment == "QA" || f.Environment == "TT02"));

        var probe = set.Facts.Single(f => f.Environment == "QA" && f.Service == "app-shop-qa");
        probe.Dependency.Should().Be("health probe");
        probe.Notes.Should().ContainSingle().Which.Should().Be("App Service probes /health (5 min before an unhealthy instance is removed): an instance that fails it is taken out of rotation.");
        probe.Gaps.Should().BeEmpty();
        set.Facts.Single(f => f.Environment == "QA" && f.Service == "app-shop-api-qa").Gaps.Should().ContainSingle()
            .Which.Should().Be(new ResilienceGap(ResilienceAspect.HealthProbe, InfrastructureResilienceFactSource.NotStated));
        set.Facts.Single(f => f.Environment == "QA" && f.Mechanism == "Application Gateway request timeout").TotalTimeout.Should().Be(TimeSpan.FromSeconds(45));
        set.Facts.Single(f => f.Environment == "QA" && f.Mechanism == "Front Door request timeout").Gaps.Should().ContainSingle(g => g.Aspect == ResilienceAspect.TotalTimeout);

        JsonSerializer.Serialize(set).Should().NotContainAny("-prod", "prod.tfvars", "PROD");
    }

    [Fact]
    public void In_the_overview_not_stated_is_a_limit_never_a_pass_and_the_layer_never_enters_a_wait_or_a_finding()
    {
        var overview = ResilienceOverviewBuilder.Build([new ResilienceFactSet(ResilienceLayer.Http, ResilienceSourceState.NothingFound, null, []), Layer()], "QA");

        var rows = overview.Services.SelectMany(s => s.Dependencies).ToList();
        rows.Should().NotBeEmpty();
        rows.Single(d => d.Fact.Service == "app-shop-qa").Timeout.Should().StartWith("App Service probes /health");
        rows.Single(d => d.Fact.Service == "app-shop-api-qa").Timeout.Should().Be("health probe: not stated in Terraform");
        rows.Single(d => d.Fact.Mechanism == "Application Gateway request timeout").Summary.Should().Contain("stops waiting for its backends after 45 s");
        rows.Should().OnlyContain(d => d.Retries == ResilienceText.NotPlatformSetting && d.CircuitBreaker == ResilienceText.NotPlatformSetting);
        overview.Chains.Should().BeEmpty("nobody waits on a probe and a platform is not mapped to a route");
        overview.Findings.Should().BeEmpty("the HTTP and gateway findings (no timeout …) do not apply to Terraform facts");

        var readiness = ResilienceOverviewBuilder.Readiness(overview, snapshotSelected: true);
        readiness.Should().Contain(f => f.Label == "Infrastructure layer read");
        readiness.Should().ContainSingle(f => f.Label == "Not stated in Terraform").Which.Kind.ToString().Should().Be("Limit");
        readiness.Should().NotContain(f => f.Label == "Some values are not shown", "Terraform gaps are their own limit");
    }

    [Fact]
    public void Without_Terraform_the_layer_is_not_reviewed_and_says_why()
    {
        var set = new InfrastructureResilienceFactSource().Read(null);
        set.State.Should().Be(ResilienceSourceState.NotAnalysed);
        set.Note.Should().Be(InfrastructureResilienceFactSource.NoSnapshot);
        set.Read.Should().BeFalse();
    }
}
