using System.Net;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.ExecutionEvidence;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-10 (user: «all the tests run automatically in AQR should not depend on captured calls»; «After run is successful, will it show … request
/// details.. response details … as we did in endpoint discovery»): <see cref="ApiCaseDirectRunService"/> sends an API case from the case itself —
/// no proxy session, no captured call — through the real read-only sender (a recording HTTP handler stands in for the server). The result carries
/// the checks; the request and response are kept in memory only, with real values, and never in the stored run.
/// </summary>
public sealed class ApiCaseDirectRunServiceTests : IDisposable
{
    private const string Host = "m2lb.qa.example.no";
    private const string PersonalName = "Ajay Barn Anand";
    private const string Query = "query GetReportMonth($barnRegistreringId: UUID!, $period: String!) { reportMonth(barnRegistreringId: $barnRegistreringId, period: $period) { readable periodState expectedToReport reports { receivedAt } } }";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "birknext-api-case-direct-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingHandler _handler = new();
    private readonly AuthenticatedApiExecutionService _execution;
    private readonly ApiCaseRunStore _store;
    private readonly ApiCaseExchangeStore _exchanges = new();
    private readonly ApiServiceCredentialStore _credentials;

    public ApiCaseDirectRunServiceTests()
    {
        _execution = new(new Mock<ILocalHttpsProxySessionAccess>(MockBehavior.Strict).Object, new TransientAuthenticatedApiContextStore(),
            Options.Create(new LocalHttpsProxyOptions()), _handler);
        _store = new ApiCaseRunStore(_directory);
        _credentials = new ApiServiceCredentialStore(Path.Combine(_directory, "credentials"));
    }

    public void Dispose()
    {
        _execution.Dispose();
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private ApiCaseDirectRunService Service() => new(_execution, _store, _exchanges,
        new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(new ExecutionCredentialResolver(null, _credentials, new Mock<IHttpClientFactory>().Object), _credentials));

    private static ApiCaseDirectRunRequest Request(string operation, string? changes = null, string? expect = null, string? query = Query, string? variables = null,
        string? graphQlEndpoint = null) => new()
    {
        ProfileId = "m2lb-qa", ContextFingerprint = "fp-1", EnvironmentType = "QA", TargetUrl = $"https://{Host}/", ApprovedHosts = [Host],
        GraphQlEndpoint = graphQlEndpoint, PlanId = "plan-51990", PlanName = "US 51990", CaseId = "US51990-01", CaseTitle = "Låst måned",
        Operation = operation, Changes = changes, Expect = expect, GraphQlQuery = query, GraphQlVariables = variables,
    };

    private void Answer(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        _handler.Respond = _ => new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
            Headers = { CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoStore = true } },
        };

    [Fact]
    public async Task A_GraphQL_case_sends_its_own_query_to_the_named_path_and_judges_the_answer_by_path()
    {
        Answer("""{"data":{"reportMonth":{"readable":true,"periodState":"LOCKED","expectedToReport":true,"reports":[{"receivedAt":"2026-12-02T08:00:00Z","name":"NAME"}]}}}""".Replace("NAME", PersonalName));

        var result = await Service().RunAsync(Request("POST /api/skole/graphql reportMonth", "barnRegistreringId = 6f1c0000-0000-4000-8000-000000000001; period = 2026-11",
            """ingen feil; data.reportMonth.periodState = "LOCKED"; data.reportMonth.expectedToReport = true; antall data.reportMonth.reports >= 1; tid < 5000 ms; header Cache-Control inneholder no-store"""), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Passed, string.Join(" | ", result.Checks.Select(c => $"{c.Label}: {c.Detail}")));
        result.FromCase.Should().BeTrue();
        result.SignIn.Should().Be("no sign-in");
        result.Checks.Should().HaveCount(6);
        _handler.LastRequest!.RequestUri!.ToString().Should().Be($"https://{Host}/api/skole/graphql/", "M2LB sends its GraphQL calls with the trailing slash");
        _handler.LastRequest.Headers.Authorization.Should().BeNull();
        var sent = JsonDocument.Parse(_handler.LastBody!).RootElement;
        sent.GetProperty("query").GetString().Should().Be(Query);
        sent.GetProperty("operationName").GetString().Should().Be("GetReportMonth");
        sent.GetProperty("variables").GetProperty("barnRegistreringId").GetString().Should().Be("6f1c0000-0000-4000-8000-000000000001");
        sent.GetProperty("variables").GetProperty("period").GetString().Should().Be("2026-11");

        // «Request & response» like Endpoint Discovery: the whole exchange with real values, in memory only.
        var call = _exchanges.Find("m2lb-qa", result.ResentCallId!);
        call.Should().NotBeNull();
        call!.ValuesShown.Should().BeTrue();
        call.GraphQlQuery.Should().Contain("reportMonth");
        call.GraphQlVariables!.Text.Should().Contain("2026-11");
        call.ResponseBody!.Text.Should().Contain(PersonalName);
        call.StatusCode.Should().Be(200);
        _exchanges.Find("another-environment", result.ResentCallId!).Should().BeNull("an exchange is shown only for its own environment");
        File.ReadAllText(Directory.GetFiles(_directory, "*.json").Single()).Should().NotContain(PersonalName, "a stored run never holds a body");
    }

    [Fact]
    public async Task A_failed_path_check_says_what_the_value_was()
    {
        Answer("""{"data":{"reportMonth":{"readable":true,"periodState":"OPEN","expectedToReport":false,"reports":[]}}}""");

        var result = await Service().RunAsync(Request("POST /api/skole/graphql reportMonth", "period = 2026-11", """data.reportMonth.periodState = "LOCKED"; data.reportMonth.reports er tom"""), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Failed);
        result.Checks.Should().SatisfyRespectively(
            locked => { locked.Passed.Should().BeFalse(); locked.Detail.Should().Contain("\"OPEN\""); },
            empty => empty.Passed.Should().BeTrue());
    }

    [Fact]
    public async Task A_mutation_in_the_cases_query_is_never_sent()
    {
        var result = await Service().RunAsync(Request("POST /api/person/graphql getBarn", query: "mutation X { assignGradertBarntilgang(input: {}) { ok } }"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("Only GraphQL queries");
        _handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task A_REST_write_is_never_sent()
    {
        var result = await Service().RunAsync(Request("POST /api/skole/v1/reports", query: null), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("read calls only");
        _handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task A_GraphQL_address_outside_the_approved_hosts_is_refused()
    {
        var result = await Service().RunAsync(Request("GraphQL reportMonth", graphQlEndpoint: "https://elsewhere.example.com/graphql"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("approved hosts");
        _handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task A_GraphQL_case_without_its_own_query_says_what_to_fill_in()
    {
        var result = await Service().RunAsync(Request("POST /api/skole/graphql reportMonth", query: null), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("GraphQL-spørring");
        _handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task A_missing_Test_Data_value_stops_the_run_before_anything_is_sent()
    {
        var result = await Service().RunAsync(Request("POST /api/skole/graphql reportMonth", "barnRegistreringId = {testdata:us51990-barn/barn-anand/barnRegistreringId}"), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Message.Should().Contain("us51990-barn");
        _handler.LastRequest.Should().BeNull();
    }

    [Fact]
    public async Task A_REST_case_fills_its_path_and_is_signed_in_with_the_environments_API_key_whose_value_never_shows()
    {
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Api-Key", Secret = "very-secret-key" }, DateTimeOffset.UtcNow)
            .Error.Should().BeNull();
        Answer("""{"items":[{"id":"bbbb"}]}""");

        var result = await Service().RunAsync(Request("GET /api/autorisasjon/v1/users/{id}/barn", "{id} = bbbb9600", "status: 200; antall items = 1", query: null), default);

        result.Outcome.Should().Be(ApiCaseOutcome.Passed, string.Join(" | ", result.Checks.Select(c => $"{c.Label}: {c.Detail}")));
        result.SignIn.Should().Be("API credential (API key)");
        _handler.LastRequest!.RequestUri!.AbsolutePath.Should().Be("/api/autorisasjon/v1/users/bbbb9600/barn");
        _handler.LastRequest.Headers.GetValues("X-Api-Key").Should().Equal(["very-secret-key"]);
        var call = _exchanges.Find("m2lb-qa", result.ResentCallId!)!;
        JsonSerializer.Serialize(call).Should().NotContain("very-secret-key", "the credential is replaced in what is shown");
    }

    /// <summary>2026-12-10 (user: «make automated testplans smart enough … know why skole is not working»): once an API without a sign-in in the
    /// dedicated browser has refused a run, the plan's other cases on it are not sent; each says why and what to do.</summary>
    [Fact]
    public async Task After_a_refused_run_the_other_cases_on_that_API_wait_for_its_sign_in_and_are_not_sent()
    {
        var attended = new TransientAuthenticatedApiContextStore();
        using var execution = new AuthenticatedApiExecutionService(new Mock<ILocalHttpsProxySessionAccess>().Object, attended, Options.Create(new LocalHttpsProxyOptions()), _handler);
        var token = "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"aud":"api://autorisasjon","exp":4102444800}""")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";
        ((ITransientCredentialSink)attended).Store("m2lb-qa", "fp-1", Host, ApprovedHostSet.Create($"https://{Host}/", null), token, DateTimeOffset.UtcNow.AddMinutes(30), "JWT",
            observedPath: "/api/autorisasjon/graphql");
        var sent = 0;
        _handler.Respond = _ => { sent++; return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("") }; };
        var service = new ApiCaseDirectRunService(execution, _store, _exchanges, new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(new ExecutionCredentialResolver(attended, _credentials, new Mock<IHttpClientFactory>().Object), _credentials, attended), attended);

        var first = await service.RunAsync(Request("POST /api/skole/graphql reportMonth"), default);
        var second = await service.RunAsync(Request("POST /api/skole/graphql reportMonth") with { CaseId = "US51990-02" }, default);

        first.Outcome.Should().Be(ApiCaseOutcome.NotAssessed, first.Message);
        first.Message.Should().Contain("/api/skole").And.Contain("tab you signed in with");
        second.Outcome.Should().Be(ApiCaseOutcome.NotAssessed);
        second.Message.Should().StartWith("Not sent: waiting for sign-in to /api/skole/graphql").And.Contain("refused (HTTP 401)").And.Contain("Skole");
        sent.Should().Be(1, "the second case on the same API is held back, not sent for another 401");
    }

    /// <summary>2026-12-14 (missing things, section 6): a held case names the page from the imported source that signs the API in, as Sign-in per API
    /// does, instead of only «use the part of the application that calls it».</summary>
    [Fact]
    public async Task A_held_case_names_the_source_page_that_signs_the_API_in_as_Sign_in_per_API_does()
    {
        var attended = new TransientAuthenticatedApiContextStore();
        using var execution = new AuthenticatedApiExecutionService(new Mock<ILocalHttpsProxySessionAccess>().Object, attended, Options.Create(new LocalHttpsProxyOptions()), _handler);
        var token = "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"aud":"api://autorisasjon","exp":4102444800}""")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";
        ((ITransientCredentialSink)attended).Store("m2lb-qa", "fp-1", Host, ApprovedHostSet.Create($"https://{Host}/", null), token, DateTimeOffset.UtcNow.AddMinutes(30), "JWT",
            observedPath: "/api/autorisasjon/graphql");
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("") };
        var pages = BirkNext.Api.Services.SignIn.ApiSignInSourcePageProvider.Fixed(
            [new("/skole/rapport", false, null, ["/api/skole"], "Pages/Skole/Rapport.razor")]);
        var service = new ApiCaseDirectRunService(execution, _store, _exchanges, new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(new ExecutionCredentialResolver(attended, _credentials, new Mock<IHttpClientFactory>().Object), _credentials, attended), attended,
            sourcePages: pages);

        await service.RunAsync(Request("POST /api/skole/graphql reportMonth"), default);
        var held = await service.RunAsync(Request("POST /api/skole/graphql reportMonth") with { CaseId = "US51990-02" }, default);

        held.Outcome.Should().Be(ApiCaseOutcome.NotAssessed);
        held.Message.Should().StartWith("Not sent: waiting for sign-in to /api/skole/graphql")
            .And.Contain("open /skole/rapport", "the page from the imported source, as Sign-in per API names it");
    }

    [Fact]
    public void A_refused_operation_is_reported_as_the_users_permission_not_as_a_missing_sign_in()
    {
        ApiCaseDirectRunService.PermissionNote(200, ["Not authorized to access barn B022-0059"], "tester@example.no")
            .Should().Contain("accepted the sign-in but refused the operation").And.Contain("tester@example.no").And.Contain("role, not the sign-in");
        ApiCaseDirectRunService.PermissionNote(403, [], null).Should().Contain("lacks the permission");
        ApiCaseDirectRunService.PermissionNote(200, ["Field 'x' not found"], null).Should().BeNull();
        ApiCaseDirectRunService.PermissionNote(401, [], null).Should().BeNull("401 is a missing sign-in, explained by the API's sign-in note");
    }

    /// <summary>2026-12-11 (user: «yes, build all three»): an API credential limited to an API area signs in only the calls in that area (the
    /// SkoleService utdanning routes need the app role Utdanning.Write); every other API keeps the environment's sign-in.</summary>
    [Fact]
    public async Task An_API_area_credential_signs_in_only_calls_in_its_area()
    {
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-App-Key", Secret = "app-key", ApiArea = "api/skole/v1/utdanning/" },
            DateTimeOffset.UtcNow).Error.Should().BeNull();
        Answer("""{"version":"2026.1","utdanningType":["grunnskole"],"skoleType":["offentlig"],"manglendeSkoletilbudReason":["unknown"]}""");

        var inArea = await Service().RunAsync(Request("GET /api/skole/v1/utdanning/code-lists", expect: "status: 200; inneholder: \"version\"; antall utdanningType >= 1", query: null), default);
        inArea.Outcome.Should().Be(ApiCaseOutcome.Passed, string.Join(" | ", inArea.Checks.Select(c => $"{c.Label}: {c.Detail}")));
        inArea.SignIn.Should().Be("API credential for /api/skole/v1/utdanning (API key)");
        _handler.LastRequest!.Headers.GetValues("X-App-Key").Should().Equal(["app-key"]);

        var elsewhere = await Service().RunAsync(Request("GET /api/autorisasjon/v1/users/me", expect: "status: 200", query: null), default);
        elsewhere.SignIn.Should().Be("no sign-in", "another API is not in the credential's area");
        _handler.LastRequest!.Headers.Contains("X-App-Key").Should().BeFalse();
    }

    /// <summary>«Pålogging for kallet: Egen»: the case shows a person is refused (403) even where an API credential exists for the area.</summary>
    [Fact]
    public async Task A_case_with_its_own_sign_in_never_uses_the_areas_API_credential()
    {
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-App-Key", Secret = "app-key", ApiArea = "/api/skole/v1/utdanning" },
            DateTimeOffset.UtcNow).Error.Should().BeNull();
        Answer("""{"title":"Forbidden"}""", HttpStatusCode.Forbidden);

        var result = await Service().RunAsync(Request("GET /api/skole/v1/utdanning/code-lists", expect: "status: 403", query: null) with { OwnSignIn = true }, default);

        result.Outcome.Should().Be(ApiCaseOutcome.Passed, "403 is what the case expects");
        result.SignIn.Should().NotContain("API credential");
        _handler.LastRequest!.Headers.Contains("X-App-Key").Should().BeFalse();
        ApiCaseSpec.OwnSignIn("Egen").Should().BeTrue();
        ApiCaseSpec.OwnSignIn("").Should().BeFalse();
    }

    [Fact]
    public void The_longest_area_wins_then_the_environments_own_credential()
    {
        var now = DateTimeOffset.UtcNow;
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Env", Secret = "env" }, now).Error.Should().BeNull();
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Skole", Secret = "skole", ApiArea = "/api/skole" }, now).Error.Should().BeNull();
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Utd", Secret = "utd", ApiArea = "https://x.example/api/skole/v1/utdanning" }, now)
            .Error.Should().BeNull();

        _credentials.For("m2lb-qa", $"https://{Host}/api/skole/v1/utdanning/code-lists")!.HeaderName.Should().Be("X-Utd");
        _credentials.For("m2lb-qa", $"https://{Host}/api/skole/graphql/")!.HeaderName.Should().Be("X-Skole");
        _credentials.For("m2lb-qa", $"https://{Host}/api/skolex")!.HeaderName.Should().Be("X-Env", "an area matches whole path segments only");
        _credentials.List("m2lb-qa").Select(c => c.ApiArea).Should().Equal([null, "/api/skole", "/api/skole/v1/utdanning"]);
        _credentials.Get("m2lb-qa")!.HeaderName.Should().Be("X-Env", "Get without an area is the environment's own, as before");
        _credentials.For("m2lb-qa", $"https://{Host}/api/skole/v1/utdanning")!.Reference.Should().EndWith("@/api/skole/v1/utdanning");

        _credentials.Delete("m2lb-qa", "/api/skole/v1/utdanning").Should().BeTrue();
        _credentials.For("m2lb-qa", $"https://{Host}/api/skole/v1/utdanning/code-lists")!.HeaderName.Should().Be("X-Skole");
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Bad", Secret = "x", ApiArea = "/api/skole?x=1" }, now)
            .Error.Should().StartWith("API area:");
    }

    /// <summary>2026-12-11 (user: «add areas that are not supported, user should get message not supported»).</summary>
    [Fact]
    public async Task A_call_in_an_unsupported_API_area_is_not_sent_and_says_it_is_not_supported_and_why()
    {
        var areas = new ApiAreaStore(Path.Combine(_directory, "areas"));
        areas.Ensure("m2lb-qa", ApiAreaCatalog.Find("m2lb-api-areas")!);
        var service = new ApiCaseDirectRunService(_execution, _store, _exchanges, new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(new ExecutionCredentialResolver(null, _credentials, new Mock<IHttpClientFactory>().Object), _credentials),
            areas: areas);

        var write = await service.RunAsync(Request("POST /api/person/v1/internal/barn/get", expect: "status: 200", query: null), default);
        write.Outcome.Should().Be(ApiCaseOutcome.Refused);
        write.Cause.Should().Be(ApiCaseCause.NotSupported);
        write.Message.Should().StartWith("Not supported: Barn lookup (machine)").And.Contain("read calls");

        var noCredential = await service.RunAsync(Request("GET /api/skole/v1/utdanning/code-lists", expect: "status: 200", query: null), default);
        noCredential.Cause.Should().Be(ApiCaseCause.NeedsApiCredential);
        noCredential.Message.Should().Contain("Utdanning.Write").And.Contain("API credentials");

        Answer("""{"title":"Forbidden"}""", HttpStatusCode.Forbidden);
        var own = await service.RunAsync(Request("GET /api/skole/v1/utdanning/code-lists", expect: "status: 403", query: null) with { OwnSignIn = true }, default);
        own.Outcome.Should().Be(ApiCaseOutcome.Passed, "«Egen» sends the call with the tester's sign-in to show the 403");
        _handler.LastRequest.Should().NotBeNull();
    }

    // ── 2026-12-12 (final hardening): held for sign-in, unreachable target, both recorded as Blocked on the testplan ──

    private (ApiCaseDirectRunService Service, Mock<IApiCaseResultRecorder> Recorder) WithRecorder()
    {
        var recorder = new Mock<IApiCaseResultRecorder>();
        recorder.Setup(r => r.RecordAsync(It.IsAny<Guid>(), It.IsAny<ApiCaseRunResult>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return (new ApiCaseDirectRunService(_execution, _store, _exchanges, new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(new ExecutionCredentialResolver(null, _credentials, new Mock<IHttpClientFactory>().Object), _credentials),
            recorder: recorder.Object), recorder);
    }

    [Fact]
    public async Task A_case_without_a_sign_in_to_an_environment_that_requires_one_is_held_and_never_sent()
    {
        var (service, recorder) = WithRecorder();
        var planId = Guid.NewGuid();

        var result = await service.RunAsync(Request("GET /api/autorisasjon/v1/users/me", expect: "status: 200", query: null)
            with { RequiresAuthentication = true, PlanId = planId.ToString() }, default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Cause.Should().Be(ApiCaseCause.SignInNotAvailable);
        result.Message.Should().Be(ApiTestPlans.NoSignInHeld);
        _handler.LastRequest.Should().BeNull("fail closed: nothing is sent without a sign-in");
        result.RecordedInPlan.Should().BeTrue();
        recorder.Verify(r => r.RecordAsync(planId, It.Is<ApiCaseRunResult>(x => ApiTestPlans.NotExecuted(x)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task With_an_API_credential_a_case_to_an_environment_that_requires_sign_in_is_sent()
    {
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Api-Key", Secret = "k" }, DateTimeOffset.UtcNow).Error.Should().BeNull();
        Answer("""{"ok":true}""");

        var result = await Service().RunAsync(Request("GET /api/autorisasjon/v1/users/me", expect: "status: 200", query: null) with { RequiresAuthentication = true }, default);

        result.Outcome.Should().Be(ApiCaseOutcome.Passed);
        _handler.LastRequest.Should().NotBeNull();
    }

    [Fact]
    public async Task An_unreachable_target_is_not_a_success_and_is_recorded_as_not_executed()
    {
        var (service, recorder) = WithRecorder();
        var planId = Guid.NewGuid();
        _handler.Respond = _ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known.");

        var result = await service.RunAsync(Request("GET /api/autorisasjon/v1/users/me", expect: "status: 200", query: null) with { PlanId = planId.ToString() }, default);

        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Cause.Should().Be(ApiCaseCause.Unreachable);
        result.Status.Should().BeNull("no HTTP answer");
        result.Message.Should().Contain("could not be reached").And.Contain("name could not be resolved");
        result.RecordedInPlan.Should().BeTrue();
        recorder.Verify(r => r.RecordAsync(planId, It.Is<ApiCaseRunResult>(x => x.Cause == ApiCaseCause.Unreachable), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_run_written_to_the_testplan_is_stored_as_recorded_so_the_panel_still_says_so_after_Refresh()
    {
        // 2026-12-12 (Kode67StandInTests): only the answer to «Kjør» carried RecordedInPlan; the stored run (read again by Refresh) did not.
        var (service, _) = WithRecorder();
        Answer("""{"ok":true}""");
        _credentials.Save(new() { EnvironmentId = "m2lb-qa", Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Api-Key", Secret = "k" }, DateTimeOffset.UtcNow).Error.Should().BeNull();

        var result = await service.RunAsync(Request("GET /api/autorisasjon/v1/users/me", expect: "status: 200", query: null) with { PlanId = Guid.NewGuid().ToString() }, default);

        result.Outcome.Should().Be(ApiCaseOutcome.Passed);
        result.RecordedInPlan.Should().BeTrue();
        _store.For("m2lb-qa").Should().ContainSingle(r => r.Id == result.Id).Which.RecordedInPlan.Should().BeTrue("Refresh reads the stored run");
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return Respond(request);
        }
    }
}
