using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Q = BirkNext.TestPlanning.ScenarioWorkQueue;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// V4 round 2 (2026-11-28): when Finn og forstå holds only a window of the discovery (2,000 of M2LB's 2,260), every figure comes from the server
/// over the COMPLETE population (<c>discover/counts</c>, the page's own filter and counting code) — the list stays a page. Before, the queues, the
/// Manuell/Teknisk/Alle switch and «Viser N av M» counted the window only. When the server cannot answer, the page says its figures are partial.
/// </summary>
public sealed class DiscoverCompleteCountsTests : BunitContext
{
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private readonly List<S.CountRequest> _requests = [];

    private static CoverageUserStory Story(int ordinal) => new()
    {
        Key = CoverageUserStory.KeyOf("spec.md", $"us{ordinal}"), StoryId = $"US{ordinal}", Ordinal = ordinal, Title = $"Story {ordinal}", Priority = "P1", SpecificationPath = "spec.md",
    };

    private static DiscoveredScenario C(int i) => new()
    {
        CandidateId = $"c{i}", ProjectKey = "library", CapabilityId = ScenarioOwnership.Specification, SourceCategory = "spec", Area = "Rapporter", Title = $"A user submits report {i}",
        Purpose = "Formål", Type = ScenarioCandidateType.BusinessFunctional, Confidence = CandidateConfidence.ExplicitSpecification, ExpectedBehaviour = "Lagres",
        CanonicalKey = $"k:{i}", Evidence = [new("specification", $"spec.md#{i}", "Akseptansescenario")], Story = Story(1), SourceIdentity = $"tss-{i}",
    };

    private static readonly S.Counts Complete = new()
    {
        Population = 2507, Shown = 1500, HiddenTechnical = 207, Queues = new() { [Q.Recommended] = 1500, [Q.NeedsClarification] = 300, [Q.Prepared] = 0, [Q.SourceChanged] = 0 },
        QueueAll = 2300, AllShown = 2300, AllHiddenTechnical = 207, ViewManual = 2300, ViewTechnical = 207, ViewAll = 2507,
        Stories = new() { [Story(1).Key] = new(2300, 0, 2300, 0, 0) },
    };

    private IRenderedComponent<ManualTestingDiscover> Open(bool serverAnswers)
    {
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true }, (string?)null));
        var loaded = Enumerable.Range(0, 5).Select(C).ToList();
        _api.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((new ScenarioDiscoveryResult
        {
            DiscoveryId = "d1", ProjectKey = "library", DiscoveredAt = DateTimeOffset.UtcNow, Candidates = loaded, NotKept = 2502,
        }, (string?)null));
        _api.Setup(x => x.WorkQueuesAsync("library", "d1", It.IsAny<CancellationToken>())).ReturnsAsync((new ScenarioWorkQueueView
        {
            DiscoveryId = "d1", DiscoveryCurrent = true, CoverageComplete = true,
            Items = [.. loaded.Select(c => new ScenarioWorkItem { CandidateId = c.CandidateId, Queues = [Q.Recommended], Rank = 1 })],
        }, (string?)null));
        _api.Setup(x => x.DiscoveryCountsAsync(It.IsAny<S.CountRequest>(), It.IsAny<CancellationToken>()))
            .Returns((S.CountRequest r, CancellationToken _) =>
            {
                _requests.Add(r);
                return Task.FromResult<(S.CountResponse?, string?)>(serverAnswers ? (new S.CountResponse("d1", 2507, r.Filter, Complete), null) : (null, "500"));
            });
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "birknext.manualTesting.scenarioGrouping").SetResult("None>None");
        Services.GetRequiredService<NavigationManager>().NavigateTo("manual-testing/discover");
        var cut = Render<ManualTestingDiscover>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtd]").GetAttribute("aria-busy").Should().Be("false"));
        return cut;
    }

    private static string QueueCount(IRenderedComponent<ManualTestingDiscover> cut, string queue) =>
        cut.FindAll("[data-testid=mtd-queue]").Single(e => e.GetAttribute("data-queue") == queue).QuerySelector(".msb-queue-n")!.TextContent;

    [Fact]
    public void With_a_window_every_figure_is_the_complete_populations_and_the_page_says_so()
    {
        var cut = Open(serverAnswers: true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtd-not-kept]").GetAttribute("data-counts").Should().Be("complete"));
        QueueCount(cut, nameof(Q.Recommended)).Should().Be("1500", "the queue counts every stored scenario, not the 5 loaded");
        QueueCount(cut, nameof(Q.NeedsClarification)).Should().Be("300");
        cut.Find("[data-testid=mtd-visible]").TextContent.Should().Contain("av 2507 forslag");
        _requests.Should().NotBeEmpty();
        _requests[^1].DiscoveryId.Should().Be("d1", "figures are only asked for the discovery the page shows");
        _requests[^1].WithWork.Should().BeTrue();
    }

    [Fact]
    public void A_filter_change_asks_again_with_the_new_filter()
    {
        var cut = Open(serverAnswers: true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtd-not-kept]").GetAttribute("data-counts").Should().Be("complete"));
        var before = _requests.Count;
        cut.FindAll("[data-testid=mtd-queue]").Single(e => e.GetAttribute("data-queue") == nameof(Q.NeedsClarification)).Click();
        cut.WaitForAssertion(() => _requests.Count.Should().BeGreaterThan(before));
        _requests[^1].Filter.Queue.Should().Be(Q.NeedsClarification);
    }

    [Fact]
    public void When_the_server_cannot_count_the_page_says_its_figures_are_partial()
    {
        var cut = Open(serverAnswers: false);
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtd-not-kept]").GetAttribute("data-counts").Should().Be("partial"));
        cut.Find("[data-testid=mtd-not-kept]").TextContent.Should().Contain("Tallene gjelder bare de innlastede scenarioene");
    }
}
