using AngleSharp.Dom;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using static BirkNext.Web.Tests.Components.Iteration14.Iteration14Fixture;

namespace BirkNext.Web.Tests.Components.Iteration14;

/// <summary>
/// Each Iteration 14 case's «Bevis i BirkNext» step, done in Endpoint Discovery's call inspector against mocked M2LB traffic (see
/// <see cref="Iteration14Fixture"/>): the request and the response side by side, declared totals, compare, watch, resend, data protection and
/// the signed-in user. If one of these fails, the testplan step it names cannot be done in BirkNext.
/// </summary>
public sealed class Iteration14CallInspectorTests : BunitContext
{
    private Iteration14ProxyApi _api = new([]);

    public Iteration14CallInspectorTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    /// <summary>The proxy holds only this case's calls, as after a fresh start of the case.</summary>
    private IRenderedComponent<CallInspector> Inspect(string operationOrPath, params string[] idPrefixes)
    {
        _api = new Iteration14ProxyApi(AllCalls().Where(c => idPrefixes.Any(p => c.Id.StartsWith(p, StringComparison.Ordinal))).ToList());
        Services.AddSingleton<ILocalHttpsProxyApiService>(_api);
        // The endpoint as Endpoint Discovery lists it after the whole session (GET first where a path has several methods).
        var endpoint = Status(AllCalls()).ObservedNetworkEndpoints.Where(e => e.OperationName == operationOrPath || (e.OperationName is null && e.Path == operationOrPath))
            .OrderBy(e => e.Method != "GET").First();
        return Render<CallInspector>(p => p.Add(x => x.Endpoint, endpoint).Add(x => x.SessionId, Session).Add(x => x.ProfileId, Profile)
            .Add(x => x.ContextFingerprint, Fingerprint).Add(x => x.ValuesOn, true).Add(x => x.AqrHref, "/api-quality-review"));
    }

    private static string Text(IRenderedComponent<CallInspector> cut, string id) => cut.Find($"[data-testid='{id}']").TextContent;
    private static void Open(IRenderedComponent<CallInspector> cut, string callId, IReadOnlyList<ObservedCall> calls)
    {
        var index = calls.OrderByDescending(c => c.ObservedAt).Select(c => c.Id).ToList().IndexOf(callId);
        cut.FindAll("[data-testid='ci-call']")[index].Click();
    }
    private void Open(IRenderedComponent<CallInspector> cut, string callId) => Open(cut, callId, _api.Calls);

    /// <summary>Ticks A, then B: the compare's «A» and «B» follow the order the tester picks.</summary>
    private void Compare(IRenderedComponent<CallInspector> cut, string a, string b)
    {
        cut.Find("[data-testid='ci-compare']").Click();
        var order = _api.Calls.OrderByDescending(c => c.ObservedAt).Select(c => c.Id).ToList();
        for (var i = 0; i < order.Count; i++) cut.FindAll("[data-testid='ci-compare-pick']")[i].Change(false);
        cut.FindAll("[data-testid='ci-compare-pick']")[order.IndexOf(a)].Change(true);
        cut.FindAll("[data-testid='ci-compare-pick']")[order.IndexOf(b)].Change(true);
    }

    private static IElement? Group(IRenderedComponent<CallInspector> cut, string label) =>
        cut.FindAll("[data-testid='ci-compare-result'] details").FirstOrDefault(d => d.QuerySelector("summary")!.TextContent.Contains(label, StringComparison.Ordinal));

    [Fact]
    public void Request_and_response_side_by_side_is_what_a_call_opens_on()
    {
        var cut = Inspect("SearchBarn", "i01-a");
        Assert.Contains("ci-tab-active", cut.Find("[data-testid='ci-tab-both']").ClassName);
        Assert.Contains("\"birkId\":\"25-\"", Text(cut, "ci-both-request"));
        Assert.Contains("SearchBarn", Text(cut, "ci-both-operation"));
        Assert.Contains("B025-0123", Text(cut, "ci-both-response"));
        Assert.Contains("No errors", Text(cut, "ci-both-graphql"));
        Assert.Contains("3 of 3 returned", Text(cut, "ci-both-total"));
        // The detail tabs are still there.
        foreach (var tab in new[] { "request", "response", "timing", "protection", "signin" }) Assert.Single(cut.FindAll($"[data-testid='ci-tab-{tab}']"));
    }

    [Fact]
    public void I14_01_each_partial_BirkId_is_sent_as_typed_and_finds_B025_0123()
    {
        var cut = Inspect("SearchBarn", "i01-");
        Assert.Equal(3, cut.FindAll("[data-testid='ci-call']").Count);
        foreach (var (id, typed) in new[] { ("i01-a", "25-"), ("i01-b", "-012"), ("i01-c", "b025-0123") })
        {
            Open(cut, id);
            Assert.Contains($"\"birkId\":\"{typed}\"", Text(cut, "ci-both-request"));
            Assert.Contains("\"birkId\":\"B025-0123\"", Text(cut, "ci-both-response"));
        }
        cut.Find("[data-testid='ci-download-har']").Click();
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "downloadTextFile" && i.Arguments[0] is string f && f.EndsWith(".har", StringComparison.Ordinal));
    }

    [Fact]
    public void I14_02_minus_0001_returns_exactly_two_children_and_the_total_matches()
    {
        var cut = Inspect("SearchBarn", "i02");
        var response = Text(cut, "ci-both-response");
        Assert.Contains("B025-0001", response);
        Assert.Contains("B026-0001", response);
        Assert.DoesNotContain("B025-0123", response);
        cut.Find("[data-testid='ci-tab-response']").Click();
        var totals = Text(cut, "ci-declared-totals");
        Assert.Contains("data.searchBarn.totalCount", totals);
        Assert.Contains("matches", totals);
    }

    [Fact]
    public void I14_03_compare_shows_a_BirkId_search_against_a_name_search()
    {
        var cut = Inspect("SearchBarn", "i03-");
        Compare(cut, "i03-birk", "i03-name");
        Assert.Contains("request $.criteria.birkId", Group(cut, "Only in A")!.TextContent);
        Assert.Contains("request $.criteria.name", Group(cut, "Only in B")!.TextContent);
        Assert.Contains("Largest list", Text(cut, "ci-compare-result"));
    }

    [Fact]
    public void I14_04_watching_shows_one_call_per_sent_search_and_nothing_for_too_short_text()
    {
        var cut = Inspect("SearchBarn", "none-yet");
        cut.Find("[data-testid='ci-watch']").Click();
        Assert.Contains("No calls since", Text(cut, "ci-timeline"));
        // The tester types «5», «-», «5-», «A» (no call) and then «ab», «25-», «-01» (one call each).
        var now = DateTimeOffset.UtcNow.AddSeconds(1);
        foreach (var (call, i) in AllCalls().Where(c => c.Id.StartsWith("i04-", StringComparison.Ordinal)).Select((c, i) => (c, i)))
            _api.Calls.Add(call with { ObservedAt = now.AddMilliseconds(i) });
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("[data-testid='ci-timeline-call']").Count), TimeSpan.FromSeconds(10));
        cut.InvokeAsync(() => cut.Find("[data-testid='ci-watch-stop']").Click());
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='ci-timeline']")), TimeSpan.FromSeconds(5));
        Assert.Single(cut.FindAll("[data-testid='ci-watch']"));
        Open(cut, "i04-25");
        Assert.Contains("\"birkId\":\"25-\"", Text(cut, "ci-both-request"));
    }

    [Fact]
    public void I14_05_resending_a_one_character_search_shows_the_person_API_refusing_it()
    {
        var cut = Inspect("SearchBarn", "i01-a");
        cut.Find("[data-testid='ci-resend-open']").Click();
        cut.Find("[data-testid='ci-resend-variables']").Change("{\"criteria\":{\"birkId\":\"5\"}}");
        cut.Find("[data-testid='ci-resend-send']").Click();
        Assert.Contains("Sent", Text(cut, "ci-resend-message"));
        Assert.Contains("{\"criteria\":{\"birkId\":\"5\"}}", _api.Resends.Single().GraphQlVariablesJson);
        Assert.Single(cut.FindAll("[data-testid='ci-resent']"));
        Assert.Contains("BirkId search requires at least 2 letters or digits.", Text(cut, "ci-both-response"));
        Assert.Contains("1 error", Text(cut, "ci-both-graphql"));
    }

    [Fact]
    public void I14_06_K1_is_only_in_the_call_of_the_user_who_may_see_it()
    {
        var cut = Inspect("SearchBarn", "i06-");
        Compare(cut, "i06-d", "i06-c");
        var result = Text(cut, "ci-compare-result");
        Assert.Contains(Users["D"].Ref, result);
        Assert.Contains(Users["C"].Ref, result);
        Assert.Contains("B031-0061", Group(cut, "Only in A")!.TextContent);
        Open(cut, "i06-c");
        Assert.Contains("0 of 0 returned", Text(cut, "ci-both-total"));
        Assert.DoesNotContain("more exist", Text(cut, "ci-both-response"));
    }

    [Fact]
    public void I14_07_the_basic_row_withholds_BirkId_birth_date_and_person_id()
    {
        var cut = Inspect("SearchBarn", "i07-a", "i07-b");
        Compare(cut, "i07-a", "i07-b");
        var onlyInA = Group(cut, "Only in A")!.TextContent;
        foreach (var field in new[] { "results[].birkId", "results[].birthDate", "results[].personId" }) Assert.Contains(field, onlyInA);
        var differs = Group(cut, "Different value")!.TextContent;
        Assert.Contains("FULL", differs);
        Assert.Contains("BASIC", differs);
        Open(cut, "i07-b");
        cut.Find("[data-testid='ci-tab-protection']").Click();
        var protection = Text(cut, "ci-field-protection");
        Assert.Contains("data.searchBarn.results[].birkId", protection);
        Assert.Contains("Empty", protection);
        Assert.DoesNotContain(cut.FindAll("[data-testid='ci-field-protection'] tr"), r => r.TextContent.Contains("birkId", StringComparison.Ordinal) && r.TextContent.Contains("Clear text", StringComparison.Ordinal));
    }

    [Fact]
    public void I14_07_a_user_without_SearchBarn_gets_a_GraphQL_authorization_error()
    {
        var cut = Inspect("SearchBarn", "i07-f");
        Assert.Contains("No data returned", Text(cut, "ci-both-graphql"));
        Assert.Contains("not authorized", Text(cut, "ci-both-response"));
        cut.Find("[data-testid='ci-tab-signin']").Click();
        Assert.Contains("No roles in the token", Text(cut, "ci-roles"));
    }

    [Fact]
    public void I14_16_opening_a_basic_row_is_refused_and_returns_no_data_about_the_child()
    {
        var cut = Inspect("GetBarnProfile", "i16-");
        Assert.Contains("1 error", Text(cut, "ci-both-graphql"));
        Assert.Contains("ACCESS_DENIED", Text(cut, "ci-both-response"));
        Assert.DoesNotContain(T1.BirkId, Text(cut, "ci-both-response"));
        Assert.DoesNotContain(T1.BirthDate, Text(cut, "ci-both-response"));
    }

    [Fact]
    public void I14_08_K1_is_hidden_from_C_also_in_the_count()
    {
        var cut = Inspect("SearchBarn", "i08-", "i06-c");
        foreach (var id in new[] { "i08-c1", "i08-c2", "i06-c" })
        {
            Open(cut, id);
            Assert.DoesNotContain(K1.Name, Text(cut, "ci-both-response"));
            cut.Find("[data-testid='ci-tab-response']").Click();
            Assert.Contains("matches", Text(cut, "ci-declared-totals"));
            cut.Find("[data-testid='ci-tab-both']").Click();
        }
    }

    [Fact]
    public void I14_09_D_gets_K1_in_full_E_only_the_basic_row_and_the_roles_show_who_is_who()
    {
        var cut = Inspect("SearchBarn", "i09-");
        Compare(cut, "i09-d", "i09-e");
        Assert.Contains("results[].birkId", Group(cut, "Only in A")!.TextContent);
        Assert.Contains("ViewBarnProfile", Text(cut, "ci-compare-result"));
        Open(cut, "i09-d");
        cut.Find("[data-testid='ci-tab-signin']").Click();
        var roles = Text(cut, "ci-roles");
        Assert.Contains("ViewGradertBarn", roles);
        Assert.Contains("ViewBarnProfile", roles);
        Assert.DoesNotContain("Bearer", Text(cut, "ci-signin"));
    }

    [Fact]
    public void I14_17_page_one_says_more_exist_and_an_empty_search_is_not_an_error()
    {
        var cut = Inspect("SearchBarn", "i17-");
        Open(cut, "i17-p1");
        Assert.Contains("\"hasMore\":true", Text(cut, "ci-both-response"));
        Assert.Contains("2 more exist", Text(cut, "ci-both-total"));
        Open(cut, "i17-empty");
        Assert.Contains("\"results\":[]", Text(cut, "ci-both-response"));
        Assert.Contains("0 of 0 returned", Text(cut, "ci-both-total"));
        Assert.Contains("No errors", Text(cut, "ci-both-graphql"));
    }

    [Fact]
    public void I14_10_the_whole_BirkId_is_sent_unchanged_and_both_searches_find_the_child()
    {
        var cut = Inspect("SearchBarn", "i10-");
        Open(cut, "i10-birk");
        Assert.Contains("\"birkId\":\"B014-0053\"", Text(cut, "ci-both-request"));
        Assert.DoesNotContain("BIRKB014", Text(cut, "ci-both-request"));
        Open(cut, "i10-name");
        Assert.Contains("\"name\":", Text(cut, "ci-both-request"));
        Assert.Contains("B014-0053", Text(cut, "ci-both-response"));
    }

    [Fact]
    public void I14_11_the_service_overview_answers_200_with_data_and_no_firewall_box()
    {
        var cut = Inspect("GjeldendeTiltak", "i11-");
        Assert.Contains("200", Text(cut, "ci-both-response"));
        Assert.Contains("Data returned", Text(cut, "ci-both-graphql"));
        Assert.Contains("No errors", Text(cut, "ci-both-graphql"));
        Assert.Empty(cut.FindAll("[data-testid='ci-answered-by']"));
    }

    [Fact]
    public void I14_12_a_firewall_block_names_the_reference_and_a_resend_after_the_exception_gets_data()
    {
        var cut = Inspect("GjeldendeTiltak", "i12-");
        var box = Text(cut, "ci-answered-by");
        Assert.Contains("Web application firewall", box);
        Assert.Equal("Support ID 1874550932", Text(cut, "ci-answered-ref"));
        cut.Find("[data-testid='ci-tab-request']").Click();
        Assert.Contains("GjeldendeTiltak", Text(cut, "ci-graphql-query"));

        // Before the exception: the resend is blocked too.
        cut.Find("[data-testid='ci-resend-open']").Click();
        cut.Find("[data-testid='ci-resend-send']").Click();
        Assert.Single(cut.FindAll("[data-testid='ci-answered-by']"));
        // After: the same query, unchanged, gets data.
        _api.WafExceptionDeployed = true;
        cut.Find("[data-testid='ci-resend-send']").Click();
        Assert.Empty(cut.FindAll("[data-testid='ci-answered-by']"));
        cut.Find("[data-testid='ci-tab-both']").Click();
        Assert.Contains("Data returned", Text(cut, "ci-both-graphql"));
        Assert.Equal(2, cut.FindAll("[data-testid='ci-resent']").Count);
    }

    [Fact]
    public void I14_13_the_admin_role_is_in_the_admin_sign_in_only()
    {
        var cut = Inspect(AdminUsers, "i13-");
        cut.Find("[data-testid='ci-tab-signin']").Click();
        Assert.Contains("Admin", Text(cut, "ci-roles"));
    }

    [Fact]
    public void I14_14_the_admin_read_resent_by_a_normal_user_is_refused()
    {
        var cut = Inspect(AdminUsers, "i13-");
        Assert.Contains("users", Text(cut, "ci-both-response"));
        cut.Find("[data-testid='ci-resend-open']").Click();
        cut.Find("[data-testid='ci-resend-send']").Click();
        Assert.Equal("GET", _api.Resends.Single().Method);
        Assert.Contains("403", Text(cut, "ci-both-response"));
        Assert.Contains("Forbidden", Text(cut, "ci-both-response"));
        cut.Find("[data-testid='ci-tab-signin']").Click();
        Assert.DoesNotContain("Admin", Text(cut, "ci-roles"));
    }

    [Fact]
    public void I14_15_a_write_by_a_normal_user_is_refused_and_BirkNext_never_resends_a_write()
    {
        _api = new Iteration14ProxyApi(AllCalls().Where(c => c.Id == "i15-a-post").ToList());
        Services.AddSingleton<ILocalHttpsProxyApiService>(_api);
        var endpoint = Status(_api.Calls).ObservedNetworkEndpoints.Single(e => e.Method == "POST" && e.Path == AdminUsers);
        var cut = Render<CallInspector>(p => p.Add(x => x.Endpoint, endpoint).Add(x => x.SessionId, Session).Add(x => x.ProfileId, Profile).Add(x => x.ContextFingerprint, Fingerprint).Add(x => x.ValuesOn, true));
        Assert.Contains("403", Text(cut, "ci-both-response"));
        Assert.Empty(cut.FindAll("[data-testid='ci-resend-open']"));
        Assert.Contains("read-only calls only", cut.Markup);
        // I14-13: user A's sign-in has no admin role.
        cut.Find("[data-testid='ci-tab-signin']").Click();
        Assert.DoesNotContain("Admin", Text(cut, "ci-roles"));
    }
}
