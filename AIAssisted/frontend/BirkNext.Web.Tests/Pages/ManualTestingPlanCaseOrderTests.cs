using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Planlegg og klargjør, 2026-12-07 (user: «fix all» of the ten suggestions, plus Verktøy/Miljø/System choices, a «⋯» menu per case with delete,
/// and Godkjent/Venter på svar badges): the case reads top to bottom, shared facts are said once, a hindrance asks before approval.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    [Fact]
    public void Order_title_and_purpose_come_first_then_before_you_start_then_steps_then_testform()
    {
        Setup(Plan(Case("c1", "Submit a valid report")));
        var cut = Open();
        var html = cut.Find("[data-testid=mtp-editor]").InnerHtml;
        int At(string testId) => html.IndexOf($"data-testid=\"{testId}\"", StringComparison.Ordinal);
        At("mtp-title").Should().BeLessThan(At("mtp-purpose"));
        At("mtp-purpose").Should().BeLessThan(At("mtp-before"));
        At("mtp-before").Should().BeLessThan(At("mtp-steps"));
        At("mtp-steps").Should().BeLessThan(At("mtp-kind"));
        cut.Find("[data-testid=mtp-before]").InnerHtml.Should().Contain("mtp-preconditions").And.Contain("mtp-environment").And.Contain("mtp-testdata-need").And.Contain("mtp-blocked-by");
        cut.Find("[data-testid=mtp-kind]").TextContent.Should().Contain("Testform").And.NotContain("Testtype");
    }

    [Fact]
    public void An_overall_expected_result_that_repeats_the_last_step_is_said_once()
    {
        var c = Case("c1", "Submit a valid report", expected: "Kvittering vises.") with { Generated = Case("c1", "x").Generated with { StepExpected = ["The form opens", "Kvittering vises"], ExpectedResult = "Kvittering vises." } };
        Setup(Plan(c));
        var cut = Open();
        cut.FindAll("[data-testid=mtp-expected]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-expected-same]").TextContent.Should().Contain("steg 2");
        cut.Find("[data-testid=mtp-expected-own]").Click();
        cut.Find("[data-testid=mtp-expected]").GetAttribute("value").Should().Be("Kvittering vises.");
    }

    [Fact]
    public void A_hindrance_is_a_status_at_the_top_and_approval_asks_first()
    {
        Setup(Plan(Case("c1", "Submit a valid report", steps: ["Open the form"]) with { Edits = new TestCaseEdits { BlockedBy = "Testdata mangler", StepExpected = ["The form opens"] } }));
        var cut = Open();
        cut.Find("[data-testid=mtp-detail-blocked]").TextContent.Should().Contain("Hindring");
        cut.Find("[data-testid=mtp-approve]").TextContent.Should().Be("Godkjenn …");
        cut.Find("[data-testid=mtp-approve]").Click();
        cut.FindAll("[data-testid=mtp-approve-warning]").Select(w => w.TextContent).Should().Contain(w => w.StartsWith("Hindring registrert"));
    }

    [Fact]
    public void The_title_is_not_repeated_by_a_heading_for_a_hand_written_case()
    {
        Setup(Plan(Case("m1", "Mål tiden for 2 000 rapporter", kind: ScenarioSourceKind.Manual)));
        var cut = Open();
        cut.FindAll("[data-testid=mtp-scenario-heading]").Should().BeEmpty();
    }

    [Fact]
    public void A_status_every_case_shares_is_said_once()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B")));
        var cut = Open();
        cut.Find("[data-testid=mtp-list-note]").TextContent.Should().Contain("«Utkast»");
        cut.FindAll("[data-testid=mtp-case-state]").Should().BeEmpty();
    }

    [Fact]
    public void Godkjent_and_Venter_pa_svar_always_mark_the_case()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B", review: TestCaseReviewState.Accepted), Case("c3", "C", review: TestCaseReviewState.NeedsClarification)));
        var cut = Open();
        cut.FindAll("[data-testid=mtp-case-state]").Select(b => b.TextContent).Should().Contain("Godkjent for kjøring").And.Contain("Venter på svar");
    }

    [Fact]
    public void The_case_menu_deletes_a_case_with_a_save_without_it()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B")));
        SaveTestPlanDraftRequest? sent = null;
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((Plan(Case("c1", "A")) with { Revision = 4 }, (string?)null));
        var cut = Open();
        cut.Find("[data-testid=mtp-case-menu][data-case=c2]").Click();
        var items = cut.FindAll("[data-testid=mtp-case-menu-list] [role=menuitem]").Select(b => b.GetAttribute("data-action")).ToList();
        items.Should().Contain(["open", "preview", "ready", "clarify", "approve", "exclude", "delete"]);
        cut.Find("[data-testid=mtp-case-menu-list] [data-action=delete]").Click();
        cut.Find("[data-testid=mtp-case-delete-yes]").Click();
        sent!.ScenarioIds.Should().Equal("c1");
        cut.Find("[data-testid=mtp-notice]").TextContent.Should().Be("Testtilfellet er slettet.");
    }

    [Fact]
    public void Suggestions_read_the_system_environment_tool_response_and_load_from_the_case_text()
    {
        var form = new P.CaseForm
        {
            TestKind = ScenarioTestKind.Technical, Title = "Ytelse ved innsending", Purpose = "Rapportinntaket tåler normal last.",
            Preconditions = "SkoleService kjører i QA. Lasttesten kjøres med k6.",
            Steps = [new P.StepRow { Action = "Send 10 000 rapporter, 2 000 per time.", Expected = "95 % innen 5 sekunder." }],
        };
        var fill = CaseFillSuggestions.For(form, "Ytelsestest", ["SkoleService", "Barnehage"], null);
        fill.Should().Contain(s => s.Key == "system" && s.Value == "SkoleService")
            .And.Contain(s => s.Key == "tools" && s.Value == "k6")
            .And.Contain(s => s.Key == "response" && s.Value == "95 % innen 5 sekunder")
            .And.Contain(s => s.Key == CaseFillSuggestions.TestTypeKey && s.Value == nameof(TestCaseType.Performance))
            .And.Contain(s => s.Key == CaseFillSuggestions.EnvironmentPrerequisitesKey && s.Value == "QA-miljøet");
        var load = CaseFillSuggestions.Load(form);
        (load.Total, load.PerHour, load.Percentile, load.WithinMs).Should().Be((10000L, 2000d, 95d, 5000d));
        CaseFillSuggestions.IsPerformance(form, "Ytelsestest").Should().BeTrue();
        CaseFillSuggestions.PerformanceReviewHref("Ytelse", load).Should().Contain("ratePerHour=2000").And.Contain("targetMs=5000").And.Contain("total=10000");
        CaseFillSuggestions.ToReportChecks(form, load);
        form.Steps.Should().OnlyContain(s => s.Action.Contains("rapporten") || s.Action.Contains("Performance Test Review"));
        CaseFillSuggestions.AreReportChecks(form).Should().BeTrue();
    }

    [Fact]
    public void Venter_pa_svar_asks_the_question_first_and_sends_it_from_the_bar_and_the_case_menu()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B")));
        _api.Setup(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ReviewTestCaseRequest r, CancellationToken _) => (Plan(Case("c1", "A", review: r.ScenarioId == "c1" ? r.State : TestCaseReviewState.Generated), Case("c2", "B", review: r.ScenarioId == "c2" ? r.State : TestCaseReviewState.Generated)) with { Revision = 4 }, (string?)null));
        var cut = Open();

        cut.Find("[data-testid=mtp-clarify]").Click();
        _api.Verify(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never, "the server needs the question; the button alone failed");
        cut.Find("[data-testid=mtp-clarify-yes]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mtp-clarify-why]").Input("Seks eller sju deler? (PO)");
        cut.Find("[data-testid=mtp-clarify-yes]").Click();
        cut.WaitForAssertion(() => _api.Verify(x => x.ReviewAsync(PlanId, new ReviewTestCaseRequest(3, "c1", TestCaseReviewState.NeedsClarification, "Seks eller sju deler? (PO)"), It.IsAny<CancellationToken>()), Times.Once));
        cut.FindAll("[data-testid=mtp-clarify-confirm]").Should().BeEmpty();

        cut.Find("[data-testid=mtp-case-menu][data-case=c2]").Click();
        cut.Find("[data-testid=mtp-case-menu-list] [data-action=clarify]").Click();
        cut.Find("[data-testid=mtp-clarify-confirm]");
    }

    [Fact]
    public void Verktoy_offers_the_tool_menu_names()
    {
        CaseToolOptions.All.Should().StartWith(CaseTools.Manual).And.Contain(["API Quality Review", "Contract Testing", "Integration Quality Review", "Frontend Quality Review", "Performance Test Review", CaseTools.EndpointDiscovery]);
    }

    [Fact]
    public void Expand_and_collapse_all_open_and_close_every_case_list()
    {
        Setup(Plan(Case("c1", "A", scenarioKey: "s1"), Case("c2", "B", scenarioKey: "s1"), Case("c3", "C", scenarioKey: "s1"), Case("d1", "D", scenarioKey: "s2"), Case("d2", "E", scenarioKey: "s2"), Case("d3", "F", scenarioKey: "s2")));
        var cut = Open();
        cut.Find("[data-testid=mtp-suites-open]").GetAttribute("role").Should().Be("switch", "one switch, not two links");
        cut.Find("[data-testid=mtp-suites-open]").Change(true);
        cut.FindAll("[data-testid=mtp-case-group]").Should().OnlyContain(g => g.HasAttribute("open"));
        cut.Find("[data-testid=mtp-suites-open]").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=mtp-suites-open]").Change(false);
        cut.FindAll("[data-testid=mtp-case-group]").Count(g => g.HasAttribute("open")).Should().BeLessThanOrEqualTo(1, "only the list holding the open case stays open");
    }
}
