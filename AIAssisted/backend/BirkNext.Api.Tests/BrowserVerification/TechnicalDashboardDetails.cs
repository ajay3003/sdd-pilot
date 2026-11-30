using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Teknisk testoversikt since the Technical Testing UI review (2026-11-30): four primary figures and one next step are visible; every detailed figure
/// (the «ttd-kpi» tiles and their drill links, unchanged) lies under the collapsed «Vis flere detaljer». A journey that reads or clicks a detailed
/// figure first waits for the dashboard to have loaded and opens that section — the figures and their values are the same, only folded.
/// </summary>
public static class TechnicalDashboardDetails
{
    /// <summary>Waits until Teknisk testoversikt has loaded (primary figures, an error, a scope problem or «ikke beregnet»), then opens the details.</summary>
    public static async Task WaitAsync(IPage page, float timeout = 180000)
    {
        await page.GetByTestId("ttd-primary-row").Or(page.GetByTestId("ttd-error")).Or(page.GetByTestId("ttd-no-discovery")).Or(page.GetByTestId("ttd-scope-invalid"))
            .First.WaitForAsync(new() { Timeout = timeout });
        await OpenAsync(page);
    }

    /// <summary>Opens «Vis flere detaljer» when it is there and closed (a new render closes it again).</summary>
    public static async Task OpenAsync(IPage page)
    {
        var more = page.GetByTestId("ttd-more");
        if (await more.CountAsync() == 0) return;
        if (await more.First.GetAttributeAsync("open") is null) await more.First.Locator("summary").ClickAsync();
        await page.Locator("[data-testid=ttd-more][open]").First.WaitForAsync(new() { Timeout = 30000 });
    }
}
