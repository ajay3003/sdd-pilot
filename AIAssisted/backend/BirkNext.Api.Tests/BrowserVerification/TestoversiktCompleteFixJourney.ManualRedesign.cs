using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Planlegg og klargjør + Testplaner redesign (2026-12-02), real M2LB in the isolated host: a Teknisk E2E plan (test-pack, guide and test
/// specification flows) is created, then Testplaner (primary «Åpne testplan», one «Flere handlinger» menu: open/close/Escape/in view), Planlegg
/// (compact header, menu, Kildegrunnlag, classification «Forslag», pack preconditions, terminology, «Gruppér etter», «Endre struktur», discard),
/// archive → restore through the menus, reload persistence, and four viewport sizes without horizontal overflow. Timings are recorded.
/// Evidence: manual-redesign.json and mrd-*.png.
/// </summary>
public sealed partial class TestoversiktCompleteFixJourney
{
    private static readonly (int W, int H, string Name)[] Viewports = [(1920, 1080, "1920"), (1600, 900, "1600"), (1366, 768, "1366"), (390, 900, "390")];

    [M2lbBrowserFact]
    public async Task MRD_redesigned_Planlegg_and_Testplaner_work_on_real_M2LB_at_every_size()
    {
        var archive = Environment.GetEnvironmentVariable(M2lbTechnicalImportJourney.ArchiveVariable)!;
        var bytes = await File.ReadAllBytesAsync(archive);
        var context = await host.NewContextAsync();
        var failed = true;
        var evidence = new Dictionary<string, object?> { ["archiveSha256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
        var timings = new Dictionary<string, long>();
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            await s.ImportArchiveAsync("M2LB-mrd", bytes, timeoutMs: 900000);
            Directory.CreateDirectory(host.EvidenceDirectory);
            async Task Shot(string name) => await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"mrd-{name}.png"), FullPage = false });
            async Task<int> OverflowAsync() => await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - document.documentElement.clientWidth");
            async Task<bool> InViewAsync(ILocator l)
            {
                var box = await l.BoundingBoxAsync();
                var vw = await page.EvaluateAsync<int>("() => window.innerWidth");
                return box is not null && box.X >= 0 && box.X + box.Width <= vw + 1;
            }
            var request = await page.RunAndWaitForRequestAsync(
                () => ModuleFirstSteps.GotoChoosingAllModulesAsync(page, $"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 }),
                r => r.Url.Contains("/project/overview?projectKey=", StringComparison.Ordinal), new() { Timeout = 180000 });
            var key = Uri.UnescapeDataString(Regex.Match(request.Url, @"projectKey=([^&]+)").Groups[1].Value);
            await s.WaitForFiguresAsync();

            // 0. A Teknisk E2E plan over the real flows (pack journeys carry declared preconditions; guide flows are business E2E).
            var plan = await CreateE2EPlanAsync(s, key, "Technical");
            evidence["0-plan"] = new { plan.Id, scenarios = plan.Identities.Count };

            // 1. Testplaner: «Åpne testplan» is the primary action and enabled; one menu that opens, closes on Escape and stays in view.
            var sw = Stopwatch.StartNew();
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            var row = page.Locator($"[data-testid=mt-plan][data-plan='{plan.Id}']");
            await row.WaitForAsync(new() { Timeout = 180000 });
            timings["testplaner-load-ms"] = sw.ElapsedMilliseconds;
            var open = row.GetByTestId("mt-plan-open");
            Check((await open.GetAttributeAsync("class"))?.Contains("btn-primary") == true, "«Åpne testplan» is not the primary button.");
            Check(await open.IsEnabledAsync() && await open.IsVisibleAsync(), "«Åpne testplan» is not visible and enabled.");
            Check(!await row.GetByTestId("mt-plan-copy").IsVisibleAsync(), "Menu items are visible before the menu is opened.");
            await row.GetByTestId("mt-plan-more-toggle").ClickAsync();
            Check(await row.GetByTestId("mt-plan-copy").IsVisibleAsync(), "«Kopier testplan» is not visible in the opened menu.");
            var menu = row.Locator("[role=menu]");
            Check(await InViewAsync(menu), "The opened Testplaner menu is clipped by the viewport.");
            var align = await row.GetByTestId("mt-plan-export").EvaluateAsync<string>("e => getComputedStyle(e).textAlign + '|' + getComputedStyle(e).textDecorationLine");
            Check(align.StartsWith("left") && align.EndsWith("none"), $"Menu items are not left-aligned without underline ({align}).");
            await Shot("1-testplaner-menu");
            await page.Keyboard.PressAsync("Escape");
            Check(!await row.GetByTestId("mt-plan-copy").IsVisibleAsync(), "Escape does not close the Testplaner menu.");
            foreach (var (w, h, name) in Viewports)
            {
                await page.SetViewportSizeAsync(w, h); await page.WaitForTimeoutAsync(600);
                var o = await OverflowAsync(); evidence[$"1-testplaner-overflow-{name}"] = o;
                Check(o <= 1, $"Testplaner scrolls horizontally by {o} px at {name}.");
                await Shot($"1-testplaner-{name}");
            }
            await page.SetViewportSizeAsync(1366, 768);

            // 2. Planlegg: opened from the row; a compact header with one menu; source details folded.
            sw.Restart();
            await row.GetByTestId("mt-plan-open").ClickAsync();
            await page.GetByTestId("mtp-planbar").WaitForAsync(new() { Timeout = 180000 });
            await page.GetByTestId("mtp-case").First.WaitForAsync(new() { Timeout = 180000 });
            timings["open-plan-ms"] = sw.ElapsedMilliseconds;
            var barBox = await page.GetByTestId("mtp-planbar").BoundingBoxAsync();
            evidence["2-header-height-px-1366"] = barBox?.Height;
            Check(barBox is { Height: <= 80 }, $"The plan header is {barBox?.Height} px high at 1366 (expected one compact line).");
            Check(await page.GetByTestId("mtp-planbar").Locator(".btn-primary").CountAsync() == 0, "The plan header has a competing primary button.");
            Check(!await page.GetByTestId("mtp-plan-source").IsVisibleAsync(), "The source specification line is shown prominently (not folded under «Kildegrunnlag»).");
            await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
            Check(await page.GetByTestId("mtp-archive").IsVisibleAsync() && await InViewAsync(page.GetByTestId("mtp-plan-menu").Locator("[role=menu]")), "The Planlegg menu does not show «Arkiver testplan» in view.");
            await Shot("2-planlegg-menu");
            await page.Keyboard.PressAsync("Escape");

            // 3. The editor: classification suggestion or saved type, no bare contradiction; pack preconditions; terminology; status label.
            sw.Restart();
            var readOnlyCase = page.Locator("[data-testid=mtp-case]").Filter(new() { HasText = "read-only" });
            var target = await readOnlyCase.CountAsync() > 0 ? readOnlyCase.First : page.GetByTestId("mtp-case").First;
            await target.ClickAsync();
            await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 120000 });
            timings["select-case-ms"] = sw.ElapsedMilliseconds;
            var kindSet = await page.GetByTestId("mtp-kind").GetAttributeAsync("data-kind");
            var suggested = await page.GetByTestId("mtp-kind-suggested").CountAsync();
            var unset = await page.GetByTestId("mtp-kind-unset").CountAsync();
            evidence["3-kind"] = new { saved = kindSet, suggested, unset, hint = await page.GetByTestId("mtp-kind-hint").InnerTextAsync() };
            Check(!string.IsNullOrEmpty(kindSet) || suggested == 1 || unset == 1, "The test type shows neither a value, a suggestion nor «Ikke angitt».");
            if (await page.GetByTestId("mtp-tech-priority").CountAsync() > 0 && suggested == 1)
                Check(await page.GetByTestId("mtp-kind-suggested").GetAttributeAsync("data-kind") != "Technical", "«Prioriter manuell test» next to a «Teknisk» suggestion.");
            var pageText = await page.GetByTestId("mtp-detail").InnerTextAsync();
            evidence["3-read-only-precondition"] = pageText.Contains("Read-only", StringComparison.Ordinal) || pageText.Contains("ikke data", StringComparison.OrdinalIgnoreCase);
            if (await readOnlyCase.CountAsync() > 0)
                Check((bool)evidence["3-read-only-precondition"]!, "A pack scenario declared read-only does not show it as a precondition.");
            if (await page.GetByTestId("mtp-translation-state").CountAsync() > 0)
                Check((await page.GetByTestId("mtp-translation-state").InnerTextAsync()).StartsWith("Norsk versjon:"), "The translation status does not name the Norwegian version.");
            var titles = await page.GetByTestId("mtp-case").AllInnerTextsAsync();
            Check(!titles.Any(t => t.Contains("badet", StringComparison.OrdinalIgnoreCase)), "A case title contains «badet».");
            Check(titles.Count(t => t.Trim().StartsWith("Testtilfellet", StringComparison.Ordinal)) == 0, "A list row still reads «Testtilfellet».");
            await Shot("3-editor-1366");

            // 4. Suggestions applied, then discarded (back to the saved state).
            if (await page.GetByTestId("mtp-apply-suggestions").CountAsync() > 0)
            {
                await page.GetByTestId("mtp-apply-suggestions").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mtp-dirty")).ToBeVisibleAsync(new() { Timeout = 30000 });
                Check(await page.GetByTestId("mtp-action-why").CountAsync() == 1, "Unsaved changes: the action bar does not say why review is unavailable.");
                await page.GetByTestId("mtp-discard").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mtp-dirty")).ToHaveCountAsync(0, new() { Timeout = 30000 });
                evidence["4-discard"] = "restored";
            }

            // 5. «Gruppér etter» and «Endre struktur».
            var groupings = new Dictionary<string, int>();
            foreach (var g in new[] { "Area", "Module", "Flow" })
            {
                await page.GetByTestId("mtp-grouping").SelectOptionAsync(g);
                await page.WaitForTimeoutAsync(400);
                groupings[g] = await page.GetByTestId("mtp-group").CountAsync();
            }
            evidence["5-groups"] = groupings;
            Check(groupings["Area"] > 0 && groupings["Flow"] > 0, $"Grouping shows no groups: {JsonSerializer.Serialize(groupings)}.");
            await Shot("5-grouped-by-flow");
            var tools = page.GetByTestId("mtp-row-tools").First;
            Check(await tools.CountAsync() == 0 || !await tools.IsVisibleAsync(), "Row tools are visible outside «Endre struktur».");
            if (await page.GetByTestId("mtp-structure-mode").CountAsync() > 0)
            {
                await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
                await page.GetByTestId("mtp-structure-mode").First.ClickAsync();
                Check(await page.GetByTestId("mtp-row-tools").First.IsVisibleAsync(), "«Endre struktur» does not show the row tools.");
                await Shot("5-structure-mode");
                await page.GetByTestId("mtp-structure-done").ClickAsync();
            }
            foreach (var (w, h, name) in Viewports)
            {
                await page.SetViewportSizeAsync(w, h); await page.WaitForTimeoutAsync(600);
                var o = await OverflowAsync(); evidence[$"5-planlegg-overflow-{name}"] = o;
                Check(o <= 1, $"Planlegg scrolls horizontally by {o} px at {name}.");
                await Shot($"5-planlegg-{name}");
            }
            await page.SetViewportSizeAsync(1366, 768);

            // 6. Archive through the menu, restore from Testplaner's archived list, reload: the plan is active again.
            await page.GetByTestId("mtp-plan-menu-toggle").ClickAsync();
            await page.GetByTestId("mtp-archive").ClickAsync();
            await page.GetByTestId("mtp-archive-yes").ClickAsync();
            await page.GetByTestId("mtp-archived").WaitForAsync(new() { Timeout = 120000 });
            await page.GotoAsync($"{host.WebUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            await page.GetByTestId("mt-plans").WaitForAsync(new() { Timeout = 180000 });
            await page.GetByTestId("mt-plans-archived").ClickAsync();
            var archivedRow = page.Locator($"[data-testid=mt-plan][data-plan='{plan.Id}']");
            await archivedRow.WaitForAsync(new() { Timeout = 60000 });
            await archivedRow.GetByTestId("mt-plan-more-toggle").ClickAsync();
            await archivedRow.GetByTestId("mt-plan-unarchive").ClickAsync();
            // The restore is a request: wait until the plan has left the archived list (or an error is shown) before reloading.
            var restored = page.Locator($"[data-testid=mt-plan][data-plan='{plan.Id}']");
            for (var i = 0; i < 120 && await restored.CountAsync() > 0 && await page.GetByTestId("mt-plans-error").CountAsync() == 0; i++) await page.WaitForTimeoutAsync(500);
            if (await page.GetByTestId("mt-plans-error").CountAsync() > 0) Check(false, $"Gjenopprett failed: {await page.GetByTestId("mt-plans-error").InnerTextAsync()}");
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("mt-plans").WaitForAsync(new() { Timeout = 180000 });
            await Assertions.Expect(page.Locator($"[data-testid=mt-plan][data-plan='{plan.Id}']")).ToHaveCountAsync(1, new() { Timeout = 60000 });
            Check(await page.Locator($"[data-testid=mt-plan][data-plan='{plan.Id}'] [data-testid=mt-plan-open]").InnerTextAsync() == "Åpne testplan", "After restore and reload the plan is not active.");
            evidence["6-archive-restore"] = "ok";

            evidence["timings"] = timings;
            evidence["problems"] = problems;
            failed = problems.Count > 0;
            problems.Should().BeEmpty();
        }
        finally
        {
            evidence["timings"] = timings;
            evidence["problems"] = problems;
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "manual-redesign.json"), JsonSerializer.Serialize(evidence, Indented));
            await host.FinishContextAsync(context, "manual-redesign", failed);
        }
    }
}
