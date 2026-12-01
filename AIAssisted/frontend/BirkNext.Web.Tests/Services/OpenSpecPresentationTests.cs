using BirkNext.Specifications;
using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using FluentAssertions;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>OpenSpec in the Manual Testing presentation (2026-12-01 gap fixes G3, G4, G14): capability grouping and default, requirement-link
/// options from the server catalog, and the on-page format notice. Spec Kit behaviour is pinned unchanged beside each.</summary>
public sealed class OpenSpecPresentationTests
{
    private static S.Item OpenSpecItem(string id, string capabilityPath) =>
        new(new DiscoveredScenario
        {
            CandidateId = id, CapabilityId = "specification", Type = ScenarioCandidateType.BusinessFunctional,
            Evidence = [new CandidateEvidenceRef("specification", $"{capabilityPath}#os:x/{id}")],
        }, new ScenarioOwnershipInfo(ScenarioPurpose.Unclassified, "spec", TestingWorkspace.ManualTesting, null, default, ""), S.Relevance.Manual, id, "", default!, null);

    private static S.Item SpecKitItem(string id, string spec, string storyId) =>
        new(new DiscoveredScenario
        {
            CandidateId = id, CapabilityId = "specification", Type = ScenarioCandidateType.BusinessFunctional,
            Story = new CoverageUserStory { Key = CoverageUserStory.KeyOf(spec, storyId), StoryId = storyId, Title = "T", SpecificationPath = spec },
        }, new ScenarioOwnershipInfo(ScenarioPurpose.Unclassified, "spec", TestingWorkspace.ManualTesting, null, default, ""), S.Relevance.Manual, id, "", default!, null);

    [Fact]
    public void G3_OpenSpec_scenarios_are_grouped_by_capability_and_that_is_the_default()
    {
        var items = new[] { OpenSpecItem("a", "openspec/specs/auth/spec.md"), OpenSpecItem("b", "openspec/specs/auth/spec.md"), OpenSpecItem("c", "openspec/specs/billing/spec.md") };
        ScenarioGrouping.Default(items).Should().Be((ScenarioGroupAxis.Specification, ScenarioGroupAxis.ScenarioType));
        ScenarioGrouping.Build(items, ScenarioGroupAxis.Specification, ScenarioGroupAxis.None).Select(g => (g.Label, g.Items.Count)).Should().Equal(("auth", 2), ("billing", 1));
        ScenarioGrouping.Build(items, ScenarioGroupAxis.Module, ScenarioGroupAxis.None).Select(g => g.Label).Should().Equal(ModuleStructure.ProjectWide);
    }

    [Fact]
    public void G3_Spec_Kit_keeps_the_story_default_and_story_less_Spec_Kit_scenarios_stay_without_specification()
    {
        var items = new[] { SpecKitItem("a", "A/specs/001-x/spec.md", "US1") };
        ScenarioGrouping.Default(items).Should().Be(ScenarioGrouping.Default());
        var storyLess = new S.Item(new DiscoveredScenario { CandidateId = "r", CapabilityId = "specification", Evidence = [new CandidateEvidenceRef("requirement", "A/specs/001-x/spec.md#FR-001")] },
            new ScenarioOwnershipInfo(ScenarioPurpose.Unclassified, "spec", TestingWorkspace.ManualTesting, null, default, ""), S.Relevance.Manual, "r", "", default!, null);
        ScenarioGrouping.SpecificationOf(storyLess).Should().BeNull("Spec Kit is unchanged: only an OpenSpec tree is read from evidence");
    }

    private static SpecificationCatalogView Catalog(string fingerprint) => new(Guid.NewGuid(), "import:x", 1, DateTimeOffset.UtcNow, fingerprint, null, null, [],
        [new SpecificationRequirementEntry("os:auth/session-timeout", "openspec/specs/auth/spec.md", "Session timeout: The system SHALL end idle sessions.", "sha")]);

    [Fact]
    public void G4_an_OpenSpec_catalog_gives_the_link_options_and_a_Spec_Kit_catalog_does_not()
    {
        var options = RequirementLinkPresentation.OpenSpecOptions(Catalog(SpecificationFormatMarker.OpenSpecPrefix + new string('a', 60)));
        options.Should().ContainSingle().Which.Should().Be(new ProjectRequirementOption("os:auth/session-timeout", "Session timeout: The system SHALL end idle sessions.", "openspec/specs/auth/spec.md"));
        RequirementLinkPresentation.OpenSpecOptions(Catalog(new string('b', 64))).Should().BeNull("Spec Kit keeps the browser's reading");
        RequirementLinkPresentation.MayBeOpenSpec(null, [new ProjectRequirementOption("FR-001", "x", "specs/001/spec.md")]).Should().BeFalse("a Spec Kit project with requirements makes no catalog request");
        RequirementLinkPresentation.MayBeOpenSpec(null, []).Should().BeTrue();
    }

    [Fact]
    public void G14_the_format_notice_shows_only_for_an_OpenSpec_project_and_says_what_the_page_cannot_do()
    {
        OpenSpecFormatNotice.Relevant(null).Should().BeFalse();
        OpenSpecFormatNotice.Relevant(new OpenSpecSourceStatus { CatalogFormat = SpecificationFormat.SpecKit }).Should().BeFalse();
        OpenSpecFormatNotice.Relevant(new OpenSpecSourceStatus { CatalogFormat = SpecificationFormat.OpenSpec }).Should().BeTrue();
        OpenSpecFormatNotice.Relevant(new OpenSpecSourceStatus { CatalogFormat = SpecificationFormat.SpecKit, ConfiguredFormat = SpecificationFormat.OpenSpec }).Should().BeTrue();
        OpenSpecFormatNotice.Text("Task Explorer", FormatConsumerSupport.NotSupported).Should().Contain("støtter ikke OpenSpec");
        OpenSpecFormatNotice.Text("Traceability", FormatConsumerSupport.NotVerified).Should().Contain("ikke verifisert");
    }
}
