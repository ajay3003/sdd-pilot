using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Testoversikt's notice about the classification rules (2026-12-04 a «Klassifiseringsregler» tile; 2026-12-13 a compact kit Alert under «Neste
/// steg», user: «What is this orange box?»): shown only when the rules need a look (a new module without rules, a module that is gone, rules that
/// match nothing), in plain Norwegian and warning tone; hidden with its Testoversikt setting and when the host has no classification rules. It
/// opens the rules in System Settings.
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
        cut.FindAll("[data-widget='metric.classificationRules']").SingleOrDefault();

    /// <summary>2026-12-04 («Too many tiles»): rules that need nothing are not a tile; their figures are in System Settings → Test Planning.</summary>
    [Fact]
    public void Testoversikt_has_no_rules_tile_while_the_rules_need_no_attention()
    {
        var cut = OpenWithClassification(new ScenarioClassificationStatus { Available = true, Enabled = true, Seed = "m2lb", Rules = 29, TechnicalByRules = 412 });
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        RulesTile(cut).Should().BeNull("nothing to act on");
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
        tile.GetAttribute("data-testid").Should().Be("mto-widget", "a notice, not a key figure");
        tile.GetAttribute("data-state").Should().Be("warn");
        tile.ClassList.Should().Contain("ui-alert").And.Contain("ui-alert-warning", "warning tone for a real problem");
        tile.QuerySelector("[data-testid=mto-rules-text]")!.TextContent.Should().Be("29 regler sorterer scenarioer mellom Manuell og Teknisk testing.");
        tile.QuerySelector("[data-testid=mto-rules-new-module]")!.TextContent.Should().Contain("Ny modul uten regler: SkoleService2").And.Contain("14 forslag regnes som manuelle");
        tile.QuerySelector("[data-testid=mto-rules-new-module-covered]")!.TextContent.Should().Contain("SkoleAdapter2").And.Contain("dekket av en regel");
        tile.QuerySelector("[data-testid=mto-rules-deleted-module]")!.TextContent.Should().Contain("Modul finnes ikke lenger: Proxy");
        tile.QuerySelector("[data-testid=mto-rules-no-match]")!.TextContent.Trim().Should().Be("1 regel treffer ingen spesifikasjon — sjekk den.");
        var go = tile.QuerySelector("[data-testid=mto-rules-go]")!;
        go.TextContent.Should().Contain("Gå gjennom reglene");
        go.GetAttribute("href").Should().Be("admin/system-settings?section=manual-testing&tab=classification");
    }

    [Fact]
    public void Testoversikt_has_no_rules_tile_while_the_rules_are_off()
    {
        var cut = OpenWithClassification(new ScenarioClassificationStatus { Available = true, Enabled = false, Rules = 29 });
        cut.WaitForAssertion(() => cut.Find("[data-testid=mto-kpis]"));
        RulesTile(cut).Should().BeNull("rules that are off change no figure on this page");
    }

    [Fact]
    public void Testoversikt_rules_tile_is_absent_without_classification_rules() =>
        RulesTile(OpenWithClassification(null)).Should().BeNull("a host without classification rules shows no tile");

    [Fact]
    public void Testoversikt_rules_tile_follows_its_Testoversikt_setting()
    {
        var off = new ManualTestingDashboardSettings { Visible = new() { ["metric.classificationRules"] = false } };
        RulesTile(OpenWithClassification(new ScenarioClassificationStatus { Available = true, Enabled = true, DeletedModules = ["Proxy"] }, off)).Should().BeNull("switched off in System Settings → Testoversikt");
        ManualTestingDashboard.Widgets.Single(w => w.Id == "metric.classificationRules").DefaultOn.Should().BeTrue();
    }

    /// <summary>2026-12-13: the notice is a full-width line right after «Neste steg», not a tile in the row of key figures.</summary>
    [Fact]
    public void Testoversikt_rules_notice_stands_after_Neste_steg_and_outside_the_key_figures()
    {
        var cut = OpenWithClassification(new ScenarioClassificationStatus
        {
            Available = true, Enabled = true, Seed = "m2lb", Rules = 31, RulesWithoutMatch = ["Regel: Proxy/specs/* → teknisk.", "Regel: Gammel/* → teknisk."],
        });
        var notice = RulesTile(cut)!;
        notice.Closest("[data-testid=mto-kpis-secondary]").Should().BeNull("not a tile among the key figures");
        notice.Closest("[data-testid=mto-kpis]").Should().BeNull();
        // 2026-12-15 (kit DashboardPage): a page-wide notice above the figures, never inside «Trenger oppmerksomhet».
        notice.Closest("[data-testid=mto-attention]").Should().BeNull();
        notice.Closest("[data-testid=mto-page]").Should().NotBeNull();
        notice.QuerySelector("[data-testid=mto-rules-text]")!.TextContent.Should().Be("31 regler sorterer scenarioer mellom Manuell og Teknisk testing.");
        notice.QuerySelector("[data-testid=mto-rules-no-match]")!.TextContent.Trim().Should().Be("2 regler treffer ingen spesifikasjon — sjekk dem.");
        notice.QuerySelector("[data-testid=mto-rules-text]")!.GetAttribute("title").Should().Contain("Standardregler for M2LB", "the seed is in the tooltip, not the text");
        notice.QuerySelectorAll(".ui-alert-title").Should().BeEmpty("one compact line, no heading");
        notice.GetAttribute("role").Should().BeNull("present from the start: not announced");
    }
}
