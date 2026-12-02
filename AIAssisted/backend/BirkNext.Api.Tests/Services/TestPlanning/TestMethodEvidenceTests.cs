using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Test method without a user story (2026-12-02 closure decision): a linked user story is neither required nor sufficient for the test method.
/// The method comes from the source evidence — what the scenario is (its source and type), its surface (UI, REST, GraphQL, messaging), its E2E
/// evidence — and a person's explicit choice wins. A missing story never makes a scenario technical, and a missing automated test never makes
/// it manual.
/// </summary>
public sealed class TestMethodEvidenceTests
{
    private const string Spec = "Skole/specs/001-rapport/spec.md";
    private static readonly CoverageUserStory Story = new() { Key = "us-1", StoryId = "US1", Title = "Rapport", SpecificationPath = Spec };

    private static DiscoveredScenario Acceptance(bool? moduleWithoutUi = null) => new()
    {
        CandidateId = "spec-1", CapabilityId = TestScenarioDiscoveryEngine.Specification, Type = ScenarioCandidateType.BusinessFunctional,
        CanonicalKey = $"scenario:{Spec}|scenario-1", Title = "Rapportøren sender en gyldig rapport", Purpose = "Rapporten tas imot",
        ExpectedBehaviour = "Rapporten er mottatt", Steps = [new("Send rapporten", "Kvittering vises")],
        Evidence = [new("specification", $"{Spec}#scenario-1")], ModuleWithoutUi = moduleWithoutUi,
    };

    private static DiscoveredScenario Operation(string detail) => new()
    {
        CandidateId = "api-1", CapabilityId = ScenarioOwnership.ApiContract, Type = ScenarioCandidateType.ApiContract, CanonicalKey = "operation:GET /rapporter",
        Title = "GET /rapporter", ExpectedBehaviour = "200", Steps = [new("GET /rapporter", "200")], Evidence = [new("contract-operation", "GET /rapporter", detail)],
    };

    private static (TestWorkCategory, TestSubject, E2EStatus, TestExecutionStyle) Facts(DiscoveredScenario c, ScenarioTestKind? reviewed = null)
    {
        var w = TestWorkClassifier.Classify(c, reviewed);
        return (w.Category, w.Subject, w.E2E.Status, w.E2E.Execution);
    }

    [Fact]
    public void A_user_story_never_decides_the_method_the_same_scenario_classifies_the_same_with_and_without_one()
    {
        foreach (var scenario in new[] { Acceptance(), Acceptance(moduleWithoutUi: true), Acceptance(moduleWithoutUi: false), Operation("OpenApi 3.0"), Operation("GraphQl query") })
            Facts(scenario with { Story = Story, NumberInStory = 1 }).Should().Be(Facts(scenario with { Story = null, NumberInStory = null }), scenario.CanonicalKey);
    }

    [Fact]
    public void The_method_follows_the_evidence_a_ui_scenario_is_manual_a_module_without_ui_is_technical_and_a_contract_operation_is_its_api()
    {
        TestWorkClassifier.Classify(Acceptance(moduleWithoutUi: false)).ManualDefault.Should().BeTrue("a specification scenario of a module with a UI is manual functional work");
        var backend = TestWorkClassifier.Classify(Acceptance(moduleWithoutUi: true));
        backend.ManualDefault.Should().BeFalse("a module without any UI page (worker, adapter, service) is technical work");
        TestWorkClassifier.Classify(Operation("OpenApi 3.0")).Category.Should().Be(TestWorkCategory.TechnicalApi);
        TestWorkClassifier.Classify(Operation("GraphQl query")).Category.Should().Be(TestWorkCategory.TechnicalGraphQl);
    }

    [Fact]
    public void A_missing_automated_test_is_not_manual_suitability_and_an_explicit_choice_wins_and_is_kept()
    {
        var operation = Operation("OpenApi 3.0");
        var withTest = operation with { ExistingTests = [new CandidateTestAssociation("t1", "GetRapporter_returns_200", "RapportTests.cs", "requirement")] };
        Facts(operation).Should().Be(Facts(withTest), "whether an automated test exists says nothing about how the scenario is tested");
        TestWorkClassifier.Classify(operation).ManualDefault.Should().BeFalse("no automated test does not make an API operation manual work");

        var chosen = TestWorkClassifier.Classify(Acceptance(moduleWithoutUi: true), ScenarioTestKind.Manual);
        chosen.ManualDefault.Should().BeTrue("a person's explicit choice wins over the proposal");
        chosen.E2E.Decided.Should().Be(ScenarioTestKind.Manual, "and is kept as the person's decision");
    }

    [Fact]
    public void Without_evidence_for_a_method_nothing_is_proposed()
    {
        var unknown = new DiscoveredScenario { CandidateId = "x", CapabilityId = "unknown-source", Title = "Something", CanonicalKey = "x:1" };
        TestWorkClassifier.Classify(unknown).Category.Should().Be(TestWorkCategory.NeedsClassification, "an unknown source is left unassigned, never guessed");
    }
}
