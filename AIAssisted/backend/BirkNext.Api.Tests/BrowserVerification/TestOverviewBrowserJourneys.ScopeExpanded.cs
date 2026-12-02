using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// B27 (2026-12-02): «Velg modul og spesifikasjon» is expanded on entry to Testoversikt and Finn og forstå and after a reload; the tester can fold
/// and unfold it, and a fold is not undone by the page updating; the module choice is the same on both pages; another project lists its own
/// modules. Evidence: b27-*.png.
/// </summary>
public sealed partial class TestOverviewBrowserJourneys
{
    private ILocator Choose => _s.Page.GetByTestId("ssp-choose");

    private async Task<bool> ChooseOpenAsync() => await Choose.EvaluateAsync<bool>("d => d.open");

    [IsolatedBrowserFact]
    public async Task B27_the_module_and_specification_choice_is_expanded_on_both_pages_foldable_and_shared()
    {
        _name = "B27";
        var page = _s.Page;
        var billing = A.ModuleKey("Billing");

        // Testoversikt: a module chosen, then a reload — the section is open on entry.
        await _s.SelectModuleAsync(billing);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await _s.WaitForFiguresAsync();
        (await ChooseOpenAsync()).Should().BeTrue("Testoversikt: expanded after a reload");
        await Assertions.Expect(page.GetByTestId("ssp-module")).ToBeVisibleAsync();
        (await page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(billing);
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, "b27-1-testoversikt.png") });

        // Fold by hand; the page updating («Oppdater») does not reopen it; unfold again.
        await Choose.Locator("summary").ClickAsync();
        (await ChooseOpenAsync()).Should().BeFalse("folded by the tester");
        await Assertions.Expect(page.GetByTestId("ssp-module")).ToBeHiddenAsync();
        if (await page.GetByTestId("mto-refresh").CountAsync() > 0)
        {
            await page.GetByTestId("mto-refresh").ClickAsync();
            await _s.WaitForFiguresAsync();
        }
        (await ChooseOpenAsync()).Should().BeFalse("a page update never reopens a section the tester folded");
        await Choose.Locator("summary").ClickAsync();
        (await ChooseOpenAsync()).Should().BeTrue("unfolded again");

        // Finn og forstå: open on entry, the same module.
        await page.Locator("[data-testid=twh-stage][data-stage=discover]").ClickAsync();
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 180000 });
        await Choose.WaitForAsync(new() { Timeout = 120000 });
        (await ChooseOpenAsync()).Should().BeTrue("Finn og forstå: expanded on entry");
        (await page.GetByTestId("ssp-module").InputValueAsync()).Should().Be(billing, "the module chosen on Testoversikt");
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, "b27-2-finn-og-forsta.png") });
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 180000 });
        await Choose.WaitForAsync(new() { Timeout = 120000 });
        (await ChooseOpenAsync()).Should().BeTrue("Finn og forstå: expanded after a reload");

        // A choice made in Finn og forstå is the one Testoversikt shows.
        // Finn og forstå shows no Testoversikt figures: wait for the choice to be saved, not for figures.
        await _s.SelectModuleAsync(null, wait: false);
        await _s.WaitForScopeSavedAsync();
        await _s.OpenOverviewAsync();
        (await ChooseOpenAsync()).Should().BeTrue();
        (await page.GetByTestId("ssp-module").InputValueAsync()).Should().Be("(all-modules)", "the choice made in Finn og forstå");

        // Another project: its own modules (none of Aurora's).
        await _s.UseAsync(B);
        await _s.OpenOverviewAsync();
        var options = (await _s.OptionsAsync("ssp-module")).Select(o => o.Value).ToList();
        B.Modules.Should().NotBeEmpty("fixture premise: Borealis has modules");
        options.Should().Contain(B.Modules.Select(B.ModuleKey));
        options.Should().NotContain(billing, "the modules are refreshed for the new project");
        (await ChooseOpenAsync()).Should().BeTrue();
        await _s.UseAsync(A);
        Clean();
    }
}
