using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Services.SignIn;
using BirkNext.ApiReview;
using BirkNext.BrowserAuthentication;
using BirkNext.E2E.Runtime;
using BirkNext.E2E.Runtime.SignIn;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E: the shared contract suite. BirkNext.E2E.Runtime has its own copy of BirkNext's sign-in and safety rules (it runs in
/// M2lbE2eTests' pipeline, without BirkNext). These tests feed both the same cases, so a change on one side that is not made on the other fails
/// here: fresh sign-in rewrite (prompt=login + login_hint), the token's account, other-account masking, the Entra screen texts and the
/// production rule. Nothing here calls Entra or any environment.
/// </summary>
public sealed class HeadlessE2eSignInContractTests
{
    private const string TestAccount = "testbruker01@example.no";

    public static TheoryData<string> AuthorizeUrls() => new()
    {
        "https://login.microsoftonline.com/tenant-id/oauth2/v2.0/authorize?client_id=abc&scope=openid&response_type=code",
        "https://login.microsoftonline.com/tenant-id/oauth2/v2.0/authorize?client_id=abc&prompt=none&login_hint=other%40example.no",
        "https://login.microsoftonline.com/tenant-id/oauth2/v2.0/authorize?client_id=abc&prompt=select_account&domain_hint=example.no",
        "https://login.microsoft.com/common/oauth2/authorize?client_id=abc&sid=123&id_token_hint=xyz",
        "https://login.microsoftonline.com/tenant-id/oauth2/v2.0/token",
        "https://m2lb-qa.example.no/api/person/graphql",
        "not a url",
    };

    [Theory]
    [MemberData(nameof(AuthorizeUrls))]
    public void Fresh_sign_in_rewrite_and_detection_are_the_same_in_BirkNext_and_the_library(string url)
    {
        E2eFreshSignIn.IsAuthorize(url, E2eFreshSignIn.IsEntraHost).Should().Be(EntraFreshSignIn.IsAuthorize(url, E2eFreshSignIn.IsEntraHost));
        if (!EntraFreshSignIn.IsAuthorize(url, E2eFreshSignIn.IsEntraHost)) return;
        var library = E2eFreshSignIn.Rewrite(url, TestAccount, out var librarySilent);
        var birkNext = EntraFreshSignIn.Rewrite(url, TestAccount, out var birkNextSilent);
        library.Should().Be(birkNext);
        librarySilent.Should().Be(birkNextSilent);
    }

    [Theory]
    [InlineData("{\"preferred_username\":\"testbruker01@example.no\"}")]
    [InlineData("{\"upn\":\"TestBruker01@Example.no\"}")]
    [InlineData("{\"unique_name\":\"other@example.no\",\"upn\":\"\"}")]
    [InlineData("{\"oid\":\"no-name\"}")]
    [InlineData("{\"preferred_username\":\"  spaced@example.no  \"}")]
    public void The_tokens_account_is_read_the_same_way(string payload)
    {
        var token = Jwt(payload);
        E2eAccount.Of(token).Should().Be(UnattendedApiTokenProvider.TokenAccount(token));
        E2eAccount.Of("not-a-jwt").Should().Be(UnattendedApiTokenProvider.TokenAccount("not-a-jwt"));
    }

    [Theory]
    [InlineData("testbruker01@example.no", "testbruker01@example.no")]
    [InlineData("TESTBRUKER01@EXAMPLE.NO", "testbruker01@example.no")]
    [InlineData("testbruker02@example.no", "testbruker01@example.no")]
    [InlineData("testbruker01@example.no", " testbruker01@example.no ")]
    [InlineData("testbruker01@example.no", "")]
    [InlineData("testbrukerø1@example.no", "testbrukerØ1@example.no")]
    public void The_test_account_is_recognised_the_same_way(string address, string testAccount)
    {
        E2eAccount.IsTestAccount(address, testAccount).Should().Be(BrowserAuthenticationText.IsTestIdentity(address, testAccount));
    }

    [Theory]
    [InlineData("Signed in as testbruker01@example.no")]
    [InlineData("Entra used Ola.Nordmann@bufdir.no instead of TestBruker01@example.no")]
    [InlineData("Pick an account: a@b.no, c.d@e.example.com")]
    [InlineData("No address here")]
    public void Other_accounts_are_masked_the_same_way(string text)
    {
        E2eMasking.MaskAccounts(text, TestAccount).Should().Be(BrowserAuthenticationText.MaskAccounts(text, TestAccount));
        E2eMasking.EmailPatternText.Should().Be(BrowserAuthenticationText.EmailPatternText);
        E2eMasking.OtherAccountText("x.no").Should().Be(BrowserAuthenticationText.OtherAccountText("x.no"));
    }

    [Fact]
    public void The_Entra_screen_texts_are_the_same_rules()
    {
        Same(E2eSignInScreens.SecurityInfoRegistrationText, BrowserAuthenticationText.SecurityInfoRegistrationText);
        Same(E2eSignInScreens.ConditionalAccessText, UnattendedLoginRunner.ConditionalAccessText);
        var mfa = (Regex)typeof(EntraIdLoginFlow).GetField("MfaText", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Same(E2eSignInScreens.MfaText, mfa);
    }

    [Fact]
    public void Every_challenge_element_BirkNext_stops_at_stops_the_library_too()
    {
        var ids = Regex.Matches(UnattendedLoginRunner.ChallengeSelector, "#(?<id>[A-Za-z0-9_]+)").Select(m => m.Groups["id"].Value).ToList();
        ids.Should().NotBeEmpty();
        E2eSignInScreens.ChallengeMarkers.Should().Contain(ids);
    }

    public static TheoryData<string, bool, string, string> Environments() => new()
    {
        { "QA", false, "https://m2lb-qa.example.no", "https://api-qa.example.no" },
        { "Test", false, "https://m2lb-test.example.no", "https://api-test.example.no" },
        { "Development", false, "https://localhost:5001", "https://localhost:5002" },
        { "Local", false, "http://127.0.0.1:8080", "http://127.0.0.1:8081" },
        { "Production", false, "https://m2lb.example.no", "https://api.example.no" },
        { "QA", true, "https://m2lb-qa.example.no", "https://api-qa.example.no" },
        { "QA", false, "https://m2lb-prod.example.no", "https://api-qa.example.no" },
        { "Test", false, "https://m2lb-test.example.no", "https://prd.api.example.no" },
        { "Development", false, "https://live.example.no", "https://api-dev.example.no" },
        { "RC", false, "https://m2lb-rc.example.no", "https://api-rc.example.no" },
        { "Custom", false, "https://m2lb-x.example.no", "https://api-x.example.no" },
        { "", false, "https://m2lb-qa.example.no", "https://api-qa.example.no" },
        { "Staging", false, "https://m2lb-qa.example.no", "https://api-qa.example.no" },
    };

    [Theory]
    [MemberData(nameof(Environments))]
    public void Production_is_blocked_in_BirkNext_and_in_the_library_alike(string type, bool isProduction, string frontend, string api)
    {
        var birkNext = ApiEnvironmentSafetyPolicy.Default.Evaluate(new ApiReviewRunRequest
        {
            Environment = new ApiReviewEnvironmentSnapshot { EnvironmentId = "env", Name = "Env", EnvironmentType = type, IsProduction = isProduction, TargetUrl = frontend },
            Targets = [new ApiReviewTarget { TargetId = "t", ApiType = ApiReviewTargetType.GraphQl, Scheme = "https", Host = new Uri(api).Host, Port = 443, BasePath = "/", ServiceName = "M2LB", Selected = true }],
        });
        var library = E2eProductionGuard.Evaluate(new E2eTarget("Env", type, frontend, api, TestAccount, isProduction));
        library.Allowed.Should().Be(birkNext.ActiveTestingAllowed, birkNext.Reason);
    }

    private static void Same(Regex library, Regex birkNext)
    {
        library.ToString().Should().Be(birkNext.ToString());
        (library.Options & (RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).Should().Be(birkNext.Options & (RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    private static string Jwt(string payload)
    {
        static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64("{\"alg\":\"none\"}")}.{B64(payload)}.sig";
    }
}
