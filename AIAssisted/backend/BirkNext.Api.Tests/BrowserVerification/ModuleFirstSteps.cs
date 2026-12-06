using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Since d970608a (2026-12-06) Testoversikt and Finn og forstå — in Manual Testing and, through the same page, in Technical Testing — read nothing
/// for a project with modules until a module or «Alle moduler» is chosen; the choice of «Alle moduler» lasts only for the app session. Journeys
/// written for the whole project choose «Alle moduler» through the real picker when the page asks, which is what they read before.
/// </summary>
internal static class ModuleFirstSteps
{
    private const string AllModules = "(all-modules)";

    /// <summary>The page's «choose a module» notice (Testoversikt or Finn og forstå).</summary>
    public static ILocator ChooseModuleNotice(IPage page) => page.GetByTestId("mto-choose-module").Or(page.GetByTestId("mtd-choose-module"));

    /// <summary>When the page waits for a module: chooses «Alle moduler» in the picker. Returns whether it did.</summary>
    public static async Task<bool> ChooseAllModulesIfAskedAsync(IPage page)
    {
        if (await ChooseModuleNotice(page).CountAsync() == 0) return false;
        var select = page.GetByTestId("ssp-module");
        if (!await select.IsVisibleAsync())
        {
            var toggle = page.Locator("summary", new() { HasTextString = "Velg modul og spesifikasjon" });
            if (await toggle.CountAsync() > 0) await toggle.First.ClickAsync();
        }
        await select.SelectOptionAsync(AllModules);
        await Assertions.Expect(ChooseModuleNotice(page)).ToHaveCountAsync(0, new() { Timeout = 60000 });
        return true;
    }

    /// <summary>
    /// Opens a page (Testoversikt) and, when it asks for a module, chooses «Alle moduler» — so a wait for the overview request (which the page
    /// makes only once a module or «Alle moduler» is chosen) is met as before d970608a.
    /// </summary>
    public static async Task<IResponse?> GotoChoosingAllModulesAsync(IPage page, string url, PageGotoOptions? options = null)
    {
        var response = await page.GotoAsync(url, options);
        var ready = page.GetByTestId("mto-kpis").Or(page.GetByTestId("mto-scope-invalid")).Or(page.GetByTestId("mto-error")).Or(page.GetByTestId("mto-scope-error"))
            .Or(page.GetByTestId("mtd"));
        try { await ready.Or(ChooseModuleNotice(page)).First.WaitForAsync(new() { Timeout = 120000 }); }
        catch (TimeoutException) { return response; } // not a Testoversikt page in this state: the caller's wait decides
        await ChooseAllModulesIfAskedAsync(page);
        return response;
    }

    /// <summary>Waits for <paramref name="ready"/>; when the page asks for a module first, chooses «Alle moduler» and waits again.</summary>
    public static async Task WaitChoosingAllModulesAsync(IPage page, ILocator ready, float timeout)
    {
        await ready.Or(ChooseModuleNotice(page)).First.WaitForAsync(new() { Timeout = timeout });
        if (await ChooseAllModulesIfAskedAsync(page)) await ready.First.WaitForAsync(new() { Timeout = timeout });
    }
}
