using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>2026-12-10 (user: «manipulate the calls and save … Request + response … delete and delete all»).</summary>
public sealed class SavedCallStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-saved-" + Guid.NewGuid().ToString("N"));

    private static ObservedCall Call(string id, bool resent = false) => new()
    {
        Id = id, Method = "POST", Path = "/api/person/graphql", Url = "https://m2lbqa.bufetat.no/api/person/graphql", Resent = resent,
        GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "searchBarn", GraphQlQuery = "query searchBarn { x }",
        StatusCode = 200, ResponseBody = new ObservedBody { Text = "{\"data\":{\"x\":1}}" },
    };

    [Fact]
    public void Saved_calls_keep_request_and_response_survive_a_restart_and_are_not_saved_twice()
    {
        var store = new SavedCallStore(_dir);
        store.Add("qa", [Call("a"), Call("b", resent: true)], ["regression"]).Should().HaveCount(2);
        store.Add("qa", [Call("a")]).Should().BeEmpty("the same captured call is saved once");

        var reread = new SavedCallStore(_dir).For("qa");
        reread.Should().HaveCount(2);
        reread.Should().OnlyContain(c => c.Name == "searchBarn" && c.Tags.Contains("regression") && c.Call.ResponseBody!.Text!.Contains("\"x\":1"));
        reread.Single(c => c.Call.Id == "b").Edited.Should().BeTrue("a resent (changed) copy is marked as edited");
        new SavedCallStore(_dir).For("dev").Should().BeEmpty();
    }

    [Fact]
    public void Rename_last_run_delete_and_delete_all_work_per_environment()
    {
        var store = new SavedCallStore(_dir);
        var a = store.Add("qa", [Call("a")])[0];
        store.Add("qa", [Call("b")]);
        store.Add("dev", [Call("c")]);

        store.Update("qa", a.Id, new SavedCallUpdate("Søk på barn", ["k67", " ", "K67"], " note ")).Should().BeEquivalentTo(
            new { Name = "Søk på barn", Tags = new[] { "k67" }, Note = "note" });
        store.SetLastRun("qa", a.Id, Call("run")).Should().NotBeNull();
        new SavedCallStore(_dir).Find("qa", a.Id)!.LastRun!.Id.Should().Be("run");

        store.Delete("qa", a.Id).Should().BeTrue();
        store.Delete("qa", a.Id).Should().BeFalse();
        store.DeleteAll("qa").Should().Be(1);
        new SavedCallStore(_dir).For("qa").Should().BeEmpty();
        new SavedCallStore(_dir).For("dev").Should().ContainSingle("Delete all only clears the environment it is pressed in");
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }
}
