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
    public void Cards_what_is_tested_first_classification_with_one_suggestion_bar_and_the_rest_folded_under_Mer()
    {
        // 2026-12-08 (user: «testilfelle form should be stylish - not old school UI and we need to remove noise»).
        Setup(Plan(Case("c1", "Submit a valid report")));
        var cut = Open();
        var html = cut.Find("[data-testid=mtp-editor]").InnerHtml;
        int At(string testId) => html.IndexOf($"data-testid=\"{testId}\"", StringComparison.Ordinal);
        cut.Find("[data-testid=mtp-card-what]").InnerHtml.Should().Contain("mtp-title").And.Contain("mtp-purpose").And.NotContain("mtp-steps");
        cut.Find("[data-testid=mtp-before]").HasAttribute("open").Should().BeFalse("«Før du starter» is folded without a hindrance");
        var classes = cut.Find("[data-testid=mtp-card-class]").InnerHtml;
        classes.Should().Contain("mtp-kind").And.Contain("mtp-testtype").And.Contain("mtp-execution").And.Contain("mtp-priority").And.Contain("mtp-case-level").And.NotContain("mtp-case-type");
        // 2026-12-10 (user: «why 2 fields with same combobox items»; «add tooltip»): Integrasjon / Ende-til-ende only in Testnivå; every field says its question.
        cut.FindAll("[data-testid=mtp-testtype] option").Select(o => o.TextContent).Should().NotContain(["Integrasjon", "Ende-til-ende"]);
        cut.FindAll("[data-testid=mtp-case-level] option").Select(o => o.TextContent).Should().Contain(["Integrasjon", "Ende til ende"]);
        foreach (var (id, question) in new[] { ("mtp-help-form", "Testform – hvordan testes det?"), ("mtp-help-type", "Testtype – hvilken egenskap testes?"),
                     ("mtp-help-execution", "Utførelse – hvem eller hva kjører testen?"), ("mtp-help-priority", "Prioritet – hvor viktig er testen?"), ("mtp-help-level", "Testnivå – hvor mye av systemet dekker testen?") })
            cut.Find($"[data-testid=mtp-card-class] [data-testid={id}]").GetAttribute("title").Should().StartWith(question);
        At("mtp-steps").Should().BeLessThan(At("mtp-card-class"));
        At("mtp-card-class").Should().BeLessThan(At("mtp-more"));
        var more = cut.Find("[data-testid=mtp-more]");
        more.HasAttribute("open").Should().BeFalse("«Mer» is folded");
        more.InnerHtml.Should().Contain("mtp-estimate").And.Contain("mtp-comments").And.Contain("mtp-evidence");
        cut.Find("[data-testid=mtp-more-summary]").TextContent.Should().Be("Estimat, kommentarer, ta vare på og skjermbilder");
        cut.Find("[data-testid=mtp-comments]").Input("Kjent avvik");
        cut.Find("[data-testid=mtp-more-summary]").TextContent.Should().EndWith("· kommentarer", "the summary says what is filled in");
        // Every suggestion sits in the one bar, beside «Bruk alle».
        foreach (var s in cut.FindAll(".mtp-suggestion"))
            s.Closest("[data-testid=mtp-suggestions]").Should().NotBeNull();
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
        cut.Find("[data-testid=mtp-status]").Click();
        cut.Find("[data-testid=mtp-approve]").QuerySelector(".mtp-status-item-label")!.TextContent.Should().Be("Godkjenn for kjøring …");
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
    public void Status_is_shown_on_each_case_in_the_list_and_in_the_bar_only()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B")));
        var cut = Open();
        cut.FindAll("[data-testid=mtp-case-state]").Select(s => s.TextContent.Trim()).Should().Equal("Utkast", "Utkast");
        cut.FindAll("[data-testid=mtp-list-note]").Should().BeEmpty("no «Alle har status» line");
        cut.FindAll("[data-testid=mtp-detail-state]").Should().BeEmpty("no status badge in the case head");
        cut.Find("[data-testid=mtp-status]").TextContent.Should().Contain("Utkast");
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
        Setup(Plan(Case("c1", "A"), Case("c2", "B", kind: ScenarioSourceKind.Manual)));
        SaveTestPlanDraftRequest? sent = null;
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((Plan(Case("c1", "A")) with { Revision = 4 }, (string?)null));
        var cut = Open();
        cut.Find("[data-testid=mtp-case-menu][data-case=c2]").Click();
        var items = cut.FindAll("[data-testid=mtp-case-menu-list] [role=menuitem]").Select(b => b.GetAttribute("data-action")).ToList();
        items.Should().Contain(["remove", "delete"]).And.NotContain(["open", "preview", "ready", "clarify", "approve", "exclude"], "2026-12-07: status and opening live in the editor, once");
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
    public void Venter_pa_svar_asks_the_question_first_and_then_offers_svar_mottatt()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B")));
        _api.Setup(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ReviewTestCaseRequest r, CancellationToken _) => (Plan(Case("c1", "A", review: r.ScenarioId == "c1" ? r.State : TestCaseReviewState.Generated), Case("c2", "B", review: r.ScenarioId == "c2" ? r.State : TestCaseReviewState.Generated)) with { Revision = 4 }, (string?)null));
        var cut = Open();

        cut.Find("[data-testid=mtp-status]").Click();
        cut.Find("[data-testid=mtp-clarify]").Click();
        _api.Verify(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()), Times.Never, "the server needs the question; the button alone failed");
        cut.Find("[data-testid=mtp-clarify-yes]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mtp-clarify-confirm]").Closest("[data-testid=mtp-actions]").Should().NotBeNull(
            "2026-12-07 (user: «venter på svar does not work»): the question is asked in the sticky action bar, never below the visible area");
        cut.Find("[data-testid=mtp-clarify-why]").Input("Seks eller sju deler? (PO)");
        cut.Find("[data-testid=mtp-clarify-why]").KeyDown("Enter");
        cut.WaitForAssertion(() => _api.Verify(x => x.ReviewAsync(PlanId, new ReviewTestCaseRequest(3, "c1", TestCaseReviewState.NeedsClarification, "Seks eller sju deler? (PO)"), It.IsAny<CancellationToken>()), Times.Once));
        cut.FindAll("[data-testid=mtp-clarify-confirm]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-status]").GetAttribute("data-state").Should().Be(nameof(TestCaseReviewState.NeedsClarification));
        cut.Find("[data-testid=mtp-ready]").TextContent.Should().Be("Svar mottatt – klar for gjennomgang", "the next step after an answer");
    }

    [Fact]
    public void Tester_2026_12_07_changing_only_test_level_and_scenario_type_of_an_approved_case_enables_save()
    {
        Setup(Plan(Case("c1", "A", review: TestCaseReviewState.Accepted)));
        var cut = Open();
        cut.Find("[data-testid=mtp-save]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=mtp-case-level]").Change(nameof(ScenarioTestLevel.EndToEnd));
        cut.Find("[data-testid=mtp-save]").HasAttribute("disabled").Should().BeFalse("Testnivå changed");
        cut.Find("[data-testid=mtp-discard]").Click();
        cut.Find("[data-testid=mtp-testtype]").Change(nameof(TestCaseType.Performance));
        cut.Find("[data-testid=mtp-save]").HasAttribute("disabled").Should().BeFalse("Testtype changed (Scenariotype follows it since 2026-12-10)");
    }

    [Fact]
    public void Status_control_shows_the_status_the_next_step_and_the_other_changes_with_when_to_use_them()
    {
        Setup(Plan(Case("c1", "A")));
        var cut = Open();
        cut.Find("[data-testid=mtp-status]").TextContent.Should().Contain("Utkast");
        cut.Find("[data-testid=mtp-ready]").ClassList.Should().Contain("btn-primary");
        cut.FindAll("[data-testid=mtp-status-menu]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-status]").Click();
        var items = cut.FindAll("[data-testid=mtp-status-menu] [role=menuitem]");
        items.Select(i => i.GetAttribute("data-testid")).Should().Equal(["mtp-approve", "mtp-clarify"], "2026-12-08: «Fjern fra testplanen» lives in the case ⋯ menu only");
        items[0].TextContent.Should().Contain("Det betyr ikke at testen er kjørt");
        cut.FindAll("[data-testid=mtp-ready]").Should().HaveCount(1, "the next step is not repeated in the menu");

        cut.Find("[data-testid=mtp-status-help]").Click();
        cut.FindAll("[data-testid=mtp-status-menu]").Should().BeEmpty("one popup at a time");
        var flow = cut.Find("[data-testid=mtp-status-flow]");
        flow.QuerySelector("[aria-current=step]")!.GetAttribute("data-state").Should().Be(nameof(TestCaseReviewState.Generated));
        flow.TextContent.Should().Contain("Klar for gjennomgang").And.Contain("Godkjent for kjøring").And.Contain("Venter på svar").And.Contain("Fjernet").And.Contain("Kjøres");
        cut.Find("[data-testid=mtp-status-guide]").GetAttribute("href").Should().Contain("test-case-status");
        cut.Find("[data-testid=mtp-flow-mismatch]").TextContent.Should().Contain("endre aldri testtilfellet for å passe appen").And.Contain("Venter på svar").And.Contain("Kjent avvik");
        cut.Find("[data-testid=mtp-flow-mismatch-guide]").GetAttribute("href").Should().EndWith("#spec-vs-ui");
    }

    [Fact]
    public void An_approved_case_says_run_next_and_its_approval_can_be_withdrawn()
    {
        Setup(Plan(Case("c1", "A", review: TestCaseReviewState.Accepted)));
        _api.Setup(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ReviewTestCaseRequest r, CancellationToken _) => (Plan(Case("c1", "A", review: r.State)) with { Revision = 4 }, (string?)null));
        var cut = Open();
        cut.Find("[data-testid=mtp-status-next]").TextContent.Should().Contain("Testgjennomføring");
        cut.FindAll("[data-testid=mtp-actions] .btn-primary").Should().BeEmpty("the next step is running the test, not a status change");
        cut.Find("[data-testid=mtp-status]").Click();
        cut.Find("[data-testid=mtp-withdraw]").Click();
        _api.Verify(x => x.ReviewAsync(PlanId, new ReviewTestCaseRequest(3, "c1", TestCaseReviewState.UnderReview, null), It.IsAny<CancellationToken>()));
        cut.Find("[data-testid=mtp-status]").GetAttribute("data-state").Should().Be(nameof(TestCaseReviewState.UnderReview));
    }

    [Fact]
    public void An_excluded_case_is_taken_back_with_ta_med_igjen_in_the_case_menu()
    {
        Setup(Plan(Case("c1", "A", review: TestCaseReviewState.Excluded)));
        _api.Setup(x => x.ReviewAsync(PlanId, It.IsAny<ReviewTestCaseRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, ReviewTestCaseRequest r, CancellationToken _) => (Plan(Case("c1", "A", review: r.State)) with { Revision = 4 }, (string?)null));
        var cut = Open();
        cut.Find("[data-testid=mtp-status]").HasAttribute("disabled").Should().BeTrue("nothing else to change to");
        cut.Find("[data-testid=mtp-case-menu][data-case=c1]").Click();
        cut.FindAll("[data-testid=mtp-case-menu-list] [data-action=remove]").Should().BeEmpty("one item per action: an excluded case is taken back, not removed again");
        cut.Find("[data-testid=mtp-case-menu-list] [data-action=include]").Click();
        cut.WaitForAssertion(() => _api.Verify(x => x.ReviewAsync(PlanId, new ReviewTestCaseRequest(3, "c1", TestCaseReviewState.UnderReview, null), It.IsAny<CancellationToken>())));
    }

    [Fact]
    public void An_imported_case_cannot_be_deleted_and_the_tooltip_says_to_remove_it_instead()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B")));
        var cut = Open();
        cut.Find("[data-testid=mtp-case-menu][data-case=c2]").Click();
        var delete = cut.Find("[data-testid=mtp-case-menu-list] [data-action=delete]");
        delete.GetAttribute("aria-disabled").Should().Be("true");
        delete.GetAttribute("title").Should().Contain("hentet fra et scenario i kilden").And.Contain("Fjern det fra testplanen i stedet");
        delete.Click();
        cut.FindAll("[data-testid=mtp-case-delete-yes]").Should().BeEmpty();
        _api.Verify(x => x.SaveAsync(It.IsAny<Guid>(), It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.Find("[data-testid=mtp-case-menu-list] [data-action=remove]").HasAttribute("aria-disabled").Should().BeFalse();
    }

    [Theory]
    [InlineData("results")]
    [InlineData("reviewed")]
    [InlineData("protected")]
    [InlineData("ado")]
    public void A_hand_written_case_that_was_run_reviewed_transferred_or_is_in_a_protected_plan_is_not_deleted(string why)
    {
        var c2 = Case("c2", "B", kind: ScenarioSourceKind.Manual, review: why == "reviewed" ? TestCaseReviewState.Accepted : TestCaseReviewState.Generated);
        if (why == "ado") c2 = c2 with { VerifiedAzureDevOpsTestCaseId = "4711" };
        var plan = Plan(Case("c1", "A"), c2);
        if (why == "protected") plan = plan with { PermanentKey = "m03" };
        Setup(plan);
        if (why == "results")
            _api.Setup(x => x.CasesWithResultsAsync(PlanId, It.IsAny<CancellationToken>())).ReturnsAsync((["c2"], (string?)null));
        var cut = Open();
        cut.Find("[data-testid=mtp-case-menu][data-case=c2]").Click();
        var delete = cut.Find("[data-testid=mtp-case-menu-list] [data-action=delete]");
        delete.GetAttribute("aria-disabled").Should().Be("true");
        delete.GetAttribute("title").Should().Contain(why switch
        {
            "results" => "er kjørt",
            "reviewed" => "er gjennomgått",
            "protected" => "beskyttet",
            _ => "Azure DevOps",
        });
    }

    [Fact]
    public void A_removed_case_has_its_own_look_in_the_list()
    {
        Setup(Plan(Case("c1", "A"), Case("c2", "B", review: TestCaseReviewState.Excluded)));
        var cut = Open();
        var removed = cut.FindAll("li.mtp-case-line[data-removed=true]");
        removed.Should().ContainSingle();
        removed[0].ClassList.Should().Contain("is-removed");
        removed[0].TextContent.Should().Contain("Fjernet", "its status says it");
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
