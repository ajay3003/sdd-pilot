using Bunit;
using BirkNext.BrowserAuthentication;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>2026-12-10 (user): a light at the top right says which sign-in automated runs use: Attended, Unattended or Not connected.</summary>
public sealed class SignInStatusLightTests
{
    private static readonly UnattendedLoginView Ready = new() { Enabled = true, Configured = true, State = UnattendedLoginState.Ready, TestIdentity = "testbruker01@example.no" };
    private static readonly LocalHttpsProxyStatus SignedIn = new() { AuthenticatedCredentialAvailable = true, CredentialObservedHost = "m2lbqa.example.no" };

    [Fact]
    public void Unattended_wins_when_switched_on_and_says_who_signs_in()
    {
        var s = SignInStatusLight.Decide(Ready, SignedIn);
        (s.Key, s.Label, s.Tone).Should().Be(("unattended", "Unattended", "ok"));
        s.Tooltip.Should().Contain("testbruker01@example.no");
    }

    [Fact]
    public void Unattended_switched_on_but_not_validated_is_amber_even_with_a_proxy_sign_in() =>
        SignInStatusLight.Decide(Ready with { State = UnattendedLoginState.NotVerified }, SignedIn).Should().Match<SignInStatusLight.LightState>(s => s.Key == "unattended-not-ready" && s.Tone == "warn");

    private static readonly LocalHttpsProxyBinding Bound = new(LocalHttpsProxyBindingState.Bound, "Automated runs use your sign-in from the Local HTTPS proxy (m2lbqa.example.no).", "qa", "m2lbqa.example.no");

    [Fact]
    public void With_unattended_off_a_proxy_sign_in_bound_to_the_environment_is_attended_and_nothing_is_not_connected()
    {
        SignInStatusLight.Decide(Ready with { Enabled = false }, SignedIn, Bound, "qa").Key.Should().Be("attended");
        SignInStatusLight.Decide(null, SignedIn with { CredentialExpired = true }).Key.Should().Be("none");
        SignInStatusLight.Decide(null, null).Label.Should().Be("Not connected");
    }

    /// <summary>2026-12-13 (TEST-REPORT open observation): «Attended» was shown for any proxy session with a sign-in, while the server binds a run
    /// to the sign-in of its environment's context fingerprint and holds it «no sign-in» otherwise. The light follows the server's binding.</summary>
    [Fact]
    public void A_proxy_sign_in_of_another_environment_or_configuration_is_not_attended_and_says_what_to_do()
    {
        var changed = new LocalHttpsProxyBinding(LocalHttpsProxyBindingState.ConfigurationChanged,
            "The proxy session was started before this Target Environment was changed, so runs are held: no sign-in. Restart the proxy and sign in again.", "qa");
        var s = SignInStatusLight.Decide(null, SignedIn, changed, "qa");
        (s.Key, s.Label, s.Tone).Should().Be(("attended-mismatch", "Attended · sign in again", "warn"));
        s.Tooltip.Should().Contain("held: no sign-in").And.Contain("sign in again");
        s.Href.Should().Be("/admin/system-settings?section=target-environments&tab=auth&profile=qa", "the link opens where the proxy is started and signed in");
        SignInStatusLight.NoPersonSignIn(s).Should().BeTrue("API Quality Review holds the cases that need a sign-in, as the server would");

        var other = new LocalHttpsProxyBinding(LocalHttpsProxyBindingState.OtherEnvironment,
            "The proxy session belongs to another Target Environment (dev-1), so runs here are held: no sign-in. Start the proxy for this Target Environment and sign in again.", "dev-1");
        SignInStatusLight.Decide(null, SignedIn, other, "qa", id => id == "dev-1" ? "M2LB DEV" : null).Tooltip.Should().Contain("another Target Environment (M2LB DEV)");

        var expired = new LocalHttpsProxyBinding(LocalHttpsProxyBindingState.Expired, "Your proxy sign-in expired: use the application in the dedicated browser to sign in again.", "qa");
        SignInStatusLight.Decide(null, SignedIn, expired, "qa").Should().Match<SignInStatusLight.LightState>(x => x.Key == "none" && x.Tooltip.Contains("expired"));
    }

    [Fact]
    public void Without_the_servers_answer_a_proxy_sign_in_is_never_claimed_as_attended()
    {
        var s = SignInStatusLight.Decide(null, SignedIn);
        (s.Key, s.Label, s.Tone).Should().Be(("attended-unchecked", "Attended · not checked", "warn"));
        SignInStatusLight.Decide(null, SignedIn, new(LocalHttpsProxyBindingState.NoSession, "No proxy session."), "qa").Key.Should().Be("none");
    }
}

/// <summary>2026-12-13: the rendered light asks the server about the ACTIVE Target Environment, with the same id and context fingerprint a run
/// sends — never a guess from the runtime status alone.</summary>
public sealed class SignInStatusLightRenderTests : BunitContext
{
    [Fact]
    public void The_light_reads_the_servers_binding_for_the_active_environment_and_shows_a_mismatch()
    {
        var profile = new FrontendAnalysisProfile { Id = "qa", Name = "M2LB QA", TargetUrl = "https://m2lbqa.example.no/" };
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(x => x.ActiveProfile).Returns(profile);
        settings.SetupGet(x => x.Settings).Returns(new BirkNext.Web.Models.FrontendAnalysisSettings { Profiles = [profile] });
        var proxy = new Mock<ILocalHttpsProxyApiService>();
        proxy.Setup(x => x.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus { AuthenticatedCredentialAvailable = true, CredentialObservedHost = "m2lbqa.example.no" });
        LocalHttpsProxyBindingRequest? asked = null;
        proxy.Setup(x => x.BindingAsync(It.IsAny<LocalHttpsProxyBindingRequest>())).Callback<LocalHttpsProxyBindingRequest>(r => asked = r)
            .ReturnsAsync(new LocalHttpsProxyBinding(LocalHttpsProxyBindingState.ConfigurationChanged,
                "The proxy session was started before this Target Environment was changed, so runs are held: no sign-in. Restart the proxy and sign in again.", "qa"));
        Services.AddSingleton(settings.Object);
        Services.AddSingleton(proxy.Object);

        var light = Render<SignInStatusLight>();

        light.WaitForAssertion(() => light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be("attended-mismatch"));
        light.Find("[data-testid=sign-in-status]").TextContent.Should().Contain("Attended · sign in again").And.NotContain("Not connected");
        asked.Should().Be(new LocalHttpsProxyBindingRequest("qa", LocalHttpsProxyScope.Fingerprint(profile)));
    }
}
