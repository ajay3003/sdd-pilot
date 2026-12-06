using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-06 — manual/technical tags inherited only from the STRUCTURAL parent (Spec Kit: the user story; OpenSpec: the requirement), a person's tag on
/// the parent saved as one user rule; cases inherit their scenario's decision (Manuell or Teknisk only, never stored); a plan's tag is only suggested.
/// </summary>
public sealed class TagInheritanceTests
{
    private const string Path = "SkoleService/specs/001-skoleservice/spec.md";

    private static DiscoveredScenario SpecKit(string story, string title = "Caseworker sees the report", params string[] mentioned) => new()
    {
        CandidateId = "c-" + Guid.NewGuid().ToString("N")[..8], CapabilityId = ScenarioOwnership.Specification, CanonicalKey = $"scenario:{story}-1", Title = title, Purpose = title,
        ExpectedBehaviour = "Then the page shows it", SourceIdentity = "specification|id-" + Guid.NewGuid().ToString("N")[..8], RequirementIds = [.. mentioned],
        Story = new CoverageUserStory { Key = story, StoryId = story, Title = "A story", SpecificationPath = Path },
    };

    private static DiscoveredScenario OpenSpec(string requirement) => new()
    {
        CandidateId = "o-" + Guid.NewGuid().ToString("N")[..8], CapabilityId = ScenarioOwnership.Specification, CanonicalKey = "scenario:" + requirement, Title = "A user signs in",
        Purpose = "A user signs in", SourceIdentity = $"specification|openspec/1|{requirement}/scenario-1", RequirementIds = [requirement],
        Evidence = [new("specification", "openspec/specs/auth/spec.md#" + requirement)],
    };

    private static ScenarioClassificationSettings On(params ScenarioClassificationRule[] rules) => new() { Enabled = true, Rules = [.. rules] };

    [Fact]
    public void A_person_s_tag_on_the_user_story_is_inherited_by_its_scenarios_and_says_so()
    {
        var settings = ScenarioClassification.WithParentTag(On(), Path, "US3", openSpec: false, ScenarioTestKind.Technical);
        var r = ScenarioClassification.Classify(SpecKit("US3"), settings);
        (r.Kind, r.Layer).Should().Be((ScenarioTestKind.Technical, ClassificationLayer.Parent));
        r.Reason.Should().Be("Arvet fra brukerhistorien US3 (merket teknisk av en person).");
        ScenarioClassification.Classify(SpecKit("US4"), settings).Layer.Should().NotBe(ClassificationLayer.Parent, "another story inherits nothing");
    }

    [Fact]
    public void The_parent_tag_wins_over_the_specification_s_declaration_and_over_other_rules()
    {
        var declared = SpecKit("US3", "[Manuell] Caseworker sees the report");
        var settings = ScenarioClassification.WithParentTag(
            On(new ScenarioClassificationRule { Id = "doc", Pattern = Path, Kind = ScenarioTestKind.Manual }), Path, "US3", openSpec: false, ScenarioTestKind.Both);
        ScenarioClassification.Classify(declared, settings).Kind.Should().Be(ScenarioTestKind.Both);
    }

    [Fact]
    public void A_requirement_merely_named_in_a_Spec_Kit_scenario_is_never_its_parent()
    {
        // Spec Kit has no structural user story ↔ requirement link; a mention may even point at another document.
        var mentioning = SpecKit("US3", "Retry after an outage", "FR-016a");
        ScenarioClassification.ParentKeyOf(mentioning).Should().Be("US3");
        var settings = ScenarioClassification.WithParentTag(On(), Path, "FR-016a", openSpec: false, ScenarioTestKind.Technical);
        ScenarioClassification.Classify(mentioning, settings).Layer.Should().NotBe(ClassificationLayer.Parent);
    }

    [Fact]
    public void An_OpenSpec_scenario_inherits_from_the_requirement_it_is_written_under()
    {
        var scenario = OpenSpec("auth/user-sign-in");
        ScenarioClassification.ParentKeyOf(scenario).Should().Be("auth/user-sign-in");
        var settings = ScenarioClassification.WithParentTag(On(), "openspec/specs/auth/spec.md", "auth/user-sign-in", openSpec: true, ScenarioTestKind.Technical);
        var r = ScenarioClassification.Classify(scenario, settings);
        (r.Kind, r.Layer).Should().Be((ScenarioTestKind.Technical, ClassificationLayer.Parent));
        r.Reason.Should().StartWith("Arvet fra kravet auth/user-sign-in");
        ScenarioClassificationValidation.Problem(settings).Should().BeNull("an OpenSpec requirement key is a valid parent");
    }

    [Fact]
    public void Removing_the_tag_and_switching_the_rules_off_restore_the_earlier_classification()
    {
        var scenario = SpecKit("US3");
        var before = ScenarioClassification.Classify(scenario, On());
        var tagged = ScenarioClassification.WithParentTag(On(), Path, "US3", openSpec: false, ScenarioTestKind.Technical);
        ScenarioClassification.Classify(scenario, ScenarioClassification.WithParentTag(tagged, Path, "US3", openSpec: false, null)).Should().Be(before);
        ScenarioClassification.Classify(scenario, tagged with { Enabled = false }).Should().Be(ScenarioClassification.Default(scenario), "the per-project switch");
        ScenarioClassification.WithParentTag(tagged, Path, "US3", openSpec: false, ScenarioTestKind.Manual).Rules.Should().ContainSingle("one rule per parent");
    }

    [Fact]
    public void A_parent_tag_is_explicit_so_the_rule_decisions_carry_it()
    {
        var scenario = SpecKit("US3");
        var settings = ScenarioClassification.WithParentTag(On(), Path, "US3", openSpec: false, ScenarioTestKind.Technical);
        ScenarioClassification.RuleDecisions([scenario], settings).Should().ContainKey(scenario.SourceIdentity!).WhoseValue.Kind.Should().Be(ScenarioTestKind.Technical);
    }

    [Fact]
    public void A_case_without_its_own_tag_inherits_its_scenario_s_decision_Manuell_or_Teknisk_only()
    {
        OverviewCase Case(string id, string identity, ScenarioTestKind? own = null) =>
            new() { PlanId = Guid.Empty, CaseId = id, SpecificationPath = Path, ScenarioIdentity = identity, TestKind = own };
        var decisions = new List<OverviewMethodDecision>
        {
            new(Path, "c1", "s-tech", ScenarioTestKind.Technical, "kari", DateTimeOffset.UtcNow),
            new(Path, "c2", "s-both", ScenarioTestKind.Both, "kari", DateTimeOffset.UtcNow),
        };
        var cases = TestPlanSuggestionService.WithInheritedKinds([Case("a", "s-tech"), Case("b", "s-tech", ScenarioTestKind.Manual), Case("c", "s-both"), Case("d", "s-none")], decisions);
        cases.Select(c => (c.CaseId, c.TestKind, c.InheritedTestKind, c.EffectiveTestKind)).Should().Equal(
            ("a", null, ScenarioTestKind.Technical, ScenarioTestKind.Technical),
            ("b", ScenarioTestKind.Manual, null, ScenarioTestKind.Manual),
            ("c", null, null, null),
            ("d", null, null, null));
    }

    [Fact]
    public void A_plan_s_tag_is_suggested_from_its_cases_never_decided()
    {
        TestPlanKinds.SuggestFrom([ScenarioTestKind.Manual, null, ScenarioTestKind.Manual]).Should().Be(ScenarioTestKind.Manual);
        TestPlanKinds.SuggestFrom([ScenarioTestKind.Technical]).Should().Be(ScenarioTestKind.Technical);
        TestPlanKinds.SuggestFrom([ScenarioTestKind.Manual, ScenarioTestKind.Technical]).Should().Be(ScenarioTestKind.Both);
        TestPlanKinds.SuggestFrom([null, null]).Should().BeNull("no known tag suggests nothing");
    }

    [Fact]
    public void A_person_s_Manuell_tag_on_the_parent_always_counts_as_the_scenario_s_decision()
    {
        // Before, a Manuell parent tag on a scenario already manual by its source was left out of the decisions, so its cases showed «Forslag».
        var scenario = SpecKit("US3");
        var settings = ScenarioClassification.WithParentTag(On(), Path, "US3", openSpec: false, ScenarioTestKind.Manual);
        var decision = ScenarioClassification.RuleDecision(scenario, settings);
        decision.Should().NotBeNull();
        (decision!.Kind, decision.Layer).Should().Be((ScenarioTestKind.Manual, ClassificationLayer.Parent));
        ScenarioClassification.RuleDecisions([scenario], settings).Should().ContainKey(scenario.SourceIdentity!);
        ScenarioClassification.RuleDecision(scenario, settings with { Enabled = false }).Should().BeNull("rules off = as before");
    }

    [Fact]
    public void Testoversikt_rows_take_a_person_s_story_and_requirement_tags_of_every_kind()
    {
        var spec = new OverviewSpecification(Path, "SkoleService", "001-skoleservice",
        [
            new OverviewScenario("s-us3", "US3", "US3", "A story", 1, null, "Caseworker sees the report"),
            new OverviewScenario("r-fr7", null, null, null, null, null, "FR-007", RequirementOnly: true) { RequirementId = "FR-007" },
            new OverviewScenario("s-us4", "US4", "US4", "Another", 1, null, "Untagged"),
        ]);
        var settings = ScenarioClassification.WithRequirementTag(
            ScenarioClassification.WithParentTag(On(), Path, "US3", openSpec: false, ScenarioTestKind.Manual), Path, "FR-007", ScenarioTestKind.Both);
        var rows = TestPlanSuggestionService.RowRuleDecisions([spec], [], settings);
        rows.Select(r => (r.SourceIdentity, r.Kind)).Should().BeEquivalentTo([("s-us3", ScenarioTestKind.Manual), ("r-fr7", ScenarioTestKind.Both)]);
    }
}
