using BirkNext.LocalHttpsProxy;
using BirkNext.RuntimeAuthentication;
using BirkNext.Ui;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 (common sign-in engine): the kit's SignInModeChoice and ApiSignInList, and Target Environments › Authentication › Sign-in per API
/// in both modes — Unattended has no dedicated-browser actions and one «Get tokens for all APIs»; Attended opens each page once.
/// </summary>
public sealed class SignInKitAndModesTests : BunitContext
{
    private const string App = "https://app.example.test";

    [Fact]
    public void SignInModeChoice_shows_live_state_tooltips_and_why_a_way_cannot_be_chosen()
    {
        string? chosen = null;
        var cut = Render<SignInModeChoice>(p => p.Add(c => c.Options, new SignInModeOption[]
            {
                new("Attended", "Attended", "Signed in", UiColor.Success) { Detail = "Your own sign-in.", IsDefault = true },
                new("Unattended", "Unattended", "Validated", UiColor.Success) { Detail = "As the test account." },
                new("None", "None", "Public only", UiColor.Neutral) { DisabledReason = "Every selected API needs a sign-in." },
            })
            .Add(c => c.Selected, "Attended").Add(c => c.SelectedChanged, (string k) => chosen = k));

        cut.FindAll("[data-testid=ui-signin-option]").Should().HaveCount(3);
        cut.Find("[data-testid=ui-signin-mode-attended]").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=ui-signin-default]").TextContent.Should().Contain("Default");
        var none = cut.Find("[data-mode=None]");
        none.GetAttribute("title").Should().Be("Every selected API needs a sign-in.", "a disabled way says why in its tooltip");
        none.TextContent.Should().Contain("Every selected API needs a sign-in.", "and visibly");
        cut.Find("[data-testid=ui-signin-mode-none]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-mode=Unattended]").GetAttribute("title").Should().Be("As the test account.");

        cut.Find("[data-testid=ui-signin-mode-unattended]").Change("Unattended");
        chosen.Should().Be("Unattended");
    }

    [Fact]
    public void ApiSignInList_counts_the_rows_that_need_a_sign_in_and_shows_the_explanation_once()
    {
        var cut = Render<ApiSignInList>(p => p.Add(c => c.Rows, new ApiSignInListRow[]
            {
                new("a", "Person", "Signed in", UiColor.Success) { Path = "/api/person" },
                new("b", "Skole", "Not signed in yet", UiColor.Warning) { Path = "/api/skole", NeedsSignIn = true, ActionLabel = "Open page", ActionTooltip = "Opens /skole." },
                new("c", "Hendelse", "Blocked", UiColor.Danger) { NeedsSignIn = true, Details = "No token for /api/hendelse." },
            })
            .Add(c => c.Explanation, "Explained once."));

        cut.Find("[data-testid=ui-api-signin-count]").TextContent.Trim().Should().Be("2 APIs not signed in");
        cut.FindAll("[data-testid=ui-api-signin-row]").Count(r => r.GetAttribute("data-needs-sign-in") == "true").Should().Be(2, "the count is the rows");
        cut.FindAll("[data-testid=ui-api-signin-explanation]").Should().ContainSingle().Which.TextContent.Should().Be("Explained once.");
        cut.Find("[data-api=b] [data-testid=ui-api-signin-action]").GetAttribute("title").Should().Be("Opens /skole.");
        cut.FindAll("[data-api=a] [data-testid=ui-api-signin-action]").Should().BeEmpty();
    }

    private static AuthenticationWorkflowState State(AuthenticationMode mode, params AuthWorkflowStep[] steps) =>
        new(mode, AuthConfigurationDimension.Validated, AuthSessionDimension.Authenticated, AuthTestingDimension.Verified, "Signed in", "", [.. steps]);

    [Fact]
    public void Unattended_has_no_dedicated_browser_actions_and_gets_a_token_per_API_from_the_engine()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var asked = 0;
        IReadOnlyList<UnattendedApiSignInResult> results =
        [
            new("Person", "/api/person", true, false, "testbruker01@example.no", null),
            new("Skole", "/api/skole", false, false, null, "Blocked by Entra: MFA registration."),
            new("Config", "/api/config", false, true, null, null),
        ];
        var panel = Render<AuthenticationWorkflowPanel>(p => p.Add(c => c.State, State(AuthenticationMode.Unattended))
            .Add(c => c.UnattendedApiSignIns, results).Add(c => c.OnGetUnattendedTokens, () => asked++));

        panel.FindAll("[data-testid=awf-api-open], [data-testid=awf-api-open-all], [data-testid=awf-api-check], [data-testid=awf-api-term]").Should().BeEmpty(
            "Unattended never opens a page in the dedicated browser");
        panel.Markup.Should().NotContain("dedicated browser, in the tab");
        var rows = panel.FindAll("[data-testid=ui-api-signin-row]");
        rows.Select(r => r.QuerySelector("[data-testid=ui-api-signin-state]")!.TextContent.Trim())
            .Should().Equal("Signed in as testbruker01@example.no", "Blocked", "No sign-in needed");
        panel.Find("[data-api='/api/skole'] [data-testid=ui-api-signin-note]").TextContent.Should().Be("Blocked by Entra: MFA registration.");
        panel.Find("[data-testid=ui-api-signin-count]").TextContent.Trim().Should().Be("1 API not signed in", "the header count matches the rows");

        panel.Find("[data-testid=awf-unattended-get-tokens]").Click();
        asked.Should().Be(1);
    }

    [Fact]
    public async Task Attended_sign_in_to_all_remaining_opens_each_page_once()
    {
        var profile = new ApiSignInArea("Person", "/api/person", ApiSignInState.NotSignedIn, null, null, null, "a")
            { SignInRoute = "/person/{id}", SearchRoute = "/person", AlsoSignsIn = ["Hendelse", "Tjeneste"] };
        IReadOnlyList<ApiSignInArea> apis =
        [
            profile,
            profile with { Name = "Hendelse", Path = "/api/hendelse", AlsoSignsIn = ["Person", "Tjeneste"] },
            profile with { Name = "Tjeneste", Path = "/api/tjeneste", AlsoSignsIn = ["Person", "Hendelse"] },
            new("Rapport", "/api/rapport", ApiSignInState.NotSignedIn, null, null, null, $"Not signed in yet. {ApiSignInRecipes.NoPage}"),
        ];
        var sent = new List<ApiSignInOpenRequest>();
        using var assistant = new ApiSignInAssistant(() => new LocalHttpsProxySessionRequest("s1", "qa", new string('a', 64)), () => App,
            r => { sent.Add(r); return Task.FromResult(new ApiSignInOpenResult(true, "Opened.")); },
            () => Task.FromResult<IReadOnlyList<ApiSignInArea>?>([.. apis.Select(a => a with { State = ApiSignInState.SignedIn })]),
            () => Task.CompletedTask, (_, _) => Task.CompletedTask);

        await assistant.OpenAsync(apis);

        sent.Should().ContainSingle("one profile page signs in to Person, Hendelse and Tjeneste; Rapport has no page")
            .Which.Should().Match<ApiSignInOpenRequest>(r => r.Route == "/person" && r.SearchTerm == "Anand" && r.OpenResult == "/person/");
        assistant.Progress.Keys.Should().BeEquivalentTo(["/api/person", "/api/hendelse", "/api/tjeneste"]);
        assistant.RecipeFor(apis[3]).Should().BeNull("no page known → no button");
        AuthenticationWorkflowPanel.SignedInBy(apis[0]).Should().Be("Signed in by searching on /person and opening the first hit (/person/{id}) (also Hendelse, Tjeneste).");
    }
}
