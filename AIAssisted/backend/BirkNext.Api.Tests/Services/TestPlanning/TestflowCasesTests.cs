using BirkNext.HeadlessE2E;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-14 Testflyt: the one mapping from a Technical Testing case to a testflyt step (shared/TestflowCases.cs) and its «Klar for generering»,
/// in plain Norwegian. The picker, the case in Technical Testing and the step all use this code, so the readiness is never greener than the step.
/// </summary>
public sealed class TestflowCasesTests
{
    private static TestflowCaseInput Case(Dictionary<string, string> technical, ScenarioTestKind kind = ScenarioTestKind.Technical,
        TestExecutionMethod method = TestExecutionMethod.Automated) => new("c1", "US51990-01", "Tittel", kind, method, technical);

    private const string Query = "query GetReportMonth($barnRegistreringId: UUID!, $period: String!) {\n  reportMonth(barnRegistreringId: $barnRegistreringId, period: $period) {\n    readable\n    periodState\n  }\n}";

    private static Dictionary<string, string> Report(string expect, string changes = "barnRegistreringId = {testdata:us51990-barn/barn-fire-anand/barnRegistreringId}; period = 2026-11") => new()
    {
        ["operation"] = "POST /api/skole/graphql reportMonth", ["graphql-query"] = Query, ["api-changes"] = changes, ["api-expect"] = expect,
    };

    [Fact]
    public void A_complete_read_case_is_Klar_for_generering_and_gives_the_step_with_Test_Data_inputs()
    {
        var (step, readiness) = TestflowCases.Map(Case(Report("ingen feil; data.reportMonth.readable = true; data.reportMonth.periodState = \"LOCKED\"")));
        readiness.Should().BeEquivalentTo(new { State = TestflowReadinessState.Ready, Text = "Klar for generering" });
        step!.Kind.Should().Be("GraphQl");
        step.Path.Should().Be("/api/skole/graphql");
        step.VariablesJson.Should().Contain("{input:us51990-barn.barn-fire-anand.barnRegistreringId}").And.Contain("2026-11");
        step.Inputs.Should().ContainSingle().Which.TestDataReference.Should().Be("{testdata:us51990-barn/barn-fire-anand/barnRegistreringId}");
        step.Checks.Select(c => c.Kind).Should().Equal("Status", "NoGraphQlErrors", "Readable", "EqualsValue");
    }

    [Theory]
    [InlineData("manual", "manuelt testtilfelle")]
    [InlineData("no-expect", "mangler api-expect")]
    [InlineData("mutation", "endrer data – ikke støttet")]
    [InlineData("literal-id", "testdata ikke koblet: «barnRegistreringId» har en id skrevet inn i stedet for Test Data")]
    public void A_case_that_cannot_be_a_step_says_what_is_missing_in_plain_Norwegian(string kind, string missing)
    {
        var input = kind switch
        {
            "manual" => Case(Report("ingen feil"), ScenarioTestKind.Manual, TestExecutionMethod.Manual),
            "no-expect" => Case(Report("") is var r && r.Remove("api-expect") ? r : r),
            "mutation" => Case(new() { ["operation"] = "POST /api/skole/graphql lagre", ["graphql-query"] = "mutation Lagre { lagre { id } }", ["api-expect"] = "ingen feil" }),
            _ => Case(Report("ingen feil", "barnRegistreringId = 2efb4448-d4d3-a56b-ad13-3770b2a9f2f5; period = 2026-11")),
        };
        var (step, readiness) = TestflowCases.Map(input);
        step.Should().BeNull();
        readiness.State.Should().Be(TestflowReadinessState.NotReady);
        readiness.Text.Should().Be("Ikke klar for generering");
        readiness.Missing.Should().Contain(missing);
    }

    [Fact]
    public void Checks_a_step_cannot_hold_are_said_as_limits_never_hidden()
    {
        var (step, readiness) = TestflowCases.Map(Case(Report("ingen feil; data.reportMonth.readable = true; tid < 5000 ms")));
        step.Should().NotBeNull();
        readiness.State.Should().Be(TestflowReadinessState.ReadyWithLimits);
        readiness.Detail.Should().StartWith("Tas ikke med i testflyten:").And.Contain("tid");
    }

    [Fact]
    public void An_expected_refusal_and_ikke_5xx_become_the_steps_expectation_and_felt_fravaerende_an_absent_check()
    {
        var denied = TestflowCases.Map(Case(new() { ["operation"] = "GET /api/skole/v1/utdanning/code-lists", ["api-expect"] = "status = 403 (forventet nektet)" })).Step!;
        (denied.ExpectKind, denied.ExpectStatus).Should().Be(("Denied", 403));
        var server = TestflowCases.Map(Case(new() { ["operation"] = "GET /api/skole/v1/utdanning/code-lists/x", ["api-expect"] = "ikke 5xx" })).Step!;
        server.ExpectKind.Should().Be("NotServerError");
        var absent = TestflowCases.Map(Case(Report("ingen feil; felt fraværende: data.reportMonth.personnummer"))).Step!;
        absent.Checks.Should().Contain(c => c.Kind == "Absent" && c.Path == "data.reportMonth.personnummer");
    }

    [Fact]
    public void The_content_hash_changes_with_the_call_or_the_checks_and_not_with_the_title()
    {
        var a = Case(Report("ingen feil"));
        TestflowCases.ContentHash(a).Should().Be(TestflowCases.ContentHash(a with { Title = "Ny tittel" }));
        TestflowCases.ContentHash(a).Should().NotBe(TestflowCases.ContentHash(Case(Report("ingen feil; data.reportMonth.readable = true"))));
        TestflowCases.ContentHash(a).Should().NotBe(TestflowCases.ContentHash(a with { Kind = ScenarioTestKind.Manual }));
    }

    [Fact]
    public void A_field_of_an_earlier_answer_is_found_for_a_proposed_variable()
    {
        TestflowCases.AnswerPath("query GetBarn($b: String!) { barn: getBarnByBirkId(birkId: $b) { barnRegistreringId birkId } }", "barnRegistreringId")
            .Should().Be("data.barn.barnRegistreringId");
        TestflowCases.AnswerPath(Query, "unknown").Should().BeNull();
    }
}
