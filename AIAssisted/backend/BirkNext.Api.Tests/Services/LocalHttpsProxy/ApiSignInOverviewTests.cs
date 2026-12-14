using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.ExecutionEvidence;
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
        // 2026-12-14 (intent changed: no guessed pages): Skole was never called on a page and no source page is known, so no page is made up
        // from its name (it used to say https://host/skole); it says it can't be signed in attended.
        var skole = list.Single(a => a.Name == "Skole");
        skole.Advice.Should().Contain("HTTP 401").And.Contain("role does not include this API").And.Contain(ApiSignInRecipes.NoPage).And.NotContain($"https://{Host}/skole");
        skole.Page.Should().BeNull();
        ApiSignInRecipes.For(skole, $"https://{Host}/").Should().BeNull("no page known → no button");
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
        store.NoteRefused("p1", "fp-1", new Uri($"https://{Host}/api/skole/graphql"));
        store.Refusals("p1", "fp-1").Should().ContainSingle().Which.Area.Should().Be($"{Host}/api/skole");
        store.Refusals("p2", "fp-1").Should().BeEmpty();
        store.Invalidate("p1");
        store.Refusals("p1", "fp-1").Should().BeEmpty("ending the session clears its refusals");
    }

    /// <summary>2026-12-13 (audit G4): a «Refused (401)» belongs to the environment context it happened in.</summary>
    [Fact]
    public void A_refusal_is_kept_per_environment_context_and_an_environment_change_drops_the_old_ones()
    {
        var store = new TransientAuthenticatedApiContextStore(() => Now);
        store.NoteRefused("p1", "fp-old", new Uri($"https://{Host}/api/skole/graphql"));

        store.Refusals("p1", "fp-new").Should().BeEmpty("another context never shows the old refusal, not even briefly");
        store.Refusals("p1", "fp-old").Should().ContainSingle();

        // The environment changed: the dedicated browser signs in under the new context — the old context's refusals go.
        ((ITransientCredentialSink)store).Store("p1", "fp-new", Host, ApprovedHostSet.Create($"https://{Host}/", null),
            "eyJhbGciOiJub25lIn0.eyJvaWQiOiJhIn0.sig", Now.AddMinutes(30), "JWT", observedPath: "/api/person/graphql");
        store.Refusals("p1", "fp-old").Should().BeEmpty("the environment changed");

        // A refusal under the new context also drops what was left of an older one, and the other profile keeps its own.
        store.NoteRefused("p2", "fp-x", new Uri($"https://{Host}/api/person/graphql"));
        store.NoteRefused("p1", "fp-old", new Uri($"https://{Host}/api/skole/graphql"));
        store.NoteRefused("p1", "fp-new", new Uri($"https://{Host}/api/person/graphql"));
        store.Refusals("p1", "fp-old").Should().BeEmpty();
        store.Refusals("p1", "fp-new").Should().ContainSingle().Which.Area.Should().Be($"{Host}/api/person");
        store.Refusals("p2", "fp-x").Should().ContainSingle("another environment is not touched");
    }

    [Fact]
    public void The_sign_in_overview_shows_no_refusal_of_another_context()
    {
        var store = new TransientAuthenticatedApiContextStore(() => Now);
        store.NoteRefused("p1", "fp-old", new Uri($"https://{Host}/api/skole/graphql"));
        var call = new ObservedCall { Host = Host, Path = "/api/skole/graphql", Method = "POST" };

        ApiSignInOverview.Build([call], store.AreaSignIns("p1", "fp-new"), store.Refusals("p1", "fp-new"), Now)
            .Should().NotContain(a => a.State == ApiSignInState.Refused);
        ApiSignInOverview.Build([call], store.AreaSignIns("p1", "fp-old"), store.Refusals("p1", "fp-old"), Now)
            .Should().Contain(a => a.State == ApiSignInState.Refused);
    }

    private static string TempDir() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "birknext-known-apis-" + Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>2026-12-13 (user: «In the older version we had /person in Check sign-ins. How is it handled now?»): after a restart, a new proxy
    /// session or a changed environment only the start page's API (Autorisasjon) had been called, so Person — and its «Open in dedicated browser» —
    /// was missing. The environment's API areas list it before first use; an area that needs no sign-in or is not supported is never remaining.</summary>
    [Fact]
    public void Known_API_areas_are_listed_before_first_use_and_only_sign_in_areas_count_as_remaining()
    {
        var dir = TempDir();
        try
        {
            var areas = new ApiAreaStore(dir);
            areas.Save("qa", new() { Area = "/api/person/graphql", Name = "Person", SignIn = ApiAreaSignIn.Person, Page = "/person", Operation = "SearchBarn" });
            areas.Save("qa", new() { Area = "/api/autorisasjon", Name = "Autorisasjon", SignIn = ApiAreaSignIn.Person });
            areas.Save("qa", new() { Area = "/api/versions", Name = "Versions", SignIn = ApiAreaSignIn.None });
            areas.Save("qa", new() { Area = "/api/person/v1/ingest", Name = "Ingest", SignIn = ApiAreaSignIn.ApiKey, Supported = false, NotSupportedReason = "Writes only." });
            areas.Save("qa", new() { Area = "/api/hendelse/v1/ingest", Name = "Hendelse ingest", SignIn = ApiAreaSignIn.ApiKey, Supported = false, NotSupportedReason = "Writes only." });
            areas.Save("qa", new() { Area = "/api/skole/v1/utdanning", Name = "Utdanning", SignIn = ApiAreaSignIn.ClientCredentials });
            var known = new ApiSignInKnownApis(areas).For("qa", $"https://{Host}/");
            var calls = new[] { Call("/api/autorisasjon/graphql", true, $"https://{Host}/") };
            var signIns = new[] { ($"{Host}/api/autorisasjon", Now.AddMinutes(-2), Now.AddMinutes(50)) };

            var list = ApiSignInOverview.Build(calls, signIns, [], Now, known);

            list.Select(a => (a.Name, a.State, a.NotUsedYet)).Should().Equal(
                ("Person", ApiSignInState.NotSignedIn, true), ("Autorisasjon", ApiSignInState.SignedIn, false), ("Versions", ApiSignInState.NoSignInNeeded, true));
            var person = list[0];
            person.KnownFrom.Should().Be(ApiSignInKnownApis.FromAreas);
            person.Page.Should().Be($"https://{Host}/person");
            person.Action.Should().Be("On /person: search — the application then calls SearchBarn");
            person.Advice.Should().StartWith("Not used yet in this session").And.Contain("On /person: search");
            ApiSignInRecipes.For(person, $"https://{Host}/").Should().BeEquivalentTo(new ApiSignInRecipe { Api = "/api/person", Route = "/person", Search = true, Operation = "SearchBarn" });
            list.Where(a => ApiSignInRecipes.For(a, $"https://{Host}/") is not null).Select(a => a.Name).Should().Equal(["Person"],
                "«Sign in to all remaining» counts Person only: Autorisasjon is signed in and Versions needs no sign-in");
            list.Should().NotContain(a => a.Path == "/api/skole" || a.Path == "/api/hendelse", "API credentials and not supported areas are never a dedicated-browser sign-in");
            list.Should().NotContain(a => a.State == ApiSignInState.Refused);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_known_API_that_the_dedicated_browser_has_called_is_signed_in_not_not_used_yet()
    {
        var known = new[] { new KnownApi($"{Host}/api/person", true, $"https://{Host}/person", [new ApiSignInOperation("SearchBarn", $"https://{Host}/person", 0)], ApiSignInKnownApis.FromAreas) };
        var calls = new[] { Call("/api/person/graphql", true, $"https://{Host}/person", "getBarn") };
        var signIns = new[] { ($"{Host}/api/person", Now.AddMinutes(-1), Now.AddMinutes(50)) };

        var person = ApiSignInOverview.Build(calls, signIns, [], Now, known).Single();

        person.State.Should().Be(ApiSignInState.SignedIn);
        person.NotUsedYet.Should().BeFalse();
        person.Operations.Select(o => (o.Name, o.Calls)).Should().Equal(("getBarn", 1), ("SearchBarn", 0));
    }

    /// <summary>Saved real calls and an earlier context of the same environment are known too; they bring a page and operations, never a sign-in
    /// or a refusal (G4), and an earlier address of the environment is left out.</summary>
    [Fact]
    public void Saved_real_calls_and_earlier_sessions_are_known_without_their_sign_in_or_refusal()
    {
        var dir = TempDir();
        try
        {
            var saved = new SavedCallStore(dir);
            saved.Add("qa", [Call("/api/skole/graphql", true, $"https://{Host}/skole", "getSkolerapporter") with { Id = "c1" }]);
            var known = new ApiSignInKnownApis(saved: saved);
            known.Remember("qa", [Call("/api/person/graphql", true, $"https://{Host}/person", "searchBarn"), Call("/api/kodeverk/v1/list", false, $"https://{Host}/"),
                new ObservedCall { Host = "old.example.test", Path = "/api/person/graphql", Method = "POST", BearerSent = true, ObservedAt = Now }]);
            known.Remember("other", [Call("/api/tjeneste/graphql", true, $"https://{Host}/")]);
            var store = new TransientAuthenticatedApiContextStore(() => Now);
            store.NoteRefused("qa", "fp-old", new Uri($"https://{Host}/api/person/graphql"));

            var list = ApiSignInOverview.Build([], store.AreaSignIns("qa", "fp-new"), store.Refusals("qa", "fp-new"), Now, known.For("qa", $"https://{Host}/"));

            list.Select(a => (a.Name, a.State, a.KnownFrom)).Should().Equal(
                ("Person", ApiSignInState.NotSignedIn, ApiSignInKnownApis.FromEarlierSession), ("Skole", ApiSignInState.NotSignedIn, ApiSignInKnownApis.FromSavedCalls),
                ("Kodeverk", ApiSignInState.NoSignInNeeded, ApiSignInKnownApis.FromEarlierSession));
            list.Single(a => a.Name == "Person").Action.Should().Be("On /person: search — the application then calls searchBarn");
            list.Should().NotContain(a => a.Name == "Tjeneste", "another environment's calls are its own");
            list.Should().ContainSingle(a => a.Path == "/api/person", "the earlier address of the environment is not listed again");
        }
        finally { Directory.Delete(dir, true); }
    }
}
