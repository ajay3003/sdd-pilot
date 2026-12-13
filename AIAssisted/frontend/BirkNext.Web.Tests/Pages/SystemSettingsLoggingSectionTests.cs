using BirkNext.Logging;
using BirkNext.Web.Pages.Admin;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-13 (user: move the Logging page into System Settings): Logging is the System Settings section «Logging»; the Logging switch in Feature
/// Visibility hides the content and says where to switch it on.
/// 2026-12-13 (user-approved split): Logging holds the log levels only (no tabs) and links to Live log; Live log is its own Diagnostics section
/// (…?section=live-log), shown even when «Show Diagnostic Information» hides the Diagnostics group, and links back to Logging; the old
/// …&amp;tab=live|trace addresses redirect to Live log and to the unattended login's «Last run».
/// </summary>
public partial class SystemSettingsEnvironmentDiagnosticsTests
{
    private void AddLoggingServices()
    {
        var api = new Mock<ILoggingApiService>();
        api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new LoggingSettings
        {
            DefaultLevel = LogLevelNames.Information,
            AreaLevels = new(StringComparer.OrdinalIgnoreCase),
            RetentionDays = LoggingRetention.SeededDays,
        });
        api.Setup(a => a.StatsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new LogStoreStats(3, DateTimeOffset.UtcNow.AddHours(-1), 2, 0, 0, true, null));
        api.Setup(a => a.EntriesAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LogEntriesPage([], 0, 0, 0));
        Services.AddSingleton(api.Object);
        var seeds = new Mock<ISeedsApiService>();
        seeds.Setup(s => s.SetsAsync(It.IsAny<BirkNext.Seeding.SeedScope>(), It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new BirkNext.Seeding.SeedSet("logging", "log-levels", "Log levels", "System Settings", "Seeded when BirkNext starts", BirkNext.Seeding.SeedScopeKind.Global,
                LoggingRoutes.Href(LoggingRoutes.Levels), "Levels you set for areas BirkNext does not seed are kept.") { Items = 4 },
        ]);
        Services.AddSingleton(seeds.Object);
    }

    [Fact]
    public void Logging_holds_the_log_levels_only_without_tabs_and_links_to_the_Live_log()
    {
        AddLoggingServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(LoggingRoutes.LevelsSection());
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-logging] [data-testid=lg-levels]").Should().NotBeNull());
        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Logging");
        cut.Find("[data-testid=ss-logging] .ui-card-title").TextContent.Should().Contain("Logging", "a titled section card like the other sections");
        cut.FindAll("[data-testid=ss-logging] [role=tab], [data-testid^=lg-tab-]").Should().BeEmpty("no tabs any more");
        cut.FindAll("[data-testid=lg-seed-set], [data-testid=lg-store]").Should().HaveCount(2, "Log levels keeps the seeded levels and Stored logs");
        cut.FindAll("[data-testid=lg-live], [data-testid=lg-trace]").Should().BeEmpty("the live log and the trace live elsewhere");
        var live = cut.Find("[data-testid=ss-logging-live-link]");
        live.TextContent.Trim().Should().Be("Live log");
        live.GetAttribute("href").Should().Be("/admin/system-settings?section=live-log");
        live.GetAttribute("title").Should().NotBeNullOrWhiteSpace("a one-line tooltip says where it goes");
    }

    [Fact]
    public void Live_log_is_its_own_Diagnostics_section_and_links_back_to_the_log_levels()
    {
        AddLoggingServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(LoggingRoutes.LiveSection());
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-live-log] [data-testid=lg-live]").Should().NotBeNull());
        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Live log");
        cut.Find("[data-testid=ss-live-log] .ui-card-title").TextContent.Should().Contain("Live log");
        cut.FindAll("[data-testid=lg-levels]").Should().BeEmpty();
        var back = cut.Find("[data-testid=ss-live-log-levels-link]");
        back.TextContent.Trim().Should().Be("Change log levels");
        back.GetAttribute("href").Should().Be("/admin/system-settings?section=logging");
        cut.FindAll(".btn-copy-diag").Should().BeEmpty("Live log has its own Copy; «Copy Diagnostics» is for the other diagnostics");
        var diagnosticsGroup = cut.FindAll(".ss-nav-group").Single(g => g.QuerySelector(".ss-nav-group-label")!.TextContent == DocumentationCatalog.DiagnosticsGroup);
        diagnosticsGroup.TextContent.Should().Contain("Live log").And.Contain("Environment Diagnostics", "next to the other diagnostics");
    }

    [Fact]
    public void Live_log_stays_in_the_menu_when_Show_Diagnostic_Information_hides_the_Diagnostics_group()
    {
        AddLoggingServices();
        _handler.EditableJson = _handler.EditableJson.Replace("\"showDiagnostics\": true", "\"showDiagnostics\": false");
        _handler.EditableJson.Should().Contain("\"showDiagnostics\": false");
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.FindAll(".ss-nav-item").Select(i => i.TextContent.Trim()).Should().Contain("Live log"));
        var diagnostics = DocumentationCatalog.SettingsGroups.Single(g => g.Label == DocumentationCatalog.DiagnosticsGroup).Items.Where(i => !i.AlwaysShown).Select(i => i.Label);
        cut.FindAll(".ss-nav-item").Select(i => i.TextContent.Trim()).Should().NotContain(diagnostics, "the switch still hides the other diagnostics");

        cut.FindAll(".ss-nav-item").First(i => i.TextContent.Contains("Live log")).Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-live-log] [data-testid=lg-live]").Should().NotBeNull());
    }

    [Theory]
    [InlineData("admin/system-settings?section=logging&tab=live", "admin/system-settings?section=live-log")]
    [InlineData("admin/system-settings?tab=live&section=logging", "admin/system-settings?section=live-log")]
    [InlineData("admin/system-settings?section=logging&tab=trace", "admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace")]
    [InlineData("admin/system-settings?section=logging&tab=levels", "admin/system-settings?section=logging&tab=levels")]
    [InlineData("admin/system-settings?section=logging", "admin/system-settings?section=logging")]
    public void The_retired_Logging_tabs_redirect_to_where_each_part_lives_now(string address, string expected)
    {
        AddLoggingServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(address);
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => navigation.ToBaseRelativePath(navigation.Uri).Should().Be(expected));
    }

    [Fact]
    public void A_link_to_a_retired_Logging_tab_inside_System_Settings_redirects_too()
    {
        AddLoggingServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(LoggingRoutes.LevelsSection());
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-levels]"));

        navigation.NavigateTo("admin/system-settings?section=logging&tab=live");
        cut.WaitForAssertion(() => navigation.ToBaseRelativePath(navigation.Uri).Should().Be("admin/system-settings?section=live-log"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-live-log] [data-testid=lg-live]").Should().NotBeNull());
    }

    [Fact]
    public void Logging_without_a_tab_opens_Log_levels_and_the_Logging_switch_off_hides_Logging_and_Live_log()
    {
        AddLoggingServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=logging");
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-levels]").Should().NotBeNull());

        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto { Logging = false });
        navigation.NavigateTo("admin/system-settings?section=live-log");
        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-live-log] [data-testid=logging-off]").TextContent.Should().Contain("Feature Visibility"));
        cut.FindAll("[data-testid=lg-live]").Should().BeEmpty("the Logging switch hides the live log too");
        navigation.NavigateTo("admin/system-settings?section=logging");
        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-logging] [data-testid=logging-off]").TextContent.Should().Contain("Feature Visibility"));
        cut.FindAll("[data-testid=logging-workspace]").Should().BeEmpty();
        cut.Find("[data-testid=logging-off-link]").Click();
        cut.WaitForAssertion(() => navigation.Uri.Should().EndWith("admin/system-settings?section=feature-visibility"));
    }
}
