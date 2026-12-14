using BirkNext.ApiReview;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-10 (user: «cant we add these to this flow?»; «list of all apis»; «create a spinner and a button check»; «interactive.. each api name..
/// search action in API (like person)»): Target Environments → Authentication → Sign-in per API lists every API with the dedicated browser's
/// sign-in, the action in the application that calls it, and its operations. It never opens a tab.
/// </summary>
public sealed class ApiSignInStepTests : BunitContext
{
    private const string App = "https://app.example.test";

    private static ApiSignInArea Area(string name, ApiSignInState state, string? action = null, params ApiSignInOperation[] ops) =>
        new(name, "/api/" + name.ToLowerInvariant(), state, state == ApiSignInState.SignedIn ? DateTimeOffset.UtcNow : null,
            state == ApiSignInState.Refused ? DateTimeOffset.UtcNow : null, $"{App}/{name.ToLowerInvariant()}", $"Advice for {name}.") { Action = action, Operations = [.. ops] };

    [Fact]
    public void The_step_counts_signed_in_APIs_and_is_blocked_while_one_is_refused()
    {
        var step = AuthenticationWorkflow.ApiSignInsStep(
            [Area("Autorisasjon", ApiSignInState.SignedIn), Area("Skole", ApiSignInState.Refused), Area("Kodeverk", ApiSignInState.NoSignInNeeded)], AuthSessionDimension.Authenticated);
        step.Id.Should().Be("api-sign-ins");
        step.StatusLabel.Should().Be("1 of 2 APIs signed in", "an API without a sign-in requirement is not counted");
        step.State.Should().Be(AuthWorkflowStepState.Blocked);

        AuthenticationWorkflow.ApiSignInsStep([Area("Person", ApiSignInState.SignedIn)], AuthSessionDimension.Authenticated).State.Should().Be(AuthWorkflowStepState.Done);
        AuthenticationWorkflow.ApiSignInsStep([], AuthSessionDimension.NotStarted).State.Should().Be(AuthWorkflowStepState.Waiting, "nothing to check before sign-in");
    }

    [Fact]
    public void Endpoint_Discovery_adds_the_APIs_the_session_has_not_called_with_their_operations()
    {
        var seen = new[] { Area("Person", ApiSignInState.SignedIn, null, new ApiSignInOperation("searchBarn", $"{App}/person", 2)) };
        var known = new[]
        {
            new ApiReviewTarget { Host = "app.example.test", BasePath = "/api/person/graphql", AuthRequired = true,
                Operations = [new ApiReviewOperation { OperationName = "searchBarn" }, new ApiReviewOperation { OperationName = "getBarn" }] },
            new ApiReviewTarget { Host = "app.example.test", BasePath = "/api/skole/graphql", AuthRequired = true, Operations = [new ApiReviewOperation { OperationName = "getSkolerapporter" }] },
            new ApiReviewTarget { Host = "other.example.test", BasePath = "/api/x/graphql", AuthRequired = true },
        };

        var all = AuthenticationWorkflow.AllApis(seen, known, App);

        all.Select(a => a.Name).Should().Equal("Skole", "Person");
        all.Single(a => a.Name == "Person").Operations.Select(o => (o.Name, o.Calls)).Should().Equal(("searchBarn", 2), ("getBarn", 0));
        var skole = all.Single(a => a.Name == "Skole");
        skole.State.Should().Be(ApiSignInState.NotSignedIn);
        // 2026-12-14 (intent changed: no guessed pages): Endpoint Discovery knows the API, not the page that calls it; /skole was made up from the
        // API's name. Now no page, no action and the plain «can't be signed in attended» text.
        skole.Page.Should().BeNull();
        skole.Action.Should().BeNull();
        skole.Advice.Should().StartWith("Not signed in yet.").And.Contain(ApiSignInRecipes.NoPage);
    }

    private IRenderedComponent<AuthenticationWorkflowPanel> Panel(IReadOnlyList<ApiSignInArea> apis, bool busy = false, Action? onCheck = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var step = AuthenticationWorkflow.ApiSignInsStep(apis, AuthSessionDimension.Authenticated);
        var state = new AuthenticationWorkflowState(AuthenticationMode.Attended, AuthConfigurationDimension.Validated, AuthSessionDimension.Authenticated,
            AuthTestingDimension.Verified, "Signed in — Session verified", "", [step]);
        return Render<AuthenticationWorkflowPanel>(p => p.Add(c => c.State, state).Add(c => c.ApiSignIns, apis).Add(c => c.ApiSignInsBusy, busy)
            .Add(c => c.OnCheckApiSignIns, () => onCheck?.Invoke()));
    }

    [Fact]
    public void Each_API_shows_the_action_that_calls_it_and_search_and_filter_narrow_the_list()
    {
        var apis = new[]
        {
            Area("Skole", ApiSignInState.Refused, "On /skole: open the list (getSkolerapporter)", new ApiSignInOperation("getSkolerapporter", null, 0)),
            Area("Person", ApiSignInState.NotSignedIn, "On /person: search (searchBarn)", new ApiSignInOperation("searchBarn", $"{App}/person", 3)),
            Area("Autorisasjon", ApiSignInState.SignedIn, null),
        };
        var panel = Panel(apis);

        panel.FindAll("[data-testid=awf-api]").Should().HaveCount(3);
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-action]").TextContent.Should().Be("On /person: search (searchBarn)");
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-op]").TextContent.Should().Contain("searchBarn ×3");
        panel.Find("[data-api='/api/person'] [data-testid=awf-api-page]").TextContent.Should().Be($"{App}/person");
        panel.FindAll("a[href], [target=_blank]").Should().BeEmpty("nothing on this step opens a page or a tab");

        panel.Find("[data-testid=awf-api-search]").Input("searchB");
        panel.FindAll("[data-testid=awf-api]").Select(e => e.GetAttribute("data-api")).Should().Equal("/api/person");

        panel.Find("[data-testid=awf-api-search]").Input("");
        panel.Find("[data-testid=awf-api-filter]").TextContent.Should().Contain("Needs action (2)").And.Contain("Signed in (1)");
    }

    [Fact]
    public void Check_sign_ins_shows_the_shared_spinner_while_it_reads()
    {
        var checks = 0;
        Panel([Area("Person", ApiSignInState.SignedIn)], onCheck: () => checks++).Find("[data-testid=awf-api-check]").Click();
        checks.Should().Be(1);

        var busy = Panel([Area("Person", ApiSignInState.SignedIn)], busy: true);
        busy.Find("[data-testid=awf-api-checking]").TextContent.Should().Contain("Checking the dedicated browser's sign-ins");
    }
}
