using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12 FULL tester journeys through the tool pages whose content does not depend on M2LB (user: «We should cover full journey.. not
/// opening and closing»): every tab is acted on as a tester does, in the order a tester uses them, and its outcome is verified — on the tab and
/// where a later page reads it (Testgjennomføring, Testrapport, Execution Results, reload, History). Targets are stand-ins only:
/// <list type="bullet">
/// <item>API Quality Review › Real calls + Seen in real use: captured calls answered by an in-test proxy stand-in → open → save → saved list →
/// each Seen-in-real-use category filters the verdicts → open a verdict.</item>
/// <item>API Quality Review › review: <see cref="ApiStandIn"/> review → Overview, Contracts, Security (CORS + documentation exposure), Performance,
/// Findings: open a finding → «Prepare test» into the application's testplan → the case exists → Automated testplans: run a case → recorded in
/// the testplan → Testrapport says «kjørt av API Quality Review».</item>
/// <item>Contract checks with <see cref="ContractStandIn"/>: import by URL → bind → Configure environment says why a URL import is not listed
/// (it belongs to no project; configure + project coverage run from a source import in ToolTabsRealM2lbTests) → Tests: run → Execution
/// Results → Chains: suggest, accept, approve, run → Coverage counts the executed operations → Contract review: choose the version, kept after
/// reload → Lifecycle: deprecate, kept after reload.</item>
/// <item>Performance Test Review (k6, opt-in like <see cref="PerformanceTestReviewWorkflowTests"/>): Real calls → «New load test from selected» →
/// Overview → Scenario → Workload → Thresholds → Resources: observation on (readiness blocks, then is resolved) → Readiness → Run → Results →
/// History: baseline → second slower run → Compare; Automated testplans: a performance case is prepared, run and recorded.</item>
/// <item>Dependency Review with the synthetic files in testdata/journeys/dependency-review: Review SBOM (packages.lock.json validated; build SBOM →
/// health result → Summary, Findings, Dependencies, Evidence, History) → deployed SBOM → Deployed evidence comparison → Differences, Target,
/// History → Deployed capture from a local Blazor stand-in site → comparison → Existing inventory with Automation. Only rpm components are
/// reviewed: Dependency Review sends only NuGet names to nuget.org / OSV, so nothing leaves the machine.</item>
/// <item>Frontend Quality Review (opt-in, stand-in site): run → Summary → Issues: open an issue → Coverage → Evidence → History → Automated
/// testplans: «Record in testplans» → the case is recorded → Testgjennomføring and Testrapport show «Frontend Quality Review».</item>
/// </list>
/// Every step runs and is screenshotted (<see cref="JourneySteps"/>); a test fails at the end with every failed step.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ToolTabsStandInTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..6];

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route.TrimStart('/')}";

    private static Task GoAsync(IPage page, string route) => page.GotoAsync(Url(route), new() { WaitUntil = WaitUntilState.DOMContentLoaded });

    private static async Task<string[]> AttrsAsync(ILocator locator, string attribute) =>
        await locator.EvaluateAllAsync<string[]>($"els => els.map(e => e.getAttribute('{attribute}') ?? '')");

    private static async Task<string> TextAsync(ILocator locator) => (await locator.First.TextContentAsync() ?? "").Replace(' ', ' ');

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    /// <summary>Selects the option whose text contains <paramref name="text"/>.</summary>
    private static async Task SelectContainingAsync(ILocator select, string text)
    {
        var value = await select.EvaluateAsync<string?>("(s, t) => [...s.options].find(o => o.textContent.includes(t))?.value ?? null", text);
        value.Should().NotBeNull($"an option containing «{text}» is offered (options: {string.Join(" | ", await select.Locator("option").AllTextContentsAsync())})");
        await select.SelectOptionAsync(value!);
    }

    private Task ProfileAsync(string id, string name, string type, string targetUrl, string extra = "") =>
        _fixture.Context.AddInitScriptAsync($$"""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{id}}', profiles: [{ id: '{{id}}',
              name: '{{name}}', environmentType: '{{type}}', targetUrl: '{{targetUrl}}', {{extra}}
              authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);

    private async Task<IPage> OpenAsync(bool acceptDialogs = false)
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.Dialog += async (_, dialog) => { if (acceptDialogs) await dialog.AcceptAsync(); else await dialog.DismissAsync(); };
        return page;
    }

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var options = new APIRequestContextOptions { Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" }, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await _fixture.Context.APIRequest.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text is { Length: > 0 } ? text : "{}") ?? new JsonObject();
    }

    /// <summary>Imports the synthetic Skole application (its seeded US 52881 technical testplan) and returns that plan's id.</summary>
    private async Task<string> SkolePlanAsync(IPage page, string prefix)
    {
        var project = SyntheticProjects.NewName(prefix);
        await SyntheticProjects.ImportAndUseAsync(page, project, AutomatedTestplanToolWorkflowTests.SkoleArchive(project));
        await GoAsync(page, "technical-testing/plans");
        var row = page.Locator("[data-testid=mt-plan]", new() { HasText = "US 52881" }).First;
        await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
        var href = await row.Locator("[data-testid=mt-plan-open]").GetAttributeAsync("href");
        return href!.Split("draft=")[1].Split('&')[0];
    }

    /// <summary>Turns the plan's first case into an automated case of <paramref name="tool"/> with <paramref name="title"/> (a draft PUT, as a
    /// tester does in the case editor); returns its case id.</summary>
    private async Task<string> MakeToolCaseAsync(string planId, string tool, string title, int index)
    {
        var draft = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
        var cases = draft["cases"]!.AsArray();
        var caseId = cases[index]!["source"]!["scenarioId"]!.GetValue<string>();
        var parts = new JsonArray();
        foreach (var c in cases)
        {
            var edits = c!["edits"]!.DeepClone();
            if (c["source"]!["scenarioId"]!.GetValue<string>() == caseId)
            {
                var values = edits["templateValues"] as JsonObject ?? new JsonObject();
                values["tech.tools"] = tool;
                edits["templateValues"] = values.DeepClone();
                edits["executionMethod"] = "Automated";
                edits["title"] = title;
            }
            parts.Add(new JsonObject
            {
                ["scenarioId"] = c["source"]!["scenarioId"]!.DeepClone(), ["suiteId"] = c["suiteId"]!.DeepClone(), ["edits"] = edits, ["risk"] = c["risk"]?.DeepClone(),
                ["requirementLinks"] = c["requirementLinks"]?.DeepClone() ?? new JsonArray(), ["rejectedSuggestions"] = c["rejectedSuggestions"]?.DeepClone(),
            });
        }
        await ApiAsync("PUT", $"/api/test-plan-suggestions/drafts/{planId}", new JsonObject
        {
            ["baseRevision"] = draft["revision"]!.DeepClone(), ["planName"] = draft["planName"]!.DeepClone(), ["deliveryLabel"] = draft["deliveryLabel"]?.DeepClone(),
            ["scenarioIds"] = new JsonArray([.. cases.Select(c => (JsonNode)JsonValue.Create(c!["source"]!["scenarioId"]!.GetValue<string>())!)]),
            ["suites"] = draft["suites"]!.DeepClone(), ["cases"] = parts,
        });
        return caseId;
    }

    /// <summary>The newest stored result of <paramref name="caseId"/> in the plan's execution (status and who recorded it), or null.</summary>
    private async Task<(string Status, string By)?> LatestAsync(string planId, string caseId) =>
        await LatestEventAsync(planId, caseId) is { } e ? (e["status"]!.ToString(), e["by"]?.ToString() ?? "") : null;

    /// <summary>The newest stored result event of <paramref name="caseId"/> (as the API returns it), or null.</summary>
    private async Task<System.Text.Json.Nodes.JsonNode?> LatestEventAsync(string planId, string caseId)
    {
        var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
        var events = (execution["occurrences"]?.AsArray() ?? [])
            .Where(o => o?["scenarioId"]?.ToString() == caseId || (o?["caseIds"]?.AsArray().Any(c => c?.ToString() == caseId) ?? false)
                        || (o?["cases"]?.AsArray().Any(c => c?["caseId"]?.ToString() == caseId) ?? false))
            .SelectMany(o => (o?["history"]?.AsArray() ?? []).Concat((o?["cases"]?.AsArray() ?? []).Where(c => c?["caseId"]?.ToString() == caseId).Select(c => c?["latest"])))
            .Where(e => e is not null && e["status"] is not null)
            .OrderBy(e => e!["at"]?.ToString(), StringComparer.Ordinal)
            .LastOrDefault();
        return events;
    }

    /// <summary>Testgjennomføring and Testrapport of the plan: both name <paramref name="tool"/> as who ran the case.</summary>
    private static async Task<string> PlanExecutionShowsAsync(IPage page, string planId, string tool, string caseTitle)
    {
        await GoAsync(page, $"technical-testing/plan-execution?plan={planId}");
        await Assertions.Expect(page.GetByTestId("mtx-page")).ToBeVisibleAsync(new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("mtx-page")).ToContainTextAsync(tool, new() { Timeout = 120000 });
        var exec = Flat(await page.GetByTestId("mtx-page").InnerTextAsync());
        var at = exec.IndexOf(tool, StringComparison.Ordinal);
        await page.GetByTestId("mtx-report-link").ClickAsync(new() { Timeout = 120000 });
        var report = page.GetByTestId("mtr-body");
        await Assertions.Expect(report).ToContainTextAsync($"kjørt av {tool}", new() { Timeout = 240000 });
        await Assertions.Expect(report).ToContainTextAsync(caseTitle);
        var text = Flat(await report.InnerTextAsync());
        var line = text.IndexOf($"kjørt av {tool}", StringComparison.Ordinal);
        return $"Testgjennomføring «…{exec[Math.Max(0, at - 80)..Math.Min(exec.Length, at + 40)]}…» · Testrapport «…{text[Math.Max(0, line - 120)..Math.Min(text.Length, line + 40)]}…»";
    }

    // ── API Quality Review › Real calls → Seen in real use ────────────────────────────────────────────────────────────────────────────────

    [BrowserFact]
    public async Task Api_Quality_Review_real_calls_are_saved_and_Seen_in_real_use_categories_filter_and_open_their_verdicts()
    {
        const string profile = "tt-siru-standin";
        const string host = "children.standin.invalid";
        var proxy = new ProxyStandIn(profile, host);
        await ProfileAsync(profile, "Children API stand-in (QA)", "QA", $"https://{host}/", $"restBaseUrl: 'https://{host}',");
        await _fixture.Context.RouteAsync("**/api/local-https-proxy/**", proxy.HandleAsync);
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-siru").Attach();
        // Expected verdicts of SeenInRealUse.Build on the three captured calls (category → titles).
        var expected = new Dictionary<string, string[]>
        {
            ["reachability"] = ["Blocked by firewall (Corporate firewall)"],
            ["security"] = ["Security headers missing"],
            ["performance"] = ["Slow answers", "Server errors"],
            ["database"] = ["Slow server work"],
        };
        try
        {
            await steps.RunAsync("Real calls › Captured: the three calls the proxy caught are listed; one is opened with its request and response", async () =>
            {
                await GoAsync(page, "api-quality-review");
                await page.GetByTestId("rcw").WaitForAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("rcw-show-all")).ToBeAttachedAsync(new() { Timeout = 60000 });
                await page.GetByTestId("rcw-show-all").CheckAsync(new() { Force = true });
                await Assertions.Expect(page.GetByTestId("rcw-call")).ToHaveCountAsync(3, new() { Timeout = 60000 });
                (await AttrsAsync(page.GetByTestId("rcw-call"), "data-call")).Should().BeEquivalentTo("ok1", "err1", "blk1");
                await page.Locator("[data-testid=rcw-call][data-call=err1] [data-testid=rcw-open]").ClickAsync();
                var detail = page.GetByTestId("rcw-call-detail");
                await Assertions.Expect(detail).ToContainTextAsync("/api/report", new() { Timeout = 30000 });
                await Assertions.Expect(detail).ToContainTextAsync("Request & response");
                await Assertions.Expect(detail).ToContainTextAsync("500");
                return $"calls [{string.Join(", ", await AttrsAsync(page.GetByTestId("rcw-call"), "data-call"))}] · opened «{Flat(await detail.InnerTextAsync())[..120]}…»";
            });

            await steps.RunAsync("Real calls › «Save selected» keeps two calls; the Saved view lists them", async () =>
            {
                await page.Locator("[data-testid=rcw-call][data-call=ok1] [data-testid=rcw-pick]").CheckAsync();
                await page.Locator("[data-testid=rcw-call][data-call=err1] [data-testid=rcw-pick]").CheckAsync();
                await Assertions.Expect(page.GetByTestId("rcw-save-picked")).ToContainTextAsync("Save selected (2)");
                await page.GetByTestId("rcw-save-picked").ClickAsync();
                await Assertions.Expect(page.GetByTestId("rcw-message")).ToContainTextAsync("Saved 2 calls", new() { Timeout = 30000 });
                await page.GetByTestId("rcw-view").Locator("[data-key=saved]").ClickAsync();
                if (await page.GetByTestId("rcw-show-all").CountAsync() > 0) await page.GetByTestId("rcw-show-all").First.CheckAsync(new() { Force = true });
                await Assertions.Expect(page.GetByTestId("rcw-saved-call")).ToHaveCountAsync(2, new() { Timeout = 30000 });
                proxy.Saved.Select(s => s.Call.Id).Should().BeEquivalentTo("ok1", "err1");
                return $"«{(await page.GetByTestId("rcw-message").InnerTextAsync()).Trim()}» · saved rows {await page.GetByTestId("rcw-saved-call").CountAsync()}";
            });

            await steps.RunAsync("Seen in real use reads the captured calls: KPIs and All", async () =>
            {
                var panel = page.GetByTestId("aqr-seen-in-real-use");
                await Assertions.Expect(panel).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("siru-kpis")).ToContainTextAsync(new Regex(@"3\s*calls"), new() { Timeout = 60000 });
                var all = page.Locator(".siru-cats button.siru-cat").First;
                await Assertions.Expect(all).ToHaveAttributeAsync("aria-selected", "true");
                await Assertions.Expect(all).ToContainTextAsync(new Regex(@"All\s*5"));
                await Assertions.Expect(page.GetByTestId("siru-finding")).ToHaveCountAsync(5);
                var categories = await AttrsAsync(page.GetByTestId("siru-finding"), "data-category");
                categories.Distinct().Should().BeEquivalentTo("Reachability", "Security", "Performance", "Database load");
                var tabs = await page.Locator("[data-testid^=siru-cat-]").EvaluateAllAsync<string[]>("ts => ts.map(t => t.dataset.testid)");
                tabs.Should().Equal(new[] { "siru-cat-reachability", "siru-cat-security", "siru-cat-performance", "siru-cat-database" }, "only categories with verdicts get a tab");
                return $"KPIs «{Flat(await page.GetByTestId("siru-kpis").InnerTextAsync())}» · All: {categories.Length} verdicts · tabs [{string.Join(", ", tabs)}]";
            });

            foreach (var (key, titles) in expected)
            {
                await steps.RunAsync($"Seen in real use › {key}: only that category's verdicts; the first is opened with what to do", async () =>
                {
                    var tab = page.GetByTestId($"siru-cat-{key}");
                    await tab.ClickAsync();
                    await Assertions.Expect(tab).ToHaveAttributeAsync("aria-selected", "true");
                    var count = int.Parse((await tab.Locator("span").Last.InnerTextAsync()).Trim());
                    count.Should().Be(titles.Length);
                    var rows = page.GetByTestId("siru-finding");
                    await Assertions.Expect(rows).ToHaveCountAsync(count);
                    var category = (await AttrsAsync(rows, "data-category")).Distinct().ToArray();
                    category.Should().ContainSingle().Which.ToLowerInvariant().Should().StartWith(key);
                    var shown = (await rows.Locator(".siru-title").AllInnerTextsAsync()).Select(t => t.Trim()).ToArray();
                    shown.Should().BeEquivalentTo(titles);
                    // Open the verdict: its explanation and «What to do» unfold.
                    var first = rows.First;
                    // Blazor may reuse an opened card from the previous category: open it only when it is closed.
                    if (await first.Locator("details").GetAttributeAsync("open") is null) await first.Locator("summary").ClickAsync();
                    await Assertions.Expect(first.Locator("details")).ToHaveAttributeAsync("open", "");
                    await Assertions.Expect(first.Locator(".siru-advice")).ToBeVisibleAsync();
                    await Assertions.Expect(first.Locator(".siru-advice")).ToContainTextAsync("What to do:");
                    var advice = Flat(await first.Locator(".siru-body").InnerTextAsync());
                    advice.Length.Should().BeGreaterThan("What to do:".Length + 10);
                    return $"{count} verdict(s): {string.Join(" | ", shown)} · opened «{advice[..Math.Min(160, advice.Length)]}»";
                });
            }

            await steps.RunAsync("Seen in real use › All again shows every verdict", async () =>
            {
                await page.Locator(".siru-cats button.siru-cat").First.ClickAsync();
                await Assertions.Expect(page.GetByTestId("siru-finding")).ToHaveCountAsync(5);
                return "5 verdicts";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    // ── API Quality Review › review → findings → prepared test → automated testplan → Testrapport ────────────────────────────────────────────

    [BrowserFact(AqrUs52881RunWorkflowTests.PortVariable, AqrUs52881RunWorkflowTests.CertificateVariable)]
    public async Task Api_Quality_Review_review_findings_prepare_a_test_and_an_automated_case_run_is_recorded_in_the_Testrapport()
    {
        await using var api = new ApiStandIn();
        api.Start();
        // Documentation exposure is probed only with an expectation in the Target Environment: «Allowed» for this development stand-in.
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-aqr')) { localStorage.removeItem('birknext:api-review'); sessionStorage.setItem('pw-aqr', '1'); }
            if (sessionStorage.getItem('pw-aqr-tls') === '1')
              localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{TlsProfileId}}', profiles: [{ id: '{{TlsProfileId}}',
                name: 'M2LB stand-in (Development)', environmentType: 'Development', targetUrl: 'https://{{ReportMonthStandIn.Host}}/',
                authentication: { requiresAuthentication: true, authenticationType: 'MicrosoftEntraId', authenticatedTestingMethod: 'LocalHttpsProxy' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            else
              localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: 'tt-aqr-standin', profiles: [{ id: 'tt-aqr-standin',
                name: 'Children API stand-in (Development)', environmentType: 'Development', targetUrl: '{{api.Url}}/',
                restBaseUrl: '{{api.Url}}/api/children', healthEndpoint: '{{api.Url}}/health', swaggerUrl: '{{api.Url}}/openapi.json',
                security: { runtimeSecurity: { apiDocumentationExposure: 'Allowed', apiDocumentationPaths: ['/openapi.json'] } },
                authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        ReportMonthStandIn? tls = null;
        JsonNode? proxy = null;
        var fingerprint = "";
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-aqr").Attach();
        string planId = "";
        string? preparedTitle = null;

        async Task TabAsync(string key, string name)
        {
            await page.GetByTestId($"aqr-tab-{key}").ClickAsync();
            await Assertions.Expect(page.GetByTestId("aqr-tabpanel")).ToHaveAttributeAsync("data-tab", name, new() { Timeout = 30000 });
        }

        try
        {
            await steps.RunAsync("The tester's application (synthetic Skole) with its technical testplan US 52881 is selected", async () =>
            {
                planId = await SkolePlanAsync(page, "PwAqr");
                return $"plan {planId}";
            });

            await steps.RunAsync("AQR reviews the deliberately broken stand-in", async () =>
            {
                await GoAsync(page, "api-quality-review");
                var readiness = page.GetByTestId("aqr-readiness-pill");
                await readiness.WaitForAsync(new() { Timeout = 120000 });
                await Assertions.Expect(readiness).Not.ToHaveAttributeAsync("data-state", "Checking", new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("aqr-target-review").First).ToBeVisibleAsync(new() { Timeout = 30000 });
                api.Broken = true;
                await page.GetByTestId("aqr-run").ClickAsync();
                await page.GetByTestId("aqr-results").WaitForAsync(new() { Timeout = 180000 });
                await Assertions.Expect(page.GetByTestId("aqr-outcome-execution")).ToContainTextAsync("Completed", new() { Timeout = 60000 });
                return $"outcome «{Flat(await page.GetByTestId("aqr-outcome-execution").InnerTextAsync())}»";
            });

            await steps.RunAsync("AQR › Overview: what needs attention, coverage and the reviewed service", async () =>
            {
                await TabAsync("overview", "Overview");
                await Assertions.Expect(page.GetByTestId("aqr-key-findings")).ToContainTextAsync("What needs attention");
                (await page.GetByTestId("aqr-key-issue").CountAsync()).Should().BeGreaterThan(0, "the broken stand-in has issues");
                (await page.GetByTestId("aqr-coverage-row").CountAsync()).Should().BeGreaterThan(0);
                (await page.GetByTestId("aqr-service-row").CountAsync()).Should().BeGreaterThan(0);
                return $"{await page.GetByTestId("aqr-key-issue").CountAsync()} key issue(s): {string.Join(", ", (await AttrsAsync(page.GetByTestId("aqr-key-issue"), "data-issue")).Take(6))}";
            });

            await steps.RunAsync("AQR › Contracts: the published OpenAPI and the contract checks", async () =>
            {
                await TabAsync("contracts", "Contracts");
                var coverage = page.GetByTestId("aqr-contract-coverage");
                await Assertions.Expect(coverage).ToContainTextAsync("Contract evidence:");
                int.Parse(await coverage.GetAttributeAsync("data-with") ?? "0").Should().BeGreaterThan(0, "the stand-in publishes /openapi.json");
                (await page.GetByTestId("aqr-contract-source").AllInnerTextsAsync()).Should().Contain(s => s.Contains("Published OpenAPI"));
                var checks = await AttrsAsync(page.GetByTestId("aqr-tabpanel").GetByTestId("aqr-check-row"), "data-check-id");
                checks.Should().Contain("contract-shape");
                return $"«{Flat(await coverage.InnerTextAsync())}» · checks [{string.Join(", ", checks.Distinct().Take(10))}]";
            });

            await steps.RunAsync("AQR › Security: CORS wildcard-with-credentials issue, headers and the documentation exposure probe", async () =>
            {
                await TabAsync("security", "Security");
                var corsText = await page.GetByTestId("aqr-cors-row").AllInnerTextsAsync();
                corsText.Should().Contain(r => r.Contains('*') && r.Contains("true"), "Allow-Origin * with credentials true is shown");
                (await page.GetByTestId("aqr-cors-assessment").AllInnerTextsAsync()).Should().Contain(a => a.Contains("Issue detected"));
                (await AttrsAsync(page.GetByTestId("aqr-header-row"), "data-header")).Should().NotBeEmpty();
                var docs = await page.GetByTestId("aqr-docs-exposure-row").AllInnerTextsAsync();
                docs.Should().Contain(d => d.Contains("/openapi.json") && d.Contains("200"), "the expectation «Allowed» makes the review probe /openapi.json");
                return $"CORS {Flat(string.Join(" | ", corsText))[..Math.Min(200, Flat(string.Join(" | ", corsText)).Length)]} · docs «{Flat(docs[0])}»";
            });

            await steps.RunAsync("AQR › Performance: the timing summary and the slow /api/children answer on REST", async () =>
            {
                await TabAsync("performance", "Performance");
                await Assertions.Expect(page.GetByTestId("aqr-performance-summary")).ToContainTextAsync("REST requests measured");
                int.Parse(await page.GetByTestId("aqr-tabpanel").GetByTestId("aqr-area-findings").GetAttributeAsync("data-count") ?? "0").Should().BeGreaterThan(0);
                await TabAsync("rest", "REST");
                var times = await page.GetByTestId("aqr-operation-row").Locator("td:nth-child(4)").AllInnerTextsAsync();
                times.Select(t => Regex.Match(t, @"(\d[\d ,.]*) ms")).Where(m => m.Success).Select(m => double.Parse(m.Groups[1].Value.Replace(" ", "").Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture))
                    .Should().Contain(ms => ms >= 1500, "GET /api/children answers after 2 s");
                return $"REST times [{string.Join(", ", times.Select(t => t.Trim()))}]";
            });

            await steps.RunAsync("AQR › Findings: open a finding and «Prepare test» adds it to the testplan US 52881", async () =>
            {
                await TabAsync("findings", "Findings");
                var row = page.GetByTestId("aqr-finding-row").First;
                await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 60000 });
                await row.GetByTestId("aqr-finding-toggle").ClickAsync();
                var details = page.GetByTestId("aqr-finding-details").First;
                await Assertions.Expect(details).ToBeVisibleAsync();
                await Assertions.Expect(details.GetByTestId("aqr-finding-check-result")).ToBeVisibleAsync();
                await details.GetByTestId("ptf-start").ClickAsync(new() { Timeout = 60000 });
                await Assertions.Expect(details.GetByTestId("ptf-form")).ToBeVisibleAsync();
                await SelectContainingAsync(details.GetByTestId("ptf-plan"), "US 52881");
                preparedTitle = $"Verify (tool tabs {_suffix}): {(await row.GetByTestId("aqr-finding-issue").InnerTextAsync()).Trim()}";
                await details.GetByTestId("ptf-title").FillAsync(preparedTitle);
                await details.GetByTestId("ptf-add").ClickAsync();
                await Assertions.Expect(details.GetByTestId("ptf-prepared")).ToContainTextAsync("Prepared as a test in", new() { Timeout = 60000 });
                var draft = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
                var prepared = draft["cases"]!.AsArray().FirstOrDefault(c => c?["edits"]?["title"]?.ToString() == preparedTitle);
                prepared.Should().NotBeNull("the prepared case is stored in the plan");
                prepared!["origin"]?["review"]?.ToString().Should().Be("api-quality-review");
                return $"«{Flat(await details.GetByTestId("ptf-prepared").InnerTextAsync())}» · origin run {prepared["origin"]?["runId"]}";
            });

            await steps.RunAsync("The prepared case opens in its testplan from the finding", async () =>
            {
                var link = page.GetByTestId("ptf-open-case").First;
                var href = await link.GetAttributeAsync("href");
                href.Should().Contain($"draft={planId}");
                await GoAsync(page, href!);
                // The case opens in the testplan editor: its title is in the page text or in the title field.
                var shown = false;
                for (var deadline = DateTime.UtcNow.AddMinutes(2); !shown && DateTime.UtcNow < deadline; await page.WaitForTimeoutAsync(1000))
                    shown = await page.EvaluateAsync<bool>("t => document.body.innerText.includes(t) || [...document.querySelectorAll('input,textarea')].some(i => i.value === t)", preparedTitle);
                shown.Should().BeTrue($"the prepared case «{preparedTitle}» is shown in its testplan");
                return $"opened {href}";
            });

            var answers = new Dictionary<string, bool>(StringComparer.Ordinal);
            var titles = new Dictionary<string, string>(StringComparer.Ordinal);
            await steps.RunAsync("Run setup: US 52881 Test Data children, the DEV Target Environment on the HTTPS stand-in, the application used once through the Local HTTPS proxy", async () =>
            {
                // As AqrUs52881RunWorkflowTests: one synthetic child per row; the stand-in answers each with the row's expectation, FR04 the opposite.
                var view = await ApiAsync("GET", "/api/test-data/resources/us52881-barn");
                string? pageChild = null;
                foreach (var r in view["content"]!["rows"]!.AsArray())
                {
                    var id = r!["id"]!.GetValue<string>();
                    var child = new Guid(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes($"PW-TT-52881-{id.ToUpperInvariant()}"))).ToString("D");
                    var values = r["values"]!.AsArray();
                    values.First(v => v!["name"]!.GetValue<string>() == "barnRegistreringId")!["value"] = child;
                    var expected = values.First(v => v!["name"]!.GetValue<string>() == "expectedToReport")!["value"]!.GetValue<string>() == "true";
                    answers[child] = id == "fr04" ? !expected : expected;
                    pageChild ??= child;
                }
                await ApiAsync("PUT", "/api/test-data/resources/us52881-barn", new
                {
                    alias = "us52881-barn", label = view["label"]?.GetValue<string>(), description = view["description"]?.GetValue<string>(),
                    environmentId = view["environmentId"]?.GetValue<string>(), appliesTo = view["appliesTo"], content = view["content"],
                    expectedVersion = view["version"]!.GetValue<int>(), changeNote = "Playwright: synthetic test children for the stand-in",
                });
                tls = new ReportMonthStandIn(int.Parse(Environment.GetEnvironmentVariable(AqrUs52881RunWorkflowTests.PortVariable)!), TlsCertificate(),
                    answers, ReportMonthStandIn.UnsignedToken(DateTimeOffset.UtcNow.AddHours(1)), pageChild!);
                tls.Start();
                await page.EvaluateAsync("() => sessionStorage.setItem('pw-aqr-tls', '1')");
                await GoAsync(page, "api-quality-review");
                var saved = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
                var settings = JsonSerializer.Deserialize<BirkNext.Web.Models.FrontendAnalysisSettings>(saved,
                    new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
                fingerprint = BirkNext.Web.Models.LocalHttpsProxyScope.Fingerprint(settings.Profiles.Single(p => p.Id == TlsProfileId));
                proxy = await ApiAsync("POST", "/api/local-https-proxy/start", new
                {
                    profileId = TlsProfileId, contextFingerprint = fingerprint, environmentType = "Development", targetUrl = $"https://{ReportMonthStandIn.Host}/",
                    approvedHosts = new[] { ReportMonthStandIn.Host },
                });
                var sessionId = proxy["sessionId"]?.GetValue<string>();
                sessionId.Should().NotBeNullOrEmpty($"the proxy starts for the DEV stand-in ({proxy["failureReason"]})");
                await ApiAsync("POST", "/api/local-https-proxy/observed-calls/values", new { sessionId, profileId = TlsProfileId, contextFingerprint = fingerprint, showValues = true });
                using (var playwright = await Playwright.CreateAsync())
                {
                    await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, Proxy = new Proxy { Server = $"http://127.0.0.1:{proxy["port"]!.GetValue<int>()}" } });
                    await using var app = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
                    var appPage = await app.NewPageAsync();
                    await appPage.GotoAsync(tls.PageUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
                    await appPage.Locator("body[data-done=true]").WaitForAsync(new() { Timeout = 60000 });
                    (await appPage.Locator("#state").InnerTextAsync()).Should().Be("Lest");
                }
                JsonNode status = proxy;
                for (var i = 0; i < 60 && status["authenticatedCredentialAvailable"]?.GetValue<bool>() != true; i++)
                {
                    await Task.Delay(500);
                    status = await ApiAsync("POST", "/api/local-https-proxy/status", new { sessionId, profileId = TlsProfileId, contextFingerprint = fingerprint });
                }
                status["authenticatedCredentialAvailable"]?.GetValue<bool>().Should().BeTrue("the bearer of the application's own call is available for the runs");
                return $"{answers.Count} synthetic children · proxy port {proxy["port"]} · stand-in answered {tls.Answered}";
            });

            async Task<string> RunCaseAsync(string code, string expected)
            {
                await GoAsync(page, $"api-quality-review?view=testplaner&plan={planId}#testplaner");
                var item = page.Locator("[data-testid=atp-case]", new() { HasText = $"US52881-{code}" }).First;
                await Assertions.Expect(item).ToBeVisibleAsync(new() { Timeout = 120000 });
                var caseId = (await item.GetAttributeAsync("data-case"))!;
                var title = Flat(await item.Locator(".atp-case-title").InnerTextAsync());
                titles[code] = title[(title.IndexOf(' ') + 1)..];
                await Assertions.Expect(item.GetByTestId("atp-run")).ToBeEnabledAsync(new() { Timeout = 60000 });
                await item.GetByTestId("atp-run").ClickAsync();
                await Assertions.Expect(item.GetByTestId("atp-case-result")).ToHaveAttributeAsync("data-outcome", expected, new() { Timeout = 180000 });
                (string Status, string By)? latest = null;
                for (var deadline = DateTime.UtcNow.AddMinutes(1); DateTime.UtcNow < deadline && latest?.Status != expected; await Task.Delay(2000))
                    latest = await LatestAsync(planId, caseId);
                latest.Should().NotBeNull("the run is recorded on the case in its testplan");
                latest!.Value.By.Should().Be("API Quality Review");
                latest.Value.Status.Should().Be(expected);
                // After a reload the tool still shows the recorded outcome.
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var again = page.Locator($"[data-testid=atp-case][data-case='{caseId}']");
                await Assertions.Expect(again.GetByTestId("atp-case-result")).ToHaveAttributeAsync("data-outcome", expected, new() { Timeout = 120000 });
                return $"{code} «{titles[code]}» → {expected} · recorded {latest.Value.Status} by {latest.Value.By} (kept after reload)";
            }

            await steps.RunAsync("AQR › Automated testplans: UT01 is run against the stand-in, passes and is recorded in the testplan", () => RunCaseAsync("UT01", "Passed"));
            await steps.RunAsync("AQR › Automated testplans: FR04 gets the wrong answer, fails and is recorded in the testplan", () => RunCaseAsync("FR04", "Failed"));

            await steps.RunAsync("Testgjennomføring and Testrapport show both cases as run by API Quality Review", async () =>
            {
                titles.Should().ContainKeys("UT01", "FR04");
                var shown = await PlanExecutionShowsAsync(page, planId, "API Quality Review", titles["FR04"]);
                await Assertions.Expect(page.GetByTestId("mtr-body")).ToContainTextAsync(titles["UT01"]);
                return shown;
            });

            steps.AssertAllPassed();
        }
        finally
        {
            if (proxy?["sessionId"]?.GetValue<string>() is { Length: > 0 } sid)
            {
                try
                {
                    await _fixture.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/local-https-proxy/stop", new()
                    {
                        Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" },
                        DataObject = new { sessionId = sid, profileId = TlsProfileId, contextFingerprint = fingerprint },
                    });
                }
                catch (PlaywrightException e) { output.WriteLine("Stopping the proxy failed: " + e.Message); }
            }
            if (tls is not null) await tls.DisposeAsync();
            await page.CloseAsync();
        }
    }

    private const string TlsProfileId = "tt-aqr-us52881";

    private static System.Security.Cryptography.X509Certificates.X509Certificate2 TlsCertificate()
    {
        var thumbprint = Environment.GetEnvironmentVariable(AqrUs52881RunWorkflowTests.CertificateVariable)!.Trim();
        using var store = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My, System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
        store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
        return store.Certificates.Find(System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint, thumbprint, validOnly: false)
            .OfType<System.Security.Cryptography.X509Certificates.X509Certificate2>().FirstOrDefault()
            ?? throw new InvalidOperationException($"No certificate {thumbprint} in CurrentUser\\My ({AqrUs52881RunWorkflowTests.CertificateVariable}).");
    }

    // ── Contract checks ───────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [BrowserFact]
    public async Task Contract_checks_import_configure_run_chain_cover_review_and_retire_a_contract_version()
    {
        await using var api = new ContractStandIn();
        api.Start();
        await ProfileAsync("tt-contract-standin", "Children API stand-in (Development)", "Development", $"{api.Url}/",
            $"restBaseUrl: '{api.Url}/api/children', swaggerUrl: '{api.Url}/openapi.json',");
        var page = await OpenAsync(acceptDialogs: true);
        var steps = new JourneySteps(page, output, "tt-ct").Attach();
        string contract = "";
        var name = $"Tool tabs REST {_suffix}";
        var alias = $"tooltabs-ids-{_suffix}";

        async Task ReadyAsync(string route)
        {
            await GoAsync(page, route);
            await page.Locator("[data-testid=ct-page][aria-busy=false]").WaitForAsync(new() { Timeout = 120000 });
        }

        async Task<string[]> RunResultAsync(string href)
        {
            var results = await page.Context.NewPageAsync();
            try
            {
                await results.GotoAsync(Url(href), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var card = results.GetByTestId("xr-run");
                await card.WaitForAsync(new() { Timeout = 60000 });
                for (var deadline = DateTime.UtcNow.AddMinutes(2); DateTime.UtcNow < deadline && await card.GetAttributeAsync("data-state") is "Queued" or "Running";)
                {
                    await results.WaitForTimeoutAsync(1500);
                    await results.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await card.WaitForAsync(new() { Timeout = 60000 });
                }
                return await results.GetByTestId("xr-call-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.state + ' ' + r.innerText.replace(/\\s+/g, ' ').trim())");
            }
            finally { await results.CloseAsync(); }
        }

        try
        {
            await steps.RunAsync("Import: the stand-in's OpenAPI contract by URL, bound to the environment, tests generated", async () =>
            {
                await ReadyAsync("api-quality-review?view=contracts");
                await page.GetByTestId("ct-open-import").ClickAsync(new() { Timeout = 120000 });
                await page.GetByTestId("ct-import-url-mode").CheckAsync();
                await page.GetByTestId("ct-import-url").FillAsync($"{api.Url}/openapi.json");
                await page.GetByTestId("ct-import-name").FillAsync(name);
                await page.GetByTestId("ct-import-submit").ClickAsync(new() { NoWaitAfter = true });
                await Assertions.Expect(page.GetByTestId("ct-detail")).ToContainTextAsync(name, new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ct-parse")).ToBeVisibleAsync(new() { Timeout = 30000 });
                contract = new Uri(page.Url).Query.TrimStart('?').Split('&').First(p => p.StartsWith("contract=", StringComparison.Ordinal))["contract=".Length..];
                var environmentPanel = page.GetByTestId("cep");
                if (await environmentPanel.GetAttributeAsync("open") is null) await environmentPanel.EvaluateAsync("element => { element.open = true; }");
                await Assertions.Expect(page.GetByTestId("cep-save")).ToBeVisibleAsync(new() { Timeout = 30000 });
                await page.GetByTestId("cep-save").ClickAsync(new() { NoWaitAfter = true });
                await page.GetByTestId("cep-message").Or(page.GetByTestId("cep-error")).First.WaitForAsync(new() { Timeout = 30000 });
                await Assertions.Expect(page.GetByTestId("cep-error")).ToHaveCountAsync(0);
                await page.GetByTestId("ct-tab-operations").ClickAsync();
                await page.GetByTestId("ct-op-row").First.WaitForAsync(new() { Timeout = 30000 });
                await page.GetByTestId("ct-generate-all").ClickAsync();
                await page.GetByTestId("ct-message").Or(page.GetByTestId("ct-error")).First.WaitForAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ct-error")).ToHaveCountAsync(0);
                return $"contract {contract} · «{(await page.GetByTestId("ct-message").InnerTextAsync()).Trim()}»";
            });

            await steps.RunAsync("Configure environment: a URL-imported contract belongs to no project, so it is not offered and the page says why", async () =>
            {
                // By design a file/URL import belongs to no project (a source import adopts it); configuring and project coverage of a contract are
                // covered from a source import in ToolTabsRealM2lbTests.Contract_checks_import_an_M2LB_source_contract_….
                await ReadyAsync("api-quality-review?view=contracts&mode=configure");
                await Assertions.Expect(page.GetByTestId("ct-configure")).ToContainTextAsync("Configure environment for selected contracts");
                // Contracts are configured one project at a time: the tester chooses a project first.
                var project = "(already chosen)";
                if (await page.GetByTestId("ct-configure-noproject").CountAsync() > 0)
                {
                    var choice = page.GetByTestId("ct-project");
                    var values = await choice.Locator("option").EvaluateAllAsync<string[]>("os => os.map(o => o.value).filter(v => v)");
                    if (values.Length > 0)
                    {
                        await choice.SelectOptionAsync(values[0]);
                        project = await choice.Locator("option:checked").InnerTextAsync();
                    }
                    else project = "(no project offered)";
                }
                var note = page.GetByTestId("ct-configure-unscoped");
                await Assertions.Expect(note).ToBeVisibleAsync(new() { Timeout = 30000 });
                await Assertions.Expect(note).ToContainTextAsync("imported from a file or URL are not listed: they belong to no project");
                await Assertions.Expect(note).ToContainTextAsync("Import › From Source Analysis");
                await Assertions.Expect(page.Locator($"[data-testid=ct-configure-select][data-key='{contract}']")).ToHaveCountAsync(0);
                return $"project «{project}» · «{Flat(await note.InnerTextAsync())}»";
            });

            await steps.RunAsync("Tests: approved test data pinned, the ready tests run, Execution Results shows every call passed", async () =>
            {
                // An approved key-value collection gives GET /api/children/{id} its id (identifiers are never invented).
                await GoAsync(page, "test-data?section=assets");
                await page.GetByTestId("td-add-data").ClickAsync(new() { Timeout = 120000 });
                await page.Locator("[data-testid=tdx-kind][data-kind=KeyValue]").ClickAsync();
                await page.GetByTestId("tdx-next").ClickAsync();
                await page.GetByTestId("tdx-alias").FillAsync(alias);
                if (await page.GetByTestId("tdx-row").CountAsync() == 0) await page.GetByTestId("tdx-add-row").ClickAsync();
                await page.GetByTestId("tdx-row-name").First.FillAsync("id");
                await page.GetByTestId("tdx-row-value").First.FillAsync("c-1");
                await page.GetByTestId("tdx-validate").ClickAsync();
                await page.GetByTestId("tdx-save").ClickAsync(new() { Timeout = 30000 });
                var asset = page.Locator($"[data-testid=td-asset][data-alias='{alias}']");
                await asset.WaitForAsync(new() { Timeout = 30000 });
                await asset.GetByTestId("td-toggle").ClickAsync();
                await page.GetByRole(AriaRole.Button, new() { Name = $"Approve {alias}", Exact = true }).ClickAsync();
                await Assertions.Expect(asset).ToHaveAttributeAsync("data-status", "Approved", new() { Timeout = 30000 });
                await ReadyAsync($"api-quality-review?view=contracts&contract={contract}&cview=tests");
                await page.GetByTestId("ct-test-row").First.WaitForAsync(new() { Timeout = 60000 });
                var notReady = await page.Locator("[data-testid=ct-test-row][data-state=NotReady] [data-testid=ct-test-link]").EvaluateAllAsync<string[]>("ls => ls.map(l => l.getAttribute('href'))");
                foreach (var href in notReady)
                {
                    await GoAsync(page, href);
                    await page.GetByTestId("ct-test-detail").WaitForAsync(new() { Timeout = 60000 });
                    await page.Locator($"[data-testid=ct-option][data-alias='{alias}'] [data-testid=ct-option-use]").ClickAsync(new() { Timeout = 30000 });
                    await Assertions.Expect(page.GetByTestId("ct-binding")).ToContainTextAsync($"Pinned to {alias}", new() { Timeout = 30000 });
                }
                await ReadyAsync($"api-quality-review?view=contracts&contract={contract}&cview=tests");
                await page.GetByTestId("ct-test-row").First.WaitForAsync(new() { Timeout = 60000 });
                await page.GetByTestId("ct-select-ready").CheckAsync();
                await Assertions.Expect(page.GetByTestId("ct-run")).ToBeEnabledAsync(new() { Timeout = 30000 });
                await page.GetByTestId("ct-run").ClickAsync();
                await page.GetByTestId("ct-run-link").Or(page.GetByTestId("ct-error")).First.WaitForAsync(new() { Timeout = 60000 });
                var calls = await RunResultAsync((await page.GetByTestId("ct-run-link").GetAttributeAsync("href"))!);
                calls.Should().HaveCount(2).And.OnlyContain(c => c.StartsWith("Passed"));
                return $"pinned {notReady.Length} test(s) · calls: {string.Join(" | ", calls)}";
            });

            await steps.RunAsync("Chains: a suggested chain (list → details by id) is accepted, approved and run; every call passes", async () =>
            {
                await ReadyAsync($"api-quality-review?view=contracts&contract={contract}&cview=chains");
                await page.GetByTestId("ct-chain-suggest").ClickAsync();
                var suggestion = page.GetByTestId("ct-suggestion").First;
                await Assertions.Expect(suggestion).ToBeVisibleAsync(new() { Timeout = 60000 });
                var text = Flat(await suggestion.InnerTextAsync());
                await suggestion.GetByTestId("ct-suggestion-accept").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ct-message")).ToContainTextAsync("saved as a draft chain", new() { Timeout = 30000 });
                var row = page.GetByTestId("ct-chain-row").First;
                await Assertions.Expect(row).ToHaveAttributeAsync("data-state", "Draft", new() { Timeout = 30000 });
                await Assertions.Expect(row.GetByTestId("ct-chain-run")).ToBeDisabledAsync();
                await row.GetByTestId("ct-chain-approve").ClickAsync();
                await Assertions.Expect(row).ToHaveAttributeAsync("data-state", "Approved", new() { Timeout = 30000 });
                await row.GetByTestId("ct-chain-run").ClickAsync();
                await page.GetByTestId("ct-run-link").Or(page.GetByTestId("ct-error")).First.WaitForAsync(new() { Timeout = 60000 });
                var calls = await RunResultAsync((await page.GetByTestId("ct-run-link").GetAttributeAsync("href"))!);
                calls.Should().NotBeEmpty().And.OnlyContain(c => c.StartsWith("Passed"));
                return $"«{text[..Math.Min(120, text.Length)]}» · readiness «{(await row.GetByTestId("ct-chain-readiness").InnerTextAsync()).Trim()}» · calls: {string.Join(" | ", calls)}";
            });

            await steps.RunAsync("Coverage: the runs count — operations executed and verified are assessed", async () =>
            {
                await ReadyAsync($"api-quality-review?view=contracts&contract={contract}&cview=coverage");
                await Assertions.Expect(page.GetByTestId("ct-coverage")).ToContainTextAsync("Coverage of v1", new() { Timeout = 60000 });
                var executed = page.Locator("[data-testid=ct-coverage-row][data-metric=operations-executed]");
                await Assertions.Expect(executed).ToHaveAttributeAsync("data-assessed", "true");
                await Assertions.Expect(executed.GetByTestId("ct-coverage-value")).ToHaveTextAsync(new Regex(@"^2 / 2"));
                var metrics = await AttrsAsync(page.GetByTestId("ct-coverage-row"), "data-metric");
                var values = await page.GetByTestId("ct-coverage-value").AllInnerTextsAsync();
                return string.Join(" · ", metrics.Zip(values, (m, v) => $"{m}={v.Trim()}"));
            });

            await steps.RunAsync("Contract review: API Quality Review's service uses this contract version; the choice is kept after reload", async () =>
            {
                // The services come from API Quality Review's readiness for the active Target Environment.
                await GoAsync(page, "api-quality-review");
                await Assertions.Expect(page.GetByTestId("aqr-readiness-pill")).Not.ToHaveAttributeAsync("data-state", "Checking", new() { Timeout = 120000 });
                await ReadyAsync("api-quality-review?view=contracts&mode=review");
                var select = page.GetByTestId("ct-review-select").First;
                await Assertions.Expect(select).ToBeVisibleAsync(new() { Timeout = 60000 });
                await SelectContainingAsync(select, name);
                var chosen = await select.InputValueAsync();
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("ct-review-select").First).ToHaveValueAsync(chosen, new() { Timeout = 60000 });
                return $"{await page.GetByTestId("ct-review-row").CountAsync()} service(s) · chosen {chosen} (kept after reload)";
            });

            await steps.RunAsync("Lifecycle: the version is deprecated; after reload the state, banner and list tag say Deprecated", async () =>
            {
                await ReadyAsync($"api-quality-review?view=contracts&contract={contract}&cview=lifecycle");
                await Assertions.Expect(page.GetByTestId("ct-lifecycle-state")).ToContainTextAsync("Active", new() { Timeout = 60000 });
                await page.GetByTestId("ct-lifecycle-deprecated").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ct-message")).ToContainTextAsync("Deprecated.", new() { Timeout = 30000 });
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("ct-lifecycle-state")).ToContainTextAsync("Deprecated", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ct-deprecated")).ToContainTextAsync("Deprecated: tests still run");
                await Assertions.Expect(page.Locator("[data-testid=ct-contract-lifecycle]")).ToContainTextAsync("Deprecated");
                return $"state «{(await page.GetByTestId("ct-lifecycle-state").InnerTextAsync()).Trim()}» · «{(await page.GetByTestId("ct-deprecated").InnerTextAsync()).Trim()}»";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    // ── Performance Test Review (k6) ──────────────────────────────────────────────────────────────────────────────────────────────────

    [BrowserFact(PerformanceTestReviewWorkflowTests.TargetVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Performance_Test_Review_real_calls_become_a_load_test_that_runs_gets_a_baseline_and_is_recorded_in_a_testplan()
    {
        var target = Environment.GetEnvironmentVariable(PerformanceTestReviewWorkflowTests.TargetVariable)!.TrimEnd('/');
        var targetUri = new Uri(target);
        using var control = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        async Task<JsonElement> ControlAsync(string query) => JsonDocument.Parse(await control.GetStringAsync($"{target}/__control{query}")).RootElement;
        (await ControlAsync("?delay=20&reset=1")).GetProperty("delayMs").GetInt32().Should().Be(20, "the stand-in target answers");
        const string profile = "tt-ptr-standin";
        var proxy = new ProxyStandIn(profile, targetUri.Host, targetUri.Port);
        proxy.SeedPerformanceSaved();
        await ProfileAsync(profile, "Performance stand-in (local)", "Local", $"{target}/");
        await _fixture.Context.RouteAsync("**/api/local-https-proxy/**", proxy.HandleAsync);
        var page = await OpenAsync(acceptDialogs: true);
        var steps = new JourneySteps(page, output, "tt-ptr").Attach();
        var loadTest = $"Tool tabs items load {_suffix}";
        string? firstRun = null;

        async Task TabAsync(string tab)
        {
            await page.GetByTestId($"pt-tab-{tab}").ClickAsync();
            await Assertions.Expect(page.GetByTestId($"pt-tab-{tab}")).ToHaveAttributeAsync("aria-selected", "true");
        }

        async Task SetAsync(string testId, string value)
        {
            var field = page.GetByTestId(testId).First;
            await field.FillAsync(value);
            await field.DispatchEventAsync("change");
        }

        async Task SaveAsync()
        {
            await page.GetByTestId("pt-save").ClickAsync();
            await Assertions.Expect(page.GetByTestId("pt-save-state")).ToContainTextAsync("Saved", new() { Timeout = 30000 });
        }

        async Task ShortWorkloadAsync()
        {
            await TabAsync("workload");
            foreach (var (field, value) in new[] { ("pt-vus", "6"), ("pt-warmup", "0"), ("pt-rampup", "0"), ("pt-steady", "15"), ("pt-rampdown", "0") }) await SetAsync(field, value);
        }

        async Task<ILocator> RunAsync(string? previous)
        {
            await TabAsync("run");
            await Assertions.Expect(page.GetByTestId("pt-run-start")).ToBeEnabledAsync(new() { Timeout = 30000 });
            await page.GetByTestId("pt-run-start").ClickAsync();
            await TabAsync("results");
            var summary = page.GetByTestId("pt-result-summary");
            if (previous is not null) await Assertions.Expect(summary).Not.ToContainTextAsync($"Run {previous}", new() { Timeout = 120000 });
            await Assertions.Expect(summary).ToHaveAttributeAsync("data-state", "Completed", new() { Timeout = 300000 });
            return summary;
        }

        static double P95(string percentiles) => double.Parse(Regex.Match(percentiles.Split('·')[2], @"([\d.]+)\s*ms").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

        try
        {
            await steps.RunAsync("Real calls: the saved calls are listed; a DELETE call cannot become a load-test step", async () =>
            {
                await GoAsync(page, "performance-test-review?view=real-calls");
                await Assertions.Expect(page.GetByTestId("pt-real-calls")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("rcw-saved-group").First).ToBeVisibleAsync(new() { Timeout = 60000 });
                await page.GetByTestId("rcw-show-all").First.CheckAsync(new() { Force = true });
                await Assertions.Expect(page.GetByTestId("rcw-saved-call")).ToHaveCountAsync(3, new() { Timeout = 30000 });
                (await AttrsAsync(page.GetByTestId("rcw-saved-call"), "data-id")).Should().BeEquivalentTo("s-items", "s-home", "s-delete");
                await Assertions.Expect(page.Locator("[data-testid=rcw-saved-call][data-id=s-delete]").GetByTestId("pt-real-call-add")).ToBeDisabledAsync();
                await Assertions.Expect(page.GetByTestId("pt-real-calls-use")).ToBeDisabledAsync();
                return $"saved [{string.Join(", ", await AttrsAsync(page.GetByTestId("rcw-saved-call"), "data-id"))}]";
            });

            await steps.RunAsync("Real calls › «New load test from selected» makes one load test of the two GET calls", async () =>
            {
                await page.Locator("[data-testid=rcw-saved-call][data-id=s-items]").GetByTestId("rcw-saved-pick").CheckAsync(new() { Force = true });
                await page.Locator("[data-testid=rcw-saved-call][data-id=s-home]").GetByTestId("rcw-saved-pick").CheckAsync(new() { Force = true });
                var use = page.GetByTestId("pt-real-calls-use");
                await Assertions.Expect(use).ToHaveTextAsync(new Regex(@"New load test from selected \(2\)"));
                await use.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("definition=new"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("pt-message")).ToContainTextAsync("2 step(s) added", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("pt-name")).ToHaveValueAsync("Load test from 2 real calls");
                await SetAsync("pt-name", loadTest);
                return $"«{(await page.GetByTestId("pt-message").InnerTextAsync()).Trim()}»";
            });

            await steps.RunAsync("Scenario: the two steps are the saved calls' GET requests", async () =>
            {
                await TabAsync("scenario");
                var stepsShown = page.GetByTestId("pt-step");
                await Assertions.Expect(stepsShown).ToHaveCountAsync(2);
                var texts = (await stepsShown.AllTextContentsAsync()).Select(Flat).ToArray();
                texts.Should().Contain(t => t.Contains("items-list") && t.Contains("GET /api/items"));
                texts.Should().Contain(t => t.Contains("stand-in-home") && t.Contains("GET /"));
                (await AttrsAsync(stepsShown, "data-disabled")).Should().OnlyContain(d => d == "false");
                return string.Join(" | ", texts.Select(t => t[..Math.Min(90, t.Length)]));
            });

            await steps.RunAsync("Workload and Thresholds: 6 users for 15 s (the saved calls keep their 1 s think time); a P95 drift threshold is added; the load test is saved", async () =>
            {
                await ShortWorkloadAsync();
                await TabAsync("thresholds");
                await page.GetByTestId("pt-add-drift").ClickAsync();
                await SaveAsync();
                return $"saved «{loadTest}» · {page.Url}";
            });

            await steps.RunAsync("Overview: the saved load test's scenario, workload and next step", async () =>
            {
                await TabAsync("overview");
                await Assertions.Expect(page.GetByTestId("pt-overview-scenario")).ToContainTextAsync("2 steps");
                await Assertions.Expect(page.GetByTestId("pt-overview-latest")).ToHaveTextAsync("No run yet");
                await Assertions.Expect(page.GetByTestId("pt-baseline-card")).ToHaveAttributeAsync("data-state", "none");
                await Assertions.Expect(page.GetByTestId("pt-setup-progress")).ToContainTextAsync(loadTest);
                var next = Flat(await page.GetByTestId("pt-next-step").InnerTextAsync());
                next.Should().MatchRegex("(?is)Suggested action.*Check container network");
                var setup = Flat(await page.GetByTestId("pt-setup-progress").InnerTextAsync());
                return $"next «{next}» · setup «{setup[..Math.Min(80, setup.Length)]}»";
            });

            await steps.RunAsync("Resources: resource observation without a component blocks readiness; observing the BirkNext API component resolves it", async () =>
            {
                await TabAsync("resources");
                await Assertions.Expect(page.GetByTestId("prc-disabled")).ToContainTextAsync("Resource observation is optional and off");
                await page.GetByTestId("prc-enabled").CheckAsync();
                await Assertions.Expect(page.GetByTestId("prc-targets")).ToBeVisibleAsync();
                if (await page.GetByTestId("prc-generator").IsCheckedAsync()) await page.GetByTestId("prc-generator").UncheckAsync();
                await SaveAsync();
                await TabAsync("readiness");
                await page.GetByTestId("pt-check-readiness").ClickAsync();
                var blocker = page.Locator("[data-testid=pt-readiness-item][data-key=resource-config]");
                await Assertions.Expect(blocker).ToHaveAttributeAsync("data-blocking", "true", new() { Timeout = 180000 });
                await Assertions.Expect(blocker).ToContainTextAsync("no component is selected");
                await TabAsync("resources");
                var component = page.GetByTestId("prc-target").First;
                var componentName = await component.GetAttributeAsync("data-target");
                await component.CheckAsync();
                await SaveAsync();
                await TabAsync("readiness");
                await page.GetByTestId("pt-check-readiness").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=pt-readiness-item][data-key=network]")).ToContainTextAsync("Ready", new() { Timeout = 180000 });
                await Assertions.Expect(page.Locator("[data-testid=pt-readiness-item][data-blocking=true]")).ToHaveCountAsync(0);
                var resources = page.Locator("[data-testid=pt-readiness-item][data-key=resources]");
                return $"blocked without a component → resolved by observing «{componentName}»; resources item «{(await resources.CountAsync() > 0 ? Flat(await resources.InnerTextAsync()) : "(none)")}»";
            });

            await steps.RunAsync("Run → Results: the run completes with its percentiles and thresholds passed; k6 loaded the stand-in", async () =>
            {
                var summary = await RunAsync(null);
                var p95 = P95(await page.GetByTestId("pt-result-percentiles").InnerTextAsync());
                p95.Should().BeLessThan(150, "the stand-in answers in about 20 ms");
                (await summary.InnerTextAsync()).Should().Contain("Thresholds passed");
                firstRun = Regex.Match(await summary.InnerTextAsync(), @"Run ([0-9a-f]{8})").Groups[1].Value;
                firstRun.Should().NotBeEmpty();
                // Every GET /api/items k6 reports for the items-list step reached the stand-in.
                var body = Flat(await page.Locator("body").InnerTextAsync());
                var reported = int.Parse(Regex.Match(body, @"items-list GET /api/items (\d+)").Groups[1].Value);
                reported.Should().BeGreaterThan(20, "6 users for 15 s put load on the stand-in");
                (await ControlAsync("")).GetProperty("served").GetInt32().Should().Be(reported, "the stand-in served exactly the /api/items requests k6 reports");
                return $"run {firstRun} · items-list {reported} request(s) served · P95 {p95} ms · «{Flat(await page.GetByTestId("pt-result-percentiles").InnerTextAsync())}»";
            });

            await steps.RunAsync("History: the run is promoted to the baseline", async () =>
            {
                await TabAsync("history");
                await page.GetByTestId("pt-promote-open").First.ClickAsync();
                await Assertions.Expect(page.GetByTestId("pt-promote-eligibility")).ToContainTextAsync("Enough samples for P95");
                if (await page.GetByTestId("pt-promote-accept").CountAsync() > 0) await page.GetByTestId("pt-promote-accept").CheckAsync();
                if (await page.GetByTestId("pt-promote-reason").CountAsync() > 0) await SetAsync("pt-promote-reason", "First run on the stand-in target");
                await page.GetByTestId("pt-promote-confirm").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=pt-baseline-row][data-status=Active]")).ToHaveCountAsync(1, new() { Timeout = 30000 });
                return "baseline v1 active";
            });

            await steps.RunAsync("A second run against a slower target regresses against the baseline; Compare says potential regression on P95", async () =>
            {
                await ControlAsync("?delay=250&reset=1");
                var summary = await RunAsync(firstRun);
                P95(await page.GetByTestId("pt-result-percentiles").InnerTextAsync()).Should().BeGreaterThan(200);
                await Assertions.Expect(page.GetByTestId("pt-result-baseline")).ToHaveAttributeAsync("data-state", "Regression");
                await Assertions.Expect(page.GetByTestId("pt-result-baseline-verdict")).ToContainTextAsync("Regression against baseline v1");
                var summaryText = Flat(await summary.InnerTextAsync());
                await TabAsync("compare");
                if (await page.GetByTestId("pt-regression-go").CountAsync() > 0) await page.GetByTestId("pt-regression-go").ClickAsync();
                await Assertions.Expect(page.GetByTestId("pt-regression-result")).ToHaveAttributeAsync("data-verdict", "PotentialRegression", new() { Timeout = 30000 });
                var p95Row = page.GetByTestId("pt-regression-metric").Filter(new() { HasText = "P95 latency" });
                await Assertions.Expect(p95Row).ToHaveAttributeAsync("data-verdict", "PotentialRegression");
                await ControlAsync("?delay=20");
                return $"«{summaryText[..Math.Min(160, summaryText.Length)]}» · compare PotentialRegression";
            });

            string planId = "", caseId = "";
            var caseTitle = $"Load: children list stays fast (tool tabs {_suffix})";
            await steps.RunAsync("Automated testplans: a performance case is prepared as a load test (linked when saved)", async () =>
            {
                planId = await SkolePlanAsync(page, "PwPtr");
                caseId = await MakeToolCaseAsync(planId, "Performance", caseTitle, 2);
                // The seeded US 52881 plan is one per installation: when API Quality Review's journey in this class ran first, this case already has
                // its result (run 2026-12-13: «Bestått · API Quality Review»). As a tester does, start a new test round so this run starts empty.
                if (await LatestAsync(planId, caseId) is not null)
                {
                    var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
                    await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{planId}/execution/rounds", new { expectedRound = execution["currentRound"]!.GetValue<int>(), name = $"PTR {_suffix}" });
                }
                await GoAsync(page, "performance-test-review?view=testplans");
                var item = page.Locator($"[data-testid=ptp-case][data-case='{caseId}']");
                await Assertions.Expect(item).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(item).ToHaveAttributeAsync("data-recorded", "none");
                // As a tester: wait until the page has finished loading before pressing «Prepare».
                await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 120000 });
                await page.WaitForTimeoutAsync(2000);
                await item.GetByTestId("ptp-case-prepare").ClickAsync();
                try { await page.GetByTestId("pt-tab-scenario").WaitForAsync(new() { Timeout = 60000 }); }
                catch (TimeoutException)
                {
                    var home = await page.GetByTestId("pt-home").CountAsync() > 0;
                    throw new Xunit.Sdk.XunitException($"«Prepare» did not open the new load test's editor (URL {page.Url}; the Load tests list is shown: {home}; message «{(await page.Locator(".alert, [role=status]").AllInnerTextsAsync()).Select(Flat).FirstOrDefault(t => t.Contains("New definition"))}»)");
                }
                await ShortWorkloadAsync();
                await SaveAsync();
                await GoAsync(page, "performance-test-review?view=testplans");
                await Assertions.Expect(item.GetByTestId("ptp-case-linked")).ToBeVisibleAsync(new() { Timeout = 120000 });
                return $"plan {planId} · case {caseId} · «{Flat(await item.GetByTestId("ptp-case-linked").InnerTextAsync())}»";
            });

            async Task<string> RunCaseAsync()
            {
                await GoAsync(page, "performance-test-review?view=testplans");
                var item = page.Locator($"[data-testid=ptp-case][data-case='{caseId}']");
                await Assertions.Expect(item).ToBeVisibleAsync(new() { Timeout = 240000 });
                await item.GetByTestId("ptp-case-run").ClickAsync();
                await page.GetByTestId("ptp-run-confirm-yes").ClickAsync();
                var result = page.Locator($"[data-testid=ptp-run-result][data-case='{caseId}']");
                await Assertions.Expect(result).ToBeVisibleAsync(new() { Timeout = 420000 });
                return Flat(await result.InnerTextAsync());
            }

            await steps.RunAsync("Automated testplans: the case runs, but is not recorded while the Target Environment is not bound to the testplan's version — the page says what to do", async () =>
            {
                var verdict = await RunCaseAsync();
                verdict.Should().Contain("Not recorded on the case").And.Contain("Knytt testmiljøet til denne versjonen");
                (await LatestAsync(planId, caseId)).Should().BeNull("nothing is recorded for an environment that is not bound to the version");
                return $"«{verdict[..Math.Min(260, verdict.Length)]}»";
            });

            await steps.RunAsync("«Knytt testmiljøet til denne versjonen»: the k6 Target Environment is bound to the testplan's version", async () =>
            {
                // The binding System Settings → Testmiljøer → Target Application makes (its API, as CoreTesterJourneyWorkflowTests does).
                var settings = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
                var root = JsonDocument.Parse(settings).RootElement;
                var environmentId = root.GetProperty("activeProfileId").GetString()!;
                var name = root.GetProperty("profiles").EnumerateArray().First(p => p.GetProperty("id").GetString() == environmentId).GetProperty("name").GetString();
                var draft = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
                var projectKey = draft["projectKey"]!.GetValue<string>();
                projectKey.Should().StartWith("import:");
                await ApiAsync("PUT", $"/api/test-environment-bindings/{environmentId}", new { environmentName = name ?? environmentId, importId = projectKey["import:".Length..] });
                return $"{name} bound to {projectKey}";
            });

            await steps.RunAsync("Automated testplans: run again, the case's result is recorded on the case", async () =>
            {
                var verdict = await RunCaseAsync();
                verdict.Should().MatchRegex("Passed|Failed", "the run completed and was judged");
                var item = page.Locator($"[data-testid=ptp-case][data-case='{caseId}']");
                await Assertions.Expect(item).ToHaveAttributeAsync("data-recorded", new Regex("^(passed|failed)$"), new() { Timeout = 60000 });
                var latest = await LatestAsync(planId, caseId);
                latest.Should().NotBeNull();
                return $"«{verdict}» · recorded {latest!.Value.Status} by «{latest.Value.By}»";
            });

            await steps.RunAsync("Testgjennomføring shows the performance case's recorded result, run by Performance Test Review", async () =>
            {
                await GoAsync(page, $"technical-testing/plan-execution?plan={planId}");
                await Assertions.Expect(page.GetByTestId("mtx-page")).ToBeVisibleAsync(new() { Timeout = 120000 });
                var row = page.GetByTestId("mtx-row").Filter(new() { HasText = caseTitle }).First;
                await Assertions.Expect(row).ToContainTextAsync(new Regex("Bestått|Feilet"), new() { Timeout = 60000 });
                var text = Flat(await row.InnerTextAsync());
                // As API Quality Review, Frontend Quality Review and Pipeline Review do: the tool that ran the case is named, not the local user.
                text.Should().Contain("Performance Test Review", $"the result was recorded by the tool's run (row «{text}»)");
                return $"«{text}»";
            });

            // 2026-12-13 (TEST-REPORT open observation: «performance results recorded through the manual endpoint show as manual»): stored as the
            // tool's result (Origin = Tool), and Testgjennomføring and the Testrapport say «kjørt av Performance Test Review», never «registrert manuelt».
            await steps.RunAsync("Testrapport: the performance result is «kjørt av Performance Test Review», stored as a tool result, never manual", async () =>
            {
                var latest = await LatestEventAsync(planId, caseId);
                latest.Should().NotBeNull();
                (latest!["by"]?.ToString(), latest["origin"]?.ToString()).Should().Be(("Performance Test Review", "Tool"), "a tool's result, not a manual registration");
                var row = page.GetByTestId("mtx-row").Filter(new() { HasText = caseTitle }).First;
                Flat(await row.InnerTextAsync()).Should().NotContain("registrert manuelt");
                var shown = await PlanExecutionShowsAsync(page, planId, "Performance Test Review", caseTitle);
                var report = Flat(await page.GetByTestId("mtr-body").InnerTextAsync());
                var at = report.IndexOf(caseTitle, StringComparison.Ordinal);
                report[at..Math.Min(report.Length, at + 400)].Should().NotContain("registrert manuelt", "the case's line in the report names the tool");
                return shown;
            });

            steps.AssertAllPassed();
        }
        finally
        {
            try { await ControlAsync("?delay=20"); } catch (HttpRequestException) { }
            await page.CloseAsync();
        }
    }

    // ── Dependency Review › evidence modes ─────────────────────────────────────────────────────────────────────────────────────────────

    [BrowserFact]
    public async Task Dependency_Review_SBOM_deployed_evidence_and_inventory_journeys_end_in_stored_health_results()
    {
        var lockFile = JourneyTestData.File("dependency-review/personservice-api.packages.lock.json");
        var build = JourneyTestData.File("dependency-review/personservice-image.build.cdx.json");
        var deployed = JourneyTestData.File("dependency-review/personservice-image.deployed-qa.cdx.json");
        await using var site = new DeployedSiteStandIn();
        site.Start();
        await ProfileAsync("tt-dr-site", "PersonService web stand-in (local)", "Local", $"{site.Url}/");
        var lockName = $"PersonService API lock {_suffix}";
        var buildName = $"PersonService image build {_suffix}";
        var deployedName = $"PersonService image QA {_suffix}";
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-dh").Attach();
        var next = page.GetByTestId("dr-next-action");
        var result = page.GetByTestId("dh-result");

        async Task ChooserAsync()
        {
            await GoAsync(page, "dependency-review");
            await Assertions.Expect(page.Locator("[data-testid=dr-modes], [data-testid=dr-landing]").First).ToBeVisibleAsync(new() { Timeout = 240000 });
            // The project landing replaces the chooser once the selected project's snapshot is read: wait for that before choosing.
            // The selected project's landing can replace the chooser a few seconds after it first shows: watch for it before choosing.
            for (var deadline = DateTime.UtcNow.AddSeconds(15); DateTime.UtcNow < deadline; await page.WaitForTimeoutAsync(500))
                if (await page.GetByTestId("dr-landing-other").CountAsync() > 0) break;
            await Assertions.Expect(page.GetByTestId("dr-landing-loading")).ToHaveCountAsync(0, new() { Timeout = 120000 });
            if (await page.GetByTestId("dr-landing-other").CountAsync() > 0) await page.GetByTestId("dr-landing-other").ClickAsync();
            await Assertions.Expect(page.GetByTestId("dr-modes")).ToBeVisibleAsync(new() { Timeout = 60000 });
        }

        async Task ModeAsync(string mode)
        {
            var card = page.Locator($"[data-testid=dr-mode-choice] [role=radio][data-key={mode}]");
            await card.ClickAsync();
            await Assertions.Expect(card).ToHaveAttributeAsync("aria-checked", "true");
        }

        async Task<string> UploadAsync(string file, string name, string role, string? environment = null)
        {
            await ModeAsync("Sbom");
            await page.GetByTestId("dh-sbom-file").SetInputFilesAsync(file);
            await Assertions.Expect(page.GetByTestId("dh-sbom-picked")).ToHaveTextAsync(Path.GetFileName(file), new() { Timeout = 30000 });
            await page.GetByTestId("dh-sbom-role").SelectOptionAsync(role);
            await page.GetByTestId("dh-sbom-name").FillAsync(name);
            await page.GetByTestId("dh-sbom-name").DispatchEventAsync("change");
            if (environment is not null) { await page.GetByTestId("dh-sbom-env").FillAsync(environment); await page.GetByTestId("dh-sbom-env").DispatchEventAsync("change"); }
            await Assertions.Expect(next).ToHaveAttributeAsync("data-action", "ReviewSbom");
            await next.ClickAsync();
            await Assertions.Expect(page.GetByTestId("dh-sbom-validation")).ToHaveAttributeAsync("data-valid", "true", new() { Timeout = 120000 });
            return Flat(await page.GetByTestId("dh-sbom-derived").InnerTextAsync()) + " · " + Flat(await page.GetByTestId("dh-sbom-coverage").InnerTextAsync());
        }

        async Task<string[]> RunAsync(string mode)
        {
            await Assertions.Expect(next).ToHaveAttributeAsync("data-action", "RunHealthReview", new() { Timeout = 60000 });
            await Assertions.Expect(next).ToBeEnabledAsync();
            await next.ClickAsync();
            await Assertions.Expect(result).ToHaveAttributeAsync("data-mode", mode, new() { Timeout = 300000 });
            return await AttrsAsync(page.GetByTestId("dh-section"), "data-section");
        }

        async Task SectionAsync(string section)
        {
            var tab = page.Locator($"[data-testid=dh-section][data-section={section}]");
            await tab.ClickAsync();
            await Assertions.Expect(tab).ToHaveAttributeAsync("aria-current", "true");
        }

        async Task<string> StoredAsync()
        {
            await SectionAsync("history");
            var history = page.GetByTestId("dh-history").First;
            var options = (await history.Locator("option").AllTextContentsAsync()).Skip(1).Select(Flat).ToArray();
            options.Should().NotBeEmpty("the run is stored");
            (await history.InputValueAsync()).Should().NotBeNullOrEmpty("the stored run shown is selected in History");
            return $"{options.Length} stored · newest «{options[0]}»";
        }

        try
        {
            await steps.RunAsync("Evidence chooser: four modes with their purpose", async () =>
            {
                await ChooserAsync();
                var titles = (await page.Locator("[data-testid=dr-modes] [role=radio]").AllInnerTextsAsync()).Select(t => t.Trim()).ToArray();
                titles.Should().Equal("Source snapshot", "Existing inventory", "Review SBOM", "Deployed evidence");
                return string.Join(" | ", titles);
            });

            await steps.RunAsync("Review SBOM: the PersonService packages.lock.json is validated into a NuGet inventory (validation only, offline)", async () =>
            {
                var derived = await UploadAsync(lockFile, lockName, "BuildArtifact");
                derived.Should().Contain("Inventory created").And.Contain("7 dependencies").And.Contain("nuget");
                return derived;
            });

            await steps.RunAsync("Review SBOM: the PersonService image build SBOM → health review → Summary, Findings, Dependencies, Evidence, History", async () =>
            {
                await ChooserAsync();
                var derived = await UploadAsync(build, buildName, "BuildArtifact");
                derived.Should().Contain("7 dependencies").And.Contain("rpm");
                var sections = await RunAsync("Sbom");
                sections.Should().Equal("summary", "findings", "dependencies", "evidence", "history");
                await SectionAsync("summary");
                await Assertions.Expect(page.GetByTestId("dh-tile-dependencies")).ToContainTextAsync("7");
                await SectionAsync("findings");
                await Assertions.Expect(page.Locator("[data-testid=dh-observations], [data-testid=dh-no-observations]").First).ToBeVisibleAsync();
                var observations = await page.GetByTestId("dh-observation").CountAsync();
                await SectionAsync("dependencies");
                await Assertions.Expect(page.Locator("[data-testid=dh-row][data-package$='openssl-libs']")).ToContainTextAsync("3.3.3-2.azl3");
                await Assertions.Expect(page.Locator("[data-testid=dh-row][data-package$='glibc']")).ToContainTextAsync("2.38-10.azl3");
                await Assertions.Expect(page.GetByTestId("dh-row-count")).ToContainTextAsync("Showing 7 of 7");
                await SectionAsync("evidence");
                await Assertions.Expect(page.GetByTestId("dh-evidence")).ToContainTextAsync("Evidence coverage");
                return $"{derived} · {observations} observation(s) · {await StoredAsync()}";
            });

            await steps.RunAsync("Review SBOM: the image SBOM deployed to QA is validated as deployed evidence", async () =>
            {
                await ChooserAsync();
                var derived = await UploadAsync(deployed, deployedName, "DeployedArtifact", "qa");
                derived.Should().Contain("8 dependencies");
                return derived;
            });

            await steps.RunAsync("Deployed evidence: build SBOM vs the QA SBOM → Differences (older openssl-libs, extra curl-libs), Target, History", async () =>
            {
                await ChooserAsync();
                await ModeAsync("Deployed");
                await SelectContainingAsync(page.GetByTestId("dh-deployed-known"), buildName);
                await SelectContainingAsync(page.GetByTestId("dh-deployed"), deployedName);
                await Assertions.Expect(next).ToContainTextAsync("Run deployment comparison");
                var sections = await RunAsync("Deployed");
                sections.Should().Equal("summary", "differences", "dependencies", "evidence", "target", "history");
                await SectionAsync("summary");
                await Assertions.Expect(page.GetByTestId("dh-summary-deployment")).ToContainTextAsync("Deployment comparison");
                await SectionAsync("differences");
                await Assertions.Expect(page.GetByTestId("dh-differences-none")).ToHaveCountAsync(0);
                var differences = await TextAsync(page.GetByTestId("dh-differences"));
                differences.Should().Contain("openssl-libs").And.Contain("3.3.2-1.azl3").And.Contain("curl-libs");
                await SectionAsync("target");
                await Assertions.Expect(page.GetByTestId("dh-target")).ToContainTextAsync(deployedName);
                return $"differences «{Flat(differences)[..Math.Min(300, Flat(differences).Length)]}» · {await StoredAsync()}";
            });

            await steps.RunAsync("Deployed evidence: capture from the stand-in Blazor site (classic boot manifest) → comparison with the build SBOM", async () =>
            {
                await ChooserAsync();
                await ModeAsync("Deployed");
                await SelectContainingAsync(page.GetByTestId("dh-deployed-known"), buildName);
                await SelectContainingAsync(page.GetByTestId("dh-deployed-target"), "PersonService web stand-in");
                await Assertions.Expect(next).ToHaveAttributeAsync("data-action", "CaptureDeployed", new() { Timeout = 30000 });
                await next.ClickAsync();
                await Assertions.Expect(page.GetByTestId("dh-capture-summary")).ToContainTextAsync("Deployment evidence captured: 3 deployed artifacts", new() { Timeout = 120000 });
                site.Requests.Should().Contain("GET /_framework/blazor.boot.json");
                await Assertions.Expect(page.GetByTestId("dh-status")).ToContainTextAsync("Selected as the deployment evidence to compare");
                var sections = await RunAsync("Deployed");
                sections.Should().Contain("differences");
                await SectionAsync("differences");
                var differences = await TextAsync(page.GetByTestId("dh-differences"));
                differences.Should().Contain("PersonService.Web");
                return $"«{Flat(await page.GetByTestId("dh-capture-summary").InnerTextAsync())}» · requests [{string.Join(", ", site.Requests.Distinct())}] · {await StoredAsync()}";
            });

            await steps.RunAsync("Existing inventory: the build SBOM's stored inventory → health review with Automation", async () =>
            {
                await ChooserAsync();
                await ModeAsync("Inventory");
                await SelectContainingAsync(page.GetByTestId("dh-inventory"), buildName);
                await Assertions.Expect(page.GetByTestId("dh-inventory-summary")).ToBeVisibleAsync(new() { Timeout = 30000 });
                var sections = await RunAsync("Inventory");
                sections.Should().Equal("summary", "findings", "dependencies", "evidence", "automation", "history");
                await SectionAsync("dependencies");
                await Assertions.Expect(page.GetByTestId("dh-row")).ToHaveCountAsync(7);
                await SectionAsync("automation");
                await Assertions.Expect(page.GetByTestId("dh-automation-static")).ToContainTextAsync("Not assessed in this run");
                return $"automation «{Flat(await TextAsync(page.GetByTestId("dh-automation-static")))}» · {await StoredAsync()}";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    // ── Frontend Quality Review ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [BrowserFact(FrontendQualityReviewWorkflowTests.TargetVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Frontend_Quality_Review_run_issues_evidence_history_and_the_result_is_recorded_in_the_testplan()
    {
        var target = Environment.GetEnvironmentVariable(FrontendQualityReviewWorkflowTests.TargetVariable)!.TrimEnd('/');
        const string profile = FrontendQualityReviewWorkflowTests.ProfileId;
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-fqr')) {
              for (const k of Object.keys(localStorage)) if (k.toLowerCase().includes('frontend-quality')) localStorage.removeItem(k);
              sessionStorage.setItem('pw-fqr', '1');
            }
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{profile}}', profiles: [{ id: '{{profile}}',
              name: 'Children site stand-in (Development)', environmentType: 'Development', targetUrl: '{{target}}/',
              authentication: { requiresAuthentication: false, authenticationType: 'None' },
              features: { enableSecurityEngine: true, enablePerformanceEngine: true, enableBrowserRuntimeEngine: true, enableAccessibilityEngine: true,
                enableLighthouseEngine: true, enablePassiveSecurityEngine: true },
              releasePolicy: { blockingLogicalIssueIds: ['headers:csp:missing'], reviewOptionalEngineFailures: true },
              integrations: [] }] }));
            """);
        (await _fixture.Context.APIRequest.GetAsync($"{target}/__control?mode=broken")).Ok.Should().BeTrue();
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-fqr").Attach();
        const string caseTitle = "Security headers (CSP, HSTS) and accessibility (WCAG) of the children site";
        string planId = "", caseId = "";
        string? verdict = null;
        try
        {
            await steps.RunAsync("A testplan case becomes an automated Frontend Quality Review case", async () =>
            {
                planId = await SkolePlanAsync(page, "PwFqr");
                caseId = await MakeToolCaseAsync(planId, "Frontend Quality Review", caseTitle, 1);
                // 2026-12-14 (full run): the seeded US 52881 plan is one per installation; an earlier class (SeededTestplansInToolsRealM2lbTests'
                // API Quality Review run) left a result on this case. As in the PTR journey, a new test round starts this run empty.
                if (await LatestAsync(planId, caseId) is not null)
                {
                    var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
                    await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{planId}/execution/rounds", new { expectedRound = execution["currentRound"]!.GetValue<int>(), name = $"FQR {_suffix}" });
                }
                return $"plan {planId} · case {caseId}";
            });

            await steps.RunAsync("Before the run: the review page, everything that sets up the run above Run", async () =>
            {
                await FrontendQualityReviewPage.OpenAsync(page);
                await FrontendQualityReviewPage.WaitUntilRunnableAsync(page, 180000);
                // 2026-12-13 (user: «Should all UI part below "Run Frontend Quality Review" be above the button?»): four setup steps, then Run.
                var stepIds = await page.GetByTestId("fqr-steps").GetByTestId("fqr-step").EvaluateAllAsync<string[]>("es => es.map(e => e.dataset.step)");
                stepIds.Should().Equal("target", "checks", "readiness", "pages");
                var after = await page.EvaluateAsync<string[]>("""
                    () => {
                      const run = document.querySelector('[data-testid=fqr-run]');
                      const ids = ['fqr-target-summary','rta','fqr-dimensions','fqr-profile','fqr-capabilities','fqr-readiness','fqr-coverage','fqr-details'];
                      // Pages: its step is always there (the page choice itself only when an engine reads captured pages).
                      if (!document.querySelector('[data-testid=fqr-step-body][data-step=pages]')) return ['pages step'];
                      return ids.filter(id => { const e = document.querySelector('[data-testid=' + id + ']');
                        return !e || (run.compareDocumentPosition(e) & Node.DOCUMENT_POSITION_FOLLOWING); });
                    }
                    """);
                after.Should().BeEmpty("every setup section is on the page and above Run");
                var summary = (await page.GetByTestId("fqr-run-summary").InnerTextAsync()).Trim();
                summary.Should().MatchRegex(@"^Reviews .+ · \d+ checks? · \d+ engines? · ");
                // What to check: Change opens it with the engine list (and «Include in this run» where an engine can be left out), Done folds it.
                var checks = page.Locator("[data-testid=fqr-step][data-step=checks]");
                await checks.GetByTestId("fqr-step-change").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=fqr-step-body][data-step=checks]")).ToBeVisibleAsync();
                var engines = page.Locator("[data-testid=fqr-step-body][data-step=checks] [data-testid=fqr-capability]");
                await Assertions.Expect(engines.First).ToBeVisibleAsync();
                (await engines.CountAsync()).Should().BeGreaterThanOrEqualTo(6, "the six engines of this Target Environment are listed in What to check");
                var includes = await page.Locator("[data-testid=fqr-step-body][data-step=checks] [data-testid=fqr-capability-include]").CountAsync();
                await page.GetByTestId("fqr-capabilities").ScrollIntoViewIfNeededAsync();
                await checks.GetByTestId("fqr-step-done").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=fqr-step-body][data-step=checks]")).ToBeHiddenAsync();
                return $"steps {string.Join(" → ", stepIds)} then Run · «{summary}» · {await engines.CountAsync()} engines, {includes} include toggle(s) in What to check";
            });

            await steps.RunAsync("Run against the stand-in site (broken mode) → Summary: the key issues; one is opened", async () =>
            {
                await FrontendQualityReviewPage.WaitUntilRunnableAsync(page, 180000);
                await FrontendQualityReviewPage.Run(page).ClickAsync();
                await page.GetByTestId("fqr-tab-summary").WaitForAsync(new() { Timeout = 600000 });
                await FrontendQualityReviewPage.OpenResultTabAsync(page, "summary");
                var issue = page.GetByTestId("fqr-tabpanel-summary").GetByTestId("fqr-logical-issue").First;
                await Assertions.Expect(issue).ToBeVisibleAsync(new() { Timeout = 60000 });
                await issue.GetByTestId("fqr-issue-details-toggle").ClickAsync();
                await Assertions.Expect(issue.GetByTestId("fqr-issue-details")).ToBeVisibleAsync();
                return $"key issue «{(await issue.GetByTestId("fqr-issue-title").InnerTextAsync()).Trim()}» · details «{Flat(await issue.GetByTestId("fqr-issue-details").InnerTextAsync())[..100]}»";
            });

            await steps.RunAsync("Issues: the missing CSP issue is opened with its pages and source-finding evidence", async () =>
            {
                await FrontendQualityReviewPage.OpenResultTabAsync(page, "issues");
                var panel = page.GetByTestId("fqr-tabpanel-issues");
                var issues = panel.GetByTestId("fqr-logical-issue");
                (await issues.CountAsync()).Should().BeGreaterThan(0);
                var ids = await AttrsAsync(issues, "data-logical-id");
                var id = ids.FirstOrDefault(i => i.Contains("csp")) ?? ids[0];
                var issue = panel.Locator($"[data-testid=fqr-logical-issue][data-logical-id='{id}']");
                await issue.GetByTestId($"fqr-issue-evidence-{id}-toggle").ClickAsync();
                await Assertions.Expect(issue.GetByTestId($"fqr-issue-evidence-{id}-body")).ToBeVisibleAsync();
                await Assertions.Expect(issue.GetByTestId("fqr-issue-provenance")).ToContainTextAsync("Observed by");
                if (await issue.GetByTestId($"fqr-issue-pages-{id}-toggle").CountAsync() > 0)
                {
                    await issue.GetByTestId($"fqr-issue-pages-{id}-toggle").ClickAsync();
                    await Assertions.Expect(issue.GetByTestId("fqr-issue-page-list")).ToBeVisibleAsync();
                }
                return $"{ids.Length} logical issue(s) · opened {id}: «{Flat(await issue.GetByTestId("fqr-issue-provenance").InnerTextAsync())}»";
            });

            await steps.RunAsync("Coverage: the engine matrix of this run", async () =>
            {
                var matrix = await FrontendQualityReviewPage.EngineMatrixAsync(page);
                var rows = await matrix.Locator("tbody tr").CountAsync();
                rows.Should().BeGreaterThan(0);
                return $"{rows} engine row(s)";
            });

            await steps.RunAsync("Evidence: the source findings behind the issues", async () =>
            {
                await FrontendQualityReviewPage.OpenResultTabAsync(page, "evidence");
                var findings = page.GetByTestId("fqr-source-finding");
                (await findings.CountAsync()).Should().BeGreaterThan(0);
                var count = page.GetByTestId("fqr-findings-count");
                var text = await count.CountAsync() > 0 ? Flat(await count.First.TextContentAsync() ?? "") : "";
                return $"{await findings.CountAsync()} source finding row(s) · «{text}»";
            });

            await steps.RunAsync("History: the completed run is stored for this Target Environment", async () =>
            {
                await FrontendQualityReviewPage.OpenResultTabAsync(page, "history");
                await Assertions.Expect(page.GetByTestId("fqr-history-empty")).ToHaveCountAsync(0);
                var rows = page.GetByTestId("fqr-history-list").Locator("tbody tr");
                (await rows.CountAsync()).Should().BeGreaterThan(0);
                return $"{await rows.CountAsync()} run(s) · newest «{Flat(await rows.First.InnerTextAsync())}»";
            });

            await steps.RunAsync("Automated testplans: the case is judged from the latest run and «Record in testplans» records it", async () =>
            {
                await GoAsync(page, "frontend-quality-review?view=testplans");
                await Assertions.Expect(page.GetByTestId("fqt-latest-run")).ToHaveAttributeAsync("data-state", "done", new() { Timeout = 120000 });
                var item = page.Locator($"[data-testid=fqt-case][data-case='{caseId}']");
                await Assertions.Expect(item).ToBeVisibleAsync(new() { Timeout = 120000 });
                verdict = await item.GetAttributeAsync("data-result");
                verdict.Should().BeOneOf(new[] { "passed", "failed" }, "the run checked security headers and accessibility");
                await Assertions.Expect(item).ToHaveAttributeAsync("data-recorded", "none");
                await page.GetByTestId("fqt-record-all").ClickAsync();
                await Assertions.Expect(page.GetByTestId("fqt-notice")).ToContainTextAsync("Recorded", new() { Timeout = 60000 });
                await Assertions.Expect(item).ToHaveAttributeAsync("data-recorded", verdict!, new() { Timeout = 60000 });
                var latest = await LatestAsync(planId, caseId);
                latest.Should().NotBeNull();
                latest!.Value.By.Should().Be("Frontend Quality Review");
                return $"case {verdict} · «{(await page.GetByTestId("fqt-notice").InnerTextAsync()).Trim()}» · stored {latest.Value.Status} by {latest.Value.By}";
            });

            await steps.RunAsync("Testgjennomføring and Testrapport show the case as run by Frontend Quality Review", async () =>
                await PlanExecutionShowsAsync(page, planId, "Frontend Quality Review", caseTitle));

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    /// <summary>The Local HTTPS proxy as BirkNext's backend would answer it: captured calls of an active session and saved calls.</summary>
    private sealed class ProxyStandIn(string profileId, string host, int port = 443)
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow.AddMinutes(-5);
        public List<SavedCall> Saved { get; } = [];
        private bool _session = true;

        private static ObservedBody Body(string text) => new() { Kind = ObservedBodyKind.Json, Text = text, ValuesShown = true };

        private ObservedCall Call(string id, string method, string path, int status, double totalMs, double? waitMs = null) => new()
        {
            Id = id, Method = method, Host = host, Port = port, Path = path, Url = $"{(port == 443 ? "https" : "http")}://{host}{(port is 443 ? "" : $":{port}")}{path}",
            StatusCode = status, ObservedAt = T0, ValuesShown = true, PagePath = "/barn",
            ResponseBody = Body(status < 300 ? "{\"items\":[{\"id\":1}]}" : "{\"error\":\"nope\"}"),
            Timing = new ObservedCallTiming { TotalMs = totalMs, WaitMs = waitMs },
        };

        /// <summary>A 2xx call without security headers, a slow 500 call and a call blocked by a firewall.</summary>
        private List<ObservedCall> Captured =>
        [
            Call("ok1", "GET", "/api/children/1", 200, 120, 80),
            Call("err1", "GET", "/api/report", 500, 2600, 2400),
            Call("blk1", "GET", "/api/blocked", 403, 50, 20) with
            {
                AnsweredBy = new ObservedGatewayAnswer("Blocked", "Corporate firewall", "The firewall answered.", ["Block page"], [], "Ask the network team to open the route."),
            },
        ];

        /// <summary>Saved calls of the performance stand-in target: two GETs it serves and a DELETE that must not become a load step.</summary>
        public void SeedPerformanceSaved()
        {
            _session = false;
            Saved.Add(new SavedCall { Id = "s-items", ProfileId = profileId, Name = "Items list", Call = Call("g", "GET", "/api/items", 200, 25, 20), SavedAt = T0 });
            Saved.Add(new SavedCall { Id = "s-home", ProfileId = profileId, Name = "Stand-in home", Call = Call("h", "GET", "/", 200, 5, 2), SavedAt = T0 });
            Saved.Add(new SavedCall { Id = "s-delete", ProfileId = profileId, Name = "Delete item", Call = Call("d", "DELETE", "/api/items/1", 204, 7, 4), SavedAt = T0 });
        }

        public async Task HandleAsync(IRoute route)
        {
            var request = route.Request;
            var path = new Uri(request.Url).AbsolutePath;
            JsonObject? body = request.PostData is { Length: > 0 } data ? JsonNode.Parse(data) as JsonObject : null;
            object? answer = (request.Method, path) switch
            {
                ("GET", "/api/local-https-proxy/runtime") => _session
                    ? new LocalHttpsProxyStatus { SessionId = "pw-session", ProfileId = profileId, ContextFingerprint = "pw-fp", ShowValues = true, ProxyListening = true }
                    : new LocalHttpsProxyStatus(),
                ("POST", "/api/local-https-proxy/observed-calls/all") => new ObservedCallsSnapshot { SessionActive = _session, ShowValues = true, Calls = _session ? Captured : [] },
                ("POST", "/api/local-https-proxy/observed-calls") => Captured.Where(c => c.Path == body?["path"]?.GetValue<string>()).ToList(),
                ("GET", "/api/local-https-proxy/saved-calls") => Saved,
                ("POST", "/api/local-https-proxy/saved-calls") => Save(body!),
                _ => null,
            };
            if (answer is null) { await route.ContinueAsync(); return; }
            await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(answer, answer.GetType(), Json) });
        }

        private SaveCallsResult Save(JsonObject body)
        {
            var added = new List<SavedCall>();
            foreach (var id in body["callIds"]!.AsArray().Select(n => n!.GetValue<string>()))
                if (Captured.FirstOrDefault(c => c.Id == id) is { } c && Saved.All(s => s.Call.Id != id))
                {
                    var (group, sub) = RealCallGrouping.For(c);
                    var s = new SavedCall { Id = "s-" + id, ProfileId = profileId, Name = $"{c.Method} {c.Path}", Call = c, SavedAt = DateTimeOffset.UtcNow, Group = group, SubGroup = sub };
                    Saved.Add(s);
                    added.Add(s);
                }
            return new SaveCallsResult(added.Count, $"Saved {added.Count} {(added.Count == 1 ? "call" : "calls")}.", added);
        }
    }

    /// <summary>A deployed Blazor WebAssembly site as Dependency Review's capture reads it: the page and its classic boot manifest (synthetic
    /// PersonService web front end, no real hostnames).</summary>
    private sealed class DeployedSiteStandIn : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _stop = new();
        private Task? _loop;
        public string Url { get; }
        public List<string> Requests { get; } = [];

        private const string Page = """<!DOCTYPE html><html><head><base href="/" /><title>PersonService</title></head><body><div id="app"></div></body></html>""";
        private const string Boot = """{"mainAssemblyName":"PersonService.Web","resources":{"assembly":{"PersonService.Web.wasm":"sha256-cGVyc29uc2VydmljZQ==","MudBlazor.wasm":"sha256-bXVkYmxhem9y","System.Text.Json.wasm":"sha256-c3lzdGVtanNvbg=="}}}""";

        public DeployedSiteStandIn()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Url = $"http://localhost:{port}";
            _listener.Prefixes.Add(Url + "/");
        }

        public void Start()
        {
            _listener.Start();
            _loop = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    HttpListenerContext context;
                    try { context = await _listener.GetContextAsync(); }
                    catch (Exception) when (_stop.IsCancellationRequested) { return; }
                    catch (HttpListenerException) { return; }
                    catch (ObjectDisposedException) { return; }
                    var path = context.Request.Url!.AbsolutePath;
                    lock (Requests) Requests.Add($"{context.Request.HttpMethod} {path}");
                    var (status, type, body) = path switch
                    {
                        "/" or "/index.html" => (200, "text/html", Page),
                        "/_framework/blazor.boot.json" => (200, "application/json", Boot),
                        _ => (404, "text/plain", "not found"),
                    };
                    var bytes = Encoding.UTF8.GetBytes(body);
                    context.Response.StatusCode = status;
                    context.Response.ContentType = type;
                    context.Response.ContentLength64 = bytes.Length;
                    try { await context.Response.OutputStream.WriteAsync(bytes); context.Response.Close(); } catch (HttpListenerException) { }
                }
            });
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch (ObjectDisposedException) { }
            if (_loop is not null) try { await _loop; } catch (Exception) { }
        }
    }
}
