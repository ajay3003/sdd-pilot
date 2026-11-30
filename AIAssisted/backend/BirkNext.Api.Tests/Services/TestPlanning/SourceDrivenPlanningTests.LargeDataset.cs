using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Controllers;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// V4 round 7 (2026-11-29) — LARGE DATASET, FILTER PARITY AND SCALABILITY through the real pipeline (fresh migrated PostgreSQL, Source Analysis
/// snapshot, specification catalog, discovery store, controller). A deterministic 5,000-scenario fixture whose shape is chosen so that the filters
/// land exactly on the boundaries 0/1/24/25/26/99/100/101/1999/2000/2001/2500/5000. The ORACLE is the generator below (how many scenarios each
/// story, module, priority and requirement was written with) — never the counting, search or paging code under test.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    /// <summary>One user story of the fixture: its specification, size, priority. Requirements are assigned by global position (see <see cref="Fr"/>).</summary>
    private sealed record LargeStory(string Module, string SpecPath, int Number, int Size, string Priority);

    private static readonly LargeStory[] LargeStories = BuildLargeStories();

    private static LargeStory[] BuildLargeStories()
    {
        var list = new List<LargeStory>();
        string[] cycle = ["P1", "P2", "P3"];
        int[] intake = [1, 24, 25, 26, 99, 100, 101];                    // 376: the small boundaries, each its own story
        for (var i = 0; i < intake.Length; i++) list.Add(new("Alpha", "Alpha/specs/001-intake/spec.md", i + 1, intake[i], cycle[i % 3]));
        list.Add(new("Alpha", "Alpha/specs/002-review/spec.md", 1, 2124, "P2"));   // Alpha = 2,500
        list.Add(new("Beta", "Beta/specs/001-billing/spec.md", 1, 2000, "P3"));    // Beta = 2,000 (the window size)
        list.Add(new("Gamma", "Gamma/specs/001-archive/spec.md", 1, 500, "P1"));   // Gamma = 500
        return [.. list];
    }

    private const int LargeTotal = 5000;

    /// <summary>Requirement by global position: the first 2,001 name FR-001, the next 1,999 FR-002, the last 1,000 FR-003 (FR-999: none).</summary>
    private static string Fr(int global) => global < 2001 ? "FR-001" : global < 4000 ? "FR-002" : "FR-003";

    /// <summary>The fixture's specification documents (one per path, stories in order), and per story the global index of its first scenario.</summary>
    private static (List<(string Path, string Text)> Documents, Dictionary<LargeStory, int> FirstGlobal) LargeDocuments()
    {
        var first = new Dictionary<LargeStory, int>();
        var global = 0;
        var documents = new List<(string, string)>();
        foreach (var spec in LargeStories.GroupBy(s => s.SpecPath))
        {
            var b = new StringBuilder($"# Feature Specification: {spec.Key}\n\n## User Scenarios & Testing\n\n");
            foreach (var story in spec)
            {
                first[story] = global;
                b.Append($"### User Story {story.Number} - {story.Module} part {story.Number} (Priority: {story.Priority})\n\n**Acceptance Scenarios**:\n\n");
                for (var i = 0; i < story.Size; i++, global++)
                    b.Append($"{i + 1}. **Given** case {story.Module}-{story.Number}-{i} in {spec.Key}, **When** the officer handles case {story.Module}-{story.Number}-{i}, "
                        + $"**Then** case {story.Module}-{story.Number}-{i} is recorded ({Fr(global)}).\n");
                b.Append('\n');
            }
            b.Append("## Requirements\n\n### Functional Requirements\n\n- **FR-001**: System MUST record a case.\n- **FR-002**: System MUST keep a record.\n- **FR-003**: System MUST archive a record.\n");
            documents.Add((spec.Key, b.ToString()));
        }
        global.Should().Be(LargeTotal, "fixture premise");
        return (documents, first);
    }

    private static readonly int[] Boundaries = [0, 1, 24, 25, 26, 99, 100, 101, 1999, 2000, 2001, 2500, 5000];

    [Fact]
    public async Task V4_R7_5000_scenarios_filters_counts_search_paging_and_fetch_by_id_agree_with_the_fixture_oracle()
    {
        var timings = new Dictionary<string, long>();
        var clock = Stopwatch.StartNew();
        var (documents, firstGlobal) = LargeDocuments();
        var snapshot = await ImportVersionAsync("big5k", "repo:v4-r7-large", 'k', DateTimeOffset.UtcNow.AddDays(-1), [.. documents]);
        timings["import"] = clock.ElapsedMilliseconds;
        await using var db = Context();
        var x = Services(db);
        clock.Restart();
        var stored = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:big5k", ProjectName = "Big", SnapshotId = snapshot, MemberSnapshotIds = [snapshot] }, default);
        timings["discover"] = clock.ElapsedMilliseconds;

        // ── Fixture premises: every scenario imported once, with its story, module, priority and requirement as written ──
        var acceptance = stored.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngine.Specification && c.Story is not null).ToList();
        acceptance.Should().HaveCount(LargeTotal);
        acceptance.Select(c => c.CandidateId).Should().OnlyHaveUniqueItems();
        acceptance.Select(c => c.SourceIdentity).Should().OnlyHaveUniqueItems("every scenario has its own Given/When");
        string KeyOf(LargeStory s) => acceptance.First(c => c.Story!.SpecificationPath == s.SpecPath && c.Story.StoryId == $"US{s.Number}").Story!.Key;
        var keys = LargeStories.ToDictionary(s => s, KeyOf);
        keys.Values.Should().OnlyHaveUniqueItems();
        foreach (var s in LargeStories)
        {
            var mine = acceptance.Where(c => c.Story!.Key == keys[s]).ToList();
            mine.Should().HaveCount(s.Size, $"story {s.SpecPath} US{s.Number}");
            mine.Should().OnlyContain(c => ScenarioSearchFilter.ModuleOf(c) == s.Module && c.Story!.Priority == s.Priority);
        }
        foreach (var fr in new[] { "FR-001", "FR-002", "FR-003" })
            acceptance.Count(c => c.RequirementIds.Contains(fr)).Should().Be(Enumerable.Range(0, LargeTotal).Count(g => Fr(g) == fr), $"{fr} as written");

        // A requirement a specification declares but none of its scenarios names is its own candidate (requirement:{spec}|{FR}). From the
        // generator: per specification, the declared FR-001..FR-003 minus those its scenarios name.
        var uncovered = LargeStories.GroupBy(s => s.SpecPath).SelectMany(spec =>
        {
            var named = spec.SelectMany(s => Enumerable.Range(firstGlobal[s], s.Size)).Select(Fr).ToHashSet();
            return new[] { "FR-001", "FR-002", "FR-003" }.Where(fr => !named.Contains(fr)).Select(fr => (Spec: spec.Key, Fr: fr));
        }).ToList();
        var requirementCandidates = stored.Candidates.Where(c => c.Story is null && c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal)).ToList();
        requirementCandidates.Select(c => c.CanonicalKey).Should().BeEquivalentTo(uncovered.Select(u => $"requirement:{u.Spec}|{u.Fr}"),
            "exactly the declared requirements no scenario of their specification names");
        stored.Candidates.Should().HaveCount(LargeTotal + uncovered.Count, "the complete population: 5,000 scenarios + the uncovered requirements, nothing else");
        int UncoveredOf(string? fr) => fr is null ? 0 : uncovered.Count(u => u.Fr == fr);
        var window = TestScenarioDiscoveryEngine.Window(stored);
        window.Candidates.Count.Should().Be(TestScenarioDiscoveryEngine.MaxCandidates, "the page window holds 2,000");
        window.NotKept.Should().Be(stored.Candidates.Count - TestScenarioDiscoveryEngine.MaxCandidates, "the rest is counted, not dropped");
        var windowIds = window.Candidates.Select(c => c.CandidateId).ToHashSet(StringComparer.Ordinal);

        // ── The oracle: expected matches per filter, from the generator only ──
        var oracle = new List<(string Name, ScenarioSearchFilter Filter, int Expected)>
        {
            ("requirement FR-999", new(Requirement: "FR-999"), 0),
            ("requirement FR-001", new(Requirement: "FR-001"), 2001),
            ("requirement FR-002", new(Requirement: "FR-002"), 1999),
            ("requirement FR-003", new(Requirement: "FR-003"), 1000),
            ("module Alpha", new() { Module = "Alpha" }, 2500),
            ("module Beta", new() { Module = "Beta" }, 2000),
            ("module Gamma", new() { Module = "Gamma" }, 500),
        };
        foreach (var s in LargeStories) oracle.Add(($"story {s.Module}/{s.SpecPath.Split('/')[2]} US{s.Number}", new(Story: keys[s]), s.Size));
        foreach (var p in new[] { "P1", "P2", "P3" }) oracle.Add(($"priority {p}", new(Priority: p), LargeStories.Where(s => s.Priority == p).Sum(s => s.Size)));
        // Combined filters (hierarchical scope: module → story; module × requirement), from the generator.
        var gamma = LargeStories.Single(s => s.Module == "Gamma");
        oracle.Add(("module Gamma × story Gamma US1", new(Story: keys[gamma]) { Module = "Gamma" }, 500));
        oracle.Add(("module Beta × story Gamma US1", new(Story: keys[gamma]) { Module = "Beta" }, 0));
        oracle.Add(("module Gamma × FR-003", new(Requirement: "FR-003") { Module = "Gamma" },
            Enumerable.Range(firstGlobal[gamma], gamma.Size).Count(g => Fr(g) == "FR-003")));
        Boundaries.Except([5000]).Where(b => oracle.All(o => o.Expected != b)).Should().BeEmpty("every boundary below 5,000 is hit by a filter");

        var controller = new TestPlanSuggestionsController(x.Plans, null!);
        var work = await x.Plans.WorkQueuesAsync("import:big5k", stored.DiscoveryId, default);
        var byId = work.Items.ToDictionary(w => w.CandidateId, StringComparer.Ordinal);
        long searchMs = 0;
        var parity = new List<object>();
        foreach (var (name, filter, expected) in oracle)
        {
            // Acceptance matches in the complete population (oracle check of the shared filter itself).
            acceptance.Count(filter.Matches).Should().Be(expected, $"{name}: the filter over all 5,000");

            // The page's composition: what the window holds + what the server search finds beyond it (discover/search: fromIndex = window size).
            var inWindow = window.Candidates.Count(c => c.Story is not null && filter.Matches(c));
            clock.Restart();
            var page = (await controller.SearchDiscovery("import:big5k", null, null, 0, 200, x.Discovery, default, story: filter.Story, requirement: filter.Requirement,
                priority: filter.Priority, module: filter.Module)).Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<ScenarioSearchPage>().Subject;
            searchMs = Math.Max(searchMs, clock.ElapsedMilliseconds);
            var beyond = AllPages(controller, x, filter, 200);
            beyond.Should().HaveCount(page.Total, $"{name}: paging returns every match the total names");
            beyond.Select(c => c.CandidateId).Should().OnlyHaveUniqueItems($"{name}: no match twice across pages");
            beyond.Should().NotContain(c => windowIds.Contains(c.CandidateId), $"{name}: the search starts after the window");
            (inWindow + beyond.Count(c => c.Story is not null)).Should().Be(expected, $"{name}: window + server search = the complete population");

            // KPI = backend = drill-down: the server counts with the page's filter equal the oracle.
            if (filter.Module is null)
            {
                var counts = await CountsAsync(controller, x, stored, new S.Filter(Story: filter.Story, Requirement: filter.Requirement, Priority: filter.Priority));
                counts.Counts.Shown.Should().Be(expected + UncoveredOf(filter.Story is null && filter.Priority is null ? filter.Requirement : null),
                    $"{name}: the count the page shows (scenarios + uncovered-requirement candidates naming it)");
            }
            parity.Add(new { name, expected, inWindow, beyond = beyond.Count, total = page.Total });
        }
        timings["search-max"] = searchMs;

        // ── Counts over the complete population (KPI identity): per story, and the unfiltered population ──
        clock.Restart();
        var all = await CountsAsync(controller, x, stored, new S.Filter());
        timings["counts"] = clock.ElapsedMilliseconds;
        all.Counts.Population.Should().Be(stored.Candidates.Count);
        foreach (var s in LargeStories)
        {
            var c = all.Counts.Stories[keys[s]];
            (c.Manual + c.Technical + c.Both).Should().Be(s.Size, $"story {s.SpecPath} US{s.Number}");
        }
        // Parity with the page engine over every stored candidate (one engine: the server runs the page's code).
        var everything = S.Enrich(S.Items(stored.Candidates, byId), new S.Enrichment());
        all.Counts.Should().BeEquivalentTo(S.CountsOf(everything, new S.Filter()));

        // ── Paging and sorting: stable, gap-free and duplicate-free at page sizes 1, 24, 25, 26, 99, 100, 101 and 200 (the server's maximum) ──
        var gammaFilter = new ScenarioSearchFilter(Story: keys[gamma]);
        var reference = AllPages(controller, x, gammaFilter, 200).Select(c => c.CandidateId).ToList();
        reference.Should().HaveCount(500);
        foreach (var size in new[] { 1, 24, 25, 26, 99, 100, 101 })
            AllPages(controller, x, gammaFilter, size).Select(c => c.CandidateId).Should().Equal(reference, $"page size {size}: same order, nothing missing or repeated");
        var after = Search(controller, x, gammaFilter, 500, 25);
        (after.Items.Count, after.HasMore).Should().Be((0, false), "a page after the last is empty");
        reference.Should().Equal(AllPages(controller, x, gammaFilter, 200).Select(c => c.CandidateId), "two identical searches give the same order");

        // ── Fetch by id beyond the window (plans, links, selections): the server answers at most 200 ids per request; the client sends 150 ──
        var far = acceptance.Where(c => !windowIds.Contains(c.CandidateId)).Take(450).Select(c => c.CandidateId).ToList();
        far.Should().HaveCount(450);
        var fetched = new List<DiscoveredScenario>();
        foreach (var chunk in far.Chunk(150))
            fetched.AddRange((await controller.DiscoveryCandidates("import:big5k", null, chunk, x.Discovery, default)).Should().BeOfType<OkObjectResult>().Subject.Value
                .Should().BeAssignableTo<List<DiscoveredScenario>>().Subject);
        fetched.Select(c => c.CandidateId).Should().BeEquivalentTo(far, "every requested scenario beyond the window is returned");
        var capped = (await controller.DiscoveryCandidates("import:big5k", null, [.. far.Take(201)], x.Discovery, default)).Should().BeOfType<OkObjectResult>().Subject.Value
            .Should().BeAssignableTo<List<DiscoveredScenario>>().Subject;
        capped.Should().HaveCount(200, "the server's documented per-request limit (the client chunks below it)");
        // By source identity too (stable across imports).
        var byIdentity = (await controller.DiscoveryCandidates("import:big5k", null, [.. acceptance.Skip(4990).Select(c => c.SourceIdentity)], x.Discovery, default))
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeAssignableTo<List<DiscoveredScenario>>().Subject;
        byIdentity.Should().HaveCount(10);

        WritePerformance("r7-5000", stored.Candidates.Count, timings, parity);
        timings["discover"].Should().BeLessThan(120_000, "a 5,000-scenario discovery completes (guard against pathological growth, not a benchmark)");
        timings["search-max"].Should().BeLessThan(10_000);
        timings["counts"].Should().BeLessThan(30_000);
    }

    private static ScenarioSearchPage Search(TestPlanSuggestionsController controller, Stack x, ScenarioSearchFilter f, int skip, int take) =>
        (ScenarioSearchPage)((OkObjectResult)controller.SearchDiscovery("import:big5k", null, null, skip, take, x.Discovery, default,
            story: f.Story, requirement: f.Requirement, priority: f.Priority, module: f.Module).GetAwaiter().GetResult()).Value!;

    /// <summary>Every page of a server search, as a client walks it (skip += page size until no more).</summary>
    private static List<DiscoveredScenario> AllPages(TestPlanSuggestionsController controller, Stack x, ScenarioSearchFilter f, int take)
    {
        var items = new List<DiscoveredScenario>();
        for (var skip = 0; ; skip += take)
        {
            var page = Search(controller, x, f, skip, take);
            items.AddRange(page.Items);
            if (!page.HasMore) return items;
            page.Items.Should().HaveCount(Math.Min(take, 200), "a page that is not the last is full");
        }
    }

    private static async Task<S.CountResponse> CountsAsync(TestPlanSuggestionsController controller, Stack x, ScenarioDiscoveryResult stored, S.Filter filter) =>
        (await controller.DiscoverCounts(new S.CountRequest("import:big5k", null, null, stored.DiscoveryId, filter, new S.Enrichment(), WithWork: true), x.Discovery, default))
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<S.CountResponse>().Subject;

    /// <summary>Timings and parity rows for the report, written only when BIRKNEXT_PERF_OUT names a directory (never into the repository).</summary>
    private static void WritePerformance(string name, int population, Dictionary<string, long> timings, List<object> parity)
    {
        if (Environment.GetEnvironmentVariable("BIRKNEXT_PERF_OUT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".json"), JsonSerializer.Serialize(new { name, population, timingsMs = timings, parity }, new JsonSerializerOptions { WriteIndented = true }));
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(5000)]
    public async Task V4_R7_performance_discovery_counts_and_search_at_scale(int size)
    {
        var b = new StringBuilder("# Feature Specification: Scale\n\n## User Scenarios & Testing\n\n### User Story 1 - Scale (Priority: P1)\n\n**Acceptance Scenarios**:\n\n");
        for (var i = 0; i < size; i++) b.Append($"{i + 1}. **Given** item {i}, **When** the officer opens item {i}, **Then** item {i} is shown (FR-001).\n");
        b.Append("\n## Requirements\n\n### Functional Requirements\n\n- **FR-001**: System MUST show an item.\n");
        var key = $"import:perf{size}";
        var snapshot = await ImportVersionAsync($"perf{size}", $"repo:v4-r7-perf-{size}", 'p', DateTimeOffset.UtcNow.AddDays(-1), ("specs/001-scale/spec.md", b.ToString()));
        await using var db = Context();
        var x = Services(db);
        var timings = new Dictionary<string, long>();
        var clock = Stopwatch.StartNew();
        var stored = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = key, ProjectName = "Perf", SnapshotId = snapshot, MemberSnapshotIds = [snapshot] }, default);
        timings["discover"] = clock.ElapsedMilliseconds;
        clock.Restart();
        var again = await x.Discovery.LastAsync(key, null, default, null);
        timings["last-stored"] = clock.ElapsedMilliseconds;
        again!.DiscoveryId.Should().Be(stored.DiscoveryId);
        var controller = new TestPlanSuggestionsController(x.Plans, null!);
        clock.Restart();
        var counts = (await controller.DiscoverCounts(new S.CountRequest(key, null, null, stored.DiscoveryId, new S.Filter(), new S.Enrichment(), WithWork: true), x.Discovery, default))
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<S.CountResponse>().Subject;
        timings["counts"] = clock.ElapsedMilliseconds;
        counts.Counts.Population.Should().Be(stored.Candidates.Count);
        stored.Candidates.Count(c => c.Story is not null).Should().Be(size);
        clock.Restart();
        var search = (ScenarioSearchPage)((OkObjectResult)await controller.SearchDiscovery(key, null, "item", 0, 40, x.Discovery, default)).Value!;
        timings["search"] = clock.ElapsedMilliseconds;
        search.Total.Should().Be(Math.Max(0, size - TestScenarioDiscoveryEngine.MaxCandidates), "the words match every scenario; the search covers those beyond the window");
        WritePerformance($"r7-perf-{size}", stored.Candidates.Count, timings, []);
        timings["discover"].Should().BeLessThan(120_000);
    }
}
