using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// DEF-V3-01 (Technical Testing V3, 2026-11-28): found on the real M2LB import — 1,692 specification candidates filled the 2,000 window first, so
/// only 196 of 457 contract operations reached Teknisk testoversikt. Re-ordering inside a fixed window is not a fix (a specification scenario chosen
/// as Teknisk, or one that needs classification, can still fall outside it), so the technical pages read the COMPLETE technical population: a
/// server-side filter over the stored discovery, no limit, stable order, and the result says how many were left out as manual by source.
/// </summary>
public sealed class TechnicalDiscoveryWindowTests
{
    private const string Spec = "Skole/specs/001-rapport/spec.md";

    private static DiscoveredScenario Acceptance(int i) => new()
    {
        CandidateId = $"spec-{i}", CapabilityId = TestScenarioDiscoveryEngine.Specification, Type = ScenarioCandidateType.BusinessFunctional,
        Title = $"Acceptance {i}", SourceIdentity = $"tss-spec-{i}", CanonicalKey = $"scenario:spec.md#{i}",
        Steps = [new DiscoveredStep($"Trigger {i}", null)], ExpectedBehaviour = $"Outcome {i}", Evidence = [new CandidateEvidenceRef("source", $"{Spec}#{i}")],
    };

    private static DiscoveredScenario Operation(int i) => new()
    {
        CandidateId = $"op-{i}", CapabilityId = TestScenarioDiscoveryEngine.ApiContract, Type = ScenarioCandidateType.ApiContract,
        Title = $"Operation {i}", SourceIdentity = $"tss-op-{i}", CanonicalKey = $"api-contract:op-{i}",
        Steps = [new DiscoveredStep($"Call {i}", null)], ExpectedBehaviour = $"Response {i}",
        Evidence = [new CandidateEvidenceRef("contract-operation", $"Skole/contracts/api.yaml:{i}#op-{i}", "OpenApi Api 1.0")],
    };

    /// <summary>Specification first (as stored), far more candidates than the 2,000 window.</summary>
    private static ScenarioDiscoveryResult Large(int specs = 2500, int operations = 600) => new()
    {
        DiscoveryId = "d", ProjectKey = "p",
        Candidates = [.. Enumerable.Range(0, specs).Select(Acceptance), .. Enumerable.Range(0, operations).Select(Operation)],
    };

    [Fact]
    public void Fixture_premise_acceptance_scenarios_are_manual_by_source_and_operations_are_technical()
    {
        TestWorkClassifier.Classify(Acceptance(0)).Category.Should().Be(TestWorkCategory.ManualBusiness);
        TestWorkClassifier.Classify(Operation(0)).Category.Should().Be(TestWorkCategory.TechnicalApi);
        TestWorkClassifier.Classify(Acceptance(0), ScenarioTestKind.Technical).TechnicalDefault.Should().BeTrue();
    }

    [Fact]
    public void The_ordinary_window_is_unchanged_and_names_what_it_did_not_send()
    {
        var sent = TestScenarioDiscoveryEngine.Window(Large());
        sent.Candidates.Should().HaveCount(TestScenarioDiscoveryEngine.MaxCandidates);
        sent.Candidates.Count(c => c.CapabilityId == TestScenarioDiscoveryEngine.ApiContract).Should().Be(0, "the manual window is specification first");
        sent.NotKeptByCapability.Should().Equal(new Dictionary<string, int> { [TestScenarioDiscoveryEngine.Specification] = 500, [TestScenarioDiscoveryEngine.ApiContract] = 600 });
    }

    [Fact]
    public void The_technical_population_holds_every_technical_candidate_with_no_limit_in_stored_order()
    {
        var stored = Large(specs: 2500, operations: 2600);
        var sent = TestScenarioDiscoveryEngine.TechnicalPopulation(stored, new Dictionary<string, ScenarioTestKind>());
        sent.Candidates.Select(c => c.CandidateId).Should().Equal(Enumerable.Range(0, 2600).Select(i => $"op-{i}"), "every operation, more than the window, stable order");
        sent.NotKept.Should().BeNull("nothing is cut");
        sent.NotKeptByCapability.Should().BeNull();
        sent.Population.Should().Be(new TechnicalPopulationFilter(TestScenarioDiscoveryEngine.TechnicalPopulationRule, 5100, 2600, 2500, 0));
    }

    [Fact]
    public void A_specification_scenario_chosen_as_technical_or_both_is_in_the_population_wherever_it_is_stored()
    {
        // The last specification scenarios — the ones a 2,000 window (in any order that keeps the specification behind) would leave out.
        var decisions = new Dictionary<string, ScenarioTestKind> { ["tss-spec-2499"] = ScenarioTestKind.Technical, ["tss-spec-2498"] = ScenarioTestKind.Both, ["tss-spec-2497"] = ScenarioTestKind.Manual };
        var sent = TestScenarioDiscoveryEngine.TechnicalPopulation(Large(), decisions);
        sent.Candidates.Where(c => c.CapabilityId == TestScenarioDiscoveryEngine.Specification).Select(c => c.CandidateId).Should().BeEquivalentTo(["spec-2498", "spec-2499"]);
        sent.Population!.IncludedByChoice.Should().Be(2);
        sent.Population.Stored.Should().Be(sent.Population.Included + sent.Population.ExcludedManual);
    }

    [Fact]
    public void A_technical_source_chosen_as_manual_is_still_sent_so_the_page_decides()
    {
        var sent = TestScenarioDiscoveryEngine.TechnicalPopulation(Large(specs: 1, operations: 2), new Dictionary<string, ScenarioTestKind> { ["tss-op-0"] = ScenarioTestKind.Manual });
        sent.Candidates.Select(c => c.CandidateId).Should().Equal("op-0", "op-1");
    }

    [Fact]
    public void Decisions_by_identity_take_the_newest_choice_and_ignore_choices_without_an_identity()
    {
        var t0 = new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero);
        TestScenarioDiscoveryEngine.DecisionsByIdentity(
        [
            new(Spec, "a1", "tss-a", ScenarioTestKind.Technical, "x", t0), new(Spec, "a2", "tss-a", ScenarioTestKind.Manual, "x", t0.AddMinutes(1)),
            new(Spec, "b", null, ScenarioTestKind.Both, "x", t0),
        ]).Should().Equal(new Dictionary<string, ScenarioTestKind> { ["tss-a"] = ScenarioTestKind.Manual });
    }

    private static DiscoveredScenario GuideFlow(int i) => new()
    {
        CandidateId = $"flow-{i}", CapabilityId = TestScenarioDiscoveryEngine.SystemGuide, Type = ScenarioCandidateType.BusinessE2E,
        Title = $"Flow {i}", SourceIdentity = $"tss-flow-{i}", CanonicalKey = $"guide:flow-{i}",
        Steps = [new DiscoveredStep($"Start {i}", null)], ExpectedBehaviour = $"Outcome {i}", Evidence = [new CandidateEvidenceRef("source", $"{Spec}#flow-{i}")],
    };

    [Fact]
    public void V4_the_manual_E2E_population_holds_every_manual_flow_wherever_it_is_stored()
    {
        // Specification first, then operations, then the flows: a 2,000 window (specification first) holds none of the flows.
        var stored = Large(specs: 2500, operations: 10) with { Candidates = [.. Large(specs: 2500, operations: 10).Candidates, .. Enumerable.Range(0, 4).Select(GuideFlow)] };
        TestWorkClassifier.Classify(GuideFlow(0)).Should().Match<TestWorkClassification>(w => w.ManualDefault && w.E2E.IsE2E, "fixture premise");
        TestScenarioDiscoveryEngine.Window(stored).Candidates.Should().NotContain(c => c.CapabilityId == TestScenarioDiscoveryEngine.SystemGuide, "the defect: the window holds none");
        var sent = TestScenarioDiscoveryEngine.ManualE2EPopulation(stored, new Dictionary<string, ScenarioTestKind>());
        sent.Candidates.Select(c => c.CandidateId).Should().Equal(Enumerable.Range(0, 4).Select(i => $"flow-{i}"));
        sent.Population.Should().Be(new TechnicalPopulationFilter(TestScenarioDiscoveryEngine.ManualE2EPopulationRule, 2514, 4, 2510, 0));
        sent.NotKept.Should().BeNull();
    }

    [Fact]
    public void A_result_within_the_window_is_sent_unchanged()
    {
        var r = Large(specs: 10, operations: 10);
        TestScenarioDiscoveryEngine.Window(r).Should().BeSameAs(r);
    }
}
