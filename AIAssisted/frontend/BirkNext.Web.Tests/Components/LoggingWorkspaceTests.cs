using BirkNext.Logging;
using BirkNext.Seeding;
using BirkNext.Web.Components.Logging;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-11 System Settings → Logging (user: «Add new menu for logging … set info, warning, debug» · «watch unattended problem» · «Logging
/// should be saved in database … retention period» · «Use BirkNext.ui»): levels and retention are saved together, the live log is filtered on the
/// server, «Delete all logs» asks first, the unattended login trace shows its empty state or its screenshots, and Logging is on by default.
/// 2026-12-13: Logging is a System Settings section (no sidebar row); /logging redirects there.
/// 2026-12-13 (user-approved split): three components in three places — LoggingWorkspace (log levels only, System Settings › Logging), LiveLog
/// (System Settings › Diagnostics › Live log) and UnattendedLoginTrace («Last run» next to the unattended login setup); old addresses redirect.
/// </summary>
public sealed class LoggingWorkspaceTests : BunitContext
{
    private readonly Mock<ILoggingApiService> _api = new();
    private readonly Mock<ISeedsApiService> _seeds = new();

    private static LoggingSettings Seeded() => new()
    {
        DefaultLevel = LogLevelNames.Information,
        AreaLevels = new(StringComparer.OrdinalIgnoreCase) { ["unattended-login"] = LogLevelNames.Debug, ["framework"] = LogLevelNames.Warning },
        RetentionDays = LoggingRetention.SeededDays,
    };

    public LoggingWorkspaceTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _api.Setup(a => a.SettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Seeded());
        _api.Setup(a => a.StatsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new LogStoreStats(42, DateTimeOffset.UtcNow.AddHours(-30), 2, 0, 0, true, null));
        _api.Setup(a => a.EntriesAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LogEntriesPage([], 0, 0, 0));
        _seeds.Setup(s => s.SetsAsync(It.IsAny<SeedScope>(), It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new SeedSet("logging", "log-levels", "Log settings", "System Settings → Logging", "Seeded when BirkNext starts", SeedScopeKind.Global, "/admin/system-settings?section=logging",
                "Nothing else is changed.") { Items = 4, Missing = 0, Edited = 0 },
        ]);
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(_seeds.Object);
    }

    [Fact]
    public void Levels_and_retention_are_saved_together_and_apply_without_a_restart()
    {
        LoggingSettings? sent = null;
        _api.Setup(a => a.SaveAsync(It.IsAny<LoggingSettings>(), It.IsAny<CancellationToken>())).Callback<LoggingSettings, CancellationToken>((s, _) => sent = s)
            .ReturnsAsync((LoggingSettings s, CancellationToken _) => (s, null));
        var cut = Render<LoggingWorkspace>();

        cut.WaitForAssertion(() => cut.Find("select[data-testid=lg-default-level]").GetAttribute("value").Should().Be("Information"));
        cut.Find("select[data-testid=lg-area-unattended-login]").GetAttribute("value").Should().Be("Debug", "seeded: Debug for the unattended login");
        cut.Find("input[data-testid=lg-retention]").GetAttribute("value").Should().Be("2", "seeded: 2 days");
        cut.Find("[data-testid=lg-save]").HasAttribute("disabled").Should().BeTrue("nothing changed yet");
        cut.FindAll("[data-testid=lg-area-row]").Should().HaveCount(LogAreas.All.Count);

        cut.Find("select[data-testid=lg-default-level]").Change("Debug");
        cut.Find("select[data-testid=lg-area-framework]").Change("");
        cut.Find("input[data-testid=lg-retention]").Change("7");
        cut.Find("[data-testid=lg-save]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-levels-saved]").TextContent.Should().Contain("apply now"));
        sent!.DefaultLevel.Should().Be("Debug");
        sent.RetentionDays.Should().Be(7);
        sent.AreaLevels.Should().ContainKey("unattended-login").And.NotContainKey("framework", "«Follow the default» removes the area's own level");
    }

    [Fact]
    public void The_stored_log_shows_its_size_and_Delete_all_logs_asks_first()
    {
        _api.Setup(a => a.DeleteAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync((42, (string?)null));
        var cut = Render<LoggingWorkspace>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-stored]").TextContent.Should().Be(42.ToString("N0")));
        cut.Find("[data-testid=lg-retention-shown]").TextContent.Should().Contain("2 days");
        cut.Find("[data-testid=lg-delete-expired]").TextContent.Should().Contain("older than 2 days");

        cut.Find("[data-testid=lg-delete-all]").Click();
        cut.Find("[data-testid=lg-delete-all-confirm-row]").TextContent.Should().Contain("cannot be undone");
        _api.Verify(a => a.DeleteAllAsync(It.IsAny<CancellationToken>()), Times.Never, "nothing is deleted before the confirmation");
        cut.Find("[data-testid=lg-delete-all-cancel]").Click();
        cut.FindAll("[data-testid=lg-delete-all-confirm-row]").Should().BeEmpty();

        cut.Find("[data-testid=lg-delete-all]").Click();
        cut.Find("[data-testid=lg-delete-all-confirm]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-store-message]").TextContent.Should().Contain("All logs deleted (42"));
        _api.Verify(a => a.DeleteAllAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void The_live_log_shows_entries_newest_first_and_filters_on_the_server()
    {
        var now = DateTimeOffset.UtcNow;
        LogEntryView Entry(long id, string level, string? area, string message) => new(id, now.AddSeconds(id), level, "BirkNext.Api.X", area, message, null, null);
        _api.Setup(a => a.EntriesAsync(null, null, null, 0, It.IsAny<CancellationToken>())).ReturnsAsync(
            new LogEntriesPage([Entry(3, "Warning", "unattended-login", "Sign-in page did not load"), Entry(2, "Information", "discovery", "Probe started"),
                Entry(1, "Debug", null, "Tick")], 3, 3, 3) { Source = "database" });
        _api.Setup(a => a.EntriesAsync("Warning", null, null, 0, It.IsAny<CancellationToken>())).ReturnsAsync(
            new LogEntriesPage([Entry(3, "Warning", "unattended-login", "Sign-in page did not load")], 3, 3, 3) { Source = "database" });

        var cut = Render<LiveLog>();
        cut.Find("[data-testid=lg-auto]").Change(false);

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=lg-entry]").Select(r => r.GetAttribute("data-level")).Should().Equal("Warning", "Information", "Debug"));
        cut.FindAll("[data-testid=lg-entry]")[0].TextContent.Should().Contain("Unattended login").And.Contain("Sign-in page did not load");
        cut.FindAll("[data-testid=lg-entry]")[2].TextContent.Should().Contain("Other", "a category outside every area");
        cut.Find("[data-testid=lg-source]").TextContent.Should().Contain("database");

        cut.Find("select[data-testid=lg-min-level]").Change("Warning");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=lg-entry]").Should().ContainSingle());
        _api.Verify(a => a.EntriesAsync("Warning", null, null, 0, It.IsAny<CancellationToken>()), Times.AtLeastOnce);

        _api.Setup(a => a.EntriesAsync("Warning", "discovery", null, 0, It.IsAny<CancellationToken>())).ReturnsAsync(new LogEntriesPage([], 3, 3, 3));
        cut.Find("select[data-testid=lg-area-filter]").Change("discovery");
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-empty]").TextContent.Should().Contain("No entry matches the filters"));
    }

    [Fact]
    public void The_live_log_asks_only_for_entries_after_the_last_one()
    {
        var now = DateTimeOffset.UtcNow;
        _api.Setup(a => a.EntriesAsync(null, null, null, 0, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LogEntriesPage([new(5, now, "Information", "C", null, "first", null, null)], 5, 1, 1));
        _api.Setup(a => a.EntriesAsync(null, null, null, 5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LogEntriesPage([new(6, now, "Error", "C", null, "second", null, null)], 6, 2, 2));
        var cut = Render<LiveLog>();
        cut.Find("[data-testid=lg-auto]").Change(false);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=lg-entry]").Should().ContainSingle());

        cut.Find("[data-testid=lg-auto]").Change(true); // switching on fetches at once, from the last id
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=lg-entry]").Select(r => r.GetAttribute("data-level")).Should().Equal("Error", "Information"));
        _api.Verify(a => a.EntriesAsync(null, null, null, 5, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        cut.Find("[data-testid=lg-auto]").Change(false);
    }

    [Fact]
    public void The_trace_says_how_to_record_one_when_no_run_exists()
    {
        _api.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(false, null, [], [], []));
        var cut = Render<UnattendedLoginTrace>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace-empty]").TextContent
            .Should().Contain("No unattended login run recorded yet — press Validate unattended login"));
        cut.FindAll("[data-testid=lg-trace-image]").Should().BeEmpty();
    }

    [Fact]
    public void The_trace_shows_the_steps_and_opens_a_screenshot_in_a_dialog()
    {
        _api.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(true, DateTimeOffset.UtcNow,
            ["01 login.microsoftonline.com — email entered", "02 password page"], ["step-01.png", "last-failure-1.png"], []));
        _api.Setup(a => a.ImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((string n, CancellationToken _) => $"data:image/png;base64,{n}");
        var cut = Render<UnattendedLoginTrace>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace-lines]").TextContent.Should().Contain("email entered").And.Contain("password page"));
        cut.FindAll("[data-testid=lg-trace-image] img").Select(i => i.GetAttribute("alt")).Should().Equal("step-01.png", "last-failure-1.png");

        cut.FindAll("[data-testid=lg-trace-image]")[1].Click();
        cut.Find("[data-testid=lg-trace-dialog]").TextContent.Should().Contain("last-failure-1.png");
        cut.Find("[data-testid=lg-trace-dialog] img.lg-big").GetAttribute("src").Should().Be("data:image/png;base64,last-failure-1.png");
    }

    /// <summary>2026-12-14 (screenshots could show another person's address): under the screenshots «Other accounts are hidden in screenshots.»;
    /// a screenshot withheld because other accounts could not be hidden shows a kit placeholder with that reason (and a tooltip), not an image.</summary>
    [Fact]
    public void The_trace_says_other_accounts_are_hidden_and_shows_a_placeholder_for_a_withheld_screenshot()
    {
        _api.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(true, DateTimeOffset.UtcNow,
            ["  812 ms  screen [before password] http://login/authorize  heading «Trenger mer informasjon»  → step-02.png not saved (screenshot withheld: could not hide other accounts)"],
            ["step-01.png"], [])
        { Run = new BirkNext.BrowserAuthentication.UnattendedRunFacts { WithheldScreenshots = ["step-02.png", "last-failure-1.png"] } });
        _api.Setup(a => a.ImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("data:image/png;base64,AA==");
        var cut = Render<UnattendedLoginTrace>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace-masked-note]").TextContent.Trim().Should().Be("Other accounts are hidden in screenshots."));
        cut.FindAll("[data-testid=lg-trace-image] img").Select(i => i.GetAttribute("alt")).Should().Equal("step-01.png");
        var withheld = cut.FindAll("[data-testid=lg-trace-withheld]");
        withheld.Select(w => w.GetAttribute("data-name")).Should().Equal("step-02.png", "last-failure-1.png");
        withheld[0].QuerySelector(".ui-empty")!.TextContent.Should().Contain("step-02.png").And.Contain("Screenshot withheld: could not hide other accounts.");
        withheld[0].QuerySelector("[role=tooltip]")!.TextContent.Should().Contain("could not hide other people's e-mail addresses");
        withheld[0].QuerySelector("img").Should().BeNull("a withheld screenshot has no image");
    }

    [Fact]
    public void The_note_about_hidden_accounts_is_not_shown_without_screenshots()
    {
        _api.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(true, DateTimeOffset.UtcNow, ["01 signed in"], [], []));
        var cut = Render<UnattendedLoginTrace>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace-lines]"));
        cut.FindAll("[data-testid=lg-trace-masked-note]").Should().BeEmpty();
        cut.FindAll("[data-testid=lg-trace-withheld]").Should().BeEmpty();
    }

    [Fact]
    public void The_trace_refreshes_and_renders_nothing_without_the_logging_api()
    {
        _api.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(false, null, [], [], []));
        var cut = Render<UnattendedLoginTrace>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace-empty]"));
        _api.Setup(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UnattendedLoginTraceView(true, DateTimeOffset.UtcNow, ["01 signed in"], [], []));
        cut.Find("[data-testid=lg-trace-refresh]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace-lines]").TextContent.Should().Contain("signed in"));
        cut.Find("[data-testid=lg-trace-time]").TextContent.Should().StartWith("Last run:");
        _api.Verify(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));

        using var bare = new BunitContext();
        bare.Render<UnattendedLoginTrace>().Markup.Trim().Should().BeEmpty("a host without the logging API shows no trace and does not fail");
    }

    [Fact]
    public void Log_levels_have_no_tabs_any_more_and_the_live_log_and_the_trace_are_elsewhere()
    {
        // 2026-12-13 (user-approved split): Logging = Log levels, seeded levels and Stored logs only.
        var cut = Render<LoggingWorkspace>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-levels]"));
        cut.FindAll("[role=tab], [data-testid^=lg-tab-]").Should().BeEmpty("no tab strip");
        cut.FindAll("[data-testid=lg-live], [data-testid=lg-trace]").Should().BeEmpty();
        cut.FindAll("[data-testid=lg-seed-set], [data-testid=lg-store]").Should().HaveCount(2);
        _api.Verify(a => a.EntriesAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never,
            "the log levels never poll the live log");
        _api.Verify(a => a.UnattendedTraceAsync(It.IsAny<CancellationToken>()), Times.Never);
        typeof(LoggingWorkspace).GetProperty("View").Should().BeNull("no view parameter: the parts are separate components");
    }

    [Fact]
    public void Logging_is_a_System_Settings_section_on_by_default_and_no_longer_a_sidebar_row()
    {
        // 2026-12-13 (user: move Logging into System Settings): before, Logging was a row of every workspace view.
        new FeatureVisibilityDto().Logging.Should().BeTrue("on in Feature Visibility unless switched off");
        DocumentationCatalog.SettingsGroups.Single(g => g.Label == "Configuration").Items.Select(i => i.Id).Should().Contain("logging", "a System Settings section");
        DocumentationCatalog.SettingsGroups.Single(g => g.Label == DocumentationCatalog.DiagnosticsGroup).Items
            .Should().Contain(i => i.Id == "live-log" && i.Label == "Live log" && i.AlwaysShown && !i.DeveloperOnly, "2026-12-13: Live log is a Diagnostics section");
        DocumentationCatalog.SettingsGroups.SelectMany(g => g.Items).Where(i => i.AlwaysShown).Select(i => i.Id).Should().Equal(["live-log"], "only Live log ignores «Show Diagnostic Information»");
        NavigationCatalog.Sections.SelectMany(s => s.Items).Should().NotContain(i => i.Route == "logging", "no Logging row in the sidebar");
        foreach (var view in Enum.GetValues<WorkspaceView>())
            WorkspaceViews.Ordered(view).SelectMany(s => s.Items).Select(i => i.Route).Should().NotContain("logging", $"{view} has no Logging row");
        NavigationCatalog.Sections.SelectMany(s => s.Items).Single(i => i.Route == "admin/system-settings").SearchTerms
            .Should().NotContain(["Logging", "Log levels", "Unattended login trace"], "2026-12-13: each is found by name as its own search shortcut");
        NavigationCatalog.Sections.SelectMany(s => s.Items).Should().NotContain(i => NavigationCatalog.SearchShortcuts.Any(x => x.Route == i.Route),
            "search shortcuts are no sidebar rows");
        FeatureVisibilityTaxonomy.SettingsSwitches.Should().Contain(FeatureVisibilityTaxonomy.LoggingKey, "the switch hides the System Settings section");
        FeatureVisibilityTaxonomy.Declarations.Single(d => d.Key == FeatureVisibilityTaxonomy.LoggingKey).Note
            .Should().Contain("Live log").And.Contain("not this switch", "the switch description says the trace follows the unattended login");
        FeatureVisibilityTaxonomy.ContextualRoutes.Should().Contain(r => r.Template == "logging" && r.Kind == ContextualRouteKind.Redirect);
        DocumentationCatalog.Features.Should().NotContain(f => f.Route == "/logging");
        DocumentationCatalog.DocumentedSettingsSections.Should().Contain(["Logging", "Live log"]);
    }

    [Theory]
    [InlineData("Logging", "admin/system-settings?section=logging")]
    [InlineData("Log levels", "admin/system-settings?section=logging")]
    [InlineData("Live log", "admin/system-settings?section=live-log")]
    [InlineData("Unattended login trace", "admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace")]
    [InlineData("Last run", "admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace")]
    public void The_sidebar_search_finds_each_logging_place_by_name_and_opens_it(string text, string route)
    {
        var features = new FeatureVisibilityService();
        var state = new NavigationSectionState();
        var first = NavigationModules.Search(text, features, state).First();
        first.Item.Route.Should().Be(route);
        first.Bucket.Should().Be(NavSearchBucket.CurrentWorkspace, "System Settings is in every workspace");
        first.Section.Id.Should().Be("admin", "opening it reveals Help & Settings");
        NavigationModules.All(features, state).Should().NotContain(m => m.Item.Route == route, "a shortcut is no module row (All Modules, Feature Visibility counts)");
    }

    [Fact]
    public void The_Logging_switch_disables_Logging_and_Live_log_in_search_but_not_the_unattended_login_trace()
    {
        var features = new FeatureVisibilityService();
        features.ApplyLocalFlags(new FeatureVisibilityDto { Logging = false });
        var state = new NavigationSectionState();
        NavigationModules.Search("Live log", features, state).Single(r => r.Item.Route == LoggingRoutes.LiveSection()).Bucket.Should().Be(NavSearchBucket.Disabled);
        NavigationModules.Search("Logging", features, state).Single(r => r.Item.Route == LoggingRoutes.LevelsSection()).Bucket.Should().Be(NavSearchBucket.Disabled);
        NavigationModules.Search("Unattended login trace", features, state).First().Should()
            .Match<NavSearchResult>(r => r.Item.Route == LoggingRoutes.TraceSection() && r.Bucket == NavSearchBucket.CurrentWorkspace, "the trace follows the unattended login");
    }

    [Theory]
    [InlineData("logging", "admin/system-settings?section=logging")]
    [InlineData("logging?view=levels", "admin/system-settings?section=logging")]
    [InlineData("logging?view=nonsense", "admin/system-settings?section=logging")]
    [InlineData("logging?view=live", "admin/system-settings?section=live-log")]
    [InlineData("logging?tab=live", "admin/system-settings?section=live-log")]
    [InlineData("logging?view=LIVE", "admin/system-settings?section=live-log")]
    [InlineData("logging?view=trace", "admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace")]
    [InlineData("logging?tab=trace", "admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace")]
    public void The_old_Logging_address_redirects_to_where_each_part_lives_now(string oldAddress, string expected)
    {
        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo(oldAddress);
        Render<BirkNext.Web.Pages.Admin.Logging>();
        nav.ToBaseRelativePath(nav.Uri).Should().Be(expected);
        typeof(BirkNext.Web.Pages.Admin.Logging).GetCustomAttributes(typeof(RedirectOnlyPageAttribute), false).Should().ContainSingle();
    }

    [Fact]
    public void Every_in_app_link_to_Logging_points_at_where_each_part_lives_now()
    {
        LoggingRoutes.Href(LoggingRoutes.Levels).Should().Be("/admin/system-settings?section=logging");
        LoggingRoutes.Href(LoggingRoutes.Live).Should().Be("/admin/system-settings?section=live-log");
        LoggingRoutes.Href(LoggingRoutes.Trace).Should().Be("/admin/system-settings?section=target-environments&tab=auth&focus=unattended-trace");
        var web = Path.Combine(BirkNext.Web.Tests.Pages.SystemSettingsQualityGuardTests.FrontendRoot(), "BirkNext.Web");
        var offenders = Directory.GetFiles(web, "*.razor", SearchOption.AllDirectories).Concat(Directory.GetFiles(web, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != "Logging.razor")
            // The retired page (/logging, logging?view=) and the retired Logging tabs (…section=logging&tab=…) in a link or a string.
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), "[\"']/logging[?\"'#]|[\"']logging\\?|[\"'][^\"'\\s]*section=logging&(amp;)?tab="))
            .Select(Path.GetFileName).ToList();
        offenders.Should().BeEmpty("links go to System Settings → Logging, Diagnostics → Live log or the unattended login's «Last run»; only the redirect page (Pages/Admin/Logging.razor) serves the old address");
    }
}
