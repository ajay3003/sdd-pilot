using System.Diagnostics;
using BirkNext.Api.Controllers;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// V4 round 8 (2026-11-29) — COMPLETE FILTER PARITY beyond the 2,000-scenario window, through the real pipeline (fresh migrated PostgreSQL, Source
/// Analysis snapshot, specification catalog, discovery store, work queues, a saved plan, controller). Round 7's 5,000-scenario fixture, extended
/// with Manuell/Teknisk/Begge choices and a saved plan whose scenarios lie on both sides of the window. The oracle is the GENERATOR: which
/// scenario (found by the text the generator wrote) was given which choice and which ones the plan holds — never the filter engine under test.
/// Required for every filter state: 0 missing, 0 extra, 0 duplicate identities in window + server query, and the server total = the oracle.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private const string ReviewSpec = "Alpha/specs/002-review/spec.md";

    [Fact]
    public async Task V4_R8_every_filter_reaches_the_complete_population_with_exact_identities()
    {
        var timings = new Dictionary<string, long>();
        var (documents, _) = LargeDocuments();
        var snapshot = await ImportVersionAsync("big8", "repo:v4-r8-large", 'q', DateTimeOffset.UtcNow.AddDays(-1), [.. documents]);
        await using var db = Context();
        var x = Services(db);
        var stored = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:big8", ProjectName = "Big", SnapshotId = snapshot, MemberSnapshotIds = [snapshot] }, default);
        var acceptance = stored.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngine.Specification && c.Story is not null).ToList();
        acceptance.Should().HaveCount(LargeTotal);
        var windowIds = TestScenarioDiscoveryEngine.Window(stored).Candidates.Select(c => c.CandidateId).ToHashSet(StringComparer.Ordinal);
        windowIds.Should().HaveCount(S.WindowSize);

        // ── Oracle inputs from the generator: the scenario «case {Module}-{Story}-{i}» of a specification, found by the text the generator wrote ──
        DiscoveredScenario Written(string spec, string module, int story, int i) =>
            acceptance.Single(c => c.Story!.SpecificationPath == spec && (c.ExpectedBehaviour ?? "").Contains($"case {module}-{story}-{i} is recorded", StringComparison.Ordinal));
        var review = Enumerable.Range(0, 2124).Select(i => Written(ReviewSpec, "Alpha", 1, i)).ToList();
        var gamma = Enumerable.Range(0, 500).Select(i => Written("Gamma/specs/001-archive/spec.md", "Gamma", 1, i)).ToList();
        // Method choices (the reviewers' Manuell/Teknisk/Begge of the review specification): Teknisk for the first 1,999, Begge for the next 2, an
        // explicit Manuell for the next 50, the rest untouched. Teknisk view = 2,001 (a boundary), straddling the window.
        var kinds = new Dictionary<string, ScenarioTestKind?>(StringComparer.Ordinal);
        for (var i = 0; i < 2051; i++) kinds[review[i].SourceIdentity] = i < 1999 ? ScenarioTestKind.Technical : i < 2001 ? ScenarioTestKind.Both : ScenarioTestKind.Manual;
        var technicalIds = review.Take(1999).Select(c => c.CandidateId).ToHashSet(StringComparer.Ordinal);
        var technicalViewIds = review.Take(2001).Select(c => c.CandidateId).ToHashSet(StringComparer.Ordinal);
        technicalViewIds.Count(id => !windowIds.Contains(id)).Should().BeGreaterThan(0, "fixture premise: Teknisk choices beyond the window");
        var enrichment = new S.Enrichment { KindDecisionsByIdentity = kinds, KindSpecificationPath = ReviewSpec };

        // A saved plan: 60 Gamma scenarios (beyond the window) + 10 review scenarios (in it).
        var planned = gamma.Take(60).Concat(review.Take(10)).ToList();
        planned.Should().Contain(c => !windowIds.Contains(c.CandidateId), "fixture premise: planned scenarios beyond the window")
            .And.Contain(c => windowIds.Contains(c.CandidateId), "and in it");
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = "import:big8", ProjectName = "Big", DiscoveryId = stored.DiscoveryId, CandidateIds = [.. planned.Select(c => c.CandidateId)], PlanName = "R8 plan",
        }, "tester", default);
        var plannedIds = planned.Select(c => c.CandidateId).ToHashSet(StringComparer.Ordinal);

        // Testoversikt drill-down: an exact identity subset, 30 beyond the window and 5 in it.
        var subset = gamma.Skip(100).Take(30).Concat(review.Take(5)).ToList();

        var all = acceptance.Select(c => c.CandidateId).ToHashSet(StringComparer.Ordinal);
        HashSet<string> Ids(IEnumerable<DiscoveredScenario> cs) => cs.Select(c => c.CandidateId).ToHashSet(StringComparer.Ordinal);
        var states = new List<(string Name, S.Filter Filter, HashSet<string> Expected)>
        {
            ("view Manuell (default)", new S.Filter(), [.. all.Where(id => !technicalIds.Contains(id))]),
            ("view Teknisk", S.WithView(new S.Filter(), S.KindView.Technical), technicalViewIds),
            ("view Alle", S.WithView(new S.Filter(), S.KindView.All), all),
            ("plan status: in an active plan", S.WithView(new S.Filter(PlanStatus: "inplan"), S.KindView.All), plannedIds),
            ("plan status: not in an active plan", S.WithView(new S.Filter(PlanStatus: "notinplan"), S.KindView.All), [.. all.Where(id => !plannedIds.Contains(id))]),
            ("plan status: in the chosen plan", S.WithView(new S.Filter(PlanStatus: "inchosen", Plan: plan.Id), S.KindView.All), plannedIds),
            ("Testoversikt identities", S.WithView(new S.Filter(Identities: [.. subset.Select(c => c.SourceIdentity)]), S.KindView.All), Ids(subset)),
            ("view Teknisk × plan status in plan", S.WithView(new S.Filter(PlanStatus: "inplan"), S.KindView.Technical), [.. plannedIds.Where(technicalViewIds.Contains)]),
            ("view Manuell × Gamma story × not in plan", new S.Filter(Story: gamma[0].Story!.Key, PlanStatus: "notinplan"), Ids(gamma.Skip(60))),
            ("view Teknisk × text «Alpha-1-1999»", S.WithView(new S.Filter(Query: "Alpha-1-1999"), S.KindView.Technical), Ids([review[1999]])),
            ("view Manuell × text «Alpha-1-2000»", new S.Filter(Query: "Alpha-1-2000"), Ids([review[2000]])),
        };

        var controller = new TestPlanSuggestionsController(x.Plans, null!);
        var work = await x.Plans.WorkQueuesAsync("import:big8", stored.DiscoveryId, default);
        var byId = work.Items.ToDictionary(w => w.CandidateId, StringComparer.Ordinal);
        // The page: the window's items with the work queues, enriched with the same choices (what Finn og forstå holds).
        var windowItems = S.Enrich(S.Items(TestScenarioDiscoveryEngine.Window(stored).Candidates, byId), enrichment);
        long queryMax = 0, firstPageMax = 0;
        foreach (var (name, filter, expected) in states)
        {
            var local = S.Apply(windowItems, filter).Shown.Where(i => i.Candidate.Story is not null).Select(i => i.Id).ToList();
            var clock = Stopwatch.StartNew();
            await QueryAsync(controller, x, stored, filter, enrichment, 0, 40, []); // what the page asks per filter change: one page of 40
            firstPageMax = Math.Max(firstPageMax, clock.ElapsedMilliseconds);
            clock.Restart();
            var beyond = await QueryAllAsync(controller, x, stored, filter, enrichment, 200, []);
            queryMax = Math.Max(queryMax, clock.ElapsedMilliseconds);
            var beyondAcceptance = beyond.Items.Where(c => c.Story is not null).Select(c => c.CandidateId).ToList();
            var composed = local.Concat(beyondAcceptance).ToList();
            composed.Should().OnlyHaveUniqueItems($"{name}: 0 duplicate identities");
            composed.Except(expected).Should().BeEmpty($"{name}: 0 extra identities");
            expected.Except(composed).Should().BeEmpty($"{name}: 0 missing identities");
            beyond.Items.Should().HaveCount(beyond.Total, $"{name}: paging returns every match the total names");
            beyond.Items.Should().NotContain(c => windowIds.Contains(c.CandidateId), $"{name}: the query covers only the scenarios beyond the window");
        }
        timings["query-all-pages-max"] = queryMax;
        timings["query-first-page-max"] = firstPageMax;

        // ── Paging: the same identities in the same order at page sizes 1, 40, 199 and 200; a page after the last is empty ──
        var teknisk = S.WithView(new S.Filter(), S.KindView.Technical);
        var reference = (await QueryAllAsync(controller, x, stored, teknisk, enrichment, 200, [])).Items.Select(c => c.CandidateId).ToList();
        reference.Should().HaveCount(technicalViewIds.Count(id => !windowIds.Contains(id)));
        foreach (var size in new[] { 1, 40, 199 })
            (await QueryAllAsync(controller, x, stored, teknisk, enrichment, size, [])).Items.Select(c => c.CandidateId).Should().Equal(reference, $"page size {size}");
        var after = await QueryAsync(controller, x, stored, teknisk, enrichment, reference.Count, 40, []);
        (after.Items.Count, after.HasMore, after.Total).Should().Be((0, false, reference.Count));

        // ── Held: scenarios beyond the window the page already holds (fetched by id for a plan, opened) are never returned again ──
        var held = gamma.Take(25).Select(c => c.CandidateId).ToArray();
        var alle = S.WithView(new S.Filter(), S.KindView.All);
        var withoutHeld = await QueryAllAsync(controller, x, stored, alle, enrichment, 200, held);
        var whole = await QueryAllAsync(controller, x, stored, alle, enrichment, 200, []);
        withoutHeld.Total.Should().Be(whole.Total - held.Length);
        withoutHeld.Items.Should().NotContain(c => held.Contains(c.CandidateId));

        // ── A page of another discovery than the stored one is refused, never answered with another source version's scenarios ──
        (await controller.DiscoverQuery(new S.QueryRequest("import:big8", null, null, "another-discovery", alle, enrichment, true, 0, 40), x.Discovery, default))
            .Should().BeOfType<ConflictObjectResult>();

        // ── KPI = drill-down: the complete server count for each state equals window + query, scenario for scenario ──
        foreach (var (name, filter, expected) in states.Take(6))
        {
            var counts = (await controller.DiscoverCounts(new S.CountRequest("import:big8", null, null, stored.DiscoveryId, filter, enrichment, WithWork: true), x.Discovery, default))
                .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<S.CountResponse>().Subject;
            var local = S.Apply(windowItems, filter).Shown.Count;
            var beyond = await QueryAsync(controller, x, stored, filter, enrichment, 0, 1, []);
            counts.Counts.Shown.Should().Be(local + beyond.Total, $"{name}: the KPI the page shows = what the drill-down lists");
        }
        WritePerformance("r8-5000-complete-filter", stored.Candidates.Count, timings, []);
        timings["query-first-page-max"].Should().BeLessThan(10_000, "guard against pathological growth (same guard as Round 7's search), not a benchmark");
    }

    private static async Task<S.QueryResponse> QueryAsync(TestPlanSuggestionsController controller, Stack x, ScenarioDiscoveryResult stored, S.Filter filter,
        S.Enrichment enrichment, int skip, int take, string[] held) =>
        (await controller.DiscoverQuery(new S.QueryRequest("import:big8", null, null, stored.DiscoveryId, filter, enrichment, WithWork: true, skip, take, held), x.Discovery, default))
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<S.QueryResponse>().Subject;

    /// <summary>Every page of a server query, as the page walks it («Vis flere»: skip += page size until no more), with the first page's total.</summary>
    private static async Task<(List<DiscoveredScenario> Items, int Total)> QueryAllAsync(TestPlanSuggestionsController controller, Stack x, ScenarioDiscoveryResult stored,
        S.Filter filter, S.Enrichment enrichment, int take, string[] held)
    {
        var items = new List<DiscoveredScenario>();
        int? total = null;
        for (var skip = 0; ; skip += take)
        {
            var page = await QueryAsync(controller, x, stored, filter, enrichment, skip, take, held);
            total ??= page.Total;
            page.Total.Should().Be(total, "the total never depends on the page");
            items.AddRange(page.Items);
            if (!page.HasMore) return (items, total.Value);
            page.Items.Should().HaveCount(take, "a page that is not the last is full");
        }
    }
}
