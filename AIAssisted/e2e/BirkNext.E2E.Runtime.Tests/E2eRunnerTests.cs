using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Runtime.Tests;

/// <summary>A stand-in for QA: answers by GraphQL operation name; records every request. Never a real environment.</summary>
internal sealed class StandInQa(Func<HttpRequestMessage, string?, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string? Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Calls.Add((request, body));
        return answer(request, body);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static string? Operation(string? body) => body is null ? null : JsonNode.Parse(body)?["operationName"]?.GetValue<string>();
}

internal sealed class FixedTokens(string? token = "header.eyJwcmVmZXJyZWRfdXNlcm5hbWUiOiJ0ZXN0YnJ1a2VyMDFAZXhhbXBsZS5ubyJ9.sig") : IE2eTokenSource
{
    public List<string> Areas { get; } = [];
    public Task<E2eToken> GetAsync(string apiArea, CancellationToken ct)
    {
        Areas.Add(apiArea);
        return Task.FromResult(token is null ? E2eToken.Blocked(E2eBlockCause.SignIn, "Entra ba om MFA.") : new E2eToken(token));
    }
}

internal static class Flows
{
    public const string Account = "testbruker01@example.no";
    public static readonly E2eTarget Qa = new("QA", "QA", "https://m2lb-qa.example.no", "https://m2lb-qa.example.no", Account);
    public static readonly Dictionary<string, E2eInputValue> Inputs = new() { ["child.birkId"] = new("B022-0059", "Test Data qa-testbarn › anand-ordinaert › birkId") };

    public static E2eFlow Child(E2eClassification classification = E2eClassification.ReadOnly, string secondDocument = "query GetBarn($barnId: UUID!) { barn: getBarn(barnRegistreringId: $barnId) { birkId barnRegistreringId } }") => new(
        "hl-e2e:test", "Test", "Testflyt", "Hovedsaksbehandler", classification,
        [new("child.birkId", "Barnets BirkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}")],
        [
            new(1, "Finn barnet", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "SearchBarn",
                "query SearchBarn($criteria: BarnSearchCriteriaInput!) { searchBarn(criteria: $criteria) { results { barnRegistreringId birkId } } }",
                """{"criteria":{"birkId":"{input:child.birkId}"}}""",
                [new("barnId", "data.searchBarn.results[0].barnRegistreringId")],
                [new(E2eCheckKind.Status), new(E2eCheckKind.NoGraphQlErrors), new(E2eCheckKind.CountEquals, "data.searchBarn.results", "1")], "Manual"),
            new(2, "Hent barnet", "/api/person", E2eStepKind.GraphQl, "POST", "/api/person/graphql", "GetBarn", secondDocument,
                """{"barnId":"{var:barnId}"}""", [],
                [new(E2eCheckKind.Status), new(E2eCheckKind.NoGraphQlErrors), new(E2eCheckKind.EqualsValue, "data.barn.birkId", "{input:child.birkId}"),
                 new(E2eCheckKind.EqualsValue, "data.barn.barnRegistreringId", "{var:barnId}")], "Manual"),
            new(3, "Tjenester", "/api/tjeneste", E2eStepKind.GraphQl, "POST", "/api/tjeneste/graphql", "GetTjenesterForBarn",
                "query GetTjenesterForBarn($barnId: UUID!) { tjenesterForBarn(barnId: $barnId) { id } }", """{"barnId":"{var:barnId}"}""", [],
                [new(E2eCheckKind.Status), new(E2eCheckKind.NoGraphQlErrors), new(E2eCheckKind.IsArray, "data.tjenesterForBarn")], "Manual"),
        ]);

    public static HttpResponseMessage Happy(HttpRequestMessage request, string? body) => StandInQa.Operation(body) switch
    {
        "SearchBarn" => StandInQa.Json("""{"data":{"searchBarn":{"results":[{"barnRegistreringId":"11111111-2222-3333-4444-555555555555","birkId":"B022-0059"}]}}}"""),
        "GetBarn" => StandInQa.Json("""{"data":{"barn":{"birkId":"B022-0059","barnRegistreringId":"11111111-2222-3333-4444-555555555555"}}}"""),
        "GetTjenesterForBarn" => StandInQa.Json("""{"data":{"tjenesterForBarn":[]}}"""),
        _ => new HttpResponseMessage(HttpStatusCode.NotFound),
    };
}

public sealed class E2eRunnerTests
{
    private static (E2eRunner Runner, StandInQa Qa, List<string> Output) Runner(Func<HttpRequestMessage, string?, HttpResponseMessage> answer, E2eTarget? target = null, IE2eTokenSource? tokens = null)
    {
        var qa = new StandInQa(answer);
        var output = new List<string>();
        return (new E2eRunner(new HttpClient(qa), tokens ?? new FixedTokens(), target ?? Flows.Qa, Flows.Inputs, output.Add), qa, output);
    }

    [Fact]
    public async Task A_flow_whose_answers_satisfy_the_checks_passes_and_carries_the_captured_child_through_the_steps()
    {
        var (runner, qa, output) = Runner(Flows.Happy);

        var result = await runner.RunAsync(Flows.Child());

        result.Outcome.Should().Be(E2eOutcome.Passed);
        result.Steps.Select(s => s.Outcome).Should().Equal(E2eOutcome.Passed, E2eOutcome.Passed, E2eOutcome.Passed);
        JsonNode.Parse(qa.Calls[0].Body!)!["variables"]!["criteria"]!["birkId"]!.GetValue<string>().Should().Be("B022-0059", "the input comes from testdata/qa.json");
        JsonNode.Parse(qa.Calls[2].Body!)!["variables"]!["barnId"]!.GetValue<string>().Should().Be("11111111-2222-3333-4444-555555555555", "step 1 captured barnId");
        qa.Calls.Should().OnlyContain(c => c.Request.Headers.Authorization!.Scheme == "Bearer" && c.Request.Headers.Contains(E2eRunner.CorrelationHeader));
        qa.Calls[2].Request.RequestUri!.ToString().Should().Be("https://m2lb-qa.example.no/api/tjeneste/graphql");
        output.Where(l => l.StartsWith(E2eMarkers.StepPrefix)).Should().HaveCount(3);
        output.Should().NotContain(l => l.Contains("eyJ"), "a token never appears in the output");
        result.SkipReason.Should().BeNull();
    }

    [Fact]
    public async Task A_403_is_Blokkert_role_never_Feilet_and_the_later_steps_are_not_run()
    {
        var (runner, _, output) = Runner((r, b) => StandInQa.Operation(b) == "GetBarn" ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Flows.Happy(r, b));

        var result = await runner.RunAsync(Flows.Child());

        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.Cause.Should().Be(E2eBlockCause.Role);
        result.SkipReason.Should().StartWith("BLOKKERT[role] Steg 2 «Hent barnet»: QA svarte 403").And.Contain("Hovedsaksbehandler");
        result.FailureMessage.Should().BeNull("a blocked flow is never a failure");
        result.Steps.Select(s => s.Outcome).Should().Equal(E2eOutcome.Passed, E2eOutcome.Blocked, E2eOutcome.NotRun);
        output.Should().Contain(result.SkipReason!);
    }

    [Fact]
    public async Task A_GraphQL_not_authorized_error_is_Blokkert_role()
    {
        var (runner, _, _) = Runner((r, b) => StandInQa.Operation(b) == "SearchBarn"
            ? StandInQa.Json("""{"errors":[{"message":"The current user is not authorized to access this resource.","extensions":{"code":"AUTH_NOT_AUTHORIZED"}}]}""")
            : Flows.Happy(r, b));

        var result = await runner.RunAsync(Flows.Child());

        result.Cause.Should().Be(E2eBlockCause.Role);
        result.SkipReason.Should().StartWith("BLOKKERT[role]");
    }

    [Fact]
    public async Task A_401_is_Blokkert_sign_in()
    {
        var (runner, _, _) = Runner((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        (await runner.RunAsync(Flows.Child())).SkipReason.Should().StartWith("BLOKKERT[sign-in]");
    }

    [Fact]
    public async Task No_token_from_the_hidden_sign_in_is_Blokkert_sign_in_and_nothing_is_sent()
    {
        var (runner, qa, _) = Runner(Flows.Happy, tokens: new FixedTokens(null));

        var result = await runner.RunAsync(Flows.Child());

        result.SkipReason.Should().Be("BLOKKERT[sign-in] Steg 1 «Finn barnet»: Entra ba om MFA.");
        qa.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task QA_not_reachable_and_gateway_errors_are_Blokkert_qa_unreachable()
    {
        var (down, _, _) = Runner((_, _) => throw new HttpRequestException("no route", null, HttpStatusCode.ServiceUnavailable));
        (await down.RunAsync(Flows.Child())).SkipReason.Should().StartWith("BLOKKERT[qa-unreachable]");

        var (gateway, _, _) = Runner((_, _) => new HttpResponseMessage(HttpStatusCode.BadGateway));
        (await gateway.RunAsync(Flows.Child())).SkipReason.Should().StartWith("BLOKKERT[qa-unreachable] Steg 1 «Finn barnet»: QA svarte 502");
    }

    [Fact]
    public async Task A_wrong_answer_is_Feilet_and_names_the_step_and_the_check_never_the_payload()
    {
        var (runner, _, _) = Runner((r, b) => StandInQa.Operation(b) == "GetBarn"
            ? StandInQa.Json("""{"data":{"barn":{"birkId":"B999-0001","barnRegistreringId":"11111111-2222-3333-4444-555555555555"}}}""")
            : Flows.Happy(r, b));

        var result = await runner.RunAsync(Flows.Child());

        result.Outcome.Should().Be(E2eOutcome.Failed);
        result.FailureMessage.Should().StartWith("Steg 2 «Hent barnet»: Sjekken «data.barn.birkId er {input:child.birkId}» feilet: verdien er en annen enn forventet");
        result.FailureMessage.Should().NotContain("B999-0001", "a failure message never carries the response");
        result.Steps[2].Outcome.Should().Be(E2eOutcome.NotRun);
    }

    [Fact]
    public async Task More_than_one_hit_for_the_child_fails_the_exactly_one_check()
    {
        var (runner, _, _) = Runner((r, b) => StandInQa.Operation(b) == "SearchBarn"
            ? StandInQa.Json("""{"data":{"searchBarn":{"results":[{"barnRegistreringId":"a"},{"barnRegistreringId":"b"}]}}}""")
            : Flows.Happy(r, b));

        (await runner.RunAsync(Flows.Child())).FailureMessage.Should().Contain("data.searchBarn.results har 1 treff").And.Contain("2 treff");
    }

    [Fact]
    public async Task An_answer_that_differs_from_the_recording_but_satisfies_the_checks_passes()
    {
        var (runner, _, _) = Runner((r, b) => StandInQa.Operation(b) == "GetBarn"
            ? StandInQa.Json("""{"data":{"barn":{"birkId":"B022-0059","barnRegistreringId":"11111111-2222-3333-4444-555555555555","name":"Ny verdi","extra":[1,2,3]}}}""")
            : Flows.Happy(r, b));

        (await runner.RunAsync(Flows.Child())).Outcome.Should().Be(E2eOutcome.Passed);
    }

    [Theory]
    [InlineData("Production", "https://m2lb-qa.example.no")]
    [InlineData("QA", "https://m2lb-prod.example.no")]
    [InlineData("QA", "https://m2lb.prd.example.no")]
    [InlineData("QA", "https://live.example.no")]
    [InlineData("", "https://m2lb-qa.example.no")]
    [InlineData("Staging", "https://m2lb-qa.example.no")]
    [InlineData("RC", "https://m2lb-rc.example.no")]
    public async Task Production_or_an_unknown_target_is_blocked_before_anything_is_sent(string type, string url)
    {
        var (runner, qa, _) = Runner(Flows.Happy, target: new E2eTarget("X", type, url, url, Flows.Account));

        var result = await runner.RunAsync(Flows.Child());

        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.SkipReason.Should().StartWith("BLOKKERT[environment]");
        qa.Calls.Should().BeEmpty("production is never called");
    }

    [Fact]
    public async Task A_target_marked_as_production_is_blocked_even_with_a_QA_type()
    {
        var (runner, qa, _) = Runner(Flows.Happy, target: Flows.Qa with { IsProduction = true });
        (await runner.RunAsync(Flows.Child())).Cause.Should().Be(E2eBlockCause.Environment);
        qa.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_mutation_in_a_read_only_flow_is_never_sent()
    {
        var (runner, qa, _) = Runner(Flows.Happy);

        var result = await runner.RunAsync(Flows.Child(secondDocument: "mutation SlettBarn($barnId: UUID!) { slettBarn(barnId: $barnId) }"));

        result.Outcome.Should().Be(E2eOutcome.Failed);
        result.FailureMessage.Should().Contain("mutation");
        qa.Calls.Should().BeEmpty("the whole flow is refused before the first call");
    }

    [Fact]
    public async Task A_flow_that_changes_data_is_refused_in_the_proof_of_concept()
    {
        var (runner, qa, _) = Runner(Flows.Happy);
        (await runner.RunAsync(Flows.Child(E2eClassification.ChangesData))).FailureMessage.Should().Contain("Bare testflyter som leser");
        qa.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_missing_test_data_key_fails_and_names_the_key()
    {
        var qa = new StandInQa(Flows.Happy);
        var runner = new E2eRunner(new HttpClient(qa), new FixedTokens(), Flows.Qa, new Dictionary<string, E2eInputValue>());
        (await runner.RunAsync(Flows.Child())).FailureMessage.Should().Contain("«child.birkId»").And.Contain("testdata/qa.json");
    }

    [Fact]
    public async Task Other_peoples_email_addresses_are_masked_in_every_message()
    {
        var blocked = new E2eRunner(new HttpClient(new StandInQa(Flows.Happy)), new MaskingTokens(), Flows.Qa, Flows.Inputs);

        var result = await blocked.RunAsync(Flows.Child());

        result.SkipReason.Should().Contain("a different account (@example.org)").And.NotContain("ola@example.org").And.Contain(Flows.Account);
        result.SkipReason.Should().Contain("Bearer [token]").And.NotContain("eyJhbGciOi");
    }

    private sealed class MaskingTokens : IE2eTokenSource
    {
        public Task<E2eToken> GetAsync(string apiArea, CancellationToken ct) => Task.FromResult(E2eToken.Blocked(E2eBlockCause.SignIn,
            $"Entra viste ola@example.org og {Flows.Account}; Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.abc"));
    }
}

public sealed class E2eMarkerTests
{
    [Fact]
    public void A_step_line_round_trips_and_keeps_no_slash_or_separator()
    {
        var line = E2eMarkers.StepLine("hl-e2e:barneprofil", new E2eStepResult(3, "Tjenester", E2eOutcome.Failed, "a|b /api/x\nmore"));

        line.Should().Be("BIRKNEXT-STEP|hl-e2e:barneprofil|3|Feilet|a¦b ∕api∕x more");
        E2eMarkers.ParseStepLine("  " + line).Should().Be(("hl-e2e:barneprofil", 3, E2eOutcome.Failed, "a¦b ∕api∕x more"));
        E2eMarkers.ParseStepLine("something else").Should().BeNull();
    }

    [Theory]
    [InlineData("BLOKKERT[role] Mangler rollen.", E2eBlockCause.Role, "Mangler rollen.")]
    [InlineData("Skipped: BLOKKERT[sign-in] MFA.\nstack", E2eBlockCause.SignIn, "MFA.")]
    [InlineData("BLOKKERT[qa-unreachable] Nede.", E2eBlockCause.QaUnreachable, "Nede.")]
    public void A_blocked_marker_is_found_anywhere_in_a_text(string text, E2eBlockCause cause, string sentence) =>
        E2eMarkers.ParseBlocked(text).Should().Be((cause, sentence));

    [Theory]
    [InlineData("Skipped for another reason")]
    [InlineData("BLOKKERT[nonsense] x")]
    [InlineData(null)]
    public void A_skip_without_a_known_marker_is_not_blocked(string? text) => E2eMarkers.ParseBlocked(text).Should().BeNull();
}
