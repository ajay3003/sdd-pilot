using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (one seeding rule, shared seed engine), end to end in the browser: System Settings → Seeded content lists what BirkNext seeded with the
/// same two actions everywhere; a built-in testplan template that is archived stays archived until «Restore missing» shows it again; a deleted
/// seeded Target Environment stays deleted until «Restore missing» brings it back; «Reset to default…» asks first and keeps the environments.
/// Every change is undone by the test itself (the shared database of the run keeps BirkNext's built-ins).
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class SeedingWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    [BrowserFact]
    public async Task Seeded_content_follows_one_rule_a_delete_stays_deleted_until_Restore_missing()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            // 1. System Settings → Seeded content: the global sets, each with the seed mark and the two actions.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=seeded-content", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var rows = page.GetByTestId("seeded-content-row");
            await Assertions.Expect(rows.First).ToBeVisibleAsync(new() { Timeout = 120000 });
            var sources = await rows.EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.source + '/' + r.dataset.key)");
            output.WriteLine("Seeded content: " + string.Join(" | ", sources));
            sources.Should().Contain(s => s.StartsWith("testplan-templates/")).And.Contain(s => s.StartsWith("test-data/"));
            var templatesRow = page.Locator("[data-testid=seeded-content-row][data-source=testplan-templates]");
            await Assertions.Expect(templatesRow.GetByTestId("seeded-content-mark")).ToBeVisibleAsync();
            // 2026-12-11 (user: «looks like 2 buttons do same job»): «Restore missing» is offered only while something IS missing; with every
            // built-in template present the row says «Everything is present» and offers only the reset. Step 2 sees it appear after a delete.
            await Assertions.Expect(templatesRow.GetByTestId("seeded-content-set")).ToHaveAttributeAsync("data-missing", "0", new() { Timeout = 60000 });
            await Assertions.Expect(templatesRow.GetByTestId("seeded-content-state")).ToContainTextAsync("Everything is present");
            await Assertions.Expect(templatesRow.GetByTestId("seeded-content-restore")).ToHaveCountAsync(0);
            await Assertions.Expect(templatesRow.GetByTestId("seeded-content-reset")).ToBeVisibleAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "seeding-overview.png"), FullPage = true });

            // 2. Built-in testplan templates: archive one → it is missing → Restore missing shows it again, still marked as built-in.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=manual-testing&tab=plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var builtIn = page.Locator("[data-testid=mtpt-template][data-builtin=true]").First;
            await Assertions.Expect(builtIn).ToBeVisibleAsync(new() { Timeout = 120000 });
            var templateId = await builtIn.GetAttributeAsync("data-template");
            var template = page.Locator($"[data-testid=mtpt-template][data-template='{templateId}']");
            await Assertions.Expect(template.GetByTestId("mtpt-kind")).ToContainTextAsync("Built-in");
            await Assertions.Expect(page.GetByTestId("mtpt-seed-set")).ToHaveAttributeAsync("data-missing", "0", new() { Timeout = 60000 });
            await template.GetByTestId("mtpt-actions").ClickAsync(); // 2026-12-13: the row's actions are in its menu
            await template.GetByTestId("mtpt-archive").ClickAsync();
            await page.Locator("[data-testid=mtpt-notice], [data-testid=mtpt-error]").First.WaitForAsync(new() { Timeout = 30000 });
            output.WriteLine("After Archive: " + string.Join(" | ", await page.Locator("[data-testid=mtpt-notice], [data-testid=mtpt-error]").AllInnerTextsAsync()));
            await Assertions.Expect(template).ToHaveCountAsync(0, new() { Timeout = 30000 });
            await Assertions.Expect(page.GetByTestId("mtpt-seed-set")).ToHaveAttributeAsync("data-missing", "1", new() { Timeout = 30000 });
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("mtpt-seed-set")).ToHaveAttributeAsync("data-missing", "1", new() { Timeout = 120000 });
            await Assertions.Expect(template).ToHaveCountAsync(0, new() { Timeout = 30000 }); // a delete (archive) stays after a reload
            // The same set in System Settings → Seeded content now offers «Restore missing (1)» (shown only while something is missing).
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=seeded-content", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(templatesRow.GetByTestId("seeded-content-set")).ToHaveAttributeAsync("data-missing", "1", new() { Timeout = 120000 });
            await Assertions.Expect(templatesRow.GetByTestId("seeded-content-restore")).ToContainTextAsync("Restore missing (1)");
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=manual-testing&tab=plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("mtpt-seed-set")).ToHaveAttributeAsync("data-missing", "1", new() { Timeout = 120000 });
            await page.GetByTestId("mtpt-seed-restore").ClickAsync();
            await Assertions.Expect(template).ToHaveCountAsync(1, new() { Timeout = 30000 });
            await Assertions.Expect(template.GetByTestId("mtpt-kind")).ToHaveTextAsync("Built-in");
            await Assertions.Expect(page.GetByTestId("mtpt-seed-set")).ToHaveAttributeAsync("data-missing", "0", new() { Timeout = 30000 });
            await Assertions.Expect(page.GetByTestId("mtpt-seed-message")).ToContainTextAsync("shown again");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "seeding-templates.png"), FullPage = true });

            // 3. Target Environments: the seeded ones wear the mark; delete Development → missing → Restore missing → back, marked as seeded.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=target-environments", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var development = page.Locator("[data-testid=fa-profile-chip][data-env=Development]");
            await Assertions.Expect(development).ToHaveCountAsync(1, new() { Timeout = 120000 });
            await Assertions.Expect(development.GetByTestId("fa-profile-seed")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("fa-seed-set")).ToHaveAttributeAsync("data-missing", "0");
            await development.ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Delete", Exact = true }).ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Delete Environment" }).ClickAsync();
            await Assertions.Expect(development).ToHaveCountAsync(0, new() { Timeout = 30000 });
            await Assertions.Expect(page.GetByTestId("fa-seed-set")).ToHaveAttributeAsync("data-missing", "1");
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("fa-seed-set")).ToHaveAttributeAsync("data-missing", "1", new() { Timeout = 120000 });
            await Assertions.Expect(development).ToHaveCountAsync(0); // the delete stays after a reload
            await page.GetByTestId("fa-seed-restore").ClickAsync();
            await Assertions.Expect(development).ToHaveCountAsync(1, new() { Timeout = 30000 });
            await Assertions.Expect(development.GetByTestId("fa-profile-seed")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("fa-seed-set")).ToHaveAttributeAsync("data-missing", "0");

            // 4. Reset to default… asks first; Cancel changes nothing, OK keeps every environment.
            await page.GetByTestId("fa-seed-reset").ClickAsync();
            await Assertions.Expect(page.GetByTestId("ui-confirm")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByTestId("ui-confirm-message")).ToContainTextAsync("are kept");
            await page.GetByTestId("ui-confirm-ok").ClickAsync();
            await Assertions.Expect(page.GetByTestId("ui-confirm")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("[data-testid=fa-profile-chip]")).ToHaveCountAsync(4);
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "seeding-environments.png"), FullPage = true });

            pageErrors.Should().BeEmpty();
        }
        finally
        {
            // A failure half-way must not leave a built-in archived (or an environment deleted) for the next tests of the run.
            try
            {
                await page.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/seeds/testplan-templates/built-in-templates/restore-missing",
                    new() { Headers = new Dictionary<string, string> { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" } });
            }
            catch (PlaywrightException) { }
            await page.CloseAsync();
        }
    }

    /// <summary>
    /// 2026-12-09 (the archive/restore/duplicate route answered 405 for every template — found by the test above): a person's own template from a
    /// built-in one, end to end — Duplicate makes an editable copy, it is renamed and saved, archived (gone from the list, shown with «Show
    /// archived»), restored, and the built-in it was copied from is unchanged. The copy is archived again at the end, so the run's list stays clean.
    /// </summary>
    [BrowserFact]
    public async Task A_copy_of_a_built_in_template_is_the_persons_own_and_can_be_renamed_archived_and_restored()
    {
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=manual-testing&tab=plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var builtIn = page.Locator("[data-testid=mtpt-template][data-builtin=true]").First;
            await Assertions.Expect(builtIn).ToBeVisibleAsync(new() { Timeout = 120000 });
            var builtInId = await builtIn.GetAttributeAsync("data-template");
            var builtInName = (await builtIn.Locator(".mtds-group-name").First.TextContentAsync())!.Trim(); // 2026-12-13: the name in the row's summary

            // 1. Duplicate: an editable copy opens in the editor, marked Custom (not seeded).
            var before = await page.Locator("[data-testid=mtpt-template][data-builtin=false]").CountAsync();
            await builtIn.GetByTestId("mtpt-actions").ClickAsync(); // 2026-12-13: the row's actions are in its menu
            await builtIn.GetByTestId("mtpt-duplicate").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtpt-notice")).ToContainTextAsync("Copied as", new() { Timeout = 30000 });
            output.WriteLine(await page.GetByTestId("mtpt-notice").InnerTextAsync());
            await Assertions.Expect(page.Locator("[data-testid=mtpt-template][data-builtin=false]")).ToHaveCountAsync(before + 1, new() { Timeout = 30000 });

            // 2. Rename and save the copy.
            var name = "PW mal " + Guid.NewGuid().ToString("N")[..6];
            var nameField = page.GetByTestId("mtpt-name").First;
            await Assertions.Expect(nameField).ToBeVisibleAsync(new() { Timeout = 30000 });
            await nameField.FillAsync(name);
            await page.GetByTestId("mtpt-save").First.ClickAsync();
            var copy = page.Locator("[data-testid=mtpt-template][data-builtin=false]", new() { HasTextString = name });
            await Assertions.Expect(copy).ToHaveCountAsync(1, new() { Timeout = 30000 });
            await Assertions.Expect(copy.GetByTestId("mtpt-kind")).ToHaveTextAsync("Custom");
            await Assertions.Expect(copy.Locator(".ui-seed-tag")).ToHaveCountAsync(0); // a person's own template never wears the seed mark

            // 3. Archive → gone; Show archived → listed as Archived; Restore → Custom again.
            await copy.GetByTestId("mtpt-actions").ClickAsync(); // 2026-12-13: the row's actions are in its menu
            await copy.GetByTestId("mtpt-archive").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtpt-notice")).ToContainTextAsync("is archived", new() { Timeout = 30000 });
            await Assertions.Expect(copy).ToHaveCountAsync(0);
            await page.GetByTestId("mtpt-show-archived").CheckAsync(new() { Force = true }); // the kit Switch
            await Assertions.Expect(copy.GetByTestId("mtpt-kind")).ToHaveTextAsync("Archived", new() { Timeout = 30000 });
            await copy.GetByTestId("mtpt-actions").ClickAsync(); // 2026-12-13: the row's actions are in its menu
            await copy.GetByTestId("mtpt-archive").ClickAsync(); // «Restore» on an archived template
            await Assertions.Expect(page.GetByTestId("mtpt-notice")).ToContainTextAsync("is restored", new() { Timeout = 30000 });
            await Assertions.Expect(copy.GetByTestId("mtpt-kind")).ToHaveTextAsync("Custom");

            // 4. The built-in it came from is unchanged, and still marked as seeded.
            var original = page.Locator($"[data-testid=mtpt-template][data-template='{builtInId}']");
            await Assertions.Expect(original.GetByTestId("mtpt-kind")).ToHaveTextAsync("Built-in");
            (await original.Locator(".mtds-group-name").First.TextContentAsync())!.Trim().Should().Be(builtInName);

            // Clean up: the copy is archived again (templates are global settings shared by the run).
            await copy.GetByTestId("mtpt-actions").ClickAsync(); // 2026-12-13: the row's actions are in its menu
            await copy.GetByTestId("mtpt-archive").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mtpt-notice")).ToContainTextAsync("is archived", new() { Timeout = 30000 });
            pageErrors.Should().BeEmpty();
        }
        finally { await page.CloseAsync(); }
    }
}
