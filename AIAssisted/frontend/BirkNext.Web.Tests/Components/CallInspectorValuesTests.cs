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
}
