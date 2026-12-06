using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using T = BirkNext.Api.Tests.BrowserVerification.TechnicalTestingFixture;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 3 (2026-11-28) — does clearing the module («Alle moduler») persist like choosing one does? Found in the real M2LB drill-down run:
/// after Teknisk testoversikt showed «Hele prosjektet», every reload of Testoversikt showed the previously chosen module again. Deterministic
/// fixture (Eridanus: modules Ordering and Shipping); a 5 s settle before each reload rules out a save race. Evidence: <c>scope-persistence.json</c>.
/// </summary>
[Collection(IsolatedBrowserCollection.Name)]
[Trait("Category", "IsolatedBrowser")]
public sealed class ScopePersistenceJourneys(IsolatedBrowserHost host)
{
    /// <summary>The Eridanus documents (modules Ordering and Shipping) as an application of their own, «Corvus».</summary>
    private static readonly F.Application App = T.App with { Name = "Corvus" };

    [IsolatedBrowserFact]
    public async Task SCOPE_clearing_the_module_persists_across_reload_on_both_overviews()
    {
        var context = await host.NewContextAsync();
        var failed = true;
        var steps = new List<object>();
        try
        {
            var s = await TestOverviewBrowserSession.OpenAsync(host, context);
            var page = s.Page;
            // Its own application (the Eridanus documents under the name «Corvus»): TechnicalTestingBrowserJourneys imports «Eridanus» in the same
            // isolated host, and a second import under an existing application's name waits for the «new version?» decision — so one journey never
            // depends on the other's order.
            await s.ImportArchiveAsync(App.Name, F.Archive(App), withSource: true);
            var ordering = App.ModuleKey("Ordering");

            async Task<string?> OverviewModuleAsync() { await s.OpenOverviewAsync(); await OpenPicker(); return await s.SelectedTextAsync("ssp-module"); }
            async Task<string?> TechnicalScopeAsync()
            {
                await page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
                await TechnicalDashboardDetails.WaitAsync(page, 180000);
                await Assertions.Expect(page.GetByTestId("ttd-loading")).ToHaveCountAsync(0, new() { Timeout = 180000 });
                return await page.GetByTestId("ttd").GetAttributeAsync("data-scope");
            }
            async Task OpenPicker()
            {
                var toggle = page.Locator("summary", new() { HasTextString = "Velg modul og spesifikasjon" });
                if (await page.GetByTestId("ssp-module").CountAsync() == 0 || !await page.GetByTestId("ssp-module").IsVisibleAsync())
                    if (await toggle.CountAsync() > 0) await toggle.First.ClickAsync();
            }

            // Testoversikt: choose a module, reload → kept.
            await s.OpenOverviewAsync();
            await s.SelectModuleAsync(ordering);
            await s.WaitForScopeSavedAsync(); // V4 round 3: explicit readiness (the choice is saved), no fixed sleep
            var afterChoose = await OverviewModuleAsync();
            steps.Add(new { step = "Testoversikt: choose Ordering, reload", module = afterChoose });

            // Testoversikt: clear («Alle moduler»), settle, reload → must be cleared.
            await s.SelectModuleAsync(null);
            await s.WaitForScopeSavedAsync(); // V4 round 3: explicit readiness (the choice is saved), no fixed sleep
            var afterClear = await OverviewModuleAsync();
            steps.Add(new { step = "Testoversikt: clear, reload", module = afterClear });

            // Teknisk testoversikt: choose, then clear on the technical page, settle, then read both overviews.
            await TechnicalScopeAsync();
            await s.SelectModuleAsync(ordering, wait: false);
            await s.WaitForScopeSavedAsync(); // V4 round 3: explicit readiness (the choice is saved), no fixed sleep
            var technicalChosen = await TechnicalScopeAsync();
            await s.SelectModuleAsync(null, wait: false);
            await s.WaitForScopeSavedAsync(); // V4 round 3: explicit readiness (the choice is saved), no fixed sleep
            var technicalCleared = await TechnicalScopeAsync();
            var overviewAfterTechnicalClear = await OverviewModuleAsync();
            steps.Add(new { step = "Technical: choose Ordering, reload", scope = technicalChosen });
            steps.Add(new { step = "Technical: clear, reload", scope = technicalCleared });
            steps.Add(new { step = "Testoversikt after the technical clear", module = overviewAfterTechnicalClear });

            // As in the M2LB run: module → specification pack (its only document is selected with it) on the technical page, then clear the module there.
            await TechnicalScopeAsync();
            await s.SelectModuleAsync(ordering, wait: false);
            // The pack list belongs to the chosen module: choose it once the module change is applied and saved (the dropdowns are disabled
            // meanwhile — a person cannot choose both at once; the old fixed sleep hid this race and the result depended on timing).
            await s.WaitForScopeSavedAsync();
            await s.SelectPackAsync("001-orders", wait: false);
            await s.WaitForScopeSavedAsync(); // V4 round 3: explicit readiness (the choice is saved), no fixed sleep
            var technicalDocument = await TechnicalScopeAsync();
            await s.SelectModuleAsync(null, wait: false);
            await s.WaitForScopeSavedAsync(); // V4 round 3: explicit readiness (the choice is saved), no fixed sleep
            var technicalClearedAfterDocument = await TechnicalScopeAsync();
            var overviewAfterDocumentClear = await OverviewModuleAsync();
            var overviewSpecAfterDocumentClear = await s.SelectedTextAsync("ssp-feature");
            steps.Add(new { step = "Technical: module + pack (document), reload", scope = technicalDocument });
            steps.Add(new { step = "Technical: clear module after a document, reload", scope = technicalClearedAfterDocument });
            steps.Add(new { step = "Testoversikt after that clear", module = overviewAfterDocumentClear, specification = overviewSpecAfterDocumentClear });

            // V4 round 4: a PENDING save (the save requests are held in the browser, so the server has not confirmed the choice).
            var hardening = await PendingSaveHardeningAsync(s, steps, OverviewModuleAsync, OpenPicker);

            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "scope-persistence.json"), JsonSerializer.Serialize(steps, new JsonSerializerOptions { WriteIndented = true }));
            hardening.Should().BeEmpty("a pending save is marked, guarded on close/reload and never reported as durable before the server confirmed it");
            technicalDocument.Should().Be($"Dokument {App.Name}/Ordering/specs/001-orders/spec.md", "a saved pack choice (its only document) is kept across reload");
            technicalClearedAfterDocument.Should().Be("Hele prosjektet", "clearing the module after a document clears the whole selection");
            overviewAfterDocumentClear.Should().NotContain("Ordering", "Testoversikt shows the same cleared scope (DEF-V4-03 candidate from the M2LB run)");
            afterChoose.Should().Contain("Ordering", "a chosen module is kept across reload");
            afterClear.Should().NotContain("Ordering", "a cleared module must stay cleared across reload");
            technicalChosen.Should().Contain("Ordering");
            technicalCleared.Should().Be("Hele prosjektet");
            overviewAfterTechnicalClear.Should().NotContain("Ordering", "both overviews share one scope");
            failed = false;
        }
        finally
        {
            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "scope-persistence.json"), JsonSerializer.Serialize(steps, new JsonSerializerOptions { WriteIndented = true }));
            await host.FinishContextAsync(context, "scope-persistence", failed);
        }
    }

    /// <summary>
    /// V4 round 4 (2026-11-29) — what happens when the tester closes or reloads while the scope choice is still being saved? The workspace save
    /// requests are HELD in the browser (Playwright route), so the server has not confirmed the choice. The page must (1) say it is saving,
    /// (2) report unsaved workspace state, (3) ask before a close or reload, (4) keep the choice when the tester stays and the save then completes,
    /// (5) never show a choice as durable that the server did not receive, (6) handle a rapid second choice, (7) report a failed save, and
    /// (8) save the still-unsaved choice on in-app navigation. Returns the failures (empty = all held); every observation goes to <paramref name="steps"/>.
    /// </summary>
    private async Task<List<string>> PendingSaveHardeningAsync(TestOverviewBrowserSession s, List<object> steps, Func<Task<string?>> overviewModule, Func<Task> openPicker)
    {
        var page = s.Page;
        var failures = new List<string>();
        var ordering = App.ModuleKey("Ordering");
        var shipping = App.ModuleKey("Shipping");
        const string SaveRoutes = "**/api/workspace-persistence/{save-current,auto-save,save-as}**";
        var release = new TaskCompletionSource();
        var mode = "hold"; // hold | abort | fail
        var dialogMode = "stay"; // stay | leave
        var held = 0;
        var outcomes = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        async Task Handler(IRoute route)
        {
            if (route.Request.Method is not ("POST" or "PUT")) { await route.FallbackAsync(); return; }
            Interlocked.Increment(ref held);
            var name = route.Request.Url[(route.Request.Url.LastIndexOf('/') + 1)..];
            lock (outcomes) outcomes.Add($"{clock.ElapsedMilliseconds} ms {name}: held ({mode})");
            if (mode == "fail") { await route.FulfillAsync(new() { Status = 503, Body = "held by the test" }); return; }
            await release.Task;
            try
            {
                if (mode == "abort") await route.AbortAsync(); else await route.FallbackAsync();
                lock (outcomes) outcomes.Add($"{clock.ElapsedMilliseconds} ms {name}: {(mode == "abort" ? "aborted" : "released")}");
            }
            catch (PlaywrightException e) { lock (outcomes) outcomes.Add($"{clock.ElapsedMilliseconds} ms {name}: release failed: {e.Message.Split('\n')[0]}"); }
        }
        // The picker and workspace state sampled every 250 ms (the order of transitions is the evidence, not one read).
        async Task<List<string>> SampleAsync(int ms)
        {
            var seen = new List<string>();
            for (var t = 0; t < ms; t += 250)
            {
                var busy = await page.GetByTestId("ssp-busy").CountAsync();
                var (saving, unsaved) = await StateAsync();
                var line = $"busy={busy} saving={saving} unsaved={unsaved}";
                if (seen.Count == 0 || !seen[^1].EndsWith(line, StringComparison.Ordinal)) seen.Add($"{clock.ElapsedMilliseconds} ms {line}");
                await Task.Delay(250);
            }
            return seen;
        }
        async Task<(string? Saving, string? Unsaved)> StateAsync() =>
            (await page.GetByTestId("ssp").GetAttributeAsync("data-saving"),
             await page.Locator("[data-testid=workspace-save-status]").First.GetAttributeAsync("data-unsaved"));
        // A real click: browsers only ask before unload once the person has interacted with the page.
        async Task ActivateAsync() => await page.GetByTestId("ssp-current").ClickAsync();
        string? dialog = null;
        void OnDialog(object? sender, IDialog d) { dialog = d.Type; _ = dialogMode == "stay" ? d.DismissAsync() : d.AcceptAsync(); }
        page.Dialog += OnDialog;
        try
        {
            // Start: Ordering, saved.
            await s.OpenOverviewAsync(); await openPicker();
            await s.SelectModuleAsync(ordering); await s.WaitForScopeSavedAsync();

            // The workspace itself must be confirmed saved before the held part starts (a debounced auto-save may still be due).
            await Assertions.Expect(page.Locator("[data-testid=workspace-save-status][data-unsaved=false]")).ToHaveCountAsync(1, new() { Timeout = 120000 });

            // H1: choose Shipping with every workspace save held → the picker says «saving» for as long as the request is held.
            await page.RouteAsync(SaveRoutes, Handler);
            await openPicker(); await ActivateAsync();
            var chosenAt = clock.ElapsedMilliseconds;
            await s.SelectModuleAsync(shipping, wait: false);
            var timeline = await SampleAsync(6000);
            timeline.Insert(0, $"{chosenAt} ms choice made");
            var pending = await StateAsync();
            var warningH1 = await page.GetByTestId("ssp-save-warning").CountAsync() > 0 ? await page.GetByTestId("ssp-save-warning").InnerTextAsync() : null;
            List<string> heldNow; lock (outcomes) heldNow = [.. outcomes];
            steps.Add(new { step = "H1 choice with the save held (6 s)", timeline, routes = heldNow, saving = pending.Saving, unsaved = pending.Unsaved, warning = warningH1, savingNote = await page.GetByTestId("ssp-saving").CountAsync() });
            if (held == 0) failures.Add("H1: no workspace save was sent after the choice (nothing to hold)");
            if (pending.Saving != "true") failures.Add($"H1: data-saving={pending.Saving} after 6 s while the save is held");
            if (pending.Unsaved != "true") failures.Add($"H1: workspace data-unsaved={pending.Unsaved} while the save is held");

            // H2: a reload during the pending save asks first; the tester stays (the page keeps running); the save is released → kept after reload.
            // (A real close is H7, the last step: Playwright leaves a page whose close was cancelled half-closed, so nothing can follow it.)
            dialogMode = "stay"; dialog = null;
            var urlBefore = page.Url;
            await page.EvaluateAsync("() => { setTimeout(() => location.reload(), 0); }");
            for (var i = 0; i < 20 && dialog is null; i++) await Task.Delay(250);
            await Task.Delay(1000);
            var stillSaving = await page.GetByTestId("ssp").GetAttributeAsync("data-saving");
            steps.Add(new { step = "H2 reload during the pending save, tester stays", dialog, stayedOnPage = page.Url == urlBefore, stillSaving });
            if (dialog != "beforeunload") failures.Add($"H2: reloading during a pending save showed no leave warning (dialog={dialog ?? "none"})");
            if (stillSaving != "true") failures.Add($"H2: after staying, data-saving={stillSaving} although the save is still held");
            release.SetResult();
            await s.WaitForScopeSavedAsync();
            // The held request may have completed, or the browser may have cancelled it when the close started: either way the page must end in
            // an honest state — saved, or «not saved» with a retry (never «saved» without the server's answer).
            var saved = page.Locator("[data-testid=workspace-save-status][data-unsaved=false]");
            var notSaved = page.Locator("[data-testid=workspace-save-indicator][data-state=Failed], [data-testid=workspace-save-indicator][data-state=Interrupted]");
            await saved.Or(notSaved).First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 }); // the status span is hidden
            var savedAfterStay = await saved.CountAsync() == 1;
            var indicator = await notSaved.CountAsync() > 0 ? await notSaved.First.InnerTextAsync() : null;
            var pickerWarning = await page.GetByTestId("ssp-save-warning").CountAsync() > 0 ? await page.GetByTestId("ssp-save-warning").InnerTextAsync() : null;
            var retried = false;
            if (!savedAfterStay)
            {
                if (pickerWarning is null) failures.Add("H2: the save did not complete but the picker gave no warning");
                await page.GetByTestId("workspace-save-retry").ClickAsync(); // what the person does: Retry in the save notice
                await saved.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 60000 });
                retried = true;
            }
            List<string> afterRelease; lock (outcomes) afterRelease = [.. outcomes];
            dialogMode = "leave";
            var afterStay = await overviewModule();
            steps.Add(new { step = "H2 stayed, save released (retry when not saved), reload", savedAfterStay, indicator, pickerWarning, retried, routes = afterRelease, module = afterStay });
            if (afterStay?.Contains("Shipping", StringComparison.Ordinal) != true) failures.Add($"H2: after staying and the save completing, reload showed «{afterStay}»");

            // H3: choose Ordering with the save held, then RELOAD and accept leaving; the held save never reaches the server.
            release = new TaskCompletionSource(); mode = "abort"; held = 0;
            await openPicker(); await ActivateAsync();
            await s.SelectModuleAsync(ordering, wait: false);
            await Assertions.Expect(page.GetByTestId("ssp-busy")).ToHaveCountAsync(0, new() { Timeout = 120000 });
            var beforeReload = await StateAsync();
            dialogMode = "leave"; dialog = null;
            await page.EvaluateAsync("() => { setTimeout(() => location.reload(), 0); }");
            for (var i = 0; i < 20 && dialog is null; i++) await Task.Delay(250);
            release.SetResult();
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
            var afterLeave = await overviewModule();
            await page.UnrouteAsync(SaveRoutes, Handler);
            var current = await page.GetByTestId("ssp-current").InnerTextAsync();
            steps.Add(new { step = "H3 reload during the pending save, leave accepted", savingBefore = beforeReload.Saving, unsavedBefore = beforeReload.Unsaved, dialog, heldRequests = held, module = afterLeave, current });
            if (dialog != "beforeunload") failures.Add($"H3: reloading during a pending save showed no leave warning (dialog={dialog ?? "none"})");
            // Never a durable claim the server did not confirm: after the reload the page shows what the server holds (Shipping), not the unsaved Ordering.
            if (afterLeave?.Contains("Shipping", StringComparison.Ordinal) != true) failures.Add($"H3: after leaving with an unconfirmed save the page showed «{afterLeave}» (expected the confirmed Shipping)");

            // H4: rapid choices — Ordering, then Shipping as soon as the dropdown is enabled again (the first save may still be pending) → Shipping kept.
            mode = "hold";
            await openPicker();
            await s.SelectModuleAsync(ordering, wait: false);
            await Assertions.Expect(page.GetByTestId("ssp-busy")).ToHaveCountAsync(0, new() { Timeout = 120000 });
            var midRapid = await StateAsync();
            await s.SelectModuleAsync(shipping, wait: false);
            await s.WaitForScopeSavedAsync();
            await Assertions.Expect(page.Locator("[data-testid=workspace-save-status][data-unsaved=false]")).ToHaveCountAsync(1, new() { Timeout = 120000 });
            var afterRapid = await overviewModule();
            steps.Add(new { step = "H4 rapid choices Ordering→Shipping, reload", savingBetween = midRapid.Saving, module = afterRapid });
            if (afterRapid?.Contains("Shipping", StringComparison.Ordinal) != true) failures.Add($"H4: after rapid choices reload showed «{afterRapid}»");

            // H5: a failed save (503) → the saving state ends with the warning; the choice is not claimed as kept.
            mode = "fail"; held = 0;
            lock (outcomes) outcomes.Clear();
            await page.RouteAsync(SaveRoutes, Handler);
            await openPicker();
            var failChosenAt = clock.ElapsedMilliseconds;
            await s.SelectModuleAsync(ordering, wait: false);
            var failTimeline = await SampleAsync(8000);
            failTimeline.Insert(0, $"{failChosenAt} ms choice made");
            await s.WaitForScopeSavedAsync();
            List<string> failRoutes; lock (outcomes) failRoutes = [.. outcomes];
            var warning = await page.GetByTestId("ssp-save-warning").CountAsync() > 0 ? await page.GetByTestId("ssp-save-warning").InnerTextAsync() : null;
            var failedState = await StateAsync();
            await page.UnrouteAsync(SaveRoutes, Handler);
            steps.Add(new { step = "H5 failed save", warning, saving = failedState.Saving, unsaved = failedState.Unsaved, failedRequests = held, timeline = failTimeline, routes = failRoutes });
            if (warning is null) failures.Add("H5: a failed save showed no warning");
            if (failedState.Saving != "false") failures.Add($"H5: data-saving={failedState.Saving} after a failed save");
            if (failedState.Unsaved != "true") failures.Add($"H5: workspace data-unsaved={failedState.Unsaved} after a failed save");

            // H6: in-app navigation after the failure (no reload): the navigation flush saves the still-unsaved choice → kept after a reload.
            await page.Locator("a[href='manual-testing/discover']").First.ClickAsync(); // the «Finn og forstå» tab: an in-app route change
            await page.WaitForURLAsync(u => u.Contains("/manual-testing/discover", StringComparison.Ordinal), new() { Timeout = 60000, WaitUntil = WaitUntilState.Commit });
            await Assertions.Expect(page.Locator("[data-testid=workspace-save-status][data-unsaved=false]")).ToHaveCountAsync(1, new() { Timeout = 120000 });
            var afterNavigation = await overviewModule();
            steps.Add(new { step = "H6 in-app navigation saves the unsaved choice, then reload", module = afterNavigation });
            if (afterNavigation?.Contains("Ordering", StringComparison.Ordinal) != true) failures.Add($"H6: after in-app navigation the reload showed «{afterNavigation}»");

            // H7: the tester CLOSES the tab while the choice (Shipping) is still being saved and confirms leaving. Whether the request in flight still
            // reaches the server is the browser's business (Chromium resumes a paused request when its page closes); the invariant is that the
            // reopened app shows EXACTLY the module the server holds — read from the server before reopening — never a local guess.
            await Assertions.Expect(page.Locator("[data-testid=workspace-save-status][data-unsaved=false]")).ToHaveCountAsync(1, new() { Timeout = 120000 });
            release = new TaskCompletionSource(); mode = "abort"; held = 0;
            await page.RouteAsync(SaveRoutes, Handler);
            await openPicker(); await ActivateAsync();
            await s.SelectModuleAsync(shipping, wait: false);
            await Assertions.Expect(page.Locator("[data-testid=ssp][data-saving=true]")).ToHaveCountAsync(1, new() { Timeout = 30000 });
            dialogMode = "leave"; dialog = null;
            var context = page.Context;
            await page.CloseAsync(new() { RunBeforeUnload = true });
            for (var i = 0; i < 40 && !page.IsClosed; i++) await Task.Delay(250);
            release.TrySetResult();
            var reopened = await context.NewPageAsync();
            var serverModule = await ServerModuleFocusAsync(reopened);
            await reopened.GotoAsync(page.Url.Length > 0 ? new Uri(new Uri(page.Url), "/manual-testing").ToString() : "about:blank", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
            // A module was chosen before the tab closed: the reopened page shows it (or, with no module on the server, asks for one — the check below says which).
            await reopened.GetByTestId("mto-kpis").Or(reopened.GetByTestId("mto-scope-invalid")).Or(ModuleFirstSteps.ChooseModuleNotice(reopened)).First.WaitForAsync(new() { Timeout = 180000 });
            var toggle = reopened.Locator("summary", new() { HasTextString = "Velg modul og spesifikasjon" });
            if (!await reopened.GetByTestId("ssp-module").IsVisibleAsync() && await toggle.CountAsync() > 0) await toggle.First.ClickAsync();
            var afterClose = await reopened.GetByTestId("ssp-module").EvaluateAsync<string>("s => s.options[s.selectedIndex]?.textContent.trim() ?? ''");
            steps.Add(new { step = "H7 tab closed during the pending save (leave confirmed), reopened", dialog, closed = page.IsClosed, heldRequests = held, serverModule, module = afterClose });
            if (dialog != "beforeunload") failures.Add($"H7: closing during a pending save showed no leave warning (dialog={dialog ?? "none"})");
            if (serverModule is null) failures.Add("H7: the server's module focus could not be read");
            else if (afterClose?.StartsWith(serverModule, StringComparison.Ordinal) != true) failures.Add($"H7: reopened, the app showed «{afterClose}» but the server holds «{serverModule}»");
        }
        finally
        {
            page.Dialog -= OnDialog;
            release.TrySetResult();
            if (!page.IsClosed) { try { await page.UnrouteAllAsync(new() { Behavior = UnrouteBehavior.IgnoreErrors }); } catch (PlaywrightException) { } }
            dialogMode = "leave";
        }
        return failures;
    }

    /// <summary>The module focus the SERVER holds for the current workspace (current-state → bootstrap manifest → sddLifecycle.ModuleFocus).</summary>
    private async Task<string?> ServerModuleFocusAsync(IPage page)
    {
        var state = await TestOverviewCaseSeeding.GetAsync<JsonElement>(host, page, "api/workspace-persistence/current-state");
        if (!TryGet(state, "currentWorkspaceId", out var id) || id.ValueKind != JsonValueKind.String) return null;
        var boot = await TestOverviewCaseSeeding.GetAsync<JsonElement>(host, page, $"api/workspace-persistence/bootstrap/{id.GetString()}");
        if (!TryGet(boot, "sddLifecycleJson", out var raw) || raw.ValueKind != JsonValueKind.String) return null;
        using var lifecycle = JsonDocument.Parse(raw.GetString()!);
        if (!TryGet(lifecycle.RootElement, "moduleFocus", out var focus) || focus.ValueKind != JsonValueKind.Array) return null;
        var last = focus.EnumerateArray().LastOrDefault();
        return last.ValueKind == JsonValueKind.Object && TryGet(last, "module", out var m) ? m.GetString() : null;
    }

    private static bool TryGet(JsonElement e, string name, out JsonElement value)
    {
        value = default;
        if (e.ValueKind != JsonValueKind.Object) return false;
        foreach (var p in e.EnumerateObject()) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
        return false;
    }

}

