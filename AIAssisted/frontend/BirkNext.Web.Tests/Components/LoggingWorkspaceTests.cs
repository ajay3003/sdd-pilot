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
/// server, «Delete all logs» asks first, the unattended login trace shows its empty state or its screenshots, and Logging is a row of every
/// workspace view, on by default.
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
            new SeedSet("logging", "log-levels", "Log settings", "System Settings → Logging", "Seeded when BirkNext starts", SeedScopeKind.Global, "/logging",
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

        var cut = Render<LoggingWorkspace>(p => p.Add(x => x.View, LoggingWorkspace.LiveView));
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
        var cut = Render<LoggingWorkspace>(p => p.Add(x => x.View, LoggingWorkspace.LiveView));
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
        var cut = Render<LoggingWorkspace>(p => p.Add(x => x.View, LoggingWorkspace.TraceView));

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
        var cut = Render<LoggingWorkspace>(p => p.Add(x => x.View, LoggingWorkspace.TraceView));

        cut.WaitForAssertion(() => cut.Find("[data-testid=lg-trace-lines]").TextContent.Should().Contain("email entered").And.Contain("password page"));
        cut.FindAll("[data-testid=lg-trace-image] img").Select(i => i.GetAttribute("alt")).Should().Equal("step-01.png", "last-failure-1.png");

        cut.FindAll("[data-testid=lg-trace-image]")[1].Click();
        cut.Find("[data-testid=lg-trace-dialog]").TextContent.Should().Contain("last-failure-1.png");
        cut.Find("[data-testid=lg-trace-dialog] img.lg-big").GetAttribute("src").Should().Be("data:image/png;base64,last-failure-1.png");
    }

    [Fact]
    public void Logging_is_a_row_of_every_workspace_view_and_on_by_default()
    {
        new FeatureVisibilityDto().Logging.Should().BeTrue("on in Feature Visibility unless switched off");
        foreach (var view in Enum.GetValues<WorkspaceView>())
            WorkspaceViews.Ordered(view).SelectMany(s => s.Items).Select(i => i.Route).Should().Contain("logging", $"{view} shows Logging");
        DocumentationCatalog.SettingsGroups.SelectMany(g => g.Items).Select(i => i.Id).Should().Contain("logging", "also a System Settings section");
    }
}
