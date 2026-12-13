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
/// 2026-12-13 (user: move the Logging page into System Settings): Logging is the System Settings section «Logging» with its three tabs (Log levels,
/// Live log, Unattended login trace) kept in the address (…?section=logging&amp;tab=levels|live|trace); a tab click updates the address and an
/// address change switches the tab; the Logging switch in Feature Visibility hides the content and says where to switch it on.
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
    public void Logging_is_a_System_Settings_section_whose_tabs_are_kept_in_the_address()
    {
        AddLoggingServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(LoggingRoutes.Section(LoggingRoutes.Live));
        var cut = Render<SystemSettings>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=ss-logging]").Should().NotBeNull());
        cut.Find(".ss-nav-item.is-active").TextContent.Should().Contain("Logging");
        cut.Find("[data-testid=ss-logging] .ui-card-title").TextContent.Should().Contain("Logging", "a titled section card like the other sections");
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-tab-live]").GetAttribute("aria-selected").Should().Be("true", "&tab=live opens the Live log"));
        cut.Find("[data-testid=lg-live]").Should().NotBeNull();
        cut.FindAll("[role=tab][data-testid^=lg-tab-]").Select(t => t.TextContent.Trim()).Should().Equal("Log levels", "Live log", "Unattended login trace");

        // A tab click keeps the view in the address (a reload or a bookmark opens it again).
        cut.Find("[data-testid=lg-tab-trace]").Click();
        cut.WaitForAssertion(() => navigation.Uri.Should().EndWith("admin/system-settings?section=logging&tab=trace"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace]").Should().NotBeNull());
        cut.Find("[data-testid=lg-tab-trace]").GetAttribute("aria-selected").Should().Be("true");

        // An address change (Back, a link to another view) switches the tab in place.
        navigation.NavigateTo(LoggingRoutes.Section(LoggingRoutes.Levels));
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-tab-levels]").GetAttribute("aria-selected").Should().Be("true"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-levels]").Should().NotBeNull());
        cut.FindAll("[data-testid=lg-seed], [data-testid=lg-store]").Should().NotBeEmpty("the Log levels tab keeps its cards");
    }

    [Fact]
    public void Logging_without_a_tab_opens_Log_levels_and_the_Logging_switch_off_says_where_to_switch_it_on()
    {
        AddLoggingServices();
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("admin/system-settings?section=logging");
        var cut = Render<SystemSettings>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-tab-levels]").GetAttribute("aria-selected").Should().Be("true"));

        Services.GetRequiredService<FeatureVisibilityService>().ApplyLocalFlags(new FeatureVisibilityDto { Logging = false });
        navigation.NavigateTo("admin/system-settings?section=general");
        navigation.NavigateTo("admin/system-settings?section=logging");
        cut.WaitForAssertion(() => cut.Find("[data-testid=logging-off]").TextContent.Should().Contain("Feature Visibility"));
        cut.FindAll("[data-testid=logging-workspace]").Should().BeEmpty();
        cut.Find("[data-testid=logging-off-link]").Click();
        cut.WaitForAssertion(() => navigation.Uri.Should().EndWith("admin/system-settings?section=feature-visibility"));
    }
}
