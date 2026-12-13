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
        SignInStatusLight.Decide(null, SignedIn, expired, "qa").Should().Match<SignInStatusLight.LightState>(x => x.Key == "expired" && x.Tooltip.Contains("expired"));
    }

    /// <summary>2026-12-13 (user: «When the session expires, the user only comes to know in System Settings»): every header state is told apart —
    /// text, tone, tooltip and where a click leads.</summary>
    [Theory]
    [InlineData(LocalHttpsProxyBindingState.Bound, 60, "attended", "Attended", "ok", "Automated runs use your sign-in", "/admin/system-settings", false)]
    [InlineData(LocalHttpsProxyBindingState.Bound, 4, "attended-expiring", "Attended · expires in 4 min", "warn", "expires at", "/admin/system-settings?section=target-environments&tab=auth&profile=qa", false)]
    [InlineData(LocalHttpsProxyBindingState.Expired, 0, "expired", "Session expired · Sign in again", "danger",
        "Your sign-in in the dedicated browser expired; automated runs that need it are held until you sign in again.", "/admin/system-settings?section=target-environments&tab=auth&profile=qa", true)]
    [InlineData(LocalHttpsProxyBindingState.NotSignedIn, 0, "not-signed-in", "Not signed in", "warn", "no sign-in was seen yet", "/admin/system-settings?section=target-environments&tab=auth&profile=qa", false)]
    [InlineData(LocalHttpsProxyBindingState.ConfigurationChanged, 0, "attended-mismatch", "Attended · sign in again", "warn", "held: no sign-in", "/admin/system-settings?section=target-environments&tab=auth&profile=qa", false)]
    [InlineData(LocalHttpsProxyBindingState.NoSession, 0, "none", "Not connected", "off", "No sign-in", "/admin/system-settings", false)]
    public void Each_header_state_has_its_own_text_tone_tooltip_and_link(LocalHttpsProxyBindingState state, int minutesLeft, string key, string label, string tone, string tooltip, string href, bool strong)
    {
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        var binding = LocalHttpsProxyBindingRules.Decide(state == LocalHttpsProxyBindingState.NoSession ? null : "qa", state == LocalHttpsProxyBindingState.ConfigurationChanged ? "old" : "fp",
            state == LocalHttpsProxyBindingState.Bound ? "m2lbqa.example.no" : null, state == LocalHttpsProxyBindingState.Expired, "qa", "fp", now.AddMinutes(minutesLeft));
        binding.State.Should().Be(state);
        var s = SignInStatusLight.Decide(null, SignedIn, binding, "qa", now: now);
        (s.Key, s.Label, s.Tone, s.Href, s.Strong).Should().Be((key, label, tone, href, strong));
        s.Tooltip.Should().Contain(tooltip);
        SignInStatusLight.NoPersonSignIn(s).Should().Be(key is "expired" or "not-signed-in" or "attended-mismatch" or "none", "runs hold the cases that need a person's sign-in");
    }

    [Fact]
    public void The_toast_is_for_the_moment_a_sign_in_in_use_expires_only()
    {
        SignInStatusLight.JustExpired("attended", "expired").Should().BeTrue();
        SignInStatusLight.JustExpired("attended-expiring", "expired").Should().BeTrue();
        SignInStatusLight.JustExpired("expired", "expired").Should().BeFalse("a later poll of the same state never repeats it");
        SignInStatusLight.JustExpired(null, "expired").Should().BeFalse("a page opened on an expired sign-in shows the red pill, no toast");
        SignInStatusLight.JustExpired("none", "expired").Should().BeFalse();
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

/// <summary>2026-12-13 (user: «When the session expires, the user only comes to know in System Settings»): the rendered header pill (kit
/// StatusPill) for an expired sign-in, and the one-time toast when Attended turns Expired while the app is open.</summary>
public sealed class SignInStatusLightExpiryTests : BunitContext
{
    private readonly FrontendAnalysisProfile _profile = new() { Id = "qa", Name = "M2LB QA", TargetUrl = "https://m2lbqa.example.no/" };
    private readonly Mock<IFrontendAnalysisSettingsService> _settings = new();
    private readonly Mock<ILocalHttpsProxyApiService> _proxy = new();
    private LocalHttpsProxyBinding _binding = new(LocalHttpsProxyBindingState.Bound, "Automated runs use your sign-in from the Local HTTPS proxy (m2lbqa.example.no).", "qa", "m2lbqa.example.no",
        DateTimeOffset.UtcNow.AddHours(1));
    private int _asked;

    private static readonly LocalHttpsProxyBinding ExpiredBinding = new(LocalHttpsProxyBindingState.Expired, "Your proxy sign-in expired: use the application in the dedicated browser to sign in again.", "qa");

    public SignInStatusLightExpiryTests()
    {
        _settings.SetupGet(x => x.ActiveProfile).Returns(_profile);
        _settings.SetupGet(x => x.Settings).Returns(new BirkNext.Web.Models.FrontendAnalysisSettings { Profiles = [_profile] });
        _proxy.Setup(x => x.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus { AuthenticatedCredentialAvailable = true });
        _proxy.Setup(x => x.BindingAsync(It.IsAny<LocalHttpsProxyBindingRequest>())).ReturnsAsync(() => { _asked++; return _binding; });
        Services.AddSingleton(_settings.Object);
        Services.AddSingleton(_proxy.Object);
    }

    /// <summary>The light reads the binding again (as the 20 s poll does) and waits until it has.</summary>
    private void Poll(IRenderedComponent<SignInStatusLight> light)
    {
        var before = _asked;
        _settings.Raise(x => x.Changed += null);
        light.WaitForAssertion(() => _asked.Should().BeGreaterThan(before));
    }

    [Fact]
    public void An_expired_sign_in_is_a_strong_red_pill_with_the_tooltip_leading_to_Authentication_and_no_toast_when_opened_that_way()
    {
        _binding = ExpiredBinding;
        var light = Render<SignInStatusLight>();
        light.WaitForAssertion(() => light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be("expired"));
        var pill = light.Find("[data-testid=sign-in-status]");
        pill.TagName.Should().Be("A");
        pill.TextContent.Should().Contain("Session expired · Sign in again");
        pill.ClassList.Should().Contain(["ui-status-pill", "ui-color-danger", "ui-status-pill-strong"]);
        pill.GetAttribute("title").Should().Be("Your sign-in in the dedicated browser expired; automated runs that need it are held until you sign in again.");
        pill.GetAttribute("href").Should().Be("/admin/system-settings?section=target-environments&tab=auth&profile=qa");
        light.Find("[role=status][aria-live=polite]").TextContent.Should().Be("Session expired · Sign in again");
        light.FindAll("[data-testid=sign-in-expired-toast]").Should().BeEmpty("the page was opened on an expired sign-in: the pill says it, no toast");
    }

    [Fact]
    public void Attended_turning_Expired_shows_one_toast_that_is_not_repeated_on_later_polls_and_leads_to_Authentication()
    {
        var light = Render<SignInStatusLight>();
        light.WaitForAssertion(() => light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be("attended"));
        light.Find("[data-testid=sign-in-status]").ClassList.Should().Contain("ui-color-success");
        light.FindAll("[data-testid=sign-in-expired-toast]").Should().BeEmpty();

        _binding = ExpiredBinding;
        Poll(light);
        light.WaitForAssertion(() => light.FindAll("[data-testid=sign-in-expired-toast]").Should().ContainSingle());
        var toast = light.Find("[data-testid=sign-in-expired-toast]");
        toast.GetAttribute("role").Should().Be("alert");
        toast.TextContent.Should().Contain("Your sign-in expired").And.Contain("Sign in again to keep running automated tests");
        light.Find("[data-testid=sign-in-status]").ClassList.Should().Contain("ui-status-pill-pulse", "the problem just started");

        light.Find("[data-testid=ui-toast-dismiss]").Click();
        light.FindAll("[data-testid=sign-in-expired-toast]").Should().BeEmpty();
        Poll(light);
        Poll(light);
        light.FindAll("[data-testid=sign-in-expired-toast]").Should().BeEmpty("later polls of the same expired state never show it again");
        light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be("expired", "the pill keeps saying it");
        light.Find("[data-testid=sign-in-status]").ClassList.Should().NotContain("ui-status-pill-pulse");

        // Signed in again, and it expires again: one new toast, whose action opens Authentication.
        _binding = new(LocalHttpsProxyBindingState.Bound, "Automated runs use your sign-in from the Local HTTPS proxy (m2lbqa.example.no).", "qa", "m2lbqa.example.no", DateTimeOffset.UtcNow.AddHours(1));
        Poll(light);
        light.WaitForAssertion(() => light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be("attended"));
        _binding = ExpiredBinding;
        Poll(light);
        light.WaitForAssertion(() => light.FindAll("[data-testid=sign-in-expired-toast]").Should().ContainSingle());
        light.Find("[data-testid=sign-in-expired-toast-action]").Click();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri.Should().EndWith("/admin/system-settings?section=target-environments&tab=auth&profile=qa");
        light.FindAll("[data-testid=sign-in-expired-toast]").Should().BeEmpty("acting on it closes it");
    }

    [Fact]
    public void A_sign_in_about_to_expire_warns_in_the_header_ahead_of_time()
    {
        _binding = _binding with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(3).AddSeconds(30) };
        var light = Render<SignInStatusLight>();
        light.WaitForAssertion(() => light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be("attended-expiring"));
        var pill = light.Find("[data-testid=sign-in-status]");
        pill.TextContent.Should().Contain("Attended · expires in 4 min");
        pill.ClassList.Should().Contain("ui-color-warning");
        pill.GetAttribute("href").Should().Contain("tab=auth");
    }
}
