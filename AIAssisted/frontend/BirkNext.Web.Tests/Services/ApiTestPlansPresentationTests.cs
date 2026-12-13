using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using P = BirkNext.Web.Services.ApiTestPlansPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-06: API Quality Review → «Testplaner». Which testplans start selected, which captured call each API case starts from, how cases are
/// grouped per REST route / GraphQL operation (a case in two selected testplans shown once), and the words for why a case cannot run.
/// </summary>
public sealed class ApiTestPlansPresentationTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    internal static ApiTestCaseView Case(string id, string? operation, string stableId = "", string? changes = null, string? expect = null)
    {
        var spec = ApiCaseSpec.Parse(operation, changes, expect);
        return new(id, stableId, $"Case {id}", [CaseTools.ApiQualityReview], operation, changes, expect, spec is not null, spec?.Display,
            spec?.ReadOnly ?? false, spec?.Kind, spec?.Method, spec?.Path, spec?.Operation);
    }

    internal static ApiTestPlanView Plan(string name, string? seedKey, params ApiTestCaseView[] cases) =>
        new(Guid.NewGuid(), name, "Technical", seedKey, cases.Length, cases);

    internal static ObservedCall GraphQl(string id, string operation, DateTimeOffset at, bool resent = false, string path = "/api/person/graphql") =>
        new() { Id = id, Method = "POST", Path = path, GraphQlOperationName = operation, ObservedAt = at, Resent = resent, StatusCode = 200 };

    internal static ObservedCall Rest(string id, string method, string path, DateTimeOffset at, bool resent = false) =>
        new() { Id = id, Method = method, Path = path, ObservedAt = at, Resent = resent, StatusCode = 200 };

    // ── GraphQL: the case names a field, the application names its operation (2026-12-07) ─────────────────────────────

    [Fact]
    public void A_GraphQL_case_finds_the_call_whose_document_selects_its_field_whatever_the_application_named_the_operation()
    {
        var c = Case("K67-API-03", "GraphQL getBarn");
        var named = GraphQl("a", "GetBarnProfil", T0) with { GraphQlQuery = "query GetBarnProfil($id: UUID!) { getBarn(barnRegistreringId: $id) { fodselsnummer navn } }" };
        var anonymous = GraphQl("b", null!, T0.AddMinutes(1)) with { GraphQlOperationName = null, GraphQlQuery = "{ barn: getBarn(barnRegistreringId: \"<redacted>\") { navn } }" };
        var other = GraphQl("c", "GetAuditLog", T0.AddMinutes(2)) with { GraphQlQuery = "query GetAuditLog { getAuditLog { entries { getBarn } } }" };

        P.NewestCall(c, [named]).Should().Be(named, "the operation name differs, the field is the case's");
        P.NewestCall(c, [named, anonymous]).Should().Be(anonymous, "an alias gives the field; an unnamed operation is matched too");
        P.NewestCall(c, [other]).Should().BeNull("a nested field of the same name is not the call's top-level field");
        P.Captured(Plan("Kode 6/7", null, c), [named, other]).Should().Be("1 API case · 1 with a real call");
    }

    [Fact]
    public void Root_fields_skip_arguments_strings_comments_directives_fragments_and_fragment_definitions()
    {
        ApiCaseSpec.RootFields("""
            # getIgnored in a comment
            query Q($a: String = "getNot { x }") {
              first: getBarn(id: $a, note: "a ) { getFake }") @include(if: true) { ...BarnFields }
              getAuditLog { ... on Log { getNested } }
              ...RootSpread
            }
            fragment BarnFields on Barn { getFragmentField }
            """).Should().Equal("getBarn", "getAuditLog");
        ApiCaseSpec.RootFields(null).Should().BeEmpty();
        ApiCaseSpec.RootFields("mutation { assignGradertBarntilgang(input: {a: 1}) { ok } }").Should().Equal("assignGradertBarntilgang");
    }

    // ── Href / storage ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Href_opens_the_testplans_view_with_one_plan_named_and_escaped()
    {
        P.Href("m2lb-skolenaervaer-api-ende-til-ende").Should().Be("/api-quality-review?view=testplaner&plan=m2lb-skolenaervaer-api-ende-til-ende#testplaner");
        P.Href("min plan&x").Should().Be("/api-quality-review?view=testplaner&plan=min%20plan%26x#testplaner");
    }

    [Fact]
    public void Storage_key_is_per_project_and_all_without_one()
    {
        P.StorageKey("m2lb").Should().Be("birknext.aqr.testplans.m2lb");
        P.StorageKey(null).Should().Be("birknext.aqr.testplans.all");
    }

    // ── InitialSelection ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_link_naming_a_seed_key_wins_over_the_saved_choice()
    {
        var a = Plan("A", "seed-a");
        var b = Plan("B", "seed-b");
        P.InitialSelection([a, b], "SEED-B", [a.PlanId.ToString()]).Should().BeEquivalentTo([b.PlanId], "the seed key is matched without regard to case");
    }

    [Fact]
    public void A_link_naming_a_plan_id_selects_that_plan()
    {
        var a = Plan("A", null);
        var b = Plan("B", null);
        P.InitialSelection([a, b], a.PlanId.ToString(), null).Should().BeEquivalentTo([a.PlanId]);
    }

    [Fact]
    public void A_link_to_a_deleted_or_archived_plan_is_named_as_a_problem_so_the_page_never_runs_automatically()
    {
        // 2026-12-12 (D4, TesterJourneysRealM2lbTests): a stale «Kjør i API Quality Review» link (?plan=<deleted id>&autorun=1) ticked and ran every other plan.
        var a = Plan("A", "seed-a");
        var archived = Plan("Old", "seed-old") with { Archived = true };
        P.LinkedPlanProblem([a, archived], Guid.NewGuid().ToString()).Should().Contain("no longer exists").And.Contain("Nothing was run automatically");
        P.LinkedPlanProblem([a, archived], archived.PlanId.ToString()).Should().Contain("archived in Testplaner");
        P.LinkedPlanProblem([a, archived], "SEED-A").Should().BeNull("an active plan named by its seed key is not a problem");
        P.LinkedPlanProblem([a, archived], null).Should().BeNull();
    }

    [Fact]
    public void A_link_to_an_unknown_plan_falls_back_to_the_saved_choice()
    {
        var a = Plan("A", "seed-a");
        var b = Plan("B", "seed-b");
        P.InitialSelection([a, b], "deleted-plan", [b.PlanId.ToString()]).Should().BeEquivalentTo([b.PlanId]);
    }

    [Fact]
    public void The_saved_choice_keeps_only_plans_that_still_exist()
    {
        var a = Plan("A", null);
        var b = Plan("B", null);
        P.InitialSelection([a, b], null, [Guid.NewGuid().ToString(), b.PlanId.ToString()]).Should().BeEquivalentTo([b.PlanId]);
    }

    [Fact]
    public void Without_a_link_or_a_usable_saved_choice_every_plan_starts_selected()
    {
        var a = Plan("A", null);
        var b = Plan("B", null);
        P.InitialSelection([a, b], null, null).Should().BeEquivalentTo([a.PlanId, b.PlanId], "a selection never saved starts with every testplan");
        P.InitialSelection([a, b], "", null).Should().BeEquivalentTo([a.PlanId, b.PlanId], "an empty link names no plan");
        P.InitialSelection([a, b], null, [Guid.NewGuid().ToString()]).Should().BeEquivalentTo([a.PlanId, b.PlanId], "only deleted plans were saved");
        P.InitialSelection([], "seed-a", ["x"]).Should().BeEmpty();
    }

    [Fact]
    public void A_saved_empty_selection_is_a_choice_and_stays_empty_after_a_reload_or_Refresh()
    {
        // 2026-12-13 (user decision): «Clear all» saves [] — a reload or Refresh must not select every testplan again.
        var a = Plan("A", null);
        var b = Plan("B", null);
        P.InitialSelection([a, b], null, []).Should().BeEmpty("the tester cleared every testplan");
        P.InitialSelection([a, b], "", []).Should().BeEmpty("an empty link names no plan, so the saved empty choice holds");
        P.InitialSelection([a, b], "deleted-plan", []).Should().BeEmpty("a link to an unknown plan falls back to the saved choice, which is empty");
    }

    [Fact]
    public void A_link_naming_a_plan_wins_over_a_saved_empty_selection()
    {
        var a = Plan("A", "seed-a");
        var b = Plan("B", "seed-b");
        P.InitialSelection([a, b], "seed-a", []).Should().BeEquivalentTo([a.PlanId], "«Kjør i API Quality Review» from a testplan names the plan to run");
    }

    [Fact]
    public void A_never_saved_selection_and_a_saved_empty_one_differ_only_in_whether_the_tester_chose()
    {
        var a = Plan("A", null);
        var archived = Plan("Old", null) with { Archived = true };
        P.InitialSelection([a, archived], null, null).Should().BeEquivalentTo([a.PlanId], "never saved: every active testplan, never an archived one");
        P.InitialSelection([a, archived], null, []).Should().BeEmpty("saved empty: none");
    }

    // ── NewestCall ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_newest_call_with_the_GraphQL_operation_name_is_chosen_and_a_resent_call_never()
    {
        var c = Case("c1", "GraphQL getBarn");
        var calls = new[]
        {
            GraphQl("old", "getBarn", T0),
            GraphQl("new", "GetBarn", T0.AddMinutes(5)),
            GraphQl("resent", "getBarn", T0.AddMinutes(10), resent: true),
            GraphQl("other", "searchBarn", T0.AddMinutes(20)),
        };
        P.NewestCall(c, calls)!.Id.Should().Be("new", "the operation name matches without regard to case and a resent call is BirkNext's own");
    }

    [Fact]
    public void A_REST_case_matches_method_and_path_template()
    {
        var c = Case("c1", "GET /api/autorisasjon/users/{id}/barn");
        var calls = new[]
        {
            Rest("post", "POST", "/api/autorisasjon/users/42/barn", T0.AddMinutes(9)),
            Rest("other-path", "GET", "/api/autorisasjon/users/42/saker", T0.AddMinutes(8)),
            Rest("deeper", "GET", "/api/autorisasjon/users/42/barn/1", T0.AddMinutes(7)),
            Rest("match", "GET", "/api/autorisasjon/users/42/barn?x=1", T0),
        };
        P.NewestCall(c, calls)!.Id.Should().Be("match");
    }

    [Fact]
    public void No_call_for_an_unreadable_case_or_one_not_captured_yet()
    {
        var calls = new[] { GraphQl("a", "getBarn", T0) };
        P.NewestCall(Case("none", null), calls).Should().BeNull("a case without an operation has no call");
        P.NewestCall(Case("other", "GraphQL searchBarn"), calls).Should().BeNull();
        P.NewestCall(Case("only-resent", "GraphQL getBarn"), [GraphQl("r", "getBarn", T0, resent: true)]).Should().BeNull();
    }

    // ── Groups ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Cases_are_grouped_per_call_and_cases_without_a_readable_call_come_last()
    {
        var plan = Plan("Iterasjon 14", null,
            Case("g1", "GraphQL getBarn"),
            Case("none", "??? uten kall"),
            Case("r1", "GET /api/x/{id}"),
            Case("g2", "query getBarn"));
        var groups = P.Groups([plan], new HashSet<Guid> { plan.PlanId }, []);

        groups.Select(g => g.Title).Should().Equal("GET /api/x/{id}", "GraphQL getBarn", "Without an API call (judged in Seen in real use only)");
        groups[0].Kind.Should().Be(ApiCallKind.Rest);
        groups[1].Kind.Should().Be(ApiCallKind.GraphQl);
        groups[1].Rows.Select(r => r.Case.CaseId).Should().Equal("g1", "g2");
        groups[2].Key.Should().BeEmpty();
        groups[2].Kind.Should().BeNull();
        groups[2].Rows.Single().Case.CaseId.Should().Be("none");
    }

    [Fact]
    public void A_case_in_two_selected_plans_is_shown_once_with_both_plan_names()
    {
        var a = Plan("Plan A", null, Case("a-1", "GraphQL getBarn", stableId: "K67-01"));
        var b = Plan("Plan B", null, Case("b-1", "GraphQL getBarn", stableId: "K67-01"), Case("b-2", "GraphQL getBarn", stableId: "K67-02"));
        var calls = new[] { GraphQl("call", "getBarn", T0) };

        var rows = P.Groups([a, b], new HashSet<Guid> { a.PlanId, b.PlanId }, calls).Single().Rows;

        rows.Should().HaveCount(2);
        rows[0].Case.CaseId.Should().Be("a-1");
        rows[0].PlanNames.Should().Equal("Plan A", "Plan B");
        rows[0].PlanId.Should().Be(a.PlanId, "the row runs as the first plan's case");
        rows[0].Call!.Id.Should().Be("call");
        rows[1].PlanNames.Should().Equal("Plan B");
    }

    [Fact]
    public void Cases_without_a_stable_id_are_never_merged()
    {
        var a = Plan("Plan A", null, Case("a-1", "GraphQL getBarn"));
        var b = Plan("Plan B", null, Case("b-1", "GraphQL getBarn"));
        P.Groups([a, b], new HashSet<Guid> { a.PlanId, b.PlanId }, []).Single().Rows.Should().HaveCount(2);
    }

    [Fact]
    public void The_same_stable_id_on_another_call_is_a_different_case()
    {
        var a = Plan("Plan A", null, Case("a-1", "GraphQL getBarn", stableId: "X"));
        var b = Plan("Plan B", null, Case("b-1", "GraphQL searchBarn", stableId: "X"));
        P.Groups([a, b], new HashSet<Guid> { a.PlanId, b.PlanId }, []).Should().HaveCount(2);
    }

    [Fact]
    public void Unselected_plans_are_left_out()
    {
        var a = Plan("Plan A", null, Case("a-1", "GraphQL getBarn"));
        var b = Plan("Plan B", null, Case("b-1", "GET /api/x"));
        var groups = P.Groups([a, b], new HashSet<Guid> { b.PlanId }, []);
        groups.SelectMany(g => g.Rows).Select(r => r.Case.CaseId).Should().Equal("b-1");
        P.Groups([a, b], new HashSet<Guid>(), []).Should().BeEmpty();
    }

    // ── Captured ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Captured_counts_the_cases_with_a_real_call()
    {
        var plan = Plan("P", null, Case("1", "GraphQL getBarn"), Case("2", "GraphQL searchBarn"));
        P.Captured(plan, [GraphQl("c", "getBarn", T0)]).Should().Be("2 API cases · 1 with a real call");
        P.Captured(Plan("Q", null, Case("1", "GET /x")), []).Should().Be("1 API case · 0 with a real call");
    }

    // ── CannotRun ───────────────────────────────────────────────────────────────────────────────────────────────────────

    private static P.CaseRow Row(ApiTestCaseView c, ObservedCall? call) => new(c, ["P"], Guid.NewGuid(), "P", call);

    [Fact]
    public void A_case_without_a_call_cannot_run_and_says_which_field_to_fill()
    {
        P.CannotRun(Row(Case("1", null), null), sessionActive: true).Should().Contain("names no REST route or GraphQL operation");
    }

    [Fact]
    public void A_REST_write_is_never_resent()
    {
        var why = P.CannotRun(Row(Case("1", "POST /api/x"), Rest("c", "POST", "/api/x", T0)), sessionActive: true);
        why.Should().Contain("A POST call is never resent").And.Contain("Seen in real use");
    }

    [Fact]
    public void Without_a_proxy_session_the_case_cannot_run()
    {
        P.CannotRun(Row(Case("1", "GraphQL getBarn"), GraphQl("c", "getBarn", T0)), sessionActive: false)
            .Should().Contain("Start the Local HTTPS proxy");
    }

    /// <summary>2026-12-10 (user: «all the tests run automatically in AQR should not depend on captured calls»): a case that carries its whole request
    /// runs from the case — no proxy, no captured call — once the environment is known; a GraphQL case without its query still needs a call.</summary>
    [Fact]
    public void A_case_that_carries_its_own_request_runs_without_a_proxy_or_a_captured_call()
    {
        var graphQl = Case("1", "POST /api/skole/graphql reportMonth") with { GraphQlQuery = "query GetReportMonth { reportMonth { readable } }" };
        P.CannotRun(Row(graphQl, null), sessionActive: false, environmentKnown: true).Should().BeNull();
        P.FromCase(Row(graphQl, null), environmentKnown: true).Should().BeTrue();
        P.FromCase(Row(graphQl, null), environmentKnown: false).Should().BeFalse("the environment's address comes from the selected Target Environment");
        var rest = Case("2", "GET /api/skole/v1/utdanning/code-lists");
        P.CannotRun(Row(rest, null), sessionActive: false, environmentKnown: true).Should().BeNull("a REST case needs only its route");
        P.CannotRun(Row(Case("3", "GraphQL reportMonth"), null), sessionActive: false, environmentKnown: true).Should().Contain("GraphQL-spørring");
        P.CannotRun(Row(Case("4", "POST /api/skole/v1/reports"), null), sessionActive: false, environmentKnown: true).Should().Contain("never resent", "a write never runs");
    }

    [Fact]
    public void A_case_whose_call_is_not_captured_yet_cannot_run()
    {
        P.CannotRun(Row(Case("1", "GraphQL getBarn"), null), sessionActive: true).Should().StartWith("Not captured yet");
    }

    [Fact]
    public void A_read_case_with_a_captured_call_and_a_session_can_run()
    {
        P.CannotRun(Row(Case("1", "GraphQL getBarn"), GraphQl("c", "getBarn", T0)), sessionActive: true).Should().BeNull();
        P.CannotRun(Row(Case("2", "GET /api/x/{id}"), Rest("c", "GET", "/api/x/1", T0)), sessionActive: true).Should().BeNull();
        P.CannotRun(Row(Case("3", "HEAD /api/x"), Rest("c", "HEAD", "/api/x", T0)), sessionActive: true).Should().BeNull();
    }

    // ── 2026-12-12 (final hardening): held for sign-in, and the automatic run's summary ────────────────────────────────

    private static BirkNext.ExecutionEvidence.ApiServiceCredentialView Credential(string? area) =>
        new("m2lb-qa", BirkNext.ExecutionEvidence.ExecutionAuthenticationKind.ApiKey, "ref", null, null, null, "X-Api-Key", true, 1, T0, area);

    [Fact]
    public void A_case_without_a_sign_in_to_an_environment_that_requires_one_is_held_with_the_reason()
    {
        var rest = Row(Case("1", "GET /api/skole/v1/utdanning/code-lists"), null);
        var noSignIn = new P.SignInContext(RequiresSignIn: true, NoSignIn: true, Credentials: []);

        P.CannotRun(rest, sessionActive: false, environmentKnown: true, signIn: noSignIn).Should().Be(ApiTestPlans.NoSignInHeld);
        P.CannotRun(rest, sessionActive: false, environmentKnown: true, signIn: noSignIn with { RequiresSignIn = false }).Should().BeNull("an open environment needs no sign-in");
        P.CannotRun(rest, sessionActive: false, environmentKnown: true, signIn: noSignIn with { NoSignIn = false }).Should().BeNull("unattended login or the proxy session signs in");
        P.CannotRun(rest, sessionActive: false, environmentKnown: true, signIn: noSignIn with { Credentials = null }).Should().BeNull("not known here: the backend decides and refuses too");
        P.CannotRun(rest, sessionActive: false, environmentKnown: true, signIn: noSignIn with { Credentials = [Credential("/api/skole/v1/utdanning")] }).Should().BeNull("an API credential for its area signs in");
        P.CannotRun(rest, sessionActive: false, environmentKnown: true, signIn: noSignIn with { Credentials = [Credential("/api/skole/v1/utd")] }).Should().Be(ApiTestPlans.NoSignInHeld, "areas match whole segments");
        P.CannotRun(rest, sessionActive: false, environmentKnown: true, signIn: noSignIn with { Credentials = [Credential(null)] }).Should().BeNull("the environment's own credential");
        P.CannotRun(rest with { Case = rest.Case with { OwnSignIn = true } }, sessionActive: false, environmentKnown: true, signIn: noSignIn with { Credentials = [Credential(null)] })
            .Should().Be(ApiTestPlans.NoSignInHeld, "«Egen» never uses an API credential");
    }

    [Fact]
    public void The_environment_requires_sign_in_when_configured_or_when_it_uses_Microsoft_Entra_ID()
    {
        P.RequiresSignIn(null).Should().BeFalse();
        P.RequiresSignIn(new BirkNext.Web.Models.FrontendAuthenticationSettings()).Should().BeFalse();
        P.RequiresSignIn(new BirkNext.Web.Models.FrontendAuthenticationSettings { RequiresAuthentication = true }).Should().BeTrue();
        P.RequiresSignIn(new BirkNext.Web.Models.FrontendAuthenticationSettings { AuthenticationType = BirkNext.Web.Models.FrontendAuthenticationType.MicrosoftEntraId }).Should().BeTrue();
    }

    [Fact]
    public void The_automatic_run_counts_as_sent_only_cases_that_got_an_answer()
    {
        ApiCaseRunResult Run(ApiCaseOutcome outcome, int? status, ApiCaseCause cause) =>
            new(Guid.NewGuid(), "p", "P", Guid.NewGuid().ToString(), "C", "m2lb-qa", outcome, "m", status, [], null, null, T0) { Cause = cause };

        var unreachable = Enumerable.Range(0, 13).Select(_ => Run(ApiCaseOutcome.Refused, null, ApiCaseCause.Unreachable)).ToList();
        P.AutoRunSummary(unreachable, othersNotSent: false).Should().Be("0 sent — 13 could not reach the target.");

        P.AutoRunSummary([Run(ApiCaseOutcome.Passed, 200, ApiCaseCause.None), Run(ApiCaseOutcome.NotAssessed, 401, ApiCaseCause.SignInRefused),
                Run(ApiCaseOutcome.Refused, null, ApiCaseCause.SignInNotAvailable), Run(ApiCaseOutcome.Refused, null, ApiCaseCause.Unreachable)], othersNotSent: true)
            .Should().Be("2 sent — 1 passed, 0 failed, 1 not judged; 1 could not reach the target; 1 held, not sent (see why below). Cases without their own request or a captured call were not sent.");
    }

    // ── Outcome words ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(ApiCaseOutcome.Passed, "Passed", "ok")]
    [InlineData(ApiCaseOutcome.Failed, "Failed", "bad")]
    [InlineData(ApiCaseOutcome.NotAssessed, "Not assessed", "warn")]
    [InlineData(ApiCaseOutcome.Refused, "Not run", "warn")]
    public void Outcome_label_and_tone(ApiCaseOutcome outcome, string label, string tone)
    {
        P.OutcomeLabel(outcome).Should().Be(label);
        P.OutcomeTone(outcome).Should().Be(tone);
    }
}
