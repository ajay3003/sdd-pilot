using System.Text.Json;
using BirkNext.PipelineReview;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-11 Pipeline Review overhaul (user, QA selected: «why dev in qa environment ??», «use AQR as example», «Remember to add tooltips»):
/// the page leads with the selected Target Environment — QA first, DEV only as the collapsed previous stage, findings filtered to QA with a
/// «Show all environments» way out — one compact header with tooltips, and Testplans rows without empty «Why» boxes.
/// </summary>
public sealed class PipelineReviewEnvironmentFocusTests : BunitContext
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static PipelineReviewResult Shop() => JsonSerializer.Deserialize<PipelineReviewResult>(
        File.ReadAllText(Path.GetFullPath(Path.Combine(TestPaths.SourceDirectory, "Pages", "Fixtures", "pipeline-review-shop.json"))), Json)!;

    private static readonly Guid SnapshotId = Guid.Parse("5a0b0000-0000-0000-0000-000000000011");
    private readonly Mock<IPipelineReviewApiService> _api = new();
    private readonly PipelineReviewResult _review = Shop();

    private void Setup(FrontendEnvironmentType type, string name = "Shop")
    {
        var sources = new PipelineReviewSourceList(true, [new(SnapshotId, "shop.zip", "abc", DateTimeOffset.Parse("2026-10-02T10:00:00Z"), 2, 4, 4, "shop")], SnapshotId);
        _api.Setup(a => a.SourcesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(sources);
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => (_review, (string?)null));
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new FrontendAnalysisContext
            { ActiveProfile = new FrontendAnalysisProfile { Id = "shop", Name = name, EnvironmentType = type } });
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(context.Object);
        Services.AddSingleton(Mock.Of<IReportExportService>());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<BirkNext.Web.Pages.PipelineReview> Page(FrontendEnvironmentType type, string name = "Shop")
    {
        Setup(type, name);
        var page = Render<BirkNext.Web.Pages.PipelineReview>();
        page.WaitForAssertion(() => page.Find("[data-testid=pr-summary-cards]"));
        return page;
    }

    [Fact]
    public void Qa_selected_leads_with_qa_and_shows_dev_only_as_the_collapsed_previous_stage()
    {
        var page = Page(FrontendEnvironmentType.QA);

        page.Find("[data-testid=pr-environment]").TextContent.Trim().Should().Be("QA");
        var focus = page.Find("[data-testid=pr-env-focus]");
        focus.GetAttribute("data-present").Should().Be("true");
        focus.TextContent.Should().Contain("deploys to DEV and then QA").And.Contain("your selected environment");

        // The QA validation card comes first and is marked as the user's.
        var cards = page.FindAll("[data-testid=pr-validation-card]");
        cards[0].GetAttribute("data-environment").Should().Be("QA");
        cards[0].TextContent.Should().Contain("Your environment");

        // DEV deployment only inside the closed «Comes from: DEV (previous stage)».
        var before = page.Find("[data-testid=pr-path-before]");
        before.HasAttribute("open").Should().BeFalse();
        before.QuerySelector("summary")!.TextContent.Should().Contain("Comes from: DEV (previous stage)");
        before.TextContent.Should().Contain("DEV deployment");
        var visible = page.FindAll("[data-testid=pr-release-step] strong").Where(s => s.Closest("[data-testid=pr-path-before]") is null && s.Closest("[data-testid=pr-path-after]") is null)
            .Select(s => s.TextContent).ToList();
        visible.Should().Contain(s => s.Contains("QA deployment")).And.NotContain(s => s.Contains("DEV deployment"));
        page.Find("[data-testid=pr-path-after]").QuerySelector("summary")!.TextContent.Should().Contain("Goes to: PROD");
    }

    [Fact]
    public void Findings_filter_defaults_to_the_selected_environment_with_a_way_to_show_all()
    {
        var page = Page(FrontendEnvironmentType.QA);
        page.Find("[data-testid=pr-tabs] [data-key=gaps]").Click();

        page.Find("[data-testid=pr-gap-environment]").GetAttribute("value").Should().Be("QA");
        page.Find("[data-testid=pr-gaps-filtered]").TextContent.Should().Contain($"of {_review.Findings.Count} findings");
        page.FindAll("[data-testid=pr-gap-group]").Should().OnlyContain(g => g.TextContent.Contains("QA"));

        page.Find("[data-testid=pr-gap-show-all]").Click();
        page.Find("[data-testid=pr-gap-environment]").GetAttribute("value").Should().BeEmpty();
        page.FindAll("[data-testid=pr-gaps-filtered]").Should().BeEmpty();
        page.Find("[data-testid=pr-gap-show-focus]").TextContent.Should().Contain("Only QA");
    }

    [Fact]
    public void Overview_top_findings_follow_the_environment_until_show_all()
    {
        var page = Page(FrontendEnvironmentType.QA);
        page.FindAll("[data-testid=pr-top-group]").Should().NotContain(g => g.TextContent.Contains("PROD"), "only QA and stage-free findings lead");
        page.Find("[data-testid=pr-top-show-all]").Click();
        page.Find("[data-testid=pr-top-show-focus]").TextContent.Should().Contain("Only QA");
        page.FindAll("[data-testid=pr-top-show-all]").Should().BeEmpty();
    }

    [Fact]
    public void An_environment_the_pipelines_never_deploy_to_is_said_plainly()
    {
        var page = Page(FrontendEnvironmentType.RC);
        var focus = page.Find("[data-testid=pr-env-focus]");
        focus.GetAttribute("data-present").Should().Be("false");
        focus.TextContent.Should().Contain("has no deployment to RC");
        page.FindAll("[data-testid=pr-path-before]").Should().BeEmpty();
        page.FindAll("[data-testid=pr-release-step] strong").Select(s => s.TextContent).Should().Contain(s => s.Contains("DEV deployment"));
    }

    [Fact]
    public void Local_profile_keeps_every_stage_visible_and_unfiltered()
    {
        var page = Page(FrontendEnvironmentType.Local);
        page.FindAll("[data-testid=pr-environment]").Should().BeEmpty();
        page.FindAll("[data-testid=pr-env-focus]").Should().BeEmpty();
        page.FindAll("[data-testid=pr-path-before]").Should().BeEmpty();
        page.Find("[data-testid=pr-validation-card]").GetAttribute("data-environment").Should().Be("DEV");
    }

    [Fact]
    public void Header_is_one_compact_card_with_tabs_and_the_long_text_behind_about()
    {
        var page = Page(FrontendEnvironmentType.QA);
        page.FindAll("[data-testid=pr-boundary]").Should().ContainSingle();
        page.Find("[data-testid=pr-about]").HasAttribute("open").Should().BeFalse();
        page.Find("[data-testid=pr-about]").TextContent.Should().Contain("does not mean the pipelines passed");
        page.Find("select[data-testid=pr-snapshot]").Should().NotBeNull("the snapshot picker is the kit Select");
        page.FindAll("[data-testid=pr-tabs] [data-key]").Select(t => t.GetAttribute("data-key"))
            .Should().Equal("overview", "flow", "gaps", "tests", "security", "environments", "dependencies", "changes");
        page.Find("[data-testid=pr-page-views]").Should().NotBeNull();
    }

    [Fact]
    public void Key_tooltips_explain_tags_tiles_and_disabled_buttons()
    {
        var page = Page(FrontendEnvironmentType.QA);
        page.Find("[data-testid=pr-environment]").GetAttribute("title").Should().Contain("selected Target Environment");
        page.FindAll("[data-testid=pr-summary-card]").Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.GetAttribute("title")));
        page.Find("[data-key=findings]").GetAttribute("title").Should().Contain("not pipeline failures");
        page.Find("[data-testid=pr-validation-card] div[title*=\"Test-gated\"], [data-testid=pr-validation-card] div[title*=\"only run after tests\"]")
            .Should().NotBeNull();
        page.FindAll("[data-testid=pr-release-step] .ui-tag").Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.GetAttribute("title")));
        page.Find("[data-testid=pr-probe-run]").GetAttribute("title").Should().Be("Enter a repository path first");
        page.FindAll("[data-testid=pr-top-group] span[title]").Should().NotBeEmpty("severity tags say what the severity means");
    }

    [Fact]
    public void Testplan_rows_have_no_empty_why_and_the_now_tag_says_what_it_means()
    {
        var api = new Mock<IPipelineReviewApiService>();
        var snapshot = Guid.NewGuid();
        var plan = new PipelineReviewCheckedPlanView(Guid.NewGuid(), "Plan", "seed", false, "Technical",
        [
            new("c1", "SEC-01", "Short reason", ["Image scan before push"], []) { Now = new(ReviewCaseVerdictKind.Passed, "Configured in shop.zip.", []) },
            new("c2", "SEC-02", "Empty reason", ["Code scan"], []) { Now = new(ReviewCaseVerdictKind.NotChecked, "", []) },
            new("c3", "SEC-03", "Long reason", ["Code scan"], []) { Now = new(ReviewCaseVerdictKind.Failed, new string('x', 400), []) },
        ]);
        api.Setup(a => a.TestplansAsync("qa", snapshot, "m2lb", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new PipelineReviewCheckedView([plan], snapshot, "shop.zip", []), null));
        Services.AddSingleton(api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = Render<PipelineReviewTestplansPanel>(p => p.Add(x => x.EnvironmentId, "qa").Add(x => x.SnapshotId, snapshot).Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=prt-case]").Should().HaveCount(3));
        var cases = cut.FindAll("[data-testid=prt-case]");

        cases[1].QuerySelector("[data-testid=prt-case-now]").Should().BeNull("an empty reason renders no Why box");
        cut.FindAll(".prt-why").Should().ContainSingle().Which.TextContent.Should().Contain(new string('x', 400));
        cases[1].QuerySelector(".prt-now-tag")!.GetAttribute("title").Should().StartWith("Nothing to judge");
        cases[2].QuerySelector(".prt-now-tag")!.GetAttribute("title").Should().StartWith("Fails");
        cut.Find("[data-testid=prt-search]").GetAttribute("type").Should().Be("search");
    }
}
