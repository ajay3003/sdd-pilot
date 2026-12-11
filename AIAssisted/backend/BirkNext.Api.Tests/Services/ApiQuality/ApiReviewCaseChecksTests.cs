using BirkNext.ApiReview;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.ApiQuality;

/// <summary>2026-12-10 (user: «This should be shared rule»): the one rule for testplan cases proved by checks of Run API Quality Review.</summary>
public sealed class ApiReviewCaseChecksTests
{
    [Theory]
    [InlineData("Introspection policy; Nitro", new[] { "gql-introspection", "gql-nitro" }, new string[0])]
    [InlineData("introspeksjon, SDL\nInnlogging kreves", new[] { "gql-introspection", "gql-sdl", "auth-enforcement" }, new string[0])]
    [InlineData("gql-nitro; Nitro; CORS", new[] { "gql-nitro" }, new[] { "CORS" })]
    [InlineData("", new string[0], new string[0])]
    public void Names_ids_and_aliases_are_read_and_unknown_names_kept(string value, string[] ids, string[] unknown)
    {
        var (checks, rest) = ApiReviewCaseChecks.Parse(value);
        checks.Select(c => c.Id).Should().Equal(ids);
        rest.Should().Equal(unknown);
    }

    private static ApiTestCaseView View(bool readable, params string[] checks) =>
        new("c", "GQX-01", "Case", ["API Quality Review"], readable ? "query getBarn" : null, null, null, readable, readable ? "GraphQL getBarn" : null, readable, null, null, null, null)
        { ReviewChecks = checks };

    [Fact]
    public void A_case_proved_only_by_the_review_leaves_Automated_testplans_and_one_with_a_request_is_in_both()
    {
        var reviewOnly = View(false, "gql-nitro");
        var both = View(true, "auth-enforcement");
        var plain = View(true);
        (ApiReviewCaseChecks.InAutomatedList(reviewOnly), ApiReviewCaseChecks.InReviewList(reviewOnly)).Should().Be((false, true));
        (ApiReviewCaseChecks.InAutomatedList(both), ApiReviewCaseChecks.InReviewList(both)).Should().Be((true, true));
        (ApiReviewCaseChecks.InAutomatedList(plain), ApiReviewCaseChecks.InReviewList(plain)).Should().Be((true, false));
    }

    private static ApiReviewReport Report(params (string Service, ApiReviewTargetType Type, ApiReviewTargetStatus Status, (string Id, ApiReviewCheckResult Result)[] Checks)[] targets) => new()
    {
        Environment = new ApiReviewEnvironmentSnapshot { Name = "QA" },
        Targets = [.. targets.Select(t => new ApiReviewTargetResult
        {
            Target = new ApiReviewTarget { ServiceName = t.Service, ApiType = t.Type }, Status = t.Status, AccessReason = "not signed in",
            Checks = [.. t.Checks.Select(c => new ApiReviewCheck { CheckId = c.Id, Result = c.Result, Detail = c.Result.ToString() })],
        })],
    };

    [Fact]
    public void Passed_only_when_every_GraphQL_API_passed_and_REST_targets_do_not_count_for_GraphQL_checks()
    {
        var v = ApiReviewCaseChecks.Judge(["gql-introspection"], Report(
            ("Person", ApiReviewTargetType.GraphQl, ApiReviewTargetStatus.Completed, [("gql-introspection", ApiReviewCheckResult.Pass)]),
            ("Skole", ApiReviewTargetType.GraphQl, ApiReviewTargetStatus.Completed, [("gql-introspection", ApiReviewCheckResult.Pass)]),
            ("Autorisasjon", ApiReviewTargetType.Rest, ApiReviewTargetStatus.Completed, [])));
        (v.Kind, v.Recorded).Should().Be((ApiReviewCaseVerdictKind.Passed, ScenarioExecutionStatus.Passed));
        v.Summary.Should().Be("Passed in QA: Introspection policy held on 2 APIs (Person, Skole).");
    }

    [Theory]
    [InlineData(ApiReviewCheckResult.Fail)]
    [InlineData(ApiReviewCheckResult.Warning)]
    public void A_fail_or_warning_on_any_API_fails_the_case(ApiReviewCheckResult bad)
    {
        var v = ApiReviewCaseChecks.Judge(["gql-nitro"], Report(
            ("Person", ApiReviewTargetType.GraphQl, ApiReviewTargetStatus.Completed, [("gql-nitro", ApiReviewCheckResult.Pass)]),
            ("Skole", ApiReviewTargetType.GraphQl, ApiReviewTargetStatus.Completed, [("gql-nitro", bad)])));
        (v.Kind, v.Recorded).Should().Be((ApiReviewCaseVerdictKind.Failed, ScenarioExecutionStatus.Failed));
        v.Summary.Should().Be("Failed in QA: Nitro on Skole.");
    }

    [Fact]
    public void A_missing_check_or_a_blocked_API_makes_it_partly_checked_and_nothing_is_recorded()
    {
        var v = ApiReviewCaseChecks.Judge(["gql-nitro"], Report(
            ("Person", ApiReviewTargetType.GraphQl, ApiReviewTargetStatus.Completed, [("gql-nitro", ApiReviewCheckResult.Pass)]),
            ("Skole", ApiReviewTargetType.GraphQl, ApiReviewTargetStatus.Blocked, [])));
        (v.Kind, v.Recorded).Should().Be((ApiReviewCaseVerdictKind.PartlyChecked, (ScenarioExecutionStatus?)null));
        v.Summary.Should().Contain("passed on Person; not tested on Skole");
        v.Lines.Single(l => l.Target == "Skole").Detail.Should().Contain("blocked (not signed in)");
    }

    [Fact]
    public void Not_checked_when_no_target_runs_the_check_and_not_applicable_is_ignored()
    {
        ApiReviewCaseChecks.Judge(["gql-sdl"], Report(("Autorisasjon", ApiReviewTargetType.Rest, ApiReviewTargetStatus.Completed, []))).Kind
            .Should().Be(ApiReviewCaseVerdictKind.NotChecked);
        ApiReviewCaseChecks.Judge(["auth-enforcement"], Report(
            ("Person", ApiReviewTargetType.GraphQl, ApiReviewTargetStatus.Completed, [("auth-enforcement", ApiReviewCheckResult.NotApplicable)]),
            ("Skole", ApiReviewTargetType.Rest, ApiReviewTargetStatus.Completed, [("auth-enforcement", ApiReviewCheckResult.Pass)]))).Kind
            .Should().Be(ApiReviewCaseVerdictKind.Passed, "a not-applicable check is left out, and «Sign-in required» counts REST targets too");
        ApiReviewCaseChecks.Judge([], Report()).Kind.Should().Be(ApiReviewCaseVerdictKind.NotChecked);
    }

    [Fact]
    public void The_seeded_US_52854_plan_names_the_checks_on_cases_1_to_4()
    {
        var plan = BirkNext.Api.Services.TestPlanning.PermanentTestPlans.All.Single(d => d.Key == "m2lb-graphql-eksponering");
        var checks = plan.Cases.Select(c => c.Technical?.GetValueOrDefault(ApiReviewCaseChecks.Key)).ToList();
        checks.Take(4).Select(v => ApiReviewCaseChecks.Parse(v).Checks.Count).Should().Equal(1, 1, 1, 3);
        checks.Skip(4).Should().OnlyContain(v => v == null, "case 5 needs its own query, case 6 is manual");
    }
}
