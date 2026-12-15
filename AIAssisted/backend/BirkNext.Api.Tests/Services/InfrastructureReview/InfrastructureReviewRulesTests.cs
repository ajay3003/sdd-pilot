using System.Text.Json;
using BirkNext.Api.Services.InfrastructureReview;
using BirkNext.InfrastructureReview;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using FluentAssertions;
using static BirkNext.Api.Tests.Services.SourceAnalysis.Evidence.SourceEvidenceFixtures;

namespace BirkNext.Api.Tests.Services.InfrastructureReview;

/// <summary>
/// 2026-12-14: Infrastructure Review's checks on synthetic Terraform («shop», example.test hosts; qa, tt02, staging and prod variable files) analysed
/// by Source Analysis — the rules never read a .tf file themselves. Each check, production never shown, unknown environments hidden, a secret's
/// value never shown, and «Not stated in Terraform» a limit, never a pass.
/// </summary>
public sealed class InfrastructureReviewRulesTests
{
    private const string Main = """
        variable "environment" {
          type    = string
          default = "dev"
        }
        variable "sku" { default = "B1" }
        variable "db_password" { sensitive = true }

        resource "azurerm_linux_web_app" "web" {
          name       = "app-shop-${var.environment}"
          https_only = true
          identity {
            type = "SystemAssigned"
          }
          site_config {
            minimum_tls_version = "1.2"
            health_check_path   = "/health"
          }
        }

        resource "azurerm_linux_web_app" "api" {
          name                          = "app-shop-api-${var.environment}"
          public_network_access_enabled = false
          site_config {
            minimum_tls_version = "1.0"
          }
        }

        resource "azurerm_app_service_custom_hostname_binding" "web" {
          hostname         = "shop-${var.environment}.example.test"
          app_service_name = azurerm_linux_web_app.web.name
        }

        resource "azurerm_key_vault" "kv" {
          name = "kv-shop-${var.environment}"
        }

        resource "azurerm_role_assignment" "kv" {
          scope                = azurerm_key_vault.kv.id
          role_definition_name = "Key Vault Secrets User"
          principal_id         = azurerm_linux_web_app.web.identity[0].principal_id
        }

        resource "azurerm_storage_account" "st" {
          name                       = "stshop${var.environment}"
          https_traffic_only_enabled = true
          min_tls_version            = "TLS1_2"
        }
        """;

    public const string SecretValue = "SECRET_SENTINEL_TFVARS_PASSWORD";
    public const string AppSettingsSecret = "SECRET_SENTINEL_APPSETTINGS";

    private static readonly (string, string)[] Files =
    [
        ("Shop.sln", ""),
        ("infra/main.tf", Main),
        ("infra/qa.tfvars", $"environment = \"qa\"\nsku = \"B1\"\ndb_password = \"{SecretValue}\"\n"),
        ("infra/tt02.tfvars", "environment = \"tt02\"\nsku = \"P1v2\"\n"),
        ("infra/staging.tfvars", "environment = \"staging\"\n"),
        ("infra/prod.tfvars", "environment = \"prod\"\nsku = \"P3v3\"\n"),
        ("infra/prod/edge.tf", "resource \"azurerm_key_vault\" \"edge\" {\n  name = \"kv-shop-edge\"\n}\n"),
        ("src/Shop.Api/Shop.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"),
        ("src/Shop.Api/appsettings.json", "{ \"Shop\": { \"ApiKey\": \"" + AppSettingsSecret + "_abc123XYZ987\" } }"),
        ("src/Shop.Api/appsettings.Production.json", "{ \"Shop\": { \"ProdApiKey\": \"SECRET_SENTINEL_PROD_KEY_abc123XYZ987\" } }"),
    ];

    private static readonly SourceEvidenceDomainsSnapshot Evidence = Analyze(Files);

    /// <summary>The synthetic shop's evidence, for the seeding and closure tests.</summary>
    internal static SourceEvidenceDomainsSnapshot Shop() => Evidence;

    /// <summary>Everything production in the fixture: none of it may reach a finding.</summary>
    private static readonly string[] Production = ["app-shop-prod", "shop-prod.example.test", "kv-shop-prod", "stshopprod", "prod.tfvars", "P3v3", "Shop PROD", "https://shop-prod", "ProdApiKey", "appsettings.Production.json", "kv-shop-edge", "infra/prod/"];

    private static readonly InfraTargetInput QaTarget = new("shop-qa", "Shop QA", "QA", "https://shop-qa.example.test/", "https://wrong-api.example.test/", "https://shop-qa.example.test/healthz");
    private static readonly InfraTargetInput Tt02Target = new("shop-tt02", "Shop TT02", "Test", "https://shop-tt02.other.test/");
    private static readonly InfraTargetInput DevTarget = new("shop-dev", "Shop Dev", "Development", "https://localhost:5001/");
    private static readonly InfraTargetInput ProdTarget = new("shop-prod", "Shop PROD", "Production", "https://shop-prod.example.test/");
    private static readonly InfraTargetInput CustomTarget = new("sandbox", "Sandbox", "Custom", "https://sandbox.example.test/");

    private static InfraReviewResult Review(params InfraTargetInput[] targets) =>
        InfrastructureReviewRules.Build(InfrastructureProduction.Hide(Evidence)!.Infrastructure, InfrastructureProduction.Hide(Evidence)!.Configuration,
            targets.Length == 0 ? [QaTarget, Tt02Target, DevTarget, ProdTarget, CustomTarget] : targets);

    private static readonly InfraReviewResult R = Review();

    private static InfraFinding One(InfraCheck check, Func<InfraFinding, bool> where) => R.Findings.Where(f => f.Check == check).Should().ContainSingle(f => where(f)).Subject;

    [Fact]
    public void Only_QA_and_TT02_are_reviewed_QA_first_and_the_rest_is_counted_not_shown()
    {
        R.State.Should().Be(InfraReviewStates.Reviewed);
        R.AnalyzerVersion.Should().Be(InfrastructureAutomationText.PlatformTimeoutAnalyzerVersion, "known gaps 2026-12-14: analyzer v7 reads platform timeouts");
        R.Environments.Select(e => e.Label).Should().Equal("QA", "TT02");
        R.Environments[0].Targets.Should().Equal("Shop QA");
        R.Environments[1].Targets.Should().Equal("Shop TT02");
        R.HiddenEnvironments.Should().BeGreaterThanOrEqualTo(1, "staging is not reviewed (production is removed before it is counted)");
        R.HiddenTargets.Should().Be(2, "the production and the custom Target Environments are never compared");
        R.ProductionHidden.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Production_never_appears_anywhere_in_the_result()
    {
        var json = JsonSerializer.Serialize(R);
        foreach (var value in Production) json.Should().NotContain(value, "production is never shown");
        json.Should().NotContain("staging", "an environment Infrastructure Review does not review is not named either");
    }

    [Fact]
    public void A_secret_value_never_appears_only_its_key_name()
    {
        var json = JsonSerializer.Serialize(R);
        json.Should().NotContain(SecretValue).And.NotContain(AppSettingsSecret).And.NotContain(Sentinel);
        var tfvars = One(InfraCheck.Secrets, f => f.Subject == "db_password");
        tfvars.Outcome.Should().Be(InfraOutcome.Attention);
        tfvars.Evidence.Should().ContainSingle().Which.File.Should().Be("infra/qa.tfvars");
        tfvars.Evidence[0].Line.Should().Be(3);
        tfvars.Environments.Should().Equal("QA");
        R.Findings.Where(f => f.Check == InfraCheck.Secrets).Should().Contain(f => f.Subject.EndsWith("ApiKey") && f.Evidence[0].File == "src/Shop.Api/appsettings.json");
        R.Findings.Where(f => f.Check == InfraCheck.Secrets).Should().NotContain(f => f.Evidence.Any(e => e.File.Contains("Production")), "a production settings file is never named");
    }

    [Fact]
    public void Addresses_match_differ_or_are_missing_against_the_Target_Environment()
    {
        var qaFrontend = One(InfraCheck.Addresses, f => f.Id.EndsWith(":shop-qa:frontend"));
        qaFrontend.State.Should().Be("Matches");
        qaFrontend.Outcome.Should().Be(InfraOutcome.Ok);
        qaFrontend.Evidence.Should().Contain(e => e.File == "infra/main.tf" && e.Line > 0);

        var qaApi = One(InfraCheck.Addresses, f => f.Id.EndsWith(":shop-qa:api"));
        qaApi.State.Should().Be("Differs");
        qaApi.Target.Should().NotBeNullOrEmpty("the diagram and the environment cards read the Target Environment from the finding, never from its text");
        qaApi.Outcome.Should().Be(InfraOutcome.Attention);
        qaApi.Configured.Should().Be("https://wrong-api.example.test/");
        qaApi.Declared.Should().Contain("https://app-shop-api-qa.azurewebsites.net", "an API-named app is preferred for the API base URL");

        var tt02 = One(InfraCheck.Addresses, f => f.Id.EndsWith(":shop-tt02:frontend"));
        tt02.State.Should().Be("Differs");
        tt02.Declared.Should().Contain("shop-tt02.example.test");
        One(InfraCheck.Addresses, f => f.Id.EndsWith(":shop-tt02:api")).State.Should().Be("Missing", "TT02 has no API base URL configured");
        One(InfraCheck.Addresses, f => f.Id.EndsWith(":shop-tt02:api")).Outcome.Should().Be(InfraOutcome.Limit);
    }

    [Fact]
    public void A_full_host_must_match_not_only_its_first_label()
    {
        var r = Review(QaTarget with { FrontendUrl = "https://shop-qa.elsewhere.test" });
        r.Findings.Single(f => f.Id.EndsWith(":shop-qa:frontend")).State.Should().Be("Differs");
    }

    [Fact]
    public void Health_probes_are_declared_or_a_limit_and_a_different_health_endpoint_is_worth_a_look()
    {
        var web = One(InfraCheck.Health, f => f.Subject == "app-shop-dev" || f.Title.Contains("/health"));
        web.Declared.Should().Equal("/health");
        web.Outcome.Should().Be(InfraOutcome.Attention, "Shop QA's health endpoint is /healthz, not the probed /health");
        Review(QaTarget with { HealthEndpoint = "https://shop-qa.example.test/health" }).Findings.Single(f => f.Check == InfraCheck.Health && f.Declared.Count > 0).Outcome
            .Should().Be(InfraOutcome.Ok);
        var api = One(InfraCheck.Health, f => f.Title.Contains("no health probe"));
        api.Outcome.Should().Be(InfraOutcome.Limit, "not stated in Terraform is a limit, never a pass");
        api.State.Should().Be(InfrastructureReviewNames.NotStated);
    }

    [Fact]
    public void Https_tls_and_public_access_are_read_where_Terraform_states_them()
    {
        var transport = R.Findings.Where(f => f.Check == InfraCheck.Transport).ToList();
        transport.Should().Contain(f => f.Id.StartsWith("transport:https:") && f.Id.EndsWith("azurerm_linux_web_app.web") && f.Outcome == InfraOutcome.Ok);
        transport.Should().Contain(f => f.Id.StartsWith("transport:https:") && f.Id.EndsWith("azurerm_linux_web_app.api") && f.Outcome == InfraOutcome.Limit && f.State == InfrastructureReviewNames.NotStated);
        transport.Should().Contain(f => f.Id.StartsWith("transport:tls:") && f.Id.EndsWith("azurerm_linux_web_app.api") && f.Outcome == InfraOutcome.Attention && f.State == "TLS 1.0 allowed");
        transport.Should().Contain(f => f.Id.StartsWith("transport:tls:") && f.Id.EndsWith("azurerm_storage_account.st") && f.Outcome == InfraOutcome.Ok);
        transport.Should().Contain(f => f.Id.StartsWith("transport:https:") && f.Id.EndsWith("azurerm_storage_account.st") && f.Outcome == InfraOutcome.Ok, "v6 reads https_traffic_only_enabled");
        transport.Should().Contain(f => f.Id.StartsWith("transport:public:") && f.State == "Closed to the internet" && f.WhatToDo.Contains("VPN"));
        transport.Should().OnlyContain(f => f.Evidence.All(e => e.File == "infra/main.tf" && e.Line > 0));
    }

    [Fact]
    public void Identity_and_Key_Vault_access_follow_the_declared_assignments()
    {
        One(InfraCheck.Identity, f => f.Id.StartsWith("identity:") && f.Id.EndsWith(".web")).Outcome.Should().Be(InfraOutcome.Ok);
        One(InfraCheck.Identity, f => f.Id.StartsWith("identity:") && f.Id.EndsWith(".api")).Outcome.Should().Be(InfraOutcome.Limit);
        var kv = One(InfraCheck.Identity, f => f.Id.StartsWith("keyvault:"));
        kv.Outcome.Should().Be(InfraOutcome.Ok);
        kv.Declared.Should().Equal("Key Vault Secrets User");
        kv.Environments.Should().Equal("QA", "TT02");
    }

    [Fact]
    public void Drift_between_QA_and_TT02_ignores_the_environment_name_and_never_compares_production()
    {
        var drift = R.Findings.Where(f => f.Check == InfraCheck.Drift).ToList();
        drift.Should().Contain(f => f.Subject == "sku" && f.State == "Differs" && f.Declared.SequenceEqual(new[] { "B1", "P1v2" }));
        drift.Should().Contain(f => f.Subject == "db_password" && f.State == "Only in QA");
        drift.Should().NotContain(f => f.Subject == "environment", "«qa» and «tt02» are the environments' own names");
        drift.Should().OnlyContain(f => f.Environments.SequenceEqual(new[] { "QA", "TT02" }));
        InfrastructureReviewRules.Neutral("app-shop-tt02", new(SourceEnvironmentKind.Test, "tt02")).Should().Be("app-shop-{env}");
    }

    [Fact]
    public void Environments_on_one_side_only_are_limits_and_matched_ones_are_ok()
    {
        One(InfraCheck.Environments, f => f.Subject == "QA").Outcome.Should().Be(InfraOutcome.Ok);
        One(InfraCheck.Environments, f => f.Subject == "TT02").Outcome.Should().Be(InfraOutcome.Ok);
        var dev = One(InfraCheck.Environments, f => f.Subject == "Shop Dev");
        dev.Outcome.Should().Be(InfraOutcome.Limit);
        dev.State.Should().Be("Not in Terraform");
        Review(QaTarget).Findings.Single(f => f.Check == InfraCheck.Environments && f.Subject == "TT02").State.Should().Be("No Target Environment");
    }

    [Fact]
    public void An_unknown_environment_is_hidden_and_its_resources_too()
    {
        var evidence = new InfrastructureEvidence
        {
            Domain = SourceEvidenceDomain.Infrastructure, AnalyzerVersion = InfrastructureReviewRules.HealthAnalyzerVersion, Status = SourceDomainStatus.Complete,
            Resources =
            [
                new() { Id = "sandbox/azurerm_linux_web_app.web", ResourceType = "azurerm_linux_web_app", LogicalName = "web", DeclaredName = "app-sandbox", File = "sandbox/main.tf", Line = 1,
                    Environment = new(SourceEnvironmentKind.Custom, "sandbox") },
                new() { Id = "qa/azurerm_linux_web_app.web", ResourceType = "azurerm_linux_web_app", LogicalName = "web", DeclaredName = "app-qa", File = "qa/main.tf", Line = 1,
                    Environment = new(SourceEnvironmentKind.QA, "qa"), Settings = [new("https_only", "true", "Security", true)] },
            ],
            Environments = [new(new(SourceEnvironmentKind.Custom, "sandbox"), ["sandbox/main.tf"], "folder"), new(new(SourceEnvironmentKind.QA, "qa"), ["qa/main.tf"], "folder")],
        };
        var r = InfrastructureReviewRules.Build(evidence, null, [QaTarget, CustomTarget]);
        r.Environments.Select(e => e.Label).Should().Equal("QA");
        r.HiddenEnvironments.Should().Be(1);
        r.HiddenTargets.Should().Be(1);
        JsonSerializer.Serialize(r).Should().NotContain("sandbox", "an unknown environment and an unknown Target Environment are never shown");
        r.Findings.Should().Contain(f => f.Check == InfraCheck.Transport && f.Subject == "app-qa" && f.Outcome == InfraOutcome.Ok);
    }

    [Fact]
    public void Status_is_never_greener_than_the_details()
    {
        R.Findings.Where(f => f.State == InfrastructureReviewNames.NotStated).Should().NotBeEmpty().And.OnlyContain(f => f.Outcome == InfraOutcome.Limit);
        R.Findings.Where(f => f.Outcome == InfraOutcome.Ok).Should().OnlyContain(f => f.Evidence.Count > 0, "a pass always shows what Terraform states");
        R.Findings.Should().OnlyContain(f => f.Explanation.Length > 0 && f.WhatToDo.Length > 0 && f.Title.Length > 0);
    }

    [Fact]
    public void Without_Terraform_or_with_an_old_analysis_the_review_says_so()
    {
        InfrastructureReviewRules.Build(null, null, []).State.Should().Be(InfraReviewStates.NoTerraform);
        InfrastructureReviewRules.Build(new InfrastructureEvidence { AnalyzerVersion = 4, Resources = [new() { Id = "x", ResourceType = "azurerm_key_vault" }] }, null, []).State
            .Should().Be(InfraReviewStates.NeedsReanalysis);
        var v5 = InfrastructureProduction.Hide(Evidence)!.Infrastructure with { AnalyzerVersion = 5 };
        var old = InfrastructureReviewRules.Build(v5 with { Resources = [.. v5.Resources.Select(r => r with { Settings = [.. r.Settings.Where(s => s.Area != "Health")] })] }, null, []);
        old.Findings.Where(f => f.Check == InfraCheck.Health).Should().OnlyContain(f => f.State == "Not read" && f.Outcome == InfraOutcome.Limit);
        old.Limitations.Should().Contain(l => l.Contains("import the ZIP again"));
    }

    [Fact]
    public void The_service_reviews_the_snapshot_and_removes_production_first()
    {
        var snapshot = new IqrSourceSnapshot { Id = Evidence.SourceSnapshotId, Archive = new("shop.zip", "sha", 1), EvidenceDomains = Evidence, AnalyzedAt = DateTimeOffset.Parse("2026-12-14T08:00:00Z") };
        var result = InfrastructureReviewService.Review(snapshot, [QaTarget, ProdTarget]);
        result.SnapshotId.Should().Be(snapshot.Id);
        result.ArchiveName.Should().Be("shop.zip");
        var json = JsonSerializer.Serialize(result);
        foreach (var value in Production) json.Should().NotContain(value);
        json.Should().NotContain(SecretValue);
        InfrastructureReviewService.HasTerraform(snapshot).Should().BeTrue();
    }

    [Fact]
    public void A_story_touches_the_infrastructure_by_its_Terraform_files_never_by_production_ones()
    {
        var i = Evidence.Infrastructure;
        var impact = InfrastructureReviewRules.StoryImpact(i, ["infra/main.tf", "src/Shop.Api/Program.cs"]);
        impact.TouchesInfrastructure.Should().BeTrue();
        impact.Reasons.Single().Should().Contain("infra/main.tf");
        impact.Recommendation.Should().Contain(InfrastructureReviewNames.SmokePlanName);
        InfrastructureReviewRules.StoryImpact(i, ["infra/prod.tfvars"]).TouchesInfrastructure.Should().BeFalse("a production file never counts and is never named");
        InfrastructureReviewRules.StoryImpact(i, ["src/Shop.Api/Program.cs"]).TouchesInfrastructure.Should().BeFalse();
        InfrastructureReviewRules.StoryImpact(null, ["deploy/network.bicep"]).TouchesInfrastructure.Should().BeTrue("an infrastructure-as-code file by its type");
    }

    [Theory]
    [InlineData("1.2", 1.2)]
    [InlineData("TLS1_2", 1.2)]
    [InlineData("Tls12", 1.2)]
    [InlineData("1.0", 1.0)]
    [InlineData("(variable var.tls)", null)]
    public void Tls_versions_are_read_from_the_provider_spellings(string value, double? expected) =>
        InfrastructureReviewRules.TlsVersion(value).Should().Be(expected is null ? null : (decimal)expected.Value);
}
