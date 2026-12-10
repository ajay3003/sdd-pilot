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

    private IRenderedComponent<RealCallsWorkspace> Open()
    {
        var cut = Render<RealCallsWorkspace>(p => p.Add(x => x.ProfileId, Profile));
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
        cut.FindAll("[data-testid=rcw-pick]")[0].Change(true);
        cut.FindAll("[data-testid=rcw-pick]")[2].Change(true);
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
}
