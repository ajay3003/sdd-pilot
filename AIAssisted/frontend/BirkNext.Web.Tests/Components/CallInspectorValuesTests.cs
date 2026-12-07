using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Components;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-07 (user: «Real values still dont work»): a call captured WITH values replaces a selected structure-only call captured earlier, so the
/// tester sees the new values without hunting for the row.
/// </summary>
public sealed class CallInspectorValuesTests
{
    private static ObservedCall Call(string id, int second, bool values) => new() { Id = id, ObservedAt = DateTimeOffset.UnixEpoch.AddSeconds(second), ValuesShown = values };

    [Fact]
    public void A_newer_call_with_values_replaces_a_selected_structure_only_call()
    {
        CallInspector.PreferNewer([Call("new", 20, true), Call("old", 10, false)], "old").Should().Be("new");
    }

    [Fact]
    public void A_selected_call_with_values_or_no_newer_values_keeps_the_selection()
    {
        CallInspector.PreferNewer([Call("new", 20, true), Call("old", 10, true)], "old").Should().BeNull("it already shows values");
        CallInspector.PreferNewer([Call("b", 20, false), Call("a", 10, false)], "a").Should().BeNull("no call has values yet");
        CallInspector.PreferNewer([Call("older", 5, true), Call("sel", 10, false)], "sel").Should().BeNull("an older call is not newer");
    }

    /// <summary>2026-12-07 (user, again): a call captured before the switch is fetched again in one click when it can be sent exactly as it was.</summary>
    [Fact]
    public void A_structure_only_read_call_with_nothing_hidden_can_be_fetched_again_with_values()
    {
        ObservedCall Get(string url) => new() { Id = "g", Method = "GET", Url = url, GraphQlOperationType = GraphQlOperationType.None };
        CallInspector.CanRefetchWithValues(Get("https://m2lbqa.bufetat.no/api/autorisasjon/v1/users/551e/barn")).Should().BeTrue();
        CallInspector.CanRefetchWithValues(Get("https://m2lbqa.bufetat.no/api/sok?q=‹hidden›")).Should().BeFalse("the search text was not kept");
        CallInspector.CanRefetchWithValues(new() { Id = "p", Method = "POST", Url = "https://x/api/save", GraphQlOperationType = GraphQlOperationType.None }).Should().BeFalse("not read-only");
        CallInspector.CanRefetchWithValues(new() { Id = "q", Method = "POST", Url = "https://x/graphql", GraphQlOperationType = GraphQlOperationType.Query, GraphQlQuery = "query GetOperations { operations { id } }" })
            .Should().BeTrue("a query without variables is sent exactly as it was");
        CallInspector.CanRefetchWithValues(new() { Id = "v", Method = "POST", Url = "https://x/graphql", GraphQlOperationType = GraphQlOperationType.Query, GraphQlQuery = "query Q($id: ID!) { a(id: $id) }",
            GraphQlVariables = new ObservedBody { Text = "{\"id\":\"‹hidden›\"}" } }).Should().BeFalse("its variables were not kept");
    }
}
