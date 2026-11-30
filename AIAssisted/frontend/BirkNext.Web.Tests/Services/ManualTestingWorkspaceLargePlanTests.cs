using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// V4 round 7 (2026-11-29) — a plan whose scenarios are beyond the loaded window fetches ALL of them. Before, the id list was cut at 200 (client and
/// server) without a word, so a plan with 450 scenarios beyond the window showed 200.
/// </summary>
public sealed class ManualTestingWorkspaceLargePlanTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(150)]
    [InlineData(151)]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(450)]
    public async Task Every_requested_scenario_beyond_the_window_is_fetched_in_requests_the_server_accepts(int wanted)
    {
        var requests = new List<int>();
        var api = new Mock<ITestPlanSuggestionsApiService>();
        api.Setup(x => x.DiscoveryCandidatesAsync("p", It.IsAny<string?>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string? _, IReadOnlyCollection<string> ids, CancellationToken _) =>
            {
                requests.Add(ids.Count);
                // The server's own limit: it answers at most 200 ids per request.
                return ([.. ids.Take(200).Select(i => new DiscoveredScenario { CandidateId = i, SourceIdentity = "tss-" + i })], null);
            });
        var services = new ServiceCollection().AddSingleton(api.Object).BuildServiceProvider();
        var held = new DiscoveredScenario { CandidateId = "held", SourceIdentity = "tss-held" };
        var snapshot = new ManualTestingWorkspace.Snapshot("p", "P", null, null, null, null,
            new ScenarioDiscoveryResult { ProjectKey = "p", Candidates = [held], NotKept = 5000 }, null, null, null);
        var ids = Enumerable.Range(0, wanted).Select(i => $"far-{i:D4}").Append("held").Append(null).ToList();

        var result = await new ManualTestingWorkspace(services).WithScenariosAsync(snapshot, ids);

        result.Discovery!.Candidates.Select(c => c.CandidateId).Should().HaveCount(wanted + 1).And.OnlyHaveUniqueItems();
        result.Discovery.NotKept.Should().Be(5000 - wanted, "the whole population stays counted");
        requests.Should().OnlyContain(n => n <= ManualTestingWorkspace.DiscoveryIdChunk);
        requests.Sum().Should().Be(wanted, "each missing id is asked for once; a held id is never asked for");
    }
}
