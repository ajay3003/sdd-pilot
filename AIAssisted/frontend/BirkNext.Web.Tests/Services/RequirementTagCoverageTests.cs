using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using FluentAssertions;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;
using W = BirkNext.Web.Services.ScenarioWorkspacePresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-06 — a person's tag on a requirement (keyed on specification + id) and the coverage rule it sets: «Manuell og teknisk» needs a manual AND a
/// technical case, counted only over links that really exist (the traceability's counted links); a case counts by its own tag, else the one it
/// inherits from its scenario; no linked case is «Ikke koblet til testtilfeller», never a missing test.
/// </summary>
public sealed class RequirementTagCoverageTests
{
    private const string Spec = "SkoleService/specs/001-skoleservice/spec.md";
    private const string Other = "PersonService/specs/001-person-module/spec.md";

    private static DiscoveredScenario Scenario(string id, string story) => new()
    {
        CandidateId = "c-" + id, CapabilityId = ScenarioOwnership.Specification, CanonicalKey = "scenario:" + id, Title = "Saksbehandler ser rapporten",
        Purpose = "Saksbehandler ser rapporten", ExpectedBehaviour = "Then the page shows it", SourceIdentity = "specification|" + id,
        Story = new CoverageUserStory { Key = story, StoryId = story, Title = "En historie", SpecificationPath = Spec },
        Evidence = [new("specification", $"{Spec}#{id}")],
    };

    private static DiscoveredScenario RequirementOnly(string requirement) => new()
    {
        CandidateId = "r-" + requirement, CapabilityId = ScenarioOwnership.Specification, CanonicalKey = $"requirement:|{requirement}", Title = requirement,
        Purpose = requirement, SourceIdentity = "specification|req-" + requirement, RequirementIds = [requirement], Evidence = [new("specification", $"{Spec}#{requirement}")],
    };

    private static PreparedCaseTrace Case(string key, ScenarioTestKind? own, string? scenarioId = null) =>
        new() { CaseKey = key, CaseId = key, Title = key, TestKind = own, SpecificationScenarioId = scenarioId };

    private static PreparedCaseTraceView Trace(string requirement, string path, params PreparedCaseTrace[] cases) => new()
    {
        CaseList = [.. cases],
        Requirements = [new PreparedRequirementTrace { RequirementId = requirement, SpecificationPath = path, CaseKeys = [.. cases.Select(c => c.CaseKey)] }],
    };

    private static readonly ScenarioClassificationSettings On = new() { Enabled = true };

    [Fact]
    public void The_rule_needs_one_case_of_each_kind_for_Manuell_og_teknisk_and_never_calls_a_missing_link_a_missing_test()
    {
        RequirementTagCoverage.Evaluate(ScenarioTestKind.Both, [ScenarioTestKind.Manual, ScenarioTestKind.Technical]).State.Should().Be(RequirementTagCoverageState.Covered);
        RequirementTagCoverage.Evaluate(ScenarioTestKind.Both, [ScenarioTestKind.Manual]).State.Should().Be(RequirementTagCoverageState.MissingTechnical);
        RequirementTagCoverage.Evaluate(ScenarioTestKind.Both, [null]).State.Should().Be(RequirementTagCoverageState.MissingBoth, "a case without a tag counts for neither side");
        RequirementTagCoverage.Evaluate(ScenarioTestKind.Technical, [ScenarioTestKind.Manual]).State.Should().Be(RequirementTagCoverageState.MissingTechnical);
        RequirementTagCoverage.Evaluate(ScenarioTestKind.Manual, [ScenarioTestKind.Technical]).State.Should().Be(RequirementTagCoverageState.MissingManual);
        var unlinked = RequirementTagCoverage.Evaluate(ScenarioTestKind.Technical, []);
        unlinked.State.Should().Be(RequirementTagCoverageState.NotLinked);
        RequirementTagCoverage.Text(unlinked).Should().Be("Ikke koblet til testtilfeller");
        RequirementTagCoverage.Evaluate(null, [ScenarioTestKind.Manual]).State.Should().Be(RequirementTagCoverageState.NotTagged, "no tag, no rule");
        RequirementTagCoverage.Counts(RequirementTagCoverage.Evaluate(null, [ScenarioTestKind.Manual, null])).Should().Be("1 manuelt · 0 teknisk · 1 uten merking");
    }

    [Fact]
    public void A_Spec_Kit_requirement_s_tag_is_keyed_on_its_own_specification_and_does_not_pass_to_scenarios()
    {
        var items = S.Items([Scenario("US1-AS1", "US1"), RequirementOnly("FR-001")], new Dictionary<string, S.Prepared>());
        var target = W.TagTarget("FR-001", items, null);
        target.Should().Be(new W.RequirementTagTarget(Spec, OpenSpec: false));
        W.TagTarget("FR-404", items, null).Should().BeNull("a tag is never keyed on a guess");

        var settings = ScenarioClassification.WithRequirementTag(On, Spec, "FR-001", ScenarioTestKind.Both);
        // The tag replaces the requirement suggestion's fixed Manuell default, and says it is a person's tag on the requirement.
        var own = ScenarioClassification.Classify(RequirementOnly("FR-001"), settings);
        (own.Kind, own.Layer).Should().Be((ScenarioTestKind.Both, ClassificationLayer.Parent));
        own.Reason.Should().Be("Kravet FR-001 er merket manuell og teknisk av en person.");
        ScenarioClassification.Classify(Scenario("US1-AS1", "US1") with { RequirementIds = ["FR-001"] }, settings).Layer.Should().NotBe(ClassificationLayer.Parent);
    }

    [Fact]
    public void Cases_count_by_their_own_tag_else_by_their_scenario_s_inherited_tag()
    {
        var scenario = Scenario("US1-AS1", "US1");
        var items = S.Items([scenario, RequirementOnly("FR-001")], new Dictionary<string, S.Prepared>());
        var byScenario = W.ByScenarioId(items);
        var target = W.TagTarget("FR-001", items, null);
        var tagged = ScenarioClassification.WithRequirementTag(On, Spec, "FR-001", ScenarioTestKind.Both);

        var trace = Trace("FR-001", Spec, Case("a", ScenarioTestKind.Manual), Case("b", null, "US1-AS1"));
        W.TagCoverage("FR-001", target, trace, byScenario, tagged).State.Should().Be(RequirementTagCoverageState.MissingTechnical,
            "case b's scenario has no decision yet");

        // A person tags the user story Teknisk: case b inherits it through its scenario, and the requirement is covered.
        var storyTagged = ScenarioClassification.WithParentTag(tagged, Spec, "US1", openSpec: false, ScenarioTestKind.Technical);
        var covered = W.TagCoverage("FR-001", target, trace, byScenario, storyTagged);
        (covered.State, covered.Manual, covered.Technical).Should().Be((RequirementTagCoverageState.Covered, 1, 1));

        W.TagCoverage("FR-001", target, new PreparedCaseTraceView(), byScenario, tagged).State.Should().Be(RequirementTagCoverageState.NotLinked);
    }

    [Fact]
    public void The_same_requirement_id_in_another_feature_pack_never_counts()
    {
        var items = S.Items([RequirementOnly("FR-001")], new Dictionary<string, S.Prepared>());
        var settings = ScenarioClassification.WithRequirementTag(On, Spec, "FR-001", ScenarioTestKind.Manual);
        var elsewhere = Trace("FR-001", Other, Case("x", ScenarioTestKind.Manual));
        W.TagCoverage("FR-001", W.TagTarget("FR-001", items, null), elsewhere, W.ByScenarioId(items), settings).State
            .Should().Be(RequirementTagCoverageState.NotLinked);
    }

    [Fact]
    public void A_tagged_requirement_decides_whether_it_counts_as_technical()
    {
        var settings = ScenarioClassification.WithRequirementTag(On, Spec, "FR-002", ScenarioTestKind.Technical);
        ScenarioClassification.RequirementReason("Saksbehandler ser rapporten", Spec, settings, "FR-002").Should().Be("Kravet FR-002 er merket teknisk av en person.");
        ScenarioClassification.RequirementReason("Responstid under 2 sekunder", Spec,
            ScenarioClassification.WithRequirementTag(On, Spec, "FR-003", ScenarioTestKind.Both), "FR-003").Should().BeNull("«Manuell og teknisk» needs manual testing too");
        ScenarioClassification.RequirementReason("Saksbehandler ser rapporten", Spec, settings with { Enabled = false }, "FR-002").Should().BeNull("rules off = as before");
    }
}
