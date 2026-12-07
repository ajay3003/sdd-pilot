using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Planlegg og klargjør, 2026-12-07 (user: «go ahead - fix all»): one «Testtype» per case beside Testform and Utførelse; the type picks its detail
/// section; the performance fields are shown and edited; Roller and Avhengigheter are their own fields; a hindrance shared by the plan's cases is
/// said once as a banner; a new case starts with the plan's common values.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    [Fact]
    public void One_testtype_beside_testform_picks_the_detail_section()
    {
        Setup(Plan(Case("c1", "Submit a valid report")));
        var cut = Open();
        cut.Find("[data-testid=mtp-testtype]").Should().NotBeNull();
        cut.Find("[data-testid=mtp-execution]").Should().NotBeNull();
        cut.FindAll("[data-testid=tcd-type]").Should().BeEmpty("the second type list is gone");
        cut.FindAll("[data-testid=tcd]").Should().BeEmpty("a manual functional case has no detail section");

        cut.Find("[data-testid=mtp-testtype]").Change(nameof(TestCaseType.Accessibility));
        cut.Find("[data-testid=tcd]").GetAttribute("data-section").Should().Be(nameof(TestCaseType.Accessibility));
        cut.Find("[data-testid=tcd-title]").TextContent.Should().Be("Universell utforming – detaljer");
        cut.FindAll("[data-testid=tcd-field]").Select(f => f.GetAttribute("data-key")).Should().Contain(["uu-wcag", "uu-check", "tools"]);

        cut.Find("[data-testid=mtp-testtype]").Change(nameof(TestCaseType.Security));
        cut.FindAll("[data-testid=tcd-field]").Select(f => f.GetAttribute("data-key")).Should().Contain(["sec-target", "sec-refusal", "sec-leak"]);
    }

    [Fact]
    public void A_performance_case_shows_and_saves_its_performance_fields_and_the_link_reads_them_first()
    {
        var c = Case("p1", "Innsending under last", steps: ["Send rapportene"]) with
        {
            Edits = new TestCaseEdits
            {
                TestType = TestCaseType.Performance, StepExpected = ["Alle mottas"],
                Performance = new PerformanceCaseDetails { Workload = "10 000 rapporter", ArrivalRate = "topp 2 000 per time", AcceptanceCriteria = "95 % innen 5 sekunder" },
            },
        };
        var form = P.CaseForm.From(c);
        CaseFillSuggestions.IsPerformance(form, null).Should().BeTrue();
        var load = CaseFillSuggestions.Load(form);
        (load.Total, load.PerHour, load.Percentile, load.WithinMs).Should().Be((10000L, 2000d, 95d, 5000d));

        form.Performance = form.Performance! with { Concurrency = "50" };
        form.IsDirty(c).Should().BeTrue();
        form.ToEdits(c).Performance!.Concurrency.Should().Be("50");
        form.ToEdits(c).TestType.Should().Be(TestCaseType.Performance);

        Setup(Plan(c));
        var cut = Open();
        cut.Find("[data-testid=tcd]").GetAttribute("data-section").Should().Be(nameof(TestCaseType.Performance));
        cut.FindAll("[data-testid=tcd-perf-input]").Select(i => i.GetAttribute("data-key")).Should().Contain(["workload", "arrivalRate", "acceptanceCriteria"]);
        cut.Find("[data-testid=mtp-perf-run]").GetAttribute("href").Should().Contain("ratePerHour=2000").And.Contain("targetMs=5000").And.Contain("total=10000");
    }

    [Fact]
    public void Roles_and_dependencies_are_their_own_fields()
    {
        var c = Case("c1", "Submit a valid report") with { Edits = new TestCaseEdits { Roles = "Rapportør", Dependencies = "Skoleregisteret" } };
        Setup(Plan(c));
        var cut = Open();
        cut.Find("[data-testid=mtp-roles]").GetAttribute("value").Should().Be("Rapportør");
        cut.Find("[data-testid=mtp-dependencies]").GetAttribute("value").Should().Be("Skoleregisteret");
        var form = P.CaseForm.From(c);
        form.Dependencies = "";
        form.ToEdits(c).Dependencies.Should().BeNull();
        form.ToEdits(c).Roles.Should().Be("Rapportør");
    }

    [Fact]
    public void A_hindrance_shared_by_the_plan_is_one_banner_not_a_status_on_every_case()
    {
        TestCaseDraft Blocked(string id) => Case(id, "Case " + id) with { Edits = new TestCaseEdits { BlockedBy = "QA er ikke dimensjonert for last" } };
        var plan = Plan(Blocked("c1"), Blocked("c2"));
        P.PlanBlocker(plan).Should().Be(("QA er ikke dimensjonert for last", 2, 2));
        Setup(plan);
        var cut = Open();
        cut.Find("[data-testid=mtp-plan-blocker]").TextContent.Should().Contain("QA er ikke dimensjonert for last").And.Contain("alle");
        cut.FindAll("[data-testid=mtp-detail-blocked]").Should().BeEmpty();
        cut.Find("[data-testid=mtp-blocked-by-plan]").Should().NotBeNull();
    }

    [Fact]
    public void The_plans_hindrance_says_what_it_means_and_is_removed_from_every_case_in_one_click()
    {
        // 2026-12-07 (user: «The message is confusing»): plain words, and one click when it is solved (before: on every case, one by one).
        TestCaseDraft Blocked(string id, string why) => Case(id, "Case " + id) with { Edits = new TestCaseEdits { BlockedBy = why } };
        var plan = Plan(Blocked("c1", "Testbarna må finnes"), Blocked("c2", "Testbarna må finnes"), Blocked("c3", "Egen hindring"));
        Setup(plan);
        SaveTestPlanDraftRequest? saved = null;
        _api.Setup(x => x.SaveAsync(PlanId, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) => saved = r)
            .ReturnsAsync((Plan(Case("c1", "Case c1"), Case("c2", "Case c2"), Blocked("c3", "Egen hindring")) with { Revision = 4 }, (string?)null));
        var cut = Open();

        cut.Find("[data-testid=mtp-plan-blocker]").TextContent.Should().Contain("Kan ikke kjøres ennå:").And.Contain("Testbarna må finnes");
        cut.Find("[data-testid=mtp-plan-blocker-why]").TextContent.Should().Contain("2 av 3 testtilfellene").And.Contain("kan ikke godkjennes");
        cut.Find("[data-testid=mtp-plan-blocker-clear]").Click();

        cut.WaitForAssertion(() => saved.Should().NotBeNull());
        saved!.Cases.Where(c => c.ScenarioId is "c1" or "c2").Select(c => c.Edits.BlockedBy).Should().AllBeEquivalentTo((string?)null);
        saved.Cases.Single(c => c.ScenarioId == "c3").Edits.BlockedBy.Should().Be("Egen hindring", "a case's own hindrance is not touched");
        cut.Find("[data-testid=mtp-notice]").TextContent.Should().Contain("fjernet fra 2 testtilfeller");
        cut.FindAll("[data-testid=mtp-plan-blocker]").Should().BeEmpty();
    }

    [Fact]
    public void A_new_case_starts_with_the_plans_common_type_method_tools_and_environment()
    {
        TestCaseDraft Typed(string id) => Case(id, "Case " + id) with
        {
            Edits = new TestCaseEdits
            {
                TestType = TestCaseType.Security, ExecutionMethod = TestExecutionMethod.ToolAssisted,
                TemplateValues = new() { ["tech.tools"] = "API Quality Review", ["tech.environment"] = "QA" },
            },
        };
        var plan = Plan(Typed("c1"), Typed("c2"), Case("c3", "Other"));
        var form = new P.CaseForm();
        P.ApplyPlanDefaults(plan, form).Should().HaveCount(4);
        (form.TestType, form.ExecutionMethod, form.Technical["tools"], form.Technical["environment"]).Should().Be((TestCaseType.Security, TestExecutionMethod.ToolAssisted, "API Quality Review", "QA"));

        var mixed = new P.CaseForm();
        P.ApplyPlanDefaults(Plan(Typed("c1"), Case("c2", "x"), Case("c3", "y")), mixed).Should().BeEmpty("one of three is no common value");
    }
}
