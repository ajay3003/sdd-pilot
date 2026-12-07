using System.Text.Json;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// The call inspector's presentation (headers by purpose, timing, statistics, comparison, downloads) and API Quality Review's
/// "Seen in real use" verdicts on captured calls.
/// </summary>
public sealed class CallInspectionTests
{
    private static ObservedCall Call(string id = "c1", int status = 200, string? body = null, bool values = true, Action<ObservedCall>? _ = null) => new()
    {
        Id = id, ObservedAt = DateTimeOffset.UtcNow, ValuesShown = values, Provenance = RequestProvenance.ApplicationTraffic,
        Method = "GET", Host = "api.example.test", Port = 443, Path = "/api/barn", Url = "https://api.example.test/api/barn?search=25-",
        StatusCode = status, ReasonPhrase = status == 200 ? "OK" : "Forbidden", BearerSent = true, SignedInAs = "abc123def456",
        RequestHeaders = [new("Authorization", "Bearer •••••• secret", true), new("Accept", "application/json"), new("Cookie", "session=•••", true)],
        ResponseHeaders = [new("Content-Type", "application/json"), new("Cache-Control", "no-store"), new("x-azure-ref", "ref-1"), new("Strict-Transport-Security", "max-age=1"), new("X-Content-Type-Options", "nosniff")],
        ResponseBody = body is null ? null : new ObservedBody { Kind = ObservedBodyKind.Json, Text = body, ValuesShown = values },
        Timing = new ObservedCallTiming { ConnectMs = 20, SendMs = 1, WaitMs = 100, DownloadMs = 9, TotalMs = 130 },
        Sizes = new ObservedCallSizes { ResponseBodyWireBytes = 2048 },
    };

    [Fact]
    public void Headers_are_grouped_by_purpose_and_credentials_land_in_sign_in()
    {
        var groups = CallInspection.GroupHeaders(Call().RequestHeaders.Concat(Call().ResponseHeaders));
        groups.Select(g => g.Key).Should().ContainInOrder("auth", "cookies", "content", "caching", "security", "tracing");
        groups.Single(g => g.Key == "auth").Headers.Should().ContainSingle(h => h.Name == "Authorization");
        groups.Single(g => g.Key == "tracing").Headers.Should().ContainSingle(h => h.Name == "x-azure-ref");
    }

    [Fact]
    public void Timing_phases_skip_connect_on_a_reused_connection_and_stats_ignore_resent_calls()
    {
        CallInspection.Phases(new ObservedCallTiming { ConnectionReused = true, ConnectMs = 30, WaitMs = 50, DownloadMs = 5 }).Select(p => p.Key).Should().Equal("wait", "download");
        var stats = CallInspection.Stats([Call("a") with { Timing = new() { TotalMs = 100 } }, Call("b", 500) with { Timing = new() { TotalMs = 300 } }, Call("r") with { Resent = true, Timing = new() { TotalMs = 9999 } }])!;
        (stats.Calls, stats.Max, stats.ErrorRate).Should().Be((2, 300d, 0.5));
    }

    [Fact]
    public void Comparing_two_users_lists_missing_fields_and_reads_structure_views()
    {
        var a = Call("a", body: """{ "barn": [ { "navn": "Ola", "fnr": "01019012345" } ], "total": 1 }""");
        var b = Call("b", body: """{ "barn": [ { "navn": "Ola" } ], "total": 1 }""") with { SignedInAs = "fff000111222" };
        var result = CallInspection.Compare(a, b);
        result.Facts.Should().Contain(f => f.Label == "Signed in as");
        result.Fields.Should().ContainSingle(f => f.Kind == CallInspection.DiffKind.OnlyInA && f.Path == "$.barn[].fnr");

        CallInspection.Flatten(new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\n  \"ok\": ‹true/false›,\n  \"items\": [ // 3 items, first shown\n    { \"id\": ‹id› }\n  ]\n}" })!
            .Keys.Should().Contain(["$.ok", "$.items[]", "$.items[].id"]);
    }

    [Fact]
    public void Curl_and_har_keep_credentials_masked()
    {
        var call = Call(body: """{"ok":true}""");
        var curl = CallInspection.Curl(call);
        curl.Should().Contain("Authorization: Bearer •••").And.Contain("https://api.example.test/api/barn?search=25-");
        var har = JsonDocument.Parse(CallInspection.Har([call])).RootElement;
        var entry = har.GetProperty("log").GetProperty("entries")[0];
        entry.GetProperty("response").GetProperty("status").GetInt32().Should().Be(200);
        entry.GetProperty("request").GetProperty("headers").EnumerateArray().Single(h => h.GetProperty("name").GetString() == "Authorization")
            .GetProperty("value").GetString().Should().NotContain("eyJ");
    }

    [Fact]
    public void Seen_in_real_use_counts_only_API_calls_and_a_finding_once_however_many_endpoints_it_is_on()
    {
        // 2026-12-07 (user: «Looks BUGGY»): «198 calls · 104 endpoints» counted _framework files, config and pages; «8 low» next to two findings.
        var wasm = Call("s1") with { Path = "/_framework/System.Linq.wasm" };
        var config = Call("s2") with { Path = "/appsettings.json" };
        var page = Call("s3") with { Path = "/admin/general-roles", ResponseHeaders = [new("Content-Type", "text/html; charset=utf-8", false)] };
        var gql = Call("g") with { Method = "POST", Path = "/api/autorisasjon/graphql", GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "GetOperations" };
        var rest = Call("r") with { Path = "/api/autorisasjon/v1/users/1/barn" };
        SeenInRealUse.IsApiCall(wasm).Should().BeFalse();
        SeenInRealUse.IsApiCall(config).Should().BeFalse();
        SeenInRealUse.IsApiCall(page).Should().BeFalse();
        SeenInRealUse.IsApiCall(gql).Should().BeTrue();
        SeenInRealUse.IsApiCall(rest).Should().BeTrue();

        var report = SeenInRealUse.Build(new ObservedCallsSnapshot { SessionActive = true, Calls = [wasm, config, page, gql, rest] });
        report.CallsCounted.Should().Be(2);
        report.Endpoints.Should().Be(2);
        foreach (var severity in Enum.GetValues<SeenInRealUse.Severity>())
            report.Count(severity).Should().Be(report.Findings.Where(f => f.Severity == severity).Select(f => (f.Category, f.Title)).Distinct().Count());
    }

    [Fact]
    public void Seen_in_real_use_flags_a_firewall_block_a_long_list_and_personal_data_in_the_url_but_never_counts_resent_calls()
    {
        var blocked = Call("w", 403) with
        {
            Method = "POST", Path = "/api/tjeneste/graphql/", GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "Tjeneste",
            AnsweredBy = new ObservedGatewayAnswer("Blocked", "Azure Front Door firewall (WAF)", "Blocked before it reached the API", ["The error page says “the request is blocked”"], ["x-azure-ref: r1"], "hint"),
        };
        var list = Call("l") with { ResponseShape = new ObservedDataShape { LargestArrayCount = 500, LargestArrayPath = "$.barn" } };
        var url = Call("u") with { Path = "/api/person", PersonalData = [new("National identity number", "URL", null, 1, false)] };
        var resent = Call("r", 500) with { Resent = true, Path = "/api/other" };

        var report = SeenInRealUse.Build(new ObservedCallsSnapshot { SessionActive = true, Calls = [blocked, list, url, resent] });

        report.CallsCounted.Should().Be(3);
        report.CallsExcluded.Should().Be(1);
        report.Findings.Should().Contain(f => f.Category == SeenInRealUse.Reachability && f.Severity == SeenInRealUse.Severity.High && f.CallIds.Contains("w") && f.Evidence.Contains("x-azure-ref: r1"));
        report.Findings.Should().Contain(f => f.Category == SeenInRealUse.DatabaseLoad && f.Title == "Long list without paging" && f.CallIds.Contains("l"));
        report.Findings.Should().Contain(f => f.Category == SeenInRealUse.PersonalData && f.Title == "Personal data in the URL");
        report.Findings.Should().NotContain(f => f.CallIds.Contains("r"), "a resent call is never judged");
        report.Findings.First().Severity.Should().Be(SeenInRealUse.Severity.High, "the most severe first");
    }

    [Fact]
    public void The_seen_in_real_use_export_is_a_self_contained_section_without_values()
    {
        var report = SeenInRealUse.Build(new ObservedCallsSnapshot { SessionActive = true, Calls = [Call("u") with { PersonalData = [new("Email address", "URL", "epost", 1, false)] }] });
        var html = SeenInRealUseExport.Section(report, s => System.Net.WebUtility.HtmlEncode(s ?? ""));
        html.Should().Contain("id=\"seen-in-real-use\"").And.Contain("Personal data in the URL").And.Contain("Seen in real use");
        html.Should().NotContain("25-", "values are never part of the report");
    }
}
