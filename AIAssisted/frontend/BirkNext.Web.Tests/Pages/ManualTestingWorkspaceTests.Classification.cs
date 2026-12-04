using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Testoversikt's «Klassifiseringsregler» tile (2026-12-04): rules on (how many scenarios they count as technical), rules off, and the warnings for
/// a new module without rules, a module that is gone and rules that match nothing; hidden with its Testoversikt setting and when the host has no
/// classification rules. It opens the rules in System Settings.
/// </summary>
public sealed partial class ManualTestingWorkspaceTests
{
    private IRenderedComponent<ManualTesting> OpenWithClassification(ScenarioClassificationStatus? status, ManualTestingDashboardSettings? settings = null)
    {
        Setup([Summary()], Discovery(3));
        SetupOverview(settings);
        _plans.Setup(x => x.ClassificationStatusAsync("library", It.IsAny<CancellationToken>())).ReturnsAsync((status, (string?)null));
        var cut = Open<ManualTesting>("manual-testing");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        return cut;
    }

    private static AngleSharp.Dom.IElement? RulesTile(IRenderedComponent<ManualTesting> cut) =>
        cut.FindAll("[data-testid=mto-kpi][data-widget='metric.classificationRules']").SingleOrDefault();

    [Fact]
    public void Testoversikt_rules_tile_says_how_many_scenarios_the_rules_count_as_technical_and_opens_the_rules()
    {
        var cut = OpenWithClassification(new ScenarioClassificationStatus { Available = true, Enabled = true, Seed = "m2lb", Rules = 29, TechnicalByRules = 412 });
        var tile = RulesTile(cut)!;
        tile.GetAttribute("data-state").Should().Be("on");
        tile.QuerySelector("[data-testid=mto-rules-technical]")!.TextContent.Should().Be("412");
        tile.TextContent.Should().Contain("29 regler").And.Contain("standardregler for M2LB").And.Contain("ikke med i tallene").And.Contain("Se reglene");
        tile.GetAttribute("href").Should().Be("admin/system-settings?section=manual-testing&tab=classification");
        tile.QuerySelectorAll("[data-testid=mto-rules-new-module], [data-testid=mto-rules-deleted-module], [data-testid=mto-rules-no-match]").Should().BeEmpty();
    }

    [Fact]
    public void Testoversikt_rules_tile_warns_about_a_new_module_without_rules_a_deleted_module_and_rules_matching_nothing()
    {
        var cut = OpenWithClassification(new ScenarioClassificationStatus
        {
            Available = true, Enabled = true, Rules = 29, TechnicalByRules = 400,
            NewModules = [new("SkoleService2", 1, 14, Covered: false), new("SkoleAdapter2", 1, 6, Covered: true)],
            DeletedModules = ["Proxy"], RulesWithoutMatch = ["Regel: Proxy/specs/* → teknisk."],
        });
        var tile = RulesTile(cut)!;
        tile.GetAttribute("data-state").Should().Be("warn");
        tile.QuerySelector("[data-testid=mto-rules-new-module]")!.TextContent.Should().Contain("Ny modul uten regler: SkoleService2").And.Contain("14 forslag regnes som manuelle");
        tile.QuerySelector("[data-testid=mto-rules-new-module-covered]")!.TextContent.Should().Contain("SkoleAdapter2").And.Contain("dekket av en regel");
        tile.QuerySelector("[data-testid=mto-rules-deleted-module]")!.TextContent.Should().Contain("Modul finnes ikke lenger: Proxy");
        tile.QuerySelector("[data-testid=mto-rules-no-match]")!.TextContent.Should().Be("1 regel treffer ingen spesifikasjon");
        tile.TextContent.Should().Contain("Gå gjennom reglene");
    }

    [Fact]
    public void Testoversikt_rules_tile_says_when_the_rules_are_off()
    {
        var cut = OpenWithClassification(new ScenarioClassificationStatus { Available = true, Enabled = false, Rules = 29 });
        var tile = RulesTile(cut)!;
        tile.GetAttribute("data-state").Should().Be("off");
        tile.QuerySelector("[data-testid=mto-rules-off]")!.TextContent.Should().Be("Av");
        tile.TextContent.Should().Contain("som før reglene");
    }

    [Fact]
    public void Testoversikt_rules_tile_is_absent_without_classification_rules() =>
        RulesTile(OpenWithClassification(null)).Should().BeNull("a host without classification rules shows no tile");

    [Fact]
    public void Testoversikt_rules_tile_follows_its_Testoversikt_setting()
    {
        var off = new ManualTestingDashboardSettings { Visible = new() { ["metric.classificationRules"] = false } };
        RulesTile(OpenWithClassification(new ScenarioClassificationStatus { Available = true, Enabled = true }, off)).Should().BeNull("switched off in System Settings → Testoversikt");
        ManualTestingDashboard.Widgets.Single(w => w.Id == "metric.classificationRules").DefaultOn.Should().BeTrue();
    }
}
