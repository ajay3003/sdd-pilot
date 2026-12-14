using BirkNext.BrowserAuthentication;
using BirkNext.LocalHttpsProxy;
using BirkNext.RuntimeAuthentication;
using BirkNext.Web.Components;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// Known gaps 2026-12-14 (header pill onto the sign-in engine): the pill takes its state and text from the engine's live state and the Sign-in per
/// API rows — attended: signed in / n APIs not signed in; unattended: validated / blocked with the cause / n APIs blocked; not connected. Short text
/// in the pill, the sentence in the tooltip; the count is the rows' count (never greener than the details).
/// </summary>
public sealed class SignInHeaderEngineTests
{
    private static readonly UnattendedLoginView Ready = new() { Enabled = true, Configured = true, State = UnattendedLoginState.Ready, TestIdentity = "testbruker01@example.no" };

    private static RuntimeAuthenticationResolution Engine(RuntimeAuthenticationState state, string reason) => new()
    {
        OperationKey = RuntimeAuthenticationCatalog.ApiAuthenticatedChecks, EnvironmentId = "qa", Requested = RuntimeAuthenticationMode.Unattended,
        Effective = RuntimeAuthenticationMode.Unattended, State = state, Reason = reason, Identity = "testbruker01@example.no",
    };

    [Fact]
    public void Unattended_validated_by_the_engine_says_validated_with_the_engines_sentence_in_the_tooltip()
    {
        var s = SignInStatusLight.Decide(Ready, null, null, "qa", engine: Engine(RuntimeAuthenticationState.Authenticated, "Validated 2026-12-14 10:00 UTC. Each run signs in fresh with testbruker01@example.no in an isolated browser."));

        (s.Key, s.Label, s.Tone).Should().Be(("unattended", "Unattended · validated", "ok"));
        s.Tooltip.Should().StartWith("Validated 2026-12-14 10:00 UTC").And.Contain("Each API's token is fetched when a run needs it");
    }

    [Fact]
    public void A_login_the_engine_does_not_accept_for_this_application_is_not_green_even_when_validated_elsewhere()
    {
        var s = SignInStatusLight.Decide(Ready, null, null, "qa",
            engine: Engine(RuntimeAuthenticationState.NotConfigured, "The unattended login is set up for https://other.example.no, not for this Target Environment."));

        (s.Key, s.Tone).Should().Be(("unattended-not-ready", "warn"));
        s.Tooltip.Should().Contain("not for this Target Environment");
    }

    [Fact]
    public void Blocked_APIs_in_the_unattended_list_make_the_pill_amber_with_the_lists_own_count()
    {
        IReadOnlyList<UnattendedApiSignInResult> results =
        [
            new("Person", "/api/person", true, false, "testbruker01@example.no", null),
            new("Skole", "/api/skole", false, false, null, "No token for /api/skole: the account has no access."),
            new("Kodeverk", "/api/kodeverk", false, true, null, null),
        ];
        var s = SignInStatusLight.Decide(Ready, null, null, "qa", engine: Engine(RuntimeAuthenticationState.Authenticated, "Validated."), unattendedApis: results);

        var listCount = AuthenticationWorkflowPanel.UnattendedRows(results).Count(r => r.NeedsSignIn);
        listCount.Should().Be(1);
        (s.Key, s.Label, s.Tone).Should().Be((SignInStatusLight.UnattendedLimited, $"Unattended · {listCount} API blocked", "warn"));
        s.Tooltip.Should().Contain("1 of 2 APIs is blocked").And.Contain("Skole: No token for /api/skole");
        s.Href.Should().Contain("tab=auth");
        SignInStatusLight.NoPersonSignIn(s).Should().BeFalse("the other APIs still sign in");
    }

    [Fact]
    public void All_unattended_APIs_signed_in_stays_green_and_says_so()
    {
        IReadOnlyList<UnattendedApiSignInResult> results = [new("Person", "/api/person", true, false, "testbruker01@example.no", null)];
        var s = SignInStatusLight.Decide(Ready, null, null, "qa", engine: Engine(RuntimeAuthenticationState.Authenticated, "Validated."), unattendedApis: results);

        (s.Key, s.Tone).Should().Be(("unattended", "ok"));
        s.Tooltip.Should().Contain("Signed in to all 1 API that need it");
    }

    [Fact]
    public void Attended_counts_the_same_rows_as_the_Sign_in_per_API_step()
    {
        IReadOnlyList<ApiSignInArea> rows =
        [
            new("Person", "/api/person", ApiSignInState.SignedIn, null, null, null, ""),
            new("Skole", "/api/skole", ApiSignInState.NotSignedIn, null, null, null, ""),
            new("Plan", "/api/plan", ApiSignInState.Refused, null, null, null, ""),
            new("Kodeverk", "/api/kodeverk", ApiSignInState.NoSignInNeeded, null, null, null, ""),
        ];
        var proxy = new LocalHttpsProxyStatus { AuthenticatedCredentialAvailable = true, ObservedEndpoints = SignInStatusLightTests.Verified };
        var bound = new LocalHttpsProxyBinding(LocalHttpsProxyBindingState.Bound, "Automated runs use your sign-in from the Local HTTPS proxy (m2lbqa.example.no).", "qa", "m2lbqa.example.no");

        var s = SignInStatusLight.Decide(null, proxy, bound, "qa", apiSignIns: rows);
        var step = AuthenticationWorkflow.ApiSignInsStep(rows, AuthSessionDimension.Authenticated);

        step.Pending.Should().Be(2);
        s.Label.Should().Be($"Attended · {step.Pending} APIs not signed in");
        s.Tone.Should().Be("warn");
    }

    [Fact]
    public void Attended_with_every_API_signed_in_says_signed_in()
    {
        var proxy = new LocalHttpsProxyStatus { AuthenticatedCredentialAvailable = true, ObservedEndpoints = SignInStatusLightTests.Verified };
        var bound = new LocalHttpsProxyBinding(LocalHttpsProxyBindingState.Bound, "Automated runs use your sign-in from the Local HTTPS proxy (m2lbqa.example.no).", "qa", "m2lbqa.example.no");

        var s = SignInStatusLight.Decide(null, proxy, bound, "qa", apiSignIns: [new("Person", "/api/person", ApiSignInState.SignedIn, null, null, null, "")]);

        (s.Key, s.Label, s.Tone).Should().Be(("attended", "Attended · signed in", "ok"));
        s.Tooltip.Should().Contain("Every API that needs a sign-in has one");
    }
}

/// <summary>Known gaps 2026-12-14: the rendered pill reads the engine's per-API answer the Authentication tab stored (ApiSignInRows), and re-reads it
/// when a new answer arrives — set once per read, no flip.</summary>
[Collection("UnattendedLoginStateCache")]
public sealed class SignInHeaderEngineRenderTests : BunitContext
{
    [Fact]
    public void A_new_unattended_per_API_answer_turns_the_pill_amber_with_the_same_count()
    {
        ApiSignInRows.ForgetUnattended();
        var profile = new FrontendAnalysisProfile { Id = "qa-engine", Name = "M2LB QA", TargetUrl = "https://m2lbqa.example.no/" };
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(x => x.ActiveProfile).Returns(profile);
        settings.SetupGet(x => x.Settings).Returns(new BirkNext.Web.Models.FrontendAnalysisSettings { Profiles = [profile] });
        var auth = new Mock<IBrowserAuthenticationApiService>();
        auth.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((UnattendedLoginView?)new UnattendedLoginView { Enabled = true, Configured = true, State = UnattendedLoginState.Ready, TestIdentity = "testbruker01@example.no" }, (string?)null));
        var runtime = new Mock<IRuntimeAuthenticationApiService>();
        runtime.Setup(x => x.ResolveAsync(It.IsAny<IReadOnlyList<RuntimeAuthenticationRequest>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new RuntimeAuthenticationResolution { Effective = RuntimeAuthenticationMode.Unattended, State = RuntimeAuthenticationState.Authenticated, Reason = "Validated.", Identity = "testbruker01@example.no" }]);
        Services.AddSingleton(settings.Object);
        Services.AddSingleton(auth.Object);
        Services.AddSingleton(runtime.Object);
        UnattendedLoginStateCache.Forget();
        try
        {
            var light = Render<SignInStatusLight>();
            light.WaitForAssertion(() => light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be("unattended"));
            light.Find("[data-testid=sign-in-status]").TextContent.Should().Contain("Unattended · validated");

            ApiSignInRows.RememberUnattended("qa-engine", "https://m2lbqa.example.no/",
                [new("Person", "/api/person", true, false, "testbruker01@example.no", null), new("Skole", "/api/skole", false, false, null, "Blocked by Entra: MFA prompt")]);

            light.WaitForAssertion(() => light.Find("[data-testid=sign-in-status]").GetAttribute("data-state").Should().Be(SignInStatusLight.UnattendedLimited));
            light.Find("[data-testid=sign-in-status]").TextContent.Should().Contain("Unattended · 1 API blocked");
            light.Find("[data-testid=sign-in-status]").GetAttribute("title").Should().Contain("Skole: Blocked by Entra: MFA prompt");
        }
        finally
        {
            ApiSignInRows.ForgetUnattended();
            UnattendedLoginStateCache.Forget();
        }
    }
}
