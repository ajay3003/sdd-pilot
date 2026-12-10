using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>2026-12-10 (user: «cant we add these to this flow?»): Sign-in per API lists every API the dedicated browser's session has seen or a
/// run was refused on, with what to do in the dedicated browser. No API or page name is hard-coded.</summary>
public sealed class ApiSignInOverviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 14, 30, 0, TimeSpan.Zero);
    private const string Host = "app.example.test";

    private static ObservedCall Call(string path, bool bearer, string? referer = null, string? operation = null) => new()
    {
        Host = Host, Path = path, Method = "POST", BearerSent = bearer, ObservedAt = Now.AddMinutes(-5), GraphQlOperationName = operation,
        RequestHeaders = referer is null ? [] : [new ObservedField("Referer", referer)],
    };

    [Fact]
    public void Seen_signed_in_refused_and_public_APIs_each_get_their_state_and_advice()
    {
        var calls = new[]
        {
            Call("/api/autorisasjon/graphql", true, $"https://{Host}/skole"),
            Call("/api/person/graphql", true, $"https://{Host}/person", "searchBarn"),
            Call("/api/person/graphql", true, $"https://{Host}/person", "searchBarn"),
            Call("/api/person/graphql", true, $"https://{Host}/person", "getBarn"),
            Call("/api/kodeverk/v1/list", false, $"https://{Host}/"),
            Call("/_framework/app.wasm", false),
            Call("/appsettings.json", false),
        };
        var signIns = new[] { ($"{Host}/api/autorisasjon", Now.AddMinutes(-7), Now.AddMinutes(50)) };
        var refusals = new[] { ($"{Host}/api/skole", Now.AddMinutes(-1)) };

        var list = ApiSignInOverview.Build(calls, signIns, refusals, Now);

        list.Select(a => (a.Name, a.State)).Should().Equal(
            ("Skole", ApiSignInState.Refused), ("Person", ApiSignInState.NotSignedIn), ("Autorisasjon", ApiSignInState.SignedIn), ("Kodeverk", ApiSignInState.NoSignInNeeded));
        var person = list.Single(a => a.Name == "Person");
        person.Action.Should().Be("On /person: search — the application then calls searchBarn", "a plain action, the operation only as a note");
        person.Operations.Select(o => (o.Name, o.Calls)).Should().Equal(("searchBarn", 2), ("getBarn", 1));
        person.Advice.Should().Contain("dedicated browser").And.Contain("tab you signed in with").And.Contain("On /person: search");
        ApiSignInActions.Text([new ApiSignInOperation("GetBarn", $"https://{Host}/person", 5), new ApiSignInOperation("SearchBarn", null, 1)], null)
            .Should().Be("On /person: search — the application then calls SearchBarn", "a search is the action a tester does; opening one child needs a search first");
        ApiSignInActions.Verb("GET /api/autorisasjon/v1/users/x/accesses").Should().Be("use the page");
        ApiSignInActions.Verb("getSkolerapporter").Should().Be("open one item");
        ApiSignInActions.Verb("followUpList").Should().Be("open a list");
        list.Single(a => a.Name == "Skole").Advice.Should().Contain("HTTP 401").And.Contain("role does not include this API").And.Contain($"https://{Host}/skole", "a likely page when it was never called");
        list.Should().NotContain(a => a.Path.Contains("framework") || a.Path.Contains("appsettings"), "pages, files and settings are not APIs");
    }

    [Fact]
    public void An_expired_sign_in_and_a_sign_in_after_a_refusal()
    {
        var signIns = new[] { ($"{Host}/api/person", Now.AddHours(-2), Now.AddMinutes(-60)), ($"{Host}/api/skole", Now.AddMinutes(-1), Now.AddMinutes(59)) };
        var refusals = new[] { ($"{Host}/api/skole", Now.AddMinutes(-3)) };

        var list = ApiSignInOverview.Build([], signIns, refusals, Now);

        list.Single(a => a.Name == "Person").State.Should().Be(ApiSignInState.Expired);
        list.Single(a => a.Name == "Skole").State.Should().Be(ApiSignInState.SignedIn, "the dedicated browser signed in after the refused run");
    }

    [Fact]
    public void The_store_lists_area_sign_ins_and_refusals_without_any_token()
    {
        var store = new TransientAuthenticatedApiContextStore(() => Now);
        store.NoteRefused("p1", new Uri($"https://{Host}/api/skole/graphql"));
        store.Refusals("p1").Should().ContainSingle().Which.Area.Should().Be($"{Host}/api/skole");
        store.Refusals("p2").Should().BeEmpty();
        store.Invalidate("p1");
        store.Refusals("p1").Should().BeEmpty("ending the session clears its refusals");
    }
}
