using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Moq;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-02 (Planlegg og klargjør + Testplaner redesign): one overflow menu, a compact plan header, structure tools only in «Endre struktur»,
/// source-supported classification suggestions that never overwrite a tester's choice, and «Prioriter manuell test» only for manual work.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static DiscoveredScenario PackJourney(string id) => new()
    {
        CandidateId = id, ProjectKey = "library", CapabilityId = ScenarioOwnership.IntegrationJourneys, Type = ScenarioCandidateType.Integration,
        Title = "E2E-01 · Event metadata correct", ExpectedBehaviour = "The event carries its metadata",
    };

    private static DiscoveredScenario GuideFlow(string id) => new()
    {
        CandidateId = id, ProjectKey = "library", CapabilityId = ScenarioOwnership.SystemGuide, Type = ScenarioCandidateType.BusinessE2E,
        Title = "Rapportmottak · submit an attendance report", ExpectedBehaviour = "The report is received",
    };

    [Fact]
    public void R1_the_overflow_menu_is_closed_until_opened_and_closes_on_a_choice_and_on_escape()
    {
        var chosen = 0;
        var cut = Render<OverflowMenu>(p => p.Add(x => x.TestId, "m").Add(x => x.ChildContent, (RenderFragment)(b =>
        {
            b.OpenElement(0, "button"); b.AddAttribute(1, "class", "msb-menu-item"); b.AddAttribute(2, "data-testid", "item");
            b.AddAttribute(3, "onclick", EventCallback.Factory.Create(this, () => chosen++)); b.AddContent(4, "Arkiver"); b.CloseElement();
        })));
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeTrue("closed by default");
        cut.Find("[data-testid=m-toggle]").GetAttribute("aria-expanded").Should().Be("false");
        cut.Find("[data-testid=m-toggle]").Click();
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeFalse();
        cut.Find("[data-testid=m-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        cut.Find("[data-testid=item]").Click();
        chosen.Should().Be(1);
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeTrue("a choice closes the menu");
        cut.Find("[data-testid=m-toggle]").Click();
        cut.Find("[data-testid=m]").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        cut.Find("[role=menu]").HasAttribute("hidden").Should().BeTrue("Escape closes it");
    }

    [Fact]
    public void R2_classification_is_suggested_from_the_source_never_guessed_and_a_reviewer_decision_wins()
    {
        var packCase = Case("e1", "E2E-01 · Event metadata correct", capability: ScenarioOwnership.IntegrationJourneys, type: ScenarioCandidateType.Integration);
        var pack = P.SuggestClassification(PackJourney("e1"), packCase, null);
        pack.Kind.Should().Be(ScenarioTestKind.Technical, "a test-pack checkpoint is classified as technical E2E work (e2e-rules/4)");
        pack.KindBasis.Should().Contain("kilden klassifiserer");
        pack.Level.Should().Be(ScenarioTestLevel.Integration, "the candidate type states the boundary");

        var guideCase = Case("g1", "Rapportmottak · submit an attendance report", capability: ScenarioOwnership.SystemGuide, type: ScenarioCandidateType.BusinessE2E);
        var guide = P.SuggestClassification(GuideFlow("g1"), guideCase, null);
        guide.Kind.Should().NotBe(ScenarioTestKind.Technical, "a documented business flow is never made technical by being E2E");
        guide.Level.Should().Be(ScenarioTestLevel.EndToEnd);

        var decided = P.SuggestClassification(PackJourney("e1"), packCase, new ScenarioTestKindDecision { ScenarioId = "e1", Kind = ScenarioTestKind.Manual, By = "Kari" });
        decided.Kind.Should().Be(ScenarioTestKind.Manual, "a person's decision in Finn og forstå wins");
        decided.KindBasis.Should().Contain("Kari");

        var unknown = P.SuggestClassification(null, Case("x", "Hand-written"), null);
        unknown.Kind.Should().BeNull("no scenario: nothing is proposed");
        unknown.Level.Should().BeNull("an acceptance scenario does not state its boundary: «Uavklart» proposes nothing");
    }

    [Fact]
    public void R2b_a_manual_case_is_suggested_end_to_end_and_functional_unless_the_source_says_otherwise()
    {
        var hand = Case("x", "Hand-written");
        var manual = P.SuggestClassification(null, hand, null, ScenarioTestKind.Manual);
        manual.Level.Should().Be(ScenarioTestLevel.EndToEnd);
        manual.Type.Should().Be(ScenarioRequirementType.Functional);
        manual.LevelBasis.Should().Be(P.ManualDefaultBasis);
        P.SuggestClassification(null, hand, null, ScenarioTestKind.Technical).Level.Should().BeNull("only a manual case gets the default");

        var packCase = Case("e1", "E2E-01 · Event metadata correct", capability: ScenarioOwnership.IntegrationJourneys, type: ScenarioCandidateType.Integration);
        P.SuggestClassification(PackJourney("e1"), packCase, null, ScenarioTestKind.Manual).Level.Should().Be(ScenarioTestLevel.Integration, "a stated boundary is kept");
    }

    [Fact]
    public void R2c_a_case_whose_source_names_no_test_data_starts_as_trenger_ikke_testdata()
    {
        var none = Case("x", "Hand-written");
        P.DefaultTestDataNeed(none).Should().Be(TestDataNeed.NotRequired);
        P.TestDataNeedIsDefault(none).Should().BeTrue();
        P.CaseForm.From(none).TestDataNeed.Should().Be(TestDataNeed.NotRequired);
        P.CaseForm.From(none).IsDirty(none).Should().BeFalse("the default is not an edit");
        var named = none with { Generated = none.Generated with { RequiredTestData = "Et barn med aktiv sak" } };
        P.DefaultTestDataNeed(named).Should().Be(TestDataNeed.Required);
        var decided = none with { Edits = none.Edits with { TestDataNeed = TestDataNeed.Required } };
        P.DefaultTestDataNeed(decided).Should().Be(TestDataNeed.Required, "a person's choice wins");
    }

    [Fact]
    public void R3_a_missing_automated_test_alone_never_means_prioritise_manual_testing()
    {
        DeveloperTestCoveragePresentation.PrioritiseManual(TechnicalCoveragePresentation.State.NoKnownTest, manualWork: true).Should().BeTrue();
        DeveloperTestCoveragePresentation.PrioritiseManual(TechnicalCoveragePresentation.State.NoKnownTest, manualWork: false).Should().BeFalse();
        DeveloperTestCoveragePresentation.Meaning(TechnicalCoveragePresentation.State.NoKnownTest, manualWork: false).Should().NotContain("Prioriter manuell test");
    }

    [Fact]
    public void R4_the_editor_shows_suggestions_next_to_unset_fields_and_applies_them_only_to_empty_fields()
    {
        var packCase = Case("e1", "E2E-01 · Event metadata correct", capability: ScenarioOwnership.IntegrationJourneys, type: ScenarioCandidateType.Integration);
        Setup(Plan(packCase));
        _api.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ScenarioDiscoveryResult { DiscoveryId = "d1", ProjectKey = "library", Candidates = [PackJourney("e1")] }, (string?)null));
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=e1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-editor]"));

        cut.Find("[data-testid=mtp-kind-suggested]").TextContent.Should().Be("Forslag: Teknisk");
        cut.FindAll("[data-testid=mtp-kind-unset]").Should().BeEmpty("a source-supported suggestion is shown instead of a bare «Ikke angitt»");
        cut.Find("[data-testid=mtp-level-suggested]").GetAttribute("data-level").Should().Be(nameof(ScenarioTestLevel.Integration));
        cut.FindAll("[data-testid=mtp-save]").Should().NotBeEmpty();
        cut.Find("[data-testid=mtp-save]").HasAttribute("disabled").Should().BeTrue("a suggestion is not an edit");

        // The tester chooses Manuell first: «Bruk forslagene» fills only the EMPTY fields.
        cut.Find("[data-testid=mtp-kind-option][data-kind=Manual]").Click();
        cut.Find("[data-testid=mtp-apply-suggestions]").Click();
        cut.Find("[data-testid=mtp-kind]").GetAttribute("data-kind").Should().Be(nameof(ScenarioTestKind.Manual), "the tester's choice is kept");
        cut.FindAll("[data-testid=mtp-level-suggested]").Should().BeEmpty("the level was applied");
        cut.FindAll("[data-testid=mtp-apply-suggestions]").Should().BeEmpty();
    }

    [Fact]
    public void R5_structure_tools_are_in_each_levels_menu_and_the_header_keeps_one_menu()
    {
        Setup(Standard());
        var cut = Open($"manual-testing/plan?draft={PlanId}");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-master]"));

        // 2026-12-07 (user: «Do we need Endre struktur in Testplan ... menu»): no structure mode; each level has its own ⋯ menu, always shown.
        cut.FindAll("[data-testid=mtp-structure-mode]").Should().BeEmpty();
        cut.FindAll("[data-testid=mtp-scenario-menu]").Should().NotBeEmpty();
        cut.Find("[data-testid=mtp-plan-menu] [data-testid=mtp-add-suite]").Should().NotBeNull("2026-12-08: a new top-level group is made here");

        var bar = cut.Find("[data-testid=mtp-planbar]");
        bar.QuerySelector("[data-testid=mtp-plan-menu] [data-testid=mtp-transfer]").Should().NotBeNull("secondary actions are in «Flere handlinger»");
        bar.QuerySelector("[data-testid=mtp-plan-menu] [data-testid=mtp-archive]").Should().NotBeNull();
        bar.QuerySelectorAll(".btn-primary").Should().BeEmpty("the header has no plan-name buttons and no competing primary");
        cut.Find("[data-testid=mtp-source-details] [data-testid=mtp-plan-revision]").TextContent.Should().StartWith("Revisjon 3");
    }

    [Fact]
    public void R6_the_list_groups_by_functional_area_or_end_to_end_flow_from_the_sources_without_changing_the_plan()
    {
        var packCase = Case("e1", "E2E-01 · Event metadata correct", capability: ScenarioOwnership.IntegrationJourneys, type: ScenarioCandidateType.Integration);
        var formCase = Case("f1", "Submit the form", capability: ScenarioOwnership.UiSource, type: ScenarioCandidateType.UiFunctional);
        Setup(Plan(packCase, formCase));
        var journey = PackJourney("e1") with { Area = "Rapportmottak" };
        var form = new DiscoveredScenario { CandidateId = "f1", ProjectKey = "library", CapabilityId = ScenarioOwnership.UiSource, Type = ScenarioCandidateType.UiFunctional,
            Title = "Submit the form", Area = "Skjema", ExpectedBehaviour = "Stored" };
        _api.Setup(x => x.LastDiscoveryAsync("library", It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ScenarioDiscoveryResult { DiscoveryId = "d1", ProjectKey = "library", Candidates = [journey, form] }, (string?)null));
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=e1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-grouping]"));

        cut.Find("[data-testid=mtp-grouping]").Change("Area");
        cut.FindAll("[data-testid=mtp-group]").Select(g => g.GetAttribute("data-group")).Should().Equal(["Rapportmottak", "Skjema"], "the areas the sources name");
        cut.Find("[data-testid=mtp-grouping]").Change("Flow");
        cut.FindAll("[data-testid=mtp-group]").Select(g => g.GetAttribute("data-group")).Should().Equal(["Rapportmottak", "Ikke ende-til-ende"],
            "the pack journey is an E2E flow; a single page is not");
        cut.FindAll("[data-testid=mtp-case]").Should().HaveCount(2, "a view: every case is still listed");
        _api.Verify(x => x.SaveAsync(It.IsAny<Guid>(), It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
