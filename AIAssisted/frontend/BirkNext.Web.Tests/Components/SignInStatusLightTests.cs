using BirkNext.BrowserAuthentication;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Components;
using FluentAssertions;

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

    [Fact]
    public void With_unattended_off_a_proxy_sign_in_is_attended_and_nothing_is_not_connected()
    {
        SignInStatusLight.Decide(Ready with { Enabled = false }, SignedIn).Key.Should().Be("attended");
        SignInStatusLight.Decide(null, SignedIn with { CredentialExpired = true }).Key.Should().Be("none");
        SignInStatusLight.Decide(null, null).Label.Should().Be("Not connected");
    }
}
