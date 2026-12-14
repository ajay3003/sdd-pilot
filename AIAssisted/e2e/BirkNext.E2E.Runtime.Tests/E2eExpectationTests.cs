using System.Net;
using BirkNext.E2E.Runtime;
using FluentAssertions;
using Xunit;

namespace BirkNext.E2E.Runtime.Tests;

/// <summary>
/// Expected refusals, negative lookups, Kode 6/7 visibility and named identities (stand-ins only). An expected 403/404 is Bestått, any other
/// answer Feilet with expected vs actual — never confused with Blokkert (an unexpected 403). A protected value is never printed.
/// </summary>
public sealed class E2eExpectationTests
{
    private const string Protected = "Hemmeligveien 7";

    private static E2eFlow One(E2eExpect? expect, IReadOnlyList<E2eCheck>? checks = null, string? identity = null) => new(
        "hl-e2e:forventning", "Forventning", "Test", "Hovedsaksbehandler", E2eClassification.ReadOnly,
        [new("child.birkId", "Barnets BirkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}")],
        [new(1, "Les barnet", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "GetBarn",
            "query GetBarn($b: String!) { barn: getBarnByBirkId(birkId: $b) { birkId kommuneNr } }", """{"b":"{input:child.birkId}"}""", [],
            checks ?? [new(E2eCheckKind.AbsentOrMasked, "data.barn.kommuneNr", Label: "kommunenummeret er skjult")], "Manual", expect, identity)]);

    private static async Task<E2eFlowResult> RunAsync(E2eFlow flow, HttpStatusCode status, string json = """{"data":{"barn":null}}""",
        IReadOnlyDictionary<string, IE2eTokenSource>? identities = null, List<string>? output = null)
    {
        var qa = new StandInQa((_, _) => StandInQa.Json(json, status));
        return await new E2eRunner(new HttpClient(qa), new FixedTokens(), Flows.Qa, Flows.Inputs, (output ?? []).Add, identities).RunAsync(flow);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task An_expected_refusal_is_Bestatt(HttpStatusCode status)
    {
        var result = await RunAsync(One(new(E2eExpectKind.Denied)), status);
        result.Outcome.Should().Be(E2eOutcome.Passed);
        result.Steps[0].Detail.Should().StartWith($"Nektet som forventet ({(int)status})");
    }

    [Fact]
    public async Task An_expected_refusal_that_answers_200_is_Feilet_with_expected_and_actual_not_Blokkert()
    {
        var result = await RunAsync(One(new(E2eExpectKind.Denied)), HttpStatusCode.OK);
        result.Outcome.Should().Be(E2eOutcome.Failed);
        result.Steps[0].Detail.Should().StartWith("Forventet 403 eller 404, fikk 200");
    }

    [Fact]
    public async Task An_unexpected_403_stays_Blokkert_and_a_401_with_an_expectation_too()
    {
        (await RunAsync(One(null, [new(E2eCheckKind.Status)]), HttpStatusCode.Forbidden)).Cause.Should().Be(E2eBlockCause.Role);
        (await RunAsync(One(new(E2eExpectKind.Denied)), HttpStatusCode.Unauthorized)).Cause.Should().Be(E2eBlockCause.SignIn);
        (await RunAsync(One(new(E2eExpectKind.Denied)), HttpStatusCode.ServiceUnavailable)).Cause.Should().Be(E2eBlockCause.QaUnreachable);
    }

    [Fact]
    public async Task A_negative_lookup_passes_on_404_or_an_empty_answer_and_fails_on_a_server_error()
    {
        var expect = new E2eExpect(E2eExpectKind.NotFoundOrEmpty);
        var empty = new List<E2eCheck> { new(E2eCheckKind.CountEquals, "data.searchBarn.results", "0", "ingen treff") };
        (await RunAsync(One(expect, empty), HttpStatusCode.NotFound)).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(expect, empty), HttpStatusCode.OK, """{"data":{"searchBarn":{"results":[]}}}""")).Outcome.Should().Be(E2eOutcome.Passed);
        var hit = await RunAsync(One(expect, empty), HttpStatusCode.OK, """{"data":{"searchBarn":{"results":[{"birkId":"x"}]}}}""");
        hit.Outcome.Should().Be(E2eOutcome.Failed);
        var crash = await RunAsync(One(expect, empty), HttpStatusCode.InternalServerError);
        crash.Outcome.Should().Be(E2eOutcome.Failed);
        crash.Steps[0].Detail.Should().Contain("fikk 500").And.Contain("aldri gi serverfeil");
    }

    /// <summary>2026-12-14 (Testflyt, «ikke 5xx»): every answer below 500 passes, a server error fails; 401 and gateway errors stay Blokkert.</summary>
    [Fact]
    public async Task Not_a_server_error_passes_below_500_and_fails_on_500_with_401_and_gateway_errors_still_Blokkert()
    {
        var expect = new E2eExpect(E2eExpectKind.NotServerError);
        var none = new List<E2eCheck>();
        (await RunAsync(One(expect, none), HttpStatusCode.Forbidden)).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(expect, none), HttpStatusCode.NotFound)).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(expect, none), HttpStatusCode.BadRequest)).Outcome.Should().Be(E2eOutcome.Passed);
        var crash = await RunAsync(One(expect, none), HttpStatusCode.InternalServerError);
        crash.Outcome.Should().Be(E2eOutcome.Failed);
        crash.Steps[0].Detail.Should().StartWith("Forventet ikke 5xx, fikk 500");
        (await RunAsync(One(expect, none), HttpStatusCode.Unauthorized)).Cause.Should().Be(E2eBlockCause.SignIn);
        (await RunAsync(One(expect, none), HttpStatusCode.GatewayTimeout)).Cause.Should().Be(E2eBlockCause.QaUnreachable);
        // On a 2xx the step's checks still decide.
        var absent = new List<E2eCheck> { new(E2eCheckKind.Absent, "data.barn.kommuneNr") };
        (await RunAsync(One(expect, absent), HttpStatusCode.OK, """{"data":{"barn":{"birkId":"x"}}}""")).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(expect, absent), HttpStatusCode.OK, """{"data":{"barn":{"kommuneNr":"0301"}}}""")).Outcome.Should().Be(E2eOutcome.Failed);
    }

    /// <summary>2026-12-14 (Testflyt, «felt fraværende»): absent or null passes; a masked value is still there and fails; the value is never printed.</summary>
    [Fact]
    public async Task An_absent_field_check_passes_only_when_the_field_is_not_there_and_never_prints_the_value()
    {
        var absent = new List<E2eCheck> { new(E2eCheckKind.NoGraphQlErrors), new(E2eCheckKind.Absent, "data.barn.kommuneNr") };
        (await RunAsync(One(null, absent), HttpStatusCode.OK, """{"data":{"barn":{"birkId":"x"}}}""")).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(null, absent), HttpStatusCode.OK, """{"data":{"barn":{"birkId":"x","kommuneNr":null}}}""")).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(null, absent), HttpStatusCode.OK, """{"data":{"barn":{"birkId":"x","kommuneNr":"****"}}}""")).Outcome.Should().Be(E2eOutcome.Failed);
        var output = new List<string>();
        var shown = await RunAsync(One(null, absent), HttpStatusCode.OK, "{\"data\":{\"barn\":{\"kommuneNr\":\"" + Protected + "\"}}}", output: output);
        shown.Outcome.Should().Be(E2eOutcome.Failed);
        shown.Steps[0].Detail.Should().Contain("feltet finnes").And.NotContain(Protected);
        string.Join("\n", output).Should().NotContain(Protected);
        new E2eCheck(E2eCheckKind.Absent, "data.barn.kommuneNr").Describe().Should().Be("data.barn.kommuneNr er fraværende");
    }

    [Fact]
    public async Task A_Kode_6_7_read_passes_when_denied_or_the_field_is_absent_or_masked_and_never_prints_the_value()
    {
        var expect = new E2eExpect(E2eExpectKind.HiddenOrDenied);
        (await RunAsync(One(expect), HttpStatusCode.Forbidden)).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(expect), HttpStatusCode.OK, """{"data":{"barn":{"birkId":"x","kommuneNr":null}}}""")).Outcome.Should().Be(E2eOutcome.Passed);
        (await RunAsync(One(expect), HttpStatusCode.OK, """{"data":{"barn":{"birkId":"x","kommuneNr":"****"}}}""")).Outcome.Should().Be(E2eOutcome.Passed);

        var output = new List<string>();
        var shown = await RunAsync(One(expect), HttpStatusCode.OK, "{\"data\":{\"barn\":{\"birkId\":\"x\",\"kommuneNr\":\"" + Protected + "\"}}}", output: output);
        shown.Outcome.Should().Be(E2eOutcome.Failed);
        shown.Steps[0].Detail.Should().Contain("feltet er synlig");
        (shown.Message + string.Join("\n", output) + shown.Steps[0].Detail).Should().NotContain(Protected, "a protected value is reported only as present/absent");
    }

    [Fact]
    public async Task A_step_as_a_named_identity_uses_its_own_sign_in_and_is_Blokkert_with_the_variable_when_it_is_missing()
    {
        var missing = await RunAsync(One(new(E2eExpectKind.HiddenOrDenied), identity: "testbruker-begrenset"), HttpStatusCode.Forbidden);
        missing.Outcome.Should().Be(E2eOutcome.Blocked);
        missing.Cause.Should().Be(E2eBlockCause.SignIn);
        missing.Message.Should().Contain("E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET");

        var named = new CountingTokens();
        var ok = await RunAsync(One(new(E2eExpectKind.HiddenOrDenied), identity: "testbruker-begrenset"), HttpStatusCode.Forbidden,
            identities: new Dictionary<string, IE2eTokenSource> { ["testbruker-begrenset"] = named });
        ok.Outcome.Should().Be(E2eOutcome.Passed);
        named.Calls.Should().Be(1);
        (await RunAsync(One(null, [new(E2eCheckKind.Status)], identity: "testbruker01"), HttpStatusCode.OK)).Outcome.Should().Be(E2eOutcome.Passed, "the primary name uses the test account");
    }

    [Theory]
    [InlineData("testbruker-begrenset", "E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET")]
    [InlineData("leser2", "E2E_TEST_PASSWORD_LESER2")]
    public void Each_identity_has_its_own_password_variable(string name, string variable)
    {
        E2eIdentities.IsValidName(name).Should().BeTrue();
        E2eIdentities.PasswordVariable(name).Should().Be(variable);
        E2eIdentities.IsValidName("Ugyldig Navn").Should().BeFalse();
    }

    [Fact]
    public void An_expectation_and_an_identity_do_not_change_a_flow_without_them()
    {
        var plain = One(null, [new(E2eCheckKind.Status)]);
        System.Text.Json.JsonSerializer.Serialize(plain).Should().NotContain("\"Expect\"").And.NotContain("\"Identity\"");
    }

    private sealed class CountingTokens : IE2eTokenSource
    {
        public int Calls { get; private set; }
        public Task<E2eToken> GetAsync(string apiArea, CancellationToken ct) { Calls++; return Task.FromResult(new E2eToken("header.eyJwcmVmZXJyZWRfdXNlcm5hbWUiOiJiQGV4YW1wbGUubm8ifQ.sig")); }
    }
}
