using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// V4 round 9: the environment's binding — the version test runs and recorded results are validated against — is an EXPLICIT configuration in the
/// Target Application tab, with the revision the person saw (a change by someone else meanwhile is refused, never overwritten). It binds the
/// environment's own version, never the one being viewed, and never claims that BirkNext checked what is installed.
/// </summary>
public sealed class EnvironmentBindingPanelTests : BunitContext
{
    private readonly WorkspaceArtifactRepository _repository = new();
    private readonly FrontendAnalysisSettingsService _settings = new();
    private readonly Mock<IManualTestRunsApiService> _api = new();
    private TestEnvironmentBinding? _server;
    private readonly List<BindTestEnvironmentRequest> _binds = [];

    public EnvironmentBindingPanelTests()
    {
        _settings.LoadAsync(new BirkNext.Web.Tests.Services.ActiveTargetEnvironmentTests.Storage()).GetAwaiter().GetResult();
        foreach (var id in new[] { "v1", "v2" })
            _repository.SddLifecycle.ProjectImports.Add(new SddProjectImportRecord { ImportId = id, ProjectName = "Vela", ArchiveFileName = "Vela.zip", ImportedAt = DateTimeOffset.UtcNow });
        _settings.Settings.Profiles.Single(p => p.Id == "dev").Project = new EnvironmentProject { ProjectName = "Vela", ProjectImportId = "v2" };
        _repository.SddLifecycle.CurrentProjectImportId = "v1"; // the tester views V1 — never what is bound
        _api.Setup(x => x.EnvironmentBindingAsync("dev", It.IsAny<CancellationToken>())).ReturnsAsync(() => (_server, (string?)null));
        Services.AddSingleton<IFrontendAnalysisSettingsService>(_settings);
        Services.AddSingleton<IWorkspaceSessionService>(_repository);
        Services.AddSingleton(_api.Object);
    }

    private static TestEnvironmentBinding Bound(string import, int revision) => new("dev", "Dev", "app", import, Guid.NewGuid(), DateTimeOffset.UtcNow, "anne", revision);

    private IRenderedComponent<EnvironmentBindingPanel> Open()
    {
        var cut = Render<EnvironmentBindingPanel>(p => p.Add(x => x.EnvironmentId, "dev"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=tai-binding-loading]").Should().BeEmpty());
        return cut;
    }

    [Fact]
    public void An_unbound_environment_says_so_and_binding_it_is_an_explicit_action_for_its_own_version()
    {
        _api.Setup(x => x.BindEnvironmentAsync("dev", It.IsAny<BindTestEnvironmentRequest>(), It.IsAny<CancellationToken>()))
            .Callback<string, BindTestEnvironmentRequest, CancellationToken>((_, r, _) => _binds.Add(r))
            .ReturnsAsync(() => (_server = Bound("v2", 1), (string?)null));
        var cut = Open();
        cut.Find("[data-testid=tai-binding-none]").TextContent.Should().Contain("ikke knyttet til noen kildeversjon");
        cut.Markup.Should().Contain("BirkNext kontrollerer ikke hva som faktisk er installert");
        _api.Verify(x => x.BindEnvironmentAsync(It.IsAny<string>(), It.IsAny<BindTestEnvironmentRequest>(), It.IsAny<CancellationToken>()), Times.Never,
            "opening the tab binds nothing");

        cut.Find("[data-testid=tai-bind-version]").Click();
        _binds.Should().ContainSingle().Which.Should().Be(new BindTestEnvironmentRequest(_settings.Settings.Profiles.Single(p => p.Id == "dev").Name, "v2", 0),
            "the environment's own version (V2, not the viewed V1) with the revision shown (0 = none yet)");
        cut.WaitForAssertion(() => cut.Find("[data-testid=tai-binding]").GetAttribute("data-bound-import").Should().Be("v2"));
        cut.FindAll("[data-testid=tai-bind-version]").Should().BeEmpty();
        cut.Find("[data-testid=tai-binding-ok]");
    }

    [Fact]
    public void A_binding_to_another_version_is_shown_and_rebinding_sends_the_revision_seen()
    {
        _server = Bound("v1", 3);
        _api.Setup(x => x.BindEnvironmentAsync("dev", It.IsAny<BindTestEnvironmentRequest>(), It.IsAny<CancellationToken>()))
            .Callback<string, BindTestEnvironmentRequest, CancellationToken>((_, r, _) => _binds.Add(r))
            .ReturnsAsync(() => (_server = Bound("v2", 4), (string?)null));
        var cut = Open();
        cut.Find("[data-testid=tai-binding-current]").TextContent.Should().Contain("(v1)").And.Contain("anne");
        cut.Find("[data-testid=tai-bind-version]").Click();
        _binds.Single().ExpectedRevision.Should().Be(3);
    }

    [Fact]
    public void A_binding_changed_by_someone_else_meanwhile_is_refused_shown_and_reloaded_never_overwritten()
    {
        _server = Bound("v1", 3);
        var cut = Open();
        _server = Bound("v1", 4); // another person rebound it meanwhile
        _api.Setup(x => x.BindEnvironmentAsync("dev", It.IsAny<BindTestEnvironmentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((TestEnvironmentBinding?)null, "409 environment-binding-changed: Testmiljøets kobling ble endret av ola i mellomtiden."));
        cut.Find("[data-testid=tai-bind-version]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=tai-bind-error]").TextContent.Should().Contain("endret av ola"));
        _api.Verify(x => x.EnvironmentBindingAsync("dev", It.IsAny<CancellationToken>()), Times.AtLeast(2), "the current binding is read again");
    }

    [Fact]
    public void An_environment_whose_project_has_no_version_yet_says_what_to_do_and_offers_no_bind()
    {
        _settings.Settings.Profiles.Single(p => p.Id == "dev").Project = null;
        var cut = Open();
        cut.FindAll("[data-testid=tai-bind-version]").Should().BeEmpty();
        cut.Find("[data-testid=tai-binding-no-version]").TextContent.Should().Contain("ingen importert versjon ennå");
    }

    [Fact]
    public void An_environment_bound_to_its_own_version_offers_no_change()
    {
        _server = Bound("v2", 1);
        var cut = Open();
        cut.FindAll("[data-testid=tai-bind-version]").Should().BeEmpty();
        cut.Find("[data-testid=tai-binding-ok]").TextContent.Should().Contain("godtas");
    }
}
