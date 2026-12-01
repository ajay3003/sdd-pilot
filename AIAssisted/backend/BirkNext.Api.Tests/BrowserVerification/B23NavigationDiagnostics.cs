using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Technical Testing V3 (2026-11-28) — B23 under controlled conditions. Hypothesis from V2 (code reading only): because
/// <c>Layout/WorkspaceSaveIndicator.razor</c> (and <c>Services/NavigationProgress.cs</c>) register a LocationChangingHandler, Blazor answers a
/// browser back/forward inside the app by undoing the history step and redoing it after the handlers ran — so the browser sees MORE than one
/// history traversal for one user action. This journey observes instead of assuming: an init script (runs in EVERY document of the tab) logs each
/// document load and each <c>popstate</c> into sessionStorage, so a full page load is visible too. Evidence: <c>b23-navigation.json</c>.
/// Assertions are only on what a user sees (the address after the step); the log is the diagnosis.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed class B23NavigationDiagnostics(IsolatedBrowserHost host)
{
    private const string InitScript = """
        (() => {
          const push = e => { try { const a = JSON.parse(sessionStorage.getItem('b23') || '[]'); a.push(e); sessionStorage.setItem('b23', JSON.stringify(a)); } catch {} };
          push({ t: 'document', path: location.pathname + location.search, at: Math.round(performance.timeOrigin) });
          addEventListener('popstate', () => push({ t: 'popstate', path: location.pathname + location.search, at: Date.now() }));
        })();
        """;

    [IsolatedBrowserFact]
    public async Task B23_one_back_and_one_forward_inside_the_app_as_the_browser_records_them()
    {
        var context = await host.NewContextAsync();
        await context.AddInitScriptAsync(InitScript);
        var failed = true;
        var observations = new List<object>();
        try
        {
            var page = await context.NewPageAsync();
            async Task<string> TakeLogAsync() => await page.EvaluateAsync<string>("() => { const v = sessionStorage.getItem('b23') || '[]'; sessionStorage.setItem('b23', '[]'); return v; }");
            async Task<int> HistoryLengthAsync() => await page.EvaluateAsync<int>("() => history.length");

            await page.GotoAsync($"{host.WebUrl}/technical-testing/verify", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.Locator("a[href='technical-testing']").First.WaitForAsync(new() { Timeout = 120000 });
            await page.WaitForTimeoutAsync(2000); // the app has started (handlers registered)
            observations.Add(new { step = "start /technical-testing/verify", log = await TakeLogAsync(), historyLength = await HistoryLengthAsync(), url = page.Url });

            // One in-app link click (the Blazor router should keep the same document).
            await page.Locator("a[href='technical-testing']").First.ClickAsync();
            await page.WaitForURLAsync(u => u.EndsWith("/technical-testing", StringComparison.Ordinal), new() { Timeout = 60000 });
            await page.WaitForTimeoutAsync(2000);
            observations.Add(new { step = "click link → /technical-testing", log = await TakeLogAsync(), historyLength = await HistoryLengthAsync(), url = page.Url });

            foreach (var delta in new[] { -1, 1 })
            {
                await page.EvaluateAsync($"() => history.go({delta})");
                await page.WaitForTimeoutAsync(3000);
                var log = await TakeLogAsync();
                observations.Add(new { step = $"history.go({delta})", log, historyLength = await HistoryLengthAsync(), url = page.Url });
                // What a user sees: one step lands on the previous/next page, in the same document, and the history is not extended.
                page.Url.Should().EndWith(delta < 0 ? "/technical-testing/verify" : "/technical-testing");
                log.Should().NotContain("\"document\"", "a back/forward inside the app never reloads the page");
                (await HistoryLengthAsync()).Should().Be(3, "a back/forward never adds history entries");
            }

            // Playwright's own history API, five times each, bounded (a hang is recorded, not waited for).
            for (var i = 0; i < 5; i++)
            {
                foreach (var (name, go) in new (string, Func<Task<IResponse?>>)[]
                {
                    ("GoBack", () => page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit, Timeout = 15000 })),
                    ("GoForward", () => page.GoForwardAsync(new() { WaitUntil = WaitUntilState.Commit, Timeout = 15000 })),
                })
                {
                    var clock = Stopwatch.StartNew();
                    string outcome;
                    try { await go(); outcome = "completed"; }
                    catch (TimeoutException) { outcome = "timeout-15s"; }
                    catch (PlaywrightException e) { outcome = "error: " + e.Message.Split('\n')[0]; }
                    var ms = clock.ElapsedMilliseconds;
                    await page.WaitForTimeoutAsync(1500);
                    var log = await TakeLogAsync();
                    observations.Add(new { step = $"{name} #{i + 1}", outcome, ms, log, historyLength = await HistoryLengthAsync(), url = page.Url });
                    outcome.Should().Be("completed", "B23: Playwright's own back/forward completes (bounded at 15 s)");
                    page.Url.Should().EndWith(name == "GoBack" ? "/technical-testing/verify" : "/technical-testing");
                    log.Should().NotContain("\"document\"");
                }
            }
            failed = false;
        }
        finally
        {
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "b23-navigation.json"),
                JsonSerializer.Serialize(observations, new JsonSerializerOptions { WriteIndented = true }));
            await host.FinishContextAsync(context, "b23-navigation", failed);
        }
        host.Violations.Should().BeEmpty();
    }
}
