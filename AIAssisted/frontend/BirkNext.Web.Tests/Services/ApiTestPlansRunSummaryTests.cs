using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using BirkNext.Ui;
using FluentAssertions;
using P = BirkNext.Web.Services.ApiTestPlansPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-10 (user: «implement»): API Quality Review → Testplaner lists the APIs the selected testplans call before a run (with the dedicated
/// browser's sign-in for each), and after a run sums the newest result of each case up per cause and API («Skole: 16 cases waiting for sign-in»).
/// </summary>
public sealed class ApiTestPlansRunSummaryTests
{
    private static ApiTestCaseView Case(string id, string path, string op) =>
        new(id, id, id, ["API Quality Review"], $"POST {path} {op}", null, null, true, $"GraphQL {op}", true, ApiCallKind.GraphQl, "POST", path, op);

    private static P.CaseRow Row(ApiTestCaseView c) => new(c, ["Plan"], Guid.Empty, "Plan", null);

    private static ApiCaseRunResult Run(string caseId, ApiCaseOutcome outcome, ApiCaseCause cause, string? api, string message = "msg", int minutes = 0) =>
        new(Guid.NewGuid(), Guid.Empty.ToString(), "Plan", caseId, caseId, "qa", outcome, message, null, [], null, null, DateTimeOffset.UtcNow.AddMinutes(minutes)) { Cause = cause, Api = api };

    [Fact]
    public void The_planned_APIs_come_from_the_cases_with_their_sign_in()
    {
        var groups = new[]
        {
            new P.Group("g1", "Skole", ApiCallKind.GraphQl, [Row(Case("S1", "/api/skole/graphql", "reportMonth")), Row(Case("S2", "/api/skole/graphql/", "followUps"))]),
            new P.Group("g2", "Person", ApiCallKind.GraphQl, [Row(Case("P1", "/api/person/graphql", "searchBarn"))]),
        };
        var signIns = new[] { new ApiSignInArea("Person", "/api/person", ApiSignInState.SignedIn, DateTimeOffset.UtcNow, null, null, "Signed in.") };

        var planned = P.PlannedApis(groups, null, signIns);

        planned.Select(a => (a.Name, a.Api, a.Cases)).Should().Equal(("Skole", "/api/skole", 2), ("Person", "/api/person", 1));
        planned[0].Operations.Should().Equal("reportMonth", "followUps");
        planned[0].SignIn.Should().BeNull("the dedicated browser has not seen Skole");
        planned[1].SignIn!.State.Should().Be(ApiSignInState.SignedIn);
        P.ApiArea("https://app.example.test/api/Person/graphql/").Should().Be("/api/person");
    }

    [Fact]
    public void The_why_summary_groups_the_newest_run_of_each_case_by_cause_and_API()
    {
        var runs = new List<ApiCaseRunResult>
        {
            Run("S1", ApiCaseOutcome.Failed, ApiCaseCause.None, "/api/skole", minutes: -10), // older run of S1: replaced by the newer one
            Run("S1", ApiCaseOutcome.NotAssessed, ApiCaseCause.SignInRefused, "/api/skole", "Skole (/api/skole): open /skole …"),
            Run("S2", ApiCaseOutcome.NotAssessed, ApiCaseCause.WaitingForSignIn, "/api/skole"),
            Run("S3", ApiCaseOutcome.NotAssessed, ApiCaseCause.WaitingForSignIn, "/api/skole"),
            Run("K3", ApiCaseOutcome.Failed, ApiCaseCause.NotPermitted, "/api/autorisasjon"),
            Run("P1", ApiCaseOutcome.Passed, ApiCaseCause.None, "/api/person"),
            Run("P2", ApiCaseOutcome.Failed, ApiCaseCause.None, "/api/person"),
        };

        var latest = P.Latest(runs, null);
        latest.Should().HaveCount(6);
        P.Tally(latest).Should().Be("1 passed · 2 failed · 3 not judged");

        var why = P.Why(latest);
        why[0].Text.Should().Be("Skole (/api/skole): 2 cases waiting for sign-in — not sent");
        why.Should().Contain(l => l.Cause == ApiCaseCause.SignInRefused && l.Text.StartsWith("Skole (/api/skole): 1 case refused the sign-in") && l.Advice.Contains("open /skole"));
        why.Should().Contain(l => l.Cause == ApiCaseCause.NotPermitted && l.Text.Contains("lacks the permission") && l.Severity == AlertSeverity.Danger);
        why.Should().Contain(l => l.Text == "1 case failed its checks — see each case below");
        why.Should().NotContain(l => l.Api == "/api/person" && l.Cause != ApiCaseCause.None, "a passed case is not listed");
    }

    [Fact]
    public void A_case_that_passes_because_the_API_refused_as_expected_is_not_listed_as_a_permission_problem()
    {
        // 2026-12-12 (Kode67StandInTests): K67-API-05 / -10 expect AUTH_NOT_AUTHORIZED for caseworker B and pass with Cause NotPermitted.
        var latest = P.Latest([Run("K67-API-05", ApiCaseOutcome.Passed, ApiCaseCause.NotPermitted, "/api/person"),
            Run("K67-API-10", ApiCaseOutcome.Passed, ApiCaseCause.NotPermitted, "/api/skole")], null);

        P.Tally(latest).Should().Be("2 passed");
        P.Why(latest).Should().BeEmpty("every case passed: nothing to explain");
    }

    [Fact]
    public void A_case_not_sent_because_the_sign_in_is_another_person_says_so_and_is_not_called_incomplete()
    {
        var why = P.Why(P.Latest([Run("K67-API-01", ApiCaseOutcome.Refused, ApiCaseCause.WrongIdentity, "/api/person")], null));

        why.Should().ContainSingle().Which.Text.Should().Be("Person (/api/person): 1 case — signed in as another person than «Kjør som»: not sent");
        why[0].Severity.Should().Be(AlertSeverity.Warning);
    }
}
