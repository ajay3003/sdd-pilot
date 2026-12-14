using BirkNext.InfrastructureReview;
using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14: Infrastructure Review (Verktøy). Overview, Environments, Checks and Testplan; one readiness pill and card that agree and are never
/// greener than the checks; every finding with file:line, what it means and what to do; only QA/test Target Environments are sent (production
/// never leaves the browser); the link to Source Analysis › Infrastructure; kit components only; hidden in Feature Visibility = a notice only.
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

    private static InfraFinding F(InfraCheck check, string id, InfraOutcome outcome, string state, string title, string? configured = null, params string[] declared) => new()
    {
        Id = id, Check = check, Environments = ["QA"], Subject = title, Outcome = outcome, State = state, Title = title,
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
            F(InfraCheck.Addresses, "address:shop-qa:frontend", InfraOutcome.Ok, "Matches", "Shop QA frontend address", "https://shop-qa.example.test", "https://shop-qa.example.test"),
            F(InfraCheck.Addresses, "address:shop-qa:api", InfraOutcome.Attention, "Differs", "Shop QA API address", "https://wrong-api.example.test", "https://app-shop-api-qa.azurewebsites.net"),
            F(InfraCheck.Health, "health:api", InfraOutcome.Limit, InfrastructureReviewNames.NotStated, "app-shop-api-qa: no health probe"),
            F(InfraCheck.Secrets, "secret:qa:db_password", InfraOutcome.Attention, "Plain value", "db_password is written as a plain value"),
        ],
        ProductionHidden = 5, HiddenEnvironments = 1,
        Limitations = ["Declared in Terraform is not deployed: BirkNext contacts nothing."],
    };

    public InfrastructureReviewPageTests()
    {
        _api.Setup(a => a.SourcesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new InfraReviewSources(true, [new(SnapshotId, "shop.zip", DateTimeOffset.Parse("2026-12-14T08:00:00Z"), "shop", true)], SnapshotId));
        _api.Setup(a => a.ReviewAsync(It.IsAny<InfraReviewRequest>(), It.IsAny<CancellationToken>()))
            .Callback<InfraReviewRequest, CancellationToken>((r, _) => _sent = r).ReturnsAsync(() => (_review, (string?)null));
        _api.Setup(a => a.TestplansAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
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
    public void The_overview_has_one_readiness_that_is_never_greener_than_the_checks_and_links_to_Source_Analysis()
    {
        var cut = Page();
        cut.Find("h1").TextContent.Should().Contain("Infrastructure Review");
        ToolReadinessAssert.PillAndCardAgree(cut, "ir-readiness-pill", "ir-readiness-card");
        ToolReadinessAssert.State(cut, "ir-readiness-card").Should().NotBe("Ready", "a Differs address and a limit make it Ready with limits — never greener than the details");
        cut.Find("[data-testid=ir-how-to-read]").HasAttribute("open").Should().BeFalse("«How to read this page» starts collapsed");
        cut.Find("[data-testid=ir-source-link]").GetAttribute("href").Should().Be("/source-analysis?area=quality-evidence&view=infrastructure");
        cut.FindAll("[data-testid=ir-check-summary]").Should().HaveCount(7, "one row per check");
        cut.Find("[data-testid=ir-check-summary][data-check=Addresses]").GetAttribute("data-status").Should().Be(nameof(BirkNext.Ui.CheckState.Warning), "one Differs row makes the check need attention");
        cut.Find("[data-testid=ir-check-summary][data-check=Health]").GetAttribute("data-status").Should().Be(nameof(BirkNext.Ui.CheckState.NotRun), "«Not stated» is a limit, never a pass");
        cut.Find("[data-testid=ir-hidden-envs]").TextContent.Should().Contain("Production and unknown environments are not shown");
    }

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
    public void Checks_show_each_finding_with_file_line_what_it_means_and_what_to_do()
    {
        var cut = Page(InfrastructureReviewPresentation.ChecksView);
        var differs = cut.Find("[data-testid=ir-finding][data-id='address:shop-qa:api']");
        differs.GetAttribute("data-state").Should().Be("Differs");
        differs.TextContent.Should().Contain("https://wrong-api.example.test").And.Contain("https://app-shop-api-qa.azurewebsites.net")
            .And.Contain("explained.").And.Contain("What to do:");
        differs.QuerySelector("[data-ui-source-ref]")!.GetAttribute("data-source-ref").Should().Be("infra/main.tf:12", "every finding shows the file and line it was read from");
        var limit = cut.Find("[data-testid=ir-finding][data-id='health:api']");
        limit.QuerySelector(".ui-check-row-status [title]")!.GetAttribute("title").Should().Be(InfrastructureReviewNames.NotStatedTooltip);
        cut.FindAll("[data-testid=ir-finding]").Select(r => r.GetAttribute("data-outcome")).First().Should().Be(nameof(InfraOutcome.Attention), "attention rows come first");
    }

    [Fact]
    public void Environments_show_QA_and_TT02_with_their_Target_Environment()
    {
        var cut = Page(InfrastructureReviewPresentation.EnvironmentsView);
        cut.FindAll("[data-testid=ir-env]").Select(e => e.GetAttribute("data-env")).Should().Equal("QA", "TT02");
        cut.Find("[data-testid=ir-env][data-env=QA] [data-testid=ir-env-targets]").TextContent.Should().Contain("Shop QA");
        cut.Find("[data-testid=ir-env][data-env=TT02]").TextContent.Should().Contain("No Target Environment");
        cut.Markup.Should().NotContain("Shop PROD").And.NotContain("shop-prod");
    }

    [Fact]
    public void The_testplan_lists_the_seeded_smoke_test_with_its_recorded_results()
    {
        var cut = Page(InfrastructureReviewPresentation.TestplanView);
        var plan = cut.Find("[data-testid=ir-plan]");
        plan.TextContent.Should().Contain(InfrastructureReviewNames.SmokePlanName).And.Contain("Fra BirkNext");
        cut.FindAll("[data-testid=ir-plan-case]").Select(c => c.GetAttribute("data-status")).Should().Equal(nameof(BirkNext.Ui.CheckState.NotRun), nameof(BirkNext.Ui.CheckState.Passed));
        cut.Find("[data-testid=ir-plan-open]").GetAttribute("href").Should().StartWith(TechnicalTestingPresentation.PlanRoute + "?draft=");
    }

    [Fact]
    public void Without_Terraform_the_page_says_so_and_where_to_go()
    {
        _review = new InfraReviewResult { State = InfraReviewStates.NoTerraform, StateReason = "The source has no Terraform for QA or a test environment.", SnapshotId = SnapshotId };
        var cut = Page();
        cut.Find("[data-testid=ir-state]").GetAttribute("data-state").Should().Be(InfraReviewStates.NoTerraform);
        ToolReadinessAssert.State(cut, "ir-readiness-card").Should().Be("NotReady");
    }

    [Fact]
    public void Hidden_in_Feature_Visibility_shows_only_the_reason_and_the_settings_link()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { InfrastructureReview = false });
        var cut = Page();
        cut.Find("[data-testid=ir-hidden]").TextContent.Should().Contain("Feature Visibility");
        cut.Find("[data-testid=ir-hidden-settings]").GetAttribute("href").Should().Be(InfrastructureReviewPresentation.FeatureVisibilityHref);
        cut.FindAll("[data-testid=ir-views]").Should().BeEmpty("a hidden feature shows nothing else");
        cut.FindAll("[data-testid=ir-readiness-card]").Should().BeEmpty();
        _api.Verify(a => a.ReviewAsync(It.IsAny<InfraReviewRequest>(), It.IsAny<CancellationToken>()), Times.Never, "nothing is read for a hidden page");
    }

    [Theory]
    [InlineData(InfrastructureReviewPresentation.OverviewView)]
    [InlineData(InfrastructureReviewPresentation.EnvironmentsView)]
    [InlineData(InfrastructureReviewPresentation.ChecksView)]
    [InlineData(InfrastructureReviewPresentation.TestplanView)]
    public void The_page_uses_kit_components_only(string view)
    {
        var cut = Page(view);
        cut.FindAll("select").Should().OnlyContain(s => s.ClassList.Contains("ui-select"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Contains("ui-btn") || b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("table").Should().BeEmpty("rows are kit CheckRows and FactRows, which wrap on a phone");
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon"));
        cut.Markup.EnumerateRunes().Where(r => r.Value is (>= 0x2190 and <= 0x21FF) or (>= 0x25A0 and <= 0x25FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x1F300 and <= 0x1FAFF))
            .Should().BeEmpty("no Unicode arrows, triangles or emoji");
    }
}
