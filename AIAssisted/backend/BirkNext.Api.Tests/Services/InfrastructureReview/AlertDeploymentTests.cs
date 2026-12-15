using System.Text.Json;
using BirkNext.Api.Services.InfrastructureReview;
using BirkNext.InfrastructureReview;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using FluentAssertions;
using static BirkNext.Api.Tests.Services.SourceAnalysis.Evidence.SourceEvidenceFixtures;

namespace BirkNext.Api.Tests.Services.InfrastructureReview;

/// <summary>
/// 2026-12-15 (I-ALERT «Alert defined in the repo but not deployed», user approved from the receiver audit): an app repository describes alerts
/// (KQL under docs/alerts, alert-rule JSON) for a service; the imported infrastructure code has no alert rule naming it. Synthetic «shop»
/// fixtures (example.test, never a real project): described and deployed → nothing; described only → a Medium (Attention) finding; no
/// infrastructure code, or none with any alert rule → a Limit («the platform team may deploy them elsewhere»). Names only, never a query body.
/// </summary>
public sealed class AlertDeploymentTests
{
    private const string QueryBody = "QUERY_BODY_SENTINEL";

    private static readonly (string, string)[] App =
    [
        ("Shop.sln", ""),
        ("OrderReceiver/docs/alerts/alert-receipt-failed.kql", $"""
            // Alert: a receipt could not be sent.
            let window = 5m;
            AppTraces
            | where Properties.AlertType == "ReceiptFailed" // {QueryBody}
            """),
        ("OrderReceiver/docs/alerts/no-ready-replica.kql", """
            let app = "ca-shop-orderrcv-<env>-001";
            ContainerAppSystemLogs
            | where ContainerAppName == app
            """),
        ("OrderReceiver/docs/alerts/alerts-receiver.json", """{ "scheduledQueryRules": [ { "name": "alr-shop-receiver-receipt-failed-<env>", "query": "alert-receipt-failed.kql" } ] }"""),
        ("Billing/docs/alerts/alert-billing-failed.kql", """
            traces
            | where customDimensions["CategoryName"] == "Shop.Billing.Alert"
            """),
        ("Billing/docs/alerts/prod-only.kql", "// production only\ntraces\n"),
        ("OrderReceiver/src/OrderReceiver.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"),
    ];

    private const string AlertsTf = """
        variable "environment" { default = "dev" }

        resource "azurerm_monitor_scheduled_query_rules_alert_v2" "billing" {
          name = "alr-shop-billing-${var.environment}"
        }

        resource "azurerm_monitor_metric_alert" "checkout_dead_letter" {
          name = "alr-shop-checkout-dead-letter-${var.environment}"
        }
        """;

    private static readonly (string, string)[] Infra =
    [
        ("infra/main.tf", "resource \"azurerm_key_vault\" \"kv\" {\n  name = \"kv-shop-${var.environment}\"\n}\n"),
        ("infra/alerts_billing.tf", AlertsTf),
        ("infra/qa.tfvars", "environment = \"qa\"\n"),
    ];

    private static readonly SourceEvidenceDomainsSnapshot AppEvidence = Analyze(App);
    private static readonly SourceEvidenceDomainsSnapshot InfraEvidence = Analyze(Infra);

    private static IReadOnlyList<AlertDefinitionSource> Sources() => [new("shop-app.zip", AppEvidence.AlertDefinitions)];

    [Fact]
    public void Source_Analysis_reads_the_alert_definitions_by_name_never_the_query()
    {
        var facts = AppEvidence.AlertDefinitions!;
        facts.Definitions.Select(d => d.Service).Distinct().Should().BeEquivalentTo(["OrderReceiver", "Billing"]);
        facts.Definitions.Should().Contain(d => d.Name == "no-ready-replica" && d.Kind == "Query" && d.Identities.Contains("ca-shop-orderrcv-<env>-001"));
        facts.Definitions.Should().Contain(d => d.Name == "alerts-receiver" && d.Kind == "Alert rules");
        facts.Definitions.Should().Contain(d => d.Service == "Billing" && d.Identities.Contains("Shop.Billing.Alert"));
        facts.Definitions.Should().NotContain(d => d.File.Contains("prod-only"), "a production file is never read");
        JsonSerializer.Serialize(facts).Should().NotContain(QueryBody, "a query body is never kept");
    }

    [Fact]
    public void Described_and_deployed_gives_nothing_described_only_gives_a_Medium_finding()
    {
        var result = AlertDeployment.Analyze(Sources(), InfraEvidence.Infrastructure);
        result.Definitions.Should().Be(4);
        result.NotChecked.Should().BeNull();
        result.Findings.Should().NotContain(f => f.Subject == "Billing", "the code declares an alert rule named for billing");
        var receiver = result.Findings.Should().ContainSingle(f => f.Subject == "OrderReceiver").Subject;
        receiver.Check.Should().Be(InfraCheck.Alerts);
        receiver.Outcome.Should().Be(InfraOutcome.Attention, "infrastructure code with alert rules, none for this service: worth a look (Medium)");
        receiver.Title.Should().Contain("alerts are described but not found in the infrastructure code");
        receiver.Explanation.Should().Contain(AlertDeployment.Elsewhere);
        receiver.Evidence.Should().Contain(e => e.File == "OrderReceiver/docs/alerts/alert-receipt-failed.kql");
    }

    [Fact]
    public void Without_infrastructure_code_or_without_any_alert_rule_it_is_a_limit()
    {
        var none = AlertDeployment.Analyze(Sources(), null);
        none.Findings.Should().HaveCount(2).And.OnlyContain(f => f.Outcome == InfraOutcome.Limit && f.Explanation.Contains("No infrastructure code is imported"));

        var noAlerts = AlertDeployment.Analyze(Sources(), Analyze(("infra/main.tf", "resource \"azurerm_key_vault\" \"kv\" {\n  name = \"kv-shop\"\n}\n")).Infrastructure);
        noAlerts.Findings.Should().OnlyContain(f => f.Outcome == InfraOutcome.Limit && f.Explanation.Contains(AlertDeployment.Elsewhere), "the set is partial: alerts may be deployed elsewhere");
    }

    [Fact]
    public void Repositories_analysed_before_alert_files_were_read_are_a_limit_not_a_pass()
    {
        var result = AlertDeployment.Analyze([new AlertDefinitionSource("old.zip", null)], InfraEvidence.Infrastructure);
        result.Findings.Should().BeEmpty();
        result.NotChecked.Should().Be(AlertDeployment.NotRead);
        AlertDeployment.Analyze([], InfraEvidence.Infrastructure).NotChecked.Should().BeNull("no app repository at all: nothing to say");
    }

    [Fact]
    public void Production_alert_rules_are_never_shown()
    {
        var prod = Analyze(("infra/prod/alerts.tf", "resource \"azurerm_monitor_metric_alert\" \"orderreceiver\" {\n  name = \"alr-orderreceiver-prod\"\n}\n"),
            ("infra/qa/alerts.tf", "resource \"azurerm_monitor_metric_alert\" \"billing\" {\n  name = \"alr-billing-qa\"\n}\n"));
        var result = AlertDeployment.Analyze(Sources(), prod.Infrastructure);
        JsonSerializer.Serialize(result).Should().NotContain("prod", "a production alert rule never counts and is never named");
        result.Findings.Should().ContainSingle(f => f.Subject == "OrderReceiver" && f.Outcome == InfraOutcome.Attention);
    }

    [Fact]
    public void The_review_carries_the_alert_findings_and_the_service_reads_the_newest_snapshot_per_repository()
    {
        var older = new IqrSourceSnapshot { Id = Guid.NewGuid(), Archive = new("shop-app.zip", "a", 1), AnalyzedAt = DateTimeOffset.Parse("2026-12-10T08:00:00Z"),
            Repository = new("shop-app", "Shop", "Archive file name"), EvidenceDomains = AppEvidence with { AlertDefinitions = null } };
        var newer = older with { Id = Guid.NewGuid(), AnalyzedAt = DateTimeOffset.Parse("2026-12-15T08:00:00Z"), EvidenceDomains = AppEvidence };
        var infra = new IqrSourceSnapshot { Id = Guid.NewGuid(), Archive = new("shop-iac.zip", "b", 1), AnalyzedAt = DateTimeOffset.Parse("2026-12-15T09:00:00Z"),
            Repository = new("shop-iac", "Shop IaC", "Archive file name"), EvidenceDomains = InfraEvidence };
        var sources = InfrastructureReviewService.AlertSources([older, newer, infra]);
        sources.Should().HaveCount(2);
        sources.Should().Contain(s => s.Archive == "shop-app.zip" && s.Facts != null && s.Facts.Definitions.Count == 4);

        var review = InfrastructureReviewService.Review(infra, [], sources);
        review.AlertDefinitions.Should().Be(4);
        review.Findings.Should().ContainSingle(f => f.Check == InfraCheck.Alerts && f.Subject == "OrderReceiver");
    }
}
