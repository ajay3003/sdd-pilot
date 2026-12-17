using System.Text.Json;
using System.Text.Json.Nodes;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-10 (user: «Create tests for all the journeys in AQR … Also create Playwright tests … Cover all scenarios»): API Quality Review in a real
/// browser against the isolated BirkNext. The Local HTTPS proxy, its captured calls, the saved calls and the testplan list are answered by an
/// in-test stand-in (<see cref="ProxyStandIn"/>) through Playwright routing, so nothing external is contacted and no M2LB sign-in is needed;
/// the backend's own saved-calls and case-exchange endpoints are covered by BirkNext.Api.Tests (SavedCallsEndpointTests, SavedCallStoreTests).
/// <list type="bullet">
/// <item>The two tabs «Review real calls» and «Automated testplans»; the advanced review sections stay under Review real calls.</item>
/// <item>Captured calls: search, kind/status/API filters, read-only and resent toggles, open a call (request and response), edit and resend
/// with a comparison, save the changed call, save selected.</item>
/// <item>Saved calls: search, tag and last-run filters, rename/tag/note, run again and compare, delete one, delete selected and delete all
/// (each confirm can be cancelled).</item>
/// <item>Automated testplans: filter, search, the planned request before a run, Run on a row shows the kept request and response, tooltips.</item>
/// <item>Without the proxy: plain guidance, saved calls still readable, run again disabled.</item>
/// </list>
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class AqrRealCallsWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string ProfileId = "pw-aqr-real-calls";
    private const string Host = "m2lbqa.standin.invalid";
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly ProxyStandIn _proxy = new();
    private readonly List<string> _pageErrors = [];

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
        await _fixture.Context.AddInitScriptAsync($$"""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ProfileId}}', profiles: [{ id: '{{ProfileId}}',
              name: 'M2LB stand-in (QA)', environmentType: 'QA', targetUrl: 'https://{{Host}}/',
              restBaseUrl: 'https://{{Host}}', authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        await _fixture.Context.RouteAsync("**/api/local-https-proxy/**", _proxy.HandleAsync);
        await _fixture.Context.RouteAsync("**/api/test-plan-suggestions/api-test-plans**", _proxy.HandleAsync);
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    private async Task<IPage> OpenAsync(string path = "/api-quality-review", bool showAll = true)
    {
        var page = await _fixture.Context.NewPageAsync();
        page.PageError += (_, e) => _pageErrors.Add(e);
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}{path}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("rcw").Or(page.GetByTestId("aqr-testplans")).First.WaitForAsync(new() { Timeout = 120000 });
        if (showAll && path == "/api-quality-review")
        {
            await Assertions.Expect(page.GetByTestId("rcw-refresh")).ToBeEnabledAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("rcw-show-all")).ToBeAttachedAsync(new() { Timeout = 30000 });
            await page.GetByTestId("rcw-show-all").CheckAsync(new() { Force = true });
        }
        return page;
    }

    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private async Task ShotAsync(IPage page, string name)
    {
        Directory.CreateDirectory(Shots);
        var file = Path.Combine(Shots, $"aqr-{name}.png");
        await page.ScreenshotAsync(new() { Path = file, FullPage = false });
        output.WriteLine($"screenshot {file}");
    }

    private static ILocator Calls(IPage page) => page.GetByTestId("rcw-call");
    private static ILocator SavedRows(IPage page) => page.GetByTestId("rcw-saved-call");
    private static Task ExpectCount(ILocator l, int n) => Assertions.Expect(l).ToHaveCountAsync(n, new() { Timeout = 30000 });
    private static async Task<string[]> Ids(ILocator rows, string attribute) => (await rows.EvaluateAllAsync<string[]>($"rs => rs.map(r => r.getAttribute('{attribute}'))"));

    [BrowserFact]
    public async Task Review_real_calls_has_both_tabs_and_keeps_the_advanced_review()
    {
        _proxy.Session = true;
        var page = await OpenAsync(showAll: false);
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Review real calls", Exact = true })).ToBeVisibleAsync();
        await page.GetByTestId("aqr-advanced-toggle").ClickAsync();
        // Groups start closed: only the REST and GraphQL headers show.
        await ExpectCount(page.GetByTestId("rcw-group"), 2);
        await ExpectCount(page.GetByTestId("rcw-subgroup"), 0);
        await page.Locator("[data-group=REST] [data-testid=rcw-group-toggle]").ClickAsync();
        await ExpectCount(page.GetByTestId("rcw-subgroup"), 3);
        await ExpectCount(Calls(page), 0);
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Automated testplans", Exact = true })).ToBeVisibleAsync();
        foreach (var heading in new[] { "Real calls", "Review coverage", "Known limitations", "Optional active checks" })
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true })).ToBeVisibleAsync(new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByText("Technical setup & diagnostics").First).ToBeAttachedAsync();
        await ShotAsync(page, "01-review-tab");
        _pageErrors.Should().BeEmpty();
    }

    [BrowserFact]
    public async Task Captured_calls_search_filter_open_and_save_selected()
    {
        _proxy.Session = true;
        var page = await OpenAsync();
        await ExpectCount(Calls(page), 4);
        (await page.GetByTestId("rcw-search").GetAttributeAsync("title")).Should().NotBeNullOrEmpty("the search explains what it searches");
        await ShotAsync(page, "02-captured");

        await page.GetByTestId("rcw-search").FillAsync("searchBarn");
        await ExpectCount(Calls(page), 1);
        await page.GetByTestId("rcw-search").FillAsync("");
        await page.GetByTestId("rcw-status").Locator("[data-key='4']").ClickAsync();
        (await Ids(Calls(page), "data-call")).Should().Equal("r404");
        await page.GetByTestId("rcw-status").Locator("[data-key=all]").ClickAsync();
        await page.GetByTestId("rcw-kind").Locator("[data-key=gql]").ClickAsync();
        (await Ids(Calls(page), "data-call")).Should().Equal("g1");
        await page.GetByTestId("rcw-kind").Locator("[data-key=all]").ClickAsync();
        await page.GetByTestId("rcw-api").SelectOptionAsync("/api/skole");
        (await Ids(Calls(page), "data-call")).Should().BeEquivalentTo(["r404", "w1"]);
        await page.GetByTestId("rcw-more-filters").ClickAsync();
        await page.GetByTestId("rcw-read-only").CheckAsync();
        (await Ids(Calls(page), "data-call")).Should().Equal("r404");
        await page.GetByTestId("rcw-read-only").UncheckAsync();
        await page.GetByTestId("rcw-api").SelectOptionAsync("");
        await page.GetByTestId("rcw-with-resent").CheckAsync();
        await ExpectCount(Calls(page), 5);
        await page.GetByTestId("rcw-with-resent").UncheckAsync();

        // Groups: REST first, then GraphQL; sub-groups per API and resource. The app's own files are hidden until asked for.
        (await Ids(page.GetByTestId("rcw-group"), "data-group")).Should().Equal("REST", "GraphQL");
        (await Ids(page.Locator("[data-group=REST] [data-testid=rcw-subgroup]"), "data-subgroup")).Should().Equal("Autorisasjon › users", "Skole › report", "Skole › utdanning");
        await Assertions.Expect(page.GetByTestId("rcw-noise-hidden")).ToContainTextAsync("3 of the app's own files hidden");
        await page.GetByTestId("rcw-show-noise").CheckAsync();
        await ExpectCount(Calls(page), 7);
        await page.GetByTestId("rcw-show-noise").UncheckAsync();
        await page.Locator("[data-group=REST] [data-testid=rcw-group-toggle]").ClickAsync();
        await ExpectCount(Calls(page), 1);
        await page.Locator("[data-group=REST] [data-testid=rcw-group-toggle]").ClickAsync();
        await ExpectCount(Calls(page), 4);

        // Open a call: its request and response.
        await page.Locator("[data-testid=rcw-call][data-call=r200] [data-testid=rcw-open]").ClickAsync();
        var detail = page.GetByTestId("rcw-call-detail");
        await Assertions.Expect(detail).ToContainTextAsync("/api/autorisasjon/v1/users/1/barn", new() { Timeout = 30000 });
        await Assertions.Expect(detail).ToContainTextAsync("Request & response");
        await ShotAsync(page, "03-captured-open");
        // A write call: saved, never resent.
        await page.Locator("[data-testid=rcw-call][data-call=w1] [data-testid=rcw-open]").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-call-detail")).ToContainTextAsync("never sends it again", new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("rcw-edit")).ToHaveCountAsync(0);

        // Save selected.
        await page.Locator("[data-testid=rcw-call][data-call=g1] [data-testid=rcw-pick]").CheckAsync();
        await page.Locator("[data-testid=rcw-call][data-call=r200] [data-testid=rcw-pick]").CheckAsync();
        await Assertions.Expect(page.GetByTestId("rcw-save-picked")).ToContainTextAsync("Save selected (2)");
        await page.GetByTestId("rcw-save-picked").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-message")).ToContainTextAsync("Saved 2 calls", new() { Timeout = 30000 });
        await page.GetByTestId("rcw-view").Locator("[data-key=saved]").ClickAsync();
        await ExpectCount(SavedRows(page), 2);
        (await Ids(page.GetByTestId("rcw-saved-group"), "data-group")).Should().Equal("REST", "GraphQL");
        await Assertions.Expect(page.Locator("[data-subgroup='Autorisasjon › users'] [data-testid=rcw-saved-call]")).ToHaveCountAsync(1);
        _proxy.Saved.Select(x => x.SubGroup).Should().BeEquivalentTo(["Autorisasjon › users", "Person"], "saved with the group structure");
        await ShotAsync(page, "10-saved-groups");
        _pageErrors.Should().BeEmpty();
    }

    [BrowserFact]
    public async Task Edit_and_resend_compares_with_the_original_and_saves_the_changed_call()
    {
        _proxy.Session = true;
        var page = await OpenAsync();
        await ExpectCount(Calls(page), 4);
        await page.Locator("[data-testid=rcw-call][data-call=g1] [data-testid=rcw-open]").ClickAsync();
        await page.GetByTestId("rcw-edit").ClickAsync(new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("rcw-edit-query")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("query searchBarn"));
        await page.GetByTestId("rcw-edit-variables").FillAsync("{\"q\":\"6-\"}");
        await page.GetByTestId("rcw-edit-variables").BlurAsync();
        await page.GetByTestId("rcw-edit-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-edit-message")).ToContainTextAsync("Sent", new() { Timeout = 30000 });
        _proxy.LastResend!["graphQlVariablesJson"]!.GetValue<string>().Should().Be("{\"q\":\"6-\"}");
        await Assertions.Expect(page.GetByTestId("rcw-compare")).ToContainTextAsync("403");
        await ShotAsync(page, "04-edit-resend");

        await page.GetByTestId("rcw-edit-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-message")).ToContainTextAsync("Saved 1 call", new() { Timeout = 30000 });
        await page.GetByTestId("rcw-view").Locator("[data-key=saved]").ClickAsync();
        await Assertions.Expect(SavedRows(page)).ToContainTextAsync("edited copy");
    }

    [BrowserFact]
    public async Task Saved_calls_search_filter_rename_run_again_and_compare()
    {
        _proxy.Session = true;
        _proxy.SeedSaved();
        var page = await OpenAsync();
        await page.GetByTestId("rcw-view").Locator("[data-key=saved]").ClickAsync();
        await ExpectCount(SavedRows(page), 3);

        await page.GetByTestId("rcw-saved-search").FillAsync("monthly");
        await ExpectCount(SavedRows(page), 1);
        await page.GetByTestId("rcw-saved-search").FillAsync("");
        await page.GetByTestId("rcw-tag").SelectOptionAsync("k67");
        (await Ids(SavedRows(page), "data-id")).Should().Equal("s-a");
        await page.GetByTestId("rcw-tag").SelectOptionAsync("");
        await page.GetByTestId("rcw-run-filter").Locator("[data-key=never]").ClickAsync();
        await ExpectCount(SavedRows(page), 3);
        await page.GetByTestId("rcw-run-filter").Locator("[data-key=all]").ClickAsync();

        // Rename, tag and note.
        await page.Locator("[data-testid=rcw-saved-call][data-id=s-b] [data-testid=rcw-saved-open]").ClickAsync();
        await page.GetByTestId("rcw-rename-open").ClickAsync();
        await page.GetByTestId("rcw-rename-name").FillAsync("Code lists (QA)");
        await page.GetByTestId("rcw-rename-tags").FillAsync("skole, regression");
        await page.GetByTestId("rcw-rename-note").FillAsync("404 expected until US 53000");
        await page.GetByTestId("rcw-rename-group").FillAsync("Kodeverk");
        await page.GetByTestId("rcw-rename-note").BlurAsync();
        await page.GetByTestId("rcw-rename-save").ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=rcw-saved-call][data-id=s-b]")).ToContainTextAsync("Code lists (QA)", new() { Timeout = 30000 });
        await Assertions.Expect(page.Locator("[data-testid=rcw-saved-call][data-id=s-b]")).ToContainTextAsync("skole, regression");
        await Assertions.Expect(page.Locator("[data-subgroup=Kodeverk] [data-id=s-b]")).ToBeVisibleAsync();

        // Run again: one the same, one different; the write call cannot run.
        await Assertions.Expect(page.Locator("[data-testid=rcw-saved-call][data-id=s-w] [data-testid=rcw-run]")).ToBeDisabledAsync();
        await page.Locator("[data-testid=rcw-saved-call][data-id=s-a] [data-testid=rcw-run]").ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=rcw-saved-call][data-id=s-a] [data-testid=rcw-differs]")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("rcw-compare")).ToContainTextAsync("500");
        await ShotAsync(page, "05-saved-run-again");
        await page.GetByTestId("rcw-saved-side").Locator("[data-key=saved]").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-saved-detail")).ToContainTextAsync("answered 200");
        await page.Locator("[data-testid=rcw-saved-call][data-id=s-b] [data-testid=rcw-run]").ClickAsync();
        await Assertions.Expect(page.Locator("[data-testid=rcw-saved-call][data-id=s-b] [data-testid=rcw-same]")).ToBeVisibleAsync(new() { Timeout = 30000 });
        await page.GetByTestId("rcw-run-filter").Locator("[data-key=differs]").ClickAsync();
        (await Ids(SavedRows(page), "data-id")).Should().Equal("s-a");
        _pageErrors.Should().BeEmpty();
    }

    [BrowserFact]
    public async Task Delete_one_delete_selected_and_delete_all_ask_first_where_they_should()
    {
        _proxy.Session = true;
        _proxy.SeedSaved();
        var page = await OpenAsync();
        await page.GetByTestId("rcw-view").Locator("[data-key=saved]").ClickAsync();
        await ExpectCount(SavedRows(page), 3);

        await page.Locator("[data-testid=rcw-saved-call][data-id=s-w] [data-testid=rcw-delete]").ClickAsync();
        await ExpectCount(SavedRows(page), 2);

        await page.Locator("[data-testid=rcw-saved-call][data-id=s-a] [data-testid=rcw-saved-pick]").CheckAsync();
        await page.GetByTestId("rcw-delete-picked").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-confirm")).ToContainTextAsync("Delete 1 saved call?");
        await ShotAsync(page, "06-delete-confirm");
        await page.GetByTestId("rcw-confirm-cancel").ClickAsync();
        await ExpectCount(SavedRows(page), 2);
        await page.GetByTestId("rcw-delete-picked").ClickAsync();
        await page.GetByTestId("rcw-confirm-delete").ClickAsync();
        await ExpectCount(SavedRows(page), 1);

        await page.GetByTestId("rcw-delete-all").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-confirm")).ToContainTextAsync("Delete all 1 saved calls?");
        await page.GetByTestId("rcw-confirm-cancel").ClickAsync();
        await ExpectCount(SavedRows(page), 1);
        await page.GetByTestId("rcw-delete-all").ClickAsync();
        await page.GetByTestId("rcw-confirm-delete").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-saved-empty")).ToBeVisibleAsync(new() { Timeout = 30000 });
        _proxy.Saved.Should().BeEmpty();
    }

    [BrowserFact]
    public async Task Without_the_proxy_saved_calls_are_readable_and_run_again_is_disabled()
    {
        _proxy.Session = false;
        _proxy.SeedSaved();
        var page = await OpenAsync();
        await ExpectCount(SavedRows(page), 3);
        await Assertions.Expect(page.Locator("[data-testid=rcw-saved-call][data-id=s-a] [data-testid=rcw-run]")).ToBeDisabledAsync();
        await page.GetByTestId("rcw-view").Locator("[data-key=captured]").ClickAsync();
        await Assertions.Expect(page.GetByTestId("rcw-no-session")).ToContainTextAsync("Endpoint Discovery");
        await ShotAsync(page, "07-no-proxy");
    }

    [BrowserFact]
    public async Task Automated_testplans_filter_search_planned_request_run_and_kept_exchange()
    {
        _proxy.Session = true;
        var page = await OpenAsync("/api-quality-review?view=testplaner");
        var cases = page.GetByTestId("atp-case");
        await ExpectCount(cases, 2);

        await ShotAsync(page, "08-testplans");
        await page.GetByTestId("atp-case-search").FillAsync("/api/skole");
        await ExpectCount(cases, 1);
        await page.GetByTestId("atp-case-search").FillAsync("");
        await page.GetByTestId("atp-case-filter").Locator("[data-key=failed]").ClickAsync();
        await Assertions.Expect(page.GetByTestId("atp-case-filter-empty")).ToBeVisibleAsync();
        await page.GetByTestId("atp-case-filter").Locator("[data-key=all]").ClickAsync();
        await ExpectCount(cases, 2);

        // Before a run: what Run will send.
        var skole = page.Locator("[data-testid=atp-case][data-case=s1]");
        await skole.GetByTestId("atp-case-open").ClickAsync();
        await Assertions.Expect(skole.GetByTestId("atp-exchange-not-sent")).ToContainTextAsync("Not run yet");
        await Assertions.Expect(skole.GetByTestId("atp-planned-request")).ToContainTextAsync("/api/skole/12");

        // Run: the row shows the judged answer and the kept request and response.
        await skole.GetByTestId("atp-run").ClickAsync();
        await Assertions.Expect(skole.GetByTestId("atp-case-result")).ToHaveAttributeAsync("data-outcome", "Passed", new() { Timeout = 30000 });
        await Assertions.Expect(skole.GetByTestId("atp-exchange")).ToContainTextAsync("/api/skole/12", new() { Timeout = 30000 });
        (await skole.GetByTestId("atp-case-badge").GetAttributeAsync("title")).Should().Be("Every check held");
        await ShotAsync(page, "09-testplans-run");
        await page.GetByTestId("atp-case-filter").Locator("[data-key=passed]").ClickAsync();
        (await Ids(cases, "data-case")).Should().Equal("s1");

        // After a reload the run and its request and response are still there (kept by the backend).
        await page.ReloadAsync();
        var again = page.Locator("[data-testid=atp-case][data-case=s1]");
        await Assertions.Expect(again.GetByTestId("atp-case-result")).ToBeAttachedAsync(new() { Timeout = 60000 });
        await again.GetByTestId("atp-case-open").ClickAsync(new() { Timeout = 120000 });
        await Assertions.Expect(again.GetByTestId("atp-exchange")).ToContainTextAsync("/api/skole/12", new() { Timeout = 30000 });
        output.WriteLine($"requests answered by the stand-in: {string.Join(", ", _proxy.Seen.Distinct())}");
        _pageErrors.Should().BeEmpty();
    }

    /// <summary>The Local HTTPS proxy, its captured calls, the saved calls and the testplans, as BirkNext's backend would answer them.</summary>
    private sealed class ProxyStandIn
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow.AddMinutes(-5);
        public bool Session { get; set; }
        public List<SavedCall> Saved { get; } = [];
        public List<string> Seen { get; } = [];
        public JsonObject? LastResend { get; private set; }
        private readonly List<ObservedCall> _captured =
        [
            Call("g1", "POST", "/api/person/graphql", 200) with
            {
                GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "searchBarn", GraphQlQuery = "query searchBarn($q: String) { searchBarn(q: $q) { id } }",
                GraphQlVariables = Body("{\"q\":\"5-\"}"),
            },
            Call("r404", "GET", "/api/skole/v1/utdanning/code-lists", 404),
            Call("r200", "GET", "/api/autorisasjon/v1/users/1/barn", 200),
            Call("w1", "POST", "/api/skole/v1/report", 201),
            Call("x1", "GET", "/api/autorisasjon/v1/users/1/barn", 200) with { Resent = true },
            Call("n1", "GET", "/_framework/System.Linq.wasm", 304),
            Call("n2", "GET", "/_content/Radzen.Blazor/fonts/MaterialSymbolsOutlined.woff2", 304),
            Call("n3", "GET", "/appsettings.QA.json", 304),
        ];
        private readonly List<ApiCaseRunResult> _runs = [];
        private readonly Dictionary<string, ObservedCall> _exchanges = [];
        private static readonly Guid PlanId = Guid.Parse("8b1f0d7e-2a55-4c9e-9a51-0c0ffee00001");

        private static ObservedBody Body(string text) => new() { Kind = ObservedBodyKind.Json, Text = text, ValuesShown = true };
        private static ObservedCall Call(string id, string method, string path, int status) => new()
        {
            Id = id, Method = method, Host = Host, Port = 443, Path = path, Url = $"https://{Host}{path}", StatusCode = status, ObservedAt = T0, ValuesShown = true,
            ResponseBody = Body(status < 300 ? "{\"data\":{\"count\":1}}" : "{\"error\":\"nope\"}"), PagePath = "/barn",
        };

        public void SeedSaved()
        {
            Saved.Add(new SavedCall { Id = "s-a", ProfileId = ProfileId, Name = "Barn for handler", Tags = ["k67"], Call = _captured[2], SavedAt = T0 });
            Saved.Add(new SavedCall { Id = "s-b", ProfileId = ProfileId, Name = "Code lists", Note = "check monthly", Call = _captured[1], SavedAt = T0 });
            Saved.Add(new SavedCall { Id = "s-w", ProfileId = ProfileId, Name = "Send report", Call = _captured[3], SavedAt = T0 });
        }

        public async Task HandleAsync(IRoute route)
        {
            var request = route.Request;
            var path = new Uri(request.Url).AbsolutePath;
            var method = request.Method;
            JsonObject? body = request.PostData is { Length: > 0 } data ? JsonNode.Parse(data) as JsonObject : null;
            Seen.Add($"{method} {path}");
            object? answer = (method, path) switch
            {
                ("GET", "/api/local-https-proxy/runtime") => Session
                    ? new LocalHttpsProxyStatus { SessionId = "pw-session", ProfileId = ProfileId, ContextFingerprint = "pw-fp", ShowValues = true, ProxyListening = true }
                    : new LocalHttpsProxyStatus(),
                ("POST", "/api/local-https-proxy/observed-calls/all") => new ObservedCallsSnapshot { SessionActive = Session, ShowValues = true, Calls = Session ? [.. _captured] : [] },
                ("POST", "/api/local-https-proxy/observed-calls") => _captured.Where(c => c.Path == body?["path"]?.GetValue<string>()).ToList(),
                ("POST", "/api/local-https-proxy/observed-calls/resend") => Resend(body!),
                ("GET", "/api/local-https-proxy/saved-calls") => Saved,
                ("POST", "/api/local-https-proxy/saved-calls") => Save(body!),
                ("DELETE", "/api/local-https-proxy/saved-calls") => DeleteAll(),
                ("POST", "/api/local-https-proxy/observed-calls/case-runs") => _runs,
                ("POST", "/api/local-https-proxy/observed-calls/run-case-direct") => RunCase(body!),
                ("POST", "/api/local-https-proxy/observed-calls/run-case") => RunCase(body!),
                ("POST", "/api/local-https-proxy/observed-calls/case-exchange") => _exchanges.GetValueOrDefault(body!["callId"]!.GetValue<string>()),
                ("GET", "/api/test-plan-suggestions/api-test-plans") => Plans(),
                _ when path.StartsWith("/api/local-https-proxy/saved-calls/", StringComparison.Ordinal) => SavedItem(method, path, body),
                _ => Unhandled,
            };
            if (ReferenceEquals(answer, Unhandled)) { await route.ContinueAsync(); return; }
            if (answer is null) { await route.FulfillAsync(new() { Status = method == "DELETE" ? 204 : 404, ContentType = "application/json", Body = "{}" }); return; }
            await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(answer, answer.GetType(), Json) });
        }

        private static readonly object Unhandled = new();

        private ObservedCallResendResult Resend(JsonObject body)
        {
            LastResend = body;
            var original = _captured.First(c => c.Url == body["url"]!.GetValue<string>());
            var sent = original with { Id = "resent-" + (_captured.Count + 1), Resent = true, StatusCode = 403, ResponseBody = Body("{\"errors\":[{\"message\":\"Forbidden\"}]}") };
            _captured.Add(sent);
            return new ObservedCallResendResult(true, "Sent. The server answered HTTP 403.", sent);
        }

        private SaveCallsResult Save(JsonObject body)
        {
            var added = new List<SavedCall>();
            foreach (var id in body["callIds"]!.AsArray().Select(n => n!.GetValue<string>()))
                if (_captured.FirstOrDefault(c => c.Id == id) is { } c && Saved.All(s => s.Call.Id != id))
                {
                    var (group, sub) = RealCallGrouping.For(c);
                    var s = new SavedCall { Id = "s-" + id, ProfileId = ProfileId, Name = c.GraphQlOperationName ?? $"{c.Method} {c.Path}", Call = c, Edited = c.Resent, SavedAt = DateTimeOffset.UtcNow, Group = group, SubGroup = sub };
                    Saved.Add(s); added.Add(s);
                }
            return new SaveCallsResult(added.Count, $"Saved {added.Count} {(added.Count == 1 ? "call" : "calls")}.", added);
        }

        private object DeleteAll() { var n = Saved.Count; Saved.Clear(); return new { deleted = n }; }

        private object? SavedItem(string method, string path, JsonObject? body)
        {
            var rest = path["/api/local-https-proxy/saved-calls/".Length..];
            var id = Uri.UnescapeDataString(rest.Split('/')[0]);
            var i = Saved.FindIndex(s => s.Id == id);
            if (i < 0) return null;
            if (method == "DELETE") { Saved.RemoveAt(i); return null; }
            if (method == "PUT")
            {
                Saved[i] = Saved[i] with
                {
                    Name = body!["name"]!.GetValue<string>(), SubGroup = body["subGroup"]?.GetValue<string>() ?? Saved[i].SubGroup, Tags = [.. body["tags"]!.AsArray().Select(t => t!.GetValue<string>())], Note = body["note"]?.GetValue<string>(),
                };
                return Saved[i];
            }
            // POST …/run: «Code lists» answers as saved; «Barn for handler» now answers 500.
            var run = Saved[i].Call with { Id = "run-" + id, Resent = true, ObservedAt = DateTimeOffset.UtcNow, StatusCode = id == "s-a" ? 500 : Saved[i].Call.StatusCode };
            if (id == "s-a") run = run with { ResponseBody = Body("{\"error\":\"boom\"}") };
            Saved[i] = Saved[i] with { LastRun = run };
            return new ObservedCallResendResult(true, $"Sent. The server answered HTTP {run.StatusCode}.", run);
        }

        private ApiCaseRunResult RunCase(JsonObject body)
        {
            var caseId = body["caseId"]!.GetValue<string>();
            var callId = "case-" + caseId + "-" + (_runs.Count + 1);
            _exchanges[callId] = Call(callId, "GET", "/api/skole/12", 200) with { Resent = true };
            var result = new ApiCaseRunResult(Guid.NewGuid(), PlanId.ToString(), "Skolenærvær – API-kall (stand-in)", caseId, body["caseTitle"]!.GetValue<string>(), ProfileId,
                ApiCaseOutcome.Passed, "All checks passed.", 200, [new ApiCaseCheck("Status 200", true, "The answer was HTTP 200.")], callId, null, DateTimeOffset.UtcNow) { FromCase = true };
            _runs.Add(result);
            return result;
        }

        private static List<ApiTestPlanView> Plans()
        {
            static ApiTestCaseView Case(string id, string title, string operation, ApiCallKind kind, string? method, string? path, string? op, string expect) =>
                new(id, id.ToUpperInvariant(), title, ["API Quality Review"], operation, null, expect, true, operation, true, kind, method, path, op);
            return [new ApiTestPlanView(PlanId, "Skolenærvær – API-kall (stand-in)", "Technical", null, 2,
            [
                Case("s1", "Skole for barnet", "GET /api/skole/12", ApiCallKind.Rest, "GET", "/api/skole/12", null, "status: 200"),
                Case("k1", "Søk etter barn", "GraphQL searchBarn", ApiCallKind.GraphQl, "POST", "/api/person/graphql", "searchBarn", "ingen feil"),
            ])];
        }
    }
}
