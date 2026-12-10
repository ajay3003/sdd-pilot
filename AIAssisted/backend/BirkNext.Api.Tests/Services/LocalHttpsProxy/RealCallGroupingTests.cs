using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>2026-12-10: Review real calls groups calls REST/GraphQL → API › resource, hides the app's own files, and saves with the group.</summary>
public sealed class RealCallGroupingTests
{
    private static ObservedCall Rest(string path, string method = "GET") => new() { Id = Guid.NewGuid().ToString("N"), Method = method, Path = path, Url = "https://m2lbqa.bufetat.no" + path, StatusCode = 200 };
    private static ObservedCall Gql(string path, string op) => Rest(path, "POST") with { GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = op };

    [Theory]
    [InlineData("/api/autorisasjon/v1/users/551ec0c6-83c7-4ac7-89bb-b92aecd55a1f/barn", "Autorisasjon › users")]
    [InlineData("/api/autorisasjon/v1/users/551ec0c6-83c7-4ac7-89bb-b92aecd55a1f/accesses", "Autorisasjon › users")]
    [InlineData("/api/skole/v1/utdanning/code-lists", "Skole › utdanning")]
    [InlineData("/api/skole/12", "Skole")]
    [InlineData("/api/barn/B022-0059/saker", "Barn › saker")]
    [InlineData("/health", "Health")]
    public void REST_calls_group_by_API_and_first_resource(string path, string sub) =>
        RealCallGrouping.For(Rest(path)).Should().Be(("REST", sub));

    [Fact]
    public void GraphQL_calls_group_by_API_endpoint() =>
        RealCallGrouping.For(Gql("/api/person/graphql", "searchBarn")).Should().Be(("GraphQL", "Person"));

    [Theory]
    [InlineData("/_framework/System.Linq.wasm")]
    [InlineData("/_content/Radzen.Blazor/fonts/MaterialSymbolsOutlined.woff2")]
    [InlineData("/appsettings.json")]
    [InlineData("/appsettings.QA.json")]
    [InlineData("/_framework/icudt_no_CJK.dat")]
    [InlineData("/css/app.css")]
    [InlineData("/favicon.ico")]
    [InlineData("/")]
    public void The_apps_own_files_are_noise(string path) => RealCallGrouping.IsNoise(Rest(path)).Should().BeTrue();

    [Theory]
    [InlineData("/api/autorisasjon/v1/users/1/barn")]
    [InlineData("/api/skole/v1/utdanning/code-lists")]
    [InlineData("/health")]
    public void API_calls_are_not_noise(string path) => RealCallGrouping.IsNoise(Rest(path)).Should().BeFalse();

    [Fact]
    public void A_GraphQL_call_is_never_noise() => RealCallGrouping.IsNoise(Gql("/graphql.json", "x")).Should().BeFalse();

    [Fact]
    public void The_same_request_with_other_ids_has_the_same_key()
    {
        RealCallGrouping.Template("/api/autorisasjon/v1/users/551ec0c6-83c7-4ac7-89bb-b92aecd55a1f/barn").Should().Be("/api/autorisasjon/v1/users/{id}/barn");
        RealCallGrouping.SameRequestKey(Rest("/api/x/users/1/barn")).Should().Be(RealCallGrouping.SameRequestKey(Rest("/api/x/users/2/barn")));
        RealCallGrouping.SameRequestKey(Rest("/api/x/users/1/barn")).Should().NotBe(RealCallGrouping.SameRequestKey(Rest("/api/x/users/1/barn", "HEAD")));
    }

    [Fact]
    public void Saved_calls_keep_their_group_and_the_tester_can_move_them()
    {
        var dir = Path.Combine(Path.GetTempPath(), "birknext-grouping-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SavedCallStore(dir);
            var saved = store.Add("qa", [Rest("/api/autorisasjon/v1/users/1/barn"), Gql("/api/person/graphql", "searchBarn")]);
            saved.Select(s => (s.Group, s.SubGroup)).Should().BeEquivalentTo([("REST", "Autorisasjon › users"), ("GraphQL", "Person")]);

            store.Update("qa", saved[0].Id, new SavedCallUpdate(saved[0].Name, [], null, "Kode 6/7"))!.SubGroup.Should().Be("Kode 6/7");
            store.Update("qa", saved[0].Id, new SavedCallUpdate("new name", [], null))!.SubGroup.Should().Be("Kode 6/7", "no group given keeps the group");
            new SavedCallStore(dir).Find("qa", saved[0].Id)!.SubGroup.Should().Be("Kode 6/7", "the group survives a restart");
        }
        finally { Directory.Delete(dir, true); }
    }
}
