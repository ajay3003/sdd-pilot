using BirkNext.GitSources;
using BirkNext.HeadlessE2E;
using BirkNext.Web.Components.GitSources;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-15 (user: Headless E2E reuses System Settings › Git Sources): the «Test automation repository» card links M2lbE2eTests with the role
/// «Test automation: BirkNext writes branches here» and its target branch; the working folder is only shown; the rules (GCM only, no PAT; never the
/// target branch) are stated; ?role=test-automation opens the form; hidden with Headless E2E in Feature Visibility. Kit components only.
/// </summary>
public sealed class GitTestAutomationPanelTests : BunitContext
{
    private const string Url = "https://dev.azure.com/org/Testdokumentasjon/_git/M2lbE2eTests";
    private readonly Mock<IGitSourcesApiService> _git = new();
    private readonly Mock<IHeadlessE2eApiService> _headless = new();
    private readonly FeatureVisibilityService _features = new();
    private GitSourceLink? _link;
    private GitTestAutomationRequest? _saved;

    public GitTestAutomationPanelTests()
    {
        _git.Setup(g => g.TestAutomationAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => (_link, (string?)null));
        _git.Setup(g => g.SetTestAutomationAsync(It.IsAny<GitTestAutomationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((GitTestAutomationRequest r, CancellationToken _) =>
            {
                _saved = r;
                _link = Link(r.RepositoryUrl, r.TargetBranch);
                return (_link, (string?)null);
            });
        _headless.Setup(h => h.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new HeadlessE2eSettingsView { WorkingFolder = @"C:\App_Data\headless-e2e\repository" }, (string?)null));
        Services.AddSingleton(_git.Object);
        Services.AddSingleton(_headless.Object);
        Services.AddSingleton(_features);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static GitSourceLink Link(string url, string branch) => new()
    {
        Id = "m2lbe2etests", Repository = "M2lbE2eTests", Kind = "Remote", RemoteUrl = url, Branch = branch, Roles = [GitTestAutomation.Role],
        EnvironmentId = GitTestAutomation.EnvironmentId, BirkNextProject = GitTestAutomation.ProjectName,
    };

    [Fact]
    public void Without_a_link_the_form_is_open_and_one_action_links_the_repository_with_the_role()
    {
        var cut = Render<GitTestAutomationPanel>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=gss-ta-empty]"));

        cut.Find("#gss-test-automation").GetAttribute("data-testid").Should().Be("gss-test-automation", "Headless E2E › Oversikt links to this card");
        cut.Find("[data-testid=gss-test-automation]").TextContent.Should().Contain(GitTestAutomation.RoleLabel);
        cut.Find("[data-testid=gss-ta-state]").TextContent.Should().Be("Not linked");
        cut.Find("details[data-testid=gss-ta-form]").HasAttribute("open").Should().BeTrue("a first link opens the form");
        cut.Find("[data-testid=gss-ta-rules]").TextContent.Should().Contain("Git Credential Manager").And.Contain("no personal access token").And.Contain("never pushes to the target branch");
        cut.FindAll("input[type=password]").Should().BeEmpty("no PAT or password for pushing");
        cut.Find("[data-testid=gss-ta-save]").HasAttribute("disabled").Should().BeTrue("the address comes first");
        cut.Find("[data-testid=gss-ta-save]").TextContent.Trim().Should().Be("Link the test automation repository");

        cut.Find("[data-testid=gss-ta-url]").Input(Url);
        cut.Find("[data-testid=gss-ta-save]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=gss-ta-notice]").TextContent.Should().Contain("Nothing was cloned or fetched"));
        _saved.Should().Be(new GitTestAutomationRequest(Url, "main"));
        cut.Find("[data-testid=gss-ta-repository]").TextContent.Should().Be(Url);
        cut.Find("[data-testid=gss-ta-state]").TextContent.Should().Be("Linked");
    }

    [Fact]
    public void A_linked_repository_shows_its_address_branch_role_and_the_read_only_working_folder_with_the_form_folded()
    {
        _link = Link(Url, "develop");
        var cut = Render<GitTestAutomationPanel>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=gss-ta-link]"));

        cut.Find("[data-testid=gss-ta-target-branch]").TextContent.Should().Be("develop");
        cut.Find("[data-testid=gss-ta-working-folder]").TextContent.Should().Be(@"C:\App_Data\headless-e2e\repository");
        cut.FindAll("[data-testid=gss-ta-link] input").Should().BeEmpty("the working folder is only shown");
        cut.Find("details[data-testid=gss-ta-form]").HasAttribute("open").Should().BeFalse("nothing to do: the change form stays folded");
        cut.Find("[data-testid=gss-ta-url]").GetAttribute("value").Should().Be(Url);
        cut.Find("[data-testid=gss-ta-save]").TextContent.Trim().Should().Be("Save");
    }

    [Fact]
    public void The_role_in_the_address_opens_the_form_even_when_a_repository_is_linked()
    {
        _link = Link(Url, "main");
        Services.GetRequiredService<NavigationManager>().NavigateTo(GitTestAutomation.LinkHref);
        var cut = Render<GitTestAutomationPanel>();
        cut.WaitForAssertion(() => cut.Find("details[data-testid=gss-ta-form]").HasAttribute("open").Should().BeTrue());
        JSInterop.VerifyInvoke("birknextRevealSection").Arguments.Should().Equal("gss-test-automation");
    }

    [Fact]
    public void A_refused_address_is_shown_and_nothing_is_linked()
    {
        _git.Setup(g => g.SetTestAutomationAsync(It.IsAny<GitTestAutomationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((GitSourceLink?)null, "The address must not contain a password or token."));
        var cut = Render<GitTestAutomationPanel>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=gss-ta-url]"));
        cut.Find("[data-testid=gss-ta-url]").Input("https://user:secret@dev.azure.com/org/p/_git/M2lbE2eTests");
        cut.Find("[data-testid=gss-ta-save]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=gss-ta-error]").TextContent.Should().Contain("password or token"));
        cut.Find("[data-testid=gss-ta-state]").TextContent.Should().Be("Not linked");
    }

    [Fact]
    public void The_card_is_hidden_with_Headless_E2E_and_reads_nothing()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { HeadlessE2E = false });
        var cut = Render<GitTestAutomationPanel>();
        cut.Markup.Trim().Should().BeEmpty();
        _git.Verify(g => g.TestAutomationAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void The_card_uses_kit_components_only()
    {
        var cut = Render<GitTestAutomationPanel>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=gss-ta-empty]"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("input").Should().OnlyContain(i => i.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.FindAll("svg").Should().OnlyContain(s => s.ClassList.Contains("ui-icon"));
    }
}
