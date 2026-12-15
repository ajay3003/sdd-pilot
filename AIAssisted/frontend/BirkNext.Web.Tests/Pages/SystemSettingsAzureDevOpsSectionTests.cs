using BirkNext.HeadlessE2E;
using BirkNext.SourceControl;
using BirkNext.TestPlanning;
using BirkNext.Web.Components.AzureDevOps;
using BirkNext.Web.Pages.Admin;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-15 (user: reuse System Settings for Headless E2E): «Azure DevOps – Test Plans» is now «Azure DevOps» with the kit tabs Connection,
/// Test Plans and Pipelines. The old section id opens the Test Plans tab; Pipelines (Headless E2E's variable group, identities and ID-porten TEST
/// names) is hidden with Headless E2E in Feature Visibility, and a link to it then opens Test Plans. No «Headless E2E» section exists.
/// </summary>
public partial class SystemSettingsEnvironmentDiagnosticsTests
{
    private void AddAzureDevOpsServices()
    {
        var ado = new Mock<IAdoTestPlansApiService>();
        ado.Setup(x => x.SettingsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((new AdoTestPlanSettingsView { Connections = [] }, (string?)null));
        Services.AddSingleton(ado.Object);
        var headless = new Mock<IHeadlessE2eApiService>();
        headless.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new HeadlessE2eSettingsView(), (string?)null));
        Services.AddSingleton(headless.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Theory]
    [InlineData("admin/system-settings?section=azure-devops-test-plans", "admin/system-settings?section=azure-devops&tab=test-plans")]
    [InlineData("admin/system-settings?section=azure-devops-test-plans#ats-fields", "admin/system-settings?section=azure-devops&tab=test-plans#ats-fields")]
    public void The_old_Azure_DevOps_Test_Plans_address_opens_the_Test_Plans_tab(string address, string expected)
    {
        AddAzureDevOpsServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(address);
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => navigation.ToBaseRelativePath(navigation.Uri).Should().Be(expected));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-panel]").GetAttribute("data-tab").Should().Be("test-plans"));
        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Source control & work items");
        cut.Find("#ado-title").TextContent.Should().Be("Source control & work items");
        cut.FindAll(".ss-nav-item").Should().NotContain(i => i.TextContent.Contains("Azure DevOps – Test Plans") || i.TextContent.Contains("Headless E2E"),
            "the section is renamed and Headless E2E has no section of its own");
    }

    [Fact]
    public void Azure_DevOps_has_the_kit_tabs_Connection_Test_Plans_and_Pipelines_and_each_tab_is_in_the_address()
    {
        AddAzureDevOpsServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=azure-devops");
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-section] [role=tablist]"));
        cut.FindAll("[data-testid=ado-section] [role=tab]").Select(t => t.TextContent.Trim()).Should().Equal("Connection", "Test Plans", "Pipelines");
        cut.FindAll("[data-testid=ado-section] [role=tab]").Should().OnlyContain(t => t.ClassList.Contains("ui-tab") && !string.IsNullOrWhiteSpace(t.GetAttribute("title")),
            "kit tabs, each with a one-line tooltip");
        cut.Find("[data-testid=ado-panel]").GetAttribute("data-tab").Should().Be("test-plans", "Test Plans is the default, as before");
        cut.WaitForAssertion(() => cut.Find("[data-testid=ats-destination]"));
        cut.FindAll("[data-testid=ats-connection]").Should().BeEmpty("the connection has its own tab");

        cut.Find("[data-testid=ado-tab-connection]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ats-no-connection]"));
        cut.FindAll("[data-testid=ats-destination]").Should().BeEmpty();
        navigation.ToBaseRelativePath(navigation.Uri).Should().Be("admin/system-settings?section=azure-devops&tab=connection");
        cut.Find("[data-testid=ats-pat]").GetAttribute("type").Should().Be("password");

        cut.Find("[data-testid=ado-tab-pipelines]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-pipelines-group]"));
        navigation.ToBaseRelativePath(navigation.Uri).Should().Be("admin/system-settings?section=azure-devops&tab=pipelines");
        cut.FindAll("[data-testid=ado-pipelines] input[type=password]").Should().BeEmpty("names only, never a password or the PAT");
    }

    [Fact]
    public void Pipelines_is_hidden_with_Headless_E2E_and_a_link_to_it_opens_Test_Plans()
    {
        AddAzureDevOpsServices();
        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto { HeadlessE2E = false });
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=azure-devops&tab=pipelines");
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-section] [role=tablist]"));
        cut.FindAll("[data-testid=ado-section] [role=tab]").Select(t => t.TextContent.Trim()).Should().Equal("Connection", "Test Plans");
        cut.Find("[data-testid=ado-panel]").GetAttribute("data-tab").Should().Be("test-plans");
        cut.FindAll("[data-testid=ado-pipelines]").Should().BeEmpty();
    }

    [Fact]
    public void Azure_DevOps_section_renders_kit_components_only()
    {
        AddAzureDevOpsServices();
        var cut = Render<AzureDevOpsSettingsSection>(p => p.Add(x => x.InitialTab, "connection"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ats-no-connection]"));
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("input").Should().OnlyContain(i => i.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
        cut.Markup.Should().NotContain("gsx-panel").And.NotContain("btn-secondary").And.NotContain("form-control");
    }

    // ── 2026-12-15: one connection — the Platform section is gone; «Work items and code» on the Connection tab ─────────────────────

    [Fact]
    public void The_old_Platform_address_opens_the_Connection_tab_and_no_Change_Traceability_section_is_left()
    {
        AddAzureDevOpsServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=platform");
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => navigation.ToBaseRelativePath(navigation.Uri).Should().Be("admin/system-settings?section=azure-devops&tab=connection"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-panel]").GetAttribute("data-tab").Should().Be("connection"));
        cut.FindAll(".ss-nav-item").Should().NotContain(i => i.TextContent.Contains("Change Traceability"));
        cut.Markup.Should().NotContain("Azure DevOps Integration").And.NotContain("ADO_PAT");
    }

    private Mock<ISourceControlSettingsApiService> AddSourceControl(SourceControlStatus status)
    {
        var api = new Mock<ISourceControlSettingsApiService>();
        api.Setup(x => x.StatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync((status, (string?)null));
        api.Setup(x => x.SaveDefaultsAsync(It.IsAny<SourceControlDefaults>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SourceControlDefaults d, CancellationToken _) => (status with { Configured = true, Project = d.Project, ProjectOrigin = "Work items and code", Repository = d.Repository, Defaults = d, Reason = null }, (string?)null));
        Services.AddSingleton(api.Object);
        return api;
    }

    [Fact]
    public void Work_items_and_code_says_not_configured_and_where_to_add_the_organization_never_a_pass()
    {
        AddAzureDevOpsServices();
        AddSourceControl(new SourceControlStatus { Configured = false, Reason = "Not configured: add the organization in System Settings › Azure DevOps." });

        var cut = Render<AzureDevOpsSettingsSection>(p => p.Add(x => x.InitialTab, "connection"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-work-state]").TextContent.Trim().Should().Be("Not configured"));
        cut.Find("[data-testid=ado-work-reason]").TextContent.Should().Contain("Not configured: add the organization in System Settings › Azure DevOps.");
        cut.Find("[data-testid=ado-work-org]").TextContent.Should().Be("None yet");
        cut.FindAll("button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("input").Should().OnlyContain(i => i.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("details").Should().OnlyContain(d => d.ClassList.Contains("ui-details"));
    }

    [Fact]
    public void Work_items_and_code_saves_the_project_and_repository_locally()
    {
        AddAzureDevOpsServices();
        var id = Guid.NewGuid();
        var api = AddSourceControl(new SourceControlStatus
        {
            Configured = false, ConnectionId = id, ConnectionName = "verifyorg", Organization = "verifyorg",
            Reason = "Not configured: choose the Azure DevOps project in System Settings › Azure DevOps › Connection (Work items and code), or save a Test Plans default destination.",
            Connections = [new(id, SourceControlProvider.AzureDevOps, "verifyorg", "verifyorg", true)],
        });

        var cut = Render<AzureDevOpsSettingsSection>(p => p.Add(x => x.InitialTab, "connection"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-work-org]").TextContent.Should().Be("verifyorg"));
        cut.Find("input[data-testid=ado-work-project]").Change("M2LB");
        cut.Find("input[data-testid=ado-work-repository]").Change("M2LB.Api");
        cut.Find("[data-testid=ado-work-save]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-work-notice]").TextContent.Should().Contain("Nothing was changed in Azure DevOps"));
        api.Verify(x => x.SaveDefaultsAsync(It.Is<SourceControlDefaults>(d => d.Project == "M2LB" && d.Repository == "M2LB.Api"), It.IsAny<CancellationToken>()), Times.Once);
        cut.Find("[data-testid=ado-work-state]").TextContent.Trim().Should().Be("Configured");
        cut.Find("[data-testid=ado-work-project-value]").TextContent.Should().Be("M2LB (from Work items and code)");
    }
    // ── 2026-12-15: GitHub — hidden by Feature Visibility «GitHub» (off by default); on, the tabs are grouped per provider ─────────────

    [Fact]
    public void Without_the_GitHub_switch_no_GitHub_tab_shows_and_a_GitHub_link_opens_Test_Plans()
    {
        AddAzureDevOpsServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=azure-devops&tab=github");
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-section] [role=tablist]"));
        cut.FindAll("[data-testid=ado-tab-github], [data-testid=ado-tab-github-actions]").Should().BeEmpty();
        cut.FindAll("[data-testid=ado-section] .ui-tab-group").Should().BeEmpty("without GitHub the section looks as before");
        cut.Find("[data-testid=ado-panel]").GetAttribute("data-tab").Should().Be("test-plans");
        cut.Find("[data-testid=ado-section]").InnerHtml.Should().NotContain("GitHub");
    }

    [Fact]
    public void With_the_GitHub_switch_the_tabs_are_grouped_per_provider_and_the_GitHub_connection_reads_only_BirkNext()
    {
        AddAzureDevOpsServices();
        var gitHub = new Mock<IGitHubApiService>(MockBehavior.Strict);
        gitHub.Setup(x => x.ConnectionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((GitHubConnectionView?)null, (string?)null));
        Services.AddSingleton(gitHub.Object);
        AddSourceControl(new SourceControlStatus { Configured = false, Reason = "Not configured" });
        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto { HeadlessE2E = true, GitHub = true });
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=azure-devops&tab=github");
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=gh-none]"));
        cut.FindAll("[data-testid=ado-section] .ui-tab-group").Select(g => g.GetAttribute("data-group")).Should().Equal("Azure DevOps", "GitHub");
        cut.FindAll("[data-testid=ado-section] [role=tab]").Select(t => t.TextContent.Trim()).Should().Equal("Connection", "Test Plans", "Pipelines", "Connection", "Actions");
        cut.Find("[data-testid=ado-panel]").GetAttribute("data-tab").Should().Be("github");
        cut.Find("input[data-testid=gh-code-provider]").HasAttribute("disabled").Should().BeTrue("no connection yet: the switch says why");
        cut.FindAll("[data-testid=ado-panel] button").Should().OnlyContain(b => b.ClassList.Any(c => c.StartsWith("ui-")));
        cut.FindAll("[data-testid=ado-panel] input").Should().OnlyContain(i => i.ClassList.Any(c => c.StartsWith("ui-")));
        gitHub.Verify(x => x.ConnectionAsync(It.IsAny<CancellationToken>()), Times.Once);
        gitHub.VerifyNoOtherCalls(); // opening the tab never contacts GitHub (validation is explicit)

        cut.Find("[data-testid=ado-tab-test-plans]").Click();
        cut.WaitForAssertion(() => navigation.ToBaseRelativePath(navigation.Uri).Should().Be("admin/system-settings?section=azure-devops&tab=test-plans"));
        cut.FindAll("[data-testid=ado-test-plans-ado-only]").Should().BeEmpty("the project's code is not on GitHub");
    }

    [Fact]
    public void When_the_code_is_on_GitHub_Test_Plans_says_Azure_DevOps_only()
    {
        AddAzureDevOpsServices();
        AddSourceControl(new SourceControlStatus { Configured = true, CodeProvider = SourceControlProvider.GitHub });
        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto { GitHub = true });

        var cut = Render<AzureDevOpsSettingsSection>(p => p.Add(x => x.InitialTab, "test-plans"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=ado-test-plans-ado-only]").TextContent.Should().Contain("Azure DevOps only"));
    }
}
