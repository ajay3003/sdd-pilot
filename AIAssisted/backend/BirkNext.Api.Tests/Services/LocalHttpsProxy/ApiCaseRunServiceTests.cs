using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-06 «Kjør» on one API case in API Quality Review (<see cref="ApiCaseRunService"/>): starts from a captured call, applies the case's
/// changes, sends it through the read-only resend path, records the resent call and judges it. Hand-written fakes of the proxy and the execution
/// service; the store is a real <see cref="ApiCaseRunStore"/> in a temp directory, so «never a body in storage» is checked on the file itself.
/// </summary>
public sealed class ApiCaseRunServiceTests : IDisposable
{
    private const string GraphQlUrl = "https://m2lb.dev.example.no/api/person/graphql";
    private const string Query = "query searchBarn($criteria: SearchCriteria!) { searchBarn(criteria: $criteria) { birkId navn } }";
    private const string PersonalName = "Kari Nordmann-Hemmelig";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "birknext-api-case-runs-" + Guid.NewGuid().ToString("N"));
    private readonly FakeProxy _proxy = new();
    private readonly FakeExecution _execution = new();
    private readonly ApiCaseRunStore _store;
    private readonly ApiCaseRunService _service;

    public ApiCaseRunServiceTests()
    {
        _store = new ApiCaseRunStore(_directory);
        _service = new ApiCaseRunService(_proxy, _execution, _store);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); } catch (IOException) { }
    }

    private static ApiCaseRunRequest Request(string operation, string? changes = null, string? expect = null, string callId = "call-1", string planId = "plan-1",
        string profileId = "profile-dev") =>
        new("session-1", profileId, "fp-1", planId, "API-plan", "case-1", "K-01 Søk", callId, operation, changes, expect);

    private static ObservedCall GraphQlCall(string operationName = "searchBarn", GraphQlOperationType type = GraphQlOperationType.Query, bool valuesShown = true,
        string? variables = """{"criteria":{"birkId":"B014-0053"},"first":10}""", string? query = Query) => new()
    {
        Id = "call-1", Method = "POST", Host = "m2lb.dev.example.no", Path = "/api/person/graphql", Url = GraphQlUrl, ValuesShown = valuesShown,
        GraphQlOperationType = type, GraphQlOperationName = operationName, GraphQlQuery = query,
        GraphQlVariables = variables is null ? null : new ObservedBody { Kind = ObservedBodyKind.Json, Text = variables, ValuesShown = valuesShown },
        StatusCode = 200,
    };

    private static ObservedCall RestCall(string method = "GET", string path = "/api/autorisasjon/users/aaaa9600/barn") => new()
    {
        Id = "call-1", Method = method, Host = "m2lb.dev.example.no", Path = path, Url = "https://m2lb.dev.example.no" + path + "?expand=true", StatusCode = 200, ValuesShown = true,
    };

    private static ObservedCall Answer(int status, string? body, bool valuesShown = true, params string[] errors) => new()
    {
        Id = "resent-1", Resent = true, SignedInAs = "user-ref-1", Method = "POST", StatusCode = status,
        ResponseBody = body is null ? null : new ObservedBody { Kind = ObservedBodyKind.Json, Text = body, ValuesShown = valuesShown },
        GraphQl = errors.Length == 0 ? new ObservedGraphQlResult(true, 0, [], []) : new ObservedGraphQlResult(false, errors.Length, [], [.. errors]),
    };

    private string StoredText() => File.Exists(Path.Combine(_directory, "testplan-api-case-runs.json")) ? File.ReadAllText(Path.Combine(_directory, "testplan-api-case-runs.json")) : "";

    // ── Refusals before anything is sent ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_unreadable_operation_is_refused_without_looking_up_the_call()
    {
        var result = await _service.RunAsync(Request("123 not a call"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("no readable API call");
        _proxy.LookedUp.Should().BeEmpty();
        _execution.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData("POST /api/person")]
    [InlineData("PUT /api/x/{id}")]
    [InlineData("DELETE /api/x/{id}")]
    public async Task A_REST_write_is_refused_and_never_sent(string operation)
    {
        _proxy.Call = RestCall(operation.Split(' ')[0], operation.Split(' ')[1]);

        var result = await _service.RunAsync(Request(operation), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("read calls only").And.Contain(operation.Split(' ')[0]);
        _execution.Sent.Should().BeEmpty();
        _proxy.Recorded.Should().BeEmpty();
        _store.For("profile-dev").Should().ContainSingle().Which.Outcome.Should().Be(ApiCaseOutcome.Refused, "a refused write is recorded so the tester sees it");
    }

    [Fact]
    public async Task A_missing_call_is_refused()
    {
        _proxy.Call = null;

        var result = await _service.RunAsync(Request("GraphQL searchBarn"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("captured call is gone");
        _proxy.LookedUp.Should().Equal("call-1");
        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task An_ended_proxy_session_is_refused()
    {
        _proxy.LookupFailure = new System.Collections.Generic.KeyNotFoundException("stale");

        var result = await _service.RunAsync(Request("GraphQL searchBarn"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("proxy session has ended");
        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_call_that_is_not_the_cases_call_is_refused()
    {
        _proxy.Call = GraphQlCall(operationName: "getBarn", query: "query getBarn($id: ID!) { getBarn(id: $id) { navn } }"); // neither its name nor its field is searchBarn
        (await _service.RunAsync(Request("GraphQL searchBarn"), default)).Should().Match<ApiCaseRunResult>(r =>
            r.Outcome == ApiCaseOutcome.Refused && r.Message.Contains("not the case's call (GraphQL searchBarn)"));

        _proxy.Call = RestCall(path: "/api/autorisasjon/users/aaaa9600");
        (await _service.RunAsync(Request("GET /api/autorisasjon/users/{id}/barn"), default)).Outcome.Should().Be(ApiCaseOutcome.Refused);

        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_GraphQL_mutation_is_refused_and_never_sent()
    {
        _proxy.Call = GraphQlCall(operationName: "assignGradertBarntilgang", type: GraphQlOperationType.Mutation, query: "mutation assignGradertBarntilgang { x }");

        var result = await _service.RunAsync(Request("GraphQL assignGradertBarntilgang", expect: "ingen feil"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("Only a GraphQL query is resent");
        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_GraphQL_call_without_query_text_is_refused()
    {
        _proxy.Call = GraphQlCall(query: null);

        (await _service.RunAsync(Request("GraphQL searchBarn"), default)).Message.Should().Contain("no GraphQL query text");
        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task GraphQL_changes_on_hidden_variables_are_refused()
    {
        _proxy.Call = GraphQlCall(valuesShown: false, variables: """{"criteria":{"birkId":"string"}}""");

        var result = await _service.RunAsync(Request("GraphQL searchBarn", "criteria.birkId = 5-"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("values are hidden").And.Contain("Show real values");
        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_hidden_GraphQL_call_without_changes_is_refused_too()
    {
        _proxy.Call = GraphQlCall(valuesShown: false, variables: """{"criteria":{"birkId":"string"}}""");

        var result = await _service.RunAsync(Request("GraphQL searchBarn", expect: "ingen feil"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("values are hidden");
        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_hidden_REST_call_is_refused_so_masked_query_values_are_never_resent()
    {
        _proxy.Call = RestCall() with { ValuesShown = false };

        var result = await _service.RunAsync(Request("GET /api/autorisasjon/users/{id}/barn", expect: "status 200"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("values are hidden");
        _execution.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Captured_variables_that_are_not_a_JSON_object_are_refused()
    {
        _proxy.Call = GraphQlCall(variables: "[1,2]");

        var result = await _service.RunAsync(Request("GraphQL searchBarn", "criteria.birkId = 5-"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("not a JSON object");
        _execution.Sent.Should().BeEmpty();
    }

    // ── What is sent ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_GraphQL_query_is_sent_as_POST_with_the_changed_variables()
    {
        _proxy.Call = GraphQlCall();
        _proxy.Resent = Answer(200, """{"data":{"searchBarn":[]}}""", errors: "Search needs at least 2 letters or digits.");

        var result = await _service.RunAsync(Request("GraphQL searchBarn", "criteria.birkId = 5-", "feil: at least 2 letters or digits"), default);

        var sent = _execution.Sent.Should().ContainSingle().Which;
        sent.Session.Should().Be(new LocalHttpsProxySessionRequest("session-1", "profile-dev", "fp-1"));
        sent.Method.Should().Be("POST");
        sent.Url.Should().Be(GraphQlUrl);
        using var body = JsonDocument.Parse(sent.Body!);
        body.RootElement.GetProperty("query").GetString().Should().Be(Query);
        body.RootElement.GetProperty("operationName").GetString().Should().Be("searchBarn");
        var variables = body.RootElement.GetProperty("variables");
        variables.GetProperty("criteria").GetProperty("birkId").GetString().Should().Be("5-");
        variables.GetProperty("first").GetInt32().Should().Be(10, "the other variables are kept");

        _proxy.Recorded.Should().ContainSingle().Which.Should().BeSameAs(_execution.Exchange, "the resent call is recorded in the inspector");
        result.Outcome.Should().Be(ApiCaseOutcome.Passed);
        result.Checks.Should().ContainSingle().Which.Passed.Should().BeTrue();
        (result.Status, result.ResentCallId, result.SignedInAs).Should().Be((200, "resent-1", "user-ref-1"));
        (result.PlanId, result.CaseId, result.CaseTitle, result.ProfileId).Should().Be(("plan-1", "case-1", "K-01 Søk", "profile-dev"));
    }

    [Fact]
    public async Task A_GraphQL_query_without_changes_is_sent_with_the_captured_variables()
    {
        _proxy.Call = GraphQlCall(type: GraphQlOperationType.None);
        _proxy.Resent = Answer(200, "{}");

        var result = await _service.RunAsync(Request("POST /api/person/graphql searchBarn", expect: "ingen feil"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Passed, "an operation type the proxy could not read (None) is resent as a query; the backend still refuses mutations");
        using var body = JsonDocument.Parse(_execution.Sent.Single().Body!);
        body.RootElement.GetProperty("variables").GetProperty("criteria").GetProperty("birkId").GetString().Should().Be("B014-0053");
    }

    [Fact]
    public async Task A_REST_GET_is_sent_with_the_path_parameter_replaced()
    {
        _proxy.Call = RestCall();
        _proxy.Resent = Answer(200, """[{"barnRegistreringId":"c7c7c7c7"}]""");

        var result = await _service.RunAsync(Request("GET /api/autorisasjon/users/{id}/barn", "{id} = bbbb9600", "status: 200; inneholder ikke: c6c6c6c6"), default);

        var sent = _execution.Sent.Should().ContainSingle().Which;
        sent.Method.Should().Be("GET");
        sent.Url.Should().Be("https://m2lb.dev.example.no/api/autorisasjon/users/bbbb9600/barn?expand=true");
        sent.Body.Should().BeNull("a REST GET carries no body");
        result.Outcome.Should().Be(ApiCaseOutcome.Passed);
        result.Message.Should().StartWith("Passed: HTTP 200");
    }

    [Fact]
    public async Task A_captured_REST_address_that_cannot_be_read_is_refused()
    {
        _proxy.Call = RestCall() with { Url = "not a url" };

        (await _service.RunAsync(Request("GET /api/autorisasjon/users/{id}/barn", "{id} = x"), default)).Message.Should().Contain("address could not be read");
        _execution.Sent.Should().BeEmpty();
    }

    // ── Outcome from the recorded resent call ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_outcome_is_Failed_when_a_check_does_not_hold()
    {
        _proxy.Call = RestCall();
        _proxy.Resent = Answer(403, """{"error":"forbidden"}""");

        var result = await _service.RunAsync(Request("GET /api/autorisasjon/users/{id}/barn", expect: "status: 200; inneholder: forbidden"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Failed);
        result.Status.Should().Be(403);
        result.Message.Should().Be("Failed: HTTP 403, 1 of 2 checks did not hold.");
        result.Checks.Select(c => c.Passed).Should().Equal(false, true);
    }

    [Fact]
    public async Task The_outcome_follows_the_GraphQL_errors_of_the_resent_call()
    {
        _proxy.Call = GraphQlCall();
        _proxy.Resent = Answer(200, """{"errors":[{"message":"boom"}]}""", errors: "boom");
        (await _service.RunAsync(Request("GraphQL searchBarn", expect: "ingen feil"), default)).Outcome.Should().Be(ApiCaseOutcome.Failed);

        _proxy.Resent = Answer(200, """{"data":{}}""");
        (await _service.RunAsync(Request("GraphQL searchBarn", expect: "feil: not authorized"), default)).Outcome.Should().Be(ApiCaseOutcome.Failed);
    }

    [Fact]
    public async Task Text_checks_on_a_body_without_values_are_not_assessed()
    {
        _proxy.Call = GraphQlCall();
        _proxy.Resent = Answer(200, """{"data":{"searchBarn":[{"birkId":"string"}]}}""", valuesShown: false);

        var result = await _service.RunAsync(Request("GraphQL searchBarn", expect: "ingen feil; inneholder: B999-9607"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.NotAssessed);
        result.Message.Should().Contain("could not be assessed");
    }

    [Fact]
    public async Task A_case_without_expectations_is_sent_but_not_judged()
    {
        _proxy.Call = GraphQlCall();
        _proxy.Resent = Answer(200, "{}");

        var result = await _service.RunAsync(Request("GraphQL searchBarn"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.NotAssessed);
        result.Message.Should().Contain("states no expected answer");
        _execution.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task Stored_results_never_contain_a_request_or_response_body()
    {
        _proxy.Call = GraphQlCall(variables: $$$"""{"criteria":{"birkId":"B014-0053","navn":"{{{PersonalName}}}"}}""");
        _proxy.Resent = Answer(200, $$$"""{"data":{"searchBarn":[{"birkId":"B999-9607","navn":"{{{PersonalName}}}"}]}}""");

        var result = await _service.RunAsync(Request("GraphQL searchBarn", "criteria.birkId = B999-96", "ingen feil; inneholder: B999-9607"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Passed);
        var stored = StoredText();
        stored.Should().Contain(result.Id.ToString(), "the run is stored");
        stored.Should().NotContain(PersonalName).And.NotContain("searchBarn(criteria").And.NotContain("\"data\"");
        _store.For("profile-dev").Should().ContainSingle().Which.Should().BeEquivalentTo(result);
    }

    // ── Exceptions while sending ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task An_ArgumentException_is_refused_with_its_own_words_or_the_host_rule()
    {
        _proxy.Call = RestCall();
        _execution.Failure = new ArgumentException("Only GET and HEAD are resent.");
        (await _service.RunAsync(Request("GET /api/autorisasjon/users/{id}/barn"), default)).Should().Match<ApiCaseRunResult>(r =>
            r.Outcome == ApiCaseOutcome.Refused && r.Message == "Only GET and HEAD are resent.");

        _execution.Failure = new ArgumentException("host x.example.com (Parameter 'url')");
        (await _service.RunAsync(Request("GET /api/autorisasjon/users/{id}/barn"), default)).Message.Should().Contain("approved hosts");
        _proxy.Recorded.Should().BeEmpty();
    }

    [Fact]
    public async Task A_KeyNotFoundException_while_sending_means_the_session_ended()
    {
        _proxy.Call = GraphQlCall();
        _execution.Failure = new System.Collections.Generic.KeyNotFoundException("stale session");

        var result = await _service.RunAsync(Request("GraphQL searchBarn"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("proxy session has ended");
    }

    [Fact]
    public async Task An_HttpRequestException_is_refused_as_unreachable()
    {
        _proxy.Call = GraphQlCall();
        _execution.Failure = new HttpRequestException("connection refused");

        var result = await _service.RunAsync(Request("GraphQL searchBarn"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Be("The server could not be reached.");
        _store.For("profile-dev").Should().ContainSingle();
    }

    [Fact]
    public async Task A_missing_signed_in_context_is_refused()
    {
        _proxy.Call = GraphQlCall();
        _execution.Failure = new InvalidOperationException("No authenticated context for this session.");

        (await _service.RunAsync(Request("GraphQL searchBarn"), default)).Message.Should().Contain("signed-in session is not available");
    }

    [Fact]
    public async Task A_timeout_is_refused_but_a_cancelled_request_is_not_swallowed()
    {
        _proxy.Call = GraphQlCall();
        _execution.Failure = new TaskCanceledException("timeout");
        (await _service.RunAsync(Request("GraphQL searchBarn"), default)).Message.Should().Be("The server did not answer in time.");

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        _execution.Failure = new TaskCanceledException("cancelled by the tester");
        await FluentActions.Awaiting(() => _service.RunAsync(Request("GraphQL searchBarn"), cancelled.Token)).Should().ThrowAsync<TaskCanceledException>();
    }

    // ── ApiCaseRunStore ────────────────────────────────────────────────────────────────────────────────────────────────

    private static ApiCaseRunResult Run(string profile, string plan, DateTimeOffset at, ApiCaseOutcome outcome = ApiCaseOutcome.Passed) =>
        new(Guid.NewGuid(), plan, "Plan " + plan, "case-1", "K-01", profile, outcome, "m", 200, [new("Status 200", true, "HTTP 200")], "resent-1", null, at);

    [Fact]
    public void For_filters_by_profile_and_plan_and_lists_the_newest_first()
    {
        var t = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var old = _store.Add(Run("dev", "p1", t));
        var newest = _store.Add(Run("dev", "p2", t.AddMinutes(2)));
        var middle = _store.Add(Run("dev", "p1", t.AddMinutes(1)));
        _store.Add(Run("qa", "p1", t.AddMinutes(3)));

        _store.For("dev").Select(r => r.Id).Should().Equal(newest.Id, middle.Id, old.Id);
        _store.For("dev", ["p1"]).Select(r => r.Id).Should().Equal(middle.Id, old.Id);
        _store.For("dev", []).Should().HaveCount(3, "an empty plan filter means every plan");
        _store.For("dev", ["p3"]).Should().BeEmpty();
        _store.For("prod").Should().BeEmpty();
        new ApiCaseRunStore(_directory).For("dev").Should().HaveCount(3, "runs are kept on disk");
        _store.For("dev")[0].Checks.Should().ContainSingle().Which.Should().Be(new ApiCaseCheck("Status 200", true, "HTTP 200"));
    }

    [Fact]
    public void Forget_removes_one_plans_runs_of_one_profile_only()
    {
        var t = DateTimeOffset.UtcNow;
        _store.Add(Run("dev", "p1", t));
        _store.Add(Run("dev", "p1", t));
        _store.Add(Run("dev", "p2", t));
        _store.Add(Run("qa", "p1", t));

        _store.Forget("dev", "p1").Should().Be(2);
        _store.Forget("dev", "p1").Should().Be(0);
        _store.For("dev").Select(r => r.PlanId).Should().Equal("p2");
        _store.For("qa").Should().ContainSingle();
    }

    [Fact]
    public void A_missing_or_corrupt_store_file_reads_as_empty()
    {
        _store.For("dev").Should().BeEmpty();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "testplan-api-case-runs.json"), "{ not json");
        _store.For("dev").Should().BeEmpty();
        _store.Add(Run("dev", "p1", DateTimeOffset.UtcNow));
        _store.For("dev").Should().ContainSingle();
    }

    // ── Fakes ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class FakeProxy : ILocalHttpsProxyService
    {
        public ObservedCall? Call { get; set; }
        public ObservedCall Resent { get; set; } = Answer(200, "{}");
        public Exception? LookupFailure { get; set; }
        public List<string> LookedUp { get; } = [];
        public List<InspectionExchange> Recorded { get; } = [];

        public Task<ObservedCall?> ObservedCallAsync(LocalHttpsProxySessionRequest session, string callId)
        {
            LookedUp.Add(callId);
            if (LookupFailure is not null) throw LookupFailure;
            return Task.FromResult(Call);
        }

        public Task<ObservedCall> RecordResentCallAsync(LocalHttpsProxySessionRequest session, InspectionExchange sent)
        {
            Recorded.Add(sent);
            return Task.FromResult(Resent);
        }

        public Task<LocalHttpsProxyStatus> GetRuntimeAsync() => throw new NotSupportedException();
        public Task<LocalHttpsProxyStatus> CheckCompatibilityAsync(LocalHttpsProxyScopeRequest scope, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LocalHttpsProxyStatus> StartAsync(LocalHttpsProxyScopeRequest scope, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LocalHttpsProxyStatus> StatusAsync(LocalHttpsProxySessionRequest session) => throw new NotSupportedException();
        public Task<LocalHttpsProxyStatus> StopAsync(LocalHttpsProxySessionRequest session) => throw new NotSupportedException();
        public Task<ProxyCertificateStatus> InstallCertificateAsync(LocalHttpsProxyCertificateRequest request) => throw new NotSupportedException();
        public Task<ProxyCertificateStatus> RemoveCertificateAsync(LocalHttpsProxyCertificateRequest request) => throw new NotSupportedException();
        public Task<LocalHttpsProxyStatus> LaunchEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LocalHttpsProxyStatus> RestartEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed record SentRequest(LocalHttpsProxySessionRequest Session, string Method, string Url, string? Body);

    private sealed class FakeExecution : IAuthenticatedApiExecutionService
    {
        public List<SentRequest> Sent { get; } = [];
        public Exception? Failure { get; set; }
        public InspectionExchange Exchange { get; } = new() { Host = "m2lb.dev.example.no", StatusCode = 200, ResponseBody = Encoding.UTF8.GetBytes("{}") };

        public Task<InspectionExchange> SendForInspectionAsync(LocalHttpsProxySessionRequest session, string method, string url, string? graphQlBody, CancellationToken cancellationToken = default)
        {
            Sent.Add(new(session, method, url, graphQlBody));
            if (Failure is not null) throw Failure;
            return Task.FromResult(Exchange);
        }

        public Task<AuthenticatedApiExecutionResult> ExecuteRestAsync(AuthenticatedRestRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryAsync(AuthenticatedGraphQlRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AuthenticatedApiExecutionResult> ExecuteRestForProfileAsync(string profileId, string contextFingerprint, string method, string url, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryForProfileAsync(string profileId, string contextFingerprint, string endpointUrl, string query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AuthenticatedGraphQlSchemaOutcome> ExecuteGraphQlIntrospectionForProfileAsync(string profileId, string contextFingerprint, string endpointUrl, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
