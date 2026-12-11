using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-11 (user: «Frontend Quality Review … Add automated testplan tab»): Frontend Quality Review → Automated testplans — the shared tool rule
/// (Verktøy «Frontend Quality Review», the older «Accessibility», or Testtype Universell utforming), what each case checks, the recorded result,
/// «Open in testplan», archived plans disabled, and the kit search box.
/// </summary>
public sealed class FrontendQualityTestPlansPanelTests : BunitContext
{
    private readonly Mock<ITechnicalHistoryApiService> _history = new();

    public FrontendQualityTestPlansPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_history.Object);
    }

    private static ScenarioExecutionEvent Event(ScenarioExecutionStatus status) =>
        new(Guid.NewGuid(), status, "2 axe violations", null, "anna", new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero), "c1", "QA");

    private static ToolTestPlanView Plan(string name, bool archived = false) => new(Guid.NewGuid(), name, "m2lb-universell-utforming", archived, false, [], 20,
    [
        new("c1", "UU-01", "Forsiden har ingen automatiske WCAG-brudd", TestCaseType.Accessibility, TestExecutionMethod.Automated, [CaseTools.FrontendQualityReview], "Ingen axe-brudd på nivå A og AA")
            { Recorded = Event(ScenarioExecutionStatus.Failed) },
        new("c2", "SIK-07", "Sikkerhetsheadere og CSP er satt", TestCaseType.Security, TestExecutionMethod.Automated, [CaseTools.FrontendQualityReview], null),
    ], "Both");

    private void Returns(params ToolTestPlanView[] plans) =>
        _history.Setup(h => h.ToolTestPlansAsync(CaseTools.FrontendQualityReview, "m2lb", It.IsAny<CancellationToken>())).ReturnsAsync((plans.ToList(), null));

    private IRenderedComponent<FrontendQualityTestPlansPanel> Open()
    {
        var cut = Render<FrontendQualityTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=fqt-refresh]").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    [Fact]
    public void Each_case_shows_what_it_checks_its_recorded_result_and_opens_in_its_testplan()
    {
        Returns(Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        var cut = Open();
        var cases = cut.FindAll("[data-testid=fqt-case]");
        cases.Select(c => c.GetAttribute("data-recorded")).Should().Equal("failed", "none");
        cases[0].QuerySelector("[data-testid=fqt-case-recorded]")!.GetAttribute("title").Should().Contain("in QA").And.Contain("anna");
        cases[1].QuerySelector("[data-testid=fqt-case-recorded]")!.TextContent.Should().Be("Not run");
        cases[0].QuerySelector("[data-testid=fqt-case-detail]")!.TextContent.Should().Contain("axe");
        cases[0].QuerySelector("[data-testid=fqt-case-open]")!.GetAttribute("href").Should().Contain("draft=").And.Contain("case=c1");
        cut.Find("[data-testid=fqt-plan]").TextContent.Should().Contain("2 frontend cases of 20").And.Contain("1 failed");
        cut.Find("[data-testid=fqt-search]").ClassList.Should().Contain("ui-search-input", "the kit's search box");
    }

    [Fact]
    public void Archived_plans_are_disabled_and_search_narrows_the_list()
    {
        Returns(Plan("Gammel UU-plan", archived: true), Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        var cut = Open();
        var plans = cut.FindAll("[data-testid=fqt-plan]");
        plans.Select(p => p.GetAttribute("data-archived")).Should().Equal(null, "true");
        plans[1].GetAttribute("title").Should().Be(ApiTestPlansPresentation.ArchivedTip);
        plans[1].QuerySelector("[data-testid=fqt-plan-toggle]")!.Click();
        cut.Find("[data-archived=true] [data-testid=fqt-case-open]").HasAttribute("disabled").Should().BeTrue();

        cut.Find("[data-testid=fqt-search]").Input("gammel");
        cut.FindAll("[data-testid=fqt-plan]").Should().ContainSingle().Which.GetAttribute("data-archived").Should().Be("true");
    }

    [Fact]
    public void No_plan_says_how_a_case_becomes_an_automated_frontend_case()
    {
        Returns();
        Open().Find("[data-testid=fqt-none]").TextContent.Should().Contain("Frontend Quality Review").And.Contain("Automatisert");
    }

    // ── 2026-12-11 (user: «see nothing happens after analysing in automated ones»): results from the latest run ──────────────────────────

    private static ToolTestCaseView Case(string id, string title, TestCaseType type, string? detail = null) =>
        new(id, id.ToUpperInvariant(), title, type, TestExecutionMethod.Automated, [CaseTools.FrontendQualityReview], detail);

    private static FrontendQualityReviewReport Report(bool accessibilityRun = true, bool securityRun = true, params (FrontendQualityCategory Category, string Title)[] issues) => new()
    {
        TargetUrl = "https://m2lbqa.example.test/",
        CompletedAt = new DateTime(2026, 12, 11, 10, 30, 0, DateTimeKind.Utc),
        AccessibilityScore = accessibilityRun ? 90 : null,
        SecurityScore = securityRun ? 80 : null,
        StandardsScore = securityRun ? 85 : null,
        LogicalIssues = [.. issues.Select((i, n) => new FrontendQualityLogicalIssue
            { LogicalId = $"li-{n}", CanonicalTitle = i.Title, Recommendation = "Fix it", Category = i.Category, PrimarySeverity = FrontendQualitySeverity.High })],
    };

    [Fact]
    public void Each_case_maps_to_the_review_areas_it_names()
    {
        FrontendQualityCaseResults.Domains(Case("uu-01", "Forsiden består automatisert WCAG 2.1 AA-revisjon", TestCaseType.Accessibility))
            .Should().Equal(FrontendQualityCategory.Accessibility);
        FrontendQualityCaseResults.Domains(Case("sik-07", "Sikkerhetsheadere og CSP er satt", TestCaseType.Security))
            .Should().Equal(FrontendQualityCategory.Security, FrontendQualityCategory.Standards);
        FrontendQualityCaseResults.Domains(Case("x", "Informasjonskapsler har Secure", TestCaseType.Functional, "Cookie flags"))
            .Should().Equal(FrontendQualityCategory.Security, FrontendQualityCategory.Standards);
        FrontendQualityCaseResults.Domains(Case("y", "Innlogging fungerer", TestCaseType.Functional)).Should().BeEmpty();
    }

    [Fact]
    public void A_case_is_Failed_with_issues_Passed_without_and_Not_run_when_its_area_did_not_run()
    {
        var uu = Case("uu-01", "Forsiden består automatisert WCAG 2.1 AA-revisjon", TestCaseType.Accessibility);
        var failed = FrontendQualityCaseResults.Judge(uu, Report(issues: (FrontendQualityCategory.Accessibility, "Images without alt text")));
        failed.Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        failed.Summary.Should().Contain("Images without alt text");
        failed.Lines.Should().ContainSingle(l => l.Check == "Accessibility" && l.Detail == "Images without alt text");

        FrontendQualityCaseResults.Judge(uu, Report(issues: (FrontendQualityCategory.Security, "No HSTS"))).Kind.Should().Be(ReviewCaseVerdictKind.Passed,
            "a security issue does not fail an accessibility case");
        FrontendQualityCaseResults.Judge(uu, Report(accessibilityRun: false)).Should().Match<FrontendQualityCaseResult>(r => r.Kind == ReviewCaseVerdictKind.NotChecked && r.Label == "Not run");
        FrontendQualityCaseResults.Judge(uu, null).Summary.Should().Be(FrontendQualityCaseResults.NoRunText);

        var headers = Case("sik-07", "Sikkerhetsheadere og CSP er satt", TestCaseType.Security);
        FrontendQualityCaseResults.Judge(headers, Report()).Kind.Should().Be(ReviewCaseVerdictKind.Passed);
        FrontendQualityCaseResults.Judge(headers, Report(issues: (FrontendQualityCategory.Standards, "CSP allows unsafe-inline"))).Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        FrontendQualityCaseResults.Judge(Case("z", "WCAG og CSP", TestCaseType.Accessibility), Report(securityRun: false)).Kind.Should().Be(ReviewCaseVerdictKind.PartlyChecked);
    }

    [Fact]
    public void After_a_run_each_case_shows_its_result_why_and_the_run_time()
    {
        Returns(Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        var cut = Render<FrontendQualityTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb")
            .Add(x => x.LatestRun, Report(issues: (FrontendQualityCategory.Accessibility, "Images without alt text"))).Add(x => x.EnvironmentName, "M2LB QA"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=fqt-case]").Should().HaveCount(2));
        var cases = cut.FindAll("[data-testid=fqt-case]");
        cases.Select(c => c.GetAttribute("data-result")).Should().Equal("failed", "passed");
        cases[0].QuerySelector("[data-testid=fqt-case-result]")!.TextContent.Should().Be("Failed");
        cases[0].QuerySelector("[data-testid=fqt-case-result]")!.GetAttribute("title").Should().Contain("Why");
        cases[0].QuerySelector("[data-testid=fqt-case-why]")!.TextContent.Should().Contain("Images without alt text");
        cases[0].QuerySelector("[data-testid=fqt-case-area]")!.GetAttribute("title").Should().Contain("axe");
        cases[0].QuerySelector("[data-testid=fqt-case-run-time]").Should().NotBeNull();
        cut.Find("[data-testid=fqt-latest-run]").TextContent.Should().Contain("M2LB QA").And.Contain("1 passed").And.Contain("1 failed");
    }

    [Fact]
    public void Without_a_run_the_cases_say_Not_run_and_Run_review_starts_the_page_review()
    {
        Returns(Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        var started = 0;
        var cut = Render<FrontendQualityTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb").Add(x => x.OnRunReview, () => started++));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=fqt-case]").Should().HaveCount(2));
        cut.FindAll("[data-testid=fqt-case]").Select(c => c.GetAttribute("data-result")).Should().Equal("not-run", "not-run");
        cut.Find("[data-testid=fqt-no-run]").TextContent.Should().Be(FrontendQualityCaseResults.NoRunText);
        cut.Find("[data-testid=fqt-case-record]").HasAttribute("disabled").Should().BeTrue("only Passed or Failed is recorded");
        cut.Find("[data-testid=fqt-case-run]").Click();
        started.Should().Be(1);
    }

    [Fact]
    public void While_a_review_runs_the_panel_shows_a_spinner_and_Run_review_asks_first()
    {
        Returns(Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        var started = 0;
        var cut = Render<FrontendQualityTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb").Add(x => x.Running, true)
            .Add(x => x.RunProgress, "Running enabled review engines … 12 s").Add(x => x.OnRunReview, () => started++));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=fqt-case]").Should().HaveCount(2));
        cut.Find("[data-testid=fqt-running]").TextContent.Should().Contain("12 s");
        cut.Find("[data-testid=fqt-run]").GetAttribute("aria-busy").Should().Be("true");
        cut.Find("[data-testid=fqt-case-run]").Click();
        started.Should().Be(0, "only one review runs at a time");
        cut.Find("[data-testid=fqt-run-dialog]").TextContent.Should().Contain("already running");
        cut.Find("[data-testid=fqt-run-dialog-close]").Click();
        cut.FindAll("[data-testid=fqt-run-dialog]").Should().BeEmpty();
    }

    [Fact]
    public void Record_in_testplan_sends_the_cases_verdict_for_the_run_and_says_what_happened()
    {
        Returns(Plan("M2LB – Universell utforming (WCAG 2.1 AA)"));
        FrontendQualityRecordRequest? sent = null;
        _history.Setup(h => h.RecordFrontendQualityAsync(It.IsAny<FrontendQualityRecordRequest>(), It.IsAny<CancellationToken>()))
            .Callback<FrontendQualityRecordRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(([new ReviewCaseWrite(Guid.NewGuid(), "M2LB – UU", "c1", "UU-01", ReviewCaseVerdictKind.Failed, true, "x")], null));
        var cut = Render<FrontendQualityTestPlansPanel>(p => p.Add(x => x.ProjectKey, "m2lb").Add(x => x.EnvironmentId, "qa").Add(x => x.EnvironmentName, "M2LB QA")
            .Add(x => x.LatestRun, Report(issues: (FrontendQualityCategory.Accessibility, "Images without alt text"))));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=fqt-case]").Should().HaveCount(2));

        cut.FindAll("[data-testid=fqt-case-record]")[0].Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=fqt-notice]").TextContent.Should().Contain("Recorded 1 result").And.Contain("1 failed"));
        sent!.ProjectKey.Should().Be("m2lb");
        sent.RunId.Should().StartWith("qa:20261211T");
        sent.Environment.Should().Be("M2LB QA");
        sent.Cases.Should().ContainSingle().Which.Should().Match<FrontendQualityCaseVerdict>(v => v.CaseId == "c1" && v.Kind == ReviewCaseVerdictKind.Failed);
    }

    [Fact]
    public void The_shared_rule_counts_the_older_Accessibility_name_and_Testtype_Universell_utforming_as_Frontend_Quality_Review()
    {
        ToolTestPlans.Aliases(CaseTools.FrontendQualityReview).Should().Equal(CaseTools.FrontendQualityReview, CaseTools.Accessibility);
        ToolTestPlans.TypeOf(CaseTools.FrontendQualityReview).Should().Be(TestCaseType.Accessibility);
        CaseTools.All.Should().Contain(CaseTools.FrontendQualityReview);
        CaseTools.Parse("frontend quality review; Manuell").Should().Equal(CaseTools.FrontendQualityReview, CaseTools.Manual);
    }
}
