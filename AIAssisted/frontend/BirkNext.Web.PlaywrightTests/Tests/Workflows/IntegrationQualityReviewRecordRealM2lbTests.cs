using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12 (final hardening, IQR positive and negative registration on REAL M2LB data): the seeded testplan «Skolenærvær – API-kall ende til
/// ende» names «Periodelås» in «Sjekk i Integration review» (SN-API-08). On a LOCAL Target Environment the tester locks a test period against a
/// stand-in of local SkoleService's <c>POST /api/skole/v1/local/periods/{period}/lock-now</c> (loopback only, an approved local stand-in; nothing
/// external), then registers the run in the testplans:
/// a dry run is never registrable (disabled, says why); the real lock run is registered once as Bestått by «Integration Quality Review» in the
/// plan's current round; a second registration (also after a reload) writes nothing new and says so; a lock against an address where nothing
/// answers is a failed run (Feilet), never a pass; the Testrapport names the tool and does not claim a QA execution.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class IntegrationQualityReviewRecordRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string ProfileId = "pw-iqr-record-local";
    private const string PlanName = "Skolenærvær – API-kall ende til ende";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-iqr-record-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly HttpListener _listener = new();
    private readonly List<string> _ledger = [];
    private int _port;
    private int _locks;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
        using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); _port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop(); }
        _listener.Prefixes.Add($"http://localhost:{_port}/");
        _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _listener.Start();
        _ = Task.Run(ServeAsync);
    }

    public async Task DisposeAsync()
    {
        try { _listener.Stop(); _listener.Close(); } catch (ObjectDisposedException) { }
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    /// <summary>Local SkoleService's lock-now: the first lock of a period answers 200 with effectiveLockAt, a second 409 LOCK_ALREADY_RUN.</summary>
    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch (Exception) { return; }
            var path = ctx.Request.Url!.AbsolutePath;
            lock (_ledger) _ledger.Add($"{ctx.Request.HttpMethod} {path} auth={(ctx.Request.Headers["Authorization"] is { Length: > 0 } ? "Bearer" : "none")}");
            string body; int status;
            if (ctx.Request.HttpMethod == "POST" && path.StartsWith("/api/skole/v1/local/periods/", StringComparison.Ordinal) && path.EndsWith("/lock-now", StringComparison.Ordinal))
                (status, body) = Interlocked.Increment(ref _locks) == 1
                    ? (200, $$"""{"effectiveLockAt":"{{DateTimeOffset.UtcNow:O}}"}""")
                    : (409, """{"code":"LOCK_ALREADY_RUN"}""");
            else (status, body) = (404, "{}");
            var bytes = Encoding.UTF8.GetBytes(body);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }
    }

    private static Dictionary<string, string> Headers => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    /// <summary>Every event recorded by Integration Quality Review on the plan (all occurrences, the plan's current round): (case, status, comment).</summary>
    private async Task<List<(string Case, string Status, string Comment, string? Origin)>> IqrEventsAsync(string planId)
    {
        var response = await _fixture.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/test-plan-suggestions/drafts/{planId}/execution", new() { Headers = Headers });
        response.Ok.Should().BeTrue();
        var json = JsonNode.Parse(await response.TextAsync())!;
        var list = new List<(string, string, string, string?)>();
        foreach (var o in json["occurrences"]?.AsArray() ?? new JsonArray())
            foreach (var e in o?["history"]?.AsArray() ?? new JsonArray())
                if (e?["by"]?.ToString() == "Integration Quality Review")
                    list.Add((e["caseId"]?.ToString() ?? "", e["status"]?.ToString() ?? "", e["comment"]?.ToString() ?? "", e["origin"]?.ToString()));
        return list;
    }

    private static bool IsPassed(string s) => s is "Passed" or "1";
    private static bool IsFailed(string s) => s is "Failed" or "2";

    private async Task OpenPackAsync(IPage page, string? tab = null)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/integration-quality-review?view=skolenaervaer{(tab is null ? "" : "&tab=" + tab)}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("iqr-view-skolenaervaer")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
    }

    private async Task LockAsync(IPage page, string url, string period)
    {
        await OpenPackAsync(page);
        await Assertions.Expect(page.GetByTestId("snt-period-lock")).ToBeVisibleAsync(new() { Timeout = 120000 });
        await page.GetByTestId("snt-lock-url").FillAsync(url);
        await page.GetByTestId("snt-lock-period").FillAsync(period);
        var before = await page.GetByTestId("snt-lock-entry").CountAsync();
        await page.GetByTestId("snt-lock-run").ClickAsync();
        await Assertions.Expect(page.GetByTestId("snt-lock-entry")).Not.ToHaveCountAsync(before, new() { Timeout = 120000 });
    }

    /// <summary>The History tab's row for the newest run of <paramref name="kind"/>.</summary>
    private static async Task<ILocator> HistoryRowAsync(IPage page, string kind)
    {
        await Assertions.Expect(page.GetByTestId("snt-history")).ToBeVisibleAsync(new() { Timeout = 120000 });
        var row = page.Locator($"[data-testid=snt-history-row][data-kind='{kind}']").First;
        await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 120000 });
        return row;
    }

    [BrowserFact(RealM2lbImport.ArchiveVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_real_period_lock_against_a_local_stand_in_is_registered_once_a_dry_run_never_and_an_unreachable_target_fails()
    {
        Directory.CreateDirectory(Shots);
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-iqr-record')) {
              sessionStorage.setItem('pw-iqr-record', '1');
              localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ProfileId}}', profiles: [{ id: '{{ProfileId}}',
                name: 'PW lokal M2LB (stand-in)', environmentType: 'Local', targetUrl: 'http://localhost:{{_port}}/',
                authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            }
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            // 1. Real M2LB (+ components) through Project Sources.
            var states = await RealM2lbImport.ImportAsync(page, _folder);
            output.WriteLine("[1] import: " + string.Join(" | ", states));
            var planId = await RealM2lbImport.TechnicalPlanIdAsync(page, PlanName);
            (await IqrEventsAsync(planId)).Should().BeEmpty("nothing is recorded by Integration Quality Review before a run");
            output.WriteLine($"[2] plan «{PlanName}» = {planId}");

            // 3. Dry run: stored, never registrable as a test result.
            await OpenPackAsync(page);
            await page.GetByTestId("snt-run-all").ClickAsync();
            await Assertions.Expect(page.GetByTestId("snt-dry-run")).ToBeVisibleAsync(new() { Timeout = 240000 });
            var dryRecord = page.GetByTestId("snt-dry-run").GetByTestId("snt-record");
            await Assertions.Expect(dryRecord).ToBeDisabledAsync(new() { Timeout = 30000 });
            (await dryRecord.GetAttributeAsync("title") ?? "").Should().Contain("tørrkjøring");
            output.WriteLine($"[3] dry run «{(await page.GetByTestId("snt-dry-run").Locator("p").First.InnerTextAsync()).Trim()}»; record disabled: «{await dryRecord.GetAttributeAsync("title")}»");

            // 4. Real lock against the local stand-in: Låst.
            await LockAsync(page, $"http://localhost:{_port}", "2026-11");
            await Assertions.Expect(page.GetByTestId("snt-lock-entry").First).ToHaveAttributeAsync("data-outcome", "Locked", new() { Timeout = 60000 });
            lock (_ledger) _ledger.Should().Contain(l => l.StartsWith("POST /api/skole/v1/local/periods/2026-11/lock-now", StringComparison.Ordinal), "BirkNext sent the lock to the stand-in");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "iqr-rec-4-locked.png"), FullPage = true });
            output.WriteLine($"[4] lock: {await page.GetByTestId("snt-lock-entry").First.InnerTextAsync()} | stand-in: {string.Join(", ", _ledger)}");

            // 5. History → «Registrer i testplaner» on the lock run: recorded once, Bestått, by Integration Quality Review, in the current round.
            await OpenPackAsync(page, "history");
            var row = await HistoryRowAsync(page, "Periodelås");
            var record = row.GetByTestId("snt-record");
            await Assertions.Expect(record).ToBeEnabledAsync(new() { Timeout = 60000 });
            await record.ClickAsync();
            var notice = page.GetByTestId("snt-record-notice");
            await Assertions.Expect(notice).ToBeVisibleAsync(new() { Timeout = 60000 });
            var noticeText = (await notice.InnerTextAsync()).Trim();
            noticeText.Should().Contain("Registrert 1", "one case names «Periodelås»");
            await Assertions.Expect(record).ToBeDisabledAsync(new() { Timeout = 30000 });
            (await record.GetAttributeAsync("title") ?? "").Should().StartWith("Allerede registrert");
            var events = await IqrEventsAsync(planId);
            events.Should().ContainSingle("one registration of one run writes one result").Which.Status.Should().Match(s => IsPassed(s), "Låst = Bestått");
            events[0].Origin.Should().Be("Tool", "a result written by the tool, not a manual entry");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "iqr-rec-5-recorded.png"), FullPage = true });
            output.WriteLine($"[5] notice «{noticeText}» | events: {string.Join(", ", events.Select(e => $"{e.Case}={e.Status}"))}");

            // 6. After a reload the button state comes from the server (2026-12-13, TEST-REPORT open observation: it was offered again and the
            //    server then answered «allerede registrert»): still disabled «Allerede registrert», and still one result.
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            row = await HistoryRowAsync(page, "Periodelås");
            record = row.GetByTestId("snt-record");
            await Assertions.Expect(record).ToBeDisabledAsync(new() { Timeout = 60000 });
            (await record.GetAttributeAsync("title") ?? "").Should().StartWith("Allerede registrert", "restored from the server after the reload");
            (await IqrEventsAsync(planId)).Should().HaveCount(1, "the same run is never registered twice");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "iqr-rec-6-after-reload.png"), FullPage = true });
            output.WriteLine($"[6] after reload: button disabled, title «{await record.GetAttributeAsync("title")}» | events still 1");

            // 7. A lock against an address where nothing answers: Feilet, never Bestått; registered as Feilet.
            int dead;
            using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); dead = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop(); }
            await LockAsync(page, $"http://localhost:{dead}", "2026-10");
            await Assertions.Expect(page.GetByTestId("snt-lock-entry").First).ToHaveAttributeAsync("data-outcome", "Failed", new() { Timeout = 60000 });
            await OpenPackAsync(page, "history");
            row = await HistoryRowAsync(page, "Periodelås");
            (await row.InnerTextAsync()).Should().Contain("2026-10");
            await row.GetByTestId("snt-record").ClickAsync();
            await Assertions.Expect(page.GetByTestId("snt-record-notice")).ToContainTextAsync("Registrert 1", new() { Timeout = 60000 });
            events = await IqrEventsAsync(planId);
            events.Should().HaveCount(2);
            IsFailed(events.OrderBy(e => e.Comment).Select(e => e.Status).FirstOrDefault(IsFailed) ?? "").Should().BeTrue("a lock nobody answered is a failed run, never a pass");
            output.WriteLine($"[7] unreachable lock: {await page.GetByTestId("snt-record-notice").InnerTextAsync()} | events: {string.Join(", ", events.Select(e => $"{e.Case}={e.Status}"))}");

            // 8. Testrapport: the tool's results, named as such; no claim of an execution in QA.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan-execution?plan={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mtx-report-link").ClickAsync(new() { Timeout = 240000 });
            var report = page.GetByTestId("mtr-body");
            await Assertions.Expect(report).ToContainTextAsync("Integration Quality Review", new() { Timeout = 240000 });
            var reportText = await report.InnerTextAsync();
            reportText.Should().Contain("kjørt av Integration Quality Review").And.NotContain("kjørt i QA");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "iqr-rec-8-report.png"), FullPage = true });
            output.WriteLine("[8] report: " + string.Join(" ", reportText.Split('\n').Where(l => l.Contains("Miljø") || l.Contains("Integration Quality Review")).Take(6)));

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "iqr-rec-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally { await page.CloseAsync(); }
    }
}
