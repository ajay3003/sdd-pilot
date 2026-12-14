using System.Text.Json;
using BirkNext.Api.Controllers;
using BirkNext.Api.Data;
using BirkNext.Api.Filters;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Tests.Services.Integrations;

/// <summary>
/// 2026-12-14 «Don't show production infrastructure», second round: no production detail reaches the browser from ANY part of a source
/// snapshot — CI/CD environments, their addresses, variables and service connections; appsettings.Production.json values; architecture and
/// technology file lists; documentation; the upload response. Synthetic project only («shop», example.test). The stored analysis keeps
/// everything; QA stays; a stage named «Deploy to prod» stays a stage.
/// </summary>
public sealed class SnapshotProductionScrubTests
{
    private static readonly string[] ProductionDetails =
    [
        "shop-prod.example.test", "api-shop-prod.example.test", "sb-shop-prod", "sc-shop-prod", "kv-shop-prod", "appsettings.Production.json",
        "shop-production", "SYNTHETIC_PROD_VALUE", "infra/prod.tfvars", "app-shop-prod",
    ];

    private const string Pipeline = """
        trigger:
          branches:
            include: [main]
        stages:
          - stage: QA
            jobs:
              - deployment: DeployQa
                environment: shop-qa
                variables:
                  ApiUrl: https://shop-qa.example.test
                strategy:
                  runOnce:
                    deploy:
                      steps:
                        - task: AzureWebApp@1
                          inputs:
                            azureSubscription: sc-shop-qa
                            appName: app-shop-qa
          - stage: Prod
            displayName: Deploy to prod
            jobs:
              - deployment: DeployProd
                environment: shop-production
                variables:
                  ApiUrl: https://shop-prod.example.test
                strategy:
                  runOnce:
                    deploy:
                      steps:
                        - task: AzureWebApp@1
                          inputs:
                            azureSubscription: sc-shop-prod
                            appName: app-shop-prod
        """;

    private static readonly (string Path, string Content)[] Files =
    [
        ("src/Shop.Api/Shop.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>"),
        ("src/Shop.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build(); app.MapGet(\"/orders\", () => \"ok\"); app.Run();"),
        ("src/Shop.Api/appsettings.json", """{ "Api": { "BaseUrl": "https://localhost:5001" }, "ServiceBus": { "Topic": "orders" } }"""),
        ("src/Shop.Api/appsettings.QA.json", """{ "Api": { "BaseUrl": "https://shop-qa.example.test" }, "ServiceBus": { "Namespace": "sb-shop-qa" } }"""),
        ("src/Shop.Api/appsettings.Production.json", """{ "Api": { "BaseUrl": "https://api-shop-prod.example.test" }, "ServiceBus": { "Namespace": "sb-shop-prod" }, "Note": "SYNTHETIC_PROD_VALUE" }"""),
        ("azure-pipelines.yml", Pipeline),
        ("README.md", "# Shop\n\nQA: https://shop-qa.example.test\n\nProduction: https://shop-prod.example.test (Key Vault kv-shop-prod)\n"),
        ("infra/main.tf", "variable \"environment\" {}\nresource \"azurerm_linux_web_app\" \"web\" {\n  name = \"app-shop-${var.environment}\"\n}\n"),
        ("infra/qa.tfvars", "environment = \"qa\"\n"),
        ("infra/prod.tfvars", "environment = \"prod\"\n"),
    ];

    /// <summary>The full analysis an upload stores (every section: architecture, domains, technology coverage, documentation …).</summary>
    private static IqrSourceSnapshot Stored()
    {
        using var db = NewDb();
        return StoreAsync(new IqrSourceStore(db)).GetAwaiter().GetResult();
    }

    internal static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    /// <summary>Analyzes and stores the synthetic «shop» project (qa + production) in <paramref name="store"/>, as an upload does.</summary>
    internal static Task<IqrSourceSnapshot> StoreAsync(IqrSourceStore store, params (string Path, string Content)[] extra)
    {
        var bytes = IqrSourceEvidenceTests.Zip([.. Files, .. extra]);
        var validation = IqrSourceArchiveReader.ReadDetailed("shop.zip", bytes);
        validation.IsValid.Should().BeTrue();
        return store.AnalyzeValidatedAsync(null, IqrSourceStore.SourceAnalysisOwner, "shop.zip", bytes, validation.Workspace!);
    }

    internal static IReadOnlyList<string> LeaksIn(string json) => Leaks(json);

    private static readonly Lazy<IqrSourceSnapshot> Snapshot = new(Stored);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static List<string> Leaks(string json) =>
        [.. ProductionDetails.Where(d => json.Contains(d, StringComparison.OrdinalIgnoreCase))
            .Select(d => { var i = json.IndexOf(d, StringComparison.OrdinalIgnoreCase); return $"{d}: …{json[Math.Max(0, i - 120)..Math.Min(json.Length, i + 40)]}…"; })];

    [Fact]
    public void The_stored_analysis_keeps_production_but_the_sent_snapshot_has_none_of_it_in_any_section()
    {
        var stored = JsonSerializer.Serialize(Snapshot.Value, Web);
        stored.Should().Contain("shop-prod.example.test", "the stored analysis is complete; only what is sent is filtered");

        var sent = IqrSourceEvidenceController.WithoutProduction(Snapshot.Value);
        var json = JsonSerializer.Serialize(sent, Web);
        Leaks(json).Should().BeEmpty();
        json.Should().Contain("shop-qa.example.test", "QA stays");
        sent.Limitations.Should().Contain(InfrastructureProduction.Notice);
        JsonSerializer.Serialize(Snapshot.Value, Web).Should().Be(stored, "the stored snapshot object is not changed");
    }

    [Fact]
    public void The_sent_snapshot_round_trips_to_the_same_types_and_counts()
    {
        var sent = IqrSourceEvidenceController.WithoutProduction(Snapshot.Value);
        sent.Id.Should().Be(Snapshot.Value.Id);
        sent.Projects.Should().HaveCount(Snapshot.Value.Projects.Count);
        if (Snapshot.Value.EvidenceDomains is { } stored)
        {
            // appsettings.Production.json is counted, never named; a production Terraform variable file goes entirely (the Infrastructure rule).
            sent.EvidenceDomains!.Configuration.Files.Should().HaveCount(stored.Configuration.Files.Count(f => !(f.Path.EndsWith(".tfvars", StringComparison.Ordinal) && InfrastructureProduction.Marked(f.Path))));
            sent.EvidenceDomains.Configuration.Files.Should().Contain(f => f.Path.StartsWith("[production, not shown ", StringComparison.Ordinal));
            sent.EvidenceDomains.CiCd.Pipelines.Should().HaveCount(stored.CiCd.Pipelines.Count);
        }
        IqrSourceEvidenceController.WithoutProduction(sent).Should().BeEquivalentTo(sent, "applying the rule again changes nothing");
    }

    [Fact]
    public void Production_configuration_values_and_pipeline_environments_are_removed_but_a_stage_name_stays()
    {
        var sent = IqrSourceEvidenceController.WithoutProduction(Snapshot.Value);
        var domains = sent.EvidenceDomains!;
        domains.Configuration.Entries.Where(e => e.Environment.Kind == SourceEnvironmentKind.Production)
            .Should().OnlyContain(e => e.ValuePreviewSafe == null || e.ValuePreviewSafe == ProductionScrub.Hidden);
        var json = JsonSerializer.Serialize(domains.CiCd, Web);
        Leaks(json).Should().BeEmpty();
        if (JsonSerializer.Serialize(Snapshot.Value.EvidenceDomains!.CiCd, Web).Contains("Deploy to prod", StringComparison.Ordinal))
            json.Should().Contain("Deploy to prod", "a stage name stays a stage");
    }

    [Theory]
    [InlineData("shop-prod.example.test", true)]
    [InlineData("appsettings.Production.json", true)]
    [InlineData("sc-shop-prd01", true)]
    [InlineData("https://live.example.test/api", true)]
    [InlineData("ProductService", false)]
    [InlineData("kv-preprod", false)]
    [InlineData("shop-qa.example.test", false)]
    [InlineData("products/list", false)]
    public void Strict_markers_count_whole_segments_only(string text, bool marked) => ProductionScrub.Marked(text).Should().Be(marked);

    [Fact]
    public void Plain_words_stay_and_identifiers_are_replaced_with_distinct_names()
    {
        var n = 0;
        ProductionScrub.Text("Deploy to prod", ref n).Should().Be("Deploy to prod");
        var text = ProductionScrub.Text("Prod at https://shop-prod.example.test, vault kv-shop-prod.", ref n);
        text.Should().NotContain("shop-prod").And.StartWith("Prod at [production, not shown ");
        n.Should().Be(2);
        var a = 0;
        ProductionScrub.Text("kv-shop-prod", ref a).Should().NotBe(ProductionScrub.Text("sb-shop-prod", ref a), "different names stay different (ids keep working)");
    }

    private sealed record Report(string Name, List<string> Files, Dictionary<string, int> PerFile, List<Env> Environments, List<string> Limitations);
    private sealed record Env(string Name, string? Url, SourceEnvironmentKind Kind);

    [Fact]
    public void The_filter_scrubs_any_read_result_and_leaves_the_type()
    {
        var report = new Report("shop", ["src/appsettings.json", "src/appsettings.Production.json"], new() { ["src/appsettings.Production.json"] = 3 },
            [new("qa", "https://shop-qa.example.test", SourceEnvironmentKind.QA), new("production", "https://shop-prod.example.test", SourceEnvironmentKind.Production)], []);
        var result = new OkObjectResult(report);
        var context = new ResultExecutingContext(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), [], result, controller: new object());
        new ProductionNotShownAttribute().OnResultExecuting(context);
        var sent = result.Value.Should().BeOfType<Report>().Subject;
        Leaks(JsonSerializer.Serialize(sent, Web)).Should().BeEmpty();
        sent.Files.Should().HaveCount(2, "a production file is counted, not named");
        sent.Environments.Should().HaveCount(2);
        sent.Environments[0].Url.Should().Be("https://shop-qa.example.test");
        sent.Environments[1].Kind.Should().Be(SourceEnvironmentKind.Production, "the kind is a category, not a detail");
        sent.Limitations.Should().Contain(InfrastructureProduction.Notice);
    }
}
