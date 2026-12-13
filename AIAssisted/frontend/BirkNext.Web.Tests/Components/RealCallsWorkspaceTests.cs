using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-10 (user: «use review real calls to manipulate the calls and save … select which calls to save.. have search and filters»; «Request +
/// response … delete and delete all»): API Quality Review → Review real calls → captured and saved calls.
/// </summary>
public sealed class RealCallsWorkspaceTests : BunitContext
{
    private const string Profile = "qa";
    private readonly Mock<ILocalHttpsProxyApiService> _proxy = new();
    private List<SavedCall> _saved = [];

    private static ObservedCall Rest(string id, string path, int status) => new()
    {
        Id = id, Method = "GET", Host = "m2lbqa.bufetat.no", Path = path, Url = "https://m2lbqa.bufetat.no" + path, StatusCode = status, ObservedAt = DateTimeOffset.UtcNow,
    };

    private static ObservedCall Gql(string id, string op) => new()
    {
        Id = id, Method = "POST", Host = "m2lbqa.bufetat.no", Path = "/api/person/graphql", Url = "https://m2lbqa.bufetat.no/api/person/graphql", StatusCode = 200,
        GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = op, GraphQlQuery = $"query {op} {{ x }}", ObservedAt = DateTimeOffset.UtcNow,
    };

    public RealCallsWorkspaceTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _proxy.Setup(p => p.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus { SessionId = "s1", ProfileId = Profile, ContextFingerprint = "fp" });
        _proxy.Setup(p => p.AllObservedCallsAsync(It.IsAny<LocalHttpsProxySessionRequest>())).ReturnsAsync(new ObservedCallsSnapshot
        {
            SessionActive = true, ShowValues = true,
            Calls = [Gql("g1", "searchBarn"), Rest("r1", "/api/skole/v1/utdanning/code-lists", 404), Rest("r2", "/api/autorisasjon/v1/users/1/barn", 200)],
        });
        _proxy.Setup(p => p.SavedCallsAsync(Profile)).ReturnsAsync(() => _saved);
        Services.AddSingleton(_proxy.Object);
    }

    /// <summary>Renders, waits for the first read and turns on «Show all» (groups start closed).</summary>
    private IRenderedComponent<RealCallsWorkspace> RenderAll()
    {
        var cut = Render<RealCallsWorkspace>(p => p.Add(x => x.ProfileId, Profile));
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-refresh]").HasAttribute("disabled").Should().BeFalse());
        if (cut.FindAll("[data-testid=rcw-show-all]").Count > 0) cut.Find("[data-testid=rcw-show-all]").Change(true);
        return cut;
    }

    private IRenderedComponent<RealCallsWorkspace> Open()
    {
        var cut = RenderAll();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-call]").Should().HaveCount(3));
        return cut;
    }

    [Fact]
    public void Captured_calls_can_be_searched_and_filtered()
    {
        var cut = Open();
        cut.Find("[data-testid=rcw-search]").Input("searchBarn");
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("g1");
        cut.Find("[data-testid=rcw-search]").Input("");

        cut.Find("[data-testid=rcw-status] [data-key='4']").Click();
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("r1");
        cut.Find("[data-testid=rcw-status] [data-key=all]").Click();

        cut.Find("[data-testid=rcw-kind] [data-key=gql]").Click();
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("g1");
        cut.Find("[data-testid=rcw-kind] [data-key=all]").Click();

        cut.Find("[data-testid=rcw-api]").Change("/api/skole");
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("r1");
    }

    [Fact]
    public void Selected_calls_are_saved_and_listed_under_saved_calls()
    {
        _proxy.Setup(p => p.SaveCallsAsync(It.IsAny<SaveCallsRequest>())).ReturnsAsync((SaveCallsRequest r) =>
        {
            _saved = [.. r.CallIds.Select(id => new SavedCall { Id = "s-" + id, ProfileId = Profile, Name = id, Call = Rest(id, "/api/x", 200), SavedAt = DateTimeOffset.UtcNow })];
            return new SaveCallsResult(_saved.Count, $"Saved {_saved.Count} calls.", _saved);
        });
        var cut = Open();
        cut.Find("[data-call=g1] [data-testid=rcw-pick]").Change(true);
        cut.Find("[data-call=r2] [data-testid=rcw-pick]").Change(true);
        cut.Find("[data-testid=rcw-save-picked]").TextContent.Should().Contain("Save selected (2)");
        cut.Find("[data-testid=rcw-save-picked]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-message]").TextContent.Should().Contain("Saved 2 calls"));
        _proxy.Verify(p => p.SaveCallsAsync(It.Is<SaveCallsRequest>(r => r.CallIds.SequenceEqual(new[] { "g1", "r2" }) && r.SessionId == "s1")));
        cut.Find("[data-testid=rcw-view] [data-key=saved]").Click();
        cut.FindAll("[data-testid=rcw-saved-call]").Should().HaveCount(2);
    }

    [Fact]
    public void Delete_all_asks_first_and_deletes_every_saved_call()
    {
        _saved = [new SavedCall { Id = "a", ProfileId = Profile, Name = "searchBarn", Call = Gql("g1", "searchBarn"), Tags = ["k67"] },
                  new SavedCall { Id = "b", ProfileId = Profile, Name = "code-lists", Call = Rest("r1", "/api/skole/v1/utdanning/code-lists", 404) }];
        _proxy.Setup(p => p.DeleteAllSavedCallsAsync(Profile)).ReturnsAsync(() => { var n = _saved.Count; _saved = []; return n; });
        var cut = Open();
        cut.Find("[data-testid=rcw-view] [data-key=saved]").Click();
        cut.FindAll("[data-testid=rcw-saved-call]").Should().HaveCount(2);

        cut.Find("[data-testid=rcw-tag]").Change("k67");
        cut.FindAll("[data-testid=rcw-saved-call]").Should().ContainSingle();
        cut.Find("[data-testid=rcw-tag]").Change("");

        cut.Find("[data-testid=rcw-delete-all]").Click();
        cut.Find("[data-testid=rcw-confirm]").TextContent.Should().Contain("Delete all 2 saved calls?");
        _proxy.Verify(p => p.DeleteAllSavedCallsAsync(It.IsAny<string>()), Times.Never, "nothing is deleted before the tester confirms");
        cut.Find("[data-testid=rcw-confirm-delete]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-message]").TextContent.Should().Contain("Deleted all 2 saved calls"));
        cut.Find("[data-testid=rcw-saved-empty]");
    }

    [Fact]
    public void A_saved_call_run_again_shows_how_it_differs_from_the_saved_answer()
    {
        var saved = Rest("r2", "/api/autorisasjon/v1/users/1/barn", 200) with { ResponseBody = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"count\":1}", ValuesShown = true } };
        _saved = [new SavedCall { Id = "a", ProfileId = Profile, Name = "barn", Call = saved }];
        _proxy.Setup(p => p.RunSavedCallAsync("a", It.IsAny<SavedCallRunRequest>())).ReturnsAsync(() =>
        {
            var run = saved with { Id = "run", StatusCode = 401, ReasonPhrase = "Unauthorized", ResponseBody = null };
            _saved = [_saved[0] with { LastRun = run }];
            return new ObservedCallResendResult(true, "Sent.", run);
        });
        var cut = Open();
        cut.Find("[data-testid=rcw-view] [data-key=saved]").Click();
        cut.Find("[data-testid=rcw-run]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-differs]"));
        cut.Find("[data-testid=rcw-compare]").TextContent.Should().Contain("Status").And.Contain("200").And.Contain("401");
    }

    // ── more journeys ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private void NoProxy() => _proxy.Setup(p => p.GetRuntimeAsync()).ReturnsAsync(new LocalHttpsProxyStatus());
    private void Full(ObservedCall call) => _proxy.Setup(p => p.ObservedCallsAsync(It.Is<ObservedCallQuery>(q => q.Path == call.Path))).ReturnsAsync([call]);
    private static SavedCall Saved(string id, string name, ObservedCall call, params string[] tags) => new() { Id = id, ProfileId = Profile, Name = name, Call = call, Tags = [.. tags] };
    private IRenderedComponent<RealCallsWorkspace> OpenSaved(int count)
    {
        var cut = Open();
        cut.Find("[data-testid=rcw-view] [data-key=saved]").Click();
        cut.FindAll("[data-testid=rcw-saved-call]").Should().HaveCount(count);
        return cut;
    }

    [Fact]
    public void Without_the_proxy_it_says_how_to_start_it_and_opens_the_saved_calls()
    {
        NoProxy();
        _saved = [Saved("a", "barn", Rest("r2", "/api/x", 200))];
        var cut = RenderAll();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-saved-call]").Should().ContainSingle("with saved calls and no proxy, Saved calls opens"));
        cut.Find("[data-testid=rcw-run]").HasAttribute("disabled").Should().BeTrue("Run again needs the proxy and a sign-in");
        cut.Find("[data-testid=rcw-run]").GetAttribute("title").Should().Contain("Local HTTPS proxy");
        cut.Find("[data-testid=rcw-view] [data-key=captured]").Click();
        cut.Find("[data-testid=rcw-no-session]").TextContent.Should().Contain("Endpoint Discovery");
    }

    [Fact]
    public void Without_the_proxy_or_saved_calls_both_views_say_what_to_do()
    {
        NoProxy();
        var cut = Render<RealCallsWorkspace>(p => p.Add(x => x.ProfileId, Profile));
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-no-session]"));
        cut.Find("[data-testid=rcw-view] [data-key=saved]").Click();
        cut.Find("[data-testid=rcw-saved-empty]").TextContent.Should().Contain("Save selected");
    }

    [Fact]
    public void A_read_failure_says_so_in_plain_words()
    {
        _proxy.Setup(p => p.SavedCallsAsync(Profile)).ThrowsAsync(new HttpRequestException("down"));
        var cut = Render<RealCallsWorkspace>(p => p.Add(x => x.ProfileId, Profile));
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-message]").TextContent.Should().Contain("could not be read"));
    }

    [Fact]
    public void An_empty_capture_and_a_filter_without_matches_say_so()
    {
        var cut = Open();
        cut.Find("[data-testid=rcw-search]").Input("nothing-like-this");
        cut.Find("[data-testid=rcw-captured-empty]").TextContent.Should().Contain("No captured call matches");
    }

    [Fact]
    public void Read_calls_only_hides_write_calls_and_resent_calls_are_hidden_until_asked_for()
    {
        _proxy.Setup(p => p.AllObservedCallsAsync(It.IsAny<LocalHttpsProxySessionRequest>())).ReturnsAsync(new ObservedCallsSnapshot
        {
            SessionActive = true,
            Calls = [Rest("r1", "/api/a", 200), Rest("w1", "/api/a", 201) with { Method = "POST" }, Rest("x1", "/api/a", 200) with { Resent = true }],
        });
        var cut = RenderAll();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().BeEquivalentTo(["r1", "w1"]));
        cut.Find("[data-testid=rcw-more-filters]").Click();
        cut.Find("[data-testid=rcw-read-only]").Change(true);
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("r1");
        cut.Find("[data-testid=rcw-read-only]").Change(false);
        cut.Find("[data-testid=rcw-with-resent]").Change(true);
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().BeEquivalentTo(["r1", "w1", "x1"]);
    }

    [Fact]
    public void Select_all_shown_selects_only_the_filtered_calls()
    {
        var cut = Open();
        cut.Find("[data-testid=rcw-kind] [data-key=rest]").Click();
        cut.Find("[data-testid=rcw-pick-all]").Change(true);
        cut.Find("[data-testid=rcw-save-picked]").TextContent.Should().Contain("(2)");
        cut.Find("[data-testid=rcw-pick-all]").Change(false);
        cut.Find("[data-testid=rcw-save-picked]").HasAttribute("disabled").Should().BeTrue("nothing is selected");
    }

    [Fact]
    public void Opening_a_call_shows_its_request_and_response_and_save_this_call_saves_it()
    {
        var full = Rest("r2", "/api/autorisasjon/v1/users/1/barn", 200) with
        { ValuesShown = true, ResponseBody = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"barn\":[]}", ValuesShown = true } };
        Full(full);
        _proxy.Setup(p => p.SaveCallsAsync(It.IsAny<SaveCallsRequest>())).ReturnsAsync(new SaveCallsResult(1, "Saved 1 call.", []));
        var cut = Open();
        cut.Find("[data-call=r2] [data-testid=rcw-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-call-detail]").TextContent.Should().Contain("/api/autorisasjon/v1/users/1/barn"));
        cut.Find("[data-testid=rcw-save-one]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-message]").TextContent.Should().Contain("Saved 1 call"));
        _proxy.Verify(p => p.SaveCallsAsync(It.Is<SaveCallsRequest>(r => r.CallIds.SequenceEqual(new[] { "r2" }))));
        cut.Find("[data-call=r2] [data-testid=rcw-open]").Click();
        cut.FindAll("[data-testid=rcw-call-detail]").Should().BeEmpty("a second click closes the call");
    }

    [Fact]
    public void A_call_gone_from_the_proxy_says_so()
    {
        _proxy.Setup(p => p.ObservedCallsAsync(It.IsAny<ObservedCallQuery>())).ReturnsAsync([]);
        var cut = Open();
        cut.Find("[data-call=r1] [data-testid=rcw-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-call-detail]").TextContent.Should().Contain("no longer in the proxy session"));
    }

    [Fact]
    public void A_write_call_can_be_saved_but_never_edited_and_resent()
    {
        var post = Rest("w1", "/api/skole/v1/report", 201) with { Method = "POST" };
        _proxy.Setup(p => p.AllObservedCallsAsync(It.IsAny<LocalHttpsProxySessionRequest>())).ReturnsAsync(new ObservedCallsSnapshot { SessionActive = true, Calls = [post] });
        Full(post);
        var cut = RenderAll();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-open]"));
        cut.Find("[data-testid=rcw-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-save-one]"));
        cut.FindAll("[data-testid=rcw-edit]").Should().BeEmpty();
        cut.Find("[data-testid=rcw-call-detail]").TextContent.Should().Contain("never sends it again");
    }

    [Fact]
    public void A_structure_only_call_says_how_to_keep_real_values()
    {
        Full(Rest("r1", "/api/skole/v1/utdanning/code-lists", 404));
        var cut = Open();
        cut.Find("[data-call=r1] [data-testid=rcw-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-call-detail]").TextContent.Should().Contain("Show real values"));
    }

    [Fact]
    public void Edit_and_resend_a_GraphQL_query_compares_with_the_original_and_saves_the_changed_call()
    {
        var original = Gql("g1", "searchBarn") with { ValuesShown = true, GraphQlVariables = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"q\":\"5-\"}", ValuesShown = true } };
        Full(original);
        ObservedCallResendRequest? sent = null;
        _proxy.Setup(p => p.ResendObservedCallAsync(It.IsAny<ObservedCallResendRequest>())).Callback<ObservedCallResendRequest>(r => sent = r)
            .ReturnsAsync(new ObservedCallResendResult(true, "Sent read-only.", original with { Id = "resent-1", Resent = true, StatusCode = 403 }));
        _proxy.Setup(p => p.SaveCallsAsync(It.IsAny<SaveCallsRequest>())).ReturnsAsync(new SaveCallsResult(1, "Saved 1 call.", []));
        var cut = Open();
        cut.Find("[data-call=g1] [data-testid=rcw-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-edit]"));
        cut.Find("[data-testid=rcw-edit]").Click();
        cut.Find("[data-testid=rcw-edit-query]").TextContent.Should().Contain("query searchBarn");
        cut.Find("[data-testid=rcw-edit-variables]").Change("{\"q\":\"6-\"}");
        cut.Find("[data-testid=rcw-edit-send]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-edit-message]").TextContent.Should().Be("Sent read-only."));
        sent!.Method.Should().Be("POST");
        sent.GraphQlVariablesJson.Should().Be("{\"q\":\"6-\"}");
        sent.GraphQlQuery.Should().Contain("searchBarn");
        cut.Find("[data-testid=rcw-compare]").TextContent.Should().Contain("200").And.Contain("403");
        cut.Find("[data-testid=rcw-edit-save]").Click();
        cut.WaitForAssertion(() => _proxy.Verify(p => p.SaveCallsAsync(It.Is<SaveCallsRequest>(r => r.CallIds.SequenceEqual(new[] { "resent-1" })))));
    }

    [Fact]
    public void Edit_and_resend_a_REST_call_sends_the_changed_URL()
    {
        Full(Rest("r2", "/api/autorisasjon/v1/users/1/barn", 200));
        ObservedCallResendRequest? sent = null;
        _proxy.Setup(p => p.ResendObservedCallAsync(It.IsAny<ObservedCallResendRequest>())).Callback<ObservedCallResendRequest>(r => sent = r)
            .ReturnsAsync(new ObservedCallResendResult(false, "Only approved hosts.", null));
        var cut = Open();
        cut.Find("[data-call=r2] [data-testid=rcw-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-edit]"));
        cut.Find("[data-testid=rcw-edit]").Click();
        cut.FindAll("[data-testid=rcw-edit-query]").Should().BeEmpty("a REST call has no query");
        cut.Find("[data-testid=rcw-edit-url]").Change("https://m2lbqa.bufetat.no/api/autorisasjon/v1/users/2/barn");
        cut.Find("[data-testid=rcw-edit-send]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-edit-message]").TextContent.Should().Be("Only approved hosts."));
        sent!.Method.Should().Be("GET");
        sent.Url.Should().EndWith("/users/2/barn");
        cut.FindAll("[data-testid=rcw-edit-save]").Should().BeEmpty("nothing was sent, so there is nothing to save");
    }

    [Fact]
    public void Saved_calls_are_searched_and_filtered_by_last_run()
    {
        // 2026-12-13 (status honesty): «Same as saved» needs answers whose bodies were compared, so the calls carry a JSON body.
        var call = Rest("r2", "/api/a", 200) with { ResponseBody = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"count\":1}", ValuesShown = true } };
        _saved = [Saved("same", "same one", call), Saved("diff", "differing one", call, "k67") with { LastRun = call with { StatusCode = 500 } },
                  Saved("never", "never run", call) with { Note = "check monthly" }];
        _saved[0] = _saved[0] with { LastRun = call };
        var cut = OpenSaved(3);
        cut.Find("[data-testid=rcw-saved-search]").Input("monthly");
        cut.FindAll("[data-testid=rcw-saved-call]").Select(r => r.GetAttribute("data-id")).Should().Equal("never");
        cut.Find("[data-testid=rcw-saved-search]").Input("");
        cut.Find("[data-testid=rcw-run-filter] [data-key=differs]").Click();
        cut.FindAll("[data-testid=rcw-saved-call]").Select(r => r.GetAttribute("data-id")).Should().Equal("diff");
        cut.Find("[data-testid=rcw-run-filter] [data-key=same]").Click();
        cut.FindAll("[data-testid=rcw-saved-call]").Select(r => r.GetAttribute("data-id")).Should().Equal("same");
        cut.Find("[data-testid=rcw-same]");
        cut.Find("[data-testid=rcw-run-filter] [data-key=never]").Click();
        cut.FindAll("[data-testid=rcw-saved-call]").Select(r => r.GetAttribute("data-id")).Should().Equal("never");
    }

    [Fact]
    public void Rename_tag_and_note_are_saved()
    {
        _saved = [Saved("a", "GET /api/a", Rest("r2", "/api/a", 200))];
        SavedCallUpdate? update = null;
        _proxy.Setup(p => p.UpdateSavedCallAsync(Profile, "a", It.IsAny<SavedCallUpdate>())).Callback<string, string, SavedCallUpdate>((_, _, u) => update = u)
            .ReturnsAsync(() => { _saved = [_saved[0] with { Name = update!.Name, Tags = update.Tags, Note = update.Note }]; return _saved[0]; });
        var cut = OpenSaved(1);
        cut.Find("[data-testid=rcw-saved-open]").Click();
        cut.Find("[data-testid=rcw-rename-open]").Click();
        cut.Find("[data-testid=rcw-rename-name]").Change("Barn for handler A");
        cut.Find("[data-testid=rcw-rename-tags]").Change("k67, regression , ");
        cut.Find("[data-testid=rcw-rename-note]").Change("expect 3 children");
        cut.Find("[data-testid=rcw-rename-save]").Click();

        cut.WaitForAssertion(() => update.Should().NotBeNull());
        update!.Name.Should().Be("Barn for handler A");
        update.Tags.Should().Equal("k67", "regression");
        update.Note.Should().Be("expect 3 children");
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-saved-call]").TextContent.Should().Contain("Barn for handler A").And.Contain("k67, regression"));
    }

    [Fact]
    public void Delete_one_call_deletes_it_at_once()
    {
        _saved = [Saved("a", "one", Rest("r2", "/api/a", 200)), Saved("b", "two", Rest("r2", "/api/b", 200))];
        _proxy.Setup(p => p.DeleteSavedCallAsync(Profile, "a")).Callback(() => _saved = [_saved[1]]).Returns(Task.CompletedTask);
        var cut = OpenSaved(2);
        cut.FindAll("[data-testid=rcw-delete]")[0].Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-saved-call]").Select(r => r.GetAttribute("data-id")).Should().Equal("b"));
        cut.Find("[data-testid=rcw-message]").TextContent.Should().Contain("Deleted «one»");
    }

    [Fact]
    public void Delete_selected_asks_first_cancel_keeps_them_and_confirm_deletes_only_those()
    {
        _saved = [Saved("a", "one", Rest("r2", "/api/a", 200)), Saved("b", "two", Rest("r2", "/api/b", 200)), Saved("c", "three", Rest("r2", "/api/c", 200))];
        var deleted = new List<string>();
        _proxy.Setup(p => p.DeleteSavedCallAsync(Profile, It.IsAny<string>())).Callback<string, string>((_, id) => { deleted.Add(id); _saved = [.. _saved.Where(s => s.Id != id)]; }).Returns(Task.CompletedTask);
        var cut = OpenSaved(3);
        cut.Find("[data-testid=rcw-delete-picked]").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll("[data-testid=rcw-saved-pick]")[0].Change(true);
        cut.FindAll("[data-testid=rcw-saved-pick]")[2].Change(true);
        cut.Find("[data-testid=rcw-delete-picked]").Click();
        cut.Find("[data-testid=rcw-confirm]").TextContent.Should().Contain("Delete 2 saved calls?");
        cut.Find("[data-testid=rcw-confirm-cancel]").Click();
        cut.FindAll("[data-testid=rcw-confirm]").Should().BeEmpty();
        deleted.Should().BeEmpty("Cancel deletes nothing");

        cut.Find("[data-testid=rcw-delete-picked]").Click();
        cut.Find("[data-testid=rcw-confirm-delete]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-saved-call]").Select(r => r.GetAttribute("data-id")).Should().Equal("b"));
        deleted.Should().BeEquivalentTo(["a", "c"]);
    }

    [Fact]
    public void Delete_all_can_be_cancelled()
    {
        _saved = [Saved("a", "one", Rest("r2", "/api/a", 200))];
        var cut = OpenSaved(1);
        cut.Find("[data-testid=rcw-delete-all]").Click();
        cut.Find("[data-testid=rcw-confirm]").TextContent.Should().Contain("Other environments keep theirs");
        cut.Find("[data-testid=rcw-confirm-cancel]").Click();
        _proxy.Verify(p => p.DeleteAllSavedCallsAsync(It.IsAny<string>()), Times.Never);
        cut.FindAll("[data-testid=rcw-saved-call]").Should().ContainSingle();
    }

    [Fact]
    public void A_saved_write_call_cannot_be_run_again()
    {
        _saved = [Saved("w", "report", Rest("w1", "/api/skole/report", 201) with { Method = "POST" })];
        var cut = OpenSaved(1);
        cut.Find("[data-testid=rcw-run]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=rcw-run]").GetAttribute("title").Should().Contain("Only read calls");
    }

    [Fact]
    public void Run_selected_again_runs_the_read_calls_and_says_how_many_differ()
    {
        var a = Rest("r2", "/api/a", 200) with { ResponseBody = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"count\":1}", ValuesShown = true } };
        _saved = [Saved("a", "one", a), Saved("b", "two", a with { Path = "/api/b" })];
        _proxy.Setup(p => p.RunSavedCallAsync(It.IsAny<string>(), It.IsAny<SavedCallRunRequest>())).ReturnsAsync((string id, SavedCallRunRequest _) =>
        {
            var i = _saved.FindIndex(s => s.Id == id);
            var run = _saved[i].Call with { Id = "run-" + id, StatusCode = id == "b" ? 500 : 200 };
            _saved[i] = _saved[i] with { LastRun = run };
            _saved = [.. _saved];
            return new ObservedCallResendResult(true, "Sent.", run);
        });
        var cut = OpenSaved(2);
        cut.Find("[data-testid=rcw-saved-pick-all]").Change(true);
        cut.Find("[data-testid=rcw-run-picked]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-message]").TextContent.Should().Contain("Ran 2 calls again: 1 differ"));
        cut.FindAll("[data-testid=rcw-same]").Should().ContainSingle();
        cut.FindAll("[data-testid=rcw-differs]").Should().ContainSingle();
    }

    [Fact]
    public void A_refused_run_again_says_why()
    {
        _saved = [Saved("a", "barn", Rest("r2", "/api/a", 200))];
        _proxy.Setup(p => p.RunSavedCallAsync("a", It.IsAny<SavedCallRunRequest>())).ReturnsAsync(new ObservedCallResendResult(false, "Sign in to M2LB in the dedicated browser first.", null));
        var cut = OpenSaved(1);
        cut.Find("[data-testid=rcw-run]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-message]").TextContent.Should().Contain("barn: Sign in to M2LB"));
    }

    [Fact]
    public void A_saved_call_switches_between_the_saved_answer_and_the_last_run()
    {
        var call = Rest("r2", "/api/a", 200) with { Url = "https://m2lbqa.bufetat.no/api/saved-url" };
        _saved = [Saved("a", "barn", call) with { LastRun = call with { Id = "run", Url = "https://m2lbqa.bufetat.no/api/last-url", StatusCode = 404 } }];
        var cut = OpenSaved(1);
        cut.Find("[data-testid=rcw-saved-open]").Click();
        cut.Find("[data-testid=rcw-saved-detail]").TextContent.Should().Contain("answered 404", "an opened call with a last run shows the last run");
        cut.Find("[data-testid=rcw-saved-side] [data-key=saved]").Click();
        cut.Find("[data-testid=rcw-saved-detail]").TextContent.Should().Contain("answered 200");
    }

    [Fact]
    public void Controls_have_tooltips()
    {
        var cut = Open();
        foreach (var id in new[] { "rcw-refresh", "rcw-save-picked", "rcw-search" })
            cut.Find($"[data-testid={id}]").GetAttribute("title").Should().NotBeNullOrWhiteSpace($"{id} explains itself");
    }

    // ── groups, sub-groups and noise (2026-12-10) ─────────────────────────────────────────────────────────────────────────────

    private void Captured(params ObservedCall[] calls) =>
        _proxy.Setup(p => p.AllObservedCallsAsync(It.IsAny<LocalHttpsProxySessionRequest>())).ReturnsAsync(new ObservedCallsSnapshot { SessionActive = true, ShowValues = true, Calls = [.. calls] });

    [Fact]
    public void Calls_are_grouped_REST_then_GraphQL_with_sub_groups_per_API_and_resource()
    {
        Captured(Gql("g1", "searchBarn"), Rest("u1", "/api/autorisasjon/v1/users/551ec0c6-83c7-4ac7-89bb-b92aecd55a1f/barn", 200),
            Rest("u2", "/api/autorisasjon/v1/users/551ec0c6-83c7-4ac7-89bb-b92aecd55a1f/accesses", 200), Rest("s1", "/api/skole/v1/utdanning/code-lists", 404));
        var cut = RenderAll();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-call]").Should().HaveCount(4));

        cut.FindAll("[data-testid=rcw-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("REST", "GraphQL");
        cut.FindAll("[data-group=REST] [data-testid=rcw-subgroup]").Select(g => g.GetAttribute("data-subgroup")).Should().Equal("Autorisasjon › users", "Skole › utdanning");
        cut.Find("[data-group=GraphQL] [data-testid=rcw-subgroup]").GetAttribute("data-subgroup").Should().Be("Person");
        cut.Find("[data-subgroup='Autorisasjon › users']").QuerySelectorAll("[data-testid=rcw-call]").Should().HaveCount(2);

        cut.Find("[data-subgroup='Autorisasjon › users'] [data-testid=rcw-subgroup-pick]").Change(true);
        cut.Find("[data-testid=rcw-save-picked]").TextContent.Should().Contain("(2)", "a sub-group's box selects its calls");
        cut.Find("[data-group=REST] [data-testid=rcw-group-pick]").Change(true);
        cut.Find("[data-testid=rcw-save-picked]").TextContent.Should().Contain("(3)");

        cut.Find("[data-group=REST] [data-testid=rcw-group-toggle]").Click();
        cut.FindAll("[data-group=REST] [data-testid=rcw-call]").Should().BeEmpty("a closed group hides its calls");
        cut.Find("[data-subgroup=Person] [data-testid=rcw-subgroup-toggle]").Click();
        cut.FindAll("[data-testid=rcw-call]").Should().BeEmpty();
    }

    [Fact]
    public void The_apps_own_files_are_hidden_and_can_be_shown()
    {
        Captured(Rest("api", "/api/autorisasjon/v1/users/1/barn", 200), Rest("w", "/_framework/System.Linq.wasm", 304), Rest("f", "/_content/Radzen.Blazor/fonts/x.woff2", 304),
            Rest("a", "/appsettings.QA.json", 304), Rest("j", "/js/app.js", 200));
        var cut = RenderAll();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("api"));
        cut.Find("[data-testid=rcw-noise-hidden]").TextContent.Should().Contain("4 of the app's own files hidden");
        cut.Find("[data-testid=rcw-view] [data-key=captured]").TextContent.Should().Contain("(1)", "the count is of API calls only");
        cut.Find("[data-testid=rcw-noise-show]").Click();
        cut.FindAll("[data-testid=rcw-call]").Should().HaveCount(5);
    }

    [Fact]
    public void The_same_request_made_again_is_one_row_unless_every_repeat_is_asked_for()
    {
        var older = Rest("old", "/api/autorisasjon/v1/users/551ec0c6-83c7-4ac7-89bb-b92aecd55a1f/barn", 200) with { ObservedAt = DateTimeOffset.UtcNow.AddMinutes(-2) };
        var newer = Rest("new", "/api/autorisasjon/v1/users/551ec0c6-83c7-4ac7-89bb-b92aecd55a1f/barn", 200);
        Captured(older, newer);
        var cut = RenderAll();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("new"));
        cut.Find("[data-call=new]").TextContent.Should().Contain("×2");
        cut.Find("[data-testid=rcw-more-filters]").Click();
        cut.Find("[data-testid=rcw-repeats]").Change(true);
        cut.FindAll("[data-testid=rcw-call]").Should().HaveCount(2);
    }

    [Fact]
    public void Saved_calls_keep_their_group_and_can_be_moved_to_another_group()
    {
        _saved = [Saved("a", "barn", Rest("r2", "/api/autorisasjon/v1/users/1/barn", 200)) with { Group = "REST", SubGroup = "Autorisasjon › users" },
                  Saved("g", "searchBarn", Gql("g1", "searchBarn")) with { Group = "GraphQL", SubGroup = "Person" },
                  Saved("old", "no group yet", Rest("r1", "/api/skole/v1/utdanning/code-lists", 404))];
        SavedCallUpdate? update = null;
        _proxy.Setup(p => p.UpdateSavedCallAsync(Profile, "a", It.IsAny<SavedCallUpdate>())).Callback<string, string, SavedCallUpdate>((_, _, u) => update = u)
            .ReturnsAsync(() => { _saved[0] = _saved[0] with { SubGroup = update!.SubGroup }; _saved = [.. _saved]; return _saved[0]; });
        var cut = OpenSaved(3);
        cut.FindAll("[data-testid=rcw-saved-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("REST", "GraphQL");
        cut.FindAll("[data-testid=rcw-saved-subgroup]").Select(g => g.GetAttribute("data-subgroup")).Should().Equal("Autorisasjon › users", "Skole › utdanning", "Person");

        cut.Find("[data-id=a] [data-testid=rcw-saved-open]").Click();
        cut.Find("[data-testid=rcw-rename-open]").Click();
        cut.Find("[data-testid=rcw-rename-group]").GetAttribute("value").Should().Be("Autorisasjon › users");
        cut.Find("[data-testid=rcw-rename-group]").Change("Kode 6/7");
        cut.Find("[data-testid=rcw-rename-save]").Click();
        cut.WaitForAssertion(() => update!.SubGroup.Should().Be("Kode 6/7"));
        cut.WaitForAssertion(() => cut.Find("[data-subgroup='Kode 6/7'] [data-id=a]"));
    }

    [Fact]
    public void Edit_and_resend_shows_the_GraphQL_query_and_variables_formatted()
    {
        Full(Gql("g1", "searchBarn") with { GraphQlQuery = "query searchBarn($q: String) { searchBarn(q: $q) { id navn } }",
            GraphQlVariables = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"q\":\"5-\"}", ValuesShown = true } });
        var cut = Open();
        cut.Find("[data-call=g1] [data-testid=rcw-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=rcw-edit]"));
        cut.Find("[data-testid=rcw-edit]").Click();
        cut.Find("[data-testid=rcw-edit-query]").TextContent.Should().Contain("\n", "the query is laid out over several lines");
        cut.Find("[data-testid=rcw-edit-variables]").TextContent.Should().Contain("\"q\": \"5-\"");
        int.Parse(cut.Find("[data-testid=rcw-edit-query]").GetAttribute("rows")!).Should().BeGreaterThan(2);
    }

    [Fact]
    public void Groups_start_closed_show_all_opens_them_and_a_search_opens_what_it_finds()
    {
        var cut = Render<RealCallsWorkspace>(p => p.Add(x => x.ProfileId, Profile));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-group]").Should().HaveCount(2));
        cut.FindAll("[data-testid=rcw-subgroup]").Should().BeEmpty("groups start closed");
        cut.FindAll("[data-testid=rcw-call]").Should().BeEmpty();

        cut.Find("[data-group=GraphQL] [data-testid=rcw-group-toggle]").Click();
        cut.Find("[data-subgroup=Person] [data-testid=rcw-subgroup-toggle]").Click();
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal("g1");

        cut.Find("[data-testid=rcw-search]").Input("code-lists");
        cut.FindAll("[data-testid=rcw-call]").Select(c => c.GetAttribute("data-call")).Should().Equal(["r1"], "a search opens the groups it finds something in");
        cut.Find("[data-testid=rcw-search]").Input("");

        cut.Find("[data-testid=rcw-show-all]").Change(true);
        cut.FindAll("[data-testid=rcw-call]").Should().HaveCount(3);
        cut.Find("[data-testid=rcw-show-all]").Change(false);
        cut.FindAll("[data-testid=rcw-call]").Should().BeEmpty("off closes them again");
    }

    [Fact]
    public void Status_codes_explain_themselves()
    {
        var cut = Open();
        cut.Find("[data-call=r1] [data-testid=rcw-status-code]").GetAttribute("title").Should().Be("HTTP 404 — Not found: nothing at this address.");
        cut.Find("[data-call=g1] [data-testid=rcw-status-code]").GetAttribute("title").Should().StartWith("HTTP 200 — OK");
    }

    [Fact]
    public void Another_page_adds_its_own_actions_to_each_saved_call_and_to_the_selection_and_can_open_on_saved_calls()
    {
        // 2026-12-11 (user: «AQR is a good example with good UI--- reuse that»): Performance Test Review shows this same workspace with its actions.
        _saved = [new SavedCall { Id = "a", ProfileId = Profile, Name = "searchBarn", Call = Gql("g1", "searchBarn") },
                  new SavedCall { Id = "b", ProfileId = Profile, Name = "barn", Call = Rest("r2", "/api/autorisasjon/v1/users/1/barn", 200) }];
        var clicked = new List<string>();
        var cut = Render<RealCallsWorkspace>(p => p.Add(x => x.ProfileId, Profile).Add(x => x.InitialView, "saved")
            .Add(x => x.SavedCallActions, (SavedCall c) => b => { b.OpenElement(0, "button"); b.AddAttribute(1, "data-testid", "extra"); b.AddAttribute(2, "onclick", Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => clicked.Add(c.Id))); b.CloseElement(); })
            .Add(x => x.SavedSelectionActions, (IReadOnlyList<SavedCall> picked) => b => { b.OpenElement(0, "span"); b.AddAttribute(1, "data-testid", "extra-selection"); b.AddContent(2, picked.Count); b.CloseElement(); }));
        cut.WaitForElement("[data-testid=rcw-show-all]").Change(true);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=rcw-saved-call] [data-testid=extra]").Should().HaveCount(2));
        cut.Find("[data-testid=extra-selection]").TextContent.Should().Be("0");
        cut.Find("[data-testid=rcw-saved-call][data-id=b] [data-testid=rcw-saved-pick]").Change(true);
        cut.Find("[data-testid=extra-selection]").TextContent.Should().Be("1");
        cut.Find("[data-testid=rcw-saved-call][data-id=b] [data-testid=extra]").Click();
        clicked.Should().Equal("b");
    }
}
