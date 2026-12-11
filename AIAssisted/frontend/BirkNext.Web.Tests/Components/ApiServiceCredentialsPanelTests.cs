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
    public void API_areas_show_their_sign_in_kind_and_state_and_an_unsupported_area_says_why()
    {
        ApiAreaStatus Status(string area, ApiAreaSignIn kind, ApiAreaState state, bool supported = true, string? reason = null, string? scope = null) =>
            new(new ApiAreaDefinition { Area = area, Name = area, SignIn = kind, Supported = supported, NotSupportedReason = reason, SeedKey = "m2lb-api-areas",
                TokenUrl = "https://login.microsoftonline.com/t/oauth2/v2.0/token", Scope = scope, Role = kind == ApiAreaSignIn.ClientCredentials ? "Utdanning.Write" : null }, state, "msg", null);
        _api.Setup(a => a.AreasAsync("qa", It.IsAny<CancellationToken>())).ReturnsAsync(((IReadOnlyList<ApiAreaStatus>)
        [
            Status("/api/skole/graphql", ApiAreaSignIn.Person, ApiAreaState.UsesYourSignIn),
            Status("/api/skole/v1/utdanning", ApiAreaSignIn.ClientCredentials, ApiAreaState.NeedsCredential, scope: "api://<SkoleService API client id>/.default"),
            Status("/scim/v2", ApiAreaSignIn.ClientCredentials, ApiAreaState.NotSupported, false, "Only Microsoft Entra ID's provisioning service may call it."),
        ], (string?)null));
        var cut = Render<ApiServiceCredentialsPanel>(p => p.Add(x => x.EnvironmentId, "qa"));

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=asc-area-row]").Should().HaveCount(3));
        // Grouped by sign-in: an application's key first, then your sign-in, last what BirkNext cannot test.
        cut.FindAll("[data-testid=asc-area-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("application", "person", "not-supported");
        var rows = cut.FindAll("[data-testid=asc-area-row]").ToDictionary(r => r.GetAttribute("data-area")!);
        rows["/api/skole/graphql"].TextContent.Should().Contain("Uses your sign-in");
        rows["/api/skole/v1/utdanning"].TextContent.Should().Contain("Client credentials").And.Contain("Utdanning.Write");
        rows["/scim/v2"].GetAttribute("data-state").Should().Be("NotSupported");
        rows["/scim/v2"].TextContent.Should().Contain("Not supported").And.Contain("Only Microsoft Entra ID's provisioning service");
        rows["/scim/v2"].QuerySelector("[data-testid=asc-area-add]").Should().BeNull("an unsupported area gets no credential");
        cut.FindAll("[data-testid=asc-areas-seeded]").Should().ContainSingle("«Seeded» is said once, not on every row");

        rows["/api/skole/v1/utdanning"].QuerySelector("[data-testid=asc-area-add]")!.Click();
        cut.Find("[data-testid=asc-area]").GetAttribute("value").Should().Be("/api/skole/v1/utdanning");
        cut.Find("[data-testid=asc-token-url]").GetAttribute("value").Should().Be("https://login.microsoftonline.com/t/oauth2/v2.0/token");
        cut.Find("[data-testid=asc-scope]").GetAttribute("value").Should().BeNullOrEmpty("a «<…>» hint is a placeholder, never a value");
        cut.Find("[data-testid=asc-scope]").GetAttribute("placeholder").Should().Contain("SkoleService API client id");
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
