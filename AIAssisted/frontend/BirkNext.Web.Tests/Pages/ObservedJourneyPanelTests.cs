using BirkNext.CriticalE2E;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Record a journey (2026-12-04): start and stop a recording in the active environment, see steps arrive, and turn a recording into
/// read-only draft tests. A filled field never shows a value; a step that changes data is marked as left out.
/// </summary>
public sealed class ObservedJourneyPanelTests : BunitContext
{
    private readonly Mock<IObservedJourneyApiService> _api = new();

    public ObservedJourneyPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_api.Object);
        _api.Setup(a => a.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private static ObservedJourneyEvent Click(string name, bool changes = false) => new()
    {
        Kind = ObservedJourneyEventKind.Click, Route = "/barn/7", ChangesData = changes,
        Element = new CompanionElementDescriptor { TagName = "button", AccessibleName = name },
    };

    private IRenderedComponent<ObservedJourneyPanel> Panel(bool? connected = true, Action? changed = null) => Render<ObservedJourneyPanel>(p => p
        .Add(x => x.ProfileId, "qa").Add(x => x.EnvironmentId, "env-qa").Add(x => x.CompanionConnected, connected)
        .Add(x => x.PollEvery, TimeSpan.FromMilliseconds(50)).Add(x => x.OnFlowsChanged, () => changed?.Invoke()));

    [Fact]
    public void Without_an_environment_it_says_to_select_one()
    {
        var cut = Render<ObservedJourneyPanel>();
        cut.Find("[data-testid=oj-no-environment]").TextContent.Should().Contain("Target Environment");
    }

    [Fact]
    public void Starting_a_recording_sends_the_name_and_shows_the_live_steps_as_they_arrive()
    {
        var recording = new ObservedJourney { Id = "oj-1", ProfileId = "qa", Name = "Søk barn" };
        ObservedJourney? current = null;
        var reads = 0;
        // Started: the first read shows no steps yet; later reads show the steps that arrived.
        _api.Setup(a => a.CurrentAsync("qa", It.IsAny<CancellationToken>())).ReturnsAsync(() => current is null ? null : ++reads == 1 ? current : current with
        {
            Events = [new() { Kind = ObservedJourneyEventKind.Page, Route = "/barn/sok", Heading = "Søk etter barn" },
                new() { Kind = ObservedJourneyEventKind.Fill, Route = "/barn/sok", Element = new() { TagName = "input", Label = "Navn" } },
                Click("Lagre", changes: true)],
        });
        _api.Setup(a => a.StartAsync(It.IsAny<ObservedJourneyStartRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ObservedJourneySummary { Id = "oj-1", Name = "Søk barn" }).Callback(() => current = recording);
        var cut = Panel();

        cut.Find("[data-testid=oj-name]").Change("Søk barn");
        cut.Find("[data-testid=oj-start]").Click();

        _api.Verify(a => a.StartAsync(new ObservedJourneyStartRequest("qa", "Søk barn"), It.IsAny<CancellationToken>()));
        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-live-count]").TextContent.Should().Be("1 page · 2 steps"));
        var steps = cut.FindAll("[data-testid=oj-step]").Select(s => s.TextContent).ToList();
        steps[1].Should().Contain("Fill «Navn» (value not recorded)");
        steps[2].Should().Contain("Click «Lagre»").And.Contain("changes data · left out");
    }

    [Fact]
    public void While_recording_without_a_connected_companion_it_says_nothing_is_recorded()
    {
        _api.Setup(a => a.CurrentAsync("qa", It.IsAny<CancellationToken>())).ReturnsAsync(new ObservedJourney { Id = "oj-1", ProfileId = "qa", Name = "x" });
        var cut = Panel(connected: false);
        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-companion-off]").TextContent.Should().Contain("not connected"));
    }

    [Fact]
    public void Stopping_saves_and_the_recording_can_become_draft_tests()
    {
        ObservedJourney? current = new ObservedJourney { Id = "oj-1", ProfileId = "qa", Name = "Søk barn" };
        _api.Setup(a => a.CurrentAsync("qa", It.IsAny<CancellationToken>())).ReturnsAsync(() => current);
        _api.Setup(a => a.StopAsync(It.IsAny<ObservedJourneyStopRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ObservedJourneySummary { Id = "oj-1", ProfileId = "qa", Name = "Søk barn", StoppedAt = DateTimeOffset.UtcNow, Pages = 2, Steps = 3, ChangesData = 1 })
            .Callback(() => current = null);
        _api.Setup(a => a.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            [new ObservedJourneySummary { Id = "oj-1", ProfileId = "qa", Name = "Søk barn", StoppedAt = DateTimeOffset.UtcNow, Pages = 2, Steps = 3, ChangesData = 1 }]);
        _api.Setup(a => a.CreateDraftsAsync("oj-1", It.IsAny<ObservedJourneyDraftRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ObservedJourneyDraftResult(["f1", "f2"], ["Søk barn – 1: Barneprofil", "Søk barn – 2: Historikk"], 1, 0));
        var changed = 0;
        var cut = Panel(changed: () => changed++);

        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-stop]"));
        cut.Find("[data-testid=oj-stop]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-message]").TextContent.Should().Contain("saved: 2 pages, 3 steps"));
        cut.Find("[data-testid=oj-item-changes]").TextContent.Should().Be("1 step left out (changes data)");

        cut.Find("[data-testid=oj-drafts]").Click();
        _api.Verify(a => a.CreateDraftsAsync("oj-1", new ObservedJourneyDraftRequest("qa", "env-qa", null), It.IsAny<CancellationToken>()));
        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-message]").TextContent.Should().Contain("Created 2 draft tests (disabled)").And.Contain("Left out (changes data): 1 step"));
        changed.Should().Be(1, "the page reloads its flows");
    }

    [Fact]
    public void A_refusal_shows_the_backends_message()
    {
        _api.Setup(a => a.CurrentAsync("qa", It.IsAny<CancellationToken>())).ReturnsAsync((ObservedJourney?)null);
        _api.Setup(a => a.StartAsync(It.IsAny<ObservedJourneyStartRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UiTestAutomationException("A recording is already running in this environment. Stop it first."));
        var cut = Panel();
        cut.Find("[data-testid=oj-start]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-error]").TextContent.Should().Contain("already running"));
    }

    [Fact]
    public void Add_a_check_picks_an_element_in_the_browser_and_adds_a_text_check()
    {
        var recording = new ObservedJourney { Id = "oj-1", ProfileId = "qa", Name = "Søk barn" };
        _api.Setup(a => a.CurrentAsync("qa", It.IsAny<CancellationToken>())).ReturnsAsync(recording);
        var picked = new CompanionElementDescriptor { TagName = "span", AccessibleName = "Aktiv", Recommended = new() { Kind = CompanionSelectorKind.TestId, Value = "barn-status" } };
        var critical = new Mock<ICriticalE2EApiService>();
        critical.Setup(c => c.PickElementAsync(It.IsAny<CriticalE2EElementPickRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CriticalE2EElementPickResult { Status = CriticalE2EStatus.Passed, Outcome = CriticalE2EPickOutcome.Picked, Element = picked });
        Services.AddSingleton(critical.Object);
        _api.Setup(a => a.AddCheckAsync(It.IsAny<ObservedJourneyCheckRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ObservedJourneyEvent { Kind = ObservedJourneyEventKind.Check, Element = picked, ExpectedText = "Aktiv" });
        var cut = Panel();

        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-add-check]"));
        cut.Find("[data-testid=oj-add-check]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-check-text]").TextContent.Should().Contain("«Aktiv»"));
        critical.Verify(c => c.PickElementAsync(It.Is<CriticalE2EElementPickRequest>(r => r.ProfileId == "qa" && r.EnvironmentId == "env-qa"), It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=oj-check-text]").Click();

        _api.Verify(a => a.AddCheckAsync(It.Is<ObservedJourneyCheckRequest>(r => r.CheckText && r.Element == picked && r.ProfileId == "qa"), It.IsAny<CancellationToken>()));
        cut.WaitForAssertion(() => cut.Find("[data-testid=oj-message]").TextContent.Should().Contain("Check added: ✓ Check «Aktiv» shows «Aktiv»"));
        cut.FindAll("[data-testid=oj-check-text]").Should().BeEmpty("the choice closes");
    }
}
