using BirkNext.Api.Data;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Technical Testing V3 (2026-11-28) — IMP-01…IMP-14: an explicit Manuell/Teknisk/Begge decision survives a newer import of the SAME application
/// when the scenario's source identity is found again, and never otherwise. Imports, discoveries and decisions are stored through the real
/// services (<see cref="ScenarioDiscoveryStore"/>, <see cref="StoryGroupingService"/>); the expected results are written out per test (the
/// fixture is the oracle, never the resolver).
/// </summary>
public sealed class TestKindContinuityTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    public void Dispose() => _db.Dispose();

    private const string Spec = "SkoleService/specs/001-skoleservice/spec.md";
    private const string OtherSpec = "PersonService/specs/001-person/spec.md";
    private const string App = "repo:m2lb";
    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 8, 0, 0, TimeSpan.Zero);

    private StoryGroupingService Grouping() => new(_db, TimeProvider.System, NullLogger<StoryGroupingService>.Instance);

    /// <summary>A scenario as discovery records it: the candidate id is import-specific, the source identity is not.</summary>
    private static DiscoveredScenario Scenario(string project, string identity, string title = "Registrer fravær", string? former = null) => new()
    {
        CandidateId = $"{project}::{identity}", ProjectKey = project, CapabilityId = "specification", Title = title, SourceIdentity = identity,
        FormerIdentities = former is null ? [] : [former],
    };

    /// <summary>One import of an application: its own project key, a source version (analyzed at <paramref name="day"/>) and its scenarios.</summary>
    private async Task ImportAsync(string project, int day, string application = App, params DiscoveredScenario[] scenarios)
    {
        var store = new ScenarioDiscoveryStore(_db, new ScenarioDiscoveryCache());
        await store.SaveAsync(new ScenarioDiscoveryResult
        {
            DiscoveryId = $"d-{project}", ProjectKey = project, SnapshotKey = $"s-{project}", RuleVersion = "test", DiscoveredAt = T0.AddDays(day),
            Candidates = [.. scenarios],
            Basis = new DiscoverySourceBasis
            {
                ApplicationKey = application, Kind = DiscoveryBasisKind.Current,
                Members = [new DiscoverySourceMember { RepositoryKey = application, SnapshotId = Guid.NewGuid(), AnalyzedAt = T0.AddDays(day), ContentFingerprint = $"c-{project}", StateCode = "BASELINE_SELECTED" }],
            },
        }, default);
    }

    private async Task DecideAsync(string project, string scenarioId, ScenarioTestKind? kind, string spec = Spec, string by = "anna")
    {
        var current = await Grouping().GetAsync(project, spec, default);
        await Grouping().ApplyAsync(project, spec, new StoryGroupingChangeRequest
        {
            ExpectedRevision = current.Revision,
            Operations = [new StoryGroupingOperation { Kind = StoryGroupingOperationKind.SetScenarioTestKind, ScenarioId = scenarioId, TestKind = kind, DisplayId = scenarioId }],
        }, by, default);
    }

    private async Task<ScenarioTestKind?> KindAsync(string project, string scenarioId, string spec = Spec) =>
        StoryGroupingEngine.TestKindDecision(await Grouping().GetAsync(project, spec, default), scenarioId)?.Kind;

    [Theory] // IMP-01, IMP-02, IMP-03
    [InlineData(ScenarioTestKind.Manual)]
    [InlineData(ScenarioTestKind.Technical)]
    [InlineData(ScenarioTestKind.Both)]
    public async Task IMP_01_02_03_an_unchanged_scenario_keeps_its_choice_in_a_newer_import(ScenarioTestKind kind)
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"));
        await DecideAsync("v1", "v1::tss-a", kind);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-a"));

        var doc = await Grouping().GetAsync("v2", Spec, default);
        var decision = StoryGroupingEngine.TestKindDecision(doc, "v2::tss-a");
        decision.Should().NotBeNull();
        decision!.Kind.Should().Be(kind);
        decision.InheritedFrom.Should().Be("v1");
        decision.By.Should().Be("anna", "who decided stays visible");
        StoryGroupingEngine.TestKindDecisions(doc).Should().Equal(new Dictionary<string, ScenarioTestKind> { ["v2::tss-a"] = kind });
        doc.TestKinds.Should().BeEmpty("a carried decision is never written into the newer import");
    }

    [Fact] // IMP-04
    public async Task IMP_04_a_changed_expected_result_keeps_the_identity_and_the_choice()
    {
        // A specification scenario's identity is file + Given + When; a changed Then keeps it (the discovery reports the content change separately).
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a", "Registrer fravær — gammel tekst"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Technical);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-a", "Registrer fravær — ny tekst"));
        (await KindAsync("v2", "v2::tss-a")).Should().Be(ScenarioTestKind.Technical);
    }

    [Fact] // IMP-05, IMP-06
    public async Task IMP_05_06_a_removed_scenario_stays_history_and_a_new_scenario_inherits_nothing()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-gone"));
        await DecideAsync("v1", "v1::tss-gone", ScenarioTestKind.Technical);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-new"));

        var doc = await Grouping().GetAsync("v2", Spec, default);
        StoryGroupingEngine.TestKindDecisions(doc).Should().BeEmpty("the new scenario is not the removed one");
        doc.InheritedTestKinds.Should().ContainSingle().Which.Should().Match<InheritedTestKindDecision>(i =>
            i.State == TestKindContinuity.NotInThisImport && i.ScenarioId == null && i.FromScenarioId == "v1::tss-gone" && i.Kind == ScenarioTestKind.Technical);
        (await KindAsync("v1", "v1::tss-gone")).Should().Be(ScenarioTestKind.Technical, "the earlier import keeps its own decision");
    }

    [Fact] // IMP-07, IMP-08
    public async Task IMP_07_08_the_same_title_or_label_with_another_identity_never_inherits()
    {
        // Same title «US1 AC1» in both imports, but the source identity (file + situation) differs: not the same scenario.
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-skole-us1-ac1", "US1 AC1"));
        await DecideAsync("v1", "v1::tss-skole-us1-ac1", ScenarioTestKind.Manual);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-person-us1-ac1", "US1 AC1"));
        (await KindAsync("v2", "v2::tss-person-us1-ac1")).Should().BeNull();
    }

    [Fact] // IMP-07 (document scope)
    public async Task IMP_07_a_decision_of_one_specification_document_never_applies_to_another()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Technical, Spec);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-a"));
        (await Grouping().GetAsync("v2", OtherSpec, default)).InheritedTestKinds.Should().BeEmpty();
    }

    [Fact] // IMP-09
    public async Task IMP_09_a_moved_scenario_is_carried_only_through_a_recorded_former_identity()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-old-path"), Scenario("v1", "tss-b"));
        await DecideAsync("v1", "v1::tss-old-path", ScenarioTestKind.Both);
        await DecideAsync("v1", "v1::tss-b", ScenarioTestKind.Technical);
        // v2: the first scenario carries its earlier identity (proven relationship); the second moved without one (no proof → not carried).
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-new-path", former: "tss-old-path"), Scenario("v2", "tss-b-moved"));
        var doc = await Grouping().GetAsync("v2", Spec, default);
        StoryGroupingEngine.TestKindDecisions(doc).Should().Equal(new Dictionary<string, ScenarioTestKind> { ["v2::tss-new-path"] = ScenarioTestKind.Both });
        doc.InheritedTestKinds.Should().Contain(i => i.FromScenarioId == "v1::tss-b" && i.State == TestKindContinuity.NotInThisImport);
    }

    [Fact] // IMP-10
    public async Task IMP_10_an_ambiguous_identity_is_never_guessed()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Technical);
        // Two scenarios of v2 claim the identity (one directly, one as a former identity).
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-a"), Scenario("v2", "tss-a2", former: "tss-a"));
        var doc = await Grouping().GetAsync("v2", Spec, default);
        StoryGroupingEngine.TestKindDecisions(doc).Should().BeEmpty();
        doc.InheritedTestKinds.Should().ContainSingle(i => i.State == TestKindContinuity.Ambiguous && i.ScenarioId == null);
    }

    [Fact] // IMP-11
    public async Task IMP_11_another_application_never_inherits_a_choice()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Technical);
        await ImportAsync("other", 2, "repo:another-app", Scenario("other", "tss-a"));
        var doc = await Grouping().GetAsync("other", Spec, default);
        doc.InheritedTestKinds.Should().BeEmpty();
        StoryGroupingEngine.TestKindDecisions(doc).Should().BeEmpty();
    }

    [Fact] // IMP-12
    public async Task IMP_12_repeated_imports_and_reads_never_duplicate_or_store_decisions()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Manual);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-a"));
        await ImportAsync("v3", 3, App, Scenario("v3", "tss-a"));
        for (var i = 0; i < 3; i++) await Grouping().GetAsync("v3", Spec, default);

        var doc = await Grouping().GetAsync("v3", Spec, default);
        doc.InheritedTestKinds.Should().ContainSingle(x => x.State == TestKindContinuity.Carried && x.ScenarioId == "v3::tss-a" && x.FromProjectKey == "v1");
        _db.StoryGroupings.AsNoTracking().Count().Should().Be(1, "reading never creates a record in a newer import");
        // A save in v3 (another decision) stores only its own decision, not the carried one.
        await ImportAsync("v3", 3, App, Scenario("v3", "tss-a"), Scenario("v3", "tss-z"));
        await DecideAsync("v3", "v3::tss-z", ScenarioTestKind.Technical);
        _db.StoryGroupings.AsNoTracking().Single(r => r.ProjectKey == "v3").ContentJson.Should().NotContain("v3::tss-a").And.NotContain("inheritedTestKinds\":[{");
        StoryGroupingEngine.TestKindDecisions(await Grouping().GetAsync("v3", Spec, default)).Should().Equal(new Dictionary<string, ScenarioTestKind>
        { ["v3::tss-a"] = ScenarioTestKind.Manual, ["v3::tss-z"] = ScenarioTestKind.Technical });
    }

    [Fact] // IMP-13
    public async Task IMP_13_a_newer_explicit_decision_wins_also_back_to_the_suggestion()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"), Scenario("v1", "tss-b"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Manual);
        await DecideAsync("v1", "v1::tss-b", ScenarioTestKind.Manual);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-a"), Scenario("v2", "tss-b"));
        await DecideAsync("v2", "v2::tss-a", ScenarioTestKind.Technical);
        await DecideAsync("v2", "v2::tss-b", null); // back to the suggestion
        (await KindAsync("v2", "v2::tss-a")).Should().Be(ScenarioTestKind.Technical);
        (await KindAsync("v2", "v2::tss-b")).Should().BeNull("«back to the suggestion» in the newer import is respected");

        // A third import carries the NEWEST decisions (v2's), and v2's return to the suggestion ends the chain for tss-b.
        await ImportAsync("v3", 3, App, Scenario("v3", "tss-a"), Scenario("v3", "tss-b"));
        (await KindAsync("v3", "v3::tss-a")).Should().Be(ScenarioTestKind.Technical);
        (await KindAsync("v3", "v3::tss-b")).Should().BeNull();
    }

    [Fact] // IMP-14
    public async Task IMP_14_a_historical_import_keeps_its_own_state()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"), Scenario("v1", "tss-b"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Manual);
        await ImportAsync("v2", 2, App, Scenario("v2", "tss-a"), Scenario("v2", "tss-b"));
        await DecideAsync("v2", "v2::tss-a", ScenarioTestKind.Technical);
        await DecideAsync("v2", "v2::tss-b", ScenarioTestKind.Both);

        var v1 = await Grouping().GetAsync("v1", Spec, default);
        StoryGroupingEngine.TestKindDecisions(v1).Should().Equal(new Dictionary<string, ScenarioTestKind> { ["v1::tss-a"] = ScenarioTestKind.Manual },
            "a decision made later in a newer import never rewrites an earlier one");
        v1.InheritedTestKinds.Should().BeEmpty();
    }

    [Fact] // documents-only imports
    public async Task An_import_without_a_source_application_inherits_nothing()
    {
        await ImportAsync("v1", 1, App, Scenario("v1", "tss-a"));
        await DecideAsync("v1", "v1::tss-a", ScenarioTestKind.Technical);
        (await Grouping().GetAsync("docs-only", Spec, default)).InheritedTestKinds.Should().BeEmpty();
    }
}
