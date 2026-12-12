using BirkNext.ApiReview;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-10 (user: «Testplans checked by API review»; «In Automated testplans and new tab»; «we need one more badge … In Testplans, yes»): the
/// API Quality Review tab for cases proved by the review's own checks — recorded result per case, what the latest run showed, archived plans
/// disabled, search and filters — and the «Sjekkes av API review» badge.
/// </summary>
public sealed class ApiReviewCheckedPanelTests : BunitContext
{
    private readonly Mock<ITechnicalHistoryApiService> _history = new();
    private static readonly Guid Run = Guid.NewGuid();

    public ApiReviewCheckedPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_history.Object);
    }

    private static ScenarioExecutionEvent Event(ScenarioExecutionStatus status, string comment) =>
        new(Guid.NewGuid(), status, comment, null, ApiReviewCaseChecks.By, new DateTimeOffset(2026, 12, 10, 21, 40, 0, TimeSpan.Zero), "c1", "QA", 1, null, null, [ApiReviewCaseChecks.RunMarker + Run]);

    private static ApiReviewCaseVerdict Partly => new(ApiReviewCaseVerdictKind.PartlyChecked, "Partly checked in QA: passed on Person; not tested on Skole.",
        [new("Person", "Nitro", ApiReviewCheckResult.Pass, "Not shown"), new("Skole", "Nitro", ApiReviewCheckResult.NotTested, "Not tested: the target was blocked (not signed in).")]);

    private void Returns(params ApiReviewCheckedPlanView[] plans) =>
        _history.Setup(h => h.ApiReviewCheckedAsync("qa", "m2lb", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ApiReviewCheckedView(plans, Run, new DateTimeOffset(2026, 12, 10, 21, 40, 0, TimeSpan.Zero), "QA"), null));

    private IRenderedComponent<ApiReviewCheckedPanel> Open()
    {
        var cut = Render<ApiReviewCheckedPanel>(p => p.Add(x => x.ProfileId, "qa").Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=arc-refresh]").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    private static ApiReviewCheckedPlanView Us52854(bool archived = false) => new(Guid.NewGuid(), "US 52854 – GraphQL-eksponering utenfor Local", "m2lb-graphql-eksponering", archived,
    [
        new("c1", "GQX-01", "Nitro vises ikke", ["Nitro"], []) { Recorded = Event(ScenarioExecutionStatus.Passed, "Passed in QA: Nitro held on 2 APIs (Person, Skole)."), LastRun = Partly },
        new("c2", "GQX-02", "Introspeksjon avvises", ["Introspection policy"], ["CORS"]) { Recorded = Event(ScenarioExecutionStatus.Failed, "Failed in QA: Introspection policy on Skole.") },
        new("c3", "GQX-03", "SDL kan ikke lastes ned", ["Schema download"], []) { AlsoAutomated = true },
    ]);

    [Fact]
    public void Each_case_shows_its_recorded_result_its_checks_and_what_the_latest_run_showed()
    {
        Returns(Us52854());
        var cut = Open();
        cut.Find("[data-testid=arc-run-link]").GetAttribute("href").Should().Be($"/api-quality-review?run={Run}");
        cut.Find("[data-testid=arc-run]").TextContent.Should().Contain("Judged against the latest review run").And.Contain("QA");
        var cases = cut.FindAll("[data-testid=arc-case]");
        cases.Select(c => c.GetAttribute("data-recorded")).Should().Equal("passed", "failed", "none");
        cases[0].QuerySelector("[data-testid=arc-case-recorded]")!.GetAttribute("title").Should().Contain("by API Quality Review").And.Contain("in QA");
        cases[2].QuerySelector("[data-testid=arc-case-recorded]")!.TextContent.Should().Be("Not recorded yet");
        cases[0].QuerySelector("[data-testid=arc-case-checks]")!.TextContent.Should().Contain("Nitro");
        cases[0].QuerySelector("[data-testid=arc-check]")!.GetAttribute("title").Should().Contain("Nitro browser IDE");
        cases[0].QuerySelector("[data-testid=arc-case-last]")!.TextContent.Should().Contain("Partly checked in the latest run").And.Contain("not tested on Skole");
        cases[0].QuerySelectorAll("[data-testid=arc-case-line]").Should().HaveCount(2);
        cases[1].QuerySelector("[data-testid=arc-case-unknown]")!.TextContent.Should().Contain("CORS");
        cases[2].TextContent.Should().Contain("also in Automated testplans");
        cut.Find("[data-testid=arc-plan]").TextContent.Should().Contain("3 cases · 1 passed · 1 failed");
    }

    [Fact]
    public void Archived_plans_are_disabled_with_their_reason_and_search_and_filters_narrow_the_list()
    {
        var active = Us52854();
        var archived = Us52854(archived: true) with { PlanName = "Gammel eksponeringsplan" };
        Returns(archived, active);
        var cut = Open();
        var plans = cut.FindAll("[data-testid=arc-plan]");
        plans.Last().GetAttribute("data-archived").Should().Be("true", "archived plans sort last");
        plans.Last().GetAttribute("title").Should().Be("Archived in Testplaner. Restore it there to run it.");
        plans.Last().GetAttribute("aria-disabled").Should().Be("true");

        cut.Find("[data-testid=arc-filter] [data-key=archived]").Click();
        cut.FindAll("[data-testid=arc-plan]").Should().ContainSingle().Which.TextContent.Should().Contain("Gammel");
        cut.Find("[data-testid=arc-filter] [data-key=failed]").Click();
        cut.FindAll("[data-testid=arc-plan]").Should().ContainSingle().Which.GetAttribute("data-archived").Should().BeNull();
        cut.Find("[data-testid=arc-filter] [data-key=all]").Click();
        cut.Find("[data-testid=arc-search]").Input("GQX-03");
        cut.FindAll("[data-testid=arc-plan]").Should().HaveCount(2, "a case id finds its plans");
        cut.Find("[data-testid=arc-search]").Input("nothing like this");
        cut.Find("[data-testid=arc-empty]").TextContent.Should().Contain("No testplan matches");
    }

    [Fact]
    public void Without_a_stored_run_or_a_plan_it_says_what_to_do()
    {
        _history.Setup(h => h.ApiReviewCheckedAsync("qa", "m2lb", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ApiReviewCheckedView([], null, null, null), null));
        var cut = Open();
        cut.Find("[data-testid=arc-run]").TextContent.Should().Contain("No review run is stored for this environment yet");
        cut.Find("[data-testid=arc-none]").TextContent.Should().Contain("«Sjekk i API review»");
    }

    [Fact]
    public void The_testplan_badge_says_where_the_results_come_from()
    {
        var badge = Render<ApiReviewCheckedPlanBadge>(p => p.Add(x => x.Show, true).Add(x => x.TestId, "mt-plan-api-review"));
        badge.Find("[data-testid=mt-plan-api-review]").TextContent.Trim().Should().Be("Sjekkes av API review");
        badge.Find("[data-testid=mt-plan-api-review]").GetAttribute("title").Should().Contain("Run API Quality Review");
        Render<ApiReviewCheckedPlanBadge>(p => p.Add(x => x.Show, false)).Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public async Task An_earlier_load_without_an_environment_never_overwrites_the_newer_answer()
    {
        // 2026-12-12 (final hardening): the page renders the panel before its Target Environment is known (ProfileId null) and again with it. The
        // first, empty answer arriving last made the tab say «No review run is stored» although one was (ApiReviewCheckedWorkflowTests).
        var slowEmpty = new TaskCompletionSource<(ApiReviewCheckedView?, string?)>();
        _history.Setup(h => h.ApiReviewCheckedAsync(null, "m2lb", It.IsAny<CancellationToken>())).Returns(slowEmpty.Task);
        Returns(Us52854());
        var cut = Render<ApiReviewCheckedPanel>(p => p.Add(x => x.ProfileId, null).Add(x => x.ProjectKey, "m2lb"));
        cut.Render(p => p.Add(x => x.ProfileId, "qa").Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=arc-run-link]").GetAttribute("href").Should().Be($"/api-quality-review?run={Run}"));
        slowEmpty.SetResult((new ApiReviewCheckedView([], null, null, null), null));
        await Task.Delay(300); // let the stale answer's continuation and any render run
        cut.Find("[data-testid=arc-run-link]").GetAttribute("href").Should().Be($"/api-quality-review?run={Run}", "the stale answer is ignored");
        cut.FindAll("[data-testid=arc-case]").Should().HaveCount(3);
        cut.Find("[data-testid=arc-refresh]").HasAttribute("disabled").Should().BeFalse();
    }
}
