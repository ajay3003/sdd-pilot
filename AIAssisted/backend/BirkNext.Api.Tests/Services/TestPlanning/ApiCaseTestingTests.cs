using System.Text.Json;
using System.Text.Json.Nodes;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-06 API cases in testplans (shared/ApiCaseTesting.cs): the case's «Verktøy», the API case spec (REST call or GraphQL operation, changes,
/// expectations), the runner's pure helpers (apply changes, judge the answer) and the API Quality Review plan view. Also the seeded API plans:
/// every case that names an operation must be readable, so «Kjør» in API Quality Review works for every seeded case.
/// </summary>
public sealed class ApiCaseTestingTests
{
    private static TestCaseEdits Edits(string? tools = null, string? operation = null, string? changes = null, string? expect = null, List<string>? steps = null)
    {
        var values = new Dictionary<string, string>();
        void Add(string key, string? value) { if (value is not null) values[TechnicalCaseTemplates.Prefix + key] = value; }
        Add(CaseTools.Key, tools);
        Add(ApiCaseSpec.OperationKey, operation);
        Add(ApiCaseSpec.ChangesKey, changes);
        Add(ApiCaseSpec.ExpectKey, expect);
        return new TestCaseEdits { TemplateValues = values, Steps = steps };
    }

    // ── CaseTools ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Parse_uses_the_catalogue_spelling_keeps_unknown_names_and_drops_duplicates()
    {
        CaseTools.Parse("api quality review, Eget verktøy; MANUELL\nendpoint discovery; Manuell").Should()
            .Equal(CaseTools.ApiQualityReview, "Eget verktøy", CaseTools.Manual, CaseTools.EndpointDiscovery);
        CaseTools.Parse(null).Should().BeEmpty();
        CaseTools.Parse(" ; ,, ").Should().BeEmpty();
    }

    [Fact]
    public void Explicit_reads_tech_tools_and_written_tools_win_over_derived_ones()
    {
        var edits = Edits(tools: "Manuell", operation: "GraphQL getBarn");
        CaseTools.Explicit(edits).Should().Equal(CaseTools.Manual);
        CaseTools.Effective(edits).Should().Equal([CaseTools.Manual], "written tools win even when the case names a call");
        CaseTools.Uses(edits, CaseTools.ApiQualityReview).Should().BeFalse();
    }

    [Fact]
    public void Effective_derives_API_Quality_Review_and_Endpoint_Discovery_from_a_named_call()
    {
        CaseTools.Effective(Edits(operation: "GraphQL getBarn")).Should().Equal(CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery);
        CaseTools.Effective(Edits(operation: "GET /api/autorisasjon/users/{id}/barn")).Should().Equal(CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery);
    }

    [Theory]
    [InlineData("Åpne «API calls» i Endpoint Discovery og velg kallet.")]
    [InlineData("Bruk Compare calls for de to brukerne.")]
    [InlineData("Velg «Resend with changes» og endre birkId.")]
    [InlineData("Se at kallet står under Seen in real use.")]
    public void Effective_derives_API_Quality_Review_from_steps_that_use_real_calls(string step)
    {
        CaseTools.Effective(Edits(), [step]).Should().Equal(CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery);
        CaseTools.Effective(Edits(steps: ["Logg inn.", step])).Should().Equal([CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery], "the edits' own steps are read too");
        CaseTools.Uses(Edits(), CaseTools.EndpointDiscovery, [step]).Should().BeTrue();
    }

    [Fact]
    public void Effective_is_empty_for_a_plain_manual_case_and_an_unreadable_operation()
    {
        CaseTools.Effective(Edits(), ["Logg inn i M2LB.", "Søk etter barnet."]).Should().BeEmpty();
        CaseTools.Effective(Edits(operation: "123 not a call")).Should().BeEmpty();
        CaseTools.MentionsRealCalls("API calls without the quotes").Should().BeFalse("only «API calls» in guillemets names the view");
    }

    // ── ApiCaseSpec.Parse ──────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("GraphQL getBarn")]
    [InlineData("query getBarn")]
    [InlineData("getBarn")]
    [InlineData("  «GraphQL getBarn»  ")]
    [InlineData("GraphQL query getBarn(id: $id)")]
    public void Parse_reads_a_GraphQL_operation_by_name(string operation)
    {
        var spec = ApiCaseSpec.Parse(operation, null, null)!;
        spec.Should().NotBeNull();
        spec.Kind.Should().Be(ApiCallKind.GraphQl);
        spec.Operation.Should().Be("getBarn");
        spec.Method.Should().Be("POST");
        spec.Path.Should().BeNull();
        spec.ReadOnly.Should().BeTrue();
        spec.Display.Should().Be("GraphQL getBarn");
        spec.Changes.Should().BeEmpty();
        spec.Expectations.Should().BeEmpty();
    }

    [Fact]
    public void Parse_reads_a_GraphQL_operation_with_its_endpoint_path()
    {
        var spec = ApiCaseSpec.Parse("POST /api/person/graphql getBarn", null, null)!;
        spec.Kind.Should().Be(ApiCallKind.GraphQl);
        (spec.Method, spec.Path, spec.Operation).Should().Be(("POST", "/api/person/graphql", "getBarn"));
        spec.Display.Should().Be("GraphQL getBarn (/api/person/graphql)");
        ApiCaseSpec.Parse("POST /api/person/graphql?x=1 query getBarn", null, null)!.Path.Should().Be("/api/person/graphql");
    }

    [Fact]
    public void Parse_reads_a_REST_call()
    {
        var spec = ApiCaseSpec.Parse("GET /api/autorisasjon/users/{id}/barn", null, null)!;
        spec.Kind.Should().Be(ApiCallKind.Rest);
        (spec.Method, spec.Path, spec.Operation).Should().Be(("GET", "/api/autorisasjon/users/{id}/barn", (string?)null));
        spec.ReadOnly.Should().BeTrue();
        spec.Display.Should().Be("GET /api/autorisasjon/users/{id}/barn");

        var lower = ApiCaseSpec.Parse("get /api/x?page=2", null, null)!;
        (lower.Kind, lower.Method, lower.Path).Should().Be((ApiCallKind.Rest, "GET", "/api/x"), "the method is upper-cased and the query string dropped");
        ApiCaseSpec.Parse("HEAD /api/x", null, null)!.ReadOnly.Should().BeTrue();
    }

    [Theory]
    [InlineData("POST /api/person")]
    [InlineData("PUT /api/x/{id}")]
    [InlineData("PATCH /api/x")]
    [InlineData("DELETE /api/x/{id}")]
    public void A_REST_write_is_readable_but_not_read_only(string operation)
    {
        var spec = ApiCaseSpec.Parse(operation, null, null)!;
        spec.Kind.Should().Be(ApiCallKind.Rest);
        spec.ReadOnly.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("«»")]
    [InlineData("GraphQL")]
    [InlineData("query")]
    [InlineData("123abc")]
    [InlineData("/api/x")]
    [InlineData("POST /api/person/graphql")]
    [InlineData("GraphQL (getBarn)")]
    public void Parse_returns_null_for_an_unreadable_operation(string? operation) =>
        ApiCaseSpec.Parse(operation, "a = 1", "status: 200").Should().BeNull();

    [Fact]
    public void ParseChanges_reads_name_value_pairs_separated_by_semicolons_or_lines()
    {
        ApiCaseSpec.ParseChanges("criteria.birkId = 5-; {id} = abc\nfilter = a=b ;  bad line ; = no name ;first=10").Should().Equal(
            new ApiCaseChange("criteria.birkId", "5-"), new ApiCaseChange("{id}", "abc"), new ApiCaseChange("filter", "a=b"), new ApiCaseChange("first", "10"));
        ApiCaseSpec.ParseChanges(null).Should().BeEmpty();
        ApiCaseSpec.ParseChanges("birkId → = B014").Should().Equal(new ApiCaseChange("birkId", "B014"));
    }

    [Fact]
    public void ParseExpectations_reads_Norwegian_and_English_keys_and_bare_text_as_contains()
    {
        ApiCaseSpec.ParseExpectations(
            "status: 200; http: 2xx; inneholder: B999-9607; contains: «Ola»; inneholder ikke: B999-9606; not contains: X1; does not contain: X2; ikke: X3;" +
            " feil: not authorized; error: E1; graphql-feil: E2; ingen feil; No Errors; no error; bare tekst\nukjent: verdi; inneholder:   ").Should().Equal(
            new ApiCaseExpectation(ApiExpectationKind.Status, "200"),
            new ApiCaseExpectation(ApiExpectationKind.Status, "2xx"),
            new ApiCaseExpectation(ApiExpectationKind.Contains, "B999-9607"),
            new ApiCaseExpectation(ApiExpectationKind.Contains, "Ola"),
            new ApiCaseExpectation(ApiExpectationKind.NotContains, "B999-9606"),
            new ApiCaseExpectation(ApiExpectationKind.NotContains, "X1"),
            new ApiCaseExpectation(ApiExpectationKind.NotContains, "X2"),
            new ApiCaseExpectation(ApiExpectationKind.NotContains, "X3"),
            new ApiCaseExpectation(ApiExpectationKind.GraphQlError, "not authorized"),
            new ApiCaseExpectation(ApiExpectationKind.GraphQlError, "E1"),
            new ApiCaseExpectation(ApiExpectationKind.GraphQlError, "E2"),
            new ApiCaseExpectation(ApiExpectationKind.NoGraphQlError, ""),
            new ApiCaseExpectation(ApiExpectationKind.NoGraphQlError, ""),
            new ApiCaseExpectation(ApiExpectationKind.NoGraphQlError, ""),
            new ApiCaseExpectation(ApiExpectationKind.Contains, "bare tekst"),
            new ApiCaseExpectation(ApiExpectationKind.Contains, "ukjent: verdi"));
        ApiCaseSpec.ParseExpectations(null).Should().BeEmpty();
    }

    [Fact]
    public void Parse_carries_changes_and_expectations()
    {
        var spec = ApiCaseSpec.Parse("GraphQL searchBarn", "criteria.birkId = 5-", "feil: at least 2 letters or digits")!;
        spec.Changes.Should().Equal(new ApiCaseChange("criteria.birkId", "5-"));
        spec.Expectations.Should().Equal(new ApiCaseExpectation(ApiExpectationKind.GraphQlError, "at least 2 letters or digits"));
    }

    [Fact]
    public void From_reads_the_three_technical_template_values()
    {
        var spec = ApiCaseSpec.From(Edits(operation: "GET /api/x/{id}", changes: "{id} = 7", expect: "status: 404"))!;
        (spec.Kind, spec.Method, spec.Path).Should().Be((ApiCallKind.Rest, "GET", "/api/x/{id}"));
        spec.Changes.Should().ContainSingle().Which.Should().Be(new ApiCaseChange("{id}", "7"));
        spec.Expectations.Should().ContainSingle().Which.Should().Be(new ApiCaseExpectation(ApiExpectationKind.Status, "404"));
        ApiCaseSpec.From(Edits()).Should().BeNull();
    }

    // ── Matches / PathMatches ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_GraphQL_spec_matches_by_operation_name_and_optionally_by_path()
    {
        var byName = ApiCaseSpec.Parse("GraphQL getBarn", null, null)!;
        byName.Matches("POST", "/api/person/graphql", "GETBARN").Should().BeTrue("operation names compare case-insensitively");
        byName.Matches("POST", "/anything/graphql", "getBarn").Should().BeTrue("without a path any endpoint matches");
        byName.Matches("POST", "/api/person/graphql", "searchBarn").Should().BeFalse();
        byName.Matches("POST", "/api/person/graphql", null).Should().BeFalse();

        var withPath = ApiCaseSpec.Parse("POST /api/person/graphql getBarn", null, null)!;
        withPath.Matches("POST", "/api/person/graphql", "getBarn").Should().BeTrue();
        withPath.Matches("POST", "/api/skole/graphql", "getBarn").Should().BeFalse();
    }

    [Fact]
    public void A_REST_spec_matches_by_method_and_path_template()
    {
        var spec = ApiCaseSpec.Parse("GET /api/autorisasjon/users/{id}/barn", null, null)!;
        spec.Matches("get", "/api/autorisasjon/users/aaaa-1/barn", null).Should().BeTrue();
        spec.Matches("GET", "/API/Autorisasjon/users/aaaa-1/barn?x=1", null).Should().BeTrue();
        spec.Matches("POST", "/api/autorisasjon/users/aaaa-1/barn", null).Should().BeFalse("the method must match");
        spec.Matches("GET", "/api/autorisasjon/users/aaaa-1", null).Should().BeFalse();
    }

    [Theory]
    [InlineData("/api/users/{id}/barn", "/api/users/123/barn", true)]
    [InlineData("/api/users/{id}/barn", "api/users/123/barn/", true)]
    [InlineData("/api/users/{id}/barn", "/api/users/123/barn?q=1", true)]
    [InlineData("/api/users/{id}/barn", "/api/users/123", false)]
    [InlineData("/api/users/{id}/barn", "/api/users/123/barn/extra", false)]
    [InlineData("/api/users/{id}/barn", "/api/people/123/barn", false)]
    [InlineData("/api/{a}/{b}", "/api/x/y", true)]
    [InlineData("/api/skole navn", "/api/skole%20navn", true)]
    [InlineData("/", "/", true)]
    public void PathMatches_treats_braced_segments_as_one_any_segment(string template, string path, bool expected) =>
        ApiCaseSpec.PathMatches(template, path).Should().Be(expected);

    // ── ApiCaseRunner.ApplyRest ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ApplyRest_replaces_the_named_path_parameter_and_keeps_the_query()
    {
        var url = ApiCaseRunner.ApplyRest("https://api.dev.example.no/api/autorisasjon/users/aaaa9600/barn?x=1", "/api/autorisasjon/users/{id}/barn",
            [new("{id}", "bbbb9600-0b67-4b0b-8b0b-5b5b5b5b960b")]);
        url.Should().Be("https://api.dev.example.no/api/autorisasjon/users/bbbb9600-0b67-4b0b-8b0b-5b5b5b5b960b/barn?x=1");
        ApiCaseRunner.ApplyRest("https://h.example.no/api/users/1/barn", "/api/users/{id}/barn", [new("id", "2")])
            .Should().Be("https://h.example.no/api/users/2/barn", "the braces are optional on the change");
    }

    [Fact]
    public void ApplyRest_sets_other_names_as_query_parameters()
    {
        var url = new Uri(ApiCaseRunner.ApplyRest("https://h.example.no/api/barn?page=1&size=10", "/api/barn", [new("page", "2"), new("?filter", "B999")]));
        url.AbsolutePath.Should().Be("/api/barn");
        var query = System.Web.HttpUtility.ParseQueryString(url.Query);
        query["page"].Should().Be("2");
        query["size"].Should().Be("10");
        query["filter"].Should().Be("B999");
        query.Count.Should().Be(3);
    }

    [Fact]
    public void ApplyRest_escapes_a_path_value_so_it_stays_one_segment()
    {
        var url = new Uri(ApiCaseRunner.ApplyRest("https://h.example.no/api/users/1/barn", "/api/users/{id}/barn", [new("{id}", "a/b")]));
        url.AbsolutePath.Should().Be("/api/users/a%2Fb/barn");
        url.Segments.Should().HaveCount(5);
    }

    [Fact]
    public void ApplyRest_throws_for_an_unreadable_url() =>
        FluentActions.Invoking(() => ApiCaseRunner.ApplyRest("not a url", "/api/x", [])).Should().Throw<UriFormatException>();

    // ── ApiCaseRunner.ApplyVariables / Literal ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ApplyVariables_sets_nested_paths_and_keeps_the_other_variables()
    {
        var json = ApiCaseRunner.ApplyVariables("""{"criteria":{"birkId":"B014","navn":"Ola"},"first":10}""",
            [new("criteria.birkId", "5-"), new("first", "20"), new("paging.after", "abc")]);
        var root = JsonNode.Parse(json)!;
        root["criteria"]!["birkId"]!.GetValue<string>().Should().Be("5-");
        root["criteria"]!["navn"]!.GetValue<string>().Should().Be("Ola");
        root["first"]!.GetValue<int>().Should().Be(20, "a number is used as a JSON number");
        root["paging"]!["after"]!.GetValue<string>().Should().Be("abc", "missing objects are created");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ApplyVariables_starts_from_an_empty_object_without_variables(string? variables) =>
        ApiCaseRunner.ApplyVariables(variables, [new("criteria.birkId", "5-")]).Should().Be("""{"criteria":{"birkId":"5-"}}""");

    [Fact]
    public void ApplyVariables_replaces_a_non_object_on_the_path()
    {
        ApiCaseRunner.ApplyVariables("""{"criteria":"text"}""", [new("criteria.birkId", "x")]).Should().Be("""{"criteria":{"birkId":"x"}}""");
        ApiCaseRunner.ApplyVariables("""{"a":1}""", [new(" . ", "x")]).Should().Be("""{"a":1}""", "a target without names is skipped");
    }

    [Fact]
    public void ApplyVariables_uses_JSON_literals_as_JSON_and_anything_else_as_text()
    {
        var root = JsonNode.Parse(ApiCaseRunner.ApplyVariables(null, [
            new("number", "42"), new("decimal", "1.5"), new("yes", "true"), new("no", "false"), new("nothing", "null"), new("quoted", "\"123\""),
            new("obj", """{"a":1}"""), new("arr", "[1,2]"), new("text", "B999-96"), new("guillemets", "«Ola Nordmann»"), new("broken", "{oops"),
            new("leadingZero", "-0001"), new("trailingSign", "5-")]))!.AsObject();
        root["number"]!.GetValueKind().Should().Be(JsonValueKind.Number);
        root["decimal"]!.GetValue<double>().Should().Be(1.5);
        root["yes"]!.GetValueKind().Should().Be(JsonValueKind.True);
        root["no"]!.GetValueKind().Should().Be(JsonValueKind.False);
        root.ContainsKey("nothing").Should().BeTrue();
        root["nothing"].Should().BeNull("«null» is the JSON null");
        root["quoted"]!.GetValue<string>().Should().Be("123", "quoted text is a JSON string");
        root["obj"]!["a"]!.GetValue<int>().Should().Be(1);
        root["arr"]!.AsArray().Should().HaveCount(2);
        root["text"]!.GetValue<string>().Should().Be("B999-96");
        root["guillemets"]!.GetValue<string>().Should().Be("Ola Nordmann");
        root["broken"]!.GetValue<string>().Should().Be("{oops", "invalid JSON falls back to text");
        root["leadingZero"]!.GetValue<string>().Should().Be("-0001", "a number JSON cannot hold (leading zero) stays text, as BirkId fragments are");
        root["trailingSign"]!.GetValue<string>().Should().Be("5-");
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("5")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    [InlineData("{broken")]
    public void ApplyVariables_throws_JsonException_for_variables_that_are_not_a_JSON_object(string variables) =>
        FluentActions.Invoking(() => ApiCaseRunner.ApplyVariables(variables, [new("a", "1")])).Should().Throw<JsonException>();

    // ── ApiCaseRunner.Evaluate / Outcome ───────────────────────────────────────────────────────────────────────────────

    private static ApiCaseCheck One(ApiExpectationKind kind, string value, int status = 200, string? body = "{}", bool values = true, params string[] errors) =>
        ApiCaseRunner.Evaluate([new(kind, value)], status, body, values, errors).Should().ContainSingle().Which;

    [Theory]
    [InlineData("200", 200, true)]
    [InlineData("200", 403, false)]
    [InlineData("2xx", 204, true)]
    [InlineData("2XX", 299, true)]
    [InlineData("2xx", 302, false)]
    [InlineData("4xx", 404, true)]
    [InlineData("4xx", 500, false)]
    [InlineData("ok", 200, false)]
    [InlineData("2x", 200, false)]
    public void Status_expectation_compares_the_exact_code_or_its_class(string expected, int status, bool passed)
    {
        var check = One(ApiExpectationKind.Status, expected, status);
        check.Passed.Should().Be(passed);
        check.Label.Should().Be($"Status {expected}");
        check.Detail.Should().Contain($"HTTP {status}");
    }

    [Fact]
    public void Contains_and_not_contains_read_the_body_case_insensitively()
    {
        One(ApiExpectationKind.Contains, "b999-9607", body: """{"birkId":"B999-9607"}""").Passed.Should().BeTrue();
        One(ApiExpectationKind.Contains, "B999-9606", body: """{"birkId":"B999-9607"}""").Passed.Should().BeFalse();
        One(ApiExpectationKind.NotContains, "B999-9606", body: """{"birkId":"B999-9607"}""").Passed.Should().BeTrue();
        var leaked = One(ApiExpectationKind.NotContains, "B999-9607", body: """{"birkId":"B999-9607"}""");
        leaked.Passed.Should().BeFalse();
        leaked.Label.Should().Be("Does not contain «B999-9607»");
    }

    [Fact]
    public void Contains_without_the_answer_values_is_not_assessed_never_passed()
    {
        foreach (var kind in new[] { ApiExpectationKind.Contains, ApiExpectationKind.NotContains })
        {
            var hidden = One(kind, "B999-9606", body: """{"birkId":"string"}""", values: false);
            hidden.Passed.Should().BeNull(kind.ToString());
            hidden.Detail.Should().StartWith("Not assessed");
            One(kind, "B999-9606", body: null, values: true).Passed.Should().BeNull("no body is not an empty body");
        }
    }

    [Fact]
    public void GraphQL_error_expectations_read_the_error_messages()
    {
        One(ApiExpectationKind.GraphQlError, "not authorized", errors: ["The current user is NOT AUTHORIZED to access this resource."]).Passed.Should().BeTrue();
        One(ApiExpectationKind.GraphQlError, "not authorized", errors: ["Something else"]).Passed.Should().BeFalse();
        var none = One(ApiExpectationKind.GraphQlError, "not authorized");
        none.Passed.Should().BeFalse();
        none.Detail.Should().Be("The answer has no GraphQL error.");

        One(ApiExpectationKind.NoGraphQlError, "").Passed.Should().BeTrue();
        var failed = One(ApiExpectationKind.NoGraphQlError, "", errors: ["E1", "E2"]);
        failed.Passed.Should().BeFalse();
        failed.Detail.Should().Contain("E1 | E2");
    }

    [Fact]
    public void Evaluate_returns_one_check_per_expectation_in_order()
    {
        var checks = ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("status: 200; ingen feil; inneholder: Ola"), 200, "Ola", true, []);
        checks.Select(c => c.Label).Should().Equal("Status 200", "No GraphQL error", "Contains «Ola»");
        checks.Should().OnlyContain(c => c.Passed == true);
        ApiCaseRunner.Evaluate([], 200, "x", true, []).Should().BeEmpty();
    }

    [Fact]
    public void Outcome_failed_wins_then_not_assessed_then_passed()
    {
        ApiCaseCheck C(bool? passed) => new("c", passed, "");
        ApiCaseRunner.Outcome([]).Should().Be(ApiCaseOutcome.NotAssessed, "a case with no expectation is never Passed");
        ApiCaseRunner.Outcome([C(true), C(true)]).Should().Be(ApiCaseOutcome.Passed);
        ApiCaseRunner.Outcome([C(true), C(null)]).Should().Be(ApiCaseOutcome.NotAssessed);
        ApiCaseRunner.Outcome([C(null), C(false), C(true)]).Should().Be(ApiCaseOutcome.Failed);
    }

    // ── ApiTestPlans.View ──────────────────────────────────────────────────────────────────────────────────────────────

    private static TestCaseDraft Case(string id, TestCaseEdits edits, params string[] generatedSteps) => new()
    {
        Source = new ScenarioReference { ScenarioId = id, Kind = ScenarioSourceKind.Manual },
        Generated = new TestCaseContent { Title = "Generated " + id, Steps = [.. generatedSteps] },
        Edits = edits,
    };

    [Fact]
    public void View_lists_only_the_API_Quality_Review_cases_with_their_fields()
    {
        var called = Case("c1", Edits(operation: "GET /api/x/{id}", changes: "{id} = 7", expect: "status: 200") with { });
        called = called with { Edits = called.Edits with { Title = "K-01 Hent x", TemplateValues = new(called.Edits.TemplateValues!) { [PermanentTestCase.StableIdKey] = "K-01" } } };
        var manual = Case("c2", Edits(tools: "Manuell", operation: "GraphQL getBarn"));
        var bySteps = Case("c3", Edits(), "Åpne «API calls».", "Velg kallet.");
        var plain = Case("c4", Edits(), "Logg inn.");
        var plan = new TestPlanDraft { Id = Guid.NewGuid(), PlanName = "API-plan", Cases = [called, manual, bySteps, plain] };

        var view = ApiTestPlans.View(plan)!;
        view.Should().NotBeNull();
        (view.PlanId, view.PlanName, view.CaseCount).Should().Be((plan.Id, "API-plan", 4));
        view.Cases.Select(c => c.CaseId).Should().Equal("c1", "c3");

        var rest = view.Cases[0];
        (rest.StableId, rest.Title, rest.Operation, rest.Changes, rest.Expect).Should().Be(("K-01", "K-01 Hent x", "GET /api/x/{id}", "{id} = 7", "status: 200"));
        (rest.Readable, rest.Display, rest.ReadOnly, rest.Kind, rest.Method, rest.Path, rest.OperationName).Should()
            .Be((true, "GET /api/x/{id}", true, ApiCallKind.Rest, "GET", "/api/x/{id}", (string?)null));
        rest.Tools.Should().Equal(CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery);

        var steps = view.Cases[1];
        (steps.StableId, steps.Title, steps.Readable, steps.ReadOnly, steps.Display, steps.Kind).Should()
            .Be(("", "Generated c3", false, false, (string?)null, (ApiCallKind?)null), "a case that only mentions real calls is listed but cannot be run");
    }

    [Fact]
    public void View_is_null_for_a_plan_without_API_cases()
    {
        ApiTestPlans.View(new TestPlanDraft { Id = Guid.NewGuid(), PlanName = "Manuell", Cases = [Case("c1", Edits(tools: "Manuell"), "Logg inn.")] }).Should().BeNull();
        ApiTestPlans.View(new TestPlanDraft { Id = Guid.NewGuid(), PlanName = "Tom" }).Should().BeNull();
    }

    // ── PermanentTestCase.Technical (seeding) ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Technical_values_are_seeded_with_the_tech_prefix_and_blank_values_are_skipped()
    {
        var edits = new PermanentTestCase
        {
            Id = "K-01", Title = "Hent x",
            Technical = new() { ["tools"] = "API Quality Review", [" operation "] = "  GET /api/x/{id}  ", ["api-changes"] = "  ", ["api-expect"] = "", [" "] = "ignored" },
        }.Edits(null);

        edits.TemplateValues.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            [PermanentTestCase.StableIdKey] = "K-01",
            ["tech.tools"] = "API Quality Review",
            ["tech.operation"] = "GET /api/x/{id}",
        });
        CaseTools.Explicit(edits).Should().Equal(CaseTools.ApiQualityReview);
        ApiCaseSpec.From(edits)!.Display.Should().Be("GET /api/x/{id}");
    }

    [Fact]
    public void A_case_without_technical_values_keeps_only_its_stable_id() =>
        new PermanentTestCase { Id = "MT-01", Title = "x" }.Edits(null).TemplateValues.Should()
            .BeEquivalentTo(new Dictionary<string, string> { [PermanentTestCase.StableIdKey] = "MT-01" });

    // ── Seeded API plans ───────────────────────────────────────────────────────────────────────────────────────────────

    private static PermanentTestPlanDefinition Seeded(string key) => PermanentTestPlans.All.Single(d => d.Key == key);

    private static TestCaseEdits SeededEdits(string key, string caseId) => Seeded(key).Cases.Single(c => c.Id == caseId).Edits(null);

    [Theory]
    [InlineData("m2lb-iterasjon-14")]
    [InlineData("m2lb-kode67-api-ende-til-ende")]
    [InlineData("m2lb-skolenaervaer-api-ende-til-ende")]
    public void Every_seeded_API_plan_has_API_Quality_Review_cases_and_every_named_operation_parses(string key)
    {
        var cases = Seeded(key).Cases.Select(c => (c.Id, Edits: c.Edits(null))).ToList();
        cases.Should().Contain(c => CaseTools.Uses(c.Edits, CaseTools.ApiQualityReview, null), key);
        foreach (var (id, edits) in cases.Where(c => !string.IsNullOrWhiteSpace(TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.OperationKey))))
        {
            var spec = ApiCaseSpec.From(edits);
            spec.Should().NotBeNull($"{key} {id}: «{TechnicalCaseTemplates.Value(edits, ApiCaseSpec.OperationKey)}» must be readable");
            CaseTools.Uses(edits, CaseTools.ApiQualityReview).Should().BeTrue($"{key} {id} names a call, so API Quality Review runs it");
            spec!.Expectations.Should().NotBeEmpty($"{key} {id} states the expected answer");
            edits.TemplateValues![PermanentTestCase.StableIdKey].Should().Be(id);
        }
    }

    [Fact]
    public void Seeded_K67_API_09_is_a_REST_GET_with_an_id_change()
    {
        var spec = ApiCaseSpec.From(SeededEdits("m2lb-kode67-api-ende-til-ende", "K67-API-09"))!;
        (spec.Kind, spec.Method, spec.Path, spec.ReadOnly).Should().Be((ApiCallKind.Rest, "GET", "/api/autorisasjon/v1/users/{id}/barn", true)); // the address the application calls (seen 2026-12-07)
        spec.Changes.Should().ContainSingle().Which.Target.Should().Be("{id}");
        spec.Expectations.Should().Contain(new ApiCaseExpectation(ApiExpectationKind.Status, "200"));
        spec.Changes[0].Value.Should().Be("{testdata:kode67-saksbehandlere/saksbehandler-b/brukerId}", "no hardcoded user id: the tester fills it in Test Data");
        var url = ApiCaseRunner.ApplyRest("https://m2lb.dev.example.no/api/autorisasjon/v1/users/user-a/barn", spec.Path!, [spec.Changes[0] with { Value = "user-b" }]);
        url.Should().Be("https://m2lb.dev.example.no/api/autorisasjon/v1/users/user-b/barn");
    }

    [Fact]
    public void Seeded_K67_API_07_is_the_assignGradertBarntilgang_mutation_not_a_REST_call()
    {
        var spec = ApiCaseSpec.From(SeededEdits("m2lb-kode67-api-ende-til-ende", "K67-API-07"))!;
        spec.Kind.Should().Be(ApiCallKind.GraphQl, "it is not resendable as a REST call");
        spec.Operation.Should().Be("assignGradertBarntilgang");
        spec.Matches("POST", "/api/person/graphql", "assignGradertBarntilgang").Should().BeTrue();
        CaseTools.Explicit(SeededEdits("m2lb-kode67-api-ende-til-ende", "K67-API-07")).Should().Contain(CaseTools.Manual, "the write is done by hand in the application");
    }

    [Fact]
    public void Seeded_I14_05_changes_criteria_birkId_to_5_minus_and_expects_a_GraphQL_error()
    {
        var spec = ApiCaseSpec.From(SeededEdits("m2lb-iterasjon-14", "I14-05"))!;
        (spec.Kind, spec.Operation).Should().Be((ApiCallKind.GraphQl, "searchBarn"));
        spec.Changes.Should().Equal(new ApiCaseChange("criteria.birkId", "5-"));
        spec.Expectations.Should().ContainSingle().Which.Kind.Should().Be(ApiExpectationKind.GraphQlError);
        JsonNode.Parse(ApiCaseRunner.ApplyVariables("""{"criteria":{"birkId":"B014-0053"}}""", spec.Changes))!["criteria"]!["birkId"]!.GetValue<string>().Should().Be("5-");
    }

    // ── 2026-12-09 US 52881: Test Data references in changes, JSON spacing in text checks, the seeded plan. ──

    [Fact]
    public void A_text_check_ignores_the_spacing_around_a_colon_in_the_pretty_printed_answer()
    {
        var body = "{\n  \"readable\": true,\n  \"expectedToReport\": false\n}";
        var checks = ApiCaseRunner.Evaluate([new(ApiExpectationKind.Contains, "\"expectedToReport\":false"), new(ApiExpectationKind.NotContains, "\"readable\":false")], 200, body, true, []);
        checks.Should().OnlyContain(c => c.Passed == true);
    }

    private static BirkNext.TestData.TestDataResourceContent Children(string? id) => new()
    {
        Kind = BirkNext.TestData.TestDataResourceKind.Dataset,
        Rows = [new("ut02", [new("barnRegistreringId", BirkNext.TestData.TestDataPrimitive.String, id, false)])],
    };

    [Fact]
    public void A_Test_Data_reference_in_the_changes_is_replaced_by_the_value_and_a_missing_one_is_said()
    {
        var changes = "barnRegistreringId = {testdata:us52881-barn/ut02/barnRegistreringId}; period = 2026-12";
        ApiCaseRunner.ResolveTestData(changes, a => a == "us52881-barn" ? Children("1b4e28ba-2fa1-11d2-883f-0016d3cca427") : null)
            .Should().Be(("barnRegistreringId = 1b4e28ba-2fa1-11d2-883f-0016d3cca427; period = 2026-12", (string?)null));
        ApiCaseRunner.ResolveTestData(changes, a => a == "us52881-barn" ? Children("") : null).Problem.Should().Contain("Fill in the child's BirkId").And.Contain("ut02");
        ApiCaseRunner.ResolveTestData(changes, _ => null).Problem.Should().Contain("does not exist");
        ApiCaseRunner.ResolveTestData(changes.Replace("ut02", "ut99"), _ => Children("x")).Problem.Should().Contain("no row «ut99»");
        ApiCaseRunner.ResolveTestData("id = 5", _ => null).Should().Be(("id = 5", (string?)null), "no reference = unchanged");
    }

    /// <summary>2026-12-12 (final hardening): a UUID field's value is checked again when the case runs; one that is not a UUID is never sent.</summary>
    [Fact]
    public void A_UUID_Test_Data_value_that_is_not_a_UUID_makes_the_case_not_runnable_with_the_reason()
    {
        static BirkNext.TestData.TestDataResourceContent Users(string value) => new()
        {
            Kind = BirkNext.TestData.TestDataResourceKind.Dataset,
            Rows = [new("handler", [new("brukerId", BirkNext.TestData.TestDataPrimitive.Uuid, value, false)])],
        };
        var changes = "brukerId = {testdata:users/handler/brukerId}";

        var bad = ApiCaseRunner.ResolveTestData(changes, _ => Users("B022-0059"));
        bad.Changes.Should().BeNull("nothing is sent");
        bad.Problem.Should().Contain("«brukerId»").And.Contain("is not a UUID").And.Contain("Test Data «users»").And.NotContain("B022-0059");
        ApiCaseRunner.ResolveTestData(changes, _ => Users("1b4e28ba-2fa1-11d2-883f-0016d3cca427"))
            .Should().Be(("brukerId = 1b4e28ba-2fa1-11d2-883f-0016d3cca427", (string?)null));
    }

    [Fact]
    public void Every_US52881_case_resends_GetReportMonth_for_its_own_test_child_and_checks_expectedToReport()
    {
        var plan = Seeded("m2lb-us52881-kodemappinger");
        var data = BirkNext.Api.Services.TestData.AuthoredTestDataSeeds.Load().Single(s => s.Key == "us52881").Resources.Single(r => r.Alias == "us52881-barn");
        BirkNext.Api.Services.TestData.AuthoredTestDataSeeds.Problems(data).Should().BeEmpty("the seed must be accepted by Add data");
        plan.Cases.Should().HaveCount(13);
        foreach (var c in plan.Cases)
        {
            var edits = c.Edits(null);
            edits.ExecutionMethod.Should().Be(TestExecutionMethod.Automated);
            var spec = ApiCaseSpec.From(edits)!;
            (spec.Kind, spec.Operation, spec.ReadOnly).Should().Be((ApiCallKind.GraphQl, "reportMonth", true));
            SelfContained(c.Id, edits, spec);
            spec.Expectations.Should().Contain(e => e.Kind == ApiExpectationKind.FieldEquals && e.Path == "data.reportMonth.expectedToReport", "exact path checks (2026-12-10)");
            var row = c.Id["US52881-".Length..].ToLowerInvariant();
            var expected = data.Content.Rows.Single(r => r.Id == row).Values.Single(v => v.Name == "expectedToReport").Value;
            var answer = $"{{\n  \"data\": {{\n    \"reportMonth\": {{\n      \"readable\": true,\n      \"periodState\": \"LOCKED\",\n      \"expectedToReport\": {expected}\n    }}\n  }}\n}}";
            ApiCaseRunner.Outcome(ApiCaseRunner.Evaluate(spec.Expectations, 200, answer, true, [], elapsedMs: 120)).Should().Be(ApiCaseOutcome.Passed, c.Id);
            var wrong = answer.Replace($"\"expectedToReport\": {expected}", $"\"expectedToReport\": {(expected == "true" ? "false" : "true")}");
            ApiCaseRunner.Outcome(ApiCaseRunner.Evaluate(spec.Expectations, 200, wrong, true, [], elapsedMs: 120)).Should().Be(ApiCaseOutcome.Failed, "the other value is a failure");
            var open = answer.Replace("\"LOCKED\"", "\"OPEN\"").Replace($"\"expectedToReport\": {expected}", "\"expectedToReport\": null");
            ApiCaseRunner.Outcome(ApiCaseRunner.Evaluate(spec.Expectations, 200, open, true, [], elapsedMs: 120)).Should().Be(ApiCaseOutcome.Failed, "an open period never passes");
            var raw = TechnicalCaseTemplates.Value(edits, ApiCaseSpec.ChangesKey);
            // 2026-12-10: the rows carry the tester's BirkIds (B022-0059 / B022-0098); barnRegistreringId is calculated from them, as M2LB does.
            ApiCaseRunner.ResolveTestData(raw, a => a == data.Alias ? data.Content : null).Problem.Should().BeNull();
        }
    }

    /// <summary>
    /// 2026-12-10 US 51990 (Etablere Skoletjeneste): only calls the M2LB app itself sends (GetReportMonth, GetReportHistory), so API Quality Review
    /// can resend them; every case names a QA test child (Ajay Barn Anand, Barn fire Anand) from Test Data «us51990-barn» and fails, never passes,
    /// on an open period or a missing report.
    /// </summary>
    [Fact]
    public void Every_US51990_case_resends_a_read_the_app_sends_for_a_named_QA_child()
    {
        var plan = Seeded("m2lb-us51990-skoletjeneste");
        var data = BirkNext.Api.Services.TestData.AuthoredTestDataSeeds.Load().Single(s => s.Key == "us51990").Resources.Single(r => r.Alias == "us51990-barn");
        BirkNext.Api.Services.TestData.AuthoredTestDataSeeds.Problems(data).Should().BeEmpty("the seed must be accepted by Add data");
        data.Content.Rows.Select(r => r.Values.Single(v => v.Name == "alias").Value).Should().Equal("M2LB Ajaybarn Anand", "M2LB Barnfire Anand", "M2LB Lauritz Mortensen");
        foreach (var row in data.Content.Rows)
        {
            var birkId = row.Values.Single(v => v.Name == "birkId").Value;
            var expected = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(birkId))[..16]);
            row.Values.Single(v => v.Name == "barnRegistreringId").Value.Should().Be(expected.ToString(), $"derived from {birkId} as M2LB PersonAdapter does");
        }
        plan.Cases.Select(c => c.Id).Should().Equal("US51990-01", "US51990-02", "US51990-03", "US51990-04");
        foreach (var c in plan.Cases)
        {
            var edits = c.Edits(null);
            edits.ExecutionMethod.Should().Be(TestExecutionMethod.Automated);
            var spec = ApiCaseSpec.From(edits)!;
            spec.Kind.Should().Be(ApiCallKind.GraphQl, c.Id);
            spec.Operation.Should().BeOneOf(["reportMonth", "reportHistory"], "the app sends only these, so AQR can capture and resend them");
            spec.ReadOnly.Should().BeTrue();
            SelfContained(c.Id, edits, spec);
            var raw = TechnicalCaseTemplates.Value(edits, ApiCaseSpec.ChangesKey);
            raw.Should().Contain("{testdata:us51990-barn/");
            // 2026-12-10: the ids are derived from the BirkId as M2LB's PersonAdapter does (SHA-256, first 16 bytes), so they resolve everywhere.
            var resolved = ApiCaseRunner.ResolveTestData(raw, a => a == data.Alias ? data.Content : null);
            resolved.Problem.Should().BeNull();
            resolved.Changes.Should().ContainAny("04cc7cef-923b-39a9-c5cc-e9b681bef83a", "2efb4448-d4d3-a56b-ad13-3770b2a9f2f5", "72386de9-a127-b606-488b-004e5b573b9e");
        }

        var monthHasReport = "{\n  \"data\": {\n    \"reportMonth\": {\n      \"readable\": true,\n      \"periodState\": \"LOCKED\",\n      \"expectedToReport\": true,\n      \"reports\": [\n        { \"receivedAt\": \"2026-11-05T10:00:00Z\" }\n      ]\n    }\n  }\n}";
        var monthMissing = monthHasReport.Replace("[\n        { \"receivedAt\": \"2026-11-05T10:00:00Z\" }\n      ]", "[]");
        var open = monthHasReport.Replace("\"LOCKED\"", "\"OPEN\"").Replace("\"expectedToReport\": true", "\"expectedToReport\": null");
        Outcome(plan, "US51990-01", monthHasReport).Should().Be(ApiCaseOutcome.Passed);
        Outcome(plan, "US51990-01", open).Should().Be(ApiCaseOutcome.Failed, "an open period never passes");
        Outcome(plan, "US51990-02", monthHasReport).Should().Be(ApiCaseOutcome.Passed);
        Outcome(plan, "US51990-02", monthMissing).Should().Be(ApiCaseOutcome.Failed, "no report received");
        Outcome(plan, "US51990-03", monthMissing).Should().Be(ApiCaseOutcome.Passed, "expected to report and nothing received = caught for follow-up");
        Outcome(plan, "US51990-03", monthHasReport).Should().Be(ApiCaseOutcome.Failed, "a received report is not a missing one");
        var history = "{\n  \"data\": {\n    \"reportHistory\": {\n      \"readable\": true,\n      \"months\": [\n        { \"period\": \"2026-11\" }\n      ]\n    }\n  }\n}";
        Outcome(plan, "US51990-04", history).Should().Be(ApiCaseOutcome.Passed);
        Outcome(plan, "US51990-04", history.Replace("\"readable\": true", "\"readable\": false")).Should().Be(ApiCaseOutcome.Failed);

        static ApiCaseOutcome Outcome(PermanentTestPlanDefinition plan, string id, string answer) =>
            ApiCaseRunner.Outcome(ApiCaseRunner.Evaluate(ApiCaseSpec.From(plan.Cases.Single(c => c.Id == id).Edits(null))!.Expectations, 200, answer, true, [], elapsedMs: 120));
    }

    /// <summary>2026-12-10: a case AQR runs on its own carries its request — the endpoint path and the GraphQL document — and still matches the call
    /// the application sends (path with the trailing slash), so a captured call counts as its call too.</summary>
    private static void SelfContained(string id, TestCaseEdits edits, ApiCaseSpec spec)
    {
        var query = TechnicalCaseTemplates.Value(edits, ApiCaseSpec.QueryKey);
        query.Should().NotBeNullOrWhiteSpace($"{id} sends its own GraphQL query, so no captured call is needed");
        query!.TrimStart().Should().StartWith("query ", $"{id}: read-only");
        ApiCaseSpec.RootFields(query).Should().Equal([spec.Operation!], $"{id}: the query selects exactly the case's operation");
        spec.Path.Should().NotBeNullOrWhiteSpace($"{id} names its GraphQL endpoint path (M2LB has one per service)");
        spec.Matches("POST", spec.Path + "/", null, query).Should().BeTrue($"{id} still matches the application's own call");
    }

    // ── 2026-12-10: cases that carry their own request, and the exact checks ────────────────────────────────────────

    [Theory]
    [InlineData("m2lb-us52881-kodemappinger", 13)]
    [InlineData("m2lb-us51990-skoletjeneste", 4)]
    [InlineData("m2lb-kode67-api-ende-til-ende", 8)]
    [InlineData("m2lb-iterasjon-14", 3)]
    [InlineData("m2lb-skolenaervaer-api-ende-til-ende", 3)] // 2026-12-11: + SN-API-11 (a person is refused code-lists, 403)
    public void Seeded_API_cases_that_AQR_can_send_on_its_own_carry_their_request(string key, int selfContained)
    {
        var plan = Seeded(key);
        var cases = plan.Cases.Select(c => (c.Id, Edits: c.Edits(null))).Where(c => ApiCaseSpec.From(c.Edits) is not null).ToList();
        var own = cases.Where(c => ApiCaseSpec.From(c.Edits) is { ReadOnly: true } s
            && (s.Kind == ApiCallKind.Rest || !string.IsNullOrWhiteSpace(TechnicalCaseTemplates.Value(c.Edits, ApiCaseSpec.QueryKey)))).ToList();
        own.Should().HaveCount(selfContained, key);
        foreach (var (id, edits) in own.Where(c => ApiCaseSpec.From(c.Edits)!.Kind == ApiCallKind.GraphQl))
            SelfContained(id, edits, ApiCaseSpec.From(edits)!);
        if (plan.Automated)
            own.Should().HaveCount(cases.Count, "every case of an automated plan runs without a captured call (user 2026-12-10)");
    }

    [Fact]
    public void ParseExpectations_reads_the_exact_checks()
    {
        var list = ApiCaseSpec.ParseExpectations("""
            data.reportMonth.expectedToReport = true
            data.reportMonth.periodState != "OPEN"
            data.reportMonth.reports er tom
            data.reportMonth.reports[0].receivedAt finnes
            data.reportMonth.foedselsnummer finnes ikke
            antall data.searchBarn.results >= 1
            tid < 2000 ms
            header Cache-Control inneholder no-store
            header Strict-Transport-Security finnes
            status = 200 er ikke et felt
            """);
        list.Select(e => (e.Kind, e.Path, e.Op, e.Value)).Should().Equal(
            (ApiExpectationKind.FieldEquals, "data.reportMonth.expectedToReport", "=", "true"),
            (ApiExpectationKind.FieldNotEquals, "data.reportMonth.periodState", "!=", "\"OPEN\""),
            (ApiExpectationKind.FieldEmpty, "data.reportMonth.reports", null, ""),
            (ApiExpectationKind.FieldExists, "data.reportMonth.reports[0].receivedAt", null, ""),
            (ApiExpectationKind.FieldMissing, "data.reportMonth.foedselsnummer", null, ""),
            (ApiExpectationKind.Count, "data.searchBarn.results", ">=", "1"),
            (ApiExpectationKind.Time, null, "<", "2000"),
            (ApiExpectationKind.Header, "Cache-Control", "inneholder", "no-store"),
            (ApiExpectationKind.Header, "Strict-Transport-Security", "finnes", ""),
            (ApiExpectationKind.Contains, null, null, "status = 200 er ikke et felt"));
    }

    [Fact]
    public void Exact_checks_read_the_answer_by_path_and_say_the_value()
    {
        var body = """{"data":{"m":{"flag":true,"state":"LOCKED","count":3,"items":[],"list":[{"at":"x"}],"none":null,"text":"Ajay Barn Anand"}}}""";
        (string Check, bool? Passed)[] cases =
        [
            ("data.m.flag = true", true), ("data.m.flag = false", false), ("data.m.state = \"LOCKED\"", true), ("data.m.state = LOCKED", true),
            ("data.m.state != OPEN", true), ("data.m.count = 3", true), ("data.m.none = null", true), ("data.m.none != null", false),
            ("data.m.items er tom", true), ("data.m.list er tom", false), ("data.m.none er tom", true), ("data.m.list[0].at finnes", true),
            ("data.m.list[1].at finnes", false), ("data.m.secret finnes ikke", true), ("data.m.text finnes ikke", false),
            ("antall data.m.list = 1", true), ("antall data.m.items >= 1", false), ("antall data.m.missing = 0", false), ("antall data.m.flag = 1", false),
            ("data.m.missing != x", true), ("data.m.missing = x", false),
        ];
        foreach (var (check, passed) in cases)
            ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations(check), 200, body, true, []).Single().Passed.Should().Be(passed, check);
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("data.m.state = OPEN"), 200, body, true, []).Single().Detail.Should().Contain("\"LOCKED\"");
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("data.m.flag = true"), 200, body, bodyHasValues: false, []).Single().Passed.Should().BeNull("without values a check is Not assessed, never passed");
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("data.m.flag = true"), 200, "<html>", true, []).Single().Passed.Should().BeFalse("an answer that is not JSON fails a field check");
    }

    [Fact]
    public void Time_and_header_checks_use_the_measured_time_and_the_response_headers()
    {
        var headers = new List<KeyValuePair<string, string>> { new("Cache-Control", "no-store, no-cache"), new("Content-Type", "application/json") };
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("tid < 2000 ms"), 200, null, false, [], elapsedMs: 150).Single().Passed.Should().BeTrue();
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("tid < 2000 ms"), 200, null, false, [], elapsedMs: 2400).Single().Should().Match<ApiCaseCheck>(c => c.Passed == false && c.Detail.Contains("2400 ms"));
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("tid < 2000 ms"), 200, null, false, []).Single().Passed.Should().BeNull("not measured = Not assessed");
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("header cache-control inneholder NO-STORE"), 200, null, false, [], headers: headers).Single().Passed.Should().BeTrue();
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("header Content-Type = application/json"), 200, null, false, [], headers: headers).Single().Passed.Should().BeTrue();
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("header Strict-Transport-Security finnes"), 200, null, false, [], headers: headers).Single().Passed.Should().BeFalse();
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("header X finnes"), 200, null, false, []).Single().Passed.Should().BeNull("no headers = Not assessed");
    }
    /// <summary>2026-12-14 (Testflyt): the new api-expect words «status = 403 (forventet nektet)», «ikke 5xx» and «felt fraværende: path».</summary>
    [Fact]
    public void The_testflyt_words_status_with_a_note_ikke_5xx_and_felt_fravaerende_are_read_and_judged()
    {
        var list = ApiCaseSpec.ParseExpectations("status = 403 (forventet nektet); ikke 5xx; felt fraværende: data.barn.kommuneNr");
        list.Select(e => (e.Kind, e.Value, e.Path)).Should().Equal(
            (ApiExpectationKind.Status, "403", (string?)null), (ApiExpectationKind.NotServerError, "", null), (ApiExpectationKind.FieldMissing, "", "data.barn.kommuneNr"));
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("ikke 5xx"), 404, "", false, []).Single().Should().BeEquivalentTo(new { Passed = (bool?)true, Label = "Ikke 5xx" });
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("ikke 5xx"), 500, "", false, []).Single().Passed.Should().BeFalse();
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("status = 403 (forventet nektet)"), 403, "", false, []).Single().Passed.Should().BeTrue();
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("felt fraværende: data.barn.kommuneNr"), 200, """{"data":{"barn":{"birkId":"x"}}}""", true, []).Single().Passed.Should().BeTrue();
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("felt fraværende: data.barn.kommuneNr"), 200, """{"data":{"barn":{"kommuneNr":"0301"}}}""", true, []).Single().Passed.Should().BeFalse();
    }
}
