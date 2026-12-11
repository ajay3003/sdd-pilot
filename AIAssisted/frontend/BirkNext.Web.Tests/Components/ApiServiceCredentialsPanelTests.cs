using BirkNext.ExecutionEvidence;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-11 (user: «yes, build all three»): Target Environments → Authentication → API credentials — the environment's own credential and one
/// per API area (SkoleService's /api/skole/v1/utdanning needs the app role Utdanning.Write), entered next to the sign-in.
/// </summary>
public sealed class ApiServiceCredentialsPanelTests : BunitContext
{
    private readonly Mock<IContractTestingApiService> _api = new();
    private List<ApiServiceCredentialView> _stored = [];

    public ApiServiceCredentialsPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _api.Setup(a => a.CredentialsAsync("qa", It.IsAny<CancellationToken>())).ReturnsAsync(() => ((IReadOnlyList<ApiServiceCredentialView>)_stored, (string?)null));
        Services.AddSingleton(_api.Object);
    }

    private static ApiServiceCredentialView View(string? area) => new("qa", ExecutionAuthenticationKind.ClientCredentials, $"api-credential:qa:ClientCredentials:v1{(area is null ? "" : "@" + area)}",
        "https://login.microsoftonline.com/t/oauth2/v2.0/token", "client-1", "api://skole/.default", null, true, 1, DateTimeOffset.UtcNow, area);

    [Fact]
    public void Without_credentials_it_says_every_API_uses_the_sign_in_above()
    {
        var cut = Render<ApiServiceCredentialsPanel>(p => p.Add(x => x.EnvironmentId, "qa"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=asc-none]").TextContent.Should().Contain("Every API uses the sign-in above"));
    }

    [Fact]
    public void A_credential_for_an_API_area_is_saved_with_its_area_and_listed()
    {
        ApiServiceCredentialSave? saved = null;
        _api.Setup(a => a.SaveCredentialAsync(It.IsAny<ApiServiceCredentialSave>(), It.IsAny<CancellationToken>()))
            .Callback<ApiServiceCredentialSave, CancellationToken>((s, _) => { saved = s; _stored = [View(s.ApiArea)]; }).ReturnsAsync((string?)null);
        var cut = Render<ApiServiceCredentialsPanel>(p => p.Add(x => x.EnvironmentId, "qa"));

        cut.Find("[data-testid=asc-add]").Click();
        cut.Find("[data-testid=asc-area]").Input("/api/skole/v1/utdanning");
        cut.Find("[data-testid=asc-token-url]").Input("https://login.microsoftonline.com/t/oauth2/v2.0/token");
        cut.Find("[data-testid=asc-client-id]").Input("client-1");
        cut.Find("[data-testid=asc-scope]").Input("api://skole/.default");
        cut.Find("[data-testid=asc-secret]").Input("s3cret");
        cut.Find("[data-testid=asc-save]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=asc-notice]").TextContent.Should().Contain("/api/skole/v1/utdanning"));
        saved!.ApiArea.Should().Be("/api/skole/v1/utdanning");
        saved.Kind.Should().Be(ExecutionAuthenticationKind.ClientCredentials);
        saved.Secret.Should().Be("s3cret");
        cut.Find("[data-testid=asc-item]").GetAttribute("data-area").Should().Be("/api/skole/v1/utdanning");
        cut.Markup.Should().NotContain("s3cret", "a secret is never shown again");
    }

    [Fact]
    public void Removing_an_area_credential_removes_only_that_area()
    {
        _stored = [View(null), View("/api/skole/v1/utdanning")];
        _api.Setup(a => a.DeleteCredentialAsync("qa", "/api/skole/v1/utdanning", It.IsAny<CancellationToken>()))
            .Callback(() => _stored = [View(null)]).ReturnsAsync((string?)null);
        var cut = Render<ApiServiceCredentialsPanel>(p => p.Add(x => x.EnvironmentId, "qa"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=asc-item]").Should().HaveCount(2));

        cut.FindAll("[data-testid=asc-remove]")[1].Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=asc-item]").Should().ContainSingle().Which.GetAttribute("data-area").Should().BeEmpty());
        _api.Verify(a => a.DeleteCredentialAsync("qa", "/api/skole/v1/utdanning", It.IsAny<CancellationToken>()), Times.Once);
    }
}
