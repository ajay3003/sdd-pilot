using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-02 cross-page audit (same class as the «Forbered testtilfeller» bug): hand-over state applies only to the visit that carries it, only
/// the plan the address names is opened, and a linked case that is missing is said — never replaced by the first case.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private void StoreCaseList()
    {
        JSInterop.Setup<string?>("sessionStorage.getItem", TabDraftStore.PlanCaseSelectionKey("library"))
            .SetResult(System.Text.Json.JsonSerializer.Serialize(new PlanPreparePresentation.CaseSelection("Testoversikt: Godkjente", [new(Guid.NewGuid(), "other")])));
    }

    [Fact]
    public void A1_a_case_list_stored_by_an_earlier_figure_does_not_filter_a_plan_opened_later_without_cases_1()
    {
        Setup();
        StoreCaseList();
        var cut = Open($"manual-testing/plan?draft={PlanId}");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-planbar]"));
        cut.FindAll("[data-testid=mtp-case]").Should().NotBeEmpty("the plan's own cases, not an old figure's subset");
    }

    [Fact]
    public void A2_a_case_list_is_honoured_on_the_visit_that_carries_cases_1()
    {
        Setup();
        StoreCaseList();
        var cut = Open($"manual-testing/plan?draft={PlanId}&cases=1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-planbar]"));
        cut.FindAll("[data-testid=mtp-case]").Should().BeEmpty("the figure's cases are in another plan: this plan shows none of them");
    }

    [Fact]
    public void A3_a_linked_case_that_is_not_in_the_plan_is_said_and_no_other_case_is_opened_in_its_place()
    {
        Setup();
        var cut = Open($"manual-testing/plan?draft={PlanId}&case=gone");
        cut.WaitForAssertion(() => cut.Find("[data-testid=mtp-notice]"));
        cut.Find("[data-testid=mtp-notice]").TextContent.Should().StartWith("Testtilfellet i lenken finnes ikke (lenger) i testplanen");
        cut.FindAll("[data-testid=mtp-editor]").Should().BeEmpty("the plan's first case is not shown as if it were the linked one");
    }

    [Fact]
    public void A4_a_link_to_a_deleted_plan_opens_no_other_plan_and_says_so()
    {
        Setup();
        var cut = Open($"manual-testing/plan?draft={Guid.NewGuid()}&case=c1");
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        cut.FindAll("[data-testid=mtp-planbar]").Should().BeEmpty("the most recently changed plan is not opened in its place");
        cut.Markup.Should().Contain("Testplanen i lenken finnes ikke (lenger) i dette prosjektet");
        _api.Verify(x => x.DraftAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
