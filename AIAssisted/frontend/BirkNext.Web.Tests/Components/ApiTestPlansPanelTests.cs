using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using static BirkNext.Web.Tests.Services.ApiTestPlansPresentationTests;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-06: API Quality Review → «Testplans with real calls». Lists the testplans with API Quality Review cases (all selected unless a link
/// names one), shows why a case cannot run, sends the captured call with the case's changes and shows the judged answer.
/// </summary>
public sealed class ApiTestPlansPanelTests : BunitContext
{
    private const string Profile = "dev";
    private const string Project = "m2lb";
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<ITestPlanSuggestionsApiService> _plans = new();
    private readonly Mock<ILocalHttpsProxyApiService> _proxy = new();
    private List<ApiTestPlanView>? _planList = [];
    private readonly ApiTestPlanView _kode67;
    private readonly ApiTestPlanView _skole;

    public ApiTestPlansPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _kode67 = Plan("Kode 6/7 – API-kall", "m2lb-kode67-api-ende-til-ende",
            Case("k1", "GraphQL getBarn", stableId: "K67-01", changes: "criteria.birkId = B999-9606", expect: "status: 200; inneholder ikke: B999-9606"));
        _skole = Plan("Skolenærvær – API-kall", "m2lb-skolenaervaer-api-ende-til-ende",
            Case("s1", "GET /api/skole/{id}", stableId: "SN-01", expect: "status: 200"));
        _plans.Setup(p => p.ApiTestPlansAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (_planList, _planList is null ? "The backend refused." : null));
        _proxy.Setup(p => p.ApiCaseRunsAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>?>())).ReturnsAsync([]);
        Services.AddSingleton(_plans.Object);
        Services.AddSingleton(_proxy.Object);
    }

    private void NoSession() =>
        _proxy.Setup(p => p.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus());

    private void Session(bool showValues, params ObservedCall[] calls)
    {
        _proxy.Setup(p => p.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus { SessionId = "session-1", ProfileId = Profile, ContextFingerprint = "fp-1" });
        _proxy.Setup(p => p.AllObservedCallsAsync(It.IsAny<LocalHttpsProxySessionRequest>()))
            .ReturnsAsync(new ObservedCallsSnapshot { SessionActive = true, ShowValues = showValues, Calls = [.. calls] });
    }

    private IRenderedComponent<ApiTestPlansPanel> Open(string? url = null)
    {
        if (url is not null) Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var cut = Render<ApiTestPlansPanel>(p => p.Add(x => x.ProfileId, Profile).Add(x => x.ProjectKey, Project));
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-refresh]").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    [Fact]
    public void Without_API_cases_in_any_plan_it_says_how_to_add_one()
    {
        NoSession();
        var cut = Open();
        cut.Find("[data-testid=atp-none]").TextContent.Should().Contain("Verktøy");
        cut.FindAll("[data-testid=atp-plan]").Should().BeEmpty();
        _plans.Verify(p => p.ApiTestPlansAsync(Project, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void A_link_with_autorun_to_a_deleted_testplan_says_it_is_gone_and_runs_nothing()
    {
        // 2026-12-12 (D4, TesterJourneysRealM2lbTests): the notice was first placed inside the «Kjør automatisk» warning, which is never shown when
        // autorun is refused, so the page still looked like it silently ticked every plan.
        _planList = [_kode67, _skole];
        NoSession();
        var cut = Open($"http://localhost/api-quality-review?view=testplaner&plan={Guid.NewGuid()}&autorun=1");
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-linked-missing]").TextContent.Should().Contain("no longer exists").And.Contain("Nothing was run automatically"));
        cut.FindAll("[data-testid=atp-autorun-waiting]").Should().BeEmpty();
        cut.FindAll("[data-testid=atp-autorun-done]").Should().BeEmpty();
        _proxy.Verify(p => p.RunApiCaseAsync(It.IsAny<BirkNext.TestPlanning.ApiCaseRunRequest>()), Times.Never);
        _proxy.Verify(p => p.RunApiCaseDirectAsync(It.IsAny<BirkNext.TestPlanning.ApiCaseDirectRunRequest>()), Times.Never);
    }

    [Fact]
    public void A_refused_read_shows_the_backend_message()
    {
        _planList = null;
        NoSession();
        var cut = Open();
        cut.Find("[data-testid=atp-error]").TextContent.Should().Be("The backend refused.");
        cut.FindAll("[data-testid=atp-none]").Should().BeEmpty();
    }

    [Fact]
    public void Every_listed_plan_starts_checked_and_its_cases_are_grouped_per_call()
    {
        _planList = [_kode67, _skole];
        NoSession();
        var cut = Open();

        var rows = cut.FindAll("[data-testid=atp-plan]");
        rows.Select(r => r.GetAttribute("data-seed")).Should().Equal("m2lb-kode67-api-ende-til-ende", "m2lb-skolenaervaer-api-ende-til-ende");
        cut.FindAll("[data-testid=atp-plan-toggle]").Should().OnlyContain(t => t.HasAttribute("checked"));
        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal(["s1", "k1"], "one list in call order (2026-12-10 overhaul)");
        cut.FindAll("[data-testid=atp-planned-request]").Should().HaveCount(2, "before a run each case shows what Run sends");
        cut.Find("[data-testid=atp-case-search]").Input("getBarn");
        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("k1");
        cut.Find("[data-testid=atp-case-search]").Input("");
        cut.Find("[data-case=k1] [data-testid=atp-case-changes]").GetAttribute("value").Should().Contain("criteria.birkId = B999-9606", "editable for this run (2026-12-09)");
        cut.Find("[data-case=k1] [data-testid=atp-case-expect]").TextContent.Should().Contain("inneholder ikke: B999-9606");
    }

    /// <summary>2026-12-10 (user screenshot: «Automated test problem»): the warning names the calls the selected cases still wait for.</summary>
    [Fact]
    public void Kjor_automatisk_without_the_cases_call_names_the_call_it_waits_for()
    {
        _planList = [_kode67, _skole];
        Session(true);
        var cut = Open(ApiTestPlansPresentation.RunHref("m2lb-kode67-api-ende-til-ende"));

        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-autorun-waiting-for]").TextContent.Should().Contain("GraphQL getBarn (1 case)")
            .And.NotContain("/api/skole", "only the selected plans"));
    }

    [Fact]
    public void A_link_naming_a_seed_key_selects_only_that_plan()
    {
        _planList = [_kode67, _skole];
        NoSession();
        var cut = Open(ApiTestPlansPresentation.Href("m2lb-skolenaervaer-api-ende-til-ende"));

        cut.Find($"[data-plan='{_skole.PlanId}'] [data-testid=atp-plan-toggle]").HasAttribute("checked").Should().BeTrue();
        cut.Find($"[data-plan='{_kode67.PlanId}'] [data-testid=atp-plan-toggle]").HasAttribute("checked").Should().BeFalse();
        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("s1");
    }

    [Fact]
    public void The_saved_choice_is_used_when_no_link_names_a_plan()
    {
        _planList = [_kode67, _skole];
        NoSession();
        JSInterop.Setup<string?>("localStorage.getItem", ApiTestPlansPresentation.StorageKey(Project)).SetResult($"[\"{_kode67.PlanId}\"]");
        var cut = Open();
        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("k1");
    }

    [Fact]
    public void Without_a_proxy_session_nothing_can_run_and_it_points_to_Endpoint_Discovery()
    {
        _planList = [_kode67];
        NoSession();
        var cut = Open();

        cut.Find("[data-testid=atp-no-session] [data-testid=atp-open-discovery]").GetAttribute("href").Should().Contain("tab=endpoint");
        cut.Find("[data-testid=atp-run]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=atp-run]").GetAttribute("title").Should().Contain("Start the Local HTTPS proxy", "the reason stays on the button");
        cut.FindAll("[data-testid=atp-case-why]").Should().BeEmpty("the same reason on every row was noise; it is said once (2026-12-07)");
        cut.Find("[data-testid=atp-cases-wrap]").HasAttribute("open").Should().BeFalse("no case has a real call: the list is behind one summary");
        cut.Find("[data-testid=atp-cases-summary]").TextContent.Should().Contain("none can run");
        cut.FindAll("[data-testid=atp-run-all]").Should().BeEmpty();
        _proxy.Verify(p => p.AllObservedCallsAsync(It.IsAny<LocalHttpsProxySessionRequest>()), Times.Never);
    }

    [Fact]
    public void A_session_for_another_environment_is_not_used()
    {
        _planList = [_kode67];
        _proxy.Setup(p => p.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus { SessionId = "s", ProfileId = "other", ContextFingerprint = "fp" });
        var cut = Open();
        cut.FindAll("[data-testid=atp-no-session]").Should().ContainSingle();
    }

    [Fact]
    public void With_a_session_but_no_captured_call_the_case_waits_for_one()
    {
        _planList = [_kode67];
        Session(showValues: true, GraphQl("other", "searchBarn", T0));
        var cut = Open();

        cut.FindAll("[data-testid=atp-no-session]").Should().BeEmpty();
        cut.Find("[data-testid=atp-run]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=atp-case-why]").TextContent.Should().StartWith("Not captured yet");
        cut.Find("[data-testid=atp-plan-captured]").TextContent.Should().Be("1 API case · 0 with a real call");
    }

    [Fact]
    public void Run_sends_the_captured_call_with_the_case_fields_and_shows_the_judged_answer()
    {
        _planList = [_kode67];
        Session(showValues: true, GraphQl("call-7", "getBarn", T0), GraphQl("resent-8", "getBarn", T0.AddMinutes(1), resent: true));
        ApiCaseRunRequest? sent = null;
        _proxy.Setup(p => p.RunApiCaseAsync(It.IsAny<ApiCaseRunRequest>()))
            .Callback<ApiCaseRunRequest>(r => sent = r)
            .ReturnsAsync((ApiCaseRunRequest r) => new ApiCaseRunResult(Guid.NewGuid(), r.PlanId, r.PlanName, r.CaseId, r.CaseTitle, r.ProfileId, ApiCaseOutcome.Failed,
                "1 of 2 checks failed.", 200,
                [new("Status 200", true, "The answer was HTTP 200."), new("Does not contain «B999-9606»", false, "The text is in the answer.")], "resent-9", null, T0));
        var cut = Open();

        cut.Find("[data-testid=atp-plan-captured]").TextContent.Should().Be("1 API case · 1 with a real call");
        cut.Find("[data-testid=atp-case]").GetAttribute("data-runnable").Should().Be("true");
        var run = cut.Find("[data-testid=atp-run]");
        run.HasAttribute("disabled").Should().BeFalse();
        run.Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=atp-case-result]").Should().ContainSingle());
        sent.Should().NotBeNull();
        sent!.SessionId.Should().Be("session-1");
        sent.ProfileId.Should().Be(Profile);
        sent.ContextFingerprint.Should().Be("fp-1");
        sent.CallId.Should().Be("call-7", "the newest real call, never one BirkNext resent");
        sent.PlanId.Should().Be(_kode67.PlanId.ToString());
        sent.PlanName.Should().Be(_kode67.PlanName);
        sent.CaseId.Should().Be("k1");
        sent.CaseTitle.Should().Be("Case k1");
        sent.Operation.Should().Be("GraphQL getBarn");
        sent.Changes.Should().Be("criteria.birkId = B999-9606");
        sent.Expect.Should().Be("status: 200; inneholder ikke: B999-9606");

        var result = cut.Find("[data-testid=atp-case-result]");
        result.GetAttribute("data-outcome").Should().Be("Failed");
        var badge = cut.Find("[data-testid=atp-case-badge]");
        badge.TextContent.Should().Be("Failed");
        badge.ClassList.Should().Contain(c => c.Contains("danger"), "the kit Tag in the failure colour");
        result.QuerySelectorAll(".ui-tag").Should().BeEmpty("the outcome is shown once, in the row");
        result.TextContent.Should().Contain("1 of 2 checks failed.");
        cut.FindAll("[data-testid=atp-check]").Select(c => c.GetAttribute("data-passed")).Should().Equal("true", "false");
        cut.Find("[data-testid=atp-case-seen]").GetAttribute("href").Should().Be("/api-quality-review?call=resent-9#seen-in-real-use");
        cut.Find("[data-testid=atp-run]").TextContent.Should().Be("Run", "the run is over");
    }

    [Fact]
    public void Stored_runs_of_the_plans_are_shown_on_load()
    {
        _planList = [_kode67];
        Session(showValues: true, GraphQl("call-7", "getBarn", T0));
        _proxy.Setup(p => p.ApiCaseRunsAsync(Profile, It.IsAny<IReadOnlyList<string>?>())).ReturnsAsync(
            [new ApiCaseRunResult(Guid.NewGuid(), _kode67.PlanId.ToString(), _kode67.PlanName, "k1", "Case k1", Profile, ApiCaseOutcome.Passed, "All checks passed.", 200, [], null, null, T0)]);
        var cut = Open();
        cut.Find("[data-testid=atp-case-result]").GetAttribute("data-outcome").Should().Be("Passed");
        cut.FindAll("[data-testid=atp-check]").Should().BeEmpty();
        _proxy.Verify(p => p.ApiCaseRunsAsync(Profile, It.Is<IReadOnlyList<string>?>(ids => ids!.SequenceEqual(new[] { _kode67.PlanId.ToString() }))), Times.Once);
    }

    [Fact]
    public void Run_all_runs_every_runnable_case()
    {
        _planList = [_kode67, _skole];
        Session(showValues: true, GraphQl("g", "getBarn", T0), Rest("r", "GET", "/api/skole/12", T0));
        var sent = new List<string>();
        _proxy.Setup(p => p.RunApiCaseAsync(It.IsAny<ApiCaseRunRequest>())).Callback<ApiCaseRunRequest>(r => sent.Add(r.CallId))
            .ReturnsAsync((ApiCaseRunResult?)null);
        var cut = Open();

        cut.Find("[data-testid=atp-run-all]").Click();

        cut.WaitForAssertion(() => sent.Should().BeEquivalentTo(["g", "r"]));
    }

    /// <summary>2026-12-13 layout rule: the planned APIs and sign-in come above «Run all cases that can run», which is outside the collapsible
    /// case list (never hidden in it); the last run's summary and the case list come after it.</summary>
    [Fact]
    public void Run_all_is_after_the_setup_outside_the_case_list_and_the_last_run_comes_after_it()
    {
        _planList = [_kode67];
        Session(showValues: true, GraphQl("call-7", "getBarn", T0));
        _proxy.Setup(p => p.ApiCaseRunsAsync(Profile, It.IsAny<IReadOnlyList<string>?>())).ReturnsAsync(
            [new ApiCaseRunResult(Guid.NewGuid(), _kode67.PlanId.ToString(), _kode67.PlanName, "k1", "Case k1", Profile, ApiCaseOutcome.Passed, "All checks passed.", 200, [], null, null, T0)]);
        var cut = Open();

        var order = new[] { "atp-apis", "atp-run-bar", "atp-run-all", "atp-why", "atp-cases-wrap" }
            .Select(id => cut.Markup.IndexOf($"data-testid=\"{id}\"", StringComparison.Ordinal)).ToList();
        order.Should().OnlyContain(position => position >= 0).And.BeInAscendingOrder();
        cut.Find("[data-testid=atp-run-all]").Closest("details").Should().BeNull("the main action is never inside a collapsed block");
        cut.Find("[data-testid=atp-run-bar]").TextContent.Should().Contain("that can run, one after the other");
        cut.Find("[data-testid=atp-case-search]").Closest("[data-testid=atp-cases-wrap]").Should().NotBeNull("the list's own filters stay with the list");
    }

    [Fact]
    public void Unchecking_a_plan_hides_its_cases_and_saves_the_choice()
    {
        _planList = [_kode67, _skole];
        NoSession();
        var cut = Open();

        cut.Find($"[data-plan='{_kode67.PlanId}'] [data-testid=atp-plan-toggle]").Change(false);

        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("s1");
        cut.Find($"[data-plan='{_kode67.PlanId}']").ClassList.Should().NotContain("is-on");
        var save = JSInterop.VerifyInvoke("localStorage.setItem");
        save.Arguments[0].Should().Be(ApiTestPlansPresentation.StorageKey(Project));
        System.Text.Json.JsonSerializer.Deserialize<string[]>((string)save.Arguments[1]!).Should().Equal(_skole.PlanId.ToString());
    }

    [Fact]
    public void With_real_values_off_it_says_text_checks_stay_not_assessed()
    {
        _planList = [_kode67];
        Session(showValues: false, GraphQl("call-7", "getBarn", T0));
        var cut = Open();
        cut.Find("[data-testid=atp-values-off]").TextContent.Should().Contain("Not assessed");
        cut.Find("[data-testid=atp-run]").HasAttribute("disabled").Should().BeFalse("calls are still resent with values off");
    }

    [Fact]
    public void With_real_values_on_there_is_no_values_note()
    {
        _planList = [_kode67];
        Session(showValues: true, GraphQl("call-7", "getBarn", T0));
        Open().FindAll("[data-testid=atp-values-off]").Should().BeEmpty();
    }

    // ── 2026-12-10 journeys: list, filter, search, open, request & response (kept on this PC), run again ─────────────────────────────

    private ApiCaseRunResult Stored(string caseId, ApiCaseOutcome outcome, string? callId, ApiTestPlanView plan) =>
        new(Guid.NewGuid(), plan.PlanId.ToString(), plan.PlanName, caseId, $"Case {caseId}", Profile, outcome, outcome.ToString(), 200, [], callId, null, T0);

    [Fact]
    public void Journey_filter_by_outcome_and_clear_the_filter()
    {
        _planList = [_kode67, _skole];
        Session(showValues: true, GraphQl("g", "getBarn", T0), Rest("r", "GET", "/api/skole/12", T0));
        _proxy.Setup(p => p.ApiCaseRunsAsync(Profile, It.IsAny<IReadOnlyList<string>?>())).ReturnsAsync([Stored("k1", ApiCaseOutcome.Failed, null, _kode67)]);
        var cut = Open();

        cut.Find("[data-testid=atp-case-filter] [data-key=failed]").Click();
        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("k1");
        cut.Find("[data-testid=atp-case-filter] [data-key=not-run]").Click();
        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("s1");
        cut.Find("[data-testid=atp-case-filter] [data-key=passed]").Click();
        cut.Find("[data-testid=atp-case-filter-empty]").QuerySelector("button")!.Click();
        cut.FindAll("[data-testid=atp-case]").Should().HaveCount(2, "«Show all cases» clears the filter and the search");
    }

    [Fact]
    public void Journey_search_finds_a_case_by_route_and_hides_the_rest()
    {
        _planList = [_kode67, _skole];
        Session(showValues: true);
        var cut = Open();
        cut.Find("[data-testid=atp-case-search]").Input("/api/skole");
        cut.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("s1");
        cut.Find("[data-testid=atp-case-search]").Input("nothing-matches-this");
        cut.Find("[data-testid=atp-case-filter-empty]");
    }

    [Fact]
    public void Journey_a_case_not_run_shows_what_Run_will_send()
    {
        _planList = [_skole];
        Session(showValues: true);
        var cut = Open();
        cut.Find("[data-testid=atp-case-open]").Click();
        cut.Find("[data-testid=atp-exchange-not-sent]").TextContent.Should().Contain("Not run yet");
        cut.Find("[data-testid=atp-planned-request]").TextContent.Should().Contain("/api/skole/{id}");
    }

    [Fact]
    public void Journey_opening_a_stored_run_shows_its_kept_request_and_response()
    {
        _planList = [_skole];
        Session(showValues: true);
        _proxy.Setup(p => p.ApiCaseRunsAsync(Profile, It.IsAny<IReadOnlyList<string>?>())).ReturnsAsync([Stored("s1", ApiCaseOutcome.Passed, "kept-1", _skole)]);
        _proxy.Setup(p => p.ApiCaseExchangeAsync(Profile, "kept-1")).ReturnsAsync(Rest("kept-1", "GET", "/api/skole/12", T0) with { Url = "https://m2lbqa.bufetat.no/api/skole/12" });
        var cut = Open();
        cut.Find("[data-testid=atp-case-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-exchange]"));
        cut.Find("[data-testid=atp-exchange]").TextContent.Should().Contain("/api/skole/12");
        _proxy.Verify(p => p.ApiCaseExchangeAsync(Profile, "kept-1"), Times.Once, "the kept exchange is read, so it survives a restart");
    }

    [Fact]
    public void Journey_an_old_run_without_a_kept_exchange_offers_Run_again()
    {
        _planList = [_skole];
        Session(showValues: true, Rest("r", "GET", "/api/skole/12", T0));
        _proxy.Setup(p => p.ApiCaseRunsAsync(Profile, It.IsAny<IReadOnlyList<string>?>())).ReturnsAsync([Stored("s1", ApiCaseOutcome.Passed, "gone-1", _skole)]);
        var sent = 0;
        _proxy.Setup(p => p.RunApiCaseAsync(It.IsAny<ApiCaseRunRequest>())).Callback(() => sent++).ReturnsAsync((ApiCaseRunResult?)null);
        var cut = Open();
        cut.Find("[data-testid=atp-case-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-exchange-gone]"));
        cut.Find("[data-testid=atp-exchange-rerun]").Click();
        cut.WaitForAssertion(() => sent.Should().Be(1));
    }

    [Fact]
    public void Journey_Run_on_a_row_opens_it_and_shows_the_answer()
    {
        _planList = [_skole];
        Session(showValues: true, Rest("r", "GET", "/api/skole/12", T0));
        _proxy.Setup(p => p.RunApiCaseAsync(It.IsAny<ApiCaseRunRequest>())).ReturnsAsync(Stored("s1", ApiCaseOutcome.Passed, "new-1", _skole));
        _proxy.Setup(p => p.ApiCaseExchangeAsync(Profile, "new-1")).ReturnsAsync(Rest("new-1", "GET", "/api/skole/12", T0) with { Url = "https://x/api/skole/12" });
        var cut = Open();
        cut.Find("[data-testid=atp-run]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-case]").ClassList.Should().Contain("is-open"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-exchange]"));
        cut.Find("[data-testid=atp-case-badge]").GetAttribute("title").Should().Be("Every check held", "the outcome has a tooltip");
    }

    [Fact]
    public void A_long_testplan_list_has_checkboxes_search_filters_select_all_clear_all_and_pages()
    {
        NoSession();
        _planList = [.. Enumerable.Range(1, 23).Select(i => Plan($"US {50000 + i} – plan {i}", $"seed-{i}", Case($"c{i}", "GET /api/skole/{id}", stableId: $"P-{i}", expect: "status: 200")))];
        var cut = Open();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=atp-plan]").Should().HaveCount(10, "ten per page"));
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("23 of 23 selected");
        cut.Find("[data-testid=atp-plan-toggle]").GetAttribute("type").Should().Be("checkbox");
        cut.Find("[data-testid=atp-plans-page]").TextContent.Should().Be("1–10 of 23 · page 1 of 3");

        cut.Find("[data-testid=atp-plans-none]").Click();
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("0 of 23 selected", "Clear all clears every page");
        cut.Find("[data-testid=atp-plans-next]").Click();
        cut.Find("[data-testid=atp-plans-next]").Click();
        cut.FindAll("[data-testid=atp-plan]").Should().HaveCount(3);

        cut.Find("[data-testid=atp-plan-search]").Input("US 50012");
        cut.FindAll("[data-testid=atp-plan]").Should().ContainSingle().Which.TextContent.Should().Contain("plan 12");
        cut.Find("[data-testid=atp-plans-all]").Click();
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("1 of 23 selected", "Select all selects what the list shows");

        cut.Find("[data-testid=atp-plan-search]").Input("");
        cut.Find("[data-testid=atp-plan-filter] [data-key=selected]").Click();
        cut.FindAll("[data-testid=atp-plan]").Should().ContainSingle();
        cut.Find("[data-testid=atp-plan-filter] [data-key=off]").Click();
        cut.FindAll("[data-testid=atp-plan]").Should().HaveCount(10);
        cut.Find("[data-testid=atp-plan-search]").Input("no such plan");
        cut.Find("[data-testid=atp-plans-empty]").TextContent.Should().Contain("No testplan matches");
    }

    [Fact]
    public void An_archived_plan_is_listed_disabled_with_its_reason_and_a_case_proved_only_by_the_review_is_not_listed()
    {
        NoSession();
        var archived = Plan("Gammel plan", "old", Case("o1", "GET /api/skole/{id}", stableId: "OLD-1", expect: "status: 200")) with { Archived = true };
        var reviewOnly = Plan("US 52854 – GraphQL-eksponering", "m2lb-graphql-eksponering",
            Case("g1", "", stableId: "GQX-01") with { ReviewChecks = ["gql-nitro"] });
        _planList = [archived, _skole, reviewOnly];
        var cut = Open();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=atp-plan]").Should().HaveCount(2, "a plan with only review-checked cases is in «Testplans checked by API review»"));
        var row = cut.Find("[data-testid=atp-plan][data-archived=true]");
        row.GetAttribute("title").Should().Be("Archived in Testplaner. Restore it there to run it.");
        row.QuerySelector("[data-testid=atp-plan-toggle]")!.HasAttribute("disabled").Should().BeTrue();
        row.QuerySelector("[data-testid=atp-plan-toggle]")!.HasAttribute("checked").Should().BeFalse("an archived plan is never selected");
        cut.FindAll("[data-testid=atp-plan]").Last().GetAttribute("data-archived").Should().Be("true", "archived plans sort last");
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("1 of 1 selected · 1 archived");
        cut.Find("[data-testid=atp-plans-all]").Click();
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("1 of 1 selected · 1 archived", "Select all never selects an archived plan");
        cut.Find("[data-testid=atp-plan-filter] [data-key=archived]").Click();
        cut.FindAll("[data-testid=atp-plan]").Should().ContainSingle().Which.TextContent.Should().Contain("Gammel plan");
        cut.Markup.Should().NotContain("GQX-01");
    }

    /// <summary>2026-12-13 (user decision): «Clear all» is a choice. A reload or Refresh keeps it empty, the empty state is plain, and Run says why it is off.</summary>
    [Fact]
    public void Clear_all_stays_cleared_after_a_reload_and_Refresh_with_a_plain_empty_state()
    {
        _planList = [_kode67, _skole];
        NoSession();
        var cut = Open();
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("2 of 2 selected", "a selection never saved starts with every testplan");

        cut.Find("[data-testid=atp-plans-none]").Click();
        var save = JSInterop.Invocations["localStorage.setItem"].Last();
        save.Arguments[1].Should().Be("[]", "the empty choice is saved, not forgotten");
        JSInterop.Setup<string?>("localStorage.getItem", ApiTestPlansPresentation.StorageKey(Project)).SetResult("[]");

        cut.Find("[data-testid=atp-refresh]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-refresh]").HasAttribute("disabled").Should().BeFalse());
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("0 of 2 selected", "Refresh keeps the cleared choice");
        AssertNoneSelected(cut);

        var reloaded = Open();
        reloaded.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("0 of 2 selected", "a reload keeps the cleared choice");
        AssertNoneSelected(reloaded);

        reloaded.Find($"[data-plan='{_skole.PlanId}'] [data-testid=atp-plan-toggle]").Change(true);
        reloaded.FindAll("[data-testid=atp-none-selected]").Should().BeEmpty();
        reloaded.FindAll("[data-testid=atp-case]").Select(c => c.GetAttribute("data-case")).Should().Equal("s1");
    }

    private static void AssertNoneSelected(IRenderedComponent<ApiTestPlansPanel> cut)
    {
        cut.Find("[data-testid=atp-none-selected-text]").TextContent.Should().Be("No testplans selected — choose one to run.");
        var run = cut.Find("[data-testid=atp-run-all]");
        run.HasAttribute("disabled").Should().BeTrue();
        run.GetAttribute("title").Should().Contain("Select at least one testplan", "a disabled button says why");
        cut.FindAll("[data-testid=atp-case]").Should().BeEmpty();
        cut.FindAll("[data-testid=atp-cases-wrap]").Should().BeEmpty("no «none can run yet» summary when nothing is selected");
    }

    /// <summary>2026-12-13 (Kode67StandInTests run 3): a load that finishes after the tester pressed «Clear all» must not select every plan again.</summary>
    [Fact]
    public void A_load_that_finishes_after_Clear_all_does_not_select_the_plans_again()
    {
        _planList = [_kode67, _skole];
        NoSession();
        var cut = Open();
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("2 of 2 selected");

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _plans.Setup(p => p.ApiTestPlansAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { await gate.Task; return (_planList, (string?)null); });
        cut.Find("[data-testid=atp-refresh]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-refresh]").HasAttribute("disabled").Should().BeTrue("the list is being read again"));

        cut.Find("[data-testid=atp-plans-none]").Click(); // while the read is still running; the stored choice it reads is not the tester's latest
        gate.SetResult();

        cut.WaitForAssertion(() => cut.Find("[data-testid=atp-refresh]").HasAttribute("disabled").Should().BeFalse());
        cut.Find("[data-testid=atp-plans-count]").TextContent.Should().Be("0 of 2 selected", "the tester's Clear all wins over the load that started before it");
        AssertNoneSelected(cut);
    }

    /// <summary>When every testplan is archived there is nothing to choose: the empty state says so instead of asking for a choice.</summary>
    [Fact]
    public void With_only_archived_testplans_the_empty_state_says_they_are_archived()
    {
        NoSession();
        _planList = [_skole with { Archived = true }];
        var cut = Open();
        cut.Find("[data-testid=atp-none-selected-text]").TextContent.Should().Contain("archived in Testplaner");
        cut.Find("[data-testid=atp-run-all]").GetAttribute("title").Should().Be(ApiTestPlansPresentation.ArchivedTip);
    }
}
