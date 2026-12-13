using BirkNext.LocalHttpsProxy;
using BirkNext.TestData;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-13 (user: «Can't we open the dedicated browser directly with /person and Anand as search criteria so that we don't have to check
/// sign-ins manually?»): each API that needs a sign-in has «Open in dedicated browser» (what it does is said next to it and in its tooltip),
/// the Test Data term is shown and editable, «Sign in to all remaining» does them in turn, and the line then follows the automatic check.
/// </summary>
public sealed class ApiSignInOpenPanelTests : BunitContext
{
    private const string App = "https://app.example.test";

    private static ApiSignInArea Area(string name, ApiSignInState state, string? page, params ApiSignInOperation[] ops) =>
        new(name, "/api/" + name.ToLowerInvariant(), state, null, null, page, $"Advice for {name}.") { Operations = [.. ops], Action = ApiSignInActions.Text(ops, page) };

    private static readonly IReadOnlyList<ApiSignInArea> Apis =
    [
        Area("Person", ApiSignInState.NotSignedIn, $"{App}/person", new ApiSignInOperation("SearchBarn", null, 0)),
        Area("Autorisasjon", ApiSignInState.Refused, $"{App}/", new ApiSignInOperation("GET /api/autorisasjon/v1/me", $"{App}/", 1)),
        Area("Skole", ApiSignInState.SignedIn, $"{App}/skole"),
    ];

    private IRenderedComponent<AuthenticationWorkflowPanel> Panel(IReadOnlyList<ApiSignInArea> apis, ApiSignInAssistant? assist)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var step = AuthenticationWorkflow.ApiSignInsStep(apis, AuthSessionDimension.Authenticated);
        var state = new AuthenticationWorkflowState(AuthenticationMode.Attended, AuthConfigurationDimension.Validated, AuthSessionDimension.Authenticated,
            AuthTestingDimension.Verified, "Signed in — Session verified", "", [step]);
        return Render<AuthenticationWorkflowPanel>(p => p.Add(c => c.State, state).Add(c => c.ApiSignIns, apis).Add(c => c.ApiSignInAssist, assist));
    }

    private static ApiSignInAssistant Assistant(List<ApiSignInOpenRequest> sent, LocalHttpsProxySessionRequest? session = null) =>
        new(() => session ?? new LocalHttpsProxySessionRequest("s1", "qa", new string('a', 64)), () => App,
            request => { sent.Add(request); return Task.FromResult(new ApiSignInOpenResult(true, "Opened.")); },
            () => Task.FromResult<IReadOnlyList<ApiSignInArea>?>([.. Apis.Select(a => a with { State = ApiSignInState.SignedIn })]),
            () => Task.CompletedTask, (_, _) => Task.CompletedTask);

    private static async Task<ApiSignInAssistant> WithTermAsync(ApiSignInAssistant assistant)
    {
        await assistant.LoadTermAsync("qa", "QA", () => Task.FromResult<IReadOnlyList<TestDataResourceView>?>(
        [
            new TestDataResourceView
            {
                Alias = "qa-testbarn", Label = "M2LB QA – alle testbarn",
                Content = new TestDataResourceContent
                {
                    Kind = TestDataResourceKind.Dataset,
                    Rows = [new("o", [new("navn", TestDataPrimitive.String, "M2LB Ajaybarn Anand"), new("birkId", TestDataPrimitive.BirkId, "B022-0059")])],
                },
            },
        ]));
        return assistant;
    }

    [Fact]
    public async Task Each_API_needing_a_sign_in_offers_Open_in_dedicated_browser_with_the_Test_Data_term()
    {
        var sent = new List<ApiSignInOpenRequest>();
        var panel = Panel(Apis, await WithTermAsync(Assistant(sent)));

        panel.FindAll("[data-testid=awf-api-open]").Select(b => (b.GetAttribute("data-route"), b.GetAttribute("data-search")))
            .Should().Equal(("/person", "Anand"), ("/", ""));
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-open-what]").TextContent.Should().Be("Opens /person and searches for «Anand»");
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-open]").GetAttribute("title").Should()
            .Be("In the dedicated browser, BirkNext opens /person and searches for «Anand», so the application calls /api/person.");
        panel.FindAll("[data-api='/api/skole'] [data-testid=awf-api-open]").Should().BeEmpty("a signed-in API needs nothing");
        panel.Find("[data-testid=awf-api-term] input, input[data-testid=awf-api-term]").GetAttribute("value").Should().Be("Anand");
        panel.Find("[data-testid=awf-api-term-source]").TextContent.Should().Be("From Test Data «M2LB QA – alle testbarn»: M2LB Ajaybarn Anand. Change it if you like.");
        panel.Find("[data-testid=awf-api-open-all]").TextContent.Should().Contain("Sign in to all remaining (2)");

        await panel.InvokeAsync(() => panel.Find("[data-api='/api/person'] [data-testid=awf-api-open]").Click());

        sent.Should().ContainSingle().Which.Should().Match<ApiSignInOpenRequest>(r => r.Route == "/person" && r.SearchTerm == "Anand" && r.Api == "/api/person");
    }

    [Fact]
    public async Task The_search_info_stands_out_in_an_Info_box_with_the_term_Copy_Change_what_BirkNext_does_and_the_fallback()
    {
        // 2026-12-13 (user: the search info must be clearly shown, with a background colour): kit Alert, Info severity (tokens, light and dark).
        var panel = Panel(Apis, await WithTermAsync(Assistant([])));
        var box = panel.Find("[data-api='/api/person'] [data-testid=awf-api-search-info]");
        box.ClassList.Should().Contain("ui-alert").And.Contain("ui-alert-info");
        box.QuerySelector(".ui-alert-title")!.TextContent.Should().Be("BirkNext opens /person and searches for «Anand»");
        box.QuerySelector("[data-testid=awf-api-search-chip]")!.TextContent.Trim().Should().Be("Search: Anand", "the search term is inside the highlighted box");
        box.QuerySelector("[data-testid=awf-api-term-copy]")!.GetAttribute("title").Should().Be("Copies the search term, for a search by hand.");
        box.QuerySelector("[data-testid=awf-api-term-edit]")!.TextContent.Trim().Should().Be("Change");
        box.QuerySelector("[data-testid=awf-api-open]").Should().NotBeNull("the one-click action is in the same box");
        box.QuerySelector("[data-testid=awf-api-assist-advice]")!.TextContent.Should().Be(
            "Not signed in yet. «Open in dedicated browser» opens /person in the tab you signed in with and searches for «Anand»; the application then calls SearchBarn. " +
            "Other tabs of the application can stay open; if BirkNext can't tell which one you signed in with, it opens the page in a new tab. " +
            "You only sign in (with MFA) if the application asks. The sign-in is then checked automatically; «Check sign-ins» is only a fallback.");
        box.TextContent.Should().NotContain("close all", "several tabs are fine (audit G3)");
        box.QuerySelector("[data-testid=awf-api-fallback]")!.TextContent.Should().Be(
            "If the automatic search can't run: search for «Anand» on /person yourself, in the tab you signed in with.");
        panel.FindAll("[data-api='/api/person'] [data-testid=awf-api-advice]").Should().BeEmpty("the box replaces the old «press Check sign-ins» advice");

        var start = panel.Find("[data-api='/api/autorisasjon'] [data-testid=awf-api-search-info]");
        start.QuerySelector("[data-testid=awf-api-search-chip]").Should().BeNull("a page without a search has no search term");
        start.QuerySelector("[data-testid=awf-api-fallback]")!.TextContent.Should().Be("If it can't open the page: open / yourself, in the tab you signed in with.");
    }

    [Fact]
    public async Task Sign_in_to_all_remaining_opens_each_in_turn_and_the_lines_follow_the_check()
    {
        var sent = new List<ApiSignInOpenRequest>();
        var assistant = await WithTermAsync(Assistant(sent));
        var panel = Panel(Apis, assistant);

        await panel.InvokeAsync(() => panel.Find("[data-testid=awf-api-open-all]").Click());
        panel.Render();

        sent.Select(r => (r.Api, r.Route, r.SearchTerm)).Should().Equal(("/api/person", "/person", "Anand"), ("/api/autorisasjon", "/", null));
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-progress]").TextContent.Should().Contain("Waiting for /api/person… signed in");
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-progress]").GetAttribute("data-state").Should().Be("SignedIn");

        // Once the list says Signed in, the Info box goes away but the outcome stays visible (found by the stand-in journey).
        panel.Render(p => p.Add(x => x.ApiSignIns, (IReadOnlyList<ApiSignInArea>)[.. Apis.Select(a => a.Path == "/api/person" ? a with { State = ApiSignInState.SignedIn } : a)]));
        panel.FindAll("[data-api='/api/person'] [data-testid=awf-api-search-info]").Should().BeEmpty();
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-progress]").TextContent.Should().Contain("Waiting for /api/person… signed in");
    }

    /// <summary>2026-12-13 (audit G3): several tabs are fine. A page BirkNext had to open in a new tab says so; a refusal is shown as the backend said it.</summary>
    [Fact]
    public async Task A_page_opened_in_a_new_tab_says_so_and_a_refusal_is_shown_as_given()
    {
        var answers = new Queue<ApiSignInOpenResult>(
        [
            new(true, "Opened /person and searched for «Anand» in a new tab of the dedicated browser.") { NewTab = true },
            new(false, "2 tabs of the application are open in the dedicated browser and BirkNext cannot tell which one you signed in with. Use the application once in that tab (then BirkNext knows it), or reload the Browser Companion so BirkNext can open the page in a new tab."),
        ]);
        var assistant = await WithTermAsync(new ApiSignInAssistant(() => new LocalHttpsProxySessionRequest("s1", "qa", new string('a', 64)), () => App,
            _ => Task.FromResult(answers.Dequeue()),
            () => Task.FromResult<IReadOnlyList<ApiSignInArea>?>(Apis), () => Task.CompletedTask, (_, _) => Task.FromCanceled(new CancellationToken(true))));
        var panel = Panel(Apis, assistant);

        await panel.InvokeAsync(() => panel.Find("[data-testid=awf-api-open-all]").Click());
        panel.Render();

        panel.Find("[data-api='/api/person'] [data-testid=awf-api-progress]").TextContent.Should().Contain("Searched for «Anand» in a new tab — waiting for /api/person…");
        var refused = panel.Find("[data-api='/api/autorisasjon'] [data-testid=awf-api-progress]");
        refused.GetAttribute("data-state").Should().Be("Failed");
        refused.TextContent.Should().Contain("cannot tell which one you signed in with").And.NotContain("close all");
    }

    [Fact]
    public void Without_the_dedicated_browsers_session_nothing_is_offered()
    {
        var panel = Panel(Apis, null);
        panel.FindAll("[data-testid=awf-api-open], [data-testid=awf-api-open-all], [data-testid=awf-api-term]").Should().BeEmpty();
        panel.Find("[data-testid=awf-api-check]").Should().NotBeNull("Check sign-ins stays as the fallback");
    }

    [Fact]
    public async Task Without_test_children_the_default_Anand_is_offered_and_an_emptied_term_still_opens_the_page()
    {
        var sent = new List<ApiSignInOpenRequest>();
        var assistant = Assistant(sent);
        await assistant.LoadTermAsync("qa", "QA", () => Task.FromResult<IReadOnlyList<TestDataResourceView>?>([]));
        var panel = Panel(Apis, assistant);

        // 2026-12-13 user decision: «Anand» is the default Person search term, shown and editable.
        assistant.Term.Should().Be("Anand");
        panel.Find("[data-testid=awf-api-term-source]").TextContent.Should().Contain("Default search term (QA test child M2LB Ajaybarn Anand");
        await panel.InvokeAsync(() => panel.Find("[data-api='/api/person'] [data-testid=awf-api-open]").Click());
        sent.Single().SearchTerm.Should().Be("Anand");

        // A tester who empties the field still gets the page opened (no search).
        sent.Clear();
        assistant.Term = "";
        panel.Render();
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-open]").GetAttribute("title").Should().Contain("(no search term: write one above)");
        await panel.InvokeAsync(() => panel.Find("[data-api='/api/person'] [data-testid=awf-api-open]").Click());
        sent.Single().SearchTerm.Should().BeNull();
    }

    /// <summary>2026-12-13 (user: «In the older version we had /person in Check sign-ins. How is it handled now?»): when only Autorisasjon has been
    /// called in this session, Person — known from the application's API areas — is listed «Not used yet» with its one-click sign-in, and
    /// «Sign in to all remaining» includes it.</summary>
    [Fact]
    public async Task Person_is_offered_before_first_use_when_only_Autorisasjon_has_been_seen()
    {
        IReadOnlyList<ApiSignInArea> apis =
        [
            Area("Person", ApiSignInState.NotSignedIn, $"{App}/person", new ApiSignInOperation("SearchBarn", $"{App}/person", 0)) with
            {
                NotUsedYet = true, KnownFrom = "the application's API areas", Advice = "Not used yet in this session (known from the application's API areas).",
            },
            Area("Autorisasjon", ApiSignInState.SignedIn, $"{App}/", new ApiSignInOperation("GET /api/autorisasjon/v1/me", $"{App}/", 1)),
            Area("Versions", ApiSignInState.NoSignInNeeded, null) with { NotUsedYet = true, KnownFrom = "the application's API areas" },
        ];
        var sent = new List<ApiSignInOpenRequest>();
        var panel = Panel(apis, await WithTermAsync(Assistant(sent)));

        var person = panel.Find("[data-api='/api/person']");
        person.GetAttribute("data-state").Should().Be("NotSignedIn");
        person.QuerySelector("[data-testid=awf-api-state]")!.TextContent.Trim().Should().Be("Not used yet");
        person.QuerySelector("[data-testid=awf-api-state]")!.GetAttribute("title").Should().Contain("known to call this API (from the application's API areas)");
        panel.Find("[data-api='/api/versions'] [data-testid=awf-api-state]").TextContent.Trim().Should().Be("No sign-in needed");
        panel.Find("[data-testid=awf-api-open-all]").TextContent.Should().Contain("Sign in to all remaining (1)", "Versions needs no sign-in and Autorisasjon is signed in");
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-open-what]").TextContent.Should().Be("Opens /person and searches for «Anand»");

        await panel.InvokeAsync(() => panel.Find("[data-testid=awf-api-open-all]").Click());

        sent.Should().ContainSingle().Which.Should().Match<ApiSignInOpenRequest>(r => r.Api == "/api/person" && r.Route == "/person" && r.SearchTerm == "Anand");
    }
}
