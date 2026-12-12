using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// V4 round 5 (2026-11-29) — DEF-V4-R4-04: a Manuell/Teknisk/Begge choice must follow its scenario whatever discovery scope was run, and a
/// discovery of one document must never replace the project's population. The candidates are built by the production specification parser and
/// discovery finalisation — exactly as a project-wide discovery (each file its own scope) and a one-document discovery (the module label as scope)
/// build them — while every expected value is written here from the fixture (the oracle), never computed by the code under test.
/// <para>Fixture: module Lyra/Orders, specification 001-checkout with D1 (spec.md) and D2 (payments.md); both number their scenarios US1/AC1 and
/// US1/AC2 but describe different situations; module Lyra/Billing has D3 with its own US1/AC1.</para>
/// </summary>
public sealed class ScenarioIdentityScopeTests : IDisposable
{
    private const string Project = "import:lyra-v1", Snapshot = "s1";
    private const string D1 = "Lyra/Orders/specs/001-checkout/spec.md", D2 = "Lyra/Orders/specs/001-checkout/payments.md", D3 = "Lyra/Billing/specs/001-invoices/spec.md";
    private const string ModuleLabel = "Module Lyra/Orders";

    private static string Spec(string title, string given1, string given2) => $"""
        # Feature Specification: {title}

        ## User Scenarios & Testing

        ### User Story 1 - {title} (Priority: P1)

        **Acceptance Scenarios**:

        1. **Given** {given1}, **When** the tester runs the check, **Then** the {title} result is shown.
        2. **Given** {given2}, **When** the tester runs the check, **Then** the {title} result is refused.
        """;

    private static readonly string MdD1 = Spec("Checkout", "a basket with two items", "an expired basket");
    private static readonly string MdD2 = Spec("Payments", "a card payment", "a refused card");
    private static readonly string MdD3 = Spec("Invoices", "a paid order", "an unpaid order");

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly ScenarioDiscoveryCache _cache = new();
    public void Dispose() => _db.Dispose();

    // ── Discoveries as production builds them ────────────────────────────────────────────────────────────────────────────────────────────────

    private static List<DiscoveredScenario> Candidates(params (string Path, string Markdown, string Scope)[] files) =>
        [.. D.Finalize(Project, Snapshot, [.. files.SelectMany(f => D.FromSpecification(Project, SpecificationEvidenceBuilder.Build(f.Path, f.Markdown, f.Scope)).Candidates)], [])
            .Where(c => c.CanonicalKey.StartsWith("scenario:", StringComparison.Ordinal))];

    /// <summary>Finn og forstå at «Alle moduler»: every file, each its own scope (ScenarioSourceBasisResolver for several files).</summary>
    private static ScenarioDiscoveryResult Complete(DateTimeOffset at, string id = "complete", string snapshot = Snapshot) => new()
    {
        DiscoveryId = id, ProjectKey = Project, SnapshotKey = snapshot, SelectionScope = "|" + DiscoveryScope.AllSpecifications, DiscoveredAt = at,
        Candidates = Candidates((D1, MdD1, D1), (D2, MdD2, D2), (D3, MdD3, D3)),
    };

    /// <summary>Finn og forstå with one document selected: that file only, scoped by the module label (the browser's scope).</summary>
    private static ScenarioDiscoveryResult Document(string path, string markdown, DateTimeOffset at, string snapshot = Snapshot) => new()
    {
        DiscoveryId = "doc-" + path + at.Ticks, ProjectKey = Project, SnapshotKey = snapshot, SelectionScope = $"{ModuleLabel.ToLowerInvariant()}|{path.ToLowerInvariant()}",
        DiscoveredAt = at, Candidates = Candidates((path, markdown, ModuleLabel)),
    };

    private static DiscoveredScenario Of(ScenarioDiscoveryResult r, string path, string given) =>
        r.Candidates.Single(c => ScenarioDecisionIdentity.InSpecification(c, path) && c.Preconditions.Any(p => p.Contains(given, StringComparison.OrdinalIgnoreCase)));

    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    // ── Identity ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ID01_ID02_ID17_the_source_identity_is_the_same_in_every_scope_while_the_candidate_id_is_not_and_duplicate_numbers_stay_distinct()
    {
        var complete = Complete(T0);
        var docD1 = Document(D1, MdD1, T0.AddMinutes(1));
        var docD2 = Document(D2, MdD2, T0.AddMinutes(2));
        var d1InComplete = Of(complete, D1, "two items");
        var d1InDoc = Of(docD1, D1, "two items");
        var d2InDoc = Of(docD2, D2, "card payment");

        d1InDoc.SourceIdentity.Should().Be(d1InComplete.SourceIdentity, "ID-01: the stable identity does not depend on the discovery's scope");
        d1InDoc.CandidateId.Should().NotBe(d1InComplete.CandidateId, "the root cause: the candidate id is selection-dependent (module label vs file)");
        d2InDoc.CandidateId.Should().Be(d1InDoc.CandidateId, "the same US1/AC1 of D1 and D2 get the SAME candidate id in one-document discoveries");
        d2InDoc.SourceIdentity.Should().NotBe(d1InDoc.SourceIdentity, "ID-02/ID-17: but they are different scenarios");
        Of(complete, D2, "card payment").CandidateId.Should().NotBe(d1InComplete.CandidateId, "in the complete discovery each file keys its own");
    }

    [Fact]
    public void ID13_an_old_choice_resolves_only_within_its_own_document_and_an_ambiguous_one_is_never_applied()
    {
        var docD1 = Document(D1, MdD1, T0);
        var docD2 = Document(D2, MdD2, T0.AddMinutes(1));
        var sharedId = Of(docD1, D1, "two items").CandidateId; // the same id names D1's and D2's US1/AC1
        ScenarioDecisionIdentity.Resolve(sharedId, null, D1, [docD1, docD2]).Should().Be((Of(docD1, D1, "two items").SourceIdentity, ScenarioDecisionIdentity.State.Resolved));
        ScenarioDecisionIdentity.Resolve(sharedId, null, D2, [docD1, docD2]).Should().Be((Of(docD2, D2, "card payment").SourceIdentity, ScenarioDecisionIdentity.State.Resolved));

        // Two scenarios of ONE document under one candidate id (an identity changed between discoveries): never guessed.
        var changed = docD1 with { DiscoveryId = "changed", Candidates = [.. docD1.Candidates.Select(c => c.CandidateId == sharedId ? c with { SourceIdentity = "tss-other" } : c)] };
        ScenarioDecisionIdentity.Resolve(sharedId, null, D1, [docD1, changed]).State.Should().Be(ScenarioDecisionIdentity.State.Ambiguous);
        var doc = new StoryGroupingDocument { SpecificationPath = D1, TestKinds = [new() { ScenarioId = sharedId, Kind = ScenarioTestKind.Technical, By = "t", At = T0 }] };
        var marked = ScenarioDecisionIdentity.WithIdentities(doc, [docD1, changed]);
        marked.TestKinds.Single().IdentityAmbiguous.Should().BeTrue();
        StoryGroupingEngine.TestKindDecision(marked, sharedId, Of(docD1, D1, "two items").SourceIdentity).Should().BeNull("an ambiguous old choice is not applied");
        StoryGroupingEngine.TestKindDecisions(marked).Should().BeEmpty();
    }

    [Fact]
    public void A_choice_is_found_by_identity_under_any_candidate_id_and_a_later_reset_under_another_id_wins()
    {
        var complete = Complete(T0);
        var docD1 = Document(D1, MdD1, T0.AddMinutes(1));
        var inComplete = Of(complete, D1, "two items");
        var inDoc = Of(docD1, D1, "two items");
        var doc = new StoryGroupingDocument
        {
            SpecificationPath = D1,
            TestKinds = [new() { ScenarioId = inDoc.CandidateId, SourceIdentity = inDoc.SourceIdentity, Kind = ScenarioTestKind.Both, By = "t", At = T0 }],
        };
        StoryGroupingEngine.TestKindDecision(doc, inComplete.CandidateId, inComplete.SourceIdentity)!.Kind.Should().Be(ScenarioTestKind.Both, "found from the complete discovery's id");
        StoryGroupingEngine.TestKindDecisionsByIdentity(doc)[inComplete.SourceIdentity].Should().Be(ScenarioTestKind.Both);
        // A choice under the same candidate id for ANOTHER identity is not this scenario's.
        StoryGroupingEngine.TestKindDecision(doc, inDoc.CandidateId, "tss-someone-else").Should().BeNull();

        var reset = doc with { TestKinds = [.. doc.TestKinds, new() { ScenarioId = inComplete.CandidateId, SourceIdentity = inComplete.SourceIdentity, Kind = null, By = "t", At = T0.AddMinutes(5) }] };
        StoryGroupingEngine.TestKindDecision(reset, inDoc.CandidateId, inDoc.SourceIdentity).Should().BeNull("the later return to the suggestion wins");
        StoryGroupingEngine.TestKindDecisionsByIdentity(reset)[inDoc.SourceIdentity].Should().BeNull("kept as a reset, so an older choice is never revived");
    }

    // ── Population ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ID03_ID08_ID09_ID10_a_document_discovery_never_replaces_the_project_population()
    {
        var complete = Complete(T0);
        _cache.Store(complete);
        _cache.Store(Document(D1, MdD1, T0.AddMinutes(1)));
        _cache.Latest(Project)!.Candidates.Should().HaveCount(2, "the newest discovery is the one-document one (the page's own)");
        var population = _cache.ProjectPopulation(Project)!;
        population.DiscoveryId.Should().Be("complete", "ID-03: the project population stays complete");
        Paths(population).Should().BeEquivalentTo([D1, D2, D3], "ID-04/ID-08: every document of every module");

        _cache.Store(Document(D1, MdD1, T0.AddMinutes(2)));
        _cache.Store(Document(D1, MdD1, T0.AddMinutes(3)));
        _cache.ProjectPopulation(Project)!.DiscoveryId.Should().Be("complete", "ID-10: repeated partial discoveries change nothing");

        _cache.Store(Complete(T0.AddMinutes(4), "complete-2"));
        _cache.ProjectPopulation(Project)!.DiscoveryId.Should().Be("complete-2", "ID-09: a newer complete discovery is the population");
    }

    [Fact]
    public void ID24_a_newer_source_version_is_never_hidden_behind_an_older_complete_population()
    {
        _cache.Store(Complete(T0));
        var newer = Document(D1, MdD1, T0.AddMinutes(1), snapshot: "s2");
        _cache.Store(newer);
        _cache.ProjectPopulation(Project)!.DiscoveryId.Should().Be(newer.DiscoveryId, "another source version: the newest result of that version, not old data");
        _cache.Store(Complete(T0.AddMinutes(2), "complete-s2", snapshot: "s2"));
        _cache.ProjectPopulation(Project)!.DiscoveryId.Should().Be("complete-s2");
    }

    [Fact]
    public void ID18_a_complete_scope_is_only_the_one_without_a_selected_document()
    {
        DiscoveryScope.IsComplete("|*").Should().BeTrue();
        // 2026-12-12: since 2026-12-06 a module's discovery keeps only that module's scenarios, so it is not the project's population.
        DiscoveryScope.IsComplete("module lyra/orders|*").Should().BeFalse("a module discovery holds only that module's scenarios");
        DiscoveryScope.IsComplete("module lyra/orders|lyra/orders/specs/001-checkout/spec.md").Should().BeFalse();
        DiscoveryScope.IsComplete(null).Should().BeTrue("older results predate scopes and were project-wide");
    }

    private static IEnumerable<string> Paths(ScenarioDiscoveryResult r) =>
        r.Candidates.Select(c => c.Story!.SpecificationPath!).Distinct(StringComparer.Ordinal);

    // ── Stored choices (story grouping service) ──────────────────────────────────────────────────────────────────────────────────────────────

    private StoryGroupingService Service() => new(_db, TimeProvider.System, NullLogger<StoryGroupingService>.Instance, _cache);

    private static StoryGroupingChangeRequest Choose(int revision, string scenarioId, ScenarioTestKind? kind, string? browserIdentity = null) => new()
    {
        ExpectedRevision = revision,
        Operations = [new StoryGroupingOperation { Kind = StoryGroupingOperationKind.SetScenarioTestKind, ScenarioId = scenarioId, TestKind = kind, SourceIdentity = browserIdentity, DisplayId = scenarioId }],
    };

    [Fact]
    public async Task ID05_ID06_ID07_a_choice_made_in_a_one_document_discovery_is_stored_with_its_identity_and_holds_in_every_scope()
    {
        var complete = Complete(T0);
        var docD1 = Document(D1, MdD1, T0.AddMinutes(1));
        var docD2 = Document(D2, MdD2, T0.AddMinutes(2));
        _cache.Store(complete); _cache.Store(docD1); _cache.Store(docD2);
        var technical = Of(docD1, D1, "two items");   // chosen while D1 was selected
        var both = Of(docD2, D2, "card payment");      // chosen while D2 was selected — the SAME candidate id as `technical`
        var manual = Of(complete, D3, "a paid order");   // chosen at «Alle moduler»

        var s1 = await Service().ApplyAsync(Project, D1, Choose(0, technical.CandidateId, ScenarioTestKind.Technical), "t", default);
        await Service().ApplyAsync(Project, D2, Choose(0, both.CandidateId, ScenarioTestKind.Both), "t", default);
        await Service().ApplyAsync(Project, D3, Choose(0, manual.CandidateId, ScenarioTestKind.Manual), "t", default);

        s1.TestKinds.Single().SourceIdentity.Should().Be(technical.SourceIdentity, "the server stores the identity of the scenario the id names in D1");
        // Read back from the complete discovery's ids: each choice follows its own scenario.
        var d1 = await Service().GetAsync(Project, D1, default);
        var d2 = await Service().GetAsync(Project, D2, default);
        var d3 = await Service().GetAsync(Project, D3, default);
        StoryGroupingEngine.TestKindDecision(d1, Of(complete, D1, "two items").CandidateId, technical.SourceIdentity)!.Kind.Should().Be(ScenarioTestKind.Technical, "ID-05");
        StoryGroupingEngine.TestKindDecision(d2, Of(complete, D2, "card payment").CandidateId, both.SourceIdentity)!.Kind.Should().Be(ScenarioTestKind.Both, "ID-06");
        StoryGroupingEngine.TestKindDecision(d3, Of(complete, D3, "a paid order").CandidateId, manual.SourceIdentity)!.Kind.Should().Be(ScenarioTestKind.Manual, "ID-07");
        StoryGroupingEngine.TestKindDecision(d1, Of(complete, D1, "expired").CandidateId, Of(complete, D1, "expired").SourceIdentity).Should().BeNull("AC2 of D1 was never chosen");
    }

    [Fact]
    public async Task An_old_choice_without_an_identity_is_given_its_unique_identity_when_read_and_the_stored_document_is_unchanged()
    {
        var docD1 = Document(D1, MdD1, T0);
        _cache.Store(docD1);
        var scenario = Of(docD1, D1, "two items");
        // As stored before round 5: no identity (written directly: this is the legacy data the change must read).
        var legacy = new StoryGroupingDocument { ProjectKey = Project, SpecificationPath = D1, Revision = 1,
            TestKinds = [new() { ScenarioId = scenario.CandidateId, Kind = ScenarioTestKind.Technical, By = "t", At = T0 }] };
        var json = System.Text.Json.JsonSerializer.Serialize(legacy, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        _db.StoryGroupings.Add(new StoryGroupingRecord { Id = Guid.NewGuid(), ProjectKey = Project, SpecificationPath = D1, Revision = 1, ContentJson = json, UpdatedBy = "t", UpdatedAt = T0 });
        await _db.SaveChangesAsync();
        _cache.Store(Complete(T0.AddMinutes(1)));

        var read = await Service().GetAsync(Project, D1, default);
        read.TestKinds.Single().SourceIdentity.Should().Be(scenario.SourceIdentity, "resolved uniquely within D1 (read-time)");
        StoryGroupingEngine.TestKindDecision(read, Of(Complete(T0), D1, "two items").CandidateId, scenario.SourceIdentity)!.Kind.Should().Be(ScenarioTestKind.Technical);
        (await _db.StoryGroupings.AsNoTracking().SingleAsync()).ContentJson.Should().Be(json, "nothing is rewritten or migrated");
    }
}
