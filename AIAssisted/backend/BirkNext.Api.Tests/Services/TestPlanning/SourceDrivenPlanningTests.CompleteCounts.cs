using System.Text;
using BirkNext.Api.Controllers;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// V4 round 2 (2026-11-28) — Finn og forstå's figures over a population LARGER than the 2,000-candidate page window, through the real pipeline
/// (PostgreSQL, Source Analysis snapshot, specification catalog, discovery store, controller). The oracle is the fixture itself: how many acceptance
/// scenarios each user story was written with — never the counting code. The last story lies entirely beyond the window, so the defect is real here.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static readonly int[] StorySizes = [1200, 900, 200]; // 2,300 acceptance scenarios; specification order = stored order

    private static string LargeSpec()
    {
        var b = new StringBuilder("# Feature Specification: Large intake\n\n## User Scenarios & Testing\n\n");
        for (var s = 0; s < StorySizes.Length; s++)
        {
            b.Append($"### User Story {s + 1} - Intake part {s + 1} (Priority: P{s + 1})\n\n**Acceptance Scenarios**:\n\n");
            for (var i = 0; i < StorySizes[s]; i++)
                b.Append($"{i + 1}. **Given** report {s}-{i} for school {i}, **When** the caseworker submits report {s}-{i}, **Then** report {s}-{i} is stored.\n");
            b.Append('\n');
        }
        return b.Append("## Requirements\n\n### Functional Requirements\n\n- **FR-001**: System MUST store a valid report.\n").ToString();
    }

    [Fact]
    public async Task V4_R2_project_counts_cover_the_complete_population_beyond_the_page_window()
    {
        var snapshot = await ImportVersionAsync("big1", "repo:v4-large-counts", 'b', DateTimeOffset.UtcNow.AddDays(-1), (SpecPath, LargeSpec()));
        await using var db = Context();
        var x = Services(db);
        var stored = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:big1", ProjectName = "Big", SnapshotId = snapshot, MemberSnapshotIds = [snapshot] }, default);

        // Fixture premises: every acceptance scenario was imported, and the page window cuts the population.
        var acceptance = stored.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngine.Specification && c.Story is not null).ToList();
        acceptance.Should().HaveCount(StorySizes.Sum());
        var window = TestScenarioDiscoveryEngine.Window(stored);
        window.NotKept.Should().BeGreaterThan(0, "the population is larger than the window");
        var storyKeys = acceptance.GroupBy(c => c.Story!.Key).OrderBy(g => g.First().Story!.Ordinal).Select(g => g.Key).ToList();
        storyKeys.Should().HaveCount(3);
        window.Candidates.Count(c => c.Story?.Key == storyKeys[2]).Should().Be(0, "the last story lies entirely beyond the window — what the page holds");

        // The page as it is on an ordinary visit: default filter, no reviewer choices.
        var filter = new S.Filter();
        var controller = new TestPlanSuggestionsController(x.Plans, null!);
        var request = new S.CountRequest("import:big1", null, null, stored.DiscoveryId, filter, new S.Enrichment(), WithWork: true);
        var answer = (await controller.DiscoverCounts(request, x.Discovery, default)).Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<S.CountResponse>().Subject;

        // Exact figures over the COMPLETE population (oracle: the fixture's story sizes).
        answer.Stored.Should().Be(stored.Candidates.Count);
        answer.Counts.Population.Should().Be(stored.Candidates.Count, "every stored candidate is counted, not the window");
        for (var s = 0; s < 3; s++)
        {
            var story = answer.Counts.Stories[storyKeys[s]];
            (story.Manual + story.Technical + story.Both).Should().Be(StorySizes[s], $"user story {s + 1} has {StorySizes[s]} scenarios");
            story.Shown.Should().Be(StorySizes[s], "every scenario of the story is manual business work, shown by the default filter");
        }
        answer.Counts.ViewAll.Should().Be(stored.Candidates.Count);

        // A filter whose matches lie only beyond the window: the last story.
        var last = (await controller.DiscoverCounts(request with { Filter = filter with { Story = storyKeys[2] } }, x.Discovery, default))
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<S.CountResponse>().Subject;
        last.Counts.Shown.Should().Be(StorySizes[2], "the filter runs before any paging");

        // Parity: the server's figures are the page engine over every stored candidate (one engine — the same source file).
        var work = await x.Plans.WorkQueuesAsync("import:big1", stored.DiscoveryId, default);
        var all = S.Enrich(S.Items(stored.Candidates, work.Items.ToDictionary(w => w.CandidateId, StringComparer.Ordinal)), new S.Enrichment());
        var expected = S.CountsOf(all, filter);
        answer.Counts.Should().BeEquivalentTo(expected);
        // … and the window's own figures are NOT the population's (what the page showed before).
        var windowItems = S.Enrich(S.Items(window.Candidates, work.Items.ToDictionary(w => w.CandidateId, StringComparer.Ordinal)), new S.Enrichment());
        S.CountsOf(windowItems, filter).ViewAll.Should().BeLessThan(answer.Counts.ViewAll);

        // A different discovery than the page's is refused (never figures of another source version).
        (await controller.DiscoverCounts(request with { DiscoveryId = "other" }, x.Discovery, default)).Should().BeOfType<ConflictObjectResult>();
    }
}
