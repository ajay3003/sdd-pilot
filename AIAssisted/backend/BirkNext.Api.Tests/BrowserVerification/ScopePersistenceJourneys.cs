using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit;
using T = BirkNext.Api.Tests.BrowserVerification.TechnicalTestingFixture;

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
            await s.ImportArchiveAsync(T.Name, T.Archive(T.App), withSource: true);
            var ordering = T.App.ModuleKey("Ordering");

            async Task<string?> OverviewModuleAsync() { await s.OpenOverviewAsync(); await OpenPicker(); return await s.SelectedTextAsync("ssp-module"); }
            async Task<string?> TechnicalScopeAsync()
            {
                await page.GotoAsync($"{host.WebUrl}/technical-testing", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
                await page.GetByTestId("ttd-kpi").Or(page.GetByTestId("ttd-no-discovery")).Or(page.GetByTestId("ttd-error")).First.WaitForAsync(new() { Timeout = 180000 });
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

            Directory.CreateDirectory(host.EvidenceDirectory);
            await File.WriteAllTextAsync(Path.Combine(host.EvidenceDirectory, "scope-persistence.json"), JsonSerializer.Serialize(steps, new JsonSerializerOptions { WriteIndented = true }));
            technicalDocument.Should().Be("Dokument Eridanus/Ordering/specs/001-orders/spec.md", "a saved pack choice (its only document) is kept across reload");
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
}
