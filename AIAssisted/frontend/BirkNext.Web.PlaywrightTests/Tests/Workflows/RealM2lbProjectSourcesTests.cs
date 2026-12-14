using System.Text.Json;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 real acceptance (user: «Make sure in import we import M2LB as main application and components and see all are included in modules
/// combobox.. select different modules, filters etc»). Opt-in: BIRKNEXT_M2LB_MANUAL_ARCHIVE (the M2LB ZIP) and BIRKNEXT_M2LB_COMPONENT_ARCHIVES
/// (component ZIPs, «;»-separated, e.g. M2LB.Common). Project Sources imports M2LB first and then its components in one go from a local folder; the
/// project is current; «Modul» in Finn og forstå lists M2LB's modules (and a component's, when it has a specification); choosing modules changes
/// the scenarios; the filters (Manuell/Teknisk/Alle, search, priority) narrow the list and «Nullstill» restores it. Nothing leaves the machine.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class RealM2lbProjectSourcesTests(ITestOutputHelper output) : IAsyncLifetime
{
    public const string ComponentsVariable = "BIRKNEXT_M2LB_COMPONENT_ARCHIVES";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-m2lb-sources-" + Guid.NewGuid().ToString("N")[..8]);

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

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task M2LB_and_its_components_import_in_one_go_and_the_modules_and_filters_work()
    {
        var archive = Environment.GetEnvironmentVariable(RealM2lbManualTestingTests.ArchiveVariable)!;
        var components = Environment.GetEnvironmentVariable(ComponentsVariable)!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        File.Exists(archive).Should().BeTrue();
        components.Should().OnlyContain(c => File.Exists(c));
        Directory.CreateDirectory(_folder);
        Directory.CreateDirectory(Shots);
        // The folder holds the ZIPs under their usual names (a download is often «M2LB (11).zip»).
        File.Copy(archive, Path.Combine(_folder, "M2LB.zip"));
        var componentNames = new List<string>();
        foreach (var c in components)
        {
            var name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(c), @"\s*\(\d+\)$", "");
            componentNames.Add(name);
            File.Copy(c, Path.Combine(_folder, name + ".zip"));
        }

        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            // 0. M2LB's project sources point at the folder (the seeded definition's own folder, I:\…, is not mounted here).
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

            // 1. Import from folder: M2LB preselected, every component chosen, the project first.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/project-import", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("pi-header-folder").ClickAsync();
            await Assertions.Expect(page.GetByTestId("psi-tabs")).ToBeVisibleAsync(new() { Timeout = 60000 });
            if (await page.GetByTestId("psi-project").CountAsync() > 0) await page.GetByTestId("psi-project").SelectOptionAsync("m2lb");
            // The project ZIP is preselected only while the project is not imported yet; in the full run an earlier class (real-m2lb) has
            // imported M2LB, so the tester chooses it (the queue then says AlreadyImported or Imported).
            var projectChip = page.Locator("[data-testid=psi-chip][data-file='M2LB.zip']");
            // 2026-12-14 (full run): «imported» is read the way the dialog reads it — an import bound to application M2LB in the saved workspace;
            // the current project line said another class's project while M2LB was imported, so the journey expected a preselection that is
            // (rightly) not made.
            var m2lbImported = await RealM2lbImport.ApplicationImportedAsync(page);
            await Assertions.Expect(projectChip).ToHaveAttributeAsync("aria-pressed", m2lbImported ? "false" : "true", new() { Timeout = 30000 });
            if (m2lbImported) await projectChip.ClickAsync();
            await Assertions.Expect(projectChip).ToHaveAttributeAsync("aria-pressed", "true");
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
            output.WriteLine("Queue: " + string.Join(" | ", states));
            states.Should().HaveCount(1 + componentNames.Count);
            states[0].Should().StartWith("M2LB.zip=", "the project is imported first");
            states.Should().OnlyContain(s => s.EndsWith("=Imported") || s.EndsWith("=ImportedWithNotes") || s.EndsWith("=AlreadyImported"), "imported (a real ZIP may carry notes, 2026-12-13 status honesty) or already imported");
            await page.GetByTestId("psi-close").ClickAsync();
            // 2026-12-14 (rerun in a shared database): with every ZIP «Allerede importert» and the earlier import not recorded in this workspace,
            // the queue rightly leaves the current project as it was (ProjectSourcesQueue.ImportToShowAfter) — here PwPipe…, a synthetic import
            // that also belongs to application M2LB, so «pi-current-application» said M2LB while Finn og forstå showed PwPipe's scenarios. The
            // tester opens M2LB under «Tidligere importerte pakker og kilder» when it is not current; the import's own name must be M2LB.
            await RealM2lbImport.MakeCurrentAsync(page);
            // Known gaps 2026-12-14: the real M2LB.zip is the analysis baseline too (another journey may have made a cut of M2LB the baseline).
            await RealM2lbImport.UseAsAnalysisBaselineAsync(page);

            // 2. Finn og forstå: «Modul» lists M2LB's modules (and every component that has a specification).
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var module = page.GetByTestId("ssp-module");
            await Assertions.Expect(module).ToBeVisibleAsync(new() { Timeout = 300000 });
            var options = await module.Locator("option").EvaluateAllAsync<string[][]>("os => os.map(o => [o.value, o.textContent.trim()])");
            output.WriteLine("Modul: " + string.Join(" | ", options.Select(o => $"{o[1]} [{o[0]}]")));
            var real = options.Where(o => o[0] is { Length: > 0 } v && !v.StartsWith('(')).ToList();
            real.Count.Should().BeGreaterThanOrEqualTo(6, "M2LB's services each have their specifications");
            foreach (var service in new[] { "SkoleService", "AutorisasjonService", "Frontend" })
                real.Should().Contain(o => o[1].Contains(service), $"{service} is one of M2LB's modules");
            foreach (var n in componentNames)
                output.WriteLine(real.Any(o => o[0].StartsWith($"[{n}]")) ? $"{n}: listed as a module" : $"{n}: not in «Modul» (no specification document in its ZIP; listed only in Prosjektkilder and Dependency Review)");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "real-m2lb-modules.png"), FullPage = true });

            // 3. Different modules give different scenarios.
            var counts = new Dictionary<string, string>();
            foreach (var choice in real.Where(o => o[1].Contains("SkoleService") || o[1].Contains("AutorisasjonService")).Take(2))
            {
                await module.SelectOptionAsync(choice[0]);
                await SyntheticProjects.ChooseSpecificationAsync(page);
                await page.Locator("[data-testid=mtd][aria-busy=false]").WaitForAsync(new() { Timeout = 300000 });
                var visible = await page.GetByTestId("mtd-visible").InnerTextAsync();
                counts[choice[1]] = visible;
                output.WriteLine($"{choice[1]}: {visible}");
            }
            counts.Values.Distinct().Count().Should().Be(counts.Count, "each module shows its own scenarios");

            // 4. Filters narrow the list and say so; «Nullstill» restores it.
            var before = await page.GetByTestId("mtd-visible").InnerTextAsync();
            await page.Locator("[data-testid=mtd-kind-view-option][data-view=All]").ClickAsync();
            var all = await page.GetByTestId("mtd-visible").InnerTextAsync();
            output.WriteLine($"Manuell: {before} · Alle: {all}");
            await page.GetByTestId("mtd-search").FillAsync("zzz-ingen-treff-zzz");
            await Assertions.Expect(page.GetByTestId("mtd-visible")).ToContainTextAsync("Viser 0 av", new() { Timeout = 30000 });
            await page.GetByTestId("mtd-search").FillAsync("");
            if (await page.GetByTestId("mtd-filter-priority").CountAsync() > 0)
            {
                var priorities = await page.GetByTestId("mtd-filter-priority").Locator("option").EvaluateAllAsync<string[]>("os => os.map(o => o.value).filter(v => v)");
                if (priorities.Length > 0)
                {
                    // 2026-12-14: priority (like status) is a dropdown on the toolbar row and says so there; since 2026-12-01 (d3e8feca) only the
                    // filters behind «Flere filtre» become «Aktive filtre» chips. The filter is said by the dropdown's value and «Nullstill filtre».
                    await page.GetByTestId("mtd-filter-priority").SelectOptionAsync(priorities[0]);
                    await Assertions.Expect(page.GetByTestId("mtd-filter-priority")).ToHaveValueAsync(priorities[0], new() { Timeout = 30000 });
                    await Assertions.Expect(page.GetByTestId("mtd-reset-filters")).ToBeVisibleAsync(new() { Timeout = 30000 });
                    await Assertions.Expect(page.GetByTestId("mtd-visible")).Not.ToHaveTextAsync(all, new() { Timeout = 30000 });
                    output.WriteLine($"Prioritet {priorities[0]}: {await page.GetByTestId("mtd-visible").InnerTextAsync()}");
                }
            }
            if (await page.GetByTestId("mtd-reset-filters").CountAsync() > 0)
            {
                await page.GetByTestId("mtd-reset-filters").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mtd-filter-chip")).ToHaveCountAsync(0, new() { Timeout = 30000 });
                await Assertions.Expect(page.GetByTestId("mtd-reset-filters")).ToHaveCountAsync(0, new() { Timeout = 30000 });
                await Assertions.Expect(page.GetByTestId("mtd-visible")).ToHaveTextAsync(all, new() { Timeout = 30000 });
                if (await page.GetByTestId("mtd-filter-priority").CountAsync() > 0)
                    await Assertions.Expect(page.GetByTestId("mtd-filter-priority")).ToHaveValueAsync("");
            }
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "real-m2lb-filters.png"), FullPage = true });

            // 5. The components came with M2LB: M2LB.Common's seeded Renovate testplan is in Teknisk testing → Testplaner.
            if (componentNames.Any(n => n.Equals("M2LB.Common", StringComparison.OrdinalIgnoreCase)))
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                // 2026-12-14: M2LB has 14 technical testplans and the list shows the first 8 («Vis 6 flere»); the tester searches for the plan.
                await page.GetByTestId("mt-plans-search").FillAsync("M2LB.Common – Renovate", new() { Timeout = 300000 });
                await Assertions.Expect(page.Locator("[data-testid=mt-plan]", new() { HasText = "M2LB.Common – Renovate" }).First).ToBeVisibleAsync(new() { Timeout = 300000 });
            }

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "real-m2lb-sources-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally { await page.CloseAsync(); }
    }
}
