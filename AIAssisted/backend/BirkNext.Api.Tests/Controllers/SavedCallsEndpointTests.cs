using BirkNext.Api.Controllers;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace BirkNext.Api.Tests.Controllers;

/// <summary>
/// 2026-12-10: API Quality Review → Review real calls → the saved-calls endpoints: save chosen calls of the proxy session with request and response,
/// list, rename/tag, run again (read calls only, the answer kept as the last run), delete and delete all per environment.
/// </summary>
public sealed class SavedCallsEndpointTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-saved-calls-endpoint-" + Guid.NewGuid().ToString("N"));
    private readonly Mock<ILocalHttpsProxyService> _proxy = new();
    private readonly Mock<IAuthenticatedApiExecutionService> _execution = new();
    private readonly SavedCallStore _store;
    private readonly LocalHttpsProxyController _controller;

    public SavedCallsEndpointTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new SavedCallStore(_dir);
        _controller = new LocalHttpsProxyController(_proxy.Object, _execution.Object) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static ObservedCall Call(string id, string method = "GET", string path = "/api/barn", int status = 200) => new()
    {
        Id = id, Method = method, Host = "m2lbqa.bufetat.no", Path = path, Url = "https://m2lbqa.bufetat.no" + path, StatusCode = status,
        ResponseBody = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"n\":1}", ValuesShown = true }, ValuesShown = true,
    };

    private void Captured(params ObservedCall[] calls)
    {
        foreach (var c in calls)
            _proxy.Setup(p => p.ObservedCallAsync(It.IsAny<LocalHttpsProxySessionRequest>(), c.Id)).ReturnsAsync(c);
    }

    private static T Body<T>(IActionResult result) => (T)((ObjectResult)result).Value!;

    [Fact]
    public async Task Save_keeps_the_chosen_calls_with_request_and_response_and_skips_gone_or_already_saved_ones()
    {
        Captured(Call("a"), Call("b", path: "/api/skole"));
        var first = Body<SaveCallsResult>(await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["a", "b", "gone"], ["k67"])));
        first.Saved.Should().Be(2);
        first.Message.Should().Be("Saved 2 calls (1 already saved or gone).");

        var again = Body<SaveCallsResult>(await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["a"])));
        again.Saved.Should().Be(0);
        again.Message.Should().StartWith("Nothing new was saved");

        var list = Body<IReadOnlyList<SavedCall>>(_controller.SavedCalls(_store, "qa"));
        list.Should().HaveCount(2);
        list.Should().OnlyContain(s => s.Tags.Contains("k67") && s.Call.ResponseBody!.Text == "{\"n\":1}");
        _controller.Response.Headers.CacheControl.ToString().Should().Be("no-store");
    }

    [Fact]
    public async Task Save_with_an_ended_session_says_so()
    {
        _proxy.Setup(p => p.ObservedCallAsync(It.IsAny<LocalHttpsProxySessionRequest>(), It.IsAny<string>())).ThrowsAsync(new KeyNotFoundException());
        var result = await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["a"]));
        result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public void Update_and_delete_answer_not_found_for_an_unknown_call()
    {
        _controller.UpdateSavedCall(_store, "nope", "qa", new SavedCallUpdate("x", [], null)).Should().BeOfType<NotFoundObjectResult>();
        _controller.DeleteSavedCall(_store, "nope", "qa").Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task Rename_tag_note_then_delete_one()
    {
        Captured(Call("a"));
        var saved = Body<SaveCallsResult>(await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["a"]))).Calls.Single();
        var updated = Body<SavedCall>(_controller.UpdateSavedCall(_store, saved.Id, "qa", new SavedCallUpdate("Barn A", ["k67", "regresjon"], "3 barn")));
        updated.Name.Should().Be("Barn A");
        updated.Tags.Should().Equal("k67", "regresjon");
        updated.Note.Should().Be("3 barn");

        _controller.DeleteSavedCall(_store, saved.Id, "qa").Should().BeOfType<NoContentResult>();
        Body<IReadOnlyList<SavedCall>>(_controller.SavedCalls(_store, "qa")).Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_all_deletes_only_this_environment()
    {
        Captured(Call("a"), Call("b", path: "/api/b"));
        await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["a", "b"]));
        await _controller.SaveCalls(_store, new SaveCallsRequest("s", "dev", "fp", ["a"]));

        var result = (OkObjectResult)_controller.DeleteAllSavedCalls(_store, "qa");
        result.Value!.GetType().GetProperty("deleted")!.GetValue(result.Value).Should().Be(2);
        Body<IReadOnlyList<SavedCall>>(_controller.SavedCalls(_store, "qa")).Should().BeEmpty();
        Body<IReadOnlyList<SavedCall>>(_controller.SavedCalls(_store, "dev")).Should().ContainSingle();
    }

    [Fact]
    public async Task Run_again_sends_a_REST_read_call_and_keeps_the_answer_as_the_last_run()
    {
        Captured(Call("a"));
        var saved = Body<SaveCallsResult>(await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["a"]))).Calls.Single();
        _execution.Setup(e => e.SendForInspectionAsync(It.IsAny<LocalHttpsProxySessionRequest>(), "GET", "https://m2lbqa.bufetat.no/api/barn", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((InspectionExchange)null!);
        _proxy.Setup(p => p.RecordResentCallAsync(It.IsAny<LocalHttpsProxySessionRequest>(), It.IsAny<InspectionExchange>()))
            .ReturnsAsync(Call("run-1", status: 403) with { Resent = true });

        var result = Body<ObservedCallResendResult>(await _controller.RunSavedCall(_store, saved.Id, new SavedCallRunRequest("s", "qa", "fp"), default));

        result.Sent.Should().BeTrue();
        result.Message.Should().Be("Sent. The server answered HTTP 403.");
        _store.Find("qa", saved.Id)!.LastRun!.StatusCode.Should().Be(403);
        _store.Find("qa", saved.Id)!.Call.StatusCode.Should().Be(200, "the saved answer is never overwritten");
    }

    [Fact]
    public async Task Run_again_sends_a_GraphQL_query_as_POST_with_its_query_and_variables()
    {
        var gql = Call("g", method: "POST", path: "/api/person/graphql") with
        {
            GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "searchBarn", GraphQlQuery = "query searchBarn($q: String) { x }",
            GraphQlVariables = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"q\":\"5-\"}", ValuesShown = true },
        };
        Captured(gql);
        var saved = Body<SaveCallsResult>(await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["g"]))).Calls.Single();
        string? body = null;
        _execution.Setup(e => e.SendForInspectionAsync(It.IsAny<LocalHttpsProxySessionRequest>(), "POST", gql.Url, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<LocalHttpsProxySessionRequest, string, string, string?, CancellationToken>((_, _, _, b, _) => body = b)
            .ReturnsAsync((InspectionExchange)null!);
        _proxy.Setup(p => p.RecordResentCallAsync(It.IsAny<LocalHttpsProxySessionRequest>(), It.IsAny<InspectionExchange>())).ReturnsAsync(gql with { Id = "run" });

        (Body<ObservedCallResendResult>(await _controller.RunSavedCall(_store, saved.Id, new SavedCallRunRequest("s", "qa", "fp"), default))).Sent.Should().BeTrue();
        body.Should().Contain("\"query\":\"query searchBarn").And.Contain("\"q\":\"5-\"").And.Contain("\"operationName\":\"searchBarn\"");
    }

    [Fact]
    public async Task Run_again_never_sends_a_write_call()
    {
        Captured(Call("w", method: "POST", path: "/api/skole/report"));
        var saved = Body<SaveCallsResult>(await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["w"]))).Calls.Single();

        var result = Body<ObservedCallResendResult>(await _controller.RunSavedCall(_store, saved.Id, new SavedCallRunRequest("s", "qa", "fp"), default));

        result.Sent.Should().BeFalse();
        result.Message.Should().StartWith("Only read calls are run again");
        _execution.Verify(e => e.SendForInspectionAsync(It.IsAny<LocalHttpsProxySessionRequest>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Run_again_with_an_ended_session_says_so_and_keeps_no_last_run()
    {
        Captured(Call("a"));
        var saved = Body<SaveCallsResult>(await _controller.SaveCalls(_store, new SaveCallsRequest("s", "qa", "fp", ["a"]))).Calls.Single();
        _execution.Setup(e => e.SendForInspectionAsync(It.IsAny<LocalHttpsProxySessionRequest>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new KeyNotFoundException());

        var result = Body<ObservedCallResendResult>(await _controller.RunSavedCall(_store, saved.Id, new SavedCallRunRequest("s", "qa", "fp"), default));

        result.Sent.Should().BeFalse();
        result.Message.Should().Contain("proxy session has ended");
        _store.Find("qa", saved.Id)!.LastRun.Should().BeNull();
    }

    [Fact]
    public async Task Run_again_for_an_unknown_call_is_not_found()
    {
        (await _controller.RunSavedCall(_store, "nope", new SavedCallRunRequest("s", "qa", "fp"), default)).Should().BeOfType<NotFoundObjectResult>();
    }
}
