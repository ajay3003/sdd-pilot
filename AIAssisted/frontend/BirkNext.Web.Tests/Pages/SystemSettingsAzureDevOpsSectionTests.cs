using BirkNext.HeadlessE2E;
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
        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Azure DevOps");
        cut.Find("#ado-title").TextContent.Should().Be("Azure DevOps");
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
}
