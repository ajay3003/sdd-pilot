using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// Test Data redesign (2026-12-06) end to end, as a tester uses it with the built-in Kode 6/7 data (synthetic; nothing external is called):
/// the Kode 6/7 page's «Endre testbarn og saksbehandlere» → the Data tab with the «Built-in · Kode 6/7» group open → edit the case handlers →
/// the row says Built-in · Edited → delete one built-in GraphQL variable set (the dialog says it can be restored) → the missing notice appears
/// without a reload → Restore missing on the group → the item is back, the edited item is kept as edited, and Maintenance shows the set complete.
/// The seeds stay add-missing only: the restore never overwrites the edit. Guide: user-guide#test-data-built-in.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class TestDataWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static ILocator Row(IPage page, string alias) => page.Locator($"[data-testid=td-asset][data-alias='{alias}']");

    [BrowserFact]
    public async Task Kode67_link_edit_delete_and_restore_of_the_built_in_set_keeps_the_edit()
    {
        // The Kode 6/7 quick run needs an active Target Environment to render; it is only read here (nothing is run or called).
        await _fixture.Context.AddInitScriptAsync("""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: 'td-workflow', profiles: [{ id: 'td-workflow',
              name: 'Test Data workflow (Development)', environmentType: 'Development', targetUrl: 'http://127.0.0.1:9/',
              authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
            """);
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            // 0. A clean start: whatever an earlier run left missing is restored first (restore only adds what is missing).
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/test-data?section=maintenance", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var setCard = page.Locator("[data-testid=td-builtin-set][data-set=kode67]");
            await setCard.WaitForAsync(new() { Timeout = 120000 });
            await setCard.GetByTestId("td-builtin-restore").ClickAsync();
            await Assertions.Expect(setCard.GetByTestId("td-builtin-set-state")).ToContainTextAsync("Everything is present", new() { Timeout = 30000 });

            // 1. The Kode 6/7 page links straight to the built-in group on the Data tab.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/security-classification-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var editLink = page.GetByTestId("k67-edit-data");
            await editLink.WaitForAsync(new() { Timeout = 120000 });
            await editLink.ClickAsync();
            await page.WaitForURLAsync("**/test-data?set=kode67", new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("td-section-data")).ToHaveAttributeAsync("aria-selected", "true", new() { Timeout = 60000 });
            var group = page.Locator("[data-testid=td-group][data-group=set-kode67]");
            await group.WaitForAsync(new() { Timeout = 60000 });
            await Assertions.Expect(group.GetByTestId("td-group-toggle")).ToHaveAttributeAsync("aria-expanded", "true");
            await Assertions.Expect(group.GetByTestId("td-group-toggle")).ToContainTextAsync("Built-in · Kode 6/7");
            await Assertions.Expect(Row(page, "kode67-barn").GetByTestId("td-builtin")).ToHaveTextAsync("Seeded"); // 2026-12-09: the shared seed mark
            output.WriteLine("group: " + await group.GetByTestId("td-group-summary").InnerTextAsync());

            // 2. Edit the case handlers (a new version, saved as a draft): the row says Edited.
            await Row(page, "kode67-saksbehandlere").GetByTestId("td-edit-data").ClickAsync();
            await page.GetByTestId("tdx-description").FillAsync($"Saksbehandler A og B – redigert i nettlesertest {DateTime.UtcNow:yyyy-MM-dd HH:mm}");
            await page.GetByTestId("tdx-validate").ClickAsync();
            await page.GetByTestId("tdx-note").FillAsync("Nettlesertest: redigert innebygd testdata");
            await page.GetByTestId("tdx-save").ClickAsync(new() { Timeout = 30000 });
            await Assertions.Expect(Row(page, "kode67-saksbehandlere").GetByTestId("td-edited")).ToHaveTextAsync("Edited", new() { Timeout = 30000 });

            // 3. Delete one built-in item (in the row's «…» menu): the dialog says it can be restored; the notice appears without a reload.
            var menu = Row(page, "kode67-sok-testbarn").GetByTestId("td-row-menu");
            await menu.ClickAsync();
            await Assertions.Expect(menu).ToHaveAttributeAsync("aria-expanded", "true");
            await Row(page, "kode67-sok-testbarn").GetByTestId("td-delete").ClickAsync();
            await Assertions.Expect(page.GetByTestId("tda-builtin-note")).ToContainTextAsync("This is built-in data", new() { Timeout = 30000 });
            await page.GetByTestId("tda-delete").Or(page.GetByTestId("tda-delete-unresolved")).ClickAsync();
            await Assertions.Expect(page.GetByTestId("td-builtins-removed")).ToContainTextAsync("1 item in Kode 6/7", new() { Timeout = 30000 });
            await Assertions.Expect(Row(page, "kode67-sok-testbarn")).ToHaveCountAsync(0);

            // 4. Restore missing on the group: the item is back with its product values; the edited item stays edited (never overwritten).
            await group.GetByTestId("td-group-restore").ClickAsync();
            await Assertions.Expect(group.GetByTestId("td-group-message")).ToContainTextAsync("Restored:", new() { Timeout = 30000 });
            await Assertions.Expect(Row(page, "kode67-sok-testbarn")).ToHaveCountAsync(1, new() { Timeout = 30000 });
            await Assertions.Expect(Row(page, "kode67-sok-testbarn").GetByTestId("td-edited")).ToHaveCountAsync(0);
            await Assertions.Expect(Row(page, "kode67-saksbehandlere").GetByTestId("td-edited")).ToHaveTextAsync("Edited");
            await Assertions.Expect(page.GetByTestId("td-builtins-removed")).ToHaveCountAsync(0);

            // 5. Maintenance: the set is complete again and Restore stays available.
            await page.GetByTestId("td-section-maintenance").ClickAsync();
            await Assertions.Expect(setCard.GetByTestId("td-builtin-set-state")).ToContainTextAsync("Everything is present", new() { Timeout = 30000 });
            await Assertions.Expect(setCard.GetByTestId("td-builtin-set-edited")).ToContainTextAsync("edited by you");
            await Assertions.Expect(setCard.GetByTestId("td-builtin-restore")).ToBeEnabledAsync();

            pageErrors.Should().BeEmpty();
        }
        finally { await page.CloseAsync(); }
    }
}
