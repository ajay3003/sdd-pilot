using System.Text;
using BirkNext.E2E.Runtime;
using BirkNext.E2E.Runtime.SignIn;
using FluentAssertions;

namespace BirkNext.E2E.Runtime.Tests;

/// <summary>
/// A stand-in Entra: a scripted list of screens. Each action moves to the next screen. It records what the sign-in typed and pressed, so a test
/// can prove that an MFA or proof-up screen is never answered. Never a real identity provider.
/// </summary>
public sealed class StandInEntra(params E2eSignInScreen[] screens) : IE2eSignInPage
{
    private int _index;
    public List<(E2eSignInAction Action, string? Value)> Actions { get; } = [];
    public Dictionary<string, string> Tokens { get; } = new(StringComparer.Ordinal);
    public string? Opened { get; private set; }

    public static E2eSignInScreen Username => new("https://login.microsoftonline.com/t/oauth2/v2.0/authorize", true, true, false, "Sign in", new HashSet<string>());
    public static E2eSignInScreen Password => new("https://login.microsoftonline.com/t/login", true, false, true, "Enter password", new HashSet<string>());
    public static E2eSignInScreen Kmsi => new("https://login.microsoftonline.com/t/kmsi", true, false, false, "Stay signed in?", new HashSet<string>());
    public static E2eSignInScreen App => new("https://m2lb-qa.example.no/", false, false, false, "M2LB", new HashSet<string>());
    public static E2eSignInScreen Entra(string text, params string[] markers) => new("https://login.microsoftonline.com/t/login", true, false, false, text, markers.ToHashSet());

    public Task GotoAsync(string url, CancellationToken ct) { Opened = url; return Task.CompletedTask; }
    public Task<E2eSignInScreen> ReadAsync(CancellationToken ct) => Task.FromResult(screens[Math.Min(_index, screens.Length - 1)]);
    public Task ActAsync(E2eSignInAction action, string? value, CancellationToken ct) { Actions.Add((action, value)); _index++; return Task.CompletedTask; }
    public Task<IReadOnlyDictionary<string, string>> ObservedTokensAsync(TimeSpan limit, CancellationToken ct) => Task.FromResult<IReadOnlyDictionary<string, string>>(Tokens);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public static string Jwt(string account) =>
        "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{{\"preferred_username\":\"{account}\"}}")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".x";
}

public sealed class E2eHiddenSignInTests
{
    private const string Account = "testbruker01@example.no";

    [Fact]
    public async Task Signs_in_with_username_then_password_answers_stay_signed_in_No_and_keeps_the_test_accounts_tokens()
    {
        var entra = new StandInEntra(StandInEntra.Username, StandInEntra.Password, StandInEntra.Kmsi, StandInEntra.App);
        entra.Tokens["/api/person"] = StandInEntra.Jwt("TestBruker01@example.no");

        var result = await new E2eHiddenSignIn(entra, Account, "hemmelig").SignInAsync("https://m2lb-qa.example.no", default);

        result.SignedIn.Should().BeTrue();
        entra.Actions.Should().Equal((E2eSignInAction.Username, Account), (E2eSignInAction.Password, "hemmelig"), (E2eSignInAction.StaySignedInNo, null));
        result.Tokens.Keys.Should().Equal("/api/person");
        result.Diagnostics.Should().NotContain(d => d.Contains("hemmelig"), "the password is never logged");
        result.Diagnostics[0].Should().Contain("prompt=login").And.Contain("login_hint");
    }

    [Theory]
    [InlineData("Approve sign in request", new[] { "idDiv_SAOTCAS_Title" }, E2eSignInStop.MfaPrompt)]
    [InlineData("Enter code", new[] { "idTxtBx_SAOTCC_OTC" }, E2eSignInStop.MfaPrompt)]
    [InlineData("Trenger mer informasjon", new[] { "idDiv_ProofUp_Title" }, E2eSignInStop.MfaRegistration)]
    [InlineData("Your organization needs more information to keep your account secure", new string[0], E2eSignInStop.MfaRegistration)]
    [InlineData("You cannot access this right now. Request Id: 0a1b2c3d-0000-1111-2222-333344445555", new string[0], E2eSignInStop.ConditionalAccess)]
    public async Task An_MFA_proof_up_or_Conditional_Access_screen_stops_the_sign_in_unanswered_and_names_the_cause(string text, string[] markers, E2eSignInStop stop)
    {
        var entra = new StandInEntra(StandInEntra.Username, StandInEntra.Password, StandInEntra.Entra(text, markers), StandInEntra.App);

        var result = await new E2eHiddenSignIn(entra, Account, "hemmelig").SignInAsync("https://m2lb-qa.example.no", default);

        result.SignedIn.Should().BeFalse();
        result.Stop.Should().Be(stop);
        entra.Actions.Select(a => a.Action).Should().Equal(E2eSignInAction.Username, E2eSignInAction.Password);
        result.Diagnostics.Last().Should().StartWith("Stoppet:");
        if (stop == E2eSignInStop.ConditionalAccess) result.Diagnostics.Should().Contain("Request Id 0a1b2c3d-0000-1111-2222-333344445555");
    }

    [Fact]
    public async Task A_token_for_another_account_is_never_used_and_the_other_account_is_masked()
    {
        var entra = new StandInEntra(StandInEntra.Username, StandInEntra.Password, StandInEntra.App);
        entra.Tokens["/api/person"] = StandInEntra.Jwt("ola.nordmann@example.org");

        var result = await new E2eHiddenSignIn(entra, Account, "hemmelig").SignInAsync("https://m2lb-qa.example.no", default);

        result.Stop.Should().Be(E2eSignInStop.OtherAccount);
        result.Tokens.Should().BeEmpty();
        string.Join(" ", result.Diagnostics).Should().Contain("a different account (@example.org)").And.NotContain("ola.nordmann");
    }

    [Fact]
    public async Task The_password_screen_shown_again_means_a_wrong_password()
    {
        var entra = new StandInEntra(StandInEntra.Username, StandInEntra.Password, StandInEntra.Password);
        (await new E2eHiddenSignIn(entra, Account, "feil").SignInAsync("https://x", default)).Stop.Should().Be(E2eSignInStop.WrongPassword);
    }

    [Fact]
    public async Task An_unknown_screen_stops_the_sign_in()
    {
        var entra = new StandInEntra(StandInEntra.Username, StandInEntra.Password, StandInEntra.Entra("Pick a passkey"));
        (await new E2eHiddenSignIn(entra, Account, "x").SignInAsync("https://x", default)).Stop.Should().Be(E2eSignInStop.UnknownScreen);
    }

    [Fact]
    public async Task No_API_call_after_sign_in_gives_no_token()
    {
        var entra = new StandInEntra(StandInEntra.Username, StandInEntra.Password, StandInEntra.App);
        (await new E2eHiddenSignIn(entra, Account, "x").SignInAsync("https://x", default)).Stop.Should().Be(E2eSignInStop.NoApiCall);
    }

    [Fact]
    public async Task The_token_source_signs_in_once_and_falls_back_to_another_areas_token()
    {
        var calls = 0;
        var source = new E2eSignInTokenSource(_ =>
        {
            calls++;
            return Task.FromResult(new E2eSignInResult(true, E2eSignInStop.None, "ok", new Dictionary<string, string> { ["/api/person"] = "p" }, []));
        });

        (await source.GetAsync("/api/person", default)).Value.Should().Be("p");
        (await source.GetAsync("/api/tjeneste", default)).Value.Should().Be("p");
        calls.Should().Be(1);
    }

    [Fact]
    public async Task A_failed_sign_in_blocks_every_area_with_the_cause()
    {
        var source = new E2eSignInTokenSource(_ => Task.FromResult(new E2eSignInResult(false, E2eSignInStop.MfaPrompt, E2eSignInScreens.Sentence(E2eSignInStop.MfaPrompt), new Dictionary<string, string>(), [])));
        var token = await source.GetAsync("/api/person", default);
        token.Value.Should().BeNull();
        token.Cause.Should().Be(E2eBlockCause.SignIn);
        token.Problem.Should().Contain("MFA");
    }
}

public sealed class E2eFreshSignInTests
{
    [Fact]
    public void Rewrite_asks_for_a_fresh_sign_in_as_the_test_account_and_keeps_every_other_parameter()
    {
        var url = "https://login.microsoftonline.com/t/oauth2/v2.0/authorize?client_id=abc&prompt=select_account&login_hint=other%40x.no&state=s%20t#frag";
        E2eFreshSignIn.Rewrite(url, " testbruker01@example.no ", out var silent)
            .Should().Be("https://login.microsoftonline.com/t/oauth2/v2.0/authorize?client_id=abc&state=s%20t&prompt=login&login_hint=testbruker01%40example.no#frag");
        silent.Should().BeFalse();
    }

    [Fact]
    public void A_silent_request_keeps_prompt_none()
    {
        E2eFreshSignIn.Rewrite("https://login.microsoftonline.com/t/oauth2/authorize?prompt=none", "a@b.no", out var silent).Should().EndWith("prompt=none&login_hint=a%40b.no");
        silent.Should().BeTrue();
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/t/oauth2/v2.0/authorize?x=1", true)]
    [InlineData("https://login.microsoftonline.com/t/oauth2/authorize", true)]
    [InlineData("https://login.microsoftonline.com/t/oauth2/v2.0/token", false)]
    [InlineData("https://evil.example/t/oauth2/v2.0/authorize", false)]
    public void Only_Entra_authorize_requests_are_rewritten(string url, bool expected) =>
        E2eFreshSignIn.IsAuthorize(url, E2eFreshSignIn.IsEntraHost).Should().Be(expected);

    [Theory]
    [InlineData("https://qa.example/api/person/graphql", "/api/person")]
    [InlineData("https://qa.example/API/Tjeneste/graphql/", "/api/tjeneste")]
    [InlineData("https://qa.example/health", null)]
    public void The_api_area_is_api_and_its_first_segment(string url, string? area) => E2eApiArea.Key(new Uri(url)).Should().Be(area);
}

public sealed class E2eValuesTests
{
    [Fact]
    public void Json_path_reads_nested_values_and_array_items()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse("""{"data":{"a":[{"b":"x"},{"b":2}]}}""");
        E2eJsonPath.Scalar(E2eJsonPath.Select(json, "data.a[0].b")).Should().Be("x");
        E2eJsonPath.Scalar(E2eJsonPath.Select(json, "data.a[1].b")).Should().Be("2");
        E2eJsonPath.Select(json, "data.a[5].b").Should().BeNull();
        E2eJsonPath.Select(json, "data.missing").Should().BeNull();
    }

    [Fact]
    public void Test_data_parses_and_never_has_a_password_field()
    {
        var file = E2eTestDataFile.Parse("""{"generatedBy":"BirkNext","environments":{"qa":{"name":"QA","type":"QA","frontendUrl":"https://a","apiBaseUrl":"https://a","testAccount":"t@x.no"}},"inputs":{"child.birkId":{"value":"B022-0059","source":"Test Data"}}}""");
        file.Target("qa")!.Type.Should().Be("QA");
        file.Target("tt02").Should().BeNull();
        typeof(E2eEnvironmentEntry).GetProperties().Select(p => p.Name).Should().NotContain(n => n.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }
}
