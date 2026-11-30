using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using BirkNext.Api.Tests.TestInfrastructure;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// «Foreslått testplan» (2026-11-30) over the real M2LB population (E2EOwnershipMeasurementTests: every module spec.md of AIAssisted/testdata/M2LB.zip,
/// the Skolenærvær guide and test pack). Expected values are read from the SOURCE side — the folder a specification lies in, the pack's own journey
/// list — never re-derived with the engine's rules.
/// </summary>
public sealed class SuggestedTestPlanTests
{
    private static readonly Lazy<(List<(string Path, string Module, DiscoveredScenario Scenario)> Specs, List<DiscoveredScenario> Population)> M2lb = new(() =>
    {
        var specs = E2EOwnershipMeasurementTests.Specifications();
        return (specs, E2EOwnershipMeasurementTests.Population(specs));
    });

    private static readonly IReadOnlyDictionary<string, ScenarioTestKind> NoChoices = new Dictionary<string, ScenarioTestKind>();

    /// <summary>The specification candidates whose own evidence lies in «{module}/specs/» (the folder, read from the source reference).</summary>
    private static HashSet<string> OwnedBy(List<DiscoveredScenario> population, string module) =>
        [.. population.Where(c => c.CapabilityId == "specification" && c.Evidence.Any(e => e.Reference.StartsWith(module + "/specs/", StringComparison.Ordinal))).Select(c => c.CandidateId)];

    [M2lbArchiveFact]
    public void The_catalog_offers_each_module_the_test_pack_and_the_guide_with_the_scenarios_their_sources_hold()
    {
        var (specs, population) = M2lb.Value;
        var catalog = SuggestedTestPlans.Catalog(population);
        // One module preset per folder that holds a specification, counting that folder's discovered scenarios and requirements.
        foreach (var module in specs.Select(s => s.Module).Distinct())
            catalog.Single(p => p.Id == "module:" + module).Scenarios.Should().Be(OwnedBy(population, module).Count, module);
        var pack = E2EOwnershipMeasurementTests.Pack();
        catalog.Single(p => p.Kind == SuggestedPlanPresetKind.TestPack).Scenarios.Should().Be(pack.Journeys.Sum(j => j.Scenarios.Count));
        catalog.Single(p => p.Id == "guide:skolenaervaer").Scenarios.Should().Be(population.Count(c => c.CanonicalKey.StartsWith("guide:skolenaervaer/", StringComparison.Ordinal)));
        catalog.Should().NotContain(p => p.Id == "module:Prosjektnivå", "M2LB has no root specification");
        catalog.Should().OnlyContain(p => p.Criterion.Length > 0, "every preset says what it selects");
    }

    [M2lbArchiveFact]
    public void A_module_preset_takes_its_acceptance_scenarios_and_leaves_requirements_without_a_scenario_out_with_the_reason()
    {
        var (_, population) = M2lb.Value;
        var own = OwnedBy(population, "SkoleService");
        var (included, excluded) = SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions(), NoChoices, 300);

        (included.Count + excluded.Count).Should().Be(own.Count, "every scenario the preset reaches is listed once, included or excluded");
        var byId = population.ToDictionary(c => c.CandidateId);
        included.Should().OnlyContain(i => own.Contains(i.CandidateId) && byId[i.CandidateId].CanonicalKey.StartsWith("scenario:"));
        excluded.Where(i => byId[i.CandidateId].CanonicalKey.StartsWith("requirement:")).Should().OnlyContain(i => i.Excluded == SuggestedPlanExclusion.RequirementWithoutScenario);
        included.Should().OnlyContain(i => i.Group == "SkoleService");

        var all = SuggestedTestPlans.Evaluate(population, ["module:SkoleService"], new SuggestedPlanOptions { IncludeRequirementsWithoutScenario = true, IncludeWithoutExpectedResult = true }, NoChoices, 300);
        all.Included.Should().HaveCount(own.Count, "with the options on, nothing of the module is left out");
        all.Included.Where(i => byId[i.CandidateId].CanonicalKey.StartsWith("requirement:")).Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.RequirementOnly));
    }

    [M2lbArchiveFact]
    public void A_Skolenaervaer_suggestion_keeps_candidates_as_candidates_marks_what_cannot_be_assessed_and_never_lists_a_scenario_twice()
    {
        var (_, population) = M2lb.Value;
        var presets = SuggestedTestPlans.Catalog(population).Where(p => p.Kind is SuggestedPlanPresetKind.TestPack or SuggestedPlanPresetKind.Guide).Select(p => p.Id).ToList();
        var (included, excluded) = SuggestedTestPlans.Evaluate(population, presets, new SuggestedPlanOptions(), NoChoices, 300);
        var byId = population.ToDictionary(c => c.CandidateId);

        included.Concat(excluded).Select(i => i.CandidateId).Should().OnlyHaveUniqueItems();
        // Pack scenarios that state no expected outcome are left out by default — never shown as if their result were known.
        excluded.Where(i => i.Excluded == SuggestedPlanExclusion.WithoutExpectedResult).Should().OnlyContain(i => byId[i.CandidateId].ExpectedBehaviour == null);
        included.Should().OnlyContain(i => byId[i.CandidateId].ExpectedBehaviour != null);
        // A candidate stays a candidate; a declared NotAssessed step is marked on the scenario.
        included.Where(i => i.Flags.Contains(SuggestedPlanFlag.SourceConfirmedE2E)).Should().NotContain(i => i.Flags.Contains(SuggestedPlanFlag.E2ECandidate));
        // The pack's own open points (SkoleNaervaerJourneyPack: «no read contract … to observe») are carried on the scenario, never dropped.
        included.Where(i => byId[i.CandidateId].Gaps.Any(g => g.Kind == EvidenceGapKind.VerificationMechanismMissing))
            .Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.NotAssessedDownstream)).And.NotBeEmpty("the pack declares results it cannot observe yet");
        included.Where(i => byId[i.CandidateId].Gaps.Any(g => g.Kind == EvidenceGapKind.TestPrerequisiteMissing))
            .Should().OnlyContain(i => i.Flags.Contains(SuggestedPlanFlag.PrerequisiteMissing));

        // On M2LB every E2E candidate also lacks an expected result (the first reason that applies is the one shown): include those, then leave
        // the candidates out.
        included.Should().NotContain(i => i.Flags.Contains(SuggestedPlanFlag.E2ECandidate) && byId[i.CandidateId].ExpectedBehaviour == null);
        var withoutCandidates = SuggestedTestPlans.Evaluate(population, presets, new SuggestedPlanOptions { IncludeE2ECandidates = false, IncludeWithoutExpectedResult = true }, NoChoices, 300);
        withoutCandidates.Included.Should().NotContain(i => i.Flags.Contains(SuggestedPlanFlag.E2ECandidate));
        withoutCandidates.Excluded.Should().Contain(i => i.Excluded == SuggestedPlanExclusion.E2ECandidate);
    }

    [M2lbArchiveFact]
    public void The_testers_Technical_choice_decides_and_the_plan_limit_is_honoured_with_a_reason()
    {
        var (_, population) = M2lb.Value;
        var (first, _) = SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions(), NoChoices, 300);
        var chosen = population.Single(c => c.CandidateId == first[0].CandidateId);
        var choices = new Dictionary<string, ScenarioTestKind> { [chosen.SourceIdentity] = ScenarioTestKind.Technical };

        var (included, excluded) = SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions(), choices, 300);
        excluded.Single(i => i.CandidateId == chosen.CandidateId).Excluded.Should().Be(SuggestedPlanExclusion.TechnicalMethod);
        SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions { IncludeTechnical = true }, choices, 300).Included
            .Single(i => i.CandidateId == chosen.CandidateId).Flags.Should().Contain(SuggestedPlanFlag.TechnicalMethod);

        var limited = SuggestedTestPlans.Evaluate(population, ["module:Proxy"], new SuggestedPlanOptions(), NoChoices, 3);
        limited.Included.Should().HaveCount(3);
        limited.Excluded.Count(i => i.Excluded == SuggestedPlanExclusion.OverLimit).Should().Be(first.Count - 3);
    }

    [M2lbArchiveFact]
    public void The_preview_refuses_a_historical_inspection_and_says_when_a_preset_no_longer_exists()
    {
        var (_, population) = M2lb.Value;
        var current = new ScenarioDiscoveryResult { DiscoveryId = "d1", ProjectKey = "m2lb", Candidates = population };
        var preview = SuggestedPlanBuilder.Preview(current, new SuggestPlanRequest { ProjectKey = "m2lb", PresetIds = ["module:Proxy", "module:Gone"] }, NoChoices, 300);
        preview.Chosen.Should().Equal("module:Proxy");
        preview.Notes.Should().ContainSingle(n => n.Contains("finnes ikke lenger"));
        preview.ProposedName.Should().Be("Forslag – Modul Proxy");
        preview.DiscoveryId.Should().Be("d1");

        var historical = current with { Basis = new DiscoverySourceBasis { Kind = DiscoveryBasisKind.Historical } };
        FluentActions.Invoking(() => SuggestedPlanBuilder.Preview(historical, new SuggestPlanRequest { ProjectKey = "m2lb" }, NoChoices, 300))
            .Should().Throw<TestPlanException>().Which.Code.Should().Be("historical-discovery");
    }
}
