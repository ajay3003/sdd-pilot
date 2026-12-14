using System.Text;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.ExecutionEvidence;
using BirkNext.TestPlanning;
using FluentAssertions;
using Moq;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-10, from a real run in the tester's M2LB QA session: the proxy kept one bearer per environment (the newest, from /api/autorisasjon),
/// and /api/person refused it («The audience '(null)' is invalid»). The store now also keeps the newest bearer per API area and applies the one
/// the application used for that API. Also: a refused request never passes «no GraphQL error», an empty answer fails a field check, and the
/// sign-in follows System Settings, saying why when it is not available.
/// </summary>
public sealed class SignInPerApiTests
{
    private const string Fp = "fp-1";
    private static readonly ApprovedHostSet Hosts = ApprovedHostSet.Create("https://m2lbqa.example.no/", null);

    private static string Jwt(string audience) =>
        "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes($$"""{"aud":"{{audience}}","exp":4102444800}""")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";

    private static string? Applied(TransientAuthenticatedApiContextStore store, string url)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, url);
        return ((ITransientCredentialSink)store).TryApply("qa", Fp, message) ? message.Headers.Authorization!.Parameter : null;
    }

    [Fact]
    public void The_proxy_applies_the_bearer_the_application_used_for_that_API_and_the_newest_one_elsewhere()
    {
        var store = new TransientAuthenticatedApiContextStore();
        var sink = (ITransientCredentialSink)store;
        var person = Jwt("api://person");
        var autorisasjon = Jwt("api://autorisasjon");
        sink.Store("qa", Fp, "m2lbqa.example.no", Hosts, person, DateTimeOffset.UtcNow.AddMinutes(30), "JWT", observedPath: "/api/person/graphql/");
        sink.Store("qa", Fp, "m2lbqa.example.no", Hosts, autorisasjon, DateTimeOffset.UtcNow.AddMinutes(30), "JWT", observedPath: "/api/autorisasjon/graphql");

        Applied(store, "https://m2lbqa.example.no/api/person/graphql/").Should().Be(person, "the person API gets the token the application used for it");
        Applied(store, "https://m2lbqa.example.no/api/autorisasjon/graphql").Should().Be(autorisasjon);
        Applied(store, "https://m2lbqa.example.no/api/skole/graphql/").Should().Be(autorisasjon, "an API not seen yet gets the newest token, as before");
        Applied(store, "https://elsewhere.example.no/api/person/graphql/").Should().BeNull("never outside the approved hosts");

        store.Invalidate("qa");
        Applied(store, "https://m2lbqa.example.no/api/person/graphql/").Should().BeNull("invalidating the environment wipes every area too");
    }

    [Theory]
    [InlineData("m2lbqa.example.no", "/api/person/graphql/", "m2lbqa.example.no/api/person")]
    [InlineData("M2LBQA.example.no", "/API/Skole/v1/reports?x=1", "m2lbqa.example.no/api/skole")]
    [InlineData("host", "/graphql", "host/graphql")]
    [InlineData("host", "", null)]
    public void An_API_area_is_the_host_and_the_first_two_path_segments(string host, string path, string? area) =>
        TransientAuthenticatedApiContextStore.Area(host, path).Should().Be(area);

    [Fact]
    public void A_refused_request_never_passes_no_GraphQL_error_and_an_empty_answer_fails_a_field_check()
    {
        var checks = ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("ingen feil; data.x.readable = true"), 401, "", true, []);
        checks[0].Should().Match<ApiCaseCheck>(c => c.Passed == false && c.Detail.Contains("HTTP 401"));
        checks[1].Should().Match<ApiCaseCheck>(c => c.Passed == false && c.Detail.Contains("no body"));
        ApiCaseRunner.Evaluate(ApiCaseSpec.ParseExpectations("ingen feil"), 200, "{}", true, []).Single().Passed.Should().BeTrue();
    }

    [Fact]
    public void System_Settings_decide_the_sign_in_and_an_unattended_login_that_is_on_but_not_ready_never_falls_back_to_the_tester()
    {
        var ready = new UnattendedApiTokenProvider.Applicability(true, "Unattended login is ready.", "testbruker01@example.no", SwitchedOn: true);
        var notReady = new UnattendedApiTokenProvider.Applicability(false, "Unattended login is not ready (Not verified).", null, SwitchedOn: true);
        var off = new UnattendedApiTokenProvider.Applicability(false, "Unattended login is not ready (Disabled).", null, SwitchedOn: false);

        BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseSignIn(ExecutionAuthenticationKind.ClientCredentials, ready, true).Kind.Should().Be(ExecutionAuthenticationKind.ClientCredentials);
        BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseSignIn(null, ready, true).Should().Be((ExecutionAuthenticationKind.UnattendedLogin, "unattended login (testbruker01@example.no)", (string?)null));
        var stopped = BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseSignIn(null, notReady, attendedActive: true);
        stopped.Kind.Should().Be(ExecutionAuthenticationKind.UnattendedLogin);
        stopped.NotPossible.Should().Contain("Not verified").And.Contain("System Settings");
        BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseSignIn(null, off, true).Kind.Should().Be(ExecutionAuthenticationKind.AttendedSession);
        BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseSignIn(null, off, false).Kind.Should().Be(ExecutionAuthenticationKind.None);
        BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseSignIn(null, null, true).Kind.Should().Be(ExecutionAuthenticationKind.AttendedSession);
    }

    [Fact]
    public void Contract_Testing_offers_the_unattended_login_as_its_own_sign_in()
    {
        ExecutionCredentialResolver.Label(ExecutionAuthenticationKind.UnattendedLogin).Should().Contain("unattended login");
        var resolver = new ExecutionCredentialResolver(null, null, new Mock<IHttpClientFactory>().Object);
        resolver.Prepare(new ExecutionRunRequest { EnvironmentId = "qa", Authentication = ExecutionAuthenticationKind.UnattendedLogin, TargetUrl = "https://m2lbqa.example.no/" },
            new Uri("https://m2lbqa.example.no")).Problem.Should().Contain("not available");
        ((int)ExecutionAuthenticationKind.UnattendedLogin).Should().Be(4, "appended: stored values keep their numbers");
    }

    [Fact]
    public void The_cache_lifetime_comes_from_the_token_s_exp_and_an_unreadable_token_has_none()
    {
        UnattendedApiTokenProvider.Expiry(Jwt("x")).Should().Be(DateTimeOffset.FromUnixTimeSeconds(4102444800));
        UnattendedApiTokenProvider.Expiry("not-a-jwt").Should().BeNull();
        UnattendedApiTokenProvider.Area(new Uri("https://m2lbqa.example.no/api/person/graphql/")).Should().Be("m2lbqa.example.no/api/person");
    }

    /// <summary>2026-12-10: the application page that makes the application call an API area (M2LB: /api/person → /person).</summary>
    [Fact]
    public void Area_page_is_the_applications_own_page_for_the_API()
    {
        UnattendedApiTokenProvider.AreaPage("https://m2lbqa.example.no/", new Uri("https://m2lbqa.example.no/api/person/graphql/")).Should().Be("https://m2lbqa.example.no/person");
        UnattendedApiTokenProvider.AreaPage("https://m2lbqa.example.no", new Uri("https://m2lbqa.example.no/api/skole/v1/utdanning/code-lists")).Should().Be("https://m2lbqa.example.no/skole");
        UnattendedApiTokenProvider.AreaPage("https://m2lbqa.example.no", new Uri("https://api.other.no/api/person/graphql")).Should().BeNull("another host has no page in the application");
        UnattendedApiTokenProvider.AreaPage("https://m2lbqa.example.no", new Uri("https://m2lbqa.example.no/api")).Should().BeNull();
    }
}
