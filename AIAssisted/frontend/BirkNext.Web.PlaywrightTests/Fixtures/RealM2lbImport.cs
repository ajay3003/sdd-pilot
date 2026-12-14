using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// 2026-12-12 (final hardening): the real M2LB import (M2LB.zip + component ZIPs such as M2LB.Common.zip) through Project Sources, as a tester does
/// it — «Importer fra mappe», the project chip, the component chips, «Importer». Shared by the real-data journeys written after journey B (which
/// keeps its own copy, with its step log). M2LB may already be imported by an earlier class in the same database: then it is chosen explicitly.
/// </summary>
public static class RealM2lbImport
{
    public const string ArchiveVariable = "BIRKNEXT_M2LB_MANUAL_ARCHIVE";
    public const string ComponentsVariable = "BIRKNEXT_M2LB_COMPONENT_ARCHIVES";

    /// <summary>Copies the archives to <paramref name="folder"/>, registers the folder as the M2LB project source and imports it. Returns the queue states.</summary>
    public static async Task<string[]> ImportAsync(IPage page, string folder)
    {
        var archive = Environment.GetEnvironmentVariable(ArchiveVariable)!;
        var components = (Environment.GetEnvironmentVariable(ComponentsVariable) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        File.Exists(archive).Should().BeTrue($"{ArchiveVariable} names the real M2LB archive");
        Directory.CreateDirectory(folder);
        File.Copy(archive, Path.Combine(folder, "M2LB.zip"), true);
        var names = new List<string>();
        foreach (var c in components)
        {
            var name = Regex.Replace(Path.GetFileNameWithoutExtension(c), @"\s*\(\d+\)$", "");
            names.Add(name);
            File.Copy(c, Path.Combine(folder, name + ".zip"), true);
        }
        var definition = new
        {
            project = new
            {
                key = "m2lb", projectName = "M2LB", folder,
                sources = new object[] { new { name = "M2LB", kind = "Project", zipFile = "M2LB.zip", roles = new[] { "PrimaryApplicationSource" }, specFormat = "SpecKit" } }
                    .Concat(names.Select(n => (object)new { name = n, kind = "Component", zipFile = n + ".zip", roles = new[] { "SupportingSource" }, specFormat = "SpecKit" })).ToArray(),
            },
        };
        var saved = await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/project-sources/m2lb", new()
        {
            DataString = JsonSerializer.Serialize(definition),
            Headers = new Dictionary<string, string> { ["Content-Type"] = "application/json", ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" },
        });
        saved.Ok.Should().BeTrue(await saved.TextAsync());
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("pi-header-folder").ClickAsync();
        await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
        if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync("m2lb");
        var m2lbChip = page.Locator("[data-testid=psi-chip][data-file='M2LB.zip']");
        await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
        await page.WaitForTimeoutAsync(1000);
        if (await m2lbChip.GetAttributeAsync("aria-pressed") != "true") await m2lbChip.ClickAsync();
        await Assertions.Expect(m2lbChip).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 30000 });
        if (names.Count > 0)
        {
            await page.Locator("[data-testid=psi-tabs] [data-key=Component]").ClickAsync();
            foreach (var n in names)
            {
                var chip = page.Locator($"[data-testid=psi-chip][data-file='{n}.zip']");
                await Assertions.Expect(chip).ToHaveAttributeAsync("data-found", "true", new() { Timeout = 30000 });
                if (await chip.GetAttributeAsync("aria-pressed") != "true") await chip.ClickAsync();
            }
        }
        await page.GetByTestId("psi-import").ClickAsync();
        await Assertions.Expect(page.GetByTestId("psi-done")).ToBeVisibleAsync(new() { Timeout = 1200000 });
        var states = await page.GetByTestId("psi-queue-item").EvaluateAllAsync<string[]>("is => is.map(i => i.dataset.file + '=' + i.dataset.state)");
        states.Should().OnlyContain(s => s.EndsWith("=Imported") || s.EndsWith("=ImportedWithNotes") || s.EndsWith("=AlreadyImported"), "imported (a real ZIP may carry notes, 2026-12-13 status honesty) or already imported");
        await page.GetByTestId("psi-close").ClickAsync();
        await MakeCurrentAsync(page);
        await UseAsAnalysisBaselineAsync(page);
        return states;
    }

    /// <summary>
    /// 2026-12-14 (full run, one shared database): the real M2LB.zip as M2LB's analysis baseline (Kildeversjoner → «Use as analysis baseline»),
    /// when another version is. Other journeys import other versions of the same application on purpose (StoryStatusRealM2lbTests: two small cuts
    /// of M2LB; TesterJourneysRealM2lbTests: a changed copy), and a new version imported «as current» becomes the baseline. Importing the real
    /// M2LB.zip again is then «Allerede importert» and changes nothing, so every later real-M2LB journey read the cut: Finn og forstå found no
    /// SkoleService scenario, Testoversikt's chosen specification was not in its source basis, the environment's project had no main version to
    /// bind, and Pipeline Review fell back to another project's snapshot. Choosing the analysed version is the tester's own, explicit step
    /// (the product says «Velg kildeversjon under Kildeversjoner»); nothing happens when the real M2LB.zip already is the version in use.
    /// </summary>
    public static async Task UseAsAnalysisBaselineAsync(IPage page)
    {
        var archive = Environment.GetEnvironmentVariable(ArchiveVariable)!;
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(archive)));
        var headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };
        var response = await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/source-context", new() { Headers = headers });
        response.Ok.Should().BeTrue(await response.TextAsync());
        using var context = JsonDocument.Parse(await response.TextAsync());
        static JsonElement? Prop(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object ? e.EnumerateObject().Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Select(p => (JsonElement?)p.Value).FirstOrDefault() : null;
        var real = (Prop(context.RootElement, "Sources") is { ValueKind: JsonValueKind.Array } sources ? sources.EnumerateArray().ToList() : [])
            .SelectMany(s => (Prop(s, "Snapshots") is { ValueKind: JsonValueKind.Array } versions ? versions.EnumerateArray().ToList() : [])
                .Select(v => (Key: Prop(s, "RepositoryKey")?.GetString(), Count: Prop(s, "SnapshotCount")?.GetInt32() ?? 0, Id: Prop(v, "SnapshotId")?.GetString(),
                    Sha: Prop(v, "ArchiveSha256")?.GetString(), Used: Prop(v, "UsedForAnalysis")?.GetBoolean() == true)))
            .Where(v => string.Equals(v.Sha, sha, StringComparison.OrdinalIgnoreCase)).ToList();
        real.Should().NotBeEmpty("the real M2LB.zip is imported before it is chosen as the analysis baseline");
        if (real.Any(v => v.Used)) return;
        var (key, _, id, _, _) = real.OrderByDescending(v => v.Count).First();

        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/sources", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var source = page.Locator($"[data-testid=scp-source][data-key='{key!.Replace("'", "\\'")}']");
        await page.Locator("[data-testid=scp-expand], [data-testid=scp-source]").First.WaitForAsync(new() { Timeout = 120000 });
        if (await page.GetByTestId("scp-expand").IsVisibleAsync()) await page.GetByTestId("scp-expand").ClickAsync();
        await Assertions.Expect(source).ToBeVisibleAsync(new() { Timeout = 60000 });
        var toggle = source.GetByTestId("scp-source-toggle");
        if (await toggle.GetAttributeAsync("aria-expanded") != "true") await toggle.ClickAsync();
        var version = source.Locator($"[data-testid=scp-snapshot][data-snapshot='{id}']");
        await version.GetByTestId("scp-select").ClickAsync();
        await Assertions.Expect(version).ToHaveAttributeAsync("data-used", "true", new() { Timeout = 60000 });
        await Assertions.Expect(version.GetByTestId("scp-baseline-badge")).ToBeVisibleAsync();
    }

    /// <summary>
    /// 2026-12-14: whether the saved workspace has an import bound to the application named M2LB — the same rule Project Sources uses to leave
    /// the project ZIP unselected (ProjectSourcesQueue.ImportedProject). The current project alone cannot tell: after other classes in the same
    /// database it is their own project while M2LB is still imported.
    /// </summary>
    public static async Task<bool> ApplicationImportedAsync(IPage page, string applicationName = "M2LB")
    {
        var headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };
        var state = await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/workspace-persistence/current-state", new() { Headers = headers });
        state.Ok.Should().BeTrue(await state.TextAsync());
        using var current = JsonDocument.Parse(await state.TextAsync());
        if (!current.RootElement.TryGetProperty("currentWorkspaceId", out var id) || id.ValueKind != JsonValueKind.String) return false;
        var load = await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/workspace-persistence/load/{id.GetString()}", new() { Headers = headers });
        load.Ok.Should().BeTrue(await load.TextAsync());
        using var workspace = JsonDocument.Parse(await load.TextAsync());
        if (!workspace.RootElement.TryGetProperty("sddLifecycleJson", out var json) || json.ValueKind != JsonValueKind.String) return false;
        using var lifecycle = JsonDocument.Parse(json.GetString()!);
        static JsonElement? Prop(JsonElement e, string name) =>
            e.ValueKind == JsonValueKind.Object ? e.EnumerateObject().Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Select(p => (JsonElement?)p.Value).FirstOrDefault() : null;
        var ids = (Prop(lifecycle.RootElement, "Applications") is { ValueKind: JsonValueKind.Array } apps ? apps.EnumerateArray().ToList() : [])
            .Where(a => string.Equals(Prop(a, "Name")?.GetString(), applicationName, StringComparison.OrdinalIgnoreCase)).Select(a => Prop(a, "Id")?.GetString()).ToHashSet();
        return Prop(lifecycle.RootElement, "ProjectImports") is { ValueKind: JsonValueKind.Array } imports
            && imports.EnumerateArray().Any(i => ids.Contains(Prop(i, "ApplicationId")?.GetString()));
    }

    /// <summary>
    /// M2LB as the current project. An archive that was already imported (queue state AlreadyImported) does not become current by importing it
    /// again (observed 2026-12-12, after other classes had imported their own projects into the same database): the tester then opens it with
    /// «Vis denne pakken» on its row under «Tidligere importerte pakker og kilder». Since 2026-12-13 the queue itself shows the earlier import of a
    /// project ZIP that was already imported (ProjectSourcesQueue.ImportToShowAfter); this stays as the tester's own check and fallback.
    /// </summary>
    public static async Task MakeCurrentAsync(IPage page)
    {
        // The import's own name, not its application: a synthetic import of M2LB's service folders (PipelineReviewSecurity's PwPipe…) belongs to
        // application M2LB too, and its «Prosjekt» line also reads «M2LB» (observed 2026-12-12 — journey B then ran on PwPipe's import).
        var name = new System.Text.RegularExpressions.Regex("^\\s*M2LB\\s*$");
        var current = page.GetByTestId("pi-current-name");
        var alreadyCurrent = false;
        try { await Assertions.Expect(current).ToHaveTextAsync(name, new() { Timeout = 20000 }); alreadyCurrent = true; }
        catch (PlaywrightException) { }
        if (!alreadyCurrent)
        {
            var row = page.GetByTestId("pi-previous-row").Filter(new() { Has = page.Locator("[data-testid=pi-previous-name]", new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^\\s*M2LB\\s*$") }) }).First;
            await row.GetByTestId("pi-previous-use").ClickAsync(new() { Timeout = 60000 });
            await Assertions.Expect(current).ToHaveTextAsync(name, new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("pi-current-application")).ToContainTextAsync("M2LB");
        }
        // 2026-12-13 (full run, SeededTestplansInToolsRealM2lbTests): the choice of the current project is part of the workspace, which saves
        // itself shortly after. The journeys then open the next page by address (a new page load reads the SAVED workspace), so going on before
        // the save showed the previous project again (PwStories…, «Ingen teknisk testplan ennå»), or the save guard aborted the navigation. Wait,
        // as a tester would, until nothing is unsaved.
        await Assertions.Expect(page.GetByTestId("workspace-save-status")).ToHaveAttributeAsync("data-unsaved", "false", new() { Timeout = 120000 });
    }

    /// <summary>Switches to the Technical Testing workspace and returns the id of the testplan named <paramref name="planName"/> on Testplaner.</summary>
    public static async Task<string> TechnicalPlanIdAsync(IPage page, string planName)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("mt-plan").First).ToBeVisibleAsync(new() { Timeout = 300000 });
        // The import leaves Manual Testing selected; switching opens the Technical Testing overview, so Testplaner is opened again.
        await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
        await page.WaitForTimeoutAsync(500);
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("mt-plan").First).ToBeVisibleAsync(new() { Timeout = 120000 });
        for (var i = 0; i < 20 && await page.GetByTestId("mt-plans-more").CountAsync() > 0 && await page.GetByTestId("mt-plans-more").IsEnabledAsync(); i++)
        {
            await page.GetByTestId("mt-plans-more").ClickAsync();
            await page.WaitForTimeoutAsync(400);
        }
        var row = page.Locator("[data-testid=mt-plan]", new() { HasText = planName }).First;
        await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 60000 });
        return (await row.GetAttributeAsync("data-plan"))!;
    }
}
