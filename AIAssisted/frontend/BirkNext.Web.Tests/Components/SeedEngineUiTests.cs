using BirkNext.Seeding;
using BirkNext.Ui;
using BirkNext.Web.Components.Seeding;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-09 (user: «We should have shared seed engine»; «Make sure those have seed icon etc.. logic + actions allowed should be same»).</summary>
public sealed class SeedEngineUiTests : BunitContext
{
    private static SeedSet Set(string source = SeedSources.IntegrationCatalog, string key = "m2lb-dev-eventhub", int? missing = 1, int? edited = 2) =>
        new(source, key, "M2LB Development setup", "Connected systems", "Seeded when you apply the M2LB DEV template", SeedScopeKind.Environment, "/x",
            "Platforms and integrations you added are kept.") { Items = 4, Missing = missing, Edited = edited, TriggerNorwegian = "Lagt inn når malen brukes" };

    [Fact]
    public void The_seed_panel_shows_the_mark_the_state_and_the_same_two_actions_with_tooltips()
    {
        var restored = 0;
        var cut = Render<SeedSetPanel>(p => p.Add(x => x.Trigger, "Seeded when M2LB is imported").Add(x => x.Items, 6).Add(x => x.Missing, 1).Add(x => x.Edited, 2)
            .Add(x => x.KeptOnReset, "Rows you added are kept.").Add(x => x.OnRestoreMissing, () => restored++));

        cut.Find("[data-testid=seed-mark]").ClassList.Should().Contain("ui-seed-tag");
        cut.Find("[data-testid=seed-mark]").TextContent.Should().Contain("Seeded when M2LB is imported");
        cut.Find("[data-testid=seed-state]").TextContent.Should().Be("1 of 6 missing · 2 edited by you");
        cut.Find("[data-testid=seed-restore]").TextContent.Trim().Should().Be("Restore missing (1)", "the number missing is on the button");
        cut.Find("[data-testid=seed-restore]").GetAttribute("title").Should().Contain("Never changes anything you edited");
        cut.Find("[data-testid=seed-reset]").TextContent.Trim().Should().Be("Reset to default…");
        cut.Find("[data-testid=seed-reset]").GetAttribute("title").Should().Contain("Overwrites your edits").And.Contain("Rows you added are kept.");
        cut.Find("[data-testid=seed-restore]").Click();
        restored.Should().Be(1);
    }

    [Fact]
    public void The_seed_panel_speaks_Norwegian_on_Manual_Testing_and_Skolenaervaer_pages()
    {
        var cut = Render<SeedSetPanel>(p => p.Add(x => x.Norwegian, true).Add(x => x.Items, 3).Add(x => x.Missing, 0));

        cut.Find("[data-testid=seed-mark]").TextContent.Should().Contain("Fra BirkNext");
        cut.Find("[data-testid=seed-state]").TextContent.Should().Be("Alt er på plass (3)");
        cut.FindAll("[data-testid=seed-restore]").Should().BeEmpty("nothing is missing, so only the reset is offered (2026-12-11: two buttons looked like one job)");
        cut.Find("[data-testid=seed-reset]").TextContent.Trim().Should().Be(SeedSetPanel.ResetLabelNo);
        cut.Find("[data-testid=seed-reset]").ParentElement!.GetAttribute("title").Should().Contain("Overskriver endringene dine", "the tooltip also shows while the button is disabled");
    }

    [Fact]
    public void Seed_actions_load_their_set_ask_before_a_reset_and_do_nothing_when_the_answer_is_no()
    {
        var api = new Mock<ISeedsApiService>();
        api.Setup(a => a.SetsAsync(It.IsAny<SeedScope>(), It.IsAny<CancellationToken>())).ReturnsAsync([Set(), Set(SeedSources.TestData, "kode67")]);
        var confirm = new Mock<BirkNext.Ui.IConfirmService>();
        confirm.Setup(c => c.AskAsync(It.IsAny<BirkNext.Ui.ConfirmOptions>())).ReturnsAsync(false);
        Services.AddSingleton(api.Object);
        Services.AddSingleton(confirm.Object);

        var cut = Render<SeedActions>(p => p.Add(x => x.Source, SeedSources.IntegrationCatalog).Add(x => x.Scope, new SeedScope(EnvironmentId: "dev-1")).Add(x => x.TestId, "ip-seed"));

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=ip-seed-set]").Should().ContainSingle("only this source's set"));
        cut.Find("[data-testid=ip-seed-reset]").Click();
        confirm.Verify(c => c.AskAsync(It.Is<BirkNext.Ui.ConfirmOptions>(o => o.Title.Contains("M2LB Development setup") && o.Danger)));
        api.Verify(a => a.RunAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SeedAction>(), It.IsAny<SeedScope>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Seed_actions_on_a_Norwegian_page_use_the_Norwegian_trigger_and_message()
    {
        var api = new Mock<ISeedsApiService>();
        api.Setup(a => a.SetsAsync(It.IsAny<SeedScope>(), It.IsAny<CancellationToken>())).ReturnsAsync([Set(SeedSources.SkoleNaervaerSetup, "skolenaervaer-default-setup")]);
        api.Setup(a => a.RunAsync(SeedSources.SkoleNaervaerSetup, "skolenaervaer-default-setup", SeedAction.RestoreMissing, It.IsAny<SeedScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new SeedActionResult(SeedSources.SkoleNaervaerSetup, "skolenaervaer-default-setup", SeedAction.RestoreMissing, 2, "2 values added back."), (string?)null));
        Services.AddSingleton(api.Object);

        var cut = Render<SeedActions>(p => p.Add(x => x.Source, SeedSources.SkoleNaervaerSetup).Add(x => x.Norwegian, true).Add(x => x.TestId, "snt-seed"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=snt-seed-mark]").TextContent.Should().Contain("Lagt inn når malen brukes"));
        cut.Find("[data-testid=snt-seed-restore]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=snt-seed-message]").TextContent.Should().Be("2 lagt tilbake fra BirkNext."));
    }

    [Fact]
    public void System_settings_seeded_content_lists_every_set_by_area_for_the_open_project_and_active_environment()
    {
        var api = new Mock<ISeedsApiService>();
        SeedScope? asked = null;
        api.Setup(a => a.SetsAsync(It.IsAny<SeedScope>(), It.IsAny<CancellationToken>())).Callback((SeedScope s, CancellationToken _) => asked = s)
            .ReturnsAsync([Set(), Set(SeedSources.TestData, "kode67") with { Area = "Test Data" }]);
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(s => s.ActiveProfile).Returns(new FrontendAnalysisProfile { Id = "dev-1", Name = "M2LB DEV", EnvironmentType = FrontendEnvironmentType.Development });
        Services.AddSingleton(api.Object);
        Services.AddSingleton(settings.Object);
        Services.AddSingleton(WorkspaceSnapshots.Projection(WorkspaceSnapshots.Loaded("Imported", "m2lb", "M2LB")).Object);

        var cut = Render<SeededContentCard>();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=seeded-content-row]").Should().HaveCount(2));
        cut.FindAll("[data-testid=seeded-content-area]").Select(a => a.TextContent).Should().Equal("Connected systems", "Test Data");
        cut.Find("[data-testid=seeded-content-rule]").TextContent.Should().Contain("a delete stays").And.Contain("what you added is kept");
        cut.Find("[data-testid=seeded-content-guide]").GetAttribute("href").Should().Be("/user-guide#seeding");
        asked.Should().Be(new SeedScope("m2lb", "dev-1", "Development"));
        cut.FindAll("[data-testid=seeded-content-restore]").Should().HaveCount(2);
        cut.FindAll("[data-testid=seeded-content-reset]").Should().HaveCount(2);
    }

    /// <summary>2026-12-09 (one seeding rule: an application's seed applies when its import is recognised): the layout asks the seed engine
    /// to apply the open project's seeds once per project and Target Environment, and again when either changes.</summary>
    [Fact]
    public void The_layout_applies_the_open_projects_seeds_once_per_project_and_environment()
    {
        var api = new Mock<ISeedsApiService>();
        var scopes = new List<SeedScope>();
        api.Setup(a => a.EnsureAsync(It.IsAny<SeedScope>(), It.IsAny<CancellationToken>()))
            .Callback<SeedScope, CancellationToken>((scope, _) => scopes.Add(scope)).ReturnsAsync(new Dictionary<string, int>());
        var projection = new Mock<ICurrentWorkspaceProjection>();
        projection.Setup(p => p.GetAsync()).ReturnsAsync(WorkspaceSnapshots.AllRoles(project: "m2lb"));
        var environments = new Mock<IFrontendAnalysisSettingsService>();
        environments.SetupGet(e => e.ActiveProfile).Returns(new FrontendAnalysisProfile { Id = "dev-1", Name = "DEV", EnvironmentType = FrontendEnvironmentType.Development });
        Services.AddSingleton(api.Object);
        Services.AddSingleton(projection.Object);
        Services.AddSingleton(environments.Object);

        Render<SeedOnRecognition>();
        projection.Raise(p => p.Changed += null);
        environments.SetupGet(e => e.ActiveProfile).Returns(new FrontendAnalysisProfile { Id = "qa-1", Name = "QA", EnvironmentType = FrontendEnvironmentType.QA });
        environments.Raise(e => e.Changed += null);

        scopes.Should().Equal(new SeedScope("m2lb", "dev-1", "Development"), new SeedScope("m2lb", "qa-1", "QA"));
    }
}
