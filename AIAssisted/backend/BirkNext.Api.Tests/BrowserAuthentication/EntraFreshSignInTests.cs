using System.Text;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.BrowserAuthentication;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.BrowserAuthentication;

/// <summary>
/// 2026-12-14 (AVD intern sone: the automated Edge used the Windows account's single sign-on, so Entra asked about that account): the unattended
/// login's Entra authorize request asks for a fresh sign-in as the test identity — prompt=login and login_hint, replacing (never duplicating) the
/// application's own values, every other parameter byte-identical; a silent prompt=none request keeps prompt=none and only gets login_hint. An API
/// sign-in for another account is discarded. No browser here; the real-browser flow is in <see cref="UnattendedEntraLoginTests"/>.
/// </summary>
public sealed class EntraFreshSignInTests
{
    private const string TestUser = "testbruker01@bufdir.no";
    private static readonly IReadOnlySet<string> Hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "login.microsoftonline.com", "login.microsoft.com", "localhost:5999" };
    private static bool IsEntra(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && (Hosts.Contains(u.Host) || Hosts.Contains(u.Authority));

    [Theory]
    [InlineData("https://login.microsoftonline.com/tenant-id/oauth2/v2.0/authorize?client_id=x", true)]
    [InlineData("https://login.microsoftonline.com/common/oauth2/authorize?client_id=x", true)]
    [InlineData("https://login.microsoft.com/organizations/oauth2/v2.0/authorize", true)]
    [InlineData("http://localhost:5999/fake-tenant/oauth2/v2.0/authorize?s=ok", true)]
    [InlineData("https://login.microsoftonline.com/tenant-id/oauth2/v2.0/token", false)]
    [InlineData("https://login.microsoftonline.com/tenant-id/login", false)]
    [InlineData("https://m2lbqa.example.test/oauth2/v2.0/authorize", false)]
    [InlineData("http://localhost:6000/fake-tenant/oauth2/v2.0/authorize", false)]
    public void Only_the_Entra_authorize_endpoint_on_an_Entra_host_is_rewritten(string url, bool expected) =>
        EntraFreshSignIn.IsAuthorize(url, IsEntra).Should().Be(expected);

    [Fact]
    public void Prompt_login_and_login_hint_replace_the_applications_own_values_and_everything_else_is_byte_identical()
    {
        const string original = "https://login.microsoftonline.com/t/oauth2/v2.0/authorize?client_id=c-1&redirect_uri=https%3A%2F%2Fm2lbqa.example.test%2Fauthentication%2Flogin-callback"
            + "&response_type=code&scope=openid%20profile%20offline_access&state=eyJpZCI6IjEifQ%3D%3D%7Cx&nonce=n-2&code_challenge=Ab_c-D&code_challenge_method=S256"
            + "&prompt=select_account&login_hint=windows.bruker%40bufdir.no&client_info=1&PROMPT=keep";

        var rewritten = EntraFreshSignIn.Rewrite(original, TestUser, out var silent);

        silent.Should().BeFalse();
        var pairs = rewritten[(rewritten.IndexOf('?') + 1)..].Split('&');
        pairs.Count(p => p.StartsWith("prompt=", StringComparison.Ordinal)).Should().Be(1);
        pairs.Count(p => p.StartsWith("login_hint=", StringComparison.Ordinal)).Should().Be(1);
        pairs.Should().Contain("prompt=login").And.Contain("login_hint=testbruker01%40bufdir.no");
        pairs.Where(p => !p.StartsWith("prompt=", StringComparison.Ordinal) && !p.StartsWith("login_hint=", StringComparison.Ordinal)).Should().Equal(
            "client_id=c-1", "redirect_uri=https%3A%2F%2Fm2lbqa.example.test%2Fauthentication%2Flogin-callback", "response_type=code",
            "scope=openid%20profile%20offline_access", "state=eyJpZCI6IjEifQ%3D%3D%7Cx", "nonce=n-2", "code_challenge=Ab_c-D", "code_challenge_method=S256",
            "client_info=1", "PROMPT=keep");
        rewritten.Should().StartWith("https://login.microsoftonline.com/t/oauth2/v2.0/authorize?");
        EntraFreshSignIn.Rewrite(rewritten, TestUser, out _).Should().Be(rewritten, "rewriting twice changes nothing");
    }

    [Fact]
    public void A_request_without_prompt_or_login_hint_gets_both()
    {
        var rewritten = EntraFreshSignIn.Rewrite("https://login.microsoftonline.com/t/oauth2/authorize?client_id=c&state=s1", " " + TestUser + " ", out var silent);
        silent.Should().BeFalse();
        rewritten.Should().Be("https://login.microsoftonline.com/t/oauth2/authorize?client_id=c&state=s1&prompt=login&login_hint=testbruker01%40bufdir.no");
    }

    [Fact]
    public void A_silent_prompt_none_request_keeps_prompt_none_and_only_gets_the_test_identitys_login_hint()
    {
        var rewritten = EntraFreshSignIn.Rewrite("https://login.microsoftonline.com/t/oauth2/v2.0/authorize?client_id=c&prompt=none&login_hint=other%40bufdir.no&state=s1&nonce=n1", TestUser, out var silent);
        silent.Should().BeTrue();
        rewritten.Should().Be("https://login.microsoftonline.com/t/oauth2/v2.0/authorize?client_id=c&state=s1&nonce=n1&prompt=none&login_hint=testbruker01%40bufdir.no");
        rewritten.Should().NotContain("prompt=login", "a login prompt would break the application's silent token renewal");
    }

    private static string Jwt(string json) =>
        "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";

    [Fact]
    public void An_API_sign_in_for_another_account_is_discarded_and_the_test_identitys_are_kept()
    {
        var seen = new Dictionary<string, string>
        {
            ["m2lbqa.example.test/api/person"] = Jwt("""{"preferred_username":"Testbruker01@Bufdir.no","exp":4102444800}"""),
            ["m2lbqa.example.test/api/skole"] = Jwt("""{"upn":"windows.bruker@bufdir.no","exp":4102444800}"""),
            ["m2lbqa.example.test/api/sak"] = Jwt("""{"unique_name":"annen@bufdir.no"}"""),
            ["m2lbqa.example.test/api/kodeverk"] = Jwt("""{"aud":"api://kodeverk","exp":4102444800}"""),
        };

        var (kept, discarded) = UnattendedApiTokenProvider.KeepTestIdentityTokens(seen, TestUser);

        discarded.Should().BeEquivalentTo("m2lbqa.example.test/api/skole", "m2lbqa.example.test/api/sak");
        kept.Keys.Should().BeEquivalentTo(["m2lbqa.example.test/api/person", "m2lbqa.example.test/api/kodeverk"], "the test identity (any case) and a token without an account claim are kept");
        UnattendedApiTokenProvider.TokenAccount(seen["m2lbqa.example.test/api/skole"]).Should().Be("windows.bruker@bufdir.no");
        UnattendedApiTokenProvider.TokenAccount("not-a-jwt").Should().BeNull();
        UnattendedApiTokenProvider.KeepTestIdentityTokens(seen, null).Discarded.Should().BeEmpty("no test identity to compare with (the generic login form)");
    }

    [Fact]
    public void The_diagnostics_say_the_Windows_sign_in_was_ignored_and_the_rare_other_sign_in_points_to_an_Entra_policy()
    {
        var fresh = new UnattendedRunFacts { Browser = UnattendedLoginBrowser.Edge, FreshSignInRequested = true, EntraAccount = UnattendedEntraAccount.OtherAccount, StoppedBefore = UnattendedStoppedBefore.Username };
        BrowserAuthenticationText.SsoText(fresh).Should().Be("ignored — BirkNext asks Entra for a fresh sign-in as the test account (prompt=login, login_hint)");
        BrowserAuthenticationText.SsoText(fresh with { FreshSignInRequested = false }).Should().Be("no Microsoft Entra ID sign-in request in this run");
        BrowserAuthenticationText.SsoText(fresh with { FreshSignInRequested = null }).Should().Be(BrowserAuthenticationText.NotRecorded);
        BrowserAuthenticationText.SsoText(null).Should().Be(BrowserAuthenticationText.NotRecorded);
        BrowserAuthenticationText.LogSummary(fresh).Should().Contain("Windows sign-in (SSO) ignored: fresh sign-in as the test account requested (prompt=login, login_hint)");
        BrowserAuthenticationText.LogSummary(fresh with { FreshSignInRequested = null }).Should().NotContain("SSO");

        var plain = BrowserAuthenticationText.Explain(UnattendedLoginOutcome.EntraUsedOtherSignIn, "Unattended login stopped", fresh);
        plain.Headline.Should().Be("Entra stopped before the test account was used");
        plain.What.Should().Contain("had sent the fresh-sign-in request (prompt=login, login_hint = the test account)").And.Contain("Entra still chose another account")
            .And.Contain("rare").And.Contain("points to a policy in Microsoft Entra ID");
        plain.Next.Should().Contain("which user and which policy the sign-in log shows");
        BrowserAuthenticationText.Explain(UnattendedLoginOutcome.EntraUsedOtherSignIn, "Unattended login stopped", fresh with { FreshSignInRequested = null }).What
            .Should().Contain("may have been signed in automatically with the Windows account", "an older run, without the fresh-sign-in request");

        var other = BrowserAuthenticationText.Explain(UnattendedLoginOutcome.EntraSignedInOtherAccount, "Entra signed in a different account", null);
        other.Headline.Should().Be("Entra signed in a different account");
        other.What.Should().Contain("did not use that session or its tokens");
        BrowserAuthenticationText.RequiresInteraction(UnattendedLoginOutcome.EntraSignedInOtherAccount).Should().BeFalse();
        BrowserAuthenticationText.Recommendation(UnattendedLoginOutcome.EntraSignedInOtherAccount).Should().NotBeNullOrEmpty();
    }
}
