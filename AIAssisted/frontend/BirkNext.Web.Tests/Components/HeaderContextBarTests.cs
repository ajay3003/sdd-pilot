using BirkNext.Ui;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using BirkNext.Web.Services.ProjectImport;
using BirkNext.Web.Tests.Pages;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using FrontendAnalysisSettings = BirkNext.Web.Models.FrontendAnalysisSettings;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-15 (user: «Testmiljø as a badge … in the header, common for all pages»): the header context bar changes the SAME state the pages read
/// (the current project, the active Target Environment), offers only the project's own non-production environments, and an environment switch
/// re-creates the page exactly once and saves once.
/// </summary>
public sealed class HeaderContextBarTests : BunitContext
{
    private readonly WorkspaceArtifactRepository _repository = new();
    private readonly Mock<IWorkspaceAutoSaveService> _autoSave = new();
    private readonly FrontendAnalysisSettings _settings = new();
    private readonly Mock<IFrontendAnalysisSettingsService> _environments = new();
    private int _saves;

    public HeaderContextBarTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
        var samples = new MockSampleProjectDocumentResolver { Repository = _repository };
        _autoSave.Setup(a => a.SaveNowAsync()).ReturnsAsync(true);
        Services.AddSingleton(_repository);
        Services.AddSingleton(_autoSave.Object);
        Services.AddSingleton<IArtifactExplorerContext>(new ArtifactExplorerContext(_repository, samples, samples));
        Services.AddSingleton(new ProjectImportActivation(_repository));
        Services.AddSingleton<ProjectSelection>();
        Services.AddSingleton(new UnsavedWorkGuard());
        Services.AddSingleton(new ContextBarRequests());
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);

        _environments.SetupGet(e => e.Settings).Returns(_settings);
        _environments.SetupGet(e => e.IsLoaded).Returns(true);
        _environments.SetupGet(e => e.ActiveProfile).Returns(() => _settings.Profiles.FirstOrDefault(p => p.Id == _settings.ActiveProfileId));
        _environments.Setup(e => e.SelectActiveProfile(It.IsAny<string>())).Callback<string>(id => _settings.ActiveProfileId = id);
        _environments.Setup(e => e.SaveAsync(It.IsAny<Microsoft.JSInterop.IJSRuntime>())).Callback(() => _saves++).Returns(Task.CompletedTask);
        Services.AddSingleton(_environments.Object);

        _repository.SddLifecycle.Applications.Add(new SddApplicationContext { Id = "app-m2lb", Name = "M2LB" });
        _repository.SddLifecycle.ProjectImports.Add(new SddProjectImportRecord { ImportId = "import-m2lb", ProjectName = "M2LB", ArchiveFileName = "M2LB.zip", ApplicationId = "app-m2lb" });
        _repository.SddLifecycle.Applications.Add(new SddApplicationContext { Id = "app-other", Name = "Other" });
        _repository.SddLifecycle.ProjectImports.Add(new SddProjectImportRecord { ImportId = "import-other", ProjectName = "Other", ArchiveFileName = "Other.zip", ApplicationId = "app-other" });
        _repository.SddLifecycle.CurrentApplicationId = "app-m2lb";
        _repository.SddLifecycle.CurrentProjectImportId = "import-m2lb";

        _settings.Profiles.Add(Profile("local", "Local", FrontendEnvironmentType.Local, "M2LB"));
        _settings.Profiles.Add(Profile("qa", "QA", FrontendEnvironmentType.QA, "M2LB"));
        _settings.Profiles.Add(Profile("prod", "Production", FrontendEnvironmentType.Production, "M2LB"));
        _settings.Profiles.Add(Profile("rc", "RC", FrontendEnvironmentType.RC, "M2LB"));
        _settings.Profiles.Add(Profile("custom", "Ukjent", FrontendEnvironmentType.Custom, "M2LB"));
        _settings.Profiles.Add(Profile("other-qa", "Other QA", FrontendEnvironmentType.QA, "Other"));
        _settings.Profiles.Add(Profile("dev-no-url", "Development", FrontendEnvironmentType.Development, "M2LB", url: null));
        _settings.ActiveProfileId = "local";
    }

    private static FrontendAnalysisProfile Profile(string id, string name, FrontendEnvironmentType type, string application, string? url = "https://example.test") => new()
    {
        Id = id, Name = name, EnvironmentType = type, TargetUrl = url,
        TargetApplication = new TargetApplicationIdentity { Name = application },
    };

    private IRenderedComponent<HeaderContextBar> Bar(Action? switched = null, string route = "technical-testing")
    {
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateTo(route);
        return Render<HeaderContextBar>(p => p.Add(x => x.OnEnvironmentSwitched, () => switched?.Invoke()));
    }

    [Fact]
    public void The_bar_shows_the_current_project_and_the_active_environment_as_menus()
    {
        var cut = Bar();
        cut.Find("[data-testid=context-bar-project-trigger]").TextContent.Should().Contain("Prosjekt: M2LB");
        cut.Find("[data-testid=context-bar-environment-trigger]").TextContent.Should().Contain("Testmiljø: Local");
        cut.Find("[data-testid=context-bar-environment-trigger]").GetAttribute("title").Should().Be("Testene og forslagene på alle sider bruker dette miljøet");
        cut.FindAll("[data-testid=context-bar-project-option]").Select(o => o.TextContent.Trim()).Should().Equal("M2LB", "Other");
        cut.Find("[data-testid=context-bar-project-manage]").TextContent.Should().Contain("Importer eller administrer prosjekter");
    }

    [Fact]
    public void Only_the_projects_own_non_production_environments_are_offered_never_production_or_unknown()
    {
        var keys = Bar().FindAll("[data-testid=context-bar-environment-option]").Select(o => o.GetAttribute("data-key")).ToList();
        keys.Should().Equal("local", "dev-no-url", "qa");
        keys.Should().NotContain(["prod", "rc", "custom", "other-qa"]);
        var dev = Bar().Find("[data-testid=context-bar-environment-option][data-key=dev-no-url]");
        dev.GetAttribute("aria-disabled").Should().Be("true");
        dev.GetAttribute("title").Should().Be("Mangler frontend-adresse i Target Environments", "a disabled option says why");
    }

    [Fact]
    public void An_active_production_environment_is_never_shown_and_reads_as_not_chosen()
    {
        _settings.ActiveProfileId = "prod";
        var cut = Bar();
        var trigger = cut.Find("[data-testid=context-bar-environment-trigger]");
        trigger.TextContent.Should().Contain("Testmiljø: ikke valgt").And.NotContain("Production");
        cut.Find("[data-testid=context-bar-environment]").ClassList.Should().Contain("is-attention");
    }

    [Fact]
    public void Choosing_an_environment_updates_the_active_one_saves_once_and_recreates_the_page_once()
    {
        var recreated = 0;
        var cut = Bar(() => recreated++);
        cut.Find("[data-testid=context-bar-environment-trigger]").Click();
        cut.Find("[data-testid=context-bar-environment-option][data-key=qa]").Click();

        cut.WaitForAssertion(() => _settings.ActiveProfileId.Should().Be("qa"));
        _environments.Verify(e => e.SelectActiveProfile("qa"), Times.Once);
        _saves.Should().Be(1);
        recreated.Should().Be(1, "exactly one reload per change");
        cut.Find("[data-testid=context-bar-environment-trigger]").TextContent.Should().Contain("Testmiljø: QA");
    }

    [Fact]
    public void Choosing_the_current_or_a_disabled_environment_changes_nothing()
    {
        var recreated = 0;
        var cut = Bar(() => recreated++);
        cut.Find("[data-testid=context-bar-environment-trigger]").Click();
        cut.Find("[data-testid=context-bar-environment-option][data-key=local]").Click();
        cut.Find("[data-testid=context-bar-environment-trigger]").Click();
        cut.Find("[data-testid=context-bar-environment-option][data-key=dev-no-url]").Click();
        _saves.Should().Be(0);
        recreated.Should().Be(0);
        _settings.ActiveProfileId.Should().Be("local");
    }

    [Fact]
    public void A_failed_save_restores_the_previous_environment_and_says_so()
    {
        _environments.Setup(e => e.SaveAsync(It.IsAny<Microsoft.JSInterop.IJSRuntime>())).ThrowsAsync(new InvalidOperationException("storage"));
        var cut = Bar();
        cut.Find("[data-testid=context-bar-environment-trigger]").Click();
        cut.Find("[data-testid=context-bar-environment-option][data-key=qa]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=context-bar-status]").TextContent.Should().Contain("kunne ikke lagres"));
        _settings.ActiveProfileId.Should().Be("local");
    }

    [Fact]
    public void Choosing_a_project_switches_the_current_project_through_the_shared_selection()
    {
        var switched = 0;
        Services.GetRequiredService<ProjectSelection>().Switched += () => switched++;
        var cut = Bar();
        cut.Find("[data-testid=context-bar-project-trigger]").Click();
        cut.FindAll("[data-testid=context-bar-project-option]").Single(o => o.TextContent.Trim() == "Other").Click();
        cut.WaitForAssertion(() => _repository.SddLifecycle.CurrentApplicationId.Should().Be("app-other"));
        switched.Should().Be(1, "the layout re-creates the page once per switch");
        _autoSave.Verify(a => a.SaveNowAsync(), Times.Once);
    }

    [Theory]
    [InlineData("technical-testing", true, false)]
    [InlineData("manual-testing/plans", true, false)]
    [InlineData("headless-e2e", true, false)]
    [InlineData("dependency-review", false, false)]
    [InlineData("admin/system-settings?section=target-environments", false, true)]
    [InlineData("user-guide#prosjekt-og-testmiljo", true, true)]
    public void The_bar_speaks_the_pages_language_and_is_muted_where_project_and_environment_do_not_apply(string route, bool norwegian, bool muted)
    {
        HeaderContext.IsNorwegian(route).Should().Be(norwegian);
        HeaderContext.IsMuted(route).Should().Be(muted);
        var cut = Bar(route: route);
        cut.Find("[data-testid=context-bar]").GetAttribute("data-muted").Should().Be(muted ? "true" : "false");
        cut.Find("[data-testid=context-bar-project-trigger]").TextContent.Should().Contain(norwegian ? "Prosjekt:" : "Project:");
        if (muted) cut.Find("[data-testid=context-bar-environment-trigger]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void A_page_can_open_the_environment_menu_of_the_bar()
    {
        var cut = Bar();
        cut.InvokeAsync(() => Services.GetRequiredService<ContextBarRequests>().OpenEnvironmentMenuAsync());
        cut.WaitForAssertion(() => cut.Find("[data-testid=context-bar-environment-trigger]").GetAttribute("aria-expanded").Should().Be("true"));
    }
}
