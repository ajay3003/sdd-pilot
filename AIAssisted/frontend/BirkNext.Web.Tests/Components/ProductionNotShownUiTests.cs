using BirkNext.SourceDomains;
using BirkNext.Web.Components.SourceDomains;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 «Don't show production infrastructure», second round: the API sends every snapshot section through the shared
/// <see cref="ProductionScrub"/>. Configuration, CI/CD and Contracts then show no production detail (hosts, URLs, file names, values,
/// service connections, environment names), and their header says «Production is not shown.» with a tooltip. Synthetic values only.
/// </summary>
public sealed class ProductionNotShownUiTests : BunitContext
{
    private static readonly string[] Production = ["api-shop-prod.example.test", "appsettings.Production.json", "sc-shop-prod", "shop-production"];

    /// <summary>The UI fixture plus production facts in Configuration and CI/CD, as the analyzer would store them.</summary>
    private static SourceEvidenceDomainsSnapshot Stored()
    {
        var e = SourceEvidenceDomainsUiTests.Evidence();
        var prod = new SourceEnvironmentLabel(SourceEnvironmentKind.Production, "Production");
        var configuration = e.Configuration with
        {
            Files = [.. e.Configuration.Files, new ConfigurationFile { Path = "src/Api/appsettings.Production.json", Format = "json", Technology = "ASP.NET Core appsettings", Environment = prod, EnvironmentBasis = "file-name suffix", Entries = 1 }],
            Entries = [.. e.Configuration.Entries, new ConfigurationEntry { Id = "e9", Key = "Api:BaseUrl", NormalizedKey = "api:baseurl", Category = ConfigurationCategory.Api, ValueKind = ConfigurationValueKind.Url,
                ValuePreviewSafe = "https://api-shop-prod.example.test", Environment = prod, File = "src/Api/appsettings.Production.json", Line = 1, Technology = "ASP.NET Core appsettings" }],
            Environments = [.. e.Configuration.Environments, prod],
        };
        var pipeline = e.CiCd.Pipelines[0];
        var cicd = e.CiCd with
        {
            Pipelines = [pipeline with { Stages = [.. pipeline.Stages, new PipelineStage("Deploy to prod", null, [], true, "shop-production", 40)], Environments = [.. pipeline.Environments, "shop-production"],
                SecretReferences = [.. pipeline.SecretReferences, "service connection: sc-shop-prod"] }, .. e.CiCd.Pipelines.Skip(1)],
        };
        return e with { Configuration = configuration, CiCd = cicd };
    }

    private static SourceEvidenceDomainsSnapshot Sent() => ProductionScrub.Scrub(Stored(), "infrastructure").Value;

    [Fact]
    public void The_fixture_has_production_before_the_rule()
    {
        var stored = System.Text.Json.JsonSerializer.Serialize(Stored());
        foreach (var value in Production) stored.Should().Contain(value, "the test would prove nothing if the fixture had no production");
    }

    [Fact]
    public void Configuration_shows_no_production_and_says_so()
    {
        var cut = Render<ConfigurationWorkspace>(p => p.Add(x => x.Evidence, Sent()));
        foreach (var value in Production) cut.Markup.Should().NotContain(value);
        var note = cut.Find("[data-testid=sd-config-production-note]");
        note.TextContent.Should().Contain(InfrastructureProduction.Notice);
        note.QuerySelector("[role=tooltip]")!.TextContent.Should().Be(ProductionScrub.NoticeTooltip);
    }

    [Fact]
    public void CI_CD_shows_no_production_address_environment_or_service_connection_but_keeps_the_stage()
    {
        var sent = Sent();
        sent.CiCd.Pipelines[0].Stages.Should().Contain(s => s.Name == "Deploy to prod", "a stage name stays a stage");
        var cut = Render<PipelineWorkspace>(p => p.Add(x => x.Evidence, sent));
        foreach (var value in Production) cut.Markup.Should().NotContain(value);
        cut.Find("[data-testid=sd-cicd-production-note]").TextContent.Should().Contain(InfrastructureProduction.Notice);
    }

    [Fact]
    public void Without_anything_removed_there_is_no_notice()
    {
        var cut = Render<ConfigurationWorkspace>(p => p.Add(x => x.Evidence, ProductionScrub.Scrub(SourceEvidenceDomainsUiTests.Evidence()).Value));
        cut.FindAll("[data-testid=sd-config-production-note]").Should().BeEmpty();
    }
}
