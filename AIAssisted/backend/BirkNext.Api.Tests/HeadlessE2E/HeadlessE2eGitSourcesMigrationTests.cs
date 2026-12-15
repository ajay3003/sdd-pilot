using BirkNext.Api.Services.GitSources;
using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.GitSources;
using BirkNext.HeadlessE2E;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-15 (user-approved: Headless E2E reuses System Settings › Git Sources): the saved repository address and target branch move once to a
/// Git Sources link with the role «Test automation» (read-time, idempotent, nothing cloned or fetched); the link is the source afterwards; a link
/// the person removed is not created again, and without one nothing is generated and Oversikt says where to link it.
/// </summary>
public sealed class HeadlessE2eGitSourcesMigrationTests : IDisposable
{
    private readonly HeadlessE2eFixture _f = new();
    private readonly GitSourceSettingsStore _gitStore;
    private readonly GitTestAutomationLinks _links;

    public HeadlessE2eGitSourcesMigrationTests()
    {
        _gitStore = new GitSourceSettingsStore(Path.Combine(_f.Root, "app-data", "git-sources"));
        _links = new GitTestAutomationLinks(_gitStore);
    }

    public void Dispose() => _f.Dispose();

    private HeadlessE2eService Service() => new(_f.Store, _f.Writer, _f.TestData, () => "testbruker01@example.no", () => new HeadlessE2eGitInstallation(true, "2.47.0", true), _f.Clock,
        _f.SavedCalls, testAutomation: _links);

    [Fact]
    public void The_saved_repository_and_branch_become_one_Git_Sources_link_with_the_role_once_and_nothing_is_lost()
    {
        _f.Store.Update(s => s with { TargetBranch = "develop", VariableGroup = "M2lbE2eTests-QA", Identities = [new("testbruker-begrenset", "b@example.no")] });

        var settings = Service().Settings();
        Service().Settings();

        var links = _gitStore.Read().Settings.Links;
        links.Should().ContainSingle("the move happens once, however often the settings are read");
        var link = links[0];
        link.Roles.Should().Equal(GitTestAutomation.Role);
        link.EnvironmentId.Should().Be(GitTestAutomation.EnvironmentId, "it is not any BirkNext project's evidence");
        GitTestAutomation.RepositoryOf(link).Should().Be(_f.Remote);
        link.Branch.Should().Be("develop");
        settings.RepositoryLinked.Should().BeTrue();
        settings.RepositoryUrl.Should().Be(_f.Remote);
        settings.TargetBranch.Should().Be("develop");
        settings.VariableGroup.Should().Be("M2lbE2eTests-QA", "the pipeline values stay where Azure DevOps › Pipelines reads them");
        settings.Identities.Select(i => i.Name).Should().Contain("testbruker-begrenset");
        _f.Store.Read().RepositoryMovedToGitSources.Should().BeTrue();
    }

    [Fact]
    public void The_link_is_the_source_afterwards_and_a_removed_link_is_not_created_again()
    {
        Service().Settings();
        var other = Path.Combine(_f.Root, "other", "M2lbE2eTests.git");
        _links.Set(new(other, "release")).Problem.Should().BeNull();

        var changed = Service().Settings();
        changed.RepositoryUrl.Should().Be(other, "Git Sources decides the repository");
        changed.TargetBranch.Should().Be("release");

        _gitStore.Update(s => s with { Links = [] });
        var unlinked = Service();
        unlinked.Settings().RepositoryLinked.Should().BeFalse();
        _gitStore.Read().Settings.Links.Should().BeEmpty("the one-time move is not repeated");
        unlinked.Overview().Prerequisites.Single(p => p.Key == "repository").Should().BeEquivalentTo(new
        {
            State = HeadlessE2ePrerequisiteState.Missing, FixHref = GitTestAutomation.LinkHref,
        });
        unlinked.GenerationProblems().Should().Contain(p => p.Contains("Git Sources"));
    }

    [Fact]
    public void Saving_the_pipeline_settings_keeps_the_linked_repository_and_works_without_one()
    {
        Service().Settings();
        var (saved, errors) = Service().SaveSettings(new("ignored", "ignored", "M2lbE2eTests-Nightly", null, _f.Store.Read().Target, false));
        errors.Should().BeEmpty();
        saved!.VariableGroup.Should().Be("M2lbE2eTests-Nightly");
        saved.RepositoryUrl.Should().Be(_f.Remote, "the repository is changed only in Git Sources");
        saved.TargetBranch.Should().Be("main");

        _gitStore.Update(s => s with { Links = [] });
        Service().SaveSettings(new("", "", "M2lbE2eTests", null, _f.Store.Read().Target, false)).Errors.Should().BeEmpty("no linked repository never blocks the pipeline settings");
    }

    [Fact]
    public void A_URL_with_a_password_or_a_birknext_branch_is_refused()
    {
        _links.Set(new("https://user:secret@dev.azure.com/org/p/_git/M2lbE2eTests", "main")).Problem.Should().Contain("password or token");
        _links.Set(new("https://dev.azure.com/org/p/_git/M2lbE2eTests", HeadlessE2eNames.BranchPrefix + "x")).Problem.Should().NotBeNull();
        _links.Current().Should().BeNull();
        var (link, _) = _links.Set(new("https://dev.azure.com/org/p/_git/M2lbE2eTests", "main"));
        link!.Kind.Should().Be("Remote");
        link.RemoteUrl.Should().Be("https://dev.azure.com/org/p/_git/M2lbE2eTests");
    }
}
