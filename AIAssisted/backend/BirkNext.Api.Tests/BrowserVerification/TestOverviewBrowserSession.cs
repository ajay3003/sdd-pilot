using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Browser steps for the Testoversikt journeys: import through the real Project Import page, choose scope through the real dropdowns, and read what
/// the page shows. Reads are by stable <c>data-testid</c> hooks; scenario identities are the fixture tokens in the visible text.
/// </summary>
public sealed partial class TestOverviewBrowserSession(IsolatedBrowserHost host, IPage page)
{
    public IPage Page => page;
    public List<string> ConsoleErrors { get; } = [];
    public List<string> FailedRequests { get; } = [];

    public static async Task<TestOverviewBrowserSession> OpenAsync(IsolatedBrowserHost host, IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        var session = new TestOverviewBrowserSession(host, page);
        page.Console += (_, m) => { if (m.Type == "error") lock (session.ConsoleErrors) session.ConsoleErrors.Add(m.Text); };
        page.PageError += (_, e) => { lock (session.ConsoleErrors) session.ConsoleErrors.Add("pageerror: " + e); };
        page.Response += (_, r) => { if (r.Status >= 500) lock (session.FailedRequests) session.FailedRequests.Add($"{r.Status} {r.Url}"); };
        return session;
    }

    [GeneratedRegex(@"\b(?:AUR|BOR|CIR|DOR)-[A-Z0-9]+-(?:US\d+-)?S\d+\b|\bAUR-SHARED-S1\b")]
    private static partial Regex TokenRe();

    public static IEnumerable<string> Tokens(string text) => TokenRe().Matches(text).Select(m => m.Value);

    // ------------------------------------------------------------------ import (the supported user path)

    /// <summary>Imports <paramref name="app"/> through Project Import as a new application and makes it current (confirmed after a reload).</summary>
    public Task ImportAsync(F.Application app, bool asNewVersion = false) => ImportArchiveAsync(app.Name, F.Archive(app), asNewVersion, app.WithSource);

    /// <summary>
    /// V4 round 6 (2026-11-29): makes a journey independent of the order it runs in. The isolated host's active Target Environment adopts the FIRST
    /// imported application as its target and binds that application's main import (which follows the analysis baseline); the explorers' scope
    /// then follows the environment, not «Show this package». A version-switching journey run alone would bind its own application; run after
    /// other journeys (as designed: «after the M2LB journey») it is not bound. Importing this anchor first gives every order the full-run
    /// condition. The environment binds only an application WITH source (a primary application source package), so the anchor has source. Imported
    /// once per host (a second import of an existing application asks for the application choice). The binding rule itself is reported as a
    /// finding, not changed.
    /// </summary>
    public async Task ImportEnvironmentAnchorAsync()
    {
        if (!AnchoredHosts.TryAdd(host.WebUrl, true)) return;
        await ImportAsync(new F.Application("Pyxis", Wrapped: true, WithSource: true, Specs:
            [new("Anchor/specs/001-anchor/spec.md", "Anchor", "001-anchor", "Anchor",
                [new("US1", "Anchor", "P1", [new F.Scenario("PYX-S1", "an anchor state", "the tester opens the anchor", "the anchor is shown (FR-001)", ["FR-001"])])], ["FR-001"])]));
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> AnchoredHosts = new(StringComparer.Ordinal);

    /// <summary>
    /// V4 round 8: chooses <paramref name="application"/> as the active Target Environment's application on its Target Application tab (a detected
    /// candidate, or the search) — the way a person binds it. False when the page offers no way (the caller then reports the step, never passes it).
    /// </summary>
    public async Task<bool> BindEnvironmentAsync(string application)
    {
        await page.GotoAsync($"{host.WebUrl}/admin/system-settings?section=target-environments&tab=target", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        try { await page.GetByTestId("tai").WaitForAsync(new() { Timeout = 60000 }); } catch (TimeoutException) { return false; }
        await Assertions.Expect(page.GetByTestId("tai-loading")).ToHaveCountAsync(0, new() { Timeout = 60000 });
        // Round 10: an application that is already chosen still needs its version bound — no early return here (it skipped the binding step
        // when Lyra was auto-detected, and every result was then correctly refused by the server).
        var alreadyChosen = await page.GetByTestId("tai-name").CountAsync() > 0 && (await page.GetByTestId("tai-name").InnerTextAsync()).Trim() == application;
        var candidate = page.Locator($"[data-testid=tai-candidate][data-name='{application}'] [data-testid=tai-use-candidate]");
        if (alreadyChosen) { }
        else if (await candidate.CountAsync() == 0)
        {
            if (await page.GetByTestId("tai-change").CountAsync() > 0) await page.GetByTestId("tai-change").ClickAsync();
            await page.GetByTestId("tai-search").FillAsync(application);
            var option = page.Locator("[data-testid=tai-options] [role=option]", new() { HasTextString = application }).First;
            try { await option.WaitForAsync(new() { Timeout = 30000 }); } catch (TimeoutException) { return false; }
            await option.ClickAsync();
            // Round 11: choosing another application than the current one asks «Change the Target Application to …?» (tai-confirm-yes), and an
            // imported project that is not yet registered asks for its name (tai-link-save). Both appear a render after the click: wait for one of
            // them (or the chosen name) instead of looking once. Before, the harness looked after 3 ms and clicked the dialog section, not its
            // button, so a switch away from an application chosen by an earlier journey (M2LB) never happened (res11-full TECH_B13, B47-env).
            var yes = page.GetByTestId("tai-confirm-yes");
            var link = page.GetByTestId("tai-link-save");
            var chosen = page.Locator("[data-testid=tai-name]", new() { HasTextString = application });
            for (var round = 0; round < 3; round++) // a newly linked project can still ask to replace the current application
            {
                try { await yes.Or(link).Or(chosen).First.WaitForAsync(new() { Timeout = 30000 }); } catch (TimeoutException) { return false; }
                if (await yes.CountAsync() > 0) await yes.ClickAsync();
                else if (await link.CountAsync() > 0 && await link.IsEnabledAsync()) await link.ClickAsync();
                else break;
                try { await Assertions.Expect(yes.Or(link)).ToHaveCountAsync(0, new() { Timeout = 30000 }); } catch (PlaywrightException) { }
            }
        }
        else await candidate.ClickAsync();
        try { await Assertions.Expect(page.GetByTestId("tai-name")).ToHaveTextAsync(application, new() { Timeout = 60000 }); }
        catch (PlaywrightException) { return false; }
        // V4 round 9: the version test runs are validated against is an explicit configuration — the tester confirms it («Knytt testmiljøet til
        // denne versjonen») when the server's binding is not yet this environment's version.
        var binding = page.GetByTestId("tai-binding");
        try { await binding.WaitForAsync(new() { Timeout = 60000 }); await Assertions.Expect(page.GetByTestId("tai-binding-loading")).ToHaveCountAsync(0, new() { Timeout = 60000 }); }
        catch (Exception e) when (e is TimeoutException or PlaywrightException) { return false; }
        // The environment's project (its version) is associated a moment after the application is chosen: wait until the panel either offers the
        // bind or shows the environment's own version as bound — never decide on the first look (round 10: the first look found no version yet).
        var bind = page.GetByTestId("tai-bind-version");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 90000)
        {
            var bound = await binding.GetAttributeAsync("data-bound-import");
            if (bound is { Length: > 0 } && bound == await binding.GetAttributeAsync("data-environment-import")) return true;
            if (await bind.CountAsync() > 0 && await bind.IsEnabledAsync()) { await bind.ClickAsync(); await Assertions.Expect(bind).ToHaveCountAsync(0, new() { Timeout = 60000 }); continue; }
            await Task.Delay(250);
        }
        return false;
    }

    /// <summary>Imports any archive through Project Import (Technical Testing V3: also the real M2LB source archive) and makes it current.</summary>
    public async Task ImportArchiveAsync(string name, byte[] archive, bool asNewVersion = false, bool withSource = false, int timeoutMs = 300000,
        Func<ILocator, Task>? onResult = null, Func<Task>? beforeImport = null)
    {
        await page.GotoAsync($"{host.WebUrl}/project-import?import=source", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        var form = page.GetByTestId("pi-choose");
        var header = page.GetByTestId("pi-header-import");
        // The import form may open by itself while the page settles (the header button then disappears): poll, click the header only while shown.
        for (var attempt = 0; attempt < 120 && await form.CountAsync() == 0; attempt++)
        {
            if (await header.CountAsync() > 0 && await header.IsVisibleAsync())
                try { await header.ClickAsync(new() { Timeout = 2000 }); } catch (TimeoutException) { }
            await page.WaitForTimeoutAsync(1000);
        }
        await form.WaitForAsync(new() { Timeout = 30000 });
        var chooser = page.GetByTestId("pi-choose-file");
        await chooser.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
        await chooser.SetInputFilesAsync(new FilePayload { Name = $"{name}.zip", MimeType = "application/zip", Buffer = archive });
        await page.GetByTestId("pi-preview").WaitForAsync(new() { Timeout = Math.Max(120000, timeoutMs) });
        var again = page.GetByTestId("pi-duplicate-import-again");
        if (await again.CountAsync() > 0) await again.ClickAsync();
        // 2026-12-08 redesign: the project (step 2) and what the ZIP contains (step 3) are confirmed once the ZIP is read.
        var target = page.GetByTestId("pi-target-project");
        if (await target.CountAsync() > 0)
        {
            if (asNewVersion) await SelectByTextAsync(target, name);
            else await target.SelectOptionAsync("new");
        }
        var detect = page.GetByTestId("pi-zip-detect");
        await detect.WaitForAsync(new() { Timeout = 60000 });
        if (!await detect.IsCheckedAsync() && await page.Locator("[data-testid=pi-zip-role]:checked").CountAsync() == 0) await detect.CheckAsync();
        // An archive with source gets the server's application choice; «Ny versjon» must then be offered (never silently a new application).
        if (asNewVersion && withSource) await page.GetByTestId("pi-app-version").WaitForAsync(new() { Timeout = 60000 });
        // V4 round 2: the application choice is read from the server after the preview and can appear after the preview itself (seen after the
        // 11 MB M2LB import in the same host: the radios rendered after this helper had looked, so no choice was made and «Import project» stayed
        // disabled). Wait until either the choice is offered or the import can start without one — never decide on a half-rendered form.
        var choice = page.GetByTestId("pi-app-new").Or(page.GetByTestId("pi-app-version"));
        var start = page.GetByTestId("pi-import");
        // V4 round 5: «Import project» can be enabled for a moment BEFORE the server's application check answers; the choice then appears and the
        // button is disabled again (seen when other journeys had already imported source applications in the same host). «Enabled without a
        // choice» counts as settled only after 3 s unchanged.
        var enabledSince = -1;
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (await choice.CountAsync() > 0) break;
            if (await start.CountAsync() > 0 && await start.IsEnabledAsync())
            {
                if (enabledSince < 0) enabledSince = attempt;
                else if (attempt - enabledSince >= 6) break;
            }
            else enabledSince = -1;
            await page.WaitForTimeoutAsync(500);
        }
        if (asNewVersion && await page.GetByTestId("pi-app-version").CountAsync() > 0)
        {
            // «New version of an imported component», the component by name, and «Use this version as the component's current source».
            await page.GetByTestId("pi-app-version").CheckAsync();
            await SelectByTextAsync(page.GetByTestId("pi-app-select"), name);
            var current = page.GetByTestId("pi-app-current");
            if (!await current.IsCheckedAsync()) await current.CheckAsync();
            await Assertions.Expect(page.GetByTestId("pi-app-chosen")).ToContainTextAsync("new version", new() { Timeout = 30000 });
        }
        else if (await page.GetByTestId("pi-app-new").CountAsync() > 0)
        {
            await page.GetByTestId("pi-app-new").CheckAsync();
            await page.GetByTestId("pi-app-chosen").WaitForAsync(new() { Timeout = 30000 });
        }
        try { await Assertions.Expect(page.GetByTestId("pi-import")).ToBeEnabledAsync(new() { Timeout = 60000 }); }
        catch (PlaywrightException)
        {
            Directory.CreateDirectory(host.EvidenceDirectory);
            await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, $"import-{name}-disabled.png"), FullPage = true });
            var text = await page.Locator("main").First.InnerTextAsync();
            throw new InvalidOperationException($"Import of {name} cannot start (button disabled). Page: {text[..Math.Min(text.Length, 4000)]}");
        }
        if (beforeImport is not null) await beforeImport(); // 2026-12-01: e.g. read or answer the specification format card
        await page.GetByTestId("pi-import").ClickAsync();
        var result = page.GetByTestId("pi-result");
        await result.WaitForAsync(new() { Timeout = timeoutMs });
        if (await result.GetAttributeAsync("data-outcome") is "failed" or "rejected")
            throw new InvalidOperationException($"Archive {name} was not imported: {await result.InnerTextAsync()}");
        if (onResult is not null) await onResult(result); // OpenSpec verification 2026-12-01: the import result is read before the page is left
        await UseAsync(name);
    }

    /// <summary>
    /// A project or package choice is saved by the workspace auto-save (an HTTP call after the click). A full page load before that call finished
    /// restored the previous choice (DEF-V12-01 investigation, 2026-11-28: STALE-01 seeded the previous project; «show the older import» never
    /// stuck). Waits for the save response; a choice that needs no save (already current) is not waited for longer than the timeout.
    /// </summary>
    public Task ClickAndWaitForSaveAsync(ILocator target) => SaveAfterAsync(() => target.ClickAsync());

    private async Task SaveAfterAsync(Func<Task> action)
    {
        try
        {
            await page.RunAndWaitForResponseAsync(action, r => r.Request.Method != "GET" && r.Url.Contains("api/workspace-persistence/", StringComparison.Ordinal)
                && (r.Url.Contains("auto-save", StringComparison.Ordinal) || r.Url.Contains("save-current", StringComparison.Ordinal)), new() { Timeout = 30000 });
        }
        catch (TimeoutException) { }
    }

    /// <summary>Makes an already imported application current through the shared project selector (the switch every page uses).</summary>
    public Task UseAsync(F.Application app) => UseAsync(app.Name);

    public async Task UseAsync(string name)
    {
        await page.GotoAsync($"{host.WebUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        var current = page.Locator("[data-testid=pi-current-name]", new() { HasTextString = name });
        var use = page.Locator($"[data-testid=pi-previous-use][aria-label=\"Show {name}'s documents\"]");
        var selector = page.Locator("[data-testid=project-selector-select]");
        // The page renders its parts one after another: wait until one of the three ways is there, then use the first that applies.
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (await current.CountAsync() > 0) break;
            if (await use.CountAsync() > 0) { await ClickAndWaitForSaveAsync(use.First); break; }
            if (await selector.CountAsync() > 0) { await SaveAfterAsync(() => SelectByTextAsync(selector.First, name)); break; }
            await page.WaitForTimeoutAsync(1000);
        }
        await Assertions.Expect(page.GetByTestId("pi-current-name").Or(page.GetByTestId("pi-application-name")).First).ToContainTextAsync(name, new() { Timeout = 120000 });
    }

    // ------------------------------------------------------------------ Testoversikt

    public async Task OpenOverviewAsync()
    {
        await page.GotoAsync($"{host.WebUrl}/manual-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await WaitForFiguresAsync();
    }

    /// <summary>
    /// Shows one import of an application in the workspace (Project Import → «Show this package»): the NEWEST one (Testoversikt then says nothing
    /// about a newer import) or an OLDER one (it does). Import rows differ only by a minute-resolution date, so the row is chosen by what the page
    /// then shows, never by its position. Throws when no row gives the wanted state.
    /// </summary>
    public async Task UseImportAsync(string application, bool newest)
    {
        var seen = new List<string>();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            await page.GotoAsync($"{host.WebUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var buttons = page.Locator($"[data-testid=pi-previous-use][aria-label=\"Show {application}'s documents\"]");
            await buttons.First.WaitForAsync(new() { Timeout = 120000 });
            // Round 11: the import list renders, then re-renders once its remaining parts load (res11-full STALE_02: found, then 0 buttons 0.3 s
            // later, four times in a row, each spending an attempt without clicking). Wait until the buttons are there on two looks 1 s apart.
            var count = 0;
            for (var look = 0; look < 60; look++)
            {
                var a = await buttons.CountAsync();
                await page.WaitForTimeoutAsync(1000);
                var b = await buttons.CountAsync();
                if (a > 0 && a == b) { count = b; break; }
            }
            if (count == 0) { seen.Add($"attempt {attempt}: no stable «Show this package» button"); continue; }
            await ClickAndWaitForSaveAsync(buttons.Nth(attempt % count));
            await OpenOverviewAsync();
            var stale = await page.GetByTestId("mto-source-stale").CountAsync() > 0;
            if (stale != newest) return;
            seen.Add($"attempt {attempt}: {count} button(s), clicked #{attempt % count}, shown «{(await page.GetByTestId("mto-source-text").CountAsync() > 0 ? await page.GetByTestId("mto-source-text").InnerTextAsync() : "?")}», stale={stale}");
        }
        throw new InvalidOperationException($"No import of {application} could be shown as the {(newest ? "newest" : "older")} one: {string.Join(" | ", seen)}");
    }

    public async Task WaitForFiguresAsync()
    {
        var kpis = page.GetByTestId("mto-kpis").Or(page.GetByTestId("mto-scope-invalid")).Or(page.GetByTestId("mto-error")).Or(page.GetByTestId("mto-scope-error"));
        // 2026-12-06 (d970608a): with no module chosen the page waits; the journeys read the whole project, so «Alle moduler» is chosen.
        await ModuleFirstSteps.WaitChoosingAllModulesAsync(page, kpis, 180000);
        await Assertions.Expect(page.GetByTestId("mto-loading")).ToHaveCountAsync(0, new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("ssp-busy")).ToHaveCountAsync(0, new() { Timeout = 120000 });
        await Assertions.Expect(page.Locator("[data-testid=ssp][data-saving=true]")).ToHaveCountAsync(0, new() { Timeout = 120000 });
        if (await page.GetByTestId("mto-error").CountAsync() > 0) throw new InvalidOperationException("Testoversikt error: " + await page.GetByTestId("mto-error").InnerTextAsync());
    }

    /// <summary>
    /// V4 round 3 (2026-11-29): the scope choice is SAVED — no picker change is still rebuilding or saving (<c>ssp-busy</c>,
    /// <c>[data-saving=true]</c>). The page shows a new choice before the workspace save finishes; a reload before this restored the previous
    /// module (M2LB: Testoversikt kept SkoleService). The explicit readiness condition before any reload or page change after a scope choice.
    /// </summary>
    public async Task WaitForScopeSavedAsync()
    {
        // 2026-12-01 (res-fc4-full LARGE_5000): checked straight after a selection, the page may not have registered the choice yet — nothing is
        // pending, the check passes, and the next full page load cuts the save off (the first save after a load hashes every document body and takes
        // seconds on a large workspace). So the save is first given a moment to start, then waited for until it is done.
        try { await page.Locator("[data-testid=ssp-busy], [data-testid=ssp][data-saving=true]").First.WaitForAsync(new() { Timeout = 3000 }); }
        catch (TimeoutException) { } // nothing started within 3 s (an unchanged choice, or a save already finished)
        await Assertions.Expect(page.GetByTestId("ssp-busy")).ToHaveCountAsync(0, new() { Timeout = 120000 });
        await Assertions.Expect(page.Locator("[data-testid=ssp][data-saving=true]")).ToHaveCountAsync(0, new() { Timeout = 120000 });
    }

    /// <summary>Opens the picker when it is collapsed (one line once a specification is in use).</summary>
    private async Task OpenPickerAsync()
    {
        var details = page.GetByTestId("ssp-choose");
        if (await details.CountAsync() > 0 && await details.GetAttributeAsync("open") is null) await details.Locator("summary").ClickAsync();
    }

    /// <summary>Chooses the module by its option value (the module key; «(project-level)» for the project level; null = «Alle moduler»).</summary>
    public async Task SelectModuleAsync(string? moduleKey, bool wait = true)
    {
        await OpenPickerAsync();
        var select = page.GetByTestId("ssp-module");
        await select.SelectOptionAsync(moduleKey is null ? "(all-modules)" : moduleKey.Length == 0 ? "(project-level)" : moduleKey);
        if (wait) await WaitForFiguresAsync();
    }

    public async Task SelectPackAsync(string? pack, bool wait = true)
    {
        await OpenPickerAsync();
        var select = page.GetByTestId("ssp-feature");
        await select.SelectOptionAsync(pack is null ? "" : await OptionValueAsync(select, o => o.Value == pack || o.Text.Contains($"({pack})", StringComparison.Ordinal) || o.Text == pack));
        if (wait) await WaitForFiguresAsync();
    }

    public async Task SelectDocumentAsync(string? sourcePath, bool wait = true)
    {
        await OpenPickerAsync();
        var select = page.GetByTestId("ssp-specification");
        await select.SelectOptionAsync(sourcePath is null ? "" : await OptionValueAsync(select, o => o.Text.Contains(sourcePath, StringComparison.OrdinalIgnoreCase)));
        if (wait) await WaitForFiguresAsync();
    }

    public async Task<IReadOnlyList<(string Value, string Text)>> OptionsAsync(string testId)
    {
        var select = page.GetByTestId(testId);
        if (await select.CountAsync() == 0) return [];
        var raw = await select.EvaluateAsync<string[][]>("s => [...s.options].map(o => [o.value, o.textContent.trim()])");
        return [.. raw.Select(r => (r[0], r[1]))];
    }

    public async Task<string?> SelectedTextAsync(string testId)
    {
        var select = page.GetByTestId(testId);
        if (await select.CountAsync() == 0) return null;
        return await select.EvaluateAsync<string>("s => s.options[s.selectedIndex]?.textContent.trim() ?? ''");
    }

    private static async Task<string> OptionValueAsync(ILocator select, Func<(string Value, string Text), bool> match)
    {
        var raw = await select.EvaluateAsync<string[][]>("s => [...s.options].map(o => [o.value, o.textContent.trim()])");
        var hit = raw.Select(r => (Value: r[0], Text: r[1])).Where(match).ToList();
        if (hit.Count != 1) throw new InvalidOperationException($"Expected one matching option, found {hit.Count}: {string.Join(" | ", raw.Select(r => r[1]))}");
        return hit[0].Value;
    }

    private static async Task SelectByTextAsync(ILocator select, string startsWith) =>
        await select.SelectOptionAsync(await OptionValueAsync(select, o => o.Text.StartsWith(startsWith, StringComparison.Ordinal) && (o.Text.Length == startsWith.Length || !char.IsLetterOrDigit(o.Text[startsWith.Length]))));

    public async Task<int?> KpiAsync(string widget)
    {
        var value = page.Locator($"[data-testid=mto-kpi][data-widget='{widget}'] .mto-kpi-v");
        if (await value.CountAsync() == 0)
        {
            // Since 80678894 (2026-12-04) «Godkjente» and «Klar til testing» are figures inside the «Testtilfeller» card, not tiles of their own.
            var part = widget switch { "metric.approved" => "mto-cases-approved", "metric.ready" => "mto-cases-ready", _ => null };
            var figure = part is null ? null : page.Locator($"[data-widget='metric.testCases'] [data-testid={part}]");
            if (figure is null || await figure.CountAsync() == 0) return null;
            return int.TryParse(await figure.First.GetAttributeAsync("data-value"), out var v) ? v : null;
        }
        var text = (await value.First.InnerTextAsync()).Replace(" ", "").Replace(" ", "").Trim();
        return int.TryParse(text, out var n) ? n : null;
    }

    /// <summary>The module/specification/story table: row label → (scenarios, requirements without scenario).</summary>
    public async Task<Dictionary<string, (int? Scenarios, int? Requirements, string Key)>> RowsAsync()
    {
        // 2026-12-02: the table is collapsed behind its summary when it has many rows; open it (hidden rows have no inner text).
        var details = page.GetByTestId("mto-table-details");
        if (await details.CountAsync() > 0 && await details.First.GetAttributeAsync("open") is null) await details.First.Locator("summary").First.ClickAsync();
        var rows = page.GetByTestId("mto-row");
        var result = new Dictionary<string, (int?, int?, string)>(StringComparer.Ordinal);
        for (var i = 0; i < await rows.CountAsync(); i++)
        {
            var row = rows.Nth(i);
            var label = (await row.Locator(".mto-row-open, .mto-row-title").First.InnerTextAsync()).Trim();
            static int? N(string t) => int.TryParse(t.Trim(), out var n) ? n : null;
            result[label] = (N(await row.GetByTestId("mto-row-scenarios").InnerTextAsync()), N(await row.GetByTestId("mto-row-requirements").InnerTextAsync()),
                await row.GetAttributeAsync("data-key") ?? "");
        }
        return result;
    }

    /// <summary>Opens a bar of one chart (<c>chart.priority</c>, <c>chart.coverageGaps</c>, …) and returns its drill panel.</summary>
    public async Task<ILocator> OpenBarAsync(string chart, string key)
    {
        await page.Locator($"[data-widget='{chart}'] [data-testid=mto-bar][data-key='{key}'] [data-testid=mto-bar-open]").First.ClickAsync();
        return await DrillAsync(chart, key);
    }

    /// <summary>The value a chart shows for one bar, or null when the bar is not shown.</summary>
    /// <summary>Whether «Manglende testdekning» says, in one line, that no scenario of the scope has a case yet (2026-12-03: no bars then).</summary>
    public async Task<bool> NoneCoveredAsync()
    {
        var chart = page.Locator("[data-widget='chart.coverageGaps']");
        return await chart.CountAsync() > 0 && (await chart.First.InnerTextAsync()).Contains("har testtilfelle ennå", StringComparison.Ordinal);
    }

    public async Task<int?> BarValueAsync(string chart, string key)
    {
        var bar = page.Locator($"[data-widget='{chart}'] [data-testid=mto-bar][data-key='{key}']");
        if (await bar.CountAsync() == 0) return null;
        var label = await bar.Locator("[data-testid=mto-bar-open]").First.GetAttributeAsync("aria-label") ?? "";
        var m = Regex.Match(label, @":\s*(\d+)\.");
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    /// <summary>Opens a «Viktig å følge opp» line (<c>p1-uncovered</c>, …) and returns its list.</summary>
    public async Task<ILocator> OpenAttentionAsync(string key)
    {
        await page.Locator($"li[data-key='{key}'] [data-testid=mto-attention-open]").ClickAsync();
        return await DrillAsync("panel.p1Attention", key);
    }

    public async Task<ILocator> DrillAsync(string chart, string key)
    {
        var drill = page.Locator($"[data-testid=mto-drill][data-chart='{chart}'][data-key='{key}']");
        await drill.WaitForAsync(new() { Timeout = 30000 });
        return drill;
    }

    /// <summary>Clicks a follow-up line that opens Finn og forstå and returns what that page shows for the hand-over.</summary>
    public async Task<DiscoverResult> FollowUpToDiscoverAsync(string key)
    {
        var line = page.Locator($"li[data-key='{key}'] [data-testid=mto-attention-open]");
        (await line.InnerTextAsync()).Should().Contain("Finn og forstå", "a scenario follow-up line opens Finn og forstå, not an inline list (2026-12-15: the kit action names it)");
        await line.ClickAsync();
        return await ReadDiscoverAsync();
    }

    /// <summary>Finn og forstå after a Testoversikt hand-over: the selection banner (found / wanted / missing) and the fixture tokens of every listed
    /// scenario (groups expanded, «vis flere» pressed), with multiplicity — the same token in two documents is two rows.</summary>
    public async Task<DiscoverResult> ReadDiscoverAsync()
    {
        await page.WaitForURLAsync(u => u.Contains("/manual-testing/discover", StringComparison.Ordinal), new() { Timeout = 60000, WaitUntil = WaitUntilState.Commit });
        var banner = page.GetByTestId("mtd-overview-selection");
        await banner.WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 180000 });
        var expand = page.GetByTestId("mtd-groups-expand");
        // A single opened scenario shows its detail drawer over the list: the list controls are pressed directly (not through the drawer).
        if (await expand.CountAsync() > 0 && await expand.First.IsVisibleAsync()) await expand.First.DispatchEventAsync("click");
        for (var i = 0; i < 40; i++)
        {
            var more = page.Locator("[data-testid=mtd-more] button, button[data-testid=mtd-more], [data-testid=mtd-sgroup-more] button, button[data-testid=mtd-sgroup-more]");
            var visible = false;
            for (var m = 0; m < await more.CountAsync(); m++) if (await more.Nth(m).IsVisibleAsync()) { await more.Nth(m).DispatchEventAsync("click"); visible = true; break; }
            if (!visible) break;
        }
        var text = await banner.InnerTextAsync();
        var counts = Regex.Match(text, @"(\d+) av (\d+) scenario");
        var rows = await page.GetByTestId("mtd-scenario").AllInnerTextsAsync();
        return new(int.Parse(counts.Groups[1].Value), int.Parse(counts.Groups[2].Value), await page.GetByTestId("mtd-overview-selection-missing").CountAsync() > 0,
            [.. rows.SelectMany(Tokens)], page.Url);
    }

    /// <summary>V4 round 3: Finn og forstå after a drill-down — the candidate ids of EVERY row the selection shows (all groups expanded, every
    /// «vis flere» page loaded), with the banner's «N av M» and whether it says some are missing.</summary>
    public async Task<(int Found, int Wanted, bool Missing, HashSet<string> Ids, string Url)> ReadDiscoverIdsAsync()
    {
        await page.WaitForURLAsync(u => u.Contains("/manual-testing/discover", StringComparison.Ordinal), new() { Timeout = 60000, WaitUntil = WaitUntilState.Commit });
        var banner = page.GetByTestId("mtd-overview-selection");
        await banner.WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 180000 });
        var expand = page.GetByTestId("mtd-groups-expand");
        if (await expand.CountAsync() > 0 && await expand.First.IsVisibleAsync()) await expand.First.DispatchEventAsync("click");
        for (var i = 0; i < 200; i++)
        {
            var more = page.Locator("[data-testid=mtd-more] button, button[data-testid=mtd-more], [data-testid=mtd-sgroup-more] button, button[data-testid=mtd-sgroup-more]");
            var clicked = false;
            for (var m = 0; m < await more.CountAsync(); m++) if (await more.Nth(m).IsVisibleAsync()) { await more.Nth(m).DispatchEventAsync("click"); clicked = true; break; }
            if (!clicked) break;
        }
        var text = await banner.InnerTextAsync();
        var counts = Regex.Match(text, @"(\d+) av (\d+) scenario");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in await page.GetByTestId("mtd-scenario").AllAsync()) ids.Add((await row.GetAttributeAsync("data-id"))!);
        return (counts.Success ? int.Parse(counts.Groups[1].Value) : -1, counts.Success ? int.Parse(counts.Groups[2].Value) : -1,
            await page.GetByTestId("mtd-overview-selection-missing").CountAsync() > 0, ids, page.Url);
    }

    /// <summary>Planlegg og klargjør after a Testoversikt case hand-over: every (plan, case) the selection shows, visiting each named plan.</summary>
    public async Task<PlanResult> ReadPlanSelectionAsync()
    {
        await page.WaitForURLAsync(u => u.Contains("/manual-testing/plan?draft=", StringComparison.Ordinal), new() { Timeout = 60000, WaitUntil = WaitUntilState.Commit });
        var banner = page.GetByTestId("mtp-overview-selection");
        await banner.WaitForAsync(new() { Timeout = 180000 });
        var total = int.Parse(await banner.GetAttributeAsync("data-total") ?? "0");
        var seen = new HashSet<(Guid, string)>();
        var missing = false;
        var visited = new HashSet<Guid>();
        for (var hop = 0; hop < 10; hop++)
        {
            var planId = Guid.Parse(await page.GetByTestId("mtp-plan-select").CountAsync() > 0
                ? await page.GetByTestId("mtp-plan-select").InputValueAsync()
                : Regex.Match(page.Url, @"draft=([0-9a-f-]{36})").Groups[1].Value);
            visited.Add(planId);
            await Assertions.Expect(page.GetByTestId("mtp-loading")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            foreach (var id in await page.Locator("[data-testid=mtp-case]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.case)")) seen.Add((planId, id));
            missing |= await page.GetByTestId("mtp-overview-selection-missing").CountAsync() > 0;
            ILocator? target = null;
            foreach (var n in await page.GetByTestId("mtp-overview-selection-plan").AllAsync())
                if (!visited.Contains(Guid.Parse(await n.GetAttributeAsync("data-plan") ?? Guid.Empty.ToString()))) { target = n; break; }
            if (target is null) break;
            var nextPlan = (await target.GetAttributeAsync("data-plan"))!;
            await target.ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtp-plan-select")).ToHaveValueAsync(nextPlan, new() { Timeout = 60000 });
        }
        return new(total, missing, seen);
    }

    public sealed record PlanResult(int Total, bool Missing, IReadOnlySet<(Guid PlanId, string CaseId)> Cases);

    public sealed record DiscoverResult(int Found, int Wanted, bool Missing, IReadOnlyList<string> Tokens, string Url);

    public static async Task<int> DrillCountAsync(ILocator drill) =>
        int.Parse(Regex.Match(await drill.GetByTestId("mto-drill-count").First.InnerTextAsync(), @"\d+").Value);

    /// <summary>The oracle identities a drill panel lists: every group (data-spec) expanded and every «vis flere» pressed, every page visited.</summary>
    public async Task<HashSet<F.Key>> DrillIdentitiesAsync(ILocator drill)
    {
        var keys = new HashSet<F.Key>();
        for (var pageIndex = 0; pageIndex < 50; pageIndex++)
        {
            var groups = drill.GetByTestId("mto-drill-group");
            for (var g = 0; g < await groups.CountAsync(); g++)
            {
                var group = groups.Nth(g);
                var toggle = group.GetByTestId("mto-follow-toggle");
                if (await toggle.CountAsync() > 0 && await toggle.GetAttributeAsync("aria-expanded") != "true") await toggle.ClickAsync();
                for (var more = 0; more < 20; more++)
                {
                    var showMore = group.Locator("[data-testid=mto-follow-more] button, button[data-testid=mto-follow-more]");
                    if (await showMore.CountAsync() == 0 || !await showMore.First.IsVisibleAsync()) break;
                    await showMore.First.ClickAsync();
                }
                var spec = await group.GetAttributeAsync("data-spec") ?? "";
                var rows = group.GetByTestId("mto-drill-row");
                for (var r = 0; r < await rows.CountAsync(); r++)
                    foreach (var token in Tokens(await rows.Nth(r).InnerTextAsync())) keys.Add(new(Normalize(spec), token));
            }
            var next = drill.GetByTestId("mto-follow-next");
            if (await next.CountAsync() == 0 || await next.IsDisabledAsync()) break;
            await next.ClickAsync();
        }
        return keys;
    }

    /// <summary>A document path as the fixture names it (relative to the application folder, forward slashes).</summary>
    public static string Normalize(string path)
    {
        var p = path.Replace('\\', '/').TrimStart('/');
        foreach (var app in new[] { "Aurora/", "Borealis/", "Cirrus/", "Dorado/" }) if (p.StartsWith(app, StringComparison.Ordinal)) return p[app.Length..];
        return p;
    }
}
