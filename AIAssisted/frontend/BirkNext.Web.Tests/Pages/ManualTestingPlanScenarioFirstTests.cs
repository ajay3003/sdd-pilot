using BirkNext.TestPlanning;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-02 (scenario-first): a scenario without a user story is shown with its functional area — in the list and in the breadcrumb — never as
/// «Uten brukerhistorie»; a scenario with a user story keeps its US/AC; nothing is invented.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    [Fact]
    public void S1_a_case_without_a_user_story_shows_its_functional_area_and_one_with_a_story_its_story()
    {
        Setup(Plan(Case("ui1", "Barnespesifikke roller: «Aktiver»", expected: null, capability: ScenarioOwnership.UiSource), Case("c1", "Submit a valid report", story: Story6)));
        _api.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((new ScenarioDiscoveryResult
        {
            DiscoveryId = "d1", ProjectKey = "library",
            Candidates =
            [
                new DiscoveredScenario { CandidateId = "ui1", ProjectKey = "library", Title = "Barnespesifikke roller: «Aktiver»", Area = "Barnespesifikke roller", CapabilityId = ScenarioOwnership.UiSource },
                new DiscoveredScenario { CandidateId = "c1", ProjectKey = "library", Title = "Submit a valid report", Story = Story6, NumberInStory = 1, ExpectedBehaviour = "Stored" },
            ],
        }, (string?)null));
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=ui1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));

        cut.Find("[data-testid=mtp-breadcrumb-area]").TextContent.Should().Be("Barnespesifikke roller");
        cut.Find("[data-testid=mtp-breadcrumb]").TextContent.Should().NotContain("Uten brukerhistorie");
        cut.Find("[data-testid=mtp-scenario][data-key] [data-testid=mtp-row-area]").TextContent.Should().Be("Barnespesifikke roller");
        cut.FindAll("[data-testid=mtp-row-story]").Select(s => s.TextContent).Should().Equal(["US6"], "the story only where there is one");
    }
}
