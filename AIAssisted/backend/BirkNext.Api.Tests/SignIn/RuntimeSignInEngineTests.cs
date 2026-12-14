using System.Net;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.PerformanceTests;
using BirkNext.Api.Services.SignIn;
using BirkNext.ApiReview;
using BirkNext.BrowserAuthentication;
using BirkNext.ExecutionEvidence;
using BirkNext.LocalHttpsProxy;
using BirkNext.PerformanceTests;
using BirkNext.RuntimeAuthentication;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace BirkNext.Api.Tests.SignIn;

/// <summary>
/// 2026-12-14 (user: «Build common engine»): the one sign-in engine, per mode × credential kind — success with provenance, each specific blocked
/// reason, production blocked, no fallback, another account's token discarded — and the tools moved onto it (AQR review with Unattended, PTR
/// with an unattended token). Stand-ins only: no test reaches Microsoft Entra ID, QA or a browser.
/// </summary>
public sealed class RuntimeSignInEngineTests : IDisposable
{
    private const string Env = "m2lb-qa";
    private const string Fp = "fp-1";
    private const string App = "https://m2lbqa.example.no/";
    private const string Test = "testbruker01@example.no";
    private static readonly Uri Person = new("https://m2lbqa.example.no/api/person/graphql/");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-signin-" + Guid.NewGuid().ToString("N"));
    private readonly ApiServiceCredentialStore _service;
    private readonly TransientAuthenticatedApiContextStore _attended = new();
    private readonly FakeTokens _tokens = new();

    public RuntimeSignInEngineTests() => _service = new ApiServiceCredentialStore(Path.Combine(_dir, "credentials"));

    public void Dispose()
    {
        _attended.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private RuntimeSignInEngine Engine(bool withUnattended = true) =>
        new(new ExecutionCredentialResolver(_attended, _service, new Mock<IHttpClientFactory>().Object, unattendedTokens: withUnattended ? _tokens : null), _service, _attended,
            withUnattended ? _tokens : null);

    private static ApiSignInRequest Request(RuntimeAuthenticationMode mode, string type = "QA") => new()
    {
        EnvironmentId = Env, EnvironmentType = type, TargetUrl = App, Mode = mode, ProfileId = Env, ContextFingerprint = Fp,
    };

    private static string Jwt(string account, int minutes = 60) =>
        BearerTokenInspector.BuildUnsignedJwt(new { preferred_username = account, exp = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds() });

    private void SignInAttended() =>
        AttendedProxyCredential.Capture(_attended, Env, Fp, Person.Host, ApprovedHostSet.Create(App, null), Jwt("tester@example.no"), DateTimeOffset.UtcNow.AddMinutes(30), "JWT",
            observedPath: Person.AbsolutePath);

    // ── Unattended ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Unattended_signs_in_as_the_test_identity_with_provenance()
    {
        _tokens.Token = Jwt(Test);
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(RuntimeAuthenticationMode.Unattended), message, default);
        applied.Applied.Should().BeTrue(applied.Problem);
        message.Headers.Authorization!.Scheme.Should().Be("Bearer");
        applied.Headers.Should().Equal("Authorization");
        applied.Provenance.Should().Be($"unattended-login:{Env}");
        applied.Identity.Should().Be(Test);
        applied.ToString().Should().NotContain(_tokens.Token!, "the value never leaves the request");
    }

    [Theory]
    [InlineData(ApiSignInBlock.UnattendedNotValidated, "Unattended sign-in not validated (Not verified): validate it in Target Environments")]
    [InlineData(ApiSignInBlock.BlockedByEntra, "Blocked by Entra: MFA registration.")]
    [InlineData(ApiSignInBlock.OtherApplication, "never used for another application")]
    public async Task Unattended_that_cannot_sign_in_says_the_specific_reason_and_sets_nothing(ApiSignInBlock block, string reason)
    {
        _tokens.Applies = new(false, reason, null, true) { Block = block };
        _tokens.Token = Jwt(Test);
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(RuntimeAuthenticationMode.Unattended), message, default);
        applied.Block.Should().Be(block);
        applied.Problem.Should().Contain(reason);
        message.Headers.Authorization.Should().BeNull();
        _tokens.Fetches.Should().Be(0, "no token is fetched while the sign-in is not usable");
    }

    [Fact]
    public async Task The_unattended_state_texts_name_the_cause()
    {
        UnattendedApiTokenProvider.Describe(new UnattendedLoginView { Configured = false }, null).Block.Should().Be(ApiSignInBlock.UnattendedNotConfigured);
        var notValidated = UnattendedApiTokenProvider.Describe(new UnattendedLoginView { Configured = true, Enabled = true, State = UnattendedLoginState.NotVerified, StateLabel = "Not verified" }, null);
        notValidated.Block.Should().Be(ApiSignInBlock.UnattendedNotValidated);
        notValidated.Reason.Should().StartWith("Unattended sign-in not validated");
        var entra = UnattendedApiTokenProvider.Describe(new UnattendedLoginView
        {
            Configured = true, Enabled = true, State = UnattendedLoginState.ValidationFailed,
            LastValidation = new UnattendedLoginValidation(UnattendedLoginOutcome.MfaRegistrationRequired, "", DateTimeOffset.UtcNow, true, 10),
        }, null);
        entra.Block.Should().Be(ApiSignInBlock.BlockedByEntra);
        entra.Reason.Should().StartWith("Blocked by Entra: MFA registration");
        var ready = UnattendedApiTokenProvider.Describe(new UnattendedLoginView { Configured = true, Enabled = true, State = UnattendedLoginState.Ready, TestIdentity = Test }, null);
        ready.Applies.Should().BeTrue();
        ready.Identity.Should().Be(Test);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task No_token_for_an_API_is_named_by_its_area()
    {
        _tokens.Problem = "Unattended login signed in, but the application sent no API call with a sign-in to m2lbqa.example.no within 20 seconds.";
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(RuntimeAuthenticationMode.Unattended), message, default);
        applied.Block.Should().Be(ApiSignInBlock.NoTokenForApi);
        applied.Problem.Should().StartWith("No token for /api/person:");
        message.Headers.Authorization.Should().BeNull();
    }

    [Fact]
    public async Task A_token_for_another_account_is_discarded_and_never_sent()
    {
        _tokens.Token = Jwt("ajay@example.no");
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(RuntimeAuthenticationMode.Unattended), message, default);
        applied.Block.Should().Be(ApiSignInBlock.WrongAccount);
        applied.Problem.Should().Contain("another account").And.Contain("discarded");
        message.Headers.Authorization.Should().BeNull();
        _tokens.Forgotten.Should().BeTrue("held tokens are forgotten so the next run signs in again");
    }

    [Fact]
    public async Task The_selected_mode_is_honoured_without_fallback()
    {
        SignInAttended();
        _tokens.Applies = new(false, "Unattended sign-in not validated (Not verified).", null, true) { Block = ApiSignInBlock.UnattendedNotValidated };
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(RuntimeAuthenticationMode.Unattended), message, default);
        applied.Applied.Should().BeFalse("an attended session exists, but Unattended was chosen");
        message.Headers.Authorization.Should().BeNull();
        Engine().Check(Request(RuntimeAuthenticationMode.Auto), Person).Block.Should().Be(ApiSignInBlock.ModeNotChosen, "the engine never chooses a mode");
    }

    // ── Attended ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Attended_uses_the_proxy_session_or_says_which_page_to_open()
    {
        var missing = Engine().Check(Request(RuntimeAuthenticationMode.Attended), Person);
        missing.Block.Should().Be(ApiSignInBlock.AttendedNoSession);
        missing.Reason.Should().Be("Attended: start the Local HTTPS proxy and open https://m2lbqa.example.no/person in the dedicated browser, signed in; BirkNext then has your sign-in for /api/person.");

        SignInAttended();
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(RuntimeAuthenticationMode.Attended), message, default);
        applied.Applied.Should().BeTrue(applied.Problem);
        applied.Provenance.Should().StartWith($"attended-session:{Env}#g");
        _tokens.Fetches.Should().Be(0);
    }

    // ── Service credential ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Service_credential_uses_the_api_area_key_or_says_none_is_configured()
    {
        var none = Engine().Check(Request(RuntimeAuthenticationMode.ServiceCredential), Person);
        none.Block.Should().Be(ApiSignInBlock.NoServiceCredential);
        none.Reason.Should().Contain("/api/person").And.Contain("API credentials");

        _service.Save(new ApiServiceCredentialSave { EnvironmentId = Env, Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Api-Key", Secret = "k-123", ApiArea = "/api/person" },
            DateTimeOffset.UtcNow).Error.Should().BeNull();
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(RuntimeAuthenticationMode.ServiceCredential), message, default);
        applied.Applied.Should().BeTrue(applied.Problem);
        applied.Headers.Should().Equal("X-Api-Key");
        applied.Provenance.Should().StartWith($"api-credential:{Env}:ApiKey:v1@/api/person");
        message.Headers.Authorization.Should().BeNull();
    }

    // ── Production and refusals ────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(RuntimeAuthenticationMode.Attended)]
    [InlineData(RuntimeAuthenticationMode.Unattended)]
    [InlineData(RuntimeAuthenticationMode.ServiceCredential)]
    public async Task Production_is_never_signed_in_to(RuntimeAuthenticationMode mode)
    {
        SignInAttended();
        _tokens.Token = Jwt(Test);
        using var message = new HttpRequestMessage(HttpMethod.Post, Person);
        var applied = await Engine().ApplyAsync(Request(mode, type: "Production"), message, default);
        applied.Block.Should().Be(ApiSignInBlock.ProductionBlocked);
        applied.Problem.Should().StartWith("Production is never signed in to");
        message.Headers.Authorization.Should().BeNull();
        Engine().Prepare(new ExecutionRunRequest { EnvironmentId = Env, EnvironmentType = "Production", TargetUrl = App, Authentication = ExecutionAuthenticationKind.UnattendedLogin }, Person)
            .Problem.Should().StartWith("Production is never signed in to", "execution runs, Contract Testing and Gateway Review get the same rule");
    }

    [Fact]
    public void Refusals_say_what_they_mean()
    {
        RuntimeSignInEngine.RefusalReason(403).Should().StartWith("403 = role, not sign-in");
        RuntimeSignInEngine.RefusalReason(401).Should().StartWith("401 = sign-in refused");
        RuntimeSignInEngine.RefusalReason(500).Should().BeNull();
    }

    [Fact]
    public void Mode_readiness_is_the_same_answer_for_every_tool()
    {
        _tokens.Applies = new(true, "ok", Test, true);
        Engine().CheckMode(Request(RuntimeAuthenticationMode.Unattended)).Ready.Should().BeTrue();
        Engine().CheckMode(Request(RuntimeAuthenticationMode.ServiceCredential)).Block.Should().Be(ApiSignInBlock.NoServiceCredential);
        Engine().CheckMode(Request(RuntimeAuthenticationMode.Attended)).Block.Should().Be(ApiSignInBlock.AttendedNoSession);
        Engine(withUnattended: false).CheckMode(Request(RuntimeAuthenticationMode.Unattended)).Block.Should().Be(ApiSignInBlock.NotAvailable);
    }

    [Fact]
    public void The_engine_delivers_every_mode_the_capability_table_promises_for_api_credentials()
    {
        foreach (var mode in new[] { RuntimeAuthenticationMode.Attended, RuntimeAuthenticationMode.Unattended, RuntimeAuthenticationMode.ServiceCredential, RuntimeAuthenticationMode.None })
        {
            RuntimeSignInCapabilities.Support(RuntimeCredentialKind.ApiCredential, mode).Should().Be(RuntimeAuthenticationSupport.Supported);
            Engine().Check(Request(mode), Person).Block.Should().NotBe(ApiSignInBlock.ModeNotChosen, $"{mode} is a mode the engine signs in with");
        }
    }

    // ── Tools on the engine ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Api_review_with_unattended_runs_authenticated_checks_signed_in_by_the_engine()
    {
        _tokens.Token = Jwt(Test);
        var handler = new Recorder();
        using var execution = new AuthenticatedApiExecutionService(new Mock<ILocalHttpsProxySessionAccess>().Object, _attended, Options.Create(new LocalHttpsProxyOptions()), handler);
        var gateway = new AuthenticatedReviewGateway(execution, new Mock<ILocalHttpsProxyStatusQuery>().Object, signIn: Engine());
        var identity = new AuthenticatedReviewIdentity(AuthenticatedTestingMethod.LocalHttpsProxy, Env, Fp)
            { SignIn = RuntimeAuthenticationMode.Unattended, TargetUrl = App, EnvironmentType = "QA" };

        var capabilities = gateway.Resolve(identity);
        capabilities.AuthenticatedApi.Should().BeTrue(capabilities.Reason);
        var request = new ApiReviewRunRequest { Environment = new ApiReviewEnvironmentSnapshot { AuthenticatedTestingMethod = AuthenticatedTestingMethod.LocalHttpsProxy }, AuthenticationMode = RuntimeAuthenticationMode.Unattended };
        ApiReviewEngine.ResolveAccess(new ApiReviewTarget { TargetId = "t", Scheme = "https", Host = Person.Host, AuthRequired = true }, request, capabilities).Mode
            .Should().Be(ApiReviewAccessMode.AuthenticatedHttp);

        var outcome = await gateway.ExecuteRestAsync(identity, "GET", "https://m2lbqa.example.no/api/person/v1/me");
        outcome.Status.Should().Be(AuthenticatedExecutionStatus.Executed, outcome.Message);
        outcome.Mode.Should().Be(ReviewExecutionMode.AuthenticatedViaSignInEngine);
        handler.Authorization.Should().Be("Bearer " + _tokens.Token);
    }

    [Fact]
    public async Task Api_review_with_unattended_that_cannot_sign_in_is_blocked_with_the_engine_reason()
    {
        _tokens.Applies = new(false, "Blocked by Entra: MFA registration.", null, true) { Block = ApiSignInBlock.BlockedByEntra };
        using var execution = new AuthenticatedApiExecutionService(new Mock<ILocalHttpsProxySessionAccess>().Object, _attended, Options.Create(new LocalHttpsProxyOptions()), new Recorder());
        var gateway = new AuthenticatedReviewGateway(execution, new Mock<ILocalHttpsProxyStatusQuery>().Object, signIn: Engine());
        var identity = new AuthenticatedReviewIdentity(AuthenticatedTestingMethod.LocalHttpsProxy, Env, Fp) { SignIn = RuntimeAuthenticationMode.Unattended, TargetUrl = App, EnvironmentType = "QA" };
        var capabilities = gateway.Resolve(identity);
        var (mode, reason, _) = ApiReviewEngine.ResolveAccess(new ApiReviewTarget { TargetId = "t", Scheme = "https", Host = Person.Host, AuthRequired = true },
            new ApiReviewRunRequest { AuthenticationMode = RuntimeAuthenticationMode.Unattended }, capabilities);
        mode.Should().Be(ApiReviewAccessMode.Unavailable);
        reason.Should().Contain("Blocked by Entra: MFA registration");
        (await gateway.ExecuteRestAsync(identity, "GET", "https://m2lbqa.example.no/api/person/v1/me")).Status.Should().NotBe(AuthenticatedExecutionStatus.Executed);
    }

    [Fact]
    public async Task Performance_runs_lease_an_unattended_token_in_memory_only()
    {
        _tokens.Token = Jwt(Test, minutes: 90);
        var d = new PerformanceTestDefinition
        {
            Id = "def", EnvironmentId = Env, TargetOrigin = "https://m2lbqa.example.no", EnvironmentType = "QA", AuthenticationReference = PerformanceScenarioRuntime.TargetEnvironmentApiCredential,
            Workload = new() { SteadyStateSeconds = 300 },
            Scenario = new() { Steps = [new HttpPerformanceStep { Id = "s1", Name = "me", Method = "GET", RelativePath = "/api/person/v1/me", ExpectedStatusCodes = [200],
                Source = new() { ObservedAuthentication = "Authenticated requests observed by Endpoint Discovery" } }] },
        };
        var identity = new AuthenticatedReviewIdentity(AuthenticatedTestingMethod.LocalHttpsProxy, Env, Fp) { SignIn = RuntimeAuthenticationMode.Unattended, TargetUrl = App, EnvironmentType = "QA" };
        PerformanceApiCredential.Problem(null, d, Env, identity, DateTimeOffset.UtcNow, Engine()).Should().BeNull("Readiness checks the same engine");
        var (credential, problem) = await PerformanceApiCredential.LeaseAsync(null, d, Env, identity, DateTimeOffset.UtcNow, Engine());
        problem.Should().BeNull();
        credential!.Token.Should().Be(_tokens.Token);
        credential.ToString().Should().NotContain(_tokens.Token!);

        _tokens.Token = Jwt(Test, minutes: 3);
        var (_, tooShort) = await PerformanceApiCredential.LeaseAsync(null, d, Env, identity, DateTimeOffset.UtcNow, Engine());
        tooShort.Should().Contain("before the run would end");
    }

    [Fact]
    public void Production_is_production_like_for_every_tool_that_offers_targets()
    {
        Engine().IsProductionLike(Request(RuntimeAuthenticationMode.None, type: "Production")).Should().BeTrue();
        Engine().IsProductionLike(Request(RuntimeAuthenticationMode.None)).Should().BeFalse();
    }

    // ── Stand-ins ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class FakeTokens : IUnattendedApiTokens
    {
        public UnattendedApiTokenProvider.Applicability Applies { get; set; } = new(true, "Unattended sign-in is validated.", Test, true);
        public string? Token { get; set; }
        public string? Problem { get; set; }
        public int Fetches { get; private set; }
        public bool Forgotten { get; private set; }
        public UnattendedApiTokenProvider.Applicability For(string targetUrl) => Applies;
        public Task<(string? Token, string? Problem)> GetAsync(string targetUrl, Uri api, CancellationToken ct)
        {
            Fetches++;
            return Task.FromResult(Token is null ? ((string?)null, Problem ?? "no token") : (Token, (string?)null));
        }
        public bool? SignedInAs(Guid objectId) => null;
        public void Forget() => Forgotten = true;
        public string? TestIdentity() => Test;
    }

    private sealed class Recorder : HttpMessageHandler
    {
        public string? Authorization { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") });
        }
    }
}
