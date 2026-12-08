using System.Text.Json;
using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-07 (user: «We have testplan and we run testcases and mark them tested», «See testcases», «When we are finished with running all testcases
/// we should have a badge and Different look», «full testplan report … in Norwegian … HTML and json download … stylish with graphs»): the tester runs
/// each case with its steps and gives it its own result; the scenario's result is rolled up; a finished plan looks different; Testrapport downloads.
/// </summary>
public sealed class PlanExecutionCaseTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("13131313-0000-0000-0000-000000000013");
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();

    private static ScenarioExecutionEvent Event(ScenarioExecutionStatus s, string? caseId, string? comment = null, int minutesAgo = 10, string by = "anna") =>
        new(Guid.NewGuid(), s, comment, s == ScenarioExecutionStatus.Failed ? "BUG-7" : null, by, DateTimeOffset.UtcNow.AddMinutes(-minutesAgo), caseId, "QA");

    private static CaseRun Case(string id, string title, ScenarioExecutionStatus status = ScenarioExecutionStatus.NotRun, ScenarioExecutionEvent? latest = null) => new()
    {
        CaseId = id, Title = title, Purpose = "Kontrollere innlogging", Preconditions = "Brukeren finnes i QA",
        Steps = [new CaseRunStep("Åpne forsiden", "Innloggingssiden vises"), new CaseRunStep("Logg inn som rapportør", "Forsiden med rapportlisten vises")],
        ExpectedResult = "Brukeren er innlogget", Status = status, Latest = latest,
    };

    private static PlanExecutionView View(params CaseRun[] cases) => new()
    {
        PlanId = PlanId, PlanName = "M2LB – Admin", SprintLabel = "Sprint 14",
        Occurrences =
        [
            new ScenarioOccurrence
            {
                Key = "scenario:s1", ScenarioId = "s1", Title = "At brukeren er innlogget — forsiden lastes", SuitePath = "Frontend/specs/001-initial-dashboard/spec.md",
                CaseIds = [.. cases.Select(c => c.CaseId)], Cases = [.. cases],
                Status = ScenarioExecutionRollup.Status([.. cases.Select(c => c.Latest).OfType<ScenarioExecutionEvent>().OrderByDescending(e => e.At)], [.. cases.Select(c => c.CaseId)]),
                History = [.. cases.Select(c => c.Latest).OfType<ScenarioExecutionEvent>().OrderByDescending(e => e.At)],
            },
        ],
    };

    private IRenderedComponent<PlanExecution> Open(PlanExecutionView view)
    {
        _api.Setup(x => x.ExecutionAsync(PlanId, It.IsAny<CancellationToken>())).ReturnsAsync((view, (string?)null));
        var cut = Render<PlanExecution>(p => p.Add(x => x.PlanId, PlanId).Add(x => x.Api, _api.Object).Add(x => x.CanWrite, true).Add(x => x.ReportHref, "manual-testing/plan-execution?plan=x&view=rapport"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtx-row-open]"));
        cut.Find("[data-testid=mtx-row-open]").Click();
        return cut;
    }

    [Fact]
    public void Each_case_shows_its_steps_and_expected_results_and_the_group_is_not_a_file_path()
    {
        var cut = Open(View(Case("c1", "Innlogging som rapportør"), Case("c2", "Innlogging som saksbehandler")));

        cut.FindAll("[data-testid=mtx-case-title]").Select(e => e.TextContent).Should().Equal("Innlogging som rapportør", "Innlogging som saksbehandler");
        var first = cut.FindAll("[data-testid=mtx-case]")[0];
        first.QuerySelectorAll("[data-testid=mtx-step]").Select(r => r.TextContent).Should().Equal("1Åpne forsidenInnloggingssiden vises", "2Logg inn som rapportørForsiden med rapportlisten vises");
        first.QuerySelector("[data-testid=mtx-case-expected]")!.TextContent.Should().Contain("Brukeren er innlogget");
        first.QuerySelector("[data-testid=mtx-case-pre]")!.TextContent.Should().Contain("Brukeren finnes i QA");
        cut.FindAll("[data-testid=mtx-result]").Should().HaveCount(2, "every case has its own result");
        cut.Find("[data-testid=mtx-suite]").TextContent.Should().Be("Frontend · 001-initial-dashboard");
        cut.Find("[data-testid=mtx-counts]").TextContent.Should().StartWith("1 scenario ·", "one scenario is singular");
        cut.Markup.Should().NotContain("ingen egen gjennomføring").And.NotContain("ÅpneÅpne");
    }

    [Fact]
    public void A_failed_case_needs_a_comment_and_is_saved_for_that_case_only()
    {
        RecordScenarioResultRequest? sent = null;
        var earlier = Event(ScenarioExecutionStatus.Passed, "c2");
        _api.Setup(x => x.RecordResultAsync(PlanId, It.IsAny<RecordScenarioResultRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, RecordScenarioResultRequest r, CancellationToken _) => sent = r)
            .ReturnsAsync((View(Case("c1", "Innlogging som rapportør", ScenarioExecutionStatus.Failed, Event(ScenarioExecutionStatus.Failed, "c1", "Feilmelding", 0)),
                Case("c2", "Innlogging som saksbehandler", ScenarioExecutionStatus.Passed, earlier)), (string?)null));
        var cut = Open(View(Case("c1", "Innlogging som rapportør"), Case("c2", "Innlogging som saksbehandler", ScenarioExecutionStatus.Passed, earlier)));

        var form = "[data-testid=mtx-result][data-form='scenario:s1|c1']";
        cut.Find($"{form} [data-testid=mtx-save]").HasAttribute("disabled").Should().BeTrue();
        cut.Find($"{form} [data-testid=mtx-choice][data-status=Failed]").Change(true);
        cut.Find($"{form} [data-testid=mtx-save]").HasAttribute("disabled").Should().BeTrue("a failure needs to say what happened");
        cut.Find($"{form} [data-testid=mtx-save-why]").TextContent.Should().Be("Skriv hva som skjedde før du lagrer.");
        cut.FindAll($"{form} [data-testid=mtx-choice]").Select(c => c.GetAttribute("data-status")).Should().Equal("Passed", "Failed", "Blocked");
        cut.Find($"{form} [data-testid=mtx-comment]").Input("Feilmelding ved innlogging");
        cut.Find($"{form} [data-testid=mtx-defect]").Input("BUG-7");
        cut.Find($"{form} [data-testid=mtx-save]").Click();

        sent!.CaseId.Should().Be("c1");
        sent.OccurrenceKey.Should().Be("scenario:s1");
        sent.ExpectedLatestEventId.Should().BeNull("c1 had no result yet; c2's result is no conflict");
        sent.Comment.Should().Be("Feilmelding ved innlogging");
        cut.Find("[data-testid=mtx-notice]").TextContent.Should().StartWith("Lagret: Feilet for «Innlogging som rapportør».");
        cut.Find("[data-testid=mtx-row]").GetAttribute("data-status").Should().Be("Failed", "one failed case fails the scenario");
        cut.Find("[data-testid=mtx-case][data-case=c2]").GetAttribute("data-status").Should().Be("Passed");
    }

    [Fact]
    public void Running_the_last_case_finishes_the_plan_with_a_badge_and_a_report_link()
    {
        var c1 = Event(ScenarioExecutionStatus.Passed, "c1", minutesAgo: 5);
        var done = View(Case("c1", "A", ScenarioExecutionStatus.Passed, c1), Case("c2", "B", ScenarioExecutionStatus.Passed, Event(ScenarioExecutionStatus.Passed, "c2", minutesAgo: 0)));
        _api.Setup(x => x.RecordResultAsync(PlanId, It.IsAny<RecordScenarioResultRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((done, (string?)null));
        var cut = Open(View(Case("c1", "A", ScenarioExecutionStatus.Passed, c1), Case("c2", "B")));
        cut.Find("[data-testid=mtx-run-badge]").TextContent.Should().Be("Ikke startet", "a scenario is not run until all its cases are");

        cut.Find("[data-testid=mtx-result][data-form='scenario:s1|c2'] [data-testid=mtx-choice][data-status=Passed]").Change(true);
        cut.Find("[data-testid=mtx-result][data-form='scenario:s1|c2'] [data-testid=mtx-save]").Click();

        cut.Find("[data-testid=mtx-run-badge]").TextContent.Should().Be("Gjennomført · alle bestått");
        cut.Find("[data-testid=mtx-run-badge] svg[data-icon=CheckmarkCircle]").Should().NotBeNull("the finished mark is the kit's checkmark icon");
        cut.Find("[data-testid=mtx-summary]").ClassList.Should().Contain("is-ok");
        cut.Find("[data-testid=mtx-notice]").TextContent.Should().EndWith("Gjennomført · alle bestått.");
        cut.Find("[data-testid=mtx-report-link]").GetAttribute("href").Should().Be("manual-testing/plan-execution?plan=x&view=rapport&round=1");
    }

    [Fact]
    public void A_scenario_result_is_rolled_up_from_its_cases()
    {
        ScenarioExecutionStatus S(params ScenarioExecutionEvent[] newestFirst) => ScenarioExecutionRollup.Status(newestFirst, ["a", "b"]);
        S().Should().Be(ScenarioExecutionStatus.NotRun);
        S(Event(ScenarioExecutionStatus.Passed, "a")).Should().Be(ScenarioExecutionStatus.NotRun, "b is not run yet");
        S(Event(ScenarioExecutionStatus.Passed, "b", minutesAgo: 1), Event(ScenarioExecutionStatus.Passed, "a", minutesAgo: 2)).Should().Be(ScenarioExecutionStatus.Passed);
        S(Event(ScenarioExecutionStatus.Blocked, "b", "Mangler data"), Event(ScenarioExecutionStatus.Passed, "a")).Should().Be(ScenarioExecutionStatus.Blocked);
        S(Event(ScenarioExecutionStatus.Passed, "a", minutesAgo: 1), Event(ScenarioExecutionStatus.Failed, "b", "x", 2), Event(ScenarioExecutionStatus.Failed, "a", "x", 3))
            .Should().Be(ScenarioExecutionStatus.Failed, "a re-run of a does not hide b's failure");
        S(Event(ScenarioExecutionStatus.Passed, null)).Should().Be(ScenarioExecutionStatus.Passed, "a whole-scenario result counts for every case (older results)");
        ScenarioExecutionRollup.Status([Event(ScenarioExecutionStatus.Blocked, null, "x")], []).Should().Be(ScenarioExecutionStatus.Blocked, "a scenario without cases keeps its result");
    }

    [Fact]
    public void A_plans_run_state_says_whether_it_is_finished_and_how_it_went()
    {
        PlanRunPresentation.Of(0, 0, 0, 0, 0).State.Should().Be(PlanRunPresentation.RunState.Empty);
        PlanRunPresentation.Of(3, 3, 0, 0, 0).Label.Should().Be("Ikke startet");
        PlanRunPresentation.Of(3, 1, 2, 0, 0).Label.Should().Be("Kjøres · 2 av 3 scenarioer");
        (PlanRunPresentation.Of(3, 0, 3, 0, 0) is { Finished: true, Label: "Gjennomført · alle bestått", CardClass: "is-run-passed" }).Should().BeTrue();
        (PlanRunPresentation.Of(3, 0, 1, 1, 1) is { Finished: true, Label: "Gjennomført med feil · 1 feilet", Tone: "bad" }).Should().BeTrue();
        PlanRunPresentation.Of(3, 0, 2, 0, 1).Label.Should().Be("Gjennomført · 1 blokkert");
        PlanRunPresentation.GroupName("Frontend/specs/001-initial-dashboard/spec.md").Should().Be("Frontend · 001-initial-dashboard");
        PlanRunPresentation.GroupName("Rapportering").Should().Be("Rapportering");
    }

    [Fact]
    public void A_finished_plan_card_looks_different_from_the_others()
    {
        var plans = new List<OverviewPlan>
        {
            new(Guid.NewGuid(), "Ferdig", 2, 2, 0, 0, [], DateTimeOffset.UtcNow) { Execution = new PlanExecutionCounts(2, 0, 2, 0, 0) },
            new(Guid.NewGuid(), "Med feil", 2, 2, 0, 0, [], DateTimeOffset.UtcNow) { Execution = new PlanExecutionCounts(2, 0, 1, 1, 0) },
            new(Guid.NewGuid(), "Pågår", 2, 2, 0, 0, [], DateTimeOffset.UtcNow) { Execution = new PlanExecutionCounts(2, 1, 1, 0, 0) },
        };
        var cut = Render<OverviewPlansPanel>(p => p.Add(x => x.Plans, plans).Add(x => x.PlanRoute, "manual-testing/plan").Add(x => x.PlansRoute, "manual-testing/plans"));
        var cards = cut.FindAll("[data-testid=mto-plan-card]").ToDictionary(c => c.QuerySelector(".mto-plan-name")!.TextContent, c => c);

        cards["Ferdig"].ClassList.Should().Contain("is-run-passed");
        cards["Ferdig"].QuerySelector("[data-testid=mto-plan-done]")!.TextContent.Should().Be("Gjennomført · alle bestått");
        cards["Ferdig"].QuerySelector("[data-testid=mto-plan-done] svg[data-icon=CheckmarkCircle]").Should().NotBeNull();
        cards["Med feil"].ClassList.Should().Contain("is-run-failed");
        cards["Med feil"].QuerySelector("[data-testid=mto-plan-done]")!.TextContent.Should().Be("Gjennomført med feil · 1 feilet");
        cards["Pågår"].ClassList.Should().Contain("is-run-running");
        cards["Pågår"].QuerySelector("[data-testid=mto-plan-done]").Should().BeNull("only a finished plan gets the badge");
    }

    [Fact]
    public void The_report_is_in_Norwegian_counts_cases_and_has_charts()
    {
        var view = View(Case("c1", "Innlogging som rapportør", ScenarioExecutionStatus.Failed, Event(ScenarioExecutionStatus.Failed, "c1", "Feilmelding ved innlogging", 3, "anna")),
            Case("c2", "Innlogging som saksbehandler", ScenarioExecutionStatus.Passed, Event(ScenarioExecutionStatus.Passed, "c2", null, 1, "bjørn")));
        var r = PlanReportBuilder.Build(view, new DateTimeOffset(2026, 12, 7, 15, 0, 0, TimeSpan.Zero));

        (r.Total, r.Passed, r.Failed, r.NotRun, r.PassRate).Should().Be((2, 1, 1, 0, 50));
        r.RunStatus.Should().Be("Gjennomført med feil · 1 feilet");
        r.Testers.Should().Equal("anna", "bjørn");
        r.Environments.Should().Equal("QA");
        r.Groups.Single().Should().Be(new PlanReportBuilder.GroupTotals("Frontend · 001-initial-dashboard", 2, 1, 1, 0, 0));

        var html = PlanReportBuilder.Html(r);
        html.Should().StartWith("<!DOCTYPE html><html lang=\"nb\">").And.Contain("Testrapport").And.Contain("<svg class=\"donut\"").And.Contain("50 %")
            .And.Contain("Feil og hindringer").And.Contain("Feilmelding ved innlogging").And.Contain("BUG-7").And.Contain("class=\"bar\"");
        html.Should().NotContain("Passed").And.NotContain("Failed", "every label is Norwegian");

        using var json = JsonDocument.Parse(PlanReportBuilder.Json(r));
        json.RootElement.GetProperty("rapport").GetString().Should().Be("Testrapport");
        json.RootElement.GetProperty("oppsummering").GetProperty("feilet").GetInt32().Should().Be(1);
        json.RootElement.GetProperty("resultater")[0].GetProperty("resultat").GetString().Should().Be("Feilet");
        json.RootElement.GetProperty("resultater")[0].GetProperty("testtilfelle").GetString().Should().Be("Innlogging som rapportør");

        PlanReportBuilder.Markdown(r).Should().Contain("# Testrapport – M2LB – Admin").And.Contain("| 2 | 1 | 1 | 0 | 0 | 50 % |");
        PlanReportBuilder.FileName(r, "json").Should().Be("testrapport-M2LB-Admin-2026-12-07.json");
    }

    [Fact]
    public void A_case_removed_after_it_was_run_is_listed_apart_and_in_the_report()
    {
        var view = View(Case("c1", "Innlogging som rapportør", ScenarioExecutionStatus.Passed, Event(ScenarioExecutionStatus.Passed, "c1", null, 1))) with
        {
            RemovedAfterRun = [new RemovedCaseRun("c9", "Gammel innlogging", "At brukeren er innlogget", "Dekket av en annen test", Event(ScenarioExecutionStatus.Failed, "c9", "Feil før fjerning", 30))],
        };
        var cut = Open(view);
        cut.Find("[data-testid=mtx-removed-case][data-case=c9]").TextContent.Should().Contain("Gammel innlogging").And.Contain("Fjernet: Dekket av en annen test");

        var r = PlanReportBuilder.Build(view, DateTimeOffset.UtcNow);
        (r.Total, r.Failed).Should().Be((1, 0), "a removed case does not count");
        PlanReportBuilder.Html(r).Should().Contain("Fjernet etter kjøring").And.Contain("Gammel innlogging");
        PlanReportBuilder.Markdown(r).Should().Contain("## Fjernet etter kjøring").And.Contain("Dekket av en annen test");
        using var json = JsonDocument.Parse(PlanReportBuilder.Json(r));
        json.RootElement.GetProperty("fjernetEtterKjoring")[0].GetProperty("begrunnelse").GetString().Should().Be("Dekket av en annen test");
    }

    [Fact]
    public void The_report_page_shows_the_report_and_downloads_html_json_and_markdown()
    {
        JSInterop.SetupVoid("downloadTextFile", _ => true);
        _api.Setup(x => x.ExecutionAsync(PlanId, It.IsAny<CancellationToken>())).ReturnsAsync((View(Case("c1", "A", ScenarioExecutionStatus.Passed, Event(ScenarioExecutionStatus.Passed, "c1"))), (string?)null));
        var cut = Render<PlanReport>(p => p.Add(x => x.PlanId, PlanId).Add(x => x.Api, _api.Object).Add(x => x.Now, new DateTimeOffset(2026, 12, 7, 15, 0, 0, TimeSpan.Zero)));
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtr-body]").InnerHtml.Should().Contain("Testrapport").And.Contain("donut"));

        cut.Find("[data-testid=mtr-download-html]").Click();
        cut.Find("[data-testid=mtr-download-json]").Click();
        cut.Find("[data-testid=mtr-download-md]").Click();
        var calls = JSInterop.Invocations["downloadTextFile"].ToList();
        calls.Select(c => c.Arguments[0]).Should().Equal("testrapport-M2LB-Admin-2026-12-07.html", "testrapport-M2LB-Admin-2026-12-07.json", "testrapport-M2LB-Admin-2026-12-07.md");
        calls.Select(c => c.Arguments[2]).Should().Equal("text/html", "application/json", "text/markdown");
    }

    [Fact]
    public void A_scenario_is_named_after_the_scenario_never_after_a_hand_written_case_and_cases_read_in_Norwegian()
    {
        var own = new TestCaseDraft
        {
            Source = new ScenarioReference { Kind = ScenarioSourceKind.ProjectDiscovery, ScenarioId = "s1" },
            Generated = new TestCaseContent { Title = "At brukeren er innlogget — forsiden lastes", Steps = ["Open the page"], StepExpected = ["The page loads"] },
        }.WithTranslation(BirkNext.TestPlanning.ScenarioPlanning.Norwegian, new TestCaseTranslation { Title = "Forsiden lastes", Steps = ["Åpne siden"], StepExpected = ["Siden lastes"] });
        var handWritten = new TestCaseDraft
        {
            Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, ScenarioId = "m1" }, ScenarioKey = "s1",
            Generated = new TestCaseContent { Title = "Nytt testtilfelle: At brukeren er innlogget" },
        };
        var occ = PlanOccurrences.Of(new TestPlanDraft { Id = PlanId, PlanName = "p", Cases = [handWritten, own] }).Single();

        occ.Title.Should().Be("At brukeren er innlogget — forsiden lastes");
        occ.Cases.Select(c => c.CaseId).Should().Equal("m1", "s1");
        var nb = occ.Cases.Single(c => c.CaseId == "s1");
        nb.Title.Should().Be("Forsiden lastes");
        nb.Steps.Should().Equal(new CaseRunStep("Åpne siden", "Siden lastes"));
    }

    [Fact]
    public void A_new_test_round_starts_after_results_and_names_itself()
    {
        StartTestRoundRequest? sent = null;
        var round2 = View(Case("c1", "A"), Case("c2", "B")) with
        {
            Round = 2, CurrentRound = 2,
            Rounds = [new TestRoundSummary(1, "Testrunde 1", "anna", DateTimeOffset.UtcNow.AddDays(-1), 1, 0, 1, 0, 0), new TestRoundSummary(2, "Regresjon etter fiks", "anna", DateTimeOffset.UtcNow, 1, 1, 0, 0, 0)],
        };
        _api.Setup(x => x.StartRoundAsync(PlanId, It.IsAny<StartTestRoundRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, StartTestRoundRequest r, CancellationToken _) => sent = r).ReturnsAsync((round2, (string?)null));
        var none = Open(View(Case("c1", "A"), Case("c2", "B")));
        none.FindAll("[data-testid=mtx-new-round]").Should().BeEmpty("nothing has run in round 1 yet");
        none.Find("[data-testid=mtx-round-label]").TextContent.Should().Be("Testrunde 1");

        var cut = Open(View(Case("c1", "A", ScenarioExecutionStatus.Passed, Event(ScenarioExecutionStatus.Passed, "c1")), Case("c2", "B", ScenarioExecutionStatus.Passed, Event(ScenarioExecutionStatus.Passed, "c2"))));
        cut.Find("[data-testid=mtx-new-round]").Click();
        cut.Find("[data-testid=mtx-round-form]").TextContent.Should().Contain("Alle testtilfellene blir «Ikke kjørt»").And.Contain("beholdes");
        cut.Find("[data-testid=mtx-round-name]").GetAttribute("value").Should().Be("Testrunde 2");
        cut.Find("[data-testid=mtx-round-name]").Input("Regresjon etter fiks");
        cut.Find("[data-testid=mtx-round-start]").Click();

        sent.Should().Be(new StartTestRoundRequest(1, "Regresjon etter fiks"));
        cut.Find("[data-testid=mtx-notice]").TextContent.Should().Be("Regresjon etter fiks er startet. Alle testtilfeller er «Ikke kjørt».");
        cut.FindAll("[data-testid=mtx-round] option").Select(o => o.GetAttribute("value")).Should().Equal("1", "2");
        cut.Find("[data-testid=mtx-report-link]").GetAttribute("href").Should().EndWith("&round=2");
    }

    [Fact]
    public void An_earlier_round_is_read_only_and_links_back_to_the_current_one()
    {
        var earlier = View(Case("c1", "A", ScenarioExecutionStatus.Failed, Event(ScenarioExecutionStatus.Failed, "c1", "Feil"))) with
        {
            Round = 1, CurrentRound = 2,
            Rounds = [new TestRoundSummary(1, "Testrunde 1", "anna", null, 1, 0, 0, 1, 0), new TestRoundSummary(2, "Testrunde 2", "anna", null, 1, 1, 0, 0, 0)],
        };
        _api.Setup(x => x.ExecutionRoundAsync(PlanId, 1, It.IsAny<CancellationToken>())).ReturnsAsync((earlier, (string?)null));
        var current = earlier with { Round = 2, Occurrences = [.. View(Case("c1", "A")).Occurrences] };
        var cut = Open(current);
        cut.Find("[data-testid=mtx-round]").Change("1");

        cut.Find("[data-testid=mtx-earlier-round]").TextContent.Should().Contain("Testrunde 1, en tidligere testrunde");
        cut.Find("[data-testid=mtx-row-open]").Click();
        cut.FindAll("[data-testid=mtx-result]").Should().BeEmpty("an earlier round's results cannot be changed");
        cut.FindAll("[data-testid=mtx-new-round]").Should().BeEmpty();
        cut.Find("[data-testid=mtx-case]").GetAttribute("data-status").Should().Be("Failed");
    }

    [Fact]
    public void The_report_names_its_test_round()
    {
        var v = View(Case("c1", "A", ScenarioExecutionStatus.Passed, Event(ScenarioExecutionStatus.Passed, "c1"))) with
        {
            Round = 2, CurrentRound = 2, Rounds = [new TestRoundSummary(1, "Testrunde 1", null, null, 1, 0, 1, 0, 0), new TestRoundSummary(2, "Regresjon", null, null, 1, 0, 1, 0, 0)],
        };
        var r = PlanReportBuilder.Build(v, DateTimeOffset.UtcNow);
        (r.Round, r.RoundName, r.Rounds).Should().Be((2, "Regresjon", 2));
        PlanReportBuilder.Html(r).Should().Contain("Regresjon av 2");
        PlanReportBuilder.Markdown(r).Should().Contain("**Testrunde:** Regresjon (av 2)");
        using var json = JsonDocument.Parse(PlanReportBuilder.Json(r));
        json.RootElement.GetProperty("testrunde").GetProperty("nummer").GetInt32().Should().Be(2);
    }
}
