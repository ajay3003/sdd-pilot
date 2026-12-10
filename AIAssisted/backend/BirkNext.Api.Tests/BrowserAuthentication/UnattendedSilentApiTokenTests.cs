using System.Text;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Tests.TestInfrastructure;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserAuthentication;

/// <summary>
/// 2026-12-10 (user: «are we done with unattended implementation? since there were issues»): an application that signs in once per API (M2LB:
/// Person is called on search, Skole on its list) gives the unattended login a token only for the APIs its landing page calls. The other APIs'
/// tokens are asked from the application's own sign-in library, silently, in the signed-in page — the scope is found in the application's MSAL
/// cache or configuration by the API name, and a token is accepted only when it was issued for that scope.
/// </summary>
public sealed class UnattendedSilentApiTokenTests
{
    private static string Jwt(string json) =>
        "eyJhbGciOiJub25lIn0." + Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";

    [Fact]
    public void The_scope_of_an_API_is_found_by_its_name_in_the_applications_configuration()
    {
        var texts = new[]
        {
            """{"Apis":{"Person":{"Scopes":["api://m2lb-person-api-qa/access_as_user"]},"Skole":{"Scopes":["api://m2lb-skole-api-qa/access_as_user"]}}}""",
            """{"target":"api://m2lb-autorisasjon-api-qa/access_as_user openid profile"}""",
            "https://graph.microsoft.com/.default",
        };
        UnattendedApiTokenProvider.ScopesFor(texts, "skole").Should().Equal("api://m2lb-skole-api-qa/access_as_user");
        UnattendedApiTokenProvider.ScopesFor(texts, "autorisasjon").Should().Equal("api://m2lb-autorisasjon-api-qa/access_as_user");
        UnattendedApiTokenProvider.ScopesFor(texts, "hendelse").Should().BeEmpty("no scope names the API: the caller opens the API's page instead");
        UnattendedApiTokenProvider.AreaName(new Uri("https://app.example.test/api/Skole/graphql")).Should().Be("skole");
        UnattendedApiTokenProvider.AreaName(new Uri("https://app.example.test/person")).Should().BeNull();
    }

    [Fact]
    public async Task The_signed_in_page_gives_the_APIs_token_silently_and_a_token_for_another_API_is_refused()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var skole = Jwt("""{"aud":"7f1c0a52-0000-4000-8000-000000000001","scp":"access_as_user","exp":4102444800}""");
        var other = Jwt("""{"aud":"api://m2lb-autorisasjon-api-qa","scp":"other_scope","exp":4102444800}""");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        var page = await browser.NewPageAsync();
        await page.RouteAsync("https://app.example.test/**", route => route.Request.Url.EndsWith("/appsettings.json", StringComparison.Ordinal)
            ? route.FulfillAsync(new RouteFulfillOptions { ContentType = "application/json", Body = """{"Skole":{"Scopes":["api://m2lb-skole-api-qa/access_as_user"]},"Person":{"Scopes":["api://m2lb-person-api-qa/access_as_user"]}}""" })
            : route.FulfillAsync(new RouteFulfillOptions { ContentType = "text/html", Body = $$"""
                <html><body><script>
                  fetch('/appsettings.json');
                  // Blazor WebAssembly MSAL: one token per scope; Person returns a token for another API (must be refused).
                  window.AuthenticationService = { getAccessToken: async (o) => ({ status: 'success', token: { value:
                      o.scopes[0].includes('skole') ? '{{skole}}' : '{{other}}', grantedScopes: o.scopes[0].includes('skole') ? o.scopes : ['api://m2lb-autorisasjon-api-qa/other_scope'] } }) };
                </script></body></html>
                """ }));
        await page.GotoAsync("https://app.example.test/");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        (await UnattendedApiTokenProvider.AcquireSilentlyAsync(page, "skole")).Should().Be(skole, "v2 token: the client id as audience, the scope in «scp»");
        (await UnattendedApiTokenProvider.AcquireSilentlyAsync(page, "person")).Should().BeNull("the token was issued for another API");
        (await UnattendedApiTokenProvider.AcquireSilentlyAsync(page, "hendelse")).Should().BeNull("no scope names it");
    }
}
