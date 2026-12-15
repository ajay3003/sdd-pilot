using BirkNext.InfrastructureReview;
using BirkNext.SourceDomains;
using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14: Infrastructure Review (Verktøy). 2026-12-15 (the review template): rendered through the kit ReviewPage — a generic title with the
/// detected format as evidence, one readiness pill and card that agree with the findings summary (a High finding: «Not ready», Check again still
/// enabled), finding cards merged across environments with the source folded, the «What was reviewed» diagram from the reviewed resources (never
/// production), Checks / Environments / Testplan as extra tabs, a text budget; only QA/test Target Environments are sent; hidden = a notice only.
/// </summary>
public sealed class InfrastructureReviewPageTests : BunitContext
{
    private static readonly Guid SnapshotId = Guid.Parse("6a0b0000-0000-0000-0000-0000000000a1");
    private readonly Mock<IInfrastructureReviewApiService> _api = new();
    private readonly FeatureVisibilityService _features = new();
    private readonly FrontendAnalysisSettings _settings = new()
    {
        Profiles =
        [
            new() { Id = "shop-qa", Name = "Shop QA", EnvironmentType = FrontendEnvironmentType.QA, TargetUrl = "https://shop-qa.example.test", RestBaseUrl = "https://wrong-api.example.test" },
            new() { Id = "shop-prod", Name = "Shop PROD", EnvironmentType = FrontendEnvironmentType.Production, TargetUrl = "https://shop-prod.example.test" },
        ],
    };
    private InfraReviewResult _review = Review();
    private InfraReviewRequest? _sent;
    private Guid? _plansSnapshot;

    private static InfraFinding F(InfraCheck check, string id, InfraOutcome outcome, string state, string title, string? configured = null, params string[] declared) => new()
    {
        Id = id, Check = check, Environments = check == InfraCheck.Transport ? ["QA", "TT02"] : ["QA"], Subject = title, Outcome = outcome, State = state, Title = title,
        Explanation = $"{title} explained.", WhatToDo = $"Do something about {title}.", Configured = configured, Declared = declared,
        Evidence = [new("infra/main.tf", 12, "azurerm_linux_web_app.web")],
    };

    private static InfraReviewResult Review() => new()
    {
        State = InfraReviewStates.Reviewed, SnapshotId = SnapshotId, ArchiveName = "shop.zip", AnalyzedAt = DateTimeOffset.Parse("2026-12-14T08:00:00Z"), AnalyzerVersion = 6,
        Environments =
        [
            new("qa-qa", "QA", "QA", 0, "Variable file", ["infra/qa.tfvars"], 6, 2, ["Shop QA"], true),
            new("test-tt02", "TT02", "Test", 1, "Variable file", ["infra/tt02.tfvars"], 6, 2, [], true),
        ],
        Findings =
        [
            F(InfraCheck.Addresses, "address:shop-qa:frontend", InfraOutcome.Ok, "Matches", "Shop QA frontend address", "https://shop-qa.example.test", "https://shop-qa.example.test") with { Target = "Shop QA" },
            F(InfraCheck.Addresses, "address:shop-qa:api", InfraOutcome.Attention, "Differs", "Shop QA API address", "https://wrong-api.example.test", "https://app-shop-api-qa.azurewebsites.net") with { Target = "Shop QA" },
            F(InfraCheck.Health, "health:api", InfraOutcome.Limit, InfrastructureReviewNames.NotStated, "app-shop-api-qa: no health probe"),
            F(InfraCheck.Secrets, "secret:qa:db_password", InfraOutcome.Attention, "Plain value", "db_password is written as a plain value"),
            F(InfraCheck.Transport, "transport:https:api", InfraOutcome.Attention, "HTTP allowed", "app-shop-api: plain HTTP is accepted") with { ResourceId = "api" },
            F(InfraCheck.Alerts, "alerts:OrderReceiver", InfraOutcome.Attention, "Not in the code", "OrderReceiver: alerts are described but not found in the infrastructure code")
                with { Environments = [InfrastructureReviewNames.NotTied] },
        ],
        Formats = ["Terraform"],
        Resources =
        [
            new("api", "app-shop-api", "azurerm_linux_web_app", "App", ["QA", "TT02"]) { Badges = ["HTTP allowed"], Addresses = 1,
                NamesByEnvironment = new Dictionary<string, string> { ["QA"] = "app-shop-api-qa", ["TT02"] = "app-shop-api-tt02" } },
            new("kv", "kv-shop", "azurerm_key_vault", "Key Vault", ["QA", "TT02"]),
        ],
        Links = [new("api", "kv", "reads secrets from")],
        ProductionHidden = 5, HiddenEnvironments = 1,
        Limitations = ["Declared in Terraform is not deployed: BirkNext contacts nothing."],
    };

    public InfrastructureReviewPageTests()
    {
        _api.Setup(a => a.SourcesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new InfraReviewSources(true, [new(SnapshotId, "shop.zip", DateTimeOffset.Parse("2026-12-14T08:00:00Z"), "shop", true)], SnapshotId));
        _api.Setup(a => a.ReviewAsync(It.IsAny<InfraReviewRequest>(), It.IsAny<CancellationToken>()))
            .Callback<InfraReviewRequest, CancellationToken>((r, _) => _sent = r).ReturnsAsync(() => (_review, (string?)null));
        _api.Setup(a => a.TestplansAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>(), It.IsAny<Guid?>()))
            .Callback<string?, CancellationToken, Guid?>((_, _, snapshot) => _plansSnapshot = snapshot)
            .ReturnsAsync(() => (new InfraTestplansView([new(Guid.NewGuid(), InfrastructureReviewNames.SmokePlanName, "infrastructure-review-smoke:shop", false, "Technical",
                [new InfraPlanCaseView("INFRA-01", "INFRA-01", "QA-adressene svarer", "P1"), new InfraPlanCaseView("INFRA-02", "INFRA-02", "Helseendepunktene svarer", "P1")
                    { Recorded = new ScenarioExecutionEvent(Guid.NewGuid(), ScenarioExecutionStatus.Passed, null, null, "Tester", DateTimeOffset.Parse("2026-12-14T10:00:00Z"), Environment: "QA") }])],
                InfrastructureReviewNames.SmokePlanName), (string?)null));
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(s => s.IsLoaded).Returns(true);
        settings.SetupGet(s => s.Settings).Returns(() => _settings);
        var projection = new Mock<ICurrentWorkspaceProjection>();
        projection.Setup(p => p.GetAsync()).ReturnsAsync(new CurrentWorkspaceSnapshot(CurrentWorkspaceState.NoWorkspace, null, "", "shop", "Shop", true, [], "", null, 1));
        _features.ApplyLocalFlags(new FeatureVisibilityDto());
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(settings.Object);
        Services.AddSingleton(projection.Object);
        Services.AddSingleton(_features);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<BirkNext.Web.Pages.InfrastructureReview> Page(string? view = null)
    {
        if (view is not null) Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo($"/infrastructure-review?view={view}");
        var cut = Render<BirkNext.Web.Pages.InfrastructureReview>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ir-page]").GetAttribute("aria-busy").Should().Be("false"), TimeSpan.FromSeconds(5));
        return cut;
    }

    [Fact]
    public void The_title_is_generic_the_format_is_evidence_and_the_pill_and_card_agree()
    {
        var cut = Page();
        cut.Find("h1").TextContent.Trim().Should().Be("Infrastructure Review", "product names are evidence badges, never title words (ui-rules.md rule 5)");
        cut.Find("[data-testid=ir-evidence]").TextContent.Should().Contain("Terraform");
        cut.Find("[data-testid=ir-lead]").TextContent.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.Should().BeLessThanOrEqualTo(15);
        ToolReadinessAssert.PillAndCardAgree(cut, "ir-readiness-pill", "ir-readiness-card");
        ToolReadinessAssert.State(cut, "ir-readiness-card").Should().NotBe("Ready", "findings worth a look make it Ready with limits — never greener than the details");
        cut.FindAll("[data-testid=ir-readiness-card]").Should().HaveCount(1, "readiness shows once, never per tab");
        cut.Find("[data-testid=ir-summary]").GetAttribute("data-state").Should().Be("ReadyWithLimits", "Medium and Low findings are limits; only High or Critical block");
        cut.Find("[data-testid=ir-hidden-envs]").GetAttribute("title").Should().Contain("never shown");
        cut.Markup.Should().NotContain("TT02 is", "TT02 is never explained as an environment of the project");
    }

    [Fact]
    public void Findings_are_kit_cards_merged_across_environments_with_the_source_folded()
    {
        var cut = Page();
        var findings = cut.FindAll("[data-testid=ir-finding]").Where(f => f.ClassList.Contains("ui-review-finding")).ToList();
        findings.Select(f => f.GetAttribute("data-finding")).Should().Contain("address:shop-qa:api").And.Contain("alerts:OrderReceiver").And.NotContain("address:shop-qa:frontend", "a stated fact is no card");
        cut.Find("[data-testid=ir-finding][data-finding='alerts:OrderReceiver']").GetAttribute("data-severity").Should().Be("Medium", "I-ALERT is worth a look: Medium");
        cut.Find("[data-testid=ir-finding][data-finding='health:api']").GetAttribute("data-severity").Should().Be("Low", "«Not stated» is a limit: Low");
        var transport = cut.Find("[data-testid=ir-finding][data-finding='transport:https:api']");
        transport.QuerySelectorAll("[data-testid=ir-finding-environment]").Select(e => e.TextContent.Trim()).Should().Equal("QA", "TT02");
        foreach (var finding in findings)
            finding.QuerySelector(".ui-card-header")!.TextContent.Should().NotContain("main.tf", "file names are only in «Where this comes from»");
        transport.QuerySelector("[data-testid=ir-finding-evidence] .ui-source-ref").Should().NotBeNull();
    }

    [Fact]
    public void Identical_findings_in_two_environments_are_one_card()
    {
        var qa = F(InfraCheck.Health, "health:api:qa", InfraOutcome.Limit, InfrastructureReviewNames.NotStated, "No health probe declared");
        var tt02 = qa with { Id = "health:api:tt02", Environments = ["TT02"] };
        _review = _review with { Findings = [qa, tt02] };
        var cut = Page();
        var cards = cut.FindAll("[data-testid=ir-finding]").Where(f => f.ClassList.Contains("ui-review-finding")).ToList();
        cards.Should().ContainSingle("the same finding in QA and TT02 is one card with two environment badges");
        cards[0].QuerySelectorAll("[data-testid=ir-finding-environment]").Select(e => e.TextContent.Trim()).Should().BeEquivalentTo(["QA", "TT02"]);
    }

    [Fact]
    public void The_diagram_is_built_from_the_reviewed_resources_and_a_new_resource_adds_a_node()
    {
        var cut = Page();
        var nodes = cut.FindAll("[data-testid=ir-diagram-node]").Select(n => n.GetAttribute("data-node")).ToList();
        nodes.Should().Contain(["env:qa-qa", "env:test-tt02", "target:Shop QA", "res:qa-qa:api", "res:qa-qa:kv", "res:test-tt02:api"]);
        nodes.Should().NotContain(n => n!.Contains("prod", StringComparison.OrdinalIgnoreCase), "production is never drawn");
        var (_, edges) = InfrastructureReviewFindings.WhatWasReviewed(_review, InfrastructureReviewPresentation.AllEnvironments);
        edges.Should().Contain(e => e.From == "res:qa-qa:api" && e.To == "res:qa-qa:kv" && e.Label == "reads secrets from");
        edges.Should().Contain(e => e.From == "target:Shop QA" && e.To == "env:qa-qa" && e.Label == "address differs");

        var more = _review with { Resources = [.. _review.Resources, new("db", "sql-shop", "azurerm_mssql_server", "Database", ["QA"])] };
        var (withMore, _) = InfrastructureReviewFindings.WhatWasReviewed(more, "QA");
        withMore.Select(n => n.Id).Should().Contain("res:qa-qa:db").And.NotContain("env:test-tt02", "the environment filter draws only QA");

        var many = _review with { Resources = [.. Enumerable.Range(0, 9).Select(i => new InfraResourceView($"r{i}", $"res-{i}", "azurerm_storage_account", "Storage", ["QA"]))] };
        var (collapsed, _) = InfrastructureReviewFindings.WhatWasReviewed(many, "QA");
        collapsed.Should().Contain(n => n.Id == "more:qa-qa" && n.Label == "+3 more", "a group collapses beyond six resources");
    }

    [Fact]
    public void A_click_on_a_resource_filters_the_findings()
    {
        var cut = Page();
        cut.Find("[data-testid=ir-diagram-node][data-node='res:qa-qa:api']").Click();
        cut.FindAll("[data-testid=ir-finding]").Where(f => f.ClassList.Contains("ui-review-finding")).Select(f => f.GetAttribute("data-finding")).Should().Equal("transport:https:api");
    }

    [Fact]
    public void G_RV2_no_findings_while_alerts_could_not_be_read_is_ready_with_limits()
    {
        _review = _review with { Findings = [], AlertsNotChecked = AlertDeployment.NotRead };
        var cut = Page();
        cut.FindAll("[data-testid=ir-finding]").Where(f => f.ClassList.Contains("ui-review-finding")).Should().BeEmpty();
        cut.Find("[data-testid=ir-coverage]").GetAttribute("data-partial").Should().Be("true");
        cut.Find("[data-testid=ir-summary]").GetAttribute("data-state").Should().Be("ReadyWithLimits", "no findings with partial coverage is never green");
        cut.Find("[data-testid=ir-not-checked]").TextContent.Should().Contain(InfrastructureReviewNames.Label(InfraCheck.Alerts));
    }

    [Fact]
    public void A_public_route_without_its_own_firewall_is_High_the_pill_says_not_ready_and_Check_again_stays_enabled()
    {
        var firewall = F(InfraCheck.Transport, "firewall:G-WAF:scim", InfraOutcome.Attention, "No own firewall policy", "Public route without its own firewall rules");
        _review = _review with { Findings = [.. _review.Findings, firewall] };
        var cut = Page();
        cut.Find("[data-testid=ir-finding][data-finding='firewall:G-WAF:scim']").GetAttribute("data-severity").Should().Be("High");
        cut.Find("[data-testid=ir-summary]").GetAttribute("data-state").Should().Be("NotReady", "a High finding blocks the result");
        ToolReadinessAssert.State(cut, "ir-readiness-card").Should().Be("NotReady", "the pill is never greener than the findings");
        ToolReadinessAssert.PillAndCardAgree(cut, "ir-readiness-pill", "ir-readiness-card");
        cut.Find("[data-testid=ir-readiness-card-check-again]").HasAttribute("disabled").Should().BeFalse("findings feed the pill, never a disabled reason");
    }

    [Fact]
    public void Only_one_test_environment_says_nothing_to_compare_in_one_muted_line()
    {
        _review = _review with { DriftNote = "Only one test environment declared: nothing to compare" };
        var cut = Page();
        cut.Find("[data-testid=ir-drift-note]").TextContent.Should().Be("Only one test environment declared: nothing to compare");
    }

    [Fact]
    public void The_default_view_stays_within_its_text_budget()
    {
        // 2026-12-15 (user: «Too much text»): the visible words of the default view may not grow back. Tooltips and folded parts count too, as
        // bUnit renders them. The budget is the measured count (475 words, 2026-12-15) plus a small margin.
        var cut = Page();
        var words = cut.Find("[data-testid=ir-page]").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        words.Should().BeLessThanOrEqualTo(TextBudget, "long explanations live in the user guide behind «Slik gjør du»");
        cut.FindAll("[data-testid=ir-page] p").Where(p => p.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > 25)
            .Should().BeEmpty("no explanatory paragraphs");
    }

    private const int TextBudget = 500;

    [Fact]
    public void Only_QA_and_test_Target_Environments_are_sent_never_production()
    {
        Page();
        _sent.Should().NotBeNull();
        _sent!.SnapshotId.Should().Be(SnapshotId);
        _sent.Targets!.Select(t => t.Name).Should().Equal("Shop QA");
        _sent.Targets![0].ApiUrl.Should().Be("https://wrong-api.example.test");
    }

    [Fact]
    public void Checks_are_area_cards_with_the_stated_facts_folded()
    {
        var cut = Page();
        cut.Find("[data-testid=ir-check][data-check=Addresses] [data-testid=ir-check-state]").TextContent.Should().Be("Attention", "one Differs row makes the area need a look");
        cut.Find("[data-testid=ir-check][data-check=Health] [data-testid=ir-check-state]").TextContent.Should().Be("Limits", "«Not stated» is a limit, never a pass");
        var stated = cut.Find("[data-testid=ir-check][data-check=Addresses] [data-testid=ir-check-stated]");
        stated.HasAttribute("open").Should().BeFalse("stated facts are folded");
        stated.QuerySelector("[data-testid=ir-fact][data-id='address:shop-qa:frontend']").Should().NotBeNull("every fact stays reachable");
        cut.Find("[data-testid=ir-check-empty]").TextContent.Should().StartWith("Nothing to check:").And.Contain("Drift");
        cut.Find("[data-testid=ir-source-link]").GetAttribute("href").Should().Be("/source-analysis?area=quality-evidence&view=infrastructure");
    }

    [Fact]
    public void Environments_are_cards_with_badges_and_how_BirkNext_knows_folded()
    {
        var cut = Page(InfrastructureReviewPresentation.EnvironmentsView);
        cut.FindAll("[data-testid=ir-env]").Select(e => e.GetAttribute("data-env")).Should().Equal("QA", "TT02");
        cut.Find("[data-testid=ir-env][data-env=QA] [data-testid=ir-env-targets]").TextContent.Should().Contain("Shop QA").And.Contain("address differs");
        cut.Find("[data-testid=ir-env][data-env=TT02]").TextContent.Should().Contain("No Target Environment");
        cut.Find("[data-testid=ir-env][data-env=QA] [data-testid=ir-env-basis]").HasAttribute("open").Should().BeFalse("file names are folded");
        cut.Markup.Should().NotContain("Shop PROD").And.NotContain("shop-prod");
    }

    [Fact]
    public void The_testplan_is_a_compact_card_and_the_reviewed_snapshot_is_sent_to_seed_it()
    {
        var cut = Page(InfrastructureReviewPresentation.TestplanView);
        var plan = cut.Find("[data-testid=ir-plan]");
        plan.TextContent.Should().Contain(InfrastructureReviewNames.SmokePlanName).And.Contain("Fra BirkNext").And.Contain("2 cases").And.Contain("1 passed");
        cut.FindAll("[data-testid=ir-plan-case]").Select(c => c.GetAttribute("data-status")).Should().Equal(nameof(BirkNext.Ui.CheckState.NotRun), nameof(BirkNext.Ui.CheckState.Passed));
        cut.Find("[data-testid=ir-plan-open]").GetAttribute("href").Should().StartWith(TechnicalTestingPresentation.PlanRoute + "?draft=");
        _plansSnapshot.Should().Be(SnapshotId, "the reviewed Terraform snapshot seeds the plan when the project's own import has none");
    }

    [Fact]
    public void Without_infrastructure_code_the_page_says_so_and_where_to_go()
    {
        _review = new InfraReviewResult { State = InfraReviewStates.NoTerraform, StateReason = "The source has no infrastructure code for a test environment.", SnapshotId = SnapshotId };
        var cut = Page();
        cut.Find("[data-testid=ir-state]").GetAttribute("data-state").Should().Be(InfraReviewStates.NoTerraform);
        cut.Find("[data-testid=ir-state]").TextContent.Should().Contain(InfrastructureReviewPresentation.NoCodeTitle).And.NotContain("TT02");
        ToolReadinessAssert.State(cut, "ir-readiness-card").Should().Be("NotReady");
    }

    [Fact]
    public void Hidden_in_Feature_Visibility_shows_only_the_reason_and_the_settings_link()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { InfrastructureReview = false });
        var cut = Page();
        cut.Find("[data-testid=ir-hidden]").TextContent.Should().Contain("Feature Visibility");
        cut.Find("[data-testid=ir-hidden-settings]").GetAttribute("href").Should().Be(InfrastructureReviewPresentation.FeatureVisibilityHref);
        cut.FindAll("[data-testid=ir-extras]").Should().BeEmpty("a hidden feature shows nothing else");
        cut.FindAll("[data-testid=ir-readiness-card]").Should().BeEmpty();
        _api.Verify(a => a.ReviewAsync(It.IsAny<InfraReviewRequest>(), It.IsAny<CancellationToken>()), Times.Never, "nothing is read for a hidden page");
    }

    [Theory]
    [InlineData(InfrastructureReviewPresentation.ChecksView)]
    [InlineData(InfrastructureReviewPresentation.EnvironmentsView)]
    [InlineData(InfrastructureReviewPresentation.TestplanView)]
    public void The_page_uses_kit_components_only(string view)
    {
        var cut = Page(view);
        cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Contains("ui-btn") || b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("table").Should().BeEmpty("rows are kit CheckRows and cards, which wrap on a phone");
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon") || s.ClassList.Contains("ui-diagram-svg"), "icons and the kit Diagram only");
        // The kit Diagram's own edge tooltips («A → B») are the kit's, not the page's.
        var markup = System.Text.RegularExpressions.Regex.Replace(cut.Markup, @"<svg class=""ui-diagram-svg"".*?</svg>", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        markup.EnumerateRunes().Where(r => r.Value is (>= 0x2190 and <= 0x21FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x1F300 and <= 0x1FAFF))
            .Should().BeEmpty("no Unicode arrows, triangles or emoji");
    }
}
