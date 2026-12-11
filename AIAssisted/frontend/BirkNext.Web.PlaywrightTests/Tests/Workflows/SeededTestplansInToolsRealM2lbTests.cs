using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 (journey B): on the REAL M2LB import (M2LB + M2LB.Common), the seeded testplans that come with the import are each taken to their
/// own tool page, run or evaluated where that is possible locally (no real sign-in, nothing bypassed: a case that needs a QA sign-in must be held
/// with its reason), recorded back on the testplan where the tool records, and the plan's Testgjennomføring / Testrapport show the result.
/// One import, then one step per tool. Every step is asserted; a failing step is collected (with its screenshot) so one run shows every tool,
/// and the test fails at the end when any step failed. A step log (JSON) is written next to the screenshots.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class SeededTestplansInToolsRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string ProfileId = "pw-seeded-tools-qa";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-seeded-tools-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<StepResult> _steps = [];

    private sealed record StepResult(string Step, string Url, string Asserted, string Observed, string Screenshot, bool Passed, string? Error);

    private sealed record PlanRow(string Id, string Name, bool Seeded, bool Permanent, string[] Badges, string? Tools, RunLink[] Runs, string Facts);

    private sealed record RunLink(string Tool, string Href, string Label);

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static Dictionary<string, string> Headers => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var options = new APIRequestContextOptions { Headers = Headers, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await _fixture.Context.APIRequest.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text) ?? new JsonObject();
    }

    /// <summary>Every case's latest recorded result in the plan's Testgjennomføring: (case, by, status).</summary>
    private async Task<List<(string Case, string By, string Status)>> RecordedAsync(string planId)
    {
        var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
        var list = new List<(string, string, string)>();
        foreach (var o in execution["occurrences"]?.AsArray() ?? new JsonArray())
            foreach (var c in o?["cases"]?.AsArray() ?? new JsonArray())
                if (c?["latest"] is JsonObject latest)
                    list.Add((c["caseId"]?.ToString() ?? "?", latest["by"]?.ToString() ?? "", (latest["status"] ?? latest["result"] ?? latest["outcome"])?.ToString() ?? ""));
        return list;
    }

    private async Task StepAsync(IPage page, string name, string asserted, Func<Task<string>> body)
    {
        var shot = "b-" + Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-') + ".png";
        string observed = "";
        string? error = null;
        try { observed = await body(); }
        catch (Exception ex) { error = string.Join(" ", ex.Message.Split('\n').Take(6)).Trim(); }
        try { await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, shot), FullPage = true }); } catch (PlaywrightException) { shot = "(no screenshot)"; }
        var result = new StepResult(name, page.Url, asserted, observed, shot, error is null, error);
        _steps.Add(result);
        output.WriteLine($"== {(result.Passed ? "PASS" : "FAIL")} {name} @ {page.Url}\n   asserted: {asserted}\n   observed: {observed}{(error is null ? "" : "\n   error: " + error)}\n   shot: {shot}");
    }

    private static Task WaitAnyAsync(IPage page, string selector, int timeout = 240000) => page.Locator(selector).First.WaitForAsync(new() { Timeout = timeout });

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Seeded_testplans_of_the_real_M2LB_import_run_in_their_tools_record_back_and_show_in_the_reports()
    {
        var archive = Environment.GetEnvironmentVariable(RealM2lbManualTestingTests.ArchiveVariable)!;
        var components = Environment.GetEnvironmentVariable(RealM2lbProjectSourcesTests.ComponentsVariable)!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        File.Exists(archive).Should().BeTrue();
        components.Should().OnlyContain(c => File.Exists(c));
        Directory.CreateDirectory(_folder);
        Directory.CreateDirectory(Shots);
        File.Copy(archive, Path.Combine(_folder, "M2LB.zip"));
        var componentNames = new List<string>();
        foreach (var c in components)
        {
            var name = Regex.Replace(Path.GetFileNameWithoutExtension(c), @"\s*\(\d+\)$", "");
            componentNames.Add(name);
            File.Copy(c, Path.Combine(_folder, name + ".zip"));
        }

        // A QA stand-in Target Environment without sign-in (the host does not resolve): nothing can reach a real system, and a case that needs a
        // QA sign-in has none — it must be held with its reason. Set once per tab, so the tools' own changes are kept.
        await _fixture.Context.AddInitScriptAsync($$"""
            if (!sessionStorage.getItem('pw-seeded-tools')) {
              sessionStorage.setItem('pw-seeded-tools', '1');
              localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ProfileId}}', profiles: [{ id: '{{ProfileId}}',
                name: 'PW QA stand-in', environmentType: 'QA', targetUrl: 'https://m2lbqa.example.invalid/',
                authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            }
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var started = DateTimeOffset.Now;
        try
        {
            // 1. Import M2LB + its components from a local folder (as RealM2lbProjectSourcesTests).
            var definition = new
            {
                project = new
                {
                    key = "m2lb", projectName = "M2LB", folder = _folder,
                    sources = new object[] { new { name = "M2LB", kind = "Project", zipFile = "M2LB.zip", roles = new[] { "PrimaryApplicationSource" }, specFormat = "SpecKit" } }
                        .Concat(componentNames.Select(n => (object)new { name = n, kind = "Component", zipFile = n + ".zip", roles = new[] { "SupportingSource" }, specFormat = "SpecKit" })).ToArray(),
                },
            };
            var saved = await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/project-sources/m2lb", new()
            {
                DataString = JsonSerializer.Serialize(definition), Headers = new Dictionary<string, string> { ["Content-Type"] = "application/json", ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" },
            });
            saved.Ok.Should().BeTrue(await saved.TextAsync());
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("pi-header-folder").ClickAsync();
            await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
            if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync("m2lb");
            // The runner's real-m2lb class runs first in the same database: M2LB may already be imported, and then it is not preselected — choose it.
            var m2lbChip = page.Locator("[data-testid=psi-chip][data-file='M2LB.zip']");
            await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
            await page.WaitForTimeoutAsync(1000);
            if (await m2lbChip.GetAttributeAsync("aria-pressed") != "true") await m2lbChip.ClickAsync();
            await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 30000 });
            await page.Locator("[data-testid=psi-tabs] [data-key=Component]").ClickAsync();
            foreach (var n in componentNames)
            {
                var chip = page.Locator($"[data-testid=psi-chip][data-file='{n}.zip']");
                await Assertions.Expect(chip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
                if (await chip.GetAttributeAsync("aria-pressed") != "true") await chip.ClickAsync();
            }
            await page.GetByTestId("psi-import").ClickAsync();
            await Assertions.Expect(page.GetByTestId("psi-done")).ToBeVisibleAsync(new() { Timeout = 1200000 });
            var states = await page.GetByTestId("psi-queue-item").EvaluateAllAsync<string[]>("is => is.map(i => i.dataset.file + '=' + i.dataset.state)");
            states.Should().OnlyContain(s => s.EndsWith("=Imported") || s.EndsWith("=AlreadyImported"));
            await page.GetByTestId("psi-close").ClickAsync();
            await Assertions.Expect(page.GetByTestId("pi-current-application")).ToContainTextAsync("M2LB", new() { Timeout = 120000 });
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "b-1-import.png"), FullPage = true });
            _steps.Add(new("1 Import M2LB + components", page.Url, "every queue item Imported/AlreadyImported; current application M2LB", string.Join(" | ", states) + $" ({(DateTimeOffset.Now - started).TotalMinutes:0.0} min)", "b-1-import.png", true, null));
            output.WriteLine("== PASS import: " + string.Join(" | ", states));

            // 2. Technical Testing → Testplaner: every plan, its seeded/protected badge, its tool badges and its tool links.
            var plans = new List<PlanRow>();
            await StepAsync(page, "2 Technical Testing Testplaner - seeded plans and tool badges",
                "the list loads; at least one seeded («Fra BirkNext») plan; the pipeline plan carries «Sjekkes av Pipeline Review»; the M2LB.Common Renovate plan links to Dependency Review", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("mt-plan").First).ToBeVisibleAsync(new() { Timeout = 300000 });
                // The import leaves Manual Testing selected; the tools (Verktøy) belong to the Technical Testing workspace.
                await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
                await Assertions.Expect(page.Locator("a[href$='pipeline-review']").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                // Switching the workspace opens its overview (/technical-testing): back to Testplaner.
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("mt-plan").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                for (var i = 0; i < 20 && await page.GetByTestId("mt-plans-more").CountAsync() > 0 && await page.GetByTestId("mt-plans-more").IsEnabledAsync(); i++)
                {
                    await page.GetByTestId("mt-plans-more").ClickAsync();
                    await page.WaitForTimeoutAsync(400);
                }
                var json = await page.EvaluateAsync<JsonElement>("""
                    () => [...document.querySelectorAll('[data-testid=mt-plan]')].map(r => ({
                      id: r.dataset.plan, name: (r.querySelector('.msb-plan-name')?.textContent || '').trim(),
                      seeded: !!r.querySelector('[data-testid=mt-plan-seeded]'), permanent: !!r.querySelector('[data-testid=mt-plan-permanent]'),
                      badges: [...r.querySelectorAll('[data-testid=mt-plan-seeded],[data-testid=mt-plan-permanent],[data-testid=mt-plan-automated],[data-testid=mt-plan-api-review],[data-testid=mt-plan-pipeline-review],[data-testid=mt-plan-integration-review]')]
                        .map(b => b.dataset.testid.replace('mt-plan-', '') + '=' + b.textContent.trim()),
                      tools: r.querySelector('[data-testid=mt-plan-automated]')?.dataset.tools || null,
                      runs: [...r.querySelectorAll('[data-testid=mt-plan-run-automated]')].map(a => ({ tool: a.dataset.tool, href: a.getAttribute('href'), label: a.textContent.trim() })),
                      facts: (r.querySelector('[data-testid=mt-plan-facts]')?.textContent || '').trim() }))
                    """);
                foreach (var r in json.EnumerateArray())
                    plans.Add(new PlanRow(r.GetProperty("id").GetString()!, r.GetProperty("name").GetString()!, r.GetProperty("seeded").GetBoolean(), r.GetProperty("permanent").GetBoolean(),
                        [.. r.GetProperty("badges").EnumerateArray().Select(b => b.GetString()!)], r.GetProperty("tools").ValueKind == JsonValueKind.String ? r.GetProperty("tools").GetString() : null,
                        [.. r.GetProperty("runs").EnumerateArray().Select(a => new RunLink(a.GetProperty("tool").GetString()!, a.GetProperty("href").GetString()!, a.GetProperty("label").GetString()!))],
                        r.GetProperty("facts").GetString()!));
                foreach (var p in plans)
                    output.WriteLine($"PLAN {p.Name} [{p.Id}] seeded={p.Seeded} protected={p.Permanent} badges=[{string.Join("; ", p.Badges)}] tools={p.Tools} runs=[{string.Join("; ", p.Runs.Select(r => $"{r.Label} -> {r.Href}"))}] facts={p.Facts}");
                plans.Should().Contain(p => p.Seeded || p.Permanent, "the M2LB import brings seeded testplans");
                plans.Should().Contain(p => p.Badges.Any(b => b.StartsWith("pipeline-review=Sjekkes av Pipeline Review")), "the seeded pipeline security plan is checked by Pipeline Review");
                plans.Should().Contain(p => p.Runs.Any(r => r.Tool == "Dependency Review"), "M2LB.Common's seeded Renovate plan is run in Dependency Review");
                return $"{plans.Count} plans: " + string.Join(" || ", plans.Select(p => $"{p.Name} ({(p.Permanent ? "protected " : "")}{(p.Seeded ? "seeded " : "")}{string.Join(", ", p.Badges.Where(b => !b.StartsWith("seeded") && !b.StartsWith("permanent")))}{(p.Runs.Length > 0 ? "; links: " + string.Join(", ", p.Runs.Select(r => r.Tool)) : "")})"));
            });
            plans.Should().NotBeEmpty("without the plan list no tool step can run");
            var toolPlans = new Dictionary<string, List<string>>(); // tool -> plan ids that recorded results (for the report step)

            // 3a. Pipeline Review: Security, then Testplans → «Record in testplans»; the plan's Testgjennomføring has results by «Pipeline Review».
            foreach (var p in plans.Where(p => p.Badges.Any(b => b.StartsWith("pipeline-review="))))
            {
                await StepAsync(page, $"3a Pipeline Review record - {p.Name}",
                    "pr-security loads; the plan is listed in Testplans with its cases; «Record in testplans» answers with a notice; the plan's execution has latest results by «Pipeline Review»", async () =>
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/pipeline-review?view=security", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.GetByTestId("pr-security")).ToBeVisibleAsync(new() { Timeout = 300000 });
                    var checks = await page.Locator("[data-testid=pr-security-check]").EvaluateAllAsync<string[]>("cs => cs.map(c => c.dataset.check + '=' + c.dataset.result)");
                    await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "b-3a-pipeline-security.png"), FullPage = true });
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/pipeline-review?view=testplans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    var plan = page.Locator("[data-testid=prt-plan]", new() { HasText = p.Name }).First;
                    await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
                    var before = await plan.Locator("[data-testid=prt-case]").EvaluateAllAsync<string[]>("cs => cs.map(c => (c.textContent.match(/SEC-\\d+/)||[''])[0] + ':now=' + c.dataset.now + ',recorded=' + c.dataset.recorded)");
                    await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "b-3a-pipeline-testplans-before.png"), FullPage = true });
                    var record = page.GetByTestId("prt-record");
                    (await record.IsEnabledAsync()).Should().BeTrue($"there are evaluated cases to record (title: {await record.GetAttributeAsync("title")})");
                    await record.ClickAsync();
                    await Assertions.Expect(page.GetByTestId("prt-notice")).ToContainTextAsync(new Regex("Recorded|already recorded"), new() { Timeout = 60000 });
                    var notice = await page.GetByTestId("prt-notice").InnerTextAsync();
                    var after = await plan.Locator("[data-testid=prt-case]").EvaluateAllAsync<string[]>("cs => cs.map(c => (c.textContent.match(/SEC-\\d+/)||[''])[0] + ':now=' + c.dataset.now + ',recorded=' + c.dataset.recorded)");
                    var recorded = await RecordedAsync(p.Id);
                    var byTool = recorded.Where(r => r.By == "Pipeline Review").ToList();
                    byTool.Should().NotBeEmpty("«Record in testplans» writes the results on the plan by Pipeline Review");
                    toolPlans.TryAdd("Pipeline Review", []); toolPlans["Pipeline Review"].Add(p.Id);
                    return $"security checks: {string.Join(", ", checks)} | before: {string.Join(", ", before)} | notice: «{notice.Trim()}» | after: {string.Join(", ", after)} | execution by Pipeline Review: {string.Join(", ", byTool.Select(r => $"{r.Case}={r.Status}"))}";
                });
            }

            // 3b. Dependency Review: the plan's «Kjør i Dependency Review» → Automation; the files answer some cases, the rest stay open.
            foreach (var p in plans.Where(p => p.Runs.Any(r => r.Tool == "Dependency Review")))
            {
                var href = p.Runs.First(r => r.Tool == "Dependency Review").Href;
                await StepAsync(page, $"3b Dependency Review automation - {p.Name}",
                    "the link opens Dependency Review ?section=automation; after one review the Automation section lists answered REN cases (rc-case) and the not-answered ones", async () =>
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}{href}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await page.WaitForURLAsync(new Regex("dependency-review.*section=automation"), new() { Timeout = 60000 });
                    await WaitAnyAsync(page, "[data-testid=dr-landing-run], [data-testid=dr-automation]");
                    if (await page.GetByTestId("dr-landing-run").CountAsync() > 0 && await page.GetByTestId("dr-landing-run").IsVisibleAsync()) await page.GetByTestId("dr-landing-run").ClickAsync();
                    // The link asks for Automation: the page must land there (a stored review is shown at once when one exists).
                    await WaitAnyAsync(page, "[data-testid=dr-section][aria-current=true]", 300000);
                    var landed = await page.Locator("[data-testid=dr-section][aria-current=true]").First.GetAttributeAsync("data-section");
                    if (landed != "automation") await page.Locator("[data-testid=dr-section][data-section=automation]").ClickAsync();
                    var automation = page.GetByTestId("dr-automation");
                    await Assertions.Expect(automation).ToBeVisibleAsync(new() { Timeout = 300000 });
                    await Assertions.Expect(automation.GetByTestId("rc-case").First).ToBeVisibleAsync(new() { Timeout = 60000 });
                    var answered = await automation.GetByTestId("rc-case").EvaluateAllAsync<string[]>("cs => cs.map(c => c.dataset.case + ': ' + (c.querySelector('.rc-case-answer')?.textContent || '').trim().slice(0, 90))");
                    var open = await automation.GetByTestId("dr-automation-open-case").CountAsync();
                    var recorded = await RecordedAsync(p.Id);
                    var observedDr = $"landed on section «{landed}»; answered from files: {answered.Length} [{string.Join(" | ", answered)}]; not answered by files: {open}; execution latest results on the plan: {recorded.Count} (by: {string.Join(", ", recorded.Select(r => r.By).Distinct())}) — Dependency Review shows evidence, it writes no result";
                    answered.Should().NotBeEmpty($"the files answer some cases ({observedDr})");
                    landed.Should().Be("automation", $"«Kjør i Dependency Review» links ?section=automation ({observedDr})");
                    return observedDr;
                });
            }

            // 3c. API Quality Review → Automated testplans: each plan's «Kjør automatisk i API Quality Review» (incl. Kode 6/7). No real sign-in: a
            // case that needs one is held — its Run is disabled with the reason.
            foreach (var p in plans.Where(p => p.Runs.Any(r => r.Href.Contains("api-quality-review"))))
            {
                var href = p.Runs.First(r => r.Href.Contains("api-quality-review")).Href;
                await StepAsync(page, $"3c AQR automated testplan - {p.Name}",
                    "the link opens AQR Automated testplans with the plan selected; the automatic run says what it did or why it waits; every case whose «Runs as» is not ready has Run disabled with a reason (held, not run)", async () =>
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}{href}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    var plan = page.Locator("[data-testid=atp-plan]", new() { HasText = p.Name }).First;
                    await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
                    await WaitAnyAsync(page, "[data-testid=atp-autorun-done], [data-testid=atp-autorun-waiting]", 240000);
                    var autorun = await page.Locator("[data-testid=atp-autorun-done], [data-testid=atp-autorun-waiting]").First.InnerTextAsync();
                    await page.WaitForTimeoutAsync(1500);
                    var cases = await page.Locator("[data-testid=atp-case][data-case]").EvaluateAllAsync<JsonElement>("""
                        cs => cs.map(c => { const run = c.querySelector('[data-testid=atp-run]'); const as = c.querySelector('[data-testid=atp-case-run-as]');
                          return { id: c.dataset.case, ready: as ? as.dataset.ready : null, runAs: as ? as.textContent.trim().slice(0, 80) : null,
                            disabled: run ? run.disabled : null, title: run ? (run.getAttribute('title') || '') : null,
                            result: ((c.querySelector('[data-testid=atp-case-result]') || c.querySelector('[data-testid=atp-case-recorded]'))?.textContent || '').trim().slice(0, 80) }; })
                        """);
                    var lines = new List<string>();
                    var held = 0;
                    foreach (var c in cases.EnumerateArray())
                    {
                        var ready = c.GetProperty("ready").ValueKind == JsonValueKind.String ? c.GetProperty("ready").GetString() : null;
                        var disabled = c.GetProperty("disabled").ValueKind == JsonValueKind.True;
                        var title = c.GetProperty("title").ValueKind == JsonValueKind.String ? c.GetProperty("title").GetString() : null;
                        lines.Add($"{c.GetProperty("id").GetString()} ready={ready ?? "-"} run={(c.GetProperty("disabled").ValueKind == JsonValueKind.Null ? "none" : disabled ? "disabled" : "enabled")} title=«{title}» result=«{c.GetProperty("result").GetString()}»");
                        if (ready == "false")
                        {
                            held++;
                            disabled.Should().BeTrue($"case {c.GetProperty("id").GetString()} needs a sign-in that is not there: it must be held, not run");
                            title.Should().NotBeNullOrWhiteSpace("a held case says why");
                        }
                    }
                    var recorded = await RecordedAsync(p.Id);
                    var byTool = recorded.Where(r => r.By == "API Quality Review").ToList();
                    if (byTool.Count > 0) { toolPlans.TryAdd("API Quality Review", []); toolPlans["API Quality Review"].Add(p.Id); }
                    return $"autorun: «{autorun.Trim()}» | cases ({cases.GetArrayLength()}, held {held}): {string.Join(" | ", lines)} | execution by API Quality Review: {string.Join(", ", byTool.Select(r => $"{r.Case}={r.Status}"))}";
                });
            }

            // 3d. AQR → «Testplans checked by API review»: the plans with that badge are listed; without a stored review run nothing is recorded.
            var apiChecked = plans.Where(p => p.Badges.Any(b => b.StartsWith("api-review="))).ToList();
            if (apiChecked.Count > 0)
                await StepAsync(page, "3d AQR Testplans checked by API review",
                    "every plan with «Sjekkes av API review» is listed with its cases; each case shows its recorded state (none until a review run — a real run needs a QA sign-in, not done here)", async () =>
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review?view=api-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.GetByTestId("aqr-review-checked")).ToBeVisibleAsync(new() { Timeout = 240000 });
                    var parts = new List<string>();
                    foreach (var p in apiChecked)
                    {
                        var plan = page.Locator("[data-testid=arc-plan]", new() { HasText = p.Name }).First;
                        await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 120000 });
                        var cases = await plan.Locator("[data-testid=arc-case]").EvaluateAllAsync<string[]>("cs => cs.map(c => c.dataset.case + '=' + c.dataset.recorded + ' [' + (c.querySelector('[data-testid=arc-case-checks]')?.textContent || '').trim().slice(0, 80) + ']')");
                        cases.Should().NotBeEmpty();
                        parts.Add($"{p.Name}: {string.Join(" | ", cases)}");
                    }
                    var run = await page.Locator("[data-testid=arc-run], [data-testid=arc-none]").AllInnerTextsAsync();
                    return string.Join(" || ", parts) + $" | run line: «{string.Join(" ", run).Trim()}»";
                });

            // 3e. Integration Quality Review → Skolenærvær: «Kjør alle tester» (dry run, nothing sent to TT02), then «Registrer i testplaner».
            var iqrPlans = plans.Where(p => p.Badges.Any(b => b.StartsWith("integration-review="))).ToList();
            if (iqrPlans.Count > 0)
                await StepAsync(page, "3e IQR Skolenaervaer dry run and record",
                    "IQR Skolenærvær opens for the QA stand-in; «Kjør alle tester» stores a dry run; «Registrer i testplaner» records (or is disabled with its reason); plans with «Sjekkes av Integration review» get results by «Integration Quality Review» when recorded", async () =>
                {
                    await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/integration-quality-review?view=skolenaervaer", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.GetByTestId("snt-quickrun")).ToBeVisibleAsync(new() { Timeout = 240000 });
                    await page.GetByTestId("snt-run-all").ClickAsync();
                    var dry = page.GetByTestId("snt-dry-run");
                    await Assertions.Expect(dry).ToBeVisibleAsync(new() { Timeout = 240000 });
                    var summary = (await dry.Locator("p").First.InnerTextAsync()).Trim();
                    var scenarios = await dry.GetByTestId("snt-dry-run-scenario").EvaluateAllAsync<string[]>("ss => ss.map(s => s.dataset.ready + ': ' + s.textContent.trim().slice(0, 100))");
                    var record = dry.GetByTestId("snt-record");
                    await Assertions.Expect(record).ToBeVisibleAsync(new() { Timeout = 60000 });
                    var title = await record.GetAttributeAsync("title");
                    string recordOutcome;
                    if (await record.IsEnabledAsync())
                    {
                        await record.ClickAsync();
                        // Done when the record notice is there (it lives in Historikk) or the button says it is already recorded.
                        await page.WaitForFunctionAsync("() => !!document.querySelector('[data-testid=snt-record-notice]') || ((document.querySelector('[data-testid=snt-dry-run] [data-testid=snt-record]')?.getAttribute('title') || '').startsWith('Allerede'))", null, new() { Timeout = 60000 });
                        var recordNotice = await page.GetByTestId("snt-record-notice").CountAsync() > 0 ? (await page.GetByTestId("snt-record-notice").First.TextContentAsync() ?? "").Trim() : "(no notice)";
                        recordOutcome = $"clicked; notice «{recordNotice}»; button now «{await record.GetAttributeAsync("title")}»";
                        var byPlan = new List<string>();
                        foreach (var p in iqrPlans)
                        {
                            var byTool = (await RecordedAsync(p.Id)).Where(r => r.By == "Integration Quality Review").ToList();
                            byPlan.Add($"{p.Name}: {string.Join(", ", byTool.Select(r => $"{r.Case}={r.Status}"))}");
                            if (byTool.Count > 0) { toolPlans.TryAdd("Integration Quality Review", []); toolPlans["Integration Quality Review"].Add(p.Id); }
                        }
                        recordOutcome += " | execution: " + string.Join(" || ", byPlan);
                        toolPlans.ContainsKey("Integration Quality Review").Should().BeTrue($"a recorded dry run writes results by Integration Quality Review on the cases that name it (dry run «{summary}»; {recordOutcome})");
                    }
                    else
                    {
                        title.Should().NotBeNullOrWhiteSpace("a disabled «Registrer i testplaner» says why");
                        recordOutcome = $"disabled: «{title}»";
                    }
                    return $"dry run: «{summary}» | scenarios: {string.Join(" | ", scenarios)} | record: {recordOutcome}";
                });

            // 3f. Performance Test Review → Automated testplans: listed plans/cases; a run needs k6 against a target, not started here.
            await StepAsync(page, "3f Performance Test Review Automated testplans",
                "the tab loads and either lists plans with performance cases (each Run says what it needs) or says there are none", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/performance-test-review?view=testplans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await WaitAnyAsync(page, "[data-testid=ptp-plan], [data-testid=ptp-none], [data-testid=ptp-empty], [data-testid=ptp-error]");
                (await page.GetByTestId("ptp-error").CountAsync()).Should().Be(0);
                var planNames = await page.GetByTestId("ptp-plan").EvaluateAllAsync<string[]>("ps => ps.map(p => p.textContent.trim().slice(0, 80))");
                var cases = await page.GetByTestId("ptp-case").EvaluateAllAsync<string[]>("cs => cs.map(c => (c.dataset.case || '?') + ' recorded=' + (c.dataset.recorded || '-') + ' run=' + ((r => r ? (r.disabled ? 'disabled «' + (r.getAttribute('title') || '') + '»' : 'enabled') : 'none')(c.querySelector('[data-testid=ptp-case-run]'))))");
                var none = await page.Locator("[data-testid=ptp-none], [data-testid=ptp-empty]").AllInnerTextsAsync();
                return $"plans: {planNames.Length} [{string.Join(" | ", planNames)}]; cases: {string.Join(" | ", cases)}; empty text: «{string.Join(" ", none).Trim()}»";
            });

            // 3g. Frontend Quality Review → Automated testplans: without a review run (it needs a browser against the target) nothing can be recorded.
            await StepAsync(page, "3g Frontend Quality Review Automated testplans",
                "the tab loads; with plans but no run, «Record in testplans» is disabled with its reason; otherwise it says there are none", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/frontend-quality-review?view=testplans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await WaitAnyAsync(page, "[data-testid=fqt-plan], [data-testid=fqt-none], [data-testid=fqt-empty], [data-testid=fqt-error]");
                (await page.GetByTestId("fqt-error").CountAsync()).Should().Be(0);
                var planNames = await page.GetByTestId("fqt-plan").EvaluateAllAsync<string[]>("ps => ps.map(p => p.textContent.trim().slice(0, 80))");
                var noRun = await page.GetByTestId("fqt-no-run").AllInnerTextsAsync();
                var recordAll = page.GetByTestId("fqt-record-all");
                var recordState = "none";
                if (await recordAll.CountAsync() > 0)
                {
                    var enabled = await recordAll.IsEnabledAsync();
                    var title = await recordAll.GetAttributeAsync("title");
                    recordState = (enabled ? "enabled" : "disabled") + $" «{title}»";
                    if (planNames.Length > 0 && noRun.Count > 0)
                    {
                        enabled.Should().BeFalse("nothing to record without a review run");
                        title.Should().NotBeNullOrWhiteSpace("the disabled action says why");
                    }
                }
                var none = await page.Locator("[data-testid=fqt-none], [data-testid=fqt-empty]").AllInnerTextsAsync();
                return $"plans: {planNames.Length} [{string.Join(" | ", planNames)}]; no-run: «{string.Join(" ", noRun).Trim()}»; record: {recordState}; empty text: «{string.Join(" ", none).Trim()}»";
            });

            // 4. Each plan with a recorded tool result: Testgjennomføring and Testrapport show the result by the tool.
            foreach (var (tool, ids) in toolPlans)
                foreach (var id in ids.Distinct())
                {
                    var name = plans.First(p => p.Id == id).Name;
                    await StepAsync(page, $"4 Testrapport - {tool} - {name}",
                        $"Testgjennomføring opens for the plan; Testrapport (?view=rapport) body names «{tool}» as who recorded the results", async () =>
                    {
                        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan-execution?plan={id}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                        await Assertions.Expect(page.GetByTestId("mtx-page")).ToBeVisibleAsync(new() { Timeout = 120000 });
                        await page.WaitForTimeoutAsync(2000);
                        var execText = await page.GetByTestId("mtx-page").InnerTextAsync();
                        await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, $"b-4-execution-{Regex.Replace(tool.ToLowerInvariant(), "[^a-z]+", "-")}.png"), FullPage = true });
                        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plan-execution?plan={id}&view=rapport", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                        var body = page.GetByTestId("mtr-body");
                        await Assertions.Expect(body).ToBeVisibleAsync(new() { Timeout = 120000 });
                        await Assertions.Expect(body).ToContainTextAsync(tool, new() { Timeout = 60000 });
                        var text = await body.InnerTextAsync();
                        var at = text.IndexOf(tool, StringComparison.Ordinal);
                        return $"Testgjennomføring mentions tool: {execText.Contains(tool)}; Testrapport excerpt: «{text.Substring(Math.Max(0, at - 160), Math.Min(320, text.Length - Math.Max(0, at - 160))).Replace('\n', ' ').Replace('\t', ' ')}»";
                    });
                }

            // 4b. Test Execution & Evidence: the tool runs that show there (Skolenærvær dry runs do).
            await StepAsync(page, "4b Execution Results", "the page loads without an error; when a Skolenærvær dry run was made it is listed", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/execution-results", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("main").First.WaitForAsync(new() { Timeout = 120000 });
                await page.WaitForTimeoutAsync(3000);
                // Execution Results is not in the Technical Testing workspace: the page offers «Bytt til alle moduler».
                var allModules = page.GetByText("Bytt til alle moduler");
                if (await allModules.CountAsync() > 0) { await allModules.First.ClickAsync(); await page.WaitForTimeoutAsync(5000); }
                var text = await page.Locator("main").First.InnerTextAsync();
                if (iqrPlans.Count > 0) text.Should().Contain("Skolenærvær", "dry runs are also in Execution Results (user guide)");
                return "excerpt: «" + Regex.Replace(text, @"\s+", " ")[..Math.Min(600, Regex.Replace(text, @"\s+", " ").Length)] + "»";
            });

            _steps.Add(new("5 No page errors", page.Url, "no uncaught page error during the journey", pageErrors.Count == 0 ? "none" : string.Join(" | ", pageErrors), "-", pageErrors.Count == 0, pageErrors.Count == 0 ? null : "page errors"));
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "b-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(Shots, "b-seeded-tools-steps.json"), JsonSerializer.Serialize(_steps, new JsonSerializerOptions { WriteIndented = true }));
            await page.CloseAsync();
        }

        _steps.Where(s => !s.Passed).Select(s => $"{s.Step}: {s.Error}").Should().BeEmpty();
        pageErrors.Should().BeEmpty();
    }
}
