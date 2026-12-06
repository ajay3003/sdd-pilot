using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// B28/B29 (2026-12-02, user reports): «Forbered testtilfeller» from Finn og forstå shows the SELECTED scenario first in Planlegg og klargjør —
/// never an unrelated plan's case — and «Ny testplan med disse» opens that scenario's new case; «Forkast endringer» restores the saved text and
/// leaves «Lagre» and «Forkast endringer» disabled. Evidence: b28-*.png, b29-*.png.
/// </summary>
public sealed partial class TestOverviewBrowserJourneys
{
    [IsolatedBrowserFact]
    public async Task B28_Forbered_testtilfeller_shows_the_selected_scenario_first_and_a_new_plan_opens_its_case()
    {
        _name = "B28";
        var page = _s.Page;
        await page.GotoAsync($"{host.WebUrl}/manual-testing/discover", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mtd").WaitForAsync(new() { Timeout = 180000 });
        await Assertions.Expect(page.GetByTestId("mtd-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
        var expand = page.GetByTestId("mtd-groups-expand");
        await ModuleFirstSteps.WaitChoosingAllModulesAsync(page, expand.Or(page.GetByTestId("mtd-scenario")), 240000);
        if (await expand.CountAsync() > 0) await expand.First.ClickAsync();
        // A scenario that is in no plan yet (the seeded plans hold some of Aurora's scenarios): the last row.
        var row = page.GetByTestId("mtd-scenario").Last;
        await row.WaitForAsync(new() { Timeout = 120000 });
        var candidate = await row.GetAttributeAsync("data-id");
        await row.GetByTestId("mtd-select").CheckAsync();
        await page.GetByTestId("mtd-prepare").ClickAsync();

        await AddressAsync(u => u.Contains("/manual-testing/plan", StringComparison.Ordinal));
        await page.GetByTestId("mtp-handover").WaitForAsync(new() { Timeout = 180000 });
        (await page.GetByTestId("mtp-handover-item").CountAsync()).Should().Be(1);
        (await page.GetByTestId("mtp-handover-item").First.GetAttributeAsync("data-candidate")).Should().Be(candidate, "the selected scenario, by its identity");
        (await page.GetByTestId("mtp-planbar").CountAsync()).Should().Be(0, "no existing plan is opened around the selection");
        (await page.GetByTestId("mtp-editor").CountAsync()).Should().Be(0, "no unrelated test case is shown");
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, "b28-1-valgte-scenarioer.png"), FullPage = true });

        await page.GetByTestId("mtp-handover-new").ClickAsync();
        await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 180000 });
        await AddressAsync(u => u.Contains("/manual-testing/plan?draft=", StringComparison.Ordinal));
        var planId = System.Text.RegularExpressions.Regex.Match(page.Url, @"draft=([0-9a-f-]{36})").Groups[1].Value;
        var plan = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{planId}");
        plan!.Cases.Select(c => c.Source.ScenarioId).Should().Equal(candidate);
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, "b28-2-nytt-testtilfelle.png"), FullPage = true });

        // Reload stays in the new plan; the selection is gone.
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("mtp-planbar").WaitForAsync(new() { Timeout = 180000 });
        (await page.GetByTestId("mtp-handover").CountAsync()).Should().Be(0);
        Clean();
    }

    [IsolatedBrowserFact]
    public async Task B29_Forkast_endringer_restores_the_saved_text_and_disables_both_buttons()
    {
        _name = "B29";
        var page = _s.Page;
        var planId = _seeded.Cases.Values.First().PlanId;
        await page.GotoAsync($"{host.WebUrl}/manual-testing/plan?draft={planId}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 120000 });
        await page.GetByTestId("mtp-planbar").WaitForAsync(new() { Timeout = 180000 });
        await page.GetByTestId("mtp-case").First.ClickAsync();
        await page.GetByTestId("mtp-editor").WaitForAsync(new() { Timeout = 60000 });
        var title = page.GetByTestId("mtp-title").Or(page.GetByTestId("mtp-tr-title")).First;
        var saved = await title.InputValueAsync();
        await Assertions.Expect(page.GetByTestId("mtp-discard")).ToBeDisabledAsync(new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("mtp-save")).ToBeDisabledAsync();

        await title.FillAsync(saved + " – endret");
        await Assertions.Expect(page.GetByTestId("mtp-discard")).ToBeEnabledAsync();
        await Assertions.Expect(page.GetByTestId("mtp-save")).ToBeEnabledAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, "b29-1-endret.png"), FullPage = true });

        await page.GetByTestId("mtp-discard").ClickAsync();
        (await title.InputValueAsync()).Should().Be(saved, "the saved text is back");
        await Assertions.Expect(page.GetByTestId("mtp-discard")).ToBeDisabledAsync();
        await Assertions.Expect(page.GetByTestId("mtp-save")).ToBeDisabledAsync();
        await page.ScreenshotAsync(new() { Path = Path.Combine(host.EvidenceDirectory, "b29-2-forkastet.png"), FullPage = true });
        var plan = await TestOverviewCaseSeeding.GetAsync<TestPlanDraft>(host, page, $"api/test-plan-suggestions/drafts/{planId}");
        plan!.Cases.Should().NotContain(c => c.EffectiveTitle.EndsWith(" – endret", StringComparison.Ordinal), "nothing was saved");
        Clean();
    }
}
