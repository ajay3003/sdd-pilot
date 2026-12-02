using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-02 (user report): in Finn og forstå a scenario without a user story — «Barnespesifikke roller: «Aktiver»», «Trenger avklaring» — was
/// selected and «Forbered testtilfeller» clicked; Planlegg og klargjør said «1 scenario valgt i Finn og forstå» but showed the most recently
/// changed plan's first case (US2 «Fanebasert navigasjon»). Root cause: a stored selection counted as a hand-over that OPENS the newest plan and
/// its first case. Now the selection is the page's content until the tester picks a new or an existing plan; duplicates are not added; the newly
/// added scenario's case is opened.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static readonly CoverageUserStory Us2 = new() { Key = "Frontend/specs/001-initial-dashboard/spec.md#us2", StoryId = "US2", Title = "Fanebasert navigasjon", SpecificationPath = "Frontend/specs/001-initial-dashboard/spec.md" };

    /// <summary>An existing plan (Standard: c1 «Submit a valid report» first) and the discovery: c1, «Aktiver» without a story (no expected result),
    /// and «Bekreft» with a story.</summary>
    private void SetupHandover(string[] selection)
    {
        Setup(selection: selection);
        _api.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((new ScenarioDiscoveryResult
        {
            DiscoveryId = "d1", ProjectKey = "library",
            Candidates =
            [
                new DiscoveredScenario { CandidateId = "c1", ProjectKey = "library", Title = "Submit a valid report", Story = Story6, NumberInStory = 1, ExpectedBehaviour = "Stored" },
                new DiscoveredScenario { CandidateId = "aktiver", ProjectKey = "library", Title = "Barnespesifikke roller: «Aktiver»", Area = "Barnespesifikke roller", CapabilityId = ScenarioOwnership.UiSource },
                new DiscoveredScenario { CandidateId = "faner", ProjectKey = "library", Title = "Forsiden viser tilgjengelige moduler", Story = Us2, NumberInStory = 1, ExpectedBehaviour = "Modulene vises" },
            ],
        }, (string?)null));
    }

    [Fact]
    public void H1_a_selection_without_a_chosen_plan_is_the_pages_content_and_no_unrelated_plan_or_case_is_opened()
    {
        SetupHandover(["aktiver"]);
        var cut = Open("manual-testing/plan");

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-handover]"));
        cut.Find("#mtp-handover-h").TextContent.Should().Be("Valgte scenarioer (1)");
        var item = cut.Find("[data-testid=mtp-handover-item]");
        item.GetAttribute("data-candidate").Should().Be("aktiver");
        item.QuerySelector(".mtp-handover-title")!.TextContent.Should().Be("Barnespesifikke roller: «Aktiver»");
        cut.FindAll("[data-testid=mtp-planbar]").Should().BeEmpty("the existing plan is not opened by the selection");
        cut.FindAll("[data-testid=mtp-editor]").Should().BeEmpty("no unrelated test case is shown as if it were the selection");
        cut.FindAll("[data-testid=mtp-start]").Should().BeEmpty();
        _api.Verify(x => x.DraftAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never, "no plan is read until the tester picks one");
        _api.Verify(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never, "nothing is created by itself");
    }

    [Fact]
    public void H2_a_scenario_without_a_user_story_shows_its_area_and_readiness_and_no_invented_story()
    {
        SetupHandover(["aktiver", "faner"]);
        var cut = Open("manual-testing/plan");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mtp-handover-item]").Should().HaveCount(2));

        var aktiver = cut.Find("[data-testid=mtp-handover-item][data-candidate=aktiver]");
        aktiver.QuerySelector("[data-testid=mtp-handover-context]")!.TextContent.Should().Be("Barnespesifikke roller", "its area; no user story is invented");
        aktiver.QuerySelector("[data-testid=mtp-handover-status]")!.TextContent.Should().Be("Mangler grunnlag", "no expected result in the source");
        cut.Find("[data-testid=mtp-handover-item][data-candidate=faner] [data-testid=mtp-handover-context]").TextContent.Should().EndWith("US2 Fanebasert navigasjon",
            "the user story only where one exists");
    }

    [Fact]
    public void H3_Ny_testplan_med_disse_creates_a_plan_of_exactly_the_selection_and_opens_the_newly_added_case()
    {
        SetupHandover(["aktiver"]);
        var created = Plan(Case("c1", "Submit a valid report", story: Story6), Case("aktiver", "Aktivere barnespesifikk rolle", expected: null)) with { PlanName = "Testplan ny" };
        CreateProjectTestPlanRequest? sent = null;
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CreateProjectTestPlanRequest, CancellationToken>((r, _) => sent = r).ReturnsAsync((created, (string?)null));
        var cut = Open("manual-testing/plan");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-handover-new]"));

        cut.Find("[data-testid=mtp-handover-new]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));
        (sent!.CandidateIds.Single(), sent.DraftId, sent.DiscoveryId).Should().Be(("aktiver", (Guid?)null, "d1"));
        cut.Find("[data-testid=mtp-title]").GetAttribute("value").Should().Be("Aktivere barnespesifikk rolle", "the newly added scenario's case, not the plan's first");
        cut.FindAll("[data-testid=mtp-handover]").Should().BeEmpty();
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "sessionStorage.removeItem" && i.Arguments[0]!.ToString() == TabDraftStore.SelectionKey("library"));
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith($"manual-testing/plan?draft={PlanId}", "a reload stays in the new plan");
    }

    [Fact]
    public void H4_adding_to_a_chosen_plan_skips_scenarios_already_in_it_says_so_and_opens_the_new_one()
    {
        SetupHandover(["c1", "aktiver"]);
        CreateProjectTestPlanRequest? sent = null;
        _api.Setup(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()))
            .Callback<CreateProjectTestPlanRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync((Plan([.. Standard().Cases, Case("aktiver", "Aktivere barnespesifikk rolle", expected: null)]) with { Revision = 4 }, (string?)null));
        var cut = Open("manual-testing/plan");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-handover-plan]"));
        cut.Find("[data-testid=mtp-handover-add]").HasAttribute("disabled").Should().BeTrue("a plan must be chosen first");

        cut.Find("[data-testid=mtp-handover-plan]").Change(PlanId.ToString());
        cut.Find("[data-testid=mtp-handover-add]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]"));
        sent!.CandidateIds.Should().Equal(["aktiver"], "c1 is already in the plan: never added twice");
        (sent.DraftId, sent.BaseRevision).Should().Be(((Guid?)PlanId, (int?)3));
        cut.Find("[data-testid=mtp-notice]").TextContent.Should().Be("1 scenario lagt til i «Library – test plan». 1 fantes allerede i planen og ble ikke lagt til igjen.");
        cut.Find("[data-testid=mtp-title]").GetAttribute("value").Should().Be("Aktivere barnespesifikk rolle");
    }

    [Fact]
    public void H5_when_every_selected_scenario_is_already_in_the_plan_nothing_is_added_and_its_case_is_opened()
    {
        SetupHandover(["c1"]);
        var cut = Open("manual-testing/plan");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-handover-plan]"));
        cut.Find("[data-testid=mtp-handover-plan]").Change(PlanId.ToString());
        cut.Find("[data-testid=mtp-handover-add]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]").TextContent.Should().Be("Scenarioet finnes allerede i «Library – test plan». Ingenting ble lagt til."));
        _api.Verify(x => x.CreateProjectAsync(It.IsAny<CreateProjectTestPlanRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.Find("[data-testid=mtp-title]").GetAttribute("value").Should().Be("Submit a valid report", "the selected scenario's own case");
    }

    [Fact]
    public void H6_selected_scenarios_no_longer_in_the_current_scenarios_are_said_and_left_out()
    {
        SetupHandover(["aktiver", "removed-1", "removed-2"]);
        var cut = Open("manual-testing/plan");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-handover-unknown]"));
        cut.Find("[data-testid=mtp-handover-unknown]").TextContent.Should().StartWith("2 valgte scenarioer finnes ikke i gjeldende scenarioer");
        cut.FindAll("[data-testid=mtp-handover-item]").Select(i => i.GetAttribute("data-candidate")).Should().Equal("aktiver");
    }

    [Fact]
    public void H7_Fjern_utvalget_clears_the_stored_selection_and_shows_the_start_choice()
    {
        SetupHandover(["aktiver"]);
        var cut = Open("manual-testing/plan");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-handover-clear]"));
        cut.Find("[data-testid=mtp-handover-clear]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-start]"));
        cut.FindAll("[data-testid=mtp-handover]").Should().BeEmpty();
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "sessionStorage.removeItem" && i.Arguments[0]!.ToString() == TabDraftStore.SelectionKey("library"));
    }

    [Fact]
    public void H8_an_explicitly_opened_plan_keeps_the_banner_to_add_the_selection_to_it()
    {
        SetupHandover(["aktiver"]);
        var cut = Open($"manual-testing/plan?draft={PlanId}");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-planbar]"));
        cut.FindAll("[data-testid=mtp-handover]").Should().BeEmpty("the tester chose this plan");
        cut.Find("[data-testid=mtp-selection]").TextContent.Should().Contain("1 scenario valgt");
    }
}
