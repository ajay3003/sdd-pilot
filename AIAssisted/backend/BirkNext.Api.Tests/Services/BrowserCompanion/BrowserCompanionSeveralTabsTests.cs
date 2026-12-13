using BirkNext.Api.Services.BrowserCompanion;
using BirkNext.Api.Services.FrontendBrowserRuntime;
using BirkNext.BrowserCompanion;
using BirkNext.CriticalE2E;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BirkNext.Api.Tests.Services.BrowserCompanion;

/// <summary>
/// 2026-12-13 (sign-in per API audit G3, user: «fix»): companion commands with several tabs of the application open. A command is bound to its
/// page when it is queued, so it is handed out to that page whatever else is open — it no longer waits until exactly one page is left and then
/// expires. OpenTab touches no open tab. The tab facts the extension reports (API areas answered 2xx, last switched to) are kept per tab.
/// </summary>
public sealed class BrowserCompanionSeveralTabsTests
{
    private const string Extension = "chrome-extension://abcdefghijklmnopabcdefghijklmnop";
    private const string Origin = "https://m2lbqa.example.test";
    private readonly TestTime _time = new(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));
    private readonly BrowserCompanionService _service;
    private string _sessionId = "";

    private sealed class TestTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    public BrowserCompanionSeveralTabsTests() =>
        _service = new BrowserCompanionService(new BrowserCompanionEvidenceSanitizer(new BrowserEvidenceSanitizer()), _time, NullLogger<BrowserCompanionService>.Instance);

    private void Pair(string environmentType = "QA")
    {
        var challenge = _service.StartPairing(new BrowserCompanionPairingStartRequest("qa", "M2LB QA", environmentType, [Origin]));
        var paired = _service.CompletePairing(new BrowserCompanionPairRequest(challenge.PairingCode, "0.1.0"), Extension);
        paired.Accepted.Should().BeTrue();
        _sessionId = paired.SessionId!;
    }

    private BrowserCompanionAcceptResult Beat(List<string>? capabilities, params BrowserCompanionLivePageReport[] pages) =>
        _service.Heartbeat(new BrowserCompanionHeartbeat(_sessionId, "qa", null, null, "0.1.0", [.. pages], capabilities ?? [CompanionCapabilities.OpenTab]), Extension);

    private static BrowserCompanionLivePageReport Page(string tab, string instance, string route = "/", string origin = Origin, List<string>? areas = null, long? activatedAt = null) =>
        new($"t{tab}-{instance}", origin, route, instance, areas, activatedAt);

    private CompanionCommandDispatchResult Navigate(string id, string pageId, string route = "/person") => _service.Dispatch(new CompanionAutomationCommand
    {
        CommandId = id, ProfileId = "qa", TargetOrigin = Origin, PageId = pageId, Action = CompanionActionKind.Navigate, Value = route,
    });

    private CompanionCommandDispatchResult OpenTab(string id, string? path = "/person", string origin = Origin) => _service.Dispatch(new CompanionAutomationCommand
    {
        CommandId = id, ProfileId = "qa", TargetOrigin = origin, Action = CompanionActionKind.OpenTab, Value = path,
    });

    [Fact]
    public void With_two_tabs_open_a_command_bound_to_one_is_handed_out_to_that_tab_at_once()
    {
        Pair();
        Beat(null, Page("1", "a"), Page("2", "b"));
        Navigate("c1", "t2-b").Accepted.Should().BeTrue();

        var delivered = Beat(null, Page("1", "a"), Page("2", "b")).PendingCommand;

        delivered.Should().NotBeNull("the command names its page; other open tabs do not hold it back until it expires");
        delivered!.PageId.Should().Be("t2-b");
        delivered.ContentScriptInstanceId.Should().Be("b");
    }

    [Fact]
    public void A_command_whose_page_closed_is_never_handed_to_another_tab()
    {
        Pair();
        Beat(null, Page("1", "a"), Page("2", "b"));
        Navigate("c1", "t2-b").Accepted.Should().BeTrue();

        Beat(null, Page("1", "a")).PendingCommand.Should().BeNull("tab 2 closed; the command is not re-aimed at tab 1");
        _time.Advance(BrowserCompanionService.CommandLifetime + TimeSpan.FromSeconds(1));
        Beat(null, Page("1", "a")).PendingCommand.Should().BeNull("and it expires as a stale click");
    }

    [Fact]
    public void OpenTab_is_handed_out_with_no_page_open_and_is_bound_to_no_tab()
    {
        Pair();
        Beat(null);
        OpenTab("o1").Accepted.Should().BeTrue();

        var delivered = Beat(null).PendingCommand;
        delivered.Should().NotBeNull();
        delivered!.Action.Should().Be(CompanionActionKind.OpenTab);
        delivered.PageId.Should().BeNull("a new tab is opened; no open tab is touched");
        delivered.TargetOrigin.Should().Be(Origin);
        delivered.Value.Should().Be("/person");
    }

    [Theory]
    [InlineData("https://evil.example/person", "a path of the application")]
    [InlineData("//evil.example/person", "a path of the application")]
    [InlineData("person", "a path of the application")]
    [InlineData("/a\\b", "a path of the application")]
    [InlineData("/person\n", "a path of the application")]
    [InlineData(null, "a path of the application")]
    public void OpenTab_takes_only_a_plain_path_of_the_application(string? path, string reason)
    {
        Pair();
        Beat(null);
        var refused = OpenTab("o1", path);
        refused.Accepted.Should().BeFalse();
        refused.Message.Should().Contain(reason);
    }

    [Fact]
    public void OpenTab_is_refused_on_another_origin_in_Production_and_without_the_capability()
    {
        Pair();
        Beat(null);
        OpenTab("o1", origin: "https://other.example.test").Message.Should().Contain("not approved");

        Beat([CompanionCapabilities.ElementPick]);
        OpenTab("o2").Message.Should().Contain("cannot open a new tab");

        var prod = new BrowserCompanionSeveralTabsTests();
        prod.Pair("Production");
        prod.Beat(null);
        prod.OpenTab("o3").Message.Should().Contain("Production");
    }

    [Fact]
    public void The_API_areas_of_a_tab_are_kept_across_its_reloads_and_go_when_the_tab_closes()
    {
        Pair();
        Beat(null, Page("1", "a", areas: ["m2lbqa.example.test/api/autorisasjon", "M2LBQA.example.test/API/Person"], activatedAt: 1000), Page("2", "b", activatedAt: 2000));
        var live = _service.Status("qa").Live;
        live.LivePages.Single(p => p.TabKey == "t1").ApiAreas.Should().Equal("m2lbqa.example.test/api/autorisasjon", "m2lbqa.example.test/api/person");
        live.LivePages.Single(p => p.TabKey == "t2").ApiAreas.Should().BeEmpty();
        live.LivePages.Single(p => p.TabKey == "t2").ActivatedAt.Should().Be(2000);

        // Tab 1 reloads (/person): a new page instance whose own calls are not made yet; the tab keeps its areas.
        Beat(null, Page("1", "c", "/person"), Page("2", "b", activatedAt: 2000));
        _service.Status("qa").Live.LivePages.Single(p => p.TabKey == "t1").ApiAreas.Should().Contain("m2lbqa.example.test/api/autorisasjon");

        // Closed and opened again under the same id: a new tab, nothing carried over.
        Beat(null, Page("2", "b"));
        Beat(null, Page("1", "d"), Page("2", "b"));
        _service.Status("qa").Live.LivePages.Single(p => p.TabKey == "t1").ApiAreas.Should().BeEmpty();
    }

    [Theory]
    [InlineData("m2lbqa.example.test/api/person?token=abc")]
    [InlineData("m2lbqa.example.test/api/person/graphql/extra")]
    [InlineData("Bearer eyJhbGciOi")]
    [InlineData("")]
    public void Only_host_plus_two_path_segments_is_kept_as_an_API_area(string reported)
    {
        BrowserCompanionService.SafeApiArea(reported).Should().BeNull();
        BrowserCompanionService.SafeApiArea("m2lbqa.example.test/api/person").Should().Be("m2lbqa.example.test/api/person");
    }
}
