using System.Net;
using System.Text;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.TestData;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestData;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-11 (Kode 6/7 page → API Quality Review; replaces Kode67QuickRunTests and the probe part of SecurityClassificationReviewTests):
/// «Kjør som» runs a case as a case handler from Test Data — locally with the development login (brukerId as token), elsewhere only when the
/// run's own sign-in is that person (else nothing is sent and the reason names the person) — and the anti-disclosure check («samme svar som et
/// barn som ikke finnes») sends the case again with a nonexistent id and compares the answers. Never a stored password or token.
/// </summary>
public sealed class ApiCaseRunAsTests : IDisposable
{
    private const string Host = "m2lb.qa.example.no";
    private const string Query = "query GetBarn($id: UUID!) { getBarn(id: $id) { id } }";
    private const string Graded = "89a50460-0000-4000-8000-000000000108";
    private static readonly Guid HandlerA = Guid.Parse("39da1fb0-e5f9-4ef0-ac12-b7517bb63822");
    private static readonly Guid HandlerB = Guid.Parse("4c3ff654-dd13-46ab-982e-431860c833ef");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "birknext-run-as-" + Guid.NewGuid().ToString("N"));
    private readonly Handler _handler = new();
    private readonly TransientAuthenticatedApiContextStore _attended = new();
    private readonly AuthenticatedApiExecutionService _execution;
    private readonly ApiCaseRunStore _store;
    private readonly ApiServiceCredentialStore _credentials;
    private readonly AuthoredTestDataStore _testData;

    public ApiCaseRunAsTests()
    {
        _execution = new(new Mock<ILocalHttpsProxySessionAccess>().Object, _attended, Options.Create(new LocalHttpsProxyOptions()), _handler);
        _store = new ApiCaseRunStore(_directory);
        _credentials = new ApiServiceCredentialStore(Path.Combine(_directory, "credentials"));
        _testData = new AuthoredTestDataStore(Path.Combine(_directory, "testdata"));
        _testData.Create(new TestDataResourceDraft
        {
            Alias = "kode67-saksbehandlere", Label = "Saksbehandlere",
            Content = new()
            {
                Kind = TestDataResourceKind.Dataset,
                Rows =
                [
                    new("saksbehandler-a", [new("navn", TestDataPrimitive.String, "Saksbehandler A – gradert tilgang"), new("brukerId", TestDataPrimitive.String, HandlerA.ToString())]),
                    new("saksbehandler-b", [new("navn", TestDataPrimitive.String, "Saksbehandler B – uten gradert tilgang"), new("brukerId", TestDataPrimitive.String, HandlerB.ToString())]),
                ],
            },
        }).Outcome.Should().Be(AuthoredTestDataStore.Outcome.Saved);
    }

    public void Dispose()
    {
        _execution.Dispose();
        _attended.Dispose();
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private ApiCaseDirectRunService Service(IApiCaseResultRecorder? recorder = null) => new(_execution, _store, new ApiCaseExchangeStore(),
        new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(new ExecutionCredentialResolver(_attended, _credentials, new Mock<IHttpClientFactory>().Object), _credentials, _attended), _attended, _testData, recorder: recorder);

    private static ApiCaseDirectRunRequest Request(string? runAs, string expect = "ingen feil", string host = Host, string environment = "QA") => new()
    {
        ProfileId = "m2lb-qa", ContextFingerprint = "fp-1", EnvironmentType = environment, TargetUrl = $"https://{host}/", ApprovedHosts = [host],
        PlanId = Guid.NewGuid().ToString(), PlanName = "Kode 6/7 API", CaseId = "K67-API-04", CaseTitle = "Saksbehandler B ser ikke kode 6-barn",
        Operation = "POST /api/person/graphql getBarn", Changes = $"id = {Graded}", Expect = expect, GraphQlQuery = Query, GraphQlVariables = "{}", RunAs = runAs,
    };

    private static string Jwt(Guid oid) =>
        "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes($$"""{"oid":"{{oid}}","aud":"api://person","exp":4102444800}""")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";

    private void SignInAs(Guid oid) =>
        ((ITransientCredentialSink)_attended).Store("m2lb-qa", "fp-1", Host, ApprovedHostSet.Create($"https://{Host}/", null), Jwt(oid), DateTimeOffset.UtcNow.AddMinutes(30), "JWT",
            "hash", observedPath: "/api/person/graphql");

    [Fact]
    public async Task Locally_the_case_handlers_brukerId_is_the_token_and_the_result_names_the_person()
    {
        _handler.Respond = _ => Json("""{"data":{"getBarn":null}}""");

        var result = await Service().RunAsync(Request("kode67-saksbehandlere/saksbehandler-b", host: "m2lb.dev.example.no", environment: "Local"), default);

        _handler.Requests.Should().ContainSingle();
        _handler.Requests[0].Authorization.Should().Be($"Bearer {HandlerB}");
        result.Outcome.Should().Be(ApiCaseOutcome.Passed, result.Message);
        result.RunAs.Should().Be("Saksbehandler B – uten gradert tilgang");
        result.SignIn.Should().Contain("local development login");
    }

    [Fact]
    public async Task In_QA_without_a_sign_in_for_the_person_nothing_is_sent_and_the_reason_names_the_person()
    {
        var result = await Service().RunAsync(Request("{testdata:kode67-saksbehandlere/saksbehandler-b}"), default);

        _handler.Requests.Should().BeEmpty();
        result.Outcome.Should().Be(ApiCaseOutcome.Refused);
        result.Cause.Should().Be(ApiCaseCause.SignInNotAvailable);
        result.Message.Should().Contain("Saksbehandler B").And.Contain("Authentication").And.Contain("never stores a password or token");
    }

    [Fact]
    public async Task A_sign_in_as_another_person_is_refused_before_anything_is_sent()
    {
        SignInAs(HandlerA);

        var result = await Service().RunAsync(Request("kode67-saksbehandlere/saksbehandler-b"), default);

        _handler.Requests.Should().BeEmpty("the token was A's, and the case runs as B");
        result.Cause.Should().Be(ApiCaseCause.WrongIdentity);
        result.Message.Should().Contain("Saksbehandler B").And.Contain("another person");
        result.Message.Should().NotContain("eyJ", "a token never appears in a result");
    }

    [Fact]
    public async Task A_sign_in_as_the_person_is_used()
    {
        SignInAs(HandlerB);
        _handler.Respond = _ => Json("""{"data":{"getBarn":null}}""");

        var result = await Service().RunAsync(Request("kode67-saksbehandlere/saksbehandler-b"), default);

        _handler.Requests.Should().ContainSingle();
        _handler.Requests[0].Authorization.Should().Be($"Bearer {Jwt(HandlerB)}");
        result.Outcome.Should().Be(ApiCaseOutcome.Passed, result.Message);
        result.RunAs.Should().Be("Saksbehandler B – uten gradert tilgang");
    }

    /// <summary>
    /// 2026-12-13 (Kode67StandInTests, 2 of 10 runs): the application calls its APIs in parallel with the person's token, so the proxy stores the
    /// sign-in several times at once. Before the fix one of those stores could leave /api/person with a wiped (all-zero) token, and the run as that
    /// same person was refused as «another person». The parallel store is forced into the window (see
    /// TransientAuthenticatedApiContextStoreTests.A_parallel_sign_in_with_the_same_token_never_leaves_an_API_area_with_a_wiped_token).
    /// </summary>
    [Fact]
    public async Task A_run_after_parallel_sign_ins_of_the_person_is_sent_as_that_person()
    {
        var sink = (ITransientCredentialSink)_attended;
        var scope = ApprovedHostSet.Create($"https://{Host}/", null);
        using var ready = new ManualResetEventSlim();
        var second = Task.Run(() =>
        {
            ready.Set();
            var spin = new SpinWait();
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (_attended.Describe("m2lb-qa", "fp-1") is null && DateTime.UtcNow < deadline) spin.SpinOnce(-1);
            sink.Store("m2lb-qa", "fp-1", Host, scope, Jwt(HandlerB), DateTimeOffset.UtcNow.AddMinutes(30), "JWT", "hash", "/api/skole/graphql/");
        });
        ready.Wait();
        sink.Store("m2lb-qa", "fp-1", Host, scope, Jwt(HandlerB), DateTimeOffset.UtcNow.AddMinutes(30), "JWT", "hash", "/api/person/graphql/" + new string('x', 16_000_000));
        await second;
        _handler.Respond = _ => Json("""{"data":{"getBarn":null}}""");

        var result = await Service().RunAsync(Request("kode67-saksbehandlere/saksbehandler-b"), default);

        result.Cause.Should().NotBe(ApiCaseCause.WrongIdentity, result.Message);
        _handler.Requests.Should().ContainSingle();
        _handler.Requests[0].Authorization.Should().Be($"Bearer {Jwt(HandlerB)}");
        result.Outcome.Should().Be(ApiCaseOutcome.Passed, result.Message);
    }

    [Fact]
    public async Task A_missing_Test_Data_row_is_said_and_nothing_is_sent()
    {
        var result = await Service().RunAsync(Request("kode67-saksbehandlere/tilgangsforvalter-c"), default);

        _handler.Requests.Should().BeEmpty();
        result.Cause.Should().Be(ApiCaseCause.CaseIncomplete);
        result.Message.Should().Contain("has no row «tilgangsforvalter-c»");
    }

    /// <summary>The Kode 6/7 rule: an unauthorized graded child answers exactly like a nonexistent id.</summary>
    [Fact]
    public async Task Anti_disclosure_passes_when_the_graded_child_answers_like_a_nonexistent_id()
    {
        _handler.Respond = _ => Json("""{"data":{"getBarn":null}}""");

        var result = await Service().RunAsync(Request("kode67-saksbehandlere/saksbehandler-b", "samme svar som et barn som ikke finnes", "m2lb.dev.example.no", "Local"), default);

        _handler.Requests.Should().HaveCount(2, "the case, then the same call with a nonexistent id");
        _handler.Requests[1].Body.Should().NotContain(Graded);
        _handler.Requests[1].Authorization.Should().Be($"Bearer {HandlerB}", "same person both times");
        result.Checks.Should().ContainSingle(c => c.Label == ApiCaseAntiDisclosure.Label && c.Passed == true);
        result.Outcome.Should().Be(ApiCaseOutcome.Passed, result.Message);
    }

    [Fact]
    public async Task Anti_disclosure_fails_when_the_answers_tell_the_child_exists()
    {
        _handler.Respond = r => r.Body!.Contains(Graded)
            ? Json("""{"data":{"getBarn":null},"errors":[{"message":"Not authorized","extensions":{"code":"AUTH_NOT_AUTHORIZED"}}]}""")
            : Json("""{"data":{"getBarn":null}}""");

        var result = await Service().RunAsync(Request("kode67-saksbehandlere/saksbehandler-b", "samme svar som et barn som ikke finnes", "m2lb.dev.example.no", "Local"), default);

        var check = result.Checks.Single(c => c.Label == ApiCaseAntiDisclosure.Label);
        check.Passed.Should().BeFalse();
        check.Detail.Should().Contain("AUTH_NOT_AUTHORIZED").And.Contain("existence can be inferred");
        result.Outcome.Should().Be(ApiCaseOutcome.Failed);
    }

    [Fact]
    public async Task A_judged_run_is_written_back_to_its_testplan_case()
    {
        var recorder = new Mock<IApiCaseResultRecorder>();
        recorder.Setup(r => r.RecordAsync(It.IsAny<Guid>(), It.IsAny<ApiCaseRunResult>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _handler.Respond = _ => Json("""{"data":{"getBarn":null}}""");
        var request = Request("kode67-saksbehandlere/saksbehandler-b", host: "m2lb.dev.example.no", environment: "Local");

        var result = await Service(recorder.Object).RunAsync(request, default);

        result.RecordedInPlan.Should().BeTrue();
        recorder.Verify(r => r.RecordAsync(Guid.Parse(request.PlanId!), It.Is<ApiCaseRunResult>(x => x.Outcome == ApiCaseOutcome.Passed && x.RunAs != null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Run_as_status_says_which_person_lacks_a_sign_in()
    {
        SignInAs(HandlerA);
        var statuses = Service().RunAsStatus(new("m2lb-qa", "fp-1", "QA", $"https://{Host}/",
            ["kode67-saksbehandlere/saksbehandler-a", "kode67-saksbehandlere/saksbehandler-b", "kode67-saksbehandlere/saksbehandler-b"]));

        statuses.Should().HaveCount(2);
        statuses[0].Ready.Should().BeTrue();
        statuses[1].Ready.Should().BeFalse();
        statuses[1].Reason.Should().Contain("No sign-in as Saksbehandler B");

        Service().RunAsStatus(new("m2lb-qa", null, "Local", "https://m2lb.dev.example.no/", ["kode67-saksbehandlere/saksbehandler-b"]))
            .Single().Ready.Should().BeTrue("locally the development login is the person");
    }

    [Theory]
    [InlineData("kode67-saksbehandlere/saksbehandler-b", "kode67-saksbehandlere/saksbehandler-b")]
    [InlineData("{testdata:kode67-saksbehandlere/saksbehandler-b/brukerId}", "kode67-saksbehandlere/saksbehandler-b")]
    [InlineData("«kode67-saksbehandlere/saksbehandler-a»", "kode67-saksbehandlere/saksbehandler-a")]
    [InlineData("Saksbehandler B", null)]
    [InlineData("", null)]
    public void Run_as_is_a_Test_Data_row(string value, string? reference) => ApiCaseRunAs.Parse(value)?.Reference.Should().Be(reference);

    [Fact]
    public void The_anti_disclosure_phrase_is_an_expectation_and_identical_answers_have_one_signature()
    {
        ApiCaseSpec.ParseExpectations("samme svar som et barn som ikke finnes; ingen feil").Select(e => e.Kind)
            .Should().Equal(ApiExpectationKind.SameAsNonexistent, ApiExpectationKind.NoGraphQlError);
        ApiCaseAntiDisclosure.Signature(200, """{"data":{"getBarn":null}}""", "getBarn")
            .Should().Be(ApiCaseAntiDisclosure.Signature(200, """{"data":{"getBarn":null}}""", "getBarn"));
        ApiCaseAntiDisclosure.Signature(200, """{"data":{"getBarn":{"id":"x"}}}""", "getBarn")
            .Should().NotBe(ApiCaseAntiDisclosure.Signature(200, """{"data":{"getBarn":null}}""", "getBarn"));
    }

    [Fact]
    public void A_token_is_for_a_person_by_its_oid_claim_only()
    {
        BearerTokenInspector.IsFor(Jwt(HandlerB), HandlerB).Should().BeTrue();
        BearerTokenInspector.IsFor(Jwt(HandlerB), HandlerA).Should().BeFalse();
        BearerTokenInspector.IsFor("opaque-token", HandlerB).Should().BeFalse();
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed record Sent(string? Authorization, string? Body);

    private sealed class Handler : HttpMessageHandler
    {
        public Func<Sent, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public List<Sent> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sent = new Sent(request.Headers.Authorization?.ToString(), request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
            Requests.Add(sent);
            return Respond(sent);
        }
    }
}
